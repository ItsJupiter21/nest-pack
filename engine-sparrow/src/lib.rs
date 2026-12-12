//! nest-pack's sparrow engine: the parts of a Sheet layout export packed on fixed sheets.
//!
//! sparrow (Jeroen Gardeyn, MIT) packs a strip: a fixed height, as short as it can. Sheets are filled in rounds: the
//! remaining parts are packed as a strip as high as the sheet; if the strip is no longer than a sheet it is the last
//! sheet, else the parts lying wholly inside the first sheet's length become a sheet and the rest go round again.
//!
//! Frames: the request's outlines are in each part's own frame (mm, y up), as nest-pack's `partLoops` gives them. The
//! answer is in nest-pack's layout rule: the part mirrored (x → w − x) when `flip`, turned about its origin by `angle`
//! degrees, moved by (x, y) on its sheet. jagua-rs's placements are a mirror across the x axis (y → −y), a turn and a
//! move; `to_layout` converts.

use anyhow::{Context, Result, bail};
use jagua_rs::Instant;
use jagua_rs::io::import::Importer;
use jagua_rs::probs::spp::entities::{SPInstance, SPPlacement, SPProblem, SPSolution};
use jagua_rs::probs::spp::io::ext_repr::ExtSPInstance;
use ordered_float::OrderedFloat;
use rand::rngs::Xoshiro256PlusPlus;
use rand::{Rng, SeedableRng};
use serde::{Deserialize, Serialize};
use sparrow::config::DEFAULT_SPARROW_CONFIG;
use sparrow::consts::LBF_SAMPLE_CONFIG;
use sparrow::eval::lbf_evaluator::LBFEvaluator;
use sparrow::eval::sample_eval::SampleEval;
use sparrow::optimizer::separator::{Separator, SeparatorConfig};
use sparrow::sample::search::search_placement;
use sparrow::sample::uniform_sampler::UniformBBoxSampler;
use sparrow::util::listener::{ReportType, SolutionListener};
use sparrow::util::terminator::{BasicTerminator, Terminator};
use std::time::Duration;

pub mod fill;
pub mod zones;
pub use fill::{FillFrame, FillRequest, Filled, fill, fill_watching};
pub use zones::KeepOut;

/// mm more than the distance between parts and the margin, for rounding positions to 0.001 mm (nest-pack's EXTRA × 2).
pub const SLACK: f64 = 0.01;

#[derive(Deserialize, Clone, Debug)]
pub struct Sheet {
    pub width: f64,
    pub height: f64,
    pub margin: f64,
}

#[derive(Deserialize, Clone, Debug)]
pub struct Part {
    /// A polygon holding the part, in its own frame (mm, y up), any way round.
    pub outline: Vec<[f64; 2]>,
    /// The part's width: a flip is x → w − x.
    pub w: f64,
    pub copies: u64,
    /// Degrees it may lie at (its grain); nest-pack's default is 0, 90, 180, 270.
    pub angles: Vec<f64>,
    /// May it be turned over (Sheet layout's "up": "any")?
    pub flip: bool,
}

#[derive(Deserialize, Clone, Debug)]
pub struct Request {
    pub sheet: Sheet,
    pub distance: f64,
    pub parts: Vec<Part>,
    /// A cap on the time for all of it (the layout is the same for the same seed and effort while it isn't reached).
    pub seconds: f64,
    /// Failed pushes in a row that end a sheet: more fills sheets better and takes longer.
    #[serde(default = "effort")]
    pub effort: usize,
    /// Places tried for each copy when it is first placed (sparrow's default is 1000).
    #[serde(default = "samples")]
    pub samples: usize,
    /// The separator's iterations without improvement before a push counts as failed.
    #[serde(default = "iters")]
    pub iters: usize,
    /// The parts' fail-fast poles: (at most, once this much is covered), as jagua-rs's SPSurrogateConfig; fewer read
    /// in faster and check collisions slower.
    #[serde(default)]
    pub poles: Option<[(usize, f32); 3]>,
    /// Failed steps allowed when the last sheet is pressed towards x = 0 (0: it isn't).
    #[serde(default)]
    pub compress: usize,
    pub seed: u64,
    /// sparrow's separator workers (rayon); 1 in a browser worker.
    #[serde(default = "one")]
    pub workers: usize,
    /// Frames for watching it work (`solve_watching`), at most one per this many ms (but every push given up).
    #[serde(default = "frame_ms")]
    pub frame_ms: f64,
    /// Keep the outlines' narrow notches (no shape simplifying or closing of narrow concavities when they are read
    /// in): for outlines with holes opened to the outside by a channel, which those would close.
    #[serde(default)]
    pub keep_notches: bool,
    /// The best layout so far: a pass that can't beat it stops (`Answer::cut`).
    #[serde(default)]
    pub bound: Option<Bound>,
    /// No-go zones: at most one entry per sheet, and one for every other sheet.
    #[serde(default)]
    pub keep_out: Vec<KeepOut>,
    /// The sheets there are (None: as many as it takes): what they can't take is left over.
    #[serde(default)]
    pub max_sheets: Option<usize>,
}

