//! Parts in other parts' holes, filled before packing: for each big part (the biggest first), each of its holes (the
//! biggest first) is a container of its own, and the biggest copy that finds a clear spot in it goes in (sparrow's
//! placement search: samples over the hole, then coordinate descent towards its left and bottom), again and again
//! until none does. A part with parts in its holes is then packed as one. Each copy of a host is filled on its own.
//!
//! Frames as in the rest of the engine: outlines and holes in each part's own frame, the contents' placements in the
//! host's frame, in nest-pack's layout rule (`to_layout`).

use crate::{Placed, Placement, SLACK, to_layout};
use anyhow::{Context, Result};
use jagua_rs::entities::{Container, Item, Layout};
use jagua_rs::geometry::primitives::{Point, SPolygon};
use jagua_rs::geometry::shape_modification::{ShapeModifyConfig, ShapeModifyMode};
use jagua_rs::geometry::{DTransformation, OriginalShape};
use jagua_rs::io::export::export_layout_snapshot;
use jagua_rs::io::import::Importer;
use jagua_rs::probs::spp::io::ext_repr::ExtSPInstance;
use ordered_float::OrderedFloat;
use rand::SeedableRng;
use rand::rngs::Xoshiro256PlusPlus;
use serde::{Deserialize, Serialize};
use sparrow::config::DEFAULT_SPARROW_CONFIG;
use sparrow::eval::lbf_evaluator::LBFEvaluator;
use sparrow::eval::sample_eval::{SampleEval, SampleEvaluator};
use sparrow::quantify::{quantify_collision_poly_container, quantify_collision_poly_poly};
use jagua_rs::collision_detection::hazards::BasicHazardEntity;
use jagua_rs::collision_detection::hazards::collector::BasicHazardCollector;
use jagua_rs::collision_detection::hazards::filter::NoFilter;
use jagua_rs::geometry::geo_traits::TransformableFrom;
use sparrow::sample::search::{SampleConfig, search_placement};
use std::sync::Arc;
use std::time::Duration;

#[derive(Deserialize, Clone, Debug)]
pub struct FillPart {
    /// A polygon holding the part, in its own frame.
    pub outline: Vec<[f64; 2]>,
    /// Holes parts may go in, each a polygon inside the hole (only those of parts that may hold others).
    #[serde(default)]
    pub holes: Vec<Vec<[f64; 2]>>,
    pub w: f64,
    pub copies: u64,
    pub angles: Vec<f64>,
    pub flip: bool,
    /// May it go in another part's hole?
    #[serde(default)]
    pub content: bool,
}

#[derive(Deserialize, Clone, Debug)]
pub struct FillRequest {
    pub distance: f64,
    pub parts: Vec<FillPart>,
    #[serde(default)]
    pub seed: u64,
    /// Places tried in a hole for each part that might go in.
    #[serde(default = "fill_samples")]
    pub samples: usize,
    /// The parts' fail-fast poles, as `Request::poles` (fewer read in faster).
    #[serde(default)]
    pub poles: Option<[(usize, f32); 3]>,
    /// Smallest holes first: the parts with the smallest holes are filled first, and a filled part can then go in a
    /// bigger part's hole with what is in it (otherwise: the biggest parts first, and the holes of what went in filled
    /// after, `DEPTH` deep).
    #[serde(default)]
    pub small_first: bool,
    /// Simplify the parts' outlines (sparrow's own tolerance, a share of the area) before fitting them in holes: off by
    /// default, as it can grow a part by more than a laser cutter's spacing.
    #[serde(default)]
    pub simplify: bool,
    /// Coordinate descents from the best samples, for each part tried in a hole.
    #[serde(default = "fill_descents")]
    pub descents: usize,
    /// When no clear spot is found, a second try that lets the search slide an overlapping part into a gap (on by
    /// default).
    #[serde(default = "yes")]
    pub tight: bool,
    /// Places tried in that second try.
    #[serde(default = "tight_samples")]
    pub tight_samples: usize,
    /// Frames for watching it work (`fill_watching`): at most one per this many ms.
    #[serde(default)]
    pub frame_ms: f64,
}
fn tight_samples() -> usize {
    100
}
fn yes() -> bool {
    true
}
fn fill_descents() -> usize {
    3
}
fn fill_samples() -> usize {
    400
}

