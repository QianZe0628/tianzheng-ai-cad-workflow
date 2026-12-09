# End-to-End Tianzheng T20-First Architectural CAD & BIM Workflow (v0.6.0)

This workflow documents the complete v0.6.0 production pipeline built on **Tianzheng T20 (`T20 V6–V10` + AutoCAD 2019–2024, `R23`/`R24`, `AC1027`)** as the primary baseline — achieving native upward compatibility with Tianzheng T30, zero unclosed walls, zero misaligned staircases, and publication-grade GB/T 50001 A3 monochrome vector PDFs.

---

## Architecture Overview (v0.6.0 T20-First Single Source of Truth)

```mermaid
flowchart TD
    A["Reference Blueprint PDF / Design Brief"] --> B["1. High-DPI Crop Extraction (240 DPI PyMuPDF)"]
    B --> C["2. Unified BuildingIR (engine/building_ir.py)"]
    C --> D{"3. Mathematical Validation + 30s Human Pre-Flight Checklist"}
    D -- "Fix errors / confirm door swings & stair runs" --> C
    D -- "PASS" --> E1["4A. PRIMARY: T20NativeCompiler (Tianzheng T20 Side-DB + TZAIGENPROTO Prototypes)"]
    D -- "PASS" --> E2["4B. FALLBACK: UniversalFallbackCompiler (Shapely WallNetwork + Slab Stair Cutouts + accoreconsole.exe)"]
    E1 --> F1["Native T20 AC1027 Floor DWGs + 楼层表_manifest.json (100% Native in T20 AND T30!)"]
    E2 --> F2["Universal AC1027 2D+3D DWGs (Per-Floor ACIS Solid3d + 00_三维总装模型.dwg)"]
    F1 --> G["5. GB/T 50001 A3 Vector PDF Booklet (PlotEngineApi TZAIPLOT / accoreconsole.exe)"]
    F2 --> G
    F1 --> H["6. T20 工程管理 -> 楼层表 (One-Click Native 3D / Elevations / Sections)"]
    F2 --> I["7. Room-Level 1:1 Crop QA + 6-Angle 360-deg 3D QA"]
    G --> I
```

---

## Stage-by-Stage Execution Guide

### Stage 1: Precision Dimension & Topology Extraction
1. Rasterize every page of the reference blueprint PDF at **240 DPI** and crop individual views (`1F`, `2F`, `3F`, `Roof`, `Elevations`, `Sections`).
2. Extract **exact millimeter coordinates** for every grid axis (`grid_x`, `grid_y`) and elevation datum (`z_base`, `height`).
3. Inspect zoomed room crops to lock down column locations, door hinge corners + swing directions (`N`/`S`/`E`/`W`), and staircase `up_flight_side` + `up_direction` across every floor.

### Stage 2: Build & Validate Unified `BuildingIR` (`engine/building_ir.py`)
Construct a single `BuildingIR` object representing all floors, wall loops, interior walls, openings, columns, stairwells, balconies, and roof:
1. Run `report = ir.validate()` to automatically enforce:
   - **Closed exterior wall loops**: every `WallLoop(closed=True)` is non-degenerate and closed.
   - **Interior wall connectivity**: every `WallSegment` endpoint snaps onto another wall (catches dangling stubs before drawing!).
   - **Opening containment**: every door/window lies on a host wall with valid `0 <= sill_h < head_h <= floor.height`.
   - **Column deduplication**: catches duplicate/overlapping columns within `< 150mm`.
   - **Vertical elevation & stairwell alignment**: verifies `floor[i+1].z_base == floor[i].z_base + floor[i].height`, checks that every `has_up=True` stairwell aligns with a `has_down=True` shaft on the floor above (IoU >= 0.75), and prevents top-floor stairs from extruding into the roof.
2. Print `ir.render_preflight_checklist()` — a 30-second Chinese engineering table confirming floor elevations, column counts, door swing directions, and stair directions before emitting CAD.