/// A layout to beat: its sheets, and how far right its last sheet reaches (sheet coordinates, mm, as the request's
/// outlines reach: the caller adds what those add to the parts).
#[derive(Deserialize, Clone, Copy, Debug)]
pub struct Bound {
    pub sheets: usize,
    pub right: f64,
}
fn frame_ms() -> f64 {
    40.0
}
fn one() -> usize {
    1
}
fn samples() -> usize {
    1000
}
fn iters() -> usize {
    50
}
fn effort() -> usize {
    3
}

#[derive(Serialize, Clone, Debug)]
pub struct Placement {
    pub part: usize,
    pub sheet: usize,
    pub x: f64,
    pub y: f64,
    pub angle: f64,
    pub flip: bool,
}

#[derive(Serialize, Clone, Debug)]
pub struct Round {
    pub parts: usize,
    pub placed: usize,
    pub strip: f64,
    pub seconds: f64,
    /// The last sheet: how far it reached before it was pressed, and the seconds the pressing took.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub press: Option<(f64, f64)>,
}

#[derive(Serialize, Clone, Debug)]
pub struct Answer {
    pub sheets: usize,
    pub placements: Vec<Placement>,
    /// Copies left over (one entry per copy): parts no sheet could take.
    pub unplaced: Vec<usize>,
    pub rounds: Vec<Round>,
    /// Stopped before the end: it could not have beaten the request's `bound` (the placements are the sheets done).
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub cut: bool,
}

/// What a pass looks like right now, for watching it work: the sheets done and the one being filled, which may have parts
/// overlapping while sparrow's separator moves them apart. `stage`: "place" (copies put where they fit), "push" (a copy
/// pushed in, the others moved aside), "gave up" (the push failed: that copy waits for a later sheet), "press" (the last
/// sheet pressed towards x = 0). `part`: the part being pushed in or given up on.
#[derive(Serialize, Clone, Debug)]
pub struct Frame {
    pub sheet: usize,
    pub stage: &'static str,
    pub part: Option<usize>,
    pub placements: Vec<Placement>,
}

/// Where frames go while a pass is watched: nowhere when `sink` is None (no cost then).
pub struct Watch<'a, 's> {
    sink: Option<&'s mut dyn FnMut(&Frame)>,
    parts: &'a [Part],
    every: Duration,
    last: Option<Instant>,
    /// The sheets already filled, and the one being filled.
    done: Vec<Placement>,
    sheet: usize,
    inset: f64,
}

impl Watch<'_, '_> {
    /// Whether a frame is wanted now (watched, and the last one long enough ago).
    fn due(&self) -> bool {
        self.sink.is_some() && self.last.is_none_or(|t| t.elapsed() >= self.every)
    }

    fn show(&mut self, sol: &SPSolution, stage: &'static str, part: Option<usize>) {
        let Some(sink) = self.sink.as_mut() else { return };
        let mut placements = self.done.clone();
        placements.extend(placed(sol, self.parts).iter().map(|p| to_layout(p, &self.parts[p.part], self.sheet, self.inset)));
        sink(&Frame { sheet: self.sheet, stage, part, placements });
        self.last = Some(Instant::now());
    }
}

/// sparrow's reports during a separation: each closer-to-clear state is a frame (when one is due).
struct Seen<'w, 'a, 's> {
    watch: &'w mut Watch<'a, 's>,
    stage: &'static str,
    part: Option<usize>,
}

