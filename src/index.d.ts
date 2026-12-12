// Types for nest-pack's ES modules (index.js).

export type Spline = { degree: number; knots: number[]; points: number[]; weights?: number[]; periodic?: boolean };
/** Flat x, y, edge triples: edge 0 (straight), a bulge (arc), or a B-spline. */
export type Loop = (number | Spline)[];

export interface Sheet { width: number; height: number; margin: number }
export interface Settings { sheet: Sheet; distance: number; grain?: string; keepOut?: Zone[]; maxSheets?: number; [key: string]: unknown }
/** "nest-layout 4": a no-go zone, in sheet coordinates (no part in it, or closer than the distance; its holes are free).
 * sheet: one or a list, from 0; left out: every sheet. */
export interface Zone { sheet?: number | number[]; outline: Loop; holes?: Loop[] }
export interface Part {
    id: string;
    copies: number;
    w: number;
    h: number;
    t?: number;
    up: "fixed" | "any";
    angles?: number[];
    check: string;
    outline: Loop;
    holes?: Loop[];
}
export interface ExportData { format: "nest-layout 3" | "nest-layout 4"; units: "mm"; settings: Settings; parts: Part[] }

export interface Placement {
    id: string;
    copy: number;
    sheet: number;
    x: number;
    y: number;
    angle: number;
    flip?: boolean;
    check: string;
}
/** What Sheet layout's "Layout" parameter takes, as JSON. */
export interface Layout { settings: Settings; placements: Placement[] }

/** A polygon point: b is the bulge of the piece starting here (0 straight). */
export interface Point { x: number; y: number; b: number }
export interface Loops { outline: Point[]; holes: Point[][] }

/** Being deprecated: new features write FORMAT_ZONES ("nest-layout 4"). Still read. */
export const FORMAT: "nest-layout 3";
/** FORMAT plus no-go zones (settings.keepOut) and a limit on the sheets (settings.maxSheets). */
export const FORMAT_ZONES: "nest-layout 4";
export const MAX_COPIES: number;
export const COARSE: number;
export const DENSE: number;
export const MAX_LAYOUT_TEXT: number;
export const QUIET: number;
export const LEVELS: number[];
export const EARLIER_SHEETS: number;

export function parseExport(text: string | object): { data: ExportData; error?: undefined } | { data?: undefined; error: string };
export function partLoops(part: Part, kind?: "coarse" | "dense" | number): Loops;
export function sampleLoops(part: Part, count?: number): { outline: { x: number; y: number }[]; holes: { x: number; y: number }[][] };
export function mirrorLoop(loop: Point[], w: number): Point[];
export function loopPolygon(loop: Loop, options?: { tol?: number; keepArcs?: boolean; hole?: boolean }): Point[];
export function splineAt(spline: Spline, u: number): { x: number; y: number };
export function allowedAngles(part: Part): number[];
export function angleAllowed(part: Part, angle: number): boolean;

export interface PlacedPart {
    id: string;
    copy: number;
    sheet: number;
    angle: number;
    flip: boolean;
    x: number;
    y: number;
    outline: Point[];
    holes: Point[][];
    box: { x0: number; y0: number; x1: number; y1: number };
}
export interface CheckResult { problems: string[]; placed: PlacedPart[]; missing: { id: string; count: number }[] }
export function checkLayout(data: ExportData, layout: Layout | Placement[], minGap?: number): CheckResult;
/** The last sheet's use: `covered` 0..1 of the area inside the margins (outlines, holes included); parts sit left, so
 * `free` mm is left at the right and `used` is 0..1 of the width inside the margins. `efficiency` 0..1 is the whole
 * layout's: all outlines (holes included) over the sheet area used, the earlier sheets inside their margins and the
 * last one up to its rightmost part (the free strip is offcut, not waste). */
export function lastSheetUse(data: ExportData, placed: CheckResult["placed"]): { sheet: number; covered: number; used: number; free: number; efficiency: number } | null;
export function place(loop: Point[], angle: number, x: number, y: number, flip?: boolean, w?: number): Point[];
export function gap(a: { outline: Point[]; holes: Point[][] }, b: { outline: Point[]; holes: Point[][] }, limit?: number): number;
/** The same as gap(), by comparing every piece with every piece: slow, for tests. */
export function gapEveryPiece(a: { outline: Point[]; holes: Point[][] }, b: { outline: Point[]; holes: Point[][] }): number;
export function area(loop: Point[]): number;
export function box(loop: Point[]): { x0: number; y0: number; x1: number; y1: number };
export function svg(data: ExportData, placed: PlacedPart[], sheets: number, from?: number): string;
/** A frame of startNesting's onFrame as one <svg>: overlapping parts get class "hot", where they overlap class "clash". */
export function frameSvg(data: ExportData, frame: Frame): string;

