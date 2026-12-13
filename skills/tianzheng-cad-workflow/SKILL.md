---
name: tianzheng-cad-workflow
description: Use when generating, editing, troubleshooting, or plotting Tianzheng T20/T30 or AutoCAD architectural CAD drawings (2D floor plans, elevations, sections, 3D BIM models, or GB/T 50001 A3 monochrome vector PDFs), or when resolving unclosed wall corners, staircase floor mismatches, T20/T30 version incompatibilities, font tofu glyphs, or GUI-blocking CAD automation.
---

# Tianzheng Universal Native Architectural CAD Workflow (v0.9.0)

## Overview

Author architectural CAD drawings with **Tianzheng T20 (`T20 V6–V10`) OR T30 + AutoCAD 2019–2025 (`R23`/`R24`/`R25`)** using ONE zero-RVA, **100% zero-prototype** native plugin that **automatically saves universal `天正8 (T8) + AC1027 + PROXYGRAPHICS=1` DWGs** (via `TchGeLib::g_nSaveTArchVer = 8` in `<5ms`, zero dialogs). All **9 native Tianzheng BIM classes** (`TDbWall`, `TDbCurtainWall` straight & curved, `TDbOpening` with 5 door/window profiles + auto wall-binding, `TDbColumn` rect/circle, `TDbRectStair`, `TDbArcStair`, `TDbSlab`, `TDbSlopeRoof`, `TDbDimension2`) are created directly via `RXClass.Create()` with **zero `unit_*.dwg` prototype dependency** and open **100% natively with identical 2D+3D across Tianzheng T8 / T2014 / T20 V1–V10 / T30 AND pure AutoCAD** — zero manual「整图导出」or「旧图转换」needed!

Drive all floor plans, 3D solids, elevations, and sections from **one validated `BuildingIR`** (`engine/building_ir.py`) compiled either into live native Tianzheng T20 (`T20NativeCompiler` + `TZAIGENPROTO` prototype cloning) or into headless universal `AC1027` 2D+3D DWGs (`UniversalFallbackCompiler` + `accoreconsole.exe`), followed by room-level visual QA and GB/T 50001 A3 monochrome vector PDF plotting.

## When to Use

- Converting reference blueprints, PDFs, or briefs into multi-floor `.dwg` suites (plans, roof, elevations, sections, 3D models) targeting **Tianzheng T20** (and upward-compatible **T30**).
- Eliminating unclosed wall corners, diagonal V-notches, extra/duplicate columns, wrong door swing directions, or mismatched 2F/3F staircases.
- Exporting publication-grade GB/T 50001 A3 monochrome vector PDF booklets (`内图框` + left `会签栏` + bottom-right `标题栏`).
- Running off-screen background CAD generation while the user works undisturbed in their foreground Tianzheng/AutoCAD GUI.

**Do NOT use** for mechanical STEP/parametric parts (use `cad`) or PCB layout.

## Primary Engine Selection Matrix (T20-First)

| Target & Environment | Recommended Engine | Output & Compatibility | GUI Touch |
|---|---|---|---|
| **Tianzheng T20 (`R23` CAD2020 or `R24` CAD2021–2024) Installed — Native Editable BIM** | `BuildingIR` -> `T20NativeCompiler` (`SideDbEngine` + `TZAIGENPROTO` prototypes or `BackgroundWorker`) | Native T20 `TDbWall`/`TDbOpening`/`TDbColumn`/`TDbStair` (`AC1027`), 100% native in **T20 AND T30**, ready for T20 `工程管理 -> 楼层表` | Zero (`bg_*` Side-DB <50ms, or hidden worker port 18925) |
| **Headless / Cross-Platform / No Live T20 Session — Universal 2D+3D** | `BuildingIR` -> `UniversalFallbackCompiler` (`engine/arch_engine.py` + `accoreconsole.exe`) | Universal `AC1027` DWG (`LWPOLYLINE` + `ARC` + per-floor ACIS `Solid3d` with automatic stairwell slab cutouts), 100% identical in **T20, T30 & pure AutoCAD** | Zero (headless, ~1.5s/sheet) |
| **GB/T 50001 A3 Monochrome Vector PDF Booklet** | `PlotEngineApi` (`TZAIPLOT` / `plot_booklet`) or `accoreconsole.exe` (`DWG To PDF.pc3` + `monochrome.ctb`) | Vector A3 PDF (`420×297mm`) with FangSong TTF & GB/T lineweights | Zero |