impl SolutionListener for Seen<'_, '_, '_> {
    fn report(&mut self, _report: ReportType, solution: &SPSolution) {
        if self.watch.due() {
            self.watch.show(solution, self.stage, self.part);
        }
    }
}

/// A placed copy from jagua-rs: its part, mirror across the x axis, turn (degrees), move, in strip coordinates.
pub(crate) struct Placed {
    pub(crate) part: usize,
    pub(crate) reflected: bool,
    pub(crate) rotation: f64,
    pub(crate) tx: f64,
    pub(crate) ty: f64,
}

fn transform(p: &Placed, x: f64, y: f64) -> (f64, f64) {
    let y = if p.reflected { -y } else { y };
    let (s, c) = p.rotation.to_radians().sin_cos();
    (c * x - s * y + p.tx, s * x + c * y + p.ty)
}

/// The nearest allowed angle (the checker wants a grain angle exactly).
fn snap(angle: f64, allowed: &[f64]) -> f64 {
    let norm = |a: f64| ((a % 360.0) + 360.0) % 360.0;
    let a = norm(angle);
    allowed
        .iter()
        .map(|&b| norm(b))
        .min_by(|&p, &q| {
            let d = |b: f64| (a - b).abs().min(360.0 - (a - b).abs());
            d(p).total_cmp(&d(q))
        })
        .unwrap_or(a)
}

/// jagua-rs's placement → nest-pack's: unmirrored (R, T) is angle R at T; mirrored, since x → w − x is a turn by 180°
/// of the y-mirror moved by w, it is angle R + 180 at T + Rot(R)·(w, 0). `inset` moves strip coordinates onto the sheet.
pub(crate) fn to_layout(p: &Placed, part: &Part, sheet: usize, inset: f64) -> Placement {
    let (angle, x, y) = if p.reflected {
        let (s, c) = p.rotation.to_radians().sin_cos();
        (p.rotation + 180.0, p.tx + c * part.w, p.ty + s * part.w)
    } else {
        (p.rotation, p.tx, p.ty)
    };
    let snapped = snap(angle, &part.angles);
    // turn about the part's origin by the snapped angle: the move stays as it is (the difference is far below 1 µm)
    let round = |v: f64| (v * 1000.0).round() / 1000.0;
    Placement { part: p.part, sheet, x: round(x + inset), y: round(y + inset), angle: round(snapped), flip: p.reflected }
}

/// The strip instance for the given copies (parts with none left are not in it), `height` high.
fn instance(req: &Request, copies: &[u64], height: f64) -> Result<SPInstance> {
    let items: Vec<serde_json::Value> = req
        .parts
        .iter()
        .enumerate()
        .filter(|(i, _)| copies[*i] > 0)
        .map(|(i, p)| {
            let mut orientation = serde_json::json!({ "rotation": { "mode": "discrete", "angles": p.angles } });
            if p.flip {
                orientation["reflection_axes"] = serde_json::json!([90.0]);
            }
            serde_json::json!({
                "id": i,
                "demand": copies[i],
                "orientation": orientation,
                "shape": { "type": "simple_polygon", "data": p.outline },
            })
        })
        .collect();
    let ext: ExtSPInstance = serde_json::from_value(serde_json::json!({
        "name": "sheet",
        // (the instance's separation is the one import_instance uses: it overrides the importer's)
        "min_item_separation": req.distance + SLACK,
        "items": items,
        "strip_height": height,
    }))
    .context("building the strip")?;
    let mut cde = DEFAULT_SPARROW_CONFIG.cde_config;
    if let Some(limits) = req.poles {
        cde.item_surrogate_config.n_pole_limits = limits;
    }
    let c = &DEFAULT_SPARROW_CONFIG;
    let importer = if req.keep_notches {
        Importer::new(cde, None, None)
    } else {
        Importer::new(cde, c.poly_simpl_tolerance, c.narrow_concavity_cutoff_ratio)
    };
    jagua_rs::probs::spp::io::import_instance(&importer, &ext)
}

/// The separator for pushing one copy in: a lighter search than sparrow's exploration (a push that fails costs this).
fn push_config(workers: usize, iters: usize) -> SeparatorConfig {
    let mut c = separator_config(workers);
    c.iter_no_imprv_limit = iters;
    c.strike_limit = 2;
    c
}

