//! No-go zones (nest-layout 4's `settings.keepOut`): each is put on the sheet as a placed item that never moves, so
//! sparrow's search and its overlap measure keep the parts off them like off any other part. sparrow's own `Separator`
//! would move them too: `separate` is its algorithm (one worker) with the zones left where they are.

use crate::{Seen, Watch, push_config};
use anyhow::Result;
use jagua_rs::Instant;
use jagua_rs::entities::{Item, PItemKey};
use jagua_rs::geometry::fail_fast::SPSurrogateConfig;
use jagua_rs::geometry::geo_enums::RotationRange;
use jagua_rs::geometry::primitives::{Point, SPolygon};
use jagua_rs::geometry::shape_modification::{ShapeModifyConfig, ShapeModifyMode};
use jagua_rs::geometry::{AllowedOrientations, DTransformation, OriginalShape};
use jagua_rs::probs::spp::entities::{SPPlacement, SPProblem, SPSolution};
use rand::prelude::SliceRandom;
use rand::rngs::Xoshiro256PlusPlus;
use serde::Deserialize;
use sparrow::config::DEFAULT_SPARROW_CONFIG;
use sparrow::eval::sep_evaluator::SeparationEvaluator;
use sparrow::quantify::tracker::CollisionTracker;
use sparrow::sample::search::search_placement;
use sparrow::util::listener::{ReportType, SolutionListener};
use sparrow::util::terminator::Terminator;
use std::cell::RefCell;
use std::sync::Arc;

/// A sheet's zones, in sheet coordinates.
#[derive(Deserialize, Clone, Debug)]
pub struct KeepOut {
    /// The sheet (from 0); None: every sheet without one of its own.
    pub sheet: Option<usize>,
    /// Simple polygons that don't overlap, grown as the parts are: by half the distance between parts and `SLACK`.
    pub pieces: Vec<Vec<[f64; 2]>>,
    /// mm² of the sheet inside its margins they cover.
    pub area: f64,
}

/// The zones on a sheet.
pub fn on(all: &[KeepOut], sheet: usize) -> Option<&KeepOut> {
    all.iter().find(|k| k.sheet == Some(sheet)).or_else(|| all.iter().find(|k| k.sheet.is_none()))
}

/// Their fail-fast poles: as many as sparrow's parts have, since the overlap measure goes by them.
const POLES: [(usize, f32); 3] = [(64, 0.0), (16, 0.8), (8, 0.9)];

thread_local! {
    /// The last zones read in (later passes have the same ones).
    static READ: RefCell<Vec<(u64, Vec<Arc<Item>>)>> = const { RefCell::new(Vec::new()) };
}

/// The zones as items, numbered from `first` (and outside from `id`), in strip coordinates (the sheet's less `inset`).
pub fn items(zones: &KeepOut, first: usize, id: usize, inset: f64) -> Result<Vec<Arc<Item>>> {
    use std::hash::{Hash, Hasher};
    let mut h = std::collections::hash_map::DefaultHasher::new();
    (first, id, inset.to_bits()).hash(&mut h);
    for piece in &zones.pieces {
        piece.len().hash(&mut h);
        piece.iter().for_each(|p| (p[0].to_bits(), p[1].to_bits()).hash(&mut h));
    }
    let key = h.finish();
    if let Some(hit) = READ.with(|r| r.borrow().iter().find(|(k, _)| *k == key).map(|(_, i)| i.clone())) {
        return Ok(hit);
    }
    let config = SPSurrogateConfig { n_pole_limits: POLES, ..DEFAULT_SPARROW_CONFIG.cde_config.item_surrogate_config };
    let fresh = zones
        .pieces
        .iter()
        .enumerate()
        .map(|(k, piece)| {
            let shape = SPolygon::new(piece.iter().map(|p| Point((p[0] - inset) as f32, (p[1] - inset) as f32)).collect())?;
            let shape = OriginalShape {
                shape,
                pre_transform: DTransformation::empty(),
                modify_mode: ShapeModifyMode::Inflate,
                modify_config: ShapeModifyConfig { offset: None, simplify_tolerance: None, narrow_concavity_cutoff: None },
            };
            Ok(Arc::new(Item::new(first + k, (id + k) as u64, shape, AllowedOrientations::new(RotationRange::None, vec![])?, None, config)?))
        })
        .collect::<Result<Vec<_>>>()?;
    READ.with(|r| {
        let mut r = r.borrow_mut();
        if r.len() >= 8 {
            r.remove(0);
        }
        r.push((key, fresh.clone()));
    });
    Ok(fresh)
}

/// Puts the zones (the instance's items from `first` on) where they are.
pub fn place(prob: &mut SPProblem, first: usize) {
    for item_idx in first..prob.instance().items.len() {
        prob.place_item(SPPlacement { item_idx, d_transf: DTransformation::empty() });
    }
}

/// A tracker of the parts' overlaps; what the zones do to each other and to the strip's end doesn't count.
fn tracker(prob: &SPProblem, first: usize) -> CollisionTracker {
    let layout = prob.layout();
    let mut ct = CollisionTracker::new(layout);
    let fixed: Vec<usize> = layout.placed_items().iter().filter(|(_, pi)| pi.item().idx() >= first).map(|(pk, _)| ct.pk_idx_map[pk]).collect();
    for (n, &i) in fixed.iter().enumerate() {
        ct.container_collisions[i].loss = 0.0;
        for &j in &fixed[n..] {
            ct.pair_collisions[(i, j)].loss = 0.0;
        }
    }
    ct
}

