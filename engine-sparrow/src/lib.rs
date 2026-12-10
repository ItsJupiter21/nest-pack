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
use jagua_rs::io::import::Importer;
use jagua_rs::probs::spp::io::ext_repr::ExtSPInstance;
use rand::SeedableRng;
use rand::rngs::Xoshiro256PlusPlus;
use serde::{Deserialize, Serialize};
use sparrow::config::DEFAULT_SPARROW_CONFIG;
use sparrow::optimizer::optimize;
use sparrow::util::listener::DummySolListener;
use sparrow::util::terminator::BasicTerminator;
use std::time::Duration;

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
    /// Time for all of it.
    pub seconds: f64,
    pub seed: u64,
    /// sparrow's separator workers (rayon); 1 in a browser worker.
    #[serde(default = "one")]
    pub workers: usize,
}
fn one() -> usize {
    1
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
}

#[derive(Serialize, Clone, Debug)]
pub struct Answer {
    pub sheets: usize,
    pub placements: Vec<Placement>,
    /// Copies left over (one entry per copy): parts no sheet could take.
    pub unplaced: Vec<usize>,
    pub rounds: Vec<Round>,
}

/// A placed copy from jagua-rs: its part, mirror across the x axis, turn (degrees), move, in strip coordinates.
struct Placed {
    part: usize,
    reflected: bool,
    rotation: f64,
    tx: f64,
    ty: f64,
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
fn to_layout(p: &Placed, part: &Part, sheet: usize, inset: f64) -> Placement {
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

/// Packs the given copies as one strip `height` high; gives the placed copies and the strip's length.
fn strip(req: &Request, copies: &[u64], height: f64, seconds: f64, seed: u64) -> Result<(Vec<Placed>, f64)> {
    let separation = req.distance + SLACK;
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
        "min_item_separation": separation,
        "items": items,
        "strip_height": height,
    }))
    .context("building the strip")?;
    let mut config = DEFAULT_SPARROW_CONFIG;
    config.expl_cfg.separator_config.n_workers = req.workers;
    config.cmpr_cfg.separator_config.n_workers = req.workers;
    config.expl_cfg.time_limit = Duration::from_secs_f64(seconds * 0.8);
    config.cmpr_cfg.time_limit = Duration::from_secs_f64(seconds * 0.2);
    let importer = Importer::new(config.cde_config, config.poly_simpl_tolerance, config.narrow_concavity_cutoff_ratio);
    let instance = jagua_rs::probs::spp::io::import_instance(&importer, &ext)?;
    let rng = Xoshiro256PlusPlus::seed_from_u64(seed);
    let solution = optimize(
        instance,
        rng,
        &mut DummySolListener,
        &mut BasicTerminator::new(),
        &config.expl_cfg,
        &config.cmpr_cfg,
        None,
    )?;
    let out = jagua_rs::probs::spp::io::export(&solution, *sparrow::EPOCH);
    let placed = out
        .layout
        .placed_items
        .iter()
        .map(|pi| Placed {
            part: pi.item_id as usize,
            reflected: pi.transformation.reflected,
            rotation: pi.transformation.rotation as f64,
            tx: pi.transformation.translation.0 as f64,
            ty: pi.transformation.translation.1 as f64,
        })
        .collect();
    Ok((placed, out.strip_width as f64))
}

/// Fills sheets in rounds until every copy is placed or the time is up.
pub fn solve(req: &Request) -> Result<Answer> {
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
    let area = |p: &Part| {
        let n = p.outline.len();
        (0..n)
            .map(|i| {
                let (a, b) = (p.outline[i], p.outline[(i + 1) % n]);
                a[0] * b[1] - b[0] * a[1]
            })
            .sum::<f64>()
            .abs()
            / 2.0
    };
    let start = std::time::Instant::now();
    let mut left: Vec<u64> = req.parts.iter().map(|p| p.copies).collect();
    let mut placements = Vec::new();
    let mut rounds = Vec::new();
    let mut sheet = 0;
    while left.iter().any(|&c| c > 0) {
        let spent = start.elapsed().as_secs_f64();
        let time_left = req.seconds - spent;
        if time_left <= 0.0 {
            break;
        }
        // time for this round: the share of the sheets still to fill (a guess from the area, at 60% use)
        let todo: f64 = req.parts.iter().zip(&left).map(|(p, &c)| area(p) * c as f64).sum();
        let sheets_left = (todo / (length * height * 0.6)).ceil().max(1.0);
        let budget = (time_left / sheets_left).max(0.5).min(time_left);
        let t0 = std::time::Instant::now();
        let (placed, strip_length) = strip(req, &left, height, budget, req.seed.wrapping_add(sheet as u64))?;
        let n_parts = left.iter().sum::<u64>() as usize;
        let last = strip_length <= length + 1e-6;
        let mut taken = 0;
        for p in &placed {
            let part = &req.parts[p.part];
            let right = part.outline.iter().map(|q| transform(p, q[0], q[1]).0).fold(f64::MIN, f64::max);
            if last || right <= length - separation + 1e-6 {
                placements.push(to_layout(p, part, sheet, inset));
                left[p.part] -= 1;
                taken += 1;
            }
        }
        rounds.push(Round { parts: n_parts, placed: taken, strip: strip_length, seconds: t0.elapsed().as_secs_f64() });
        if taken == 0 {
            break; // nothing fits on a sheet: leave the rest unplaced
        }
        sheet += 1;
    }
    let unplaced = left.iter().enumerate().flat_map(|(i, &c)| std::iter::repeat_n(i, c as usize)).collect();
    Ok(Answer { sheets: sheet, placements, unplaced, rounds })
}