thread_local! {
    /// The last parts read in (a few: passes may turn parts in other steps), by what they were read from: later passes
    /// on the same export skip reading them again.
    static PARTS: std::cell::RefCell<Vec<(u64, SPInstance)>> = const { std::cell::RefCell::new(Vec::new()) };
}

fn cached_instance(req: &Request, copies: &[u64], height: f64) -> Result<SPInstance> {
    use std::hash::{Hash, Hasher};
    let mut h = std::collections::hash_map::DefaultHasher::new();
    serde_json::to_string(&(&req.parts.iter().map(|p| (&p.outline, &p.angles, p.flip, p.copies)).collect::<Vec<_>>(), req.distance, height, req.poles, req.keep_notches))?
        .hash(&mut h);
    let key = h.finish();
    if let Some(hit) = PARTS.with(|c| c.borrow().iter().find(|(k, _)| *k == key).map(|(_, i)| i.clone())) {
        return Ok(hit);
    }
    let fresh = instance(req, copies, height)?;
    PARTS.with(|c| {
        let mut c = c.borrow_mut();
        if c.len() >= 3 {
            c.remove(0);
        }
        c.push((key, fresh.clone()));
    });
    Ok(fresh)
}

fn separator_config(workers: usize) -> SeparatorConfig {
    let mut c = DEFAULT_SPARROW_CONFIG.expl_cfg.separator_config;
    c.n_workers = workers.max(1);
    c.log_level = log::Level::Trace;
    c
}

fn until(deadline: Instant) -> BasicTerminator {
    let mut t = BasicTerminator::new();
    t.new_timeout(deadline.saturating_duration_since(Instant::now()));
    t
}

/// One sheet `length` long, filled from the copies in `instance`: first every copy that finds a clear spot (biggest
/// first, sparrow's order), then the ones left over, each pushed in by sparrow's separator, which moves the parts
/// apart again or gives up (the copy is then left for a later sheet). `effort`: how many failed pushes in a row end it.
/// Items from `zones` on are no-go zones: they are put in first and stay put.
#[allow(clippy::too_many_arguments)]
fn fill_sheet(instance: &SPInstance, zones: usize, length: f32, samples: usize, effort: usize, iters: usize, workers: usize, rng: &mut Xoshiro256PlusPlus, deadline: Instant, watch: &mut Watch) -> Result<SPProblem> {
    let mut prob = SPProblem::new(instance.clone())?;
    prob.change_strip_width(length)?;
    zones::place(&mut prob, zones);
    let zoned = zones < instance.items.len();
    let key = |id: &usize| {
        let shape = instance.item(*id).shape_cd();
        std::cmp::Reverse(OrderedFloat(shape.surrogate().convex_hull_area * shape.diameter()))
    };
    let mut order: Vec<usize> = (0..zones).collect();
    order.sort_by_cached_key(key);
    let order: Vec<usize> = order.into_iter().flat_map(|id| std::iter::repeat_n(id, instance.items[id].1)).collect();
    let mut rest = Vec::new();
    let bbox = prob.layout().container().outer_cd().bbox();
    let sheet_area = bbox.width() * bbox.height();
    let mut used: f32 = prob.layout().placed_items().values().map(|pi| pi.item().shape_cd().area()).sum(); // (the zones)
    let mut sample_config = LBF_SAMPLE_CONFIG;
    sample_config.n_container_samples = samples;
    for idx in order {
        let item = instance.item(idx);
        if item.shape_cd().area() > sheet_area - used {
            rest.push(idx);
            continue;
        }
        let (best, _) = search_placement(prob.layout(), item, None, LBFEvaluator::new(prob.layout(), item), sample_config, rng);
        match best {
            Some((d_transf, SampleEval::Clear { .. })) => {
                prob.place_item(SPPlacement { item_idx: idx, d_transf });
                used += item.shape_cd().area();
                if watch.due() {
                    watch.show(&prob.save(), "place", None);
                }
            }
            _ => rest.push(idx),
        }
    }
    let mut fails = 0;
    for idx in rest {
        if fails >= effort || Instant::now() >= deadline {
            break;
        }
        let item = instance.item(idx);
        let used: f32 = prob.layout().placed_items().values().map(|pi| pi.item().shape_cd().area()).sum();
        if item.shape_cd().area() > (sheet_area - used) * 0.97 {
            continue; // no room, whatever the separator does
        }
        let Some(sampler) = UniformBBoxSampler::new(bbox, item, bbox) else { continue };
        let saved = prob.save();
        let part = Some(item.external_id() as usize);
        prob.place_item(SPPlacement { item_idx: idx, d_transf: sampler.sample(rng) });
        if watch.due() {
            watch.show(&prob.save(), "push", part);
        }
        let clear = if zoned {
            zones::separate(&mut prob, zones, iters, rng, &until(deadline), &mut Seen { watch, stage: "push", part })
        } else {
            let mut sep = Separator::new(prob, Xoshiro256PlusPlus::seed_from_u64(rng.next_u64()), push_config(workers, iters));
            sep.separate(&until(deadline), &mut Seen { watch, stage: "push", part });
            let clear = sep.ct.get_total_loss() == 0.0;
            prob = sep.prob;
            clear
        };
        if clear {
            fails = 0;
        } else {
            prob.restore(&saved);
            fails += 1;
            if watch.sink.is_some() {
                watch.show(&saved, "gave up", part);
            }
        }
    }
    Ok(prob)
}