export interface Best {
    layout: Layout;
    sheets: number;
    tries: number;
    tooBig: string[];
    /** Not part of the stable API: which engine gave it ("sparrow"), or the fallback packer's tolerance. */
    engine?: string;
    tolerance?: number;
}
export interface Progress { tries: number; rejected: number }
export function pack(
    data: ExportData,
    options?: {
        onBest?: (best: Best) => void;
        onProgress?: (progress: Progress) => void;
        quietMs?: number;
        maxTries?: number;
        /** Fixes the order of tries. Default: the export data, so the same export runs the same way. */
        seed?: number | string;
        /** How much the earlier sheets' widths count against the last sheet's (default EARLIER_SHEETS, 0.1; 1: SVGnest). */
        earlierSheets?: number;
        shouldStop?: () => boolean;
        /** As startNesting's. */
        partsInHoles?: boolean;
        /** For the fallback packer only, as earlierSheets. */
        levels?: number[];
        tolerance?: number;
        nfp?: (a: { x: number; y: number }[], b: { x: number; y: number }[]) => Promise<{ x: number; y: number }[][] | null>;
    }
): Promise<{ best: { layout: Layout; sheets: number } | null; tries: number; tooBig: string[]; none: boolean }>;

export interface NestResult {
    layout: Layout | null;
    sheets: number;
    tooBig: string[];
    tries: number;
    /** stop() ended it. */
    stopped: boolean;
    /** No part fits on the sheet. */
    none: boolean;
}
/** The host API's version (API.md). */
export const API_VERSION: 1;
/**
 * A watched pass right now (startNesting's onFrame): the sheets done and the one being filled. Its parts may overlap
 * while they are moved apart, so it is for showing only, never a layout for Onshape. stage: "place" (copies put where
 * they fit), "push" (a copy pushed in, the others moved aside), "gave up" (that copy waits for a later sheet),
 * "press" (the last sheet pressed towards x = 0), and with partsInHoles "fill" (part went in a hole) and "full" (no room
 * left for it); part: the id being pushed in or given up on.
 */
export interface Frame {
    pass: number;
    sheet: number;
    stage: "place" | "push" | "gave up" | "press" | "fill" | "full";
    part: string | null;
    layout: Layout;
    /** With "fill" and "full" (partsInHoles): whose hole, which copy of it, and how many parts are in it so far. */
    host?: string;
    copy?: number;
    inside?: number;
}
export interface NestOptions {
    onBest?: (best: Best) => void;
    onProgress?: (progress: Progress) => void;
    /**
     * Watch it work: frames of one pass at a time, worked out by one helper while the others pack as they would (with
     * no helper, every pass, one at a time). Left out where canWatch() is false.
     */
    onFrame?: (frame: Frame) => void;
    /** Whether frames come from the start (default true when onFrame is given); the run's watch(on) changes it. */
    watching?: boolean;
    quietMs?: number;
    /** Same seed + data + nest-pack version: the same run. */
    seed?: number | string;
    /** Workers in all (default: the cores but one, at least 2). Hosts that share the page should use fewer. */
    workers?: number;
    /** @deprecated Use workers (this plus 1). */
    helpers?: number;
    /** A Worker of nest-pack's one worker file ("nest-pack/worker"), for hosts whose bundler builds workers itself. */
    createWorker?: () => Worker;
    /**
     * Put small parts in big parts' holes before packing (sparrow engine; SVGnest's packer ignores it): the holes are
     * filled first, and a part with parts in its holes is packed as one. Default false.
     */
    partsInHoles?: boolean;
}
/** Whether startNesting's onFrame can run here (it needs WebAssembly). */
export function canWatch(): boolean;
export function startNesting(data: ExportData, options?: NestOptions): { done: Promise<NestResult>; stop(): void; watch(on: boolean): void };
