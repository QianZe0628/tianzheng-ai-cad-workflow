---
name: tianzheng-cad-workflow
description: Use when generating, editing, troubleshooting, or plotting AutoCAD or Tianzheng (T20/T30) architectural CAD drawings (2D floor plans, elevations, sections, 3D BIM models, or GB/T 50001 A3 monochrome vector PDFs), or when resolving unclosed wall corners, T20/T30 version mismatches, font tofu glyphs, or GUI-blocking CAD automation.
---

# Tianzheng & AutoCAD Architectural CAD Workflow

## Overview

Generate watertight, cross-version-compatible (`AC1027`) 2D/3D architectural CAD drawings and publication-grade GB/T 50001 A3 vector PDF blueprints without disturbing the user's live CAD GUI. Combine exact 2D boolean wall geometry (`shapely`) with headless AutoCAD Core Console (`accoreconsole.exe`) or the in-process `TianzhengNativePlugin` MCP server.

## When to Use

- Converting architectural PDFs, exam sheets, or design briefs into multi-sheet `.dwg` sets (floor plans, roof plans, elevations, sections, 3D models).
- Fixing broken/unclosed wall corners, diagonal V-notches, floating 3D slabs, or overlapping dimensions.
- Solving **Tianzheng T30 ↔ T20 / AutoCAD 2020** compatibility where T30 custom objects degrade to 2D proxies in T20.
- Exporting crisp monochrome black-on-white GB/T A3 vector PDF booklets with standard `内图框`, left `会签栏`, and bottom-right `标题栏`.
- Running background CAD generation while the user works undisturbed in their foreground AutoCAD/Tianzheng GUI.

**Do NOT use** for mechanical/STEP part CAD (use `cad`/`freecad` skills instead) or PCB layout.

## Engine Selection Decision Matrix

| Goal | Recommended Engine | Output Format | GUI Touch |
|---|---|---|---|
| **Cross-version 2D+3D DWG (T20+CAD2020 & T30+CAD2024 100% identical)** | `engine/arch_engine.py` + `accoreconsole.exe` | Native `AC1027` DWG (`LWPOLYLINE` + `ARC` + ACIS `Solid3d` + `3DFACE`) | Zero (headless, ~1.5s/sheet) |
| **GB/T 50001 A3 Monochrome Vector PDF Booklet** | `accoreconsole.exe` (`DWG To PDF.pc3` + `monochrome.ctb`) or `PlotEngineApi` (`TZAIPLOT`) | Vector A3 PDF (`420×297mm`) | Zero |
| **Editable Tianzheng T30 Native BIM (`TDbWall` `Ctrl+1` props)** | `TianzhengNativePlugin` (`bg_clone_walls` Side-DB or `batch_create_walls`) | T30 `TDbWall` DWG (`T30V1` schema; downgrade via T30 `TSaveAs -> T20V6/V8` if T20 `TDbWall` required) | Zero (`SideDbEngine` / `BackgroundWorker`) |

## Core Engineering Patterns

### 1. Watertight Boolean Walls (Never Chop Wall Stubs)

Drawing disconnected single-segment wall stubs causes V-notches on angled corners and butt-joint seam lines at T-junctions. Always solve wall topology with `WallNetwork` (`shapely.unary_union` minus exact opening cutouts) first, then emit BOTH 2D closed polylines AND 3D ACIS `Solid3d` extrusions from the exact same solved polygons:

```python
from engine.arch_engine import WallNetwork, ArchSheet2D, ArchModel3D

wn = WallNetwork()
wn.add_loop([(0, 0), (12000, 0), (12000, 9000), (0, 9000)], thickness=240, closed=True)
wn.add_wall(6000, 0, 6000, 9000, thickness=200)
wn.add_opening(2000, 0, 3800, 0, kind="window", sill_h=900, head_h=2700)
solved = wn.solve()  # 100% closed piers + exact 3D sills & lintels

sh = ArchSheet2D()
sh.draw_solved_walls(solved)  # Zero V-notches, zero T-junction seams!
```

### 2. Every Single Floor DWG Must Embed Its Own 3D Solids

