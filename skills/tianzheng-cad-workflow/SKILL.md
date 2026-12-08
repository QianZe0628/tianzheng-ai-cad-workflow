---
name: tianzheng-cad-workflow
description: Use when generating, editing, troubleshooting, or plotting Tianzheng T20/T30 or AutoCAD architectural CAD drawings (2D floor plans, elevations, sections, 3D BIM models, or GB/T 50001 A3 monochrome vector PDFs), or when resolving unclosed wall corners, staircase floor mismatches, T20/T30 version incompatibilities, font tofu glyphs, or GUI-blocking CAD automation.
---

# Tianzheng T20-First Architectural CAD Workflow (v0.6.0)

## Overview

Author architectural CAD drawings with **Tianzheng T20 (`T20 V6–V10` + AutoCAD 2019–2024, `R23`/`R24`, `AC1027`)** as the primary baseline so every native object (`TDbWall`, `TDbOpening`, `TDbColumn`, `TDbStair`) opens 100% natively in **both Tianzheng T20 AND Tianzheng T30** (strict upward compatibility, zero T30-to-T20 proxy degradation).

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
   - **Headless fallback path**: `UniversalFallbackCompiler().compile_project(ir, out_dir, build_pdf=True)` -> solves watertight `WallNetwork`, automatically subtracts stairwells via `floor.slab_with_stair_cutouts()`, embeds per-floor 3D ACIS `Solid3d`, and builds `00_三维总装模型.dwg` + A3 PDF booklet.

### Stage 3: Mandatory Room-Level 1:1 Crop QA + 360° 3D QA

Full-sheet thumbnails hide wrong door swings and flipped stair runs. Before claiming completion:
1. Render **every 2D PDF page** at 180+ DPI AND inspect zoomed **room/stairwell/entry crops** for:
   - Exact column count & placement (zero extra columns)
   - Door hinge corner & swing arc direction matching the reference
   - Stairwell `上`/`下` side & flight continuity across 1F -> 2F -> 3F (top floor has `has_up=False`!)
   - Zero unclosed walls, zero overlapping dimensions, zero `???` Chinese font tofu
2. Render **all 6 3D Hidden-line angles** (`SW`, `SE`, `NE`, `NW`, `South`, `West`) PLUS each single-floor 3D cutaway to verify zero sealed stairwells, zero floating slabs, and real wall height in every floor DWG.

## Quick Reference

| Task | Command / Entry Point |
|---|---|
| Build & install dual `R23` (CAD 2020) + `R24` (CAD 2021–2024) bundle | `powershell -File plugin/install_bundle.ps1 -Target All` |
| Build specifically for AutoCAD 2020 (`R23`, T20 primary) | `powershell -File plugin/build.ps1 -Target R23 -AcadDir "C:\Program Files\Autodesk\AutoCAD 2020"` |
| Extract native T20 prototype templates (once) | Type `TZAIGENPROTO` in T20 or call `client.extract_prototypes()` |
| Check detected Tianzheng edition (`T20`/`T30`) & health | `TZAISTATUS` or `curl http://127.0.0.1:18924/health` |
| Off-screen zero-UI native T20 cloning | `client.bg_new()` -> `bg_walls()` + `bg_objects("stair"/"column"/"opening", ...)` -> `bg_save(..., dwg_version="AC1027")` |
| One-click GB/T A3 monochrome vector PDF | Type `TZAIPLOT` in CAD or call `client.plot_booklet(...)` |

## Common Mistakes & Verified Fixes

| Symptom | Root Cause | Fix |
|---|---|---|
| T30 native DWG degrades to 2D proxies in T20 | T30 writes `T30V1` schema unreadable by T20 (`T20V2..V9`) | Author on **T20 baseline** (opens natively in both T20 & T30!), save `AC1027`, OR use `UniversalFallbackCompiler` |
| Walls unclosed / V-notches / dangling interior stubs | Disconnected wall segments without topology check | Define closed `WallLoop` + run `ir.validate()` before drawing; solve with `WallNetwork` in fallback mode |
| 2F/3F staircase flight reversed or upper slab covers stairwell | Floor plans & 3D slabs authored separately without shaft linkage | Define `StairwellSpec` in `BuildingIR`; `ir.validate()` enforces cross-floor shaft IoU & `slab_with_stair_cutouts()` cuts the slab automatically |
| Single floor DWG (`03_3F.dwg`) is flat (`Z=0`) in 3D view | 3D solids placed only in master model `00` | Embed floor `ArchModel3D` inside every floor DWG (or use T20 native `TDbWall` with `Height`) |
| Modal dialog blocks scripted `TOpening` / `TRStair` / `TExplode` | Interactive Tianzheng commands open modal UI panels | Run `TZAIGENPROTO` once, then place via `bg_clone_objects` + COM properties (zero dialogs!) |
| Chinese labels render as `???` in PDF | Default `Standard` style uses SHX without bigfont | Set `Standard` and `GB_FS` to `simfang.ttf` (`FangSong`, charset `134`, XScale `0.78`) |
| `accoreconsole.exe` `_-PLOT` rejects A3 paper name on Chinese AutoCAD | Paper display name is localized in `zh-CN` | Write `.scr` in `gb18030` with `ISO full bleed A3 (420.00 x 297.00 毫米)` |
| Background worker fails on T20 because profile is hardcoded | Hardcoded `/p "TArch30V1"` fails on T20 installations | v0.6.0 auto-inherits active `CPROFILE` (or `TZAI_PROFILE` env var) |

## Supporting References

- Tianzheng T20/T30 SDK matrix, `TZAIGENPROTO` prototypes, native commands & COM properties: `references/tianzheng-commands.md`
- GB/T 50001 A3 frame coordinates, lineweight hierarchy, and PDF plotting: `references/gbt-a3-plotting.md`
- Complete end-to-end T20-first architecture & QA pipeline: `docs/WORKFLOW.md`