/// The last sheet pressed towards x = 0: the strip is cut to the rightmost part, then shortened step by step, each step
/// followed by sparrow's separator (as light as a push: `iters`); a step that can't be separated is undone and halved.
/// `tries`: failed steps allowed.
fn press_left(mut prob: SPProblem, tries: usize, iters: usize, workers: usize, rng: &mut Xoshiro256PlusPlus, deadline: Instant, watch: &mut Watch) -> Result<SPSolution> {
    prob.fit_strip()?;
    let mut best = prob.save();
    let mut sep = Separator::new(prob, Xoshiro256PlusPlus::seed_from_u64(rng.next_u64()), push_config(workers, iters));
    let mut step = 0.08;
    let mut fails = 0;
    while fails < tries && step >= 0.002 && Instant::now() < deadline {
        sep.rollback(&best, None);
        // the parts right of the middle move left by the cut, so they overlap the others until separated
        if sep.change_strip_width(best.strip_width() * (1.0 - step), None).is_err() {
            break;
        }
        sep.separate(&until(deadline), &mut Seen { watch, stage: "press", part: None });
        if sep.ct.get_total_loss() == 0.0 {
            best = sep.prob.save();
            if watch.due() {
                watch.show(&best, "press", None);
            }
        } else {
            step /= 2.0;
            fails += 1;
        }
    }
    Ok(best)
}

/// How far right the copies' outlines reach, in strip coordinates.
fn rightmost(these: &[Placed], parts: &[Part]) -> f64 {
    these.iter().map(|p| parts[p.part].outline.iter().map(|q| transform(p, q[0], q[1]).0).fold(f64::MIN, f64::max)).fold(0.0, f64::max)
}

/// The copies in a sheet's solution, as jagua-rs exports them (without the no-go zones, numbered after the parts).
fn placed(prob_solution: &SPSolution, parts: &[Part]) -> Vec<Placed> {
    let out = jagua_rs::probs::spp::io::export(prob_solution, *sparrow::EPOCH);
    out.layout
        .placed_items
        .iter()
        .filter(|pi| (pi.item_id as usize) < parts.len())
        .map(|pi| Placed {
            part: pi.item_id as usize,
            reflected: pi.transformation.reflected,
            rotation: pi.transformation.rotation as f64,
            tx: pi.transformation.translation.0 as f64,
            ty: pi.transformation.translation.1 as f64,
        })
        .collect()
}

/// Fills sheets one by one until every copy is placed. `effort` sets how hard each sheet is filled; the last sheet
/// is then pressed towards x = 0 for `compress` seconds, to leave a clean strip. `seconds` only caps the whole.
pub fn solve(req: &Request) -> Result<Answer> {
    solve_watching(req, None)
}