## Mandatory 3-Stage Engineering Discipline

### Stage 1: Single-Source-of-Truth `BuildingIR` + 30-Second Human Pre-Flight Check

Never hardcode separate coordinates for 1F, 2F, 3F, elevations, sections, and 3D models. Always build ONE `BuildingIR` first, validate topology mathematically, and show the Chinese pre-flight checklist to confirm door swings, column counts, and stair directions BEFORE generating CAD:

```python
from engine import BuildingIR, T20NativeCompiler, UniversalFallbackCompiler, sample_t20_villa_ir
import pytianzheng as tz

ir = sample_t20_villa_ir()  # or build from target blueprint
report = ir.validate()      # Checks: closed outer loops, snapped interior walls, openings on walls,
                            # zero duplicate columns, vertical elevation continuity, & 2F/3F stairwell alignment!
assert report.ok, report.summary()
print(ir.render_preflight_checklist())  # Confirm door swings & stair up/down sides in 30 seconds!
```

### Stage 2: Native T20 Compilation (`TZAIGENPROTO` + `T20NativeCompiler`) or Universal Fallback

1. **One-time T20 prototype extraction**: In Tianzheng T20, open any drawing containing one clean wall, opening, column, stair, balcony, slab, and roof, then run command **`TZAIGENPROTO`** (or `client.extract_prototypes()`). This writes `prototypes/unit_*.dwg` in native T20 `AC1027` format so Side-DB cloning works with **zero modal dialogs**.
2. **Compile from `BuildingIR`**:
   - **Native T20 path**: `T20NativeCompiler(tz.connect_t20(), strategy="side_db").compile_project(ir, out_dir, plot_pdf=True)` -> outputs per-floor `AC1027` DWGs + `楼层表_manifest.json` (import straight into T20 `工程管理 -> 楼层表` for automatic 3D building, elevations & sections!).
   - **Headless fallback path**: `UniversalFallbackCompiler().compile_project(ir, out_dir, build_pdf=True)` -> solves watertight `WallNetwork`, automatically subtracts stairwells via `floor.slab_with_stair_cutouts()`, emits **full-height 3D ACIS `Solid3d` doors (`ArchModel3D.door_3d`), 3D framed windows (`ArchModel3D.window_3d`), 3D balcony/void railings (`ArchModel3D.railing_3d`), and 3D straight/curved staircases (`ArchModel3D.curved_stair_3d` — including descending `下` flights at `Z = -prev_h .. 0` inside standalone upper/top floor DWGs!)**, and builds `00_三维总装模型.dwg` + A3 PDF booklet.

### Stage 3: Mandatory Zero-2D-Orphan 3D Completeness, CAD Color Parity & Close-Up Visual QA

Full-sheet monochrome thumbnails hide flat 2D-only doors, missing 3D descending stairs or void railings on standalone floor DWGs, wrong CAD dark-canvas layer colors, and subtle swing defects. Before claiming completion:
1. **Zero-2D-Orphan 3D Completeness Law (ALL Architectural Elements Have Real 3D Height)**:
   - **Doors & Windows**: NEVER leave empty 3D wall cutouts with only a flat 2D yellow arc on `Z=0`. Every door MUST use `ArchModel3D.door_3d()` (frame + leaves matching exact 2D swing + handles) and every window MUST use `ArchModel3D.window_3d()` (4-sided frame + mullions + transom + recessed glass).
   - **Ascending AND Descending Staircases in Standalone Floor DWGs**: Every straight or curved staircase drawn in 2D plan MUST have full 3D treads + 3D handrails/balusters (`ArchModel3D.curved_stair_3d()`). Critically, if a staircase on an upper/top floor DWG only connects **DOWN** (`下24步`, e.g., 2F double-height lobby curved stair or top-floor stairwell), emit its descending 3D flight at `Z = -prev_floor_h .. 0` into that standalone floor's `m3d_local` (while avoiding double-emission into `m3d_master`) so opening that floor DWG alone NEVER shows a flat 2D-only staircase!
   - **Balcony & Double-Height Void Railings (`挑空/阳台栏杆`)**: Every balcony or atrium void railing drawn in 2D MUST emit a real `1050mm` 3D balustrade via `ArchModel3D.railing_3d()` (curb + posts + glass infill + top handrail), stopping cleanly at staircase entry openings so no rail blocks circulation.