#[derive(Serialize, Clone, Debug)]
pub struct Filled {
    /// The host part (index) of this filled copy.
    pub host: usize,
    /// What is in its holes, in its frame.
    pub contents: Vec<Content>,
}

/// A part in a hole: where it lies in its host's frame (`sheet` is 0), and what is in its own holes, in its frame.
#[derive(Serialize, Clone, Debug)]
pub struct Content {
    #[serde(flatten)]
    pub at: Placement,
    #[serde(skip_serializing_if = "Vec::is_empty")]
    pub contents: Vec<Content>,
}

/// What the fill looks like right now, for watching it work: the host copy being filled (`host`, its `copy` counted
/// from 0) and what is in its holes so far, in its frame; `part` went in last (`stage` "in"), or the copy is done
/// ("full": no room left in it for any part; sent only when something went in).
#[derive(Serialize, Clone, Debug)]
pub struct FillFrame {
    pub host: usize,
    pub copy: usize,
    pub stage: &'static str,
    pub part: Option<usize>,
    pub contents: Vec<Content>,
}

/// Where the fill's frames go: nowhere when `sink` is None (no cost then).
struct FillWatch<'s> {
    sink: Option<&'s mut dyn FnMut(&FillFrame)>,
    every: Duration,
    last: Option<jagua_rs::Instant>,
    /// The host copy being filled.
    host: usize,
    copy: usize,
}

/// How deep parts go in parts in parts' holes.
const DEPTH: usize = 3;

/// The parts that may go in holes, as jagua-rs items: grown by half the separation, at their angles, turned over if
/// they may be. Index i is part `ids[i]`.
fn content_items(req: &FillRequest, separation: f64) -> Result<(Vec<Arc<Item>>, Vec<usize>)> {
    let ids: Vec<usize> = (0..req.parts.len()).filter(|&i| req.parts[i].content).collect();
    if ids.is_empty() {
        return Ok((Vec::new(), ids));
    }
    let items: Vec<serde_json::Value> = ids
        .iter()
        .map(|&i| {
            let p = &req.parts[i];
            let mut orientation = serde_json::json!({ "rotation": { "mode": "discrete", "angles": p.angles } });
            if p.flip {
                orientation["reflection_axes"] = serde_json::json!([90.0]);
            }
            serde_json::json!({ "id": i, "demand": 1, "orientation": orientation, "shape": { "type": "simple_polygon", "data": p.outline } })
        })
        .collect();
    let ext: ExtSPInstance = serde_json::from_value(serde_json::json!({
        "name": "holes", "min_item_separation": separation, "items": items, "strip_height": 100000.0,
    }))
    .context("building the parts for the holes")?;
    let c = &DEFAULT_SPARROW_CONFIG;
    let mut cde = c.cde_config;
    if let Some(limits) = req.poles {
        cde.item_surrogate_config.n_pole_limits = limits;
    }
    let importer = if req.simplify { Importer::new(cde, c.poly_simpl_tolerance, c.narrow_concavity_cutoff_ratio) } else { Importer::new(cde, None, None) };
    let inst = jagua_rs::probs::spp::io::import_instance(&importer, &ext)?;
    Ok((inst.items.iter().map(|(item, _)| item.clone()).collect(), ids))
}