/// `solve`, with frames of it working sent to `frames` (`Frame`): the same layout for the same request and seed, as
/// frames only read the state (but take time, so a `seconds` cap may cut it shorter).
pub fn solve_watching(req: &Request, frames: Option<&mut dyn FnMut(&Frame)>) -> Result<Answer> {
    if req.parts.is_empty() {
        bail!("no parts");
    }
    let separation = req.distance + SLACK;
    // The strip's container shrinks by half the separation and parts grow by as much: a part's real outline stays a
    // whole separation from the container's edge. The container starts `inset` in from the sheet's edge so that it is
    // the margin (plus half the slack) there.
    let inset = req.sheet.margin + SLACK / 2.0 - separation;
    let length = req.sheet.width - 2.0 * inset;
    let height = req.sheet.height - 2.0 * inset;
    let start = Instant::now();
    let deadline = start + Duration::from_secs_f64(req.seconds.max(0.0));
    let mut rng = Xoshiro256PlusPlus::seed_from_u64(req.seed);
    let mut left: Vec<u64> = req.parts.iter().map(|p| p.copies).collect();
    let mut placements = Vec::new();
    let mut rounds = Vec::new();
    let mut sheet = 0;
    let mut watch = Watch { sink: frames, parts: &req.parts, every: Duration::from_secs_f64(req.frame_ms.max(0.0) / 1000.0), last: None, done: Vec::new(), sheet: 0, inset };
    // The parts are read once (their outlines simplified, their diameters and poles worked out); each sheet's instance
    // shares them, with the copies still left.
    let all = cached_instance(req, &left, height)?;
    // For the bound: each part's area. Parts don't overlap and stay inside the margins, so the copies left need at
    // least their area of sheet: past what the best layout has left (its full sheets and its last one's width), this
    // pass can't beat it, whatever the sheets still to come.
    let areas: Vec<f64> = req.parts.iter().map(|p| {
        let n = p.outline.len();
        (0..n).map(|i| p.outline[i][0] * p.outline[(i + 1) % n][1] - p.outline[(i + 1) % n][0] * p.outline[i][1]).sum::<f64>().abs() / 2.0
    }).collect();
    let (inside_w, inside_h) = (req.sheet.width - 2.0 * req.sheet.margin, req.sheet.height - 2.0 * req.sheet.margin);
    let mut cut = false;
    // (the sheets after the last one with zones of its own are all the same)
    let same_from = req.keep_out.iter().filter_map(|k| k.sheet).map(|s| s + 1).max().unwrap_or(0);
    while left.iter().any(|&c| c > 0) && req.max_sheets.is_none_or(|most| sheet < most) {
        if let Some(b) = req.bound {
            let need: f64 = left.iter().zip(&areas).map(|(&c, a)| c as f64 * a).sum();
            // (a zone on the last sheet is not taken off: the bound is only weaker for it)
            let zoned: f64 = (sheet..b.sheets.saturating_sub(1)).filter_map(|s| zones::on(&req.keep_out, s)).map(|k| k.area).sum();
            let room = (b.sheets as f64 - 1.0 - sheet as f64) * inside_w * inside_h + (b.right - req.sheet.margin).max(0.0) * inside_h - zoned;
            if need > room {
                cut = true;
                break;
            }
        }
        let t0 = Instant::now();
        let mut items: Vec<_> = all.items.iter().map(|(item, _)| (item.clone(), left[item.external_id() as usize] as usize)).collect();
        let n_parts: usize = items.iter().map(|(_, n)| n).sum();
        let first_zone = items.len();
        if let Some(k) = zones::on(&req.keep_out, sheet) {
            // (external ids after the parts': `placed` goes by them)
            items.extend(zones::items(k, first_zone, req.parts.len(), inset)?.into_iter().map(|item| (item, 1)));
        }
        let zoned = first_zone < items.len();
        let inst = SPInstance::new(items, all.base_strip);
        watch.sheet = sheet;
        let prob = fill_sheet(&inst, first_zone, length as f32, req.samples, req.effort, req.iters, req.workers, &mut rng, deadline, &mut watch)?;
        let mut solution = prob.save();
        let mut press = None;
        let in_it = if zoned { zones::n_parts(&prob, first_zone) } else { prob.n_placed_items() };
        if in_it == 0 && sheet < same_from {
            sheet += 1; // its zones leave no room: a later sheet may have some
            continue;
        }
        if in_it == 0 {
            break; // nothing fits on a sheet: leave the rest unplaced
        }
        if in_it == n_parts && req.compress > 0 {
            // the last sheet: pressed towards x = 0, for a clean strip at the right
            let (before, t1) = (rightmost(&placed(&solution, &req.parts), &req.parts), Instant::now());
            solution = if zoned {
                zones::press_left(prob, first_zone, req.compress, req.iters, &mut rng, deadline, &mut watch)?
            } else {
                press_left(prob, req.compress, req.iters, req.workers, &mut rng, deadline, &mut watch)?
            };
            press = Some((before + inset, t1.elapsed().as_secs_f64()));
        }
        let these = placed(&solution, &req.parts);
        for p in &these {
            placements.push(to_layout(p, &req.parts[p.part], sheet, inset));
            left[p.part] -= 1;
        }
        if watch.sink.is_some() {
            watch.done = placements.clone();
        }
        let right = rightmost(&these, &req.parts);
        rounds.push(Round { parts: n_parts, placed: these.len(), strip: right, seconds: t0.elapsed().as_secs_f64(), press });
        sheet += 1;
    }
    let unplaced = if cut { Vec::new() } else { left.iter().enumerate().flat_map(|(i, &c)| std::iter::repeat_n(i, c as usize)).collect() };
    // (sheets passed over at the end, with nothing on them, don't count)
    let sheet = if cut { sheet } else { placements.iter().map(|p: &Placement| p.sheet + 1).max().unwrap_or(0) };
    Ok(Answer { sheets: sheet, placements, unplaced, rounds, cut })
}

