# Complete End-to-End Architectural CAD & BIM Automation Workflow

This workflow documents the full production pipeline from a reference blueprint PDF/image to cross-version `AC1027` 2D+3D `.dwg` sheets and a publication-grade GB/T 50001 A3 monochrome vector PDF booklet.

---

## Architecture Overview

```mermaid
flowchart TD
    A["Reference Blueprint PDF / Spec"] --> B["1. High-DPI Crop Extraction (240 DPI via PyMuPDF)"]
    B --> C["2. Exact Millimeter Grid & Elevation Spec (X/Y Axes + Z Levels)"]
    C --> D["3. Watertight Boolean Wall Network (shapely.unary_union - openings)"]
    D --> E["4A. 2D Architectural Sheet (ezdxf R2013: Closed Walls, True Arcs, CENTER Axes, FangSong TTF)"]
    D --> F["4B. 3D ACIS Solid3d Builder (Same Wall Footprint: Piers + Sills + Lintels + Slabs + Roof)"]
    E --> G["5. Headless accoreconsole.exe (~1.5s/sheet, Zero GUI)"]
    F --> G
    G --> H["Universal AC1027 2D+3D DWGs (T20+CAD2020 & T30+CAD2024 100% Identical)"]
    G --> I["GB/T 50001 A3 Vector PDF Sheets (DWG To PDF.pc3 + monochrome.ctb)"]
    G --> J["360-deg 6-Angle + Per-Floor 3D Hidden-Line QA Renders"]
    I --> K["6. Merged Multi-Page A3 PDF Booklet (PyMuPDF)"]
    J --> L["7. Visual QA Audit -> Polish & Re-Run"]
    K --> L
```

---

## Stage-by-Stage Execution Guide

### Stage 1: Precision Dimension & Topology Extraction
1. Rasterize every page of the reference blueprint PDF at **240 DPI** and crop each view individually (`1F`, `2F`, `3F`, `Roof`, `Elevation`, `Sections`).
2. Record **exact millimeter coordinates** for every grid axis (`X["1"]..X["8"]`, `Y["A"]..Y["H"]`) and every elevation datum (`-0.050`, `±0.000`, `0.300`, `3.600`, `6.800`, `9.900`, `11.700`, `12.200`, `16.900`).
3. Verify all opening spans sum exactly to bay widths (`left_jamb + window_width + pier + right_jamb == axis_span`).

### Stage 2: Watertight Boolean Wall Modeling (`engine/arch_engine.py`)
1. Define each floor's exterior perimeter as ONE continuous closed polyline via `WallNetwork.add_loop(..., closed=True)` (`join_style=2` exact miter — eliminates diagonal V-notches on octagonal turrets and bay walls).
2. Add continuous interior partitions terminating on exact centerlines via `WallNetwork.add_wall(...)` (`unary_union` welds every L-corner, T-junction, and X-crossing with zero seam lines).
3. Register every window, bay window, door, and archway via `WallNetwork.add_opening(..., sill_h, head_h)`.
4. Call `solved = wn.solve()` once -> produces:
   - `solved["piers"]`: 100% closed, simplified wall boundary loops for BOTH 2D plans (`0.35mm` `LWPOLYLINE`) and 3D full-height extrusions.
   - `solved["sills_3d"]` & `solved["lintels_3d"]`: exact wall intersection polygons below window sills and above door/window heads so 3D walls remain flush and watertight.

### Stage 3: Dual 2D+3D Compilation in Headless `accoreconsole.exe`
For every floor (`01`..`03`) and roof (`04`):
1. Build the crisp 2D sheet (`ArchSheet2D`): closed walls, 4-line windows, mitered bay windows, true geometric `ARC` doors with 42mm leaves, solid columns, staircases, sanitary/kitchen fixtures, `CENTER` dash-dot axes, 45° oblique-tick dimensions, section cut symbols, and `simfang.ttf` (`FangSong`) labels.
2. Build the matching floor 3D model (`ArchModel3D`): extrude `piers`, `sills_3d`, `lintels_3d`, slabs, columns, balustrades, stairs, and thick sloped roof prisms (`sloped_slab_prism` — top + bottom + side fascias so underside views never look paper-thin).
3. Run `sh.export_dwg_and_pdf(..., model_3d=m, verify_3d_pdf=...)`:
   - Embeds all 3D ACIS `Solid3d` & `3DFACE` geometry into the unframed drawing and saves **`AC1027` (`_SAVEAS 2013`)** so **Tianzheng T20 + AutoCAD 2020** and **Tianzheng T30 + AutoCAD 2024** open the exact same 2D+3D geometry.
   - Wraps a clean 2D-only framed copy with the **GB/T 50001 A3 Landscape Frame** (`内图框` + `会签栏` + `标题栏`) and plots via `DWG To PDF.pc3` + `monochrome.ctb`.

### Stage 4: Optional Native Tianzheng T30 Plugin Workflow (`plugin/`)
When you need live in-process Tianzheng `TDbWall` / `IComWall` manipulation inside a running Tianzheng T30 instance:
1. Run `powershell -File plugin/install_bundle.ps1` to install `TianzhengNativeAI.bundle` into `%APPDATA%\Autodesk\ApplicationPlugins\`.
2. Launch Tianzheng T30; the embedded HTTP MCP server starts automatically on `http://127.0.0.1:18924/mcp`.
3. Choose execution mode:
   - **Side-DB Off-Screen (`bg_new`, `bg_walls`, `bg_draw`, `bg_save`)**: builds real `TDbWall` + 3D solids in off-screen memory in `<50ms` with zero UI touch.
   - **Hidden Background Worker (`TZAIBGSTART` / `background=true`)**: proxies full native commands to a cloaked background Tianzheng process.
   - **One-Click PDF Plot (`TZAIPLOT` or `batch_plot_pdf`)**: frames and plots active or batch `.dwg` files via AutoCAD's native .NET `PlotEngine`.
4. **If native `TDbWall` must be opened in Tianzheng T20 (`Ctrl+1` shows 天正墙体)**: open the T30 DWG in Tianzheng T30 -> **文件布图 → 图形导出 (`TSaveAs`) → select `T20V6 / T20V8` format**.

### Stage 5: Mandatory Visual Quality Gate
Before delivering any drawing set:
1. Render **every PDF page** at 150–180 DPI via `pymupdf` and inspect visually for:
   - Zero unclosed wall corners or T-joint seams
   - Zero text/dimension overlaps or missing Chinese glyphs
   - Zero overlap between drawing content and bottom-right `标题栏`
2. Render **all 6 real AutoCAD 3D angles** (`SW`, `SE`, `NE`, `NW`, `South`, `West`) plus each individual floor cutaway (`01_3d`..`04_3d`) and inspect visually for:
   - Zero floating floor slabs or cantilevered overhangs
   - Zero disconnected columns/beams or protruding roof ridge triangles
   - Complete alignment with the 2D plans, elevations, and sections