2. **Dark-Canvas CAD ACI Color Fidelity**: When reproducing a reference CAD screenshot, match its AutoCAD ACI layer colors (typically `WALL`/`COL` hollow = `7` White, `AXIS` = `1` Red, `WINDOW`/`DOOR`/`STAIR` = `2` Yellow, `DIM`/`AXIS_BUBBLE`/curtain-wall glass = `3` Green, `WC_FIXTURE` = `6` Magenta, section stair rails = `4` Cyan, text/numbers = `7` White), AND verify via a dark-canvas (`#212830`) true-ACI render alongside the monochrome A3 PDF.
3. **Room-Level 2D Crops + Close-Up 3D Cutaways + 6-Angle 3D QA**:
   - Inspect zoomed **2D room/stairwell/entry crops** (180+ DPI) for exact column count, door hinge & swing arc, 1F→2F→3F stair continuity, 3-tier dimensions, and zero `???` tofu glyphs.
   - Inspect **all 6 3D Hidden-line angles** (`SW`, `SE`, `NE`, `NW`, `South`, `West`), each single-floor 3D cutaway, AND **close-up 3D zooms of BOTH doorways/windows AND upper-floor stairs/void railings** proving zero flat 2D-only components!
4. **Lock-Safe Output Handling**: If the user currently has an older `.dwg` open in AutoCAD (`PermissionError`), automatically route the entire refreshed build into the next unlocked sibling folder (`outputs_v2/`, `outputs_v3/`, ...) instead of crashing or producing mixed old/new sheets.

## Quick Reference

| Task | Command / Entry Point |
|---|---|
| Build & install dual `R23` (CAD 2020) + `R24` (CAD 2021–2024) bundle | `powershell -File plugin/install_bundle.ps1 -Target All` |
| Build specifically for AutoCAD 2020 (`R23`, T20 primary) | `powershell -File plugin/build.ps1 -Target R23 -AcadDir "C:\Program Files\Autodesk\AutoCAD 2020"` |
| Extract native T20 prototype templates (once) | Type `TZAIGENPROTO` in T20 or call `client.extract_prototypes()` |
| Check detected Tianzheng edition (`T20`/`T30`) & health | `TZAISTATUS` or `curl http://127.0.0.1:18924/health` |
| Off-screen zero-UI universal T8 native save | `client.bg_save(sid, path, dwg_version="AC1027", tarch_version="t8")` (default `t8` = 天正8 native 2D+3D for T8/T20/T30 + `PROXYGRAPHICS=1`; pass `tarch_version="native"` for host version) |
| Direct native walls / curtain walls (0 prototypes) | `client.bg_walls(sid, segs)` / `client.bg_curtain_walls(sid, walls)` (straight & arc glass curtain walls) |
| Direct native openings + auto wall binding | `client.bg_openings(sid, instances, auto_bind=True)` (supports `door_single`/`door_double`/`door_sliding`/`door_garage`/`window`/`hole`, multi-story Z safe!) |
| Direct native columns / rect & arc stairs | `client.bg_columns(sid, ...)` / `client.bg_stairs(sid, ...)` / `client.bg_arc_stair(sid, cx, cy, ...)` |
| Direct native continuous architectural dimensions | `client.bg_dimensions(sid, dims, scale=100)` / `client.bg_dim_chain(sid, pts, offset=-800)` (`TDbDimension2`) |
| Native slab with stairwell holes / slope roof | `client.bg_slab(sid, pts, holes=[...])` / `client.bg_roof(sid, pts, slope_angle=30)` |
| Check native resolver health (26/26 symbols + T8 save) | `client.native_status()` -> `core_symbols_resolved == core_symbols_total`, `offsets_all_probed == True`, `save_tarch_ver_supported == True` |
| One-click GB/T A3 monochrome vector PDF | Type `TZAIPLOT` in CAD or call `client.plot_booklet(...)` |

## Common Mistakes & Verified Fixes