/// The browser's entry: a request as JSON in, the answer as JSON out (an error as a thrown string).
#[cfg(target_arch = "wasm32")]
#[wasm_bindgen::prelude::wasm_bindgen]
pub fn solve_json(request: &str) -> Result<String, wasm_bindgen::JsValue> {
    let req: Request = serde_json::from_str(request).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))?;
    let answer = solve(&req).map_err(|e| wasm_bindgen::JsValue::from_str(&format!("{e:#}")))?;
    serde_json::to_string(&answer).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))
}

/// `solve_json`, calling `frame` with each `Frame` as JSON while it works (watching it work).
#[cfg(target_arch = "wasm32")]
#[wasm_bindgen::prelude::wasm_bindgen]
pub fn solve_json_watch(request: &str, frame: &js_sys::Function) -> Result<String, wasm_bindgen::JsValue> {
    let req: Request = serde_json::from_str(request).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))?;
    let mut sink = |f: &Frame| {
        if let Ok(text) = serde_json::to_string(f) {
            let _ = frame.call1(&wasm_bindgen::JsValue::NULL, &wasm_bindgen::JsValue::from_str(&text));
        }
    };
    let answer = solve_watching(&req, Some(&mut sink)).map_err(|e| wasm_bindgen::JsValue::from_str(&format!("{e:#}")))?;
    serde_json::to_string(&answer).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))
}

/// `fill` for JavaScript: a `FillRequest` as JSON in, the `Filled` list as JSON out.
#[cfg(target_arch = "wasm32")]
#[wasm_bindgen::prelude::wasm_bindgen]
pub fn fill_json(request: &str) -> Result<String, wasm_bindgen::JsValue> {
    let req: FillRequest = serde_json::from_str(request).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))?;
    let filled = fill(&req).map_err(|e| wasm_bindgen::JsValue::from_str(&format!("{e:#}")))?;
    serde_json::to_string(&filled).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))
}

/// `fill_json`, calling `frame` with each `FillFrame` as JSON while it works (watching it work).
#[cfg(target_arch = "wasm32")]
#[wasm_bindgen::prelude::wasm_bindgen]
pub fn fill_json_watch(request: &str, frame: &js_sys::Function) -> Result<String, wasm_bindgen::JsValue> {
    let req: FillRequest = serde_json::from_str(request).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))?;
    let mut sink = |f: &FillFrame| {
        if let Ok(text) = serde_json::to_string(f) {
            let _ = frame.call1(&wasm_bindgen::JsValue::NULL, &wasm_bindgen::JsValue::from_str(&text));
        }
    };
    let filled = fill_watching(&req, Some(&mut sink)).map_err(|e| wasm_bindgen::JsValue::from_str(&format!("{e:#}")))?;
    serde_json::to_string(&filled).map_err(|e| wasm_bindgen::JsValue::from_str(&e.to_string()))
}