/// A hole as a container, shrunk by half the separation; None when nothing is left of it.
fn hole_container(hole: &[[f64; 2]], separation: f64) -> Option<Container> {
    let poly = SPolygon::new(hole.iter().map(|p| Point(p[0] as f32, p[1] as f32)).collect()).ok()?;
    let shape = OriginalShape {
        shape: poly,
        pre_transform: DTransformation::empty(),
        modify_mode: ShapeModifyMode::Deflate,
        modify_config: ShapeModifyConfig { offset: Some((separation / 2.0) as f32), simplify_tolerance: None, narrow_concavity_cutoff: None },
    };
    Container::new(shape, vec![], DEFAULT_SPARROW_CONFIG.cde_config).ok()
}

fn area(loop_: &[[f64; 2]]) -> f64 {
    let n = loop_.len();
    (0..n).map(|i| loop_[i][0] * loop_[(i + 1) % n][1] - loop_[(i + 1) % n][0] * loop_[i][1]).sum::<f64>().abs() / 2.0
}

/// Left-bottom like sparrow's LBFEvaluator where a spot is clear, but a spot that overlaps scores by how much (sparrow's
/// overlap measure, plus 1 for each thing it hits) instead of not at all: so the search's refinement can slide a part
/// that overlaps into a gap narrower than its samples find. The second try, when the first finds no spot.
struct TightEvaluator<'a> {
    layout: &'a Layout,
    item: &'a Item,
    shape: SPolygon,
    collector: BasicHazardCollector,
    n: usize,
}

impl<'a> TightEvaluator<'a> {
    fn new(layout: &'a Layout, item: &'a Item) -> Self {
        Self { layout, item, shape: item.shape_cd().as_ref().clone(), collector: BasicHazardCollector::new(), n: 0 }
    }
}

impl SampleEvaluator for TightEvaluator<'_> {
    fn evaluate_sample(&mut self, dt: DTransformation, _upper_bound: Option<SampleEval>) -> SampleEval {
        self.n += 1;
        self.shape.transform_from(self.item.shape_cd(), &dt.into());
        let cde = self.layout.cde();
        self.collector.clear();
        cde.collect_poly_collisions(&self.shape, &NoFilter, &mut self.collector);
        if self.collector.is_empty() {
            let poi = self.shape.poi().center;
            let corner = self.shape.bbox().corners()[0];
            return SampleEval::Clear { loss: 10.0 * (poi.0 + corner.0) + (poi.1 + corner.1) };
        }
        let mut loss = 0.0;
        for (_, hazard) in self.collector.iter() {
            loss += 1.0
                + match hazard {
                    BasicHazardEntity::PlacedItem { pk, .. } => quantify_collision_poly_poly(self.layout.placed_items()[*pk].shape(), &self.shape),
                    BasicHazardEntity::Exterior => quantify_collision_poly_container(&self.shape, self.layout.container().outer_cd().bbox()),
                    _ => 0.0,
                };
        }
        SampleEval::Collision { loss }
    }

    fn n_evals(&self) -> usize {
        self.n
    }
}

struct Filler<'a, 's> {
    watch: FillWatch<'s>,
    req: &'a FillRequest,
    items: Vec<Arc<Item>>,
    ids: Vec<usize>,
    /// contents, biggest first
    order: Vec<usize>,
    /// each part's holes as containers (biggest first), made once
    containers: Vec<Vec<Container>>,
    left: Vec<u64>,
    is_host: Vec<bool>,
    /// small_first: filled copies of each part, not yet in a hole (counted in `left`)
    ready: Vec<Vec<Vec<Content>>>,
    rng: Xoshiro256PlusPlus,
    config: SampleConfig,
}