| Symptom | Root Cause | Fix |
|---|---|---|
| T30 native DWG degrades to 2D proxies in T20 | T30 default save writes `T30V1` (`21`) schema unreadable by T20 (`<=20`) | **v0.8.0 auto-saves `tarch_version="t8"` (`8`) + `AC1027` + `PROXYGRAPHICS=1`** via `TchGeLib::g_nSaveTArchVer` — opens 100% natively with full 2D+3D in T8/T20/T30 without manual「整图导出」! |
| Walls unclosed / V-notches / dangling interior stubs | Disconnected wall segments without topology check | Define closed `WallLoop` + run `ir.validate()` before drawing; solve with `WallNetwork` in fallback mode |
| 2F/3F staircase flight reversed or upper slab covers stairwell | Floor plans & 3D slabs authored separately without shaft linkage | Define `StairwellSpec` in `BuildingIR`; `ir.validate()` enforces cross-floor shaft IoU & `slab_with_stair_cutouts()` cuts the slab automatically |
| Single floor DWG (`03_3F.dwg`) is flat (`Z=0`) in 3D view | 3D solids placed only in master model `00` | Embed floor `ArchModel3D` inside every floor DWG (or use T20 native `TDbWall` with `Height`) |
| Doors stay flat 2D arcs with no height in 3D view; windows are bare blue glass panes | Only wall cutouts & bare glass boxes emitted without 3D door/window solids | Always emit `ArchModel3D.door_3d()` (frame + leaves + handles) & `ArchModel3D.window_3d()` (4-sided frame + mullions + transom + glass) and check close-up 3D doorway renders |
| Descending stairs (`下24步`) or void/balcony railings (`挑空栏杆`) appear flat 2D on standalone 2F/3F DWGs | 3D stairs only emitted on the lower ascending floor (`1F`), and railings left as 2D polylines | Emit descending 3D stair (`Z = -prev_h .. 0`) via `curved_stair_3d()` into `m3d_local` (not duplicated in `m3d_master`) + emit `ArchModel3D.railing_3d()` for all balcony/void railings |
| DWG colors look wrong vs reference CAD screenshot (e.g. solid red columns, green doors) | Generic layer colors used instead of matching reference ACI palette | Match reference ACI layers (`WALL`/`COL` hollow=`7`, `AXIS`=`1`, `WINDOW`/`DOOR`/`STAIR`=`2`, `DIM`/`AXIS_BUBBLE`=`3`, `WC`=`6`, section rail=`4`) and verify via dark-canvas preview |
| Modal dialog blocks scripted `TOpening` / `TRStair` / `TExplode` | Interactive Tianzheng commands open modal UI panels | Run `TZAIGENPROTO` once, then place via `bg_clone_objects` + COM properties (zero dialogs!) |
| Chinese labels render as `???` in PDF | Default `Standard` style uses SHX without bigfont | Set `Standard` and `GB_FS` to `simfang.ttf` (`FangSong`, charset `134`, XScale `0.78`) |
| `accoreconsole.exe` `_-PLOT` rejects A3 paper name on Chinese AutoCAD | Paper display name is localized in `zh-CN` | Write `.scr` in `gb18030` with `ISO full bleed A3 (420.00 x 297.00 毫米)` |
| Background worker fails on T20 because profile is hardcoded | Hardcoded `/p "TArch30V1"` fails on T20 installations | v0.6.0 auto-inherits active `CPROFILE` (or `TZAI_PROFILE` env var) |
| `acad.exe` hard-crashes when calling native Tianzheng ops on T20 / CAD2020 / CAD2025 | v0.6.x hardcoded 37 `sys24x64`-only RVAs (all shift between builds) | v0.7.0 `TianzhengNativeResolver` resolves every method by exported MSVC mangled name (`GetProcAddress`), creates entities via `RXClass.Create()`, and auto-detects struct offsets (R25 shifts them by -8) |
| Clone openings float in front of walls (no hole in 3D) | `TDbOpening` cloned without wall link | Call `bind_openings(session_id=sid)` after `bg_objects("opening", ...)`; check `bound == openings_found` |
| 2F door bound to 1F wall in stacked master model | Binder ignored Z | v0.7.0 filters by `TWallData::GetElevation/GetHeight` span (`z_margin`, default 200mm) |

## Supporting References

- Tianzheng T20/T30 SDK matrix, `TZAIGENPROTO` prototypes, native commands & COM properties: `references/tianzheng-commands.md`
- GB/T 50001 A3 frame coordinates, lineweight hierarchy, and PDF plotting: `references/gbt-a3-plotting.md`
- Complete end-to-end T20-first architecture & QA pipeline: `docs/WORKFLOW.md`