/// Moves overlapping parts apart, as sparrow's `Separator::separate` with one worker, the items from `first` on staying
/// put. True when nothing overlaps any more; `prob` is then that state, else the one with the least overlap.
pub fn separate(prob: &mut SPProblem, first: usize, iters: usize, rng: &mut Xoshiro256PlusPlus, term: &impl Terminator, listener: &mut impl SolutionListener) -> bool {
    let config = push_config(1, iters);
    let mut ct = tracker(prob, first);
    let mut min_loss = ct.get_total_loss();
    let mut best = (prob.save(), ct.clone());
    let mut strikes = 0;
    while min_loss > 0.0 && strikes < config.strike_limit && !term.kill() {
        let initial = ct.get_total_loss();
        let mut idle = 0;
        while idle < config.iter_no_imprv_limit {
            let mut hit: Vec<PItemKey> = prob.layout().placed_items().iter().filter(|(pk, pi)| pi.item().idx() < first && ct.get_loss(*pk) > 0.0).map(|(pk, _)| pk).collect();
            hit.shuffle(rng);
            for pk in hit {
                if ct.get_loss(pk) == 0.0 {
                    continue; // clear by now: another part moved away
                }
                let item = prob.layout().placed_items()[pk].item();
                let evaluator = SeparationEvaluator::new(prob.layout(), item, pk, &ct);
                let (found, _) = search_placement(prob.layout(), item, Some(pk), evaluator, config.sample_config, rng);
                let Some((d_transf, _)) = found else { continue };
                let item_idx = prob.remove_item(pk).item_idx;
                let moved = prob.place_item(SPPlacement { d_transf, item_idx });
                ct.register_item_move(prob.layout(), pk, moved);
            }
            let loss = ct.get_total_loss();
            if loss == 0.0 {
                return true;
            }
            if loss < min_loss {
                listener.report(ReportType::ExplImproving, &prob.save());
                if loss < min_loss * 0.98 {
                    idle = 0;
                }
                best = (prob.save(), ct.clone());
                min_loss = loss;
            } else {
                idle += 1;
            }
            ct.update_weights();
        }
        if initial * 0.98 <= min_loss { strikes += 1 } else { strikes = 0 }
        prob.restore(&best.0);
        ct.restore_but_keep_weights(&best.1, prob.layout());
    }
    min_loss == 0.0
}

/// `press_left` for a sheet with zones: the strip gets shorter, the zones stay where they are.
#[allow(clippy::too_many_arguments)]
pub(crate) fn press_left(mut prob: SPProblem, first: usize, tries: usize, iters: usize, rng: &mut Xoshiro256PlusPlus, deadline: Instant, watch: &mut Watch) -> Result<SPSolution> {
    let shorten = |prob: &mut SPProblem, width: f32| -> Result<()> {
        prob.change_strip_width(width)?;
        // (a zone wholly past the new end has nothing to keep off any more)
        let end = prob.layout().container().outer_cd().bbox().x_max;
        let past: Vec<PItemKey> = prob.layout().placed_items().iter().filter(|(_, pi)| pi.item().idx() >= first && pi.shape().bbox().x_min >= end).map(|(pk, _)| pk).collect();
        past.into_iter().for_each(|pk| {
            prob.remove_item(pk);
        });
        Ok(())
    };
    let right = prob.layout().placed_items().values().filter(|pi| pi.item().idx() < first).map(|pi| pi.shape().bbox().x_max).fold(0.0, f32::max);
    let offset = prob.strip().shape_modify_config.offset.unwrap_or(0.0);
    let fitted = (right * 1.00001 + offset).min(prob.strip_width());
    shorten(&mut prob, fitted)?;
    let mut best = prob.save();
    let mut step = 0.08;
    let mut fails = 0;
    while fails < tries && step >= 0.002 && Instant::now() < deadline {
        prob.restore(&best);
        let (old, new) = (best.strip_width(), best.strip_width() * (1.0 - step));
        // the parts right of the middle move left by the cut, so they overlap the others until separated
        let shift: Vec<(PItemKey, DTransformation)> =
            prob.layout().placed_items().iter().filter(|(_, pi)| pi.item().idx() < first && pi.shape().centroid().0 > old / 2.0).map(|(pk, pi)| (pk, pi.d_transf())).collect();
        if shorten(&mut prob, new).is_err() {
            break;
        }
        for (pk, dt) in shift {
            let item_idx = prob.remove_item(pk).item_idx;
            prob.place_item(SPPlacement { item_idx, d_transf: dt.compose().translate((new - old, 0.0)).decompose() });
        }
        if separate(&mut prob, first, iters, rng, &crate::until(deadline), &mut Seen { watch, stage: "press", part: None }) {
            best = prob.save();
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

/// The parts among what is placed (not the zones).
pub fn n_parts(prob: &SPProblem, first: usize) -> usize {
    prob.layout().placed_items().values().filter(|pi| pi.item().idx() < first).count()
}