impl Filler<'_, '_> {
    /// One hole's parts so far, in the host's frame; `take`: the filled copies in it take their contents from `ready`
    /// (when only looking, the ones they would take).
    fn placed_in(&mut self, layout: &Layout, take: bool) -> Vec<Content> {
        let mut seen = vec![0usize; self.req.parts.len()];
        export_layout_snapshot(&layout.save(), 0)
            .placed_items
            .into_iter()
            .map(|pi| {
                let p = pi.item_id as usize;
                let placed = Placed {
                    part: p,
                    reflected: pi.transformation.reflected,
                    rotation: pi.transformation.rotation as f64,
                    tx: pi.transformation.translation.0 as f64,
                    ty: pi.transformation.translation.1 as f64,
                };
                let pp = &self.req.parts[p];
                let at = to_layout(&placed, &crate::Part { outline: vec![], w: pp.w, copies: 0, angles: pp.angles.clone(), flip: pp.flip }, 0, 0.0);
                // (a filled copy goes in first, with what is in it)
                let inside = if take {
                    self.ready[p].pop().unwrap_or_default()
                } else {
                    seen[p] += 1;
                    let r = &self.ready[p];
                    r.len().checked_sub(seen[p]).map(|i| r[i].clone()).unwrap_or_default()
                };
                Content { at, contents: inside }
            })
            .collect()
    }

    /// A frame of the host copy being filled, if one is due: `before` (its holes done) and `layout` (the one being
    /// filled).
    fn show(&mut self, before: &[Content], layout: &Layout, stage: &'static str, part: Option<usize>) {
        let w = &self.watch;
        if w.sink.is_none() || w.last.is_some_and(|t| t.elapsed() < w.every) {
            return;
        }
        let mut contents = before.to_vec();
        contents.extend(self.placed_in(layout, false));
        let frame = FillFrame { host: self.watch.host, copy: self.watch.copy, stage, part, contents };
        if let Some(sink) = self.watch.sink.as_mut() {
            sink(&frame);
        }
        self.watch.last = Some(jagua_rs::Instant::now());
    }

    /// Fills one copy of `part`'s holes from the copies left, and the holes of what goes in them, `depth` deep.
    fn fill_part(&mut self, part: usize, depth: usize) -> Vec<Content> {
        let mut contents = Vec::new();
        // (frames of the host copy itself: not of the parts in its parts' holes, filled after it)
        let watched = self.watch.sink.is_some() && self.watch.host == part && depth == if self.req.small_first { 1 } else { DEPTH };
        for c in 0..self.containers[part].len() {
            let container = self.containers[part][c].clone();
            let bbox = container.outer_cd().bbox();
            let mut room = container.outer_cd().area();
            let mut layout = Layout::new(container);
            let mut dead = vec![false; self.items.len()];
            'more: loop {
                for k in self.order.clone() {
                    let p = self.ids[k];
                    let item = self.items[k].clone();
                    let item = &item;
                    if dead[k] || p == part || (!self.req.small_first && self.is_host[p]) || self.left[p] == 0 || item.shape_cd().area() > room {
                        continue;
                    }
                    let ib = item.shape_cd().bbox();
                    let (a, b) = (ib.width().min(ib.height()), ib.width().max(ib.height()));
                    if a > bbox.width().min(bbox.height()) || b > bbox.width().max(bbox.height()) {
                        dead[k] = true; // (at any angle: the box's sides only swap at quarter turns)
                        continue;
                    }
                    let (mut best, _) = search_placement(&layout, item, None, LBFEvaluator::new(&layout, item), self.config, &mut self.rng);
                    if !matches!(best, Some((_, SampleEval::Clear { .. }))) && self.req.tight {
                        let config = SampleConfig { n_container_samples: self.req.tight_samples, ..self.config };
                        best = search_placement(&layout, item, None, TightEvaluator::new(&layout, item), config, &mut self.rng).0;
                    }
                    match best {
                        Some((dt, SampleEval::Clear { .. })) => {
                            layout.place_item(item, dt);
                            room -= item.shape_cd().area();
                            self.left[p] -= 1;
                            if watched {
                                self.show(&contents, &layout, "in", Some(p));
                            }
                            continue 'more; // the biggest first again: another copy may go in too
                        }
                        _ => dead[k] = true,
                    }
                }
                break;
            }
            let placed = self.placed_in(&layout, true);
            contents.extend(placed);
        }
        if watched && !contents.is_empty() {
            self.watch.last = None; // (always sent: the copy's last frame)
            self.show(&contents, &Layout::new(self.containers[part][0].clone()), "full", None);
        }
        // then the holes of what went in (the copies left after this level, the biggest part first)
        if depth > 1 && !self.req.small_first {
            for c in &mut contents {
                if !self.containers[c.at.part].is_empty() {
                    c.contents = self.fill_part(c.at.part, depth - 1);
                }
            }
        }
        contents
    }
}