Never put 3D solids only in a separate master model while leaving `01_1F.dwg`, `02_2F.dwg`, `03_3F.dwg`, `04_Roof.dwg` flat (`Z=0`). Pass `model_3d=...` to `ArchSheet2D.export_dwg_and_pdf()` so:
- Saved `.dwg` retains BOTH the closed 2D plan (`Z=0`) AND full-height 3D ACIS solids (`WALL_3D`, `SLAB_3D`, `WINDOW_3D`, `COL_3D`, `BALC_3D`, `STAIR_3D`, `ROOF_3D`).
- Generated 2D A3 PDF plots only the clean 2D layers without 3D clutter.

### 3. Mandatory Multi-Angle Visual QA Before Delivery

Never claim a CAD set is complete from entity counts alone:
1. Render **every 2D PDF sheet** to PNG (`pymupdf`, 150+ DPI) and inspect for overlapping dims, clipped titles, or missing Chinese fonts.
2. Render **all 6 real AutoCAD 3D Hidden-line angles** (`SW`, `SE`, `NE`, `NW`, `South`, `West`) PLUS each individual floor's 3D cutaway to catch floating slabs, poking roof triangles, or disconnected beams before delivery.

## Quick Reference

| Task | Command / Entry Point |
|---|---|
| Build & install AutoCAD/Tianzheng .NET MCP bundle | `powershell -File plugin/install_bundle.ps1` |
| One-click GB/T A3 PDF inside Tianzheng/AutoCAD | Type `TZAIPLOT` in CAD command line |
| Start hidden background Tianzheng worker | Type `TZAIBGSTART` or call `start_background_worker` |
| Off-screen zero-UI Side-DB drawing (`TDbWall` + 3D) | `client.bg_new()` -> `bg_walls()` / `bg_draw()` -> `bg_save()` |
| Headless `AC1027` 2D+3D DWG + GB/T A3 PDF | `ArchSheet2D.export_dwg_and_pdf(..., model_3d=m)` |
| Merge single-sheet PDFs into multi-page booklet | `merge_pdfs(sheet_pdfs, "booklet_A3.pdf")` |

## Common Mistakes & Verified Fixes

| Symptom | Root Cause | Fix |
|---|---|---|
| Walls not closed / diagonal V-notches / T-joint seams | Individual chopped wall stubs without boolean merge | Use `WallNetwork.add_loop(..., closed=True)` + `unary_union` minus cutouts |
| T20 + CAD2020 shows flat/broken proxies from T30 DWG | T30 writes `T30V1` custom schema unreadable by T20 (`T20V2..V9`) | Export pure native `AC1027` (`LWPOLYLINE` + ACIS `Solid3d`), OR run T30 `TSaveAs -> T20V6/V8` |
| Single floor DWG (`03_3F.dwg`) is flat in 3D view | 3D solids placed only in master model `00` | Embed floor `ArchModel3D` (`WALL_3D`/`SLAB_3D`) inside every floor/roof DWG |
| Chinese labels render as `???` in PDF | Default `Standard` text style uses SHX without bigfont | Set `Standard` and `GB_FS` to `simfang.ttf` (`FangSong`, charset `134`, XScale `0.78`) |
| `AR-RSHKE` roof tile hatch prints blank across versions | External `.pat` missing or unexpanded in DXF | Generate clipped vector staggered roof tile courses directly with `shapely` |
| `accoreconsole.exe` `_PLINE` fails with 3D coords | `_PLINE` only accepts `x,y,z` on vertex 0; vertices 1..N must be 2D `x,y` | Pass `z` on first point only (`x0,y0,z x1,y1 ... C`) |
| `accoreconsole.exe` `_-PLOT` rejects paper name on Chinese AutoCAD | Display paper name is localized in `zh-CN` | Write `.scr` in `gb18030` with `ISO full bleed A3 (420.00 x 297.00 毫米)` |
| Hidden background `acad.exe` hangs after `Process.Kill()` | Unclean kill triggers invisible Drawing Recovery modal on next boot | Prefer `accoreconsole.exe` (zero GUI) or quit gracefully; use unique GUID temp DWG names before `SaveAs` |

## Supporting References

- Native Tianzheng commands, COM properties, and T20/T30 version matrix: `references/tianzheng-commands.md`
- GB/T 50001 A3 frame coordinates, lineweight hierarchy, and PDF plotting: `references/gbt-a3-plotting.md`
- End-to-end architectural drafting & QA pipeline: `docs/WORKFLOW.md`
