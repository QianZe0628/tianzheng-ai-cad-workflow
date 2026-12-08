# Tianzheng T20 (Primary) / T30 Native Commands, Prototypes, SDK & Compatibility

## 1. Why Tianzheng T20 Is the Primary Baseline (Upward Compatibility Matrix)

Tianzheng custom object schemas are **strictly upward-compatible, NOT downward-compatible** (verified in `tch_kernal.arx`: T30 writes `T30V1文件`, while T20 only reads up to `T20V2文件`..`T20V9_n1` and `天正3/5/6/7/8`):

| DWG Authored In | Opens in T20 + CAD 2020 | Opens in T30 + CAD 2024 | Opens in Pure AutoCAD 2013–2024 | Clickable `TDbWall` `Ctrl+1` Props? |
|---|---|---|---|---|
| **Tianzheng T20 Native (`AC1027`, Primary Baseline)** | **100% Native 2D + 3D** | **100% Native 2D + 3D (Upward Compatible!)** | Proxy graphics (or `TExplode` for pure CAD) | **Both T20 AND T30** |
| **Universal `AC1027` (`LWPOLYLINE` + `ARC` + ACIS `Solid3d`)** | 100% Identical 2D + 3D | 100% Identical 2D + 3D | 100% Identical 2D + 3D | No (shows `3D Solid` / `Polyline`) |
| **Raw T30 Native (`T30V1` schema)** | Degrades to proxy / loses 3D & wall height | Native 2D + 3D | Proxy graphics only | T30 only |
| **T30 exported via `TSaveAs -> T20V6 / T20V8`** | Native 2D + 3D | Native 2D + 3D | Proxy graphics only | Both T20 and T30 |
| **Exported via `TSaveAs -> T3`** | 2D CAD lines only | 2D CAD lines only | 2D CAD lines only | No (loses 3D height) |

## 2. Dual AutoCAD .NET ABI Series (`PackageContents.xml` v0.6.0)

`TianzhengNativeAI.bundle` ships dual `<Components>` entries so one autoloader bundle cleanly serves both T20 and T30 hosts:

| Series | AutoCAD Versions | Typical Tianzheng Host | Bundle Path | Build Command |
|---|---|---|---|---|
| **`R23` (`R23.0–R23.1`)** | AutoCAD 2019–2020 | **Tianzheng T20 V6–V9 (Primary Baseline)** | `Contents/Win64_R23/TianzhengNativePlugin.dll` | `plugin\build.ps1 -Target R23 -AcadDir "C:\Program Files\Autodesk\AutoCAD 2020"` |
| **`R24` (`R24.0–R24.3`)** | AutoCAD 2021–2024 | **Tianzheng T20 V8–V10 & T30 V1** | `Contents/Win64_R24/TianzhengNativePlugin.dll` | `plugin\build.ps1 -Target R24` |

Both compile on `.NET Framework 4.8` (`csc.exe`), auto-detect the running `CPROFILE` (`T20` vs `T30`), auto-discover `C:\Tangent\TArchT20V10..V6\sys24x64|sys23x64\ACAD.DWT` before T30 templates, and default to saving **`AC1027` (AutoCAD 2013–2024)**.

## 3. Zero-Dialog Prototype Cloning (`TZAIGENPROTO` + `bg_clone_objects`)

Interactive Tianzheng commands (`TOpening`, `TRStair`, `TBanWin`, `TExplode`) open modal GUI panels that stall automation. In v0.6.0:

1. **Extract native T20 prototypes once**: Open any T20 drawing containing representative native entities, then run **`TZAIGENPROTO`** (or MCP `extract_prototypes`). The plugin scans ModelSpace and writes single-entity `AC1027` `.dwg` templates into `<dllDir>\prototypes\`:
   - `unit_wall.dwg` (`TDbWall`)
   - `unit_opening.dwg` (`TDbOpening`)
   - `unit_column.dwg` (`TDbColumn`)
   - `unit_stair.dwg` (`TDbRectStair` / `TDbStair`)
   - `unit_balcony.dwg` (`TDbBalcony`)
   - `unit_slab.dwg` (`TDbSlab`)
   - `unit_roof.dwg` (`TDbRoof`)
2. **Off-screen Side-DB cloning**:
   - Walls: `bg_clone_walls` clones `unit_wall.dwg` via `WblockCloneObjects`, repositions endpoints via `GetGripPoints`/`MoveGripPointsAt`, translates `Z` elevation, and writes `Height`/`LeftWidth`/`RightWidth`/`Usage` via `ent.AcadObject` (<50ms, zero UI touch!).
   - Columns / Openings / Stairs / Balconies / Slabs / Roofs: `bg_clone_objects` clones `prototypes/unit_<kind>.dwg`, centers & translates to `(x, y, z)`, rotates by `rotation_deg`, and sets arbitrary COM `properties` via reflection!

## 4. Verified Native Tianzheng Commands (`tchcmd.txt`)

- **Walls**: `TGWall` (绘制墙体), `TSWall` (单线变墙), `TFillet` (倒墙角), `TFixWall` (修墙角), `TChWallTerm` (墙端封口), `TWallThick`, `TWallAlignroof`
- **Openings**: `TOpening` (门窗), `TBanWin` (凸窗), `TCornerWin` (转角窗), `TGroupOpening` (组合门窗), `TOpSlot` (门窗套), `TFillOpening`
- **Structure & Circulation**: `TGColumn` (标准柱), `TRStair` (双跑楼梯), `TMultiStair` (多跑楼梯), `TSlopeRoof` / `TRectRoof` / `TCuspRoof` (坡/攒尖屋顶), `TSlab` (平板)
- **Project / 3D / Elevations / Sections (T20 Native Advantage!)**:
  - `TProject` / **工程管理 → 楼层表**: Load the per-floor `AC1027` DWGs listed in `楼层表_manifest.json` -> one-click native **三维组合 (`T3DModel`)**, **建筑立面 (`TElev`)**, and **建筑剖面 (`TSection`)** with 100% consistent wall heights, openings, and staircases!
- **Export & Conversion**: `TSaveAs` (图形导出 — `T20V6/V8` & `T3`), `TBatSave` (批转旧版), `TConvTch` (旧图转换). Avoid calling `TExplode` via script (modal dialog); use .NET `Entity.Explode()` if needed.

## 5. Native Tianzheng COM Properties (In-Process `ent.AcadObject`)

Readable/writable in `<50ms` via `set_tianzheng_props` or `bg_clone_objects.instances[].properties`:

- **Wall (`TDbWall` / `IComWall`)**: `Height`, `LeftWidth`, `RightWidth`, `TotalWidth`, `Elevation`, `Style`, `Usage`, `Label`, `IsExternal`
- **Opening (`TDbOpening` / `IComOpening`)**: `Width`, `Height`, `WinSill`, `DoorSill`, `Label`, `HoleType`, `BreakWallLine`
- **Column (`IComColumn`)**: `Elevation`, `Height`, `Width`, `Deep`, `Diameter`, `Rotation`, `Label`
- **Stair (`IComRectStair`)**: `Elevation`, `StairHeight`, `StairWidth`, `FlightWidth`, `WellWidth`, `StepNum`, `StepHeight`, `StepWidth`, `SlabThick`
- **Slab (`IComSlab`)**: `Elevation`, `Thickness`
- **Roof (`IComSlopeRoof` / `IComCuspRoof`)**: `Elevation`, `SlopeAngle`, `Height`, `SideNum`, `Radius`, `EavesLen`