/// Which parts go in which parts' holes (see the module's notes).
pub fn fill(req: &FillRequest) -> Result<Vec<Filled>> {
    fill_watching(req, None)
}

/// `fill`, with frames of it working sent to `frames` (`FillFrame`): the same answer for the same request, as frames
/// only read the state.
pub fn fill_watching(req: &FillRequest, frames: Option<&mut dyn FnMut(&FillFrame)>) -> Result<Vec<Filled>> {
    let separation = req.distance + SLACK;
    let (items, ids) = content_items(req, separation)?;
    let mut order: Vec<usize> = (0..items.len()).collect();
    order.sort_by_key(|&k| std::cmp::Reverse(OrderedFloat(items[k].shape_cd().area())));
    let containers = req
        .parts
        .iter()
        .map(|p| {
            let mut cs: Vec<Container> = p.holes.iter().filter_map(|hole| hole_container(hole, separation)).collect();
            cs.sort_by_key(|c| std::cmp::Reverse(OrderedFloat(c.outer_cd().area())));
            cs
        })
        .collect();
    let mut f = Filler {
        watch: FillWatch { sink: frames, every: Duration::from_secs_f64(req.frame_ms.max(0.0) / 1000.0), last: None, host: 0, copy: 0 },
        req,
        items,
        ids,
        order,
        containers,
        left: req.parts.iter().map(|p| p.copies).collect(),
        is_host: vec![false; req.parts.len()],
        ready: vec![Vec::new(); req.parts.len()],
        rng: Xoshiro256PlusPlus::seed_from_u64(req.seed),
        config: SampleConfig { n_container_samples: req.samples, n_focussed_samples: 0, n_coord_descents: req.descents },
    };
    let mut hosts: Vec<usize> = (0..req.parts.len()).filter(|&i| !req.parts[i].holes.is_empty()).collect();
    hosts.sort_by_key(|&i| std::cmp::Reverse(OrderedFloat(area(&req.parts[i].outline))));
    let mut filled = Vec::new();
    if req.small_first {
        // the parts with the smallest biggest hole first; each filled copy waits in `ready` to go in a bigger hole
        let biggest = |i: usize| f.containers[i].first().map_or(0.0, |c| c.outer_cd().area());
        hosts.sort_by_key(|&i| OrderedFloat(biggest(i)));
        for h in hosts {
            while f.left[h] > f.ready[h].len() as u64 {
                f.watch.host = h;
                f.watch.copy = f.ready[h].len();
                f.left[h] -= 1; // (this copy is the host: none of its own copies goes in its holes)
                let contents = f.fill_part(h, 1);
                f.left[h] += 1;
                if contents.is_empty() {
                    break; // the other copies' holes would stay empty too
                }
                f.ready[h].push(contents);
            }
        }
        for (h, ready) in f.ready.into_iter().enumerate() {
            filled.extend(ready.into_iter().map(|contents| Filled { host: h, contents }));
        }
        return Ok(filled);
    }
    for h in hosts {
        while f.left[h] > 0 {
            f.watch.host = h;
            f.watch.copy = filled.iter().filter(|x: &&Filled| x.host == h).count();
            f.left[h] -= 1; // (this copy is the host: none of its own copies goes in its holes)
            let contents = f.fill_part(h, DEPTH);
            if contents.is_empty() {
                f.left[h] += 1;
                break; // the other copies' holes would stay empty too
            }
            f.is_host[h] = true;
            filled.push(Filled { host: h, contents });
        }
    }
    Ok(filled)
}