### Stage 3A (Primary): Native Tianzheng T20 Compilation (`T20NativeCompiler`)
1. **Install dual-ABI autoloader bundle** (supports AutoCAD 2019–2020 `R23` AND AutoCAD 2021–2024 `R24`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File plugin\install_bundle.ps1 -Target All
   ```
2. **One-time prototype extraction in Tianzheng T20**:
   Open any T20 drawing containing representative wall/opening/column/stair/balcony/slab/roof objects and run **`TZAIGENPROTO`** (or `client.extract_prototypes()`). This populates `<dllDir>\prototypes\unit_*.dwg` in native T20 `AC1027` format.
3. **Compile `BuildingIR` off-screen (`<50ms/floor`, zero UI touch)**:
   ```python
   import pytianzheng as tz
   from engine import T20NativeCompiler

   client = tz.connect_t20()  # Detects T20 (or upward-compatible T30)
   compiler = T20NativeCompiler(client, strategy="side_db", dwg_version="AC1027")
   result = compiler.compile_project(ir, out_dir="outputs/t20_native", plot_pdf=True)
   ```
   - Produces native T20 `AC1027` DWGs (`01_一层平面图.dwg`, `02_二层平面图.dwg`, ...) that open **100% natively in both Tianzheng T20 AND Tianzheng T30**!
   - Writes `楼层表_manifest.json` so Tianzheng T20's **工程管理 → 楼层表** can natively assemble the 3D building, elevations, and sections with zero drift!

### Stage 3B (Headless Fallback): Universal `AC1027` 2D+3D Compilation (`UniversalFallbackCompiler`)
When running on a headless machine without a live Tianzheng session — or when universal pure-AutoCAD 2D+3D fidelity is required:
```python
from engine import UniversalFallbackCompiler

res = UniversalFallbackCompiler().compile_project(ir, out_dir="outputs/universal_ac1027", build_pdf=True)
```
- Solves 100% watertight boolean walls (`WallNetwork`), automatically cuts stairwell shafts out of upper floor slabs via `floor.slab_with_stair_cutouts()`, embeds full-height per-floor 3D ACIS `Solid3d` walls, slabs, columns, **3D straight & curved staircases (`ArchModel3D.curved_stair_3d`, including descending `下` flights on standalone upper/top floor DWGs)**, **3D balcony/void glass balustrades (`ArchModel3D.railing_3d`)**, **3D framed doors (`ArchModel3D.door_3d`)**, and **3D framed windows (`ArchModel3D.window_3d`)** inside every single floor DWG, builds `00_三维总装模型.dwg`, and plots the merged GB/T 50001 A3 monochrome vector PDF booklet via headless `accoreconsole.exe`.

### Stage 4: Mandatory 3D Doorway Close-Up, Dark-Canvas CAD Color & Room-Level QA Gate
Before delivering any drawing set:
1. **Dark-Canvas CAD Color Parity**: Render clean DXFs on a `#212830` dark background with true AutoCAD ACI colors and compare side-by-side against the reference CAD screenshots (`WALL`/`COL` hollow=White, `AXIS`=Red, `WINDOW`/`DOOR`/`STAIR`=Yellow, `DIM`/curtain-wall glass=Green, `WC`=Magenta, section handrails=Cyan).
2. **Monochrome PDF + Zoomed Room Crops**: Render **every PDF page** at 180 DPI via `pymupdf` AND inspect zoomed **room/stairwell/entry crops** for:
   - Zero unclosed wall corners or T-joint seams
   - Exact column count & placement
   - Exact door hinge & swing arc direction
   - Exact 1F -> 2F -> 3F staircase run direction & stairwell cutouts
   - Zero text/dimension overlaps, zero `???` tofu glyphs, zero `标题栏` collisions
3. **360° 3D + Close-Up Doorway Cutaway**: Render **all 6 real AutoCAD 3D angles** (`SW`, `SE`, `NE`, `NW`, `South`, `West`), each individual floor cutaway (`01_3d`..`04_3d`), AND a **close-up 3D doorway/window zoom** to verify real 3D door frames/leaves/handles, 3D window mullions, zero floating slabs, and zero sealed stairwells.
