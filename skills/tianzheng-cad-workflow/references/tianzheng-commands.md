# Tianzheng (T20 / T30) Native Commands, COM Properties & Version Compatibility

## 1. T30 vs T20 Custom Object Compatibility Matrix

| DWG Type | T30 + CAD 2024 | T20 + CAD 2020 | Pure AutoCAD 2013–2024 | Clickable `TDbWall` `Ctrl+1` Props? |
|---|---|---|---|---|
| **Universal `AC1027` (`LWPOLYLINE` + `ARC` + ACIS `Solid3d`)** | 100% Identical 2D + 3D | 100% Identical 2D + 3D | 100% Identical 2D + 3D | No (shows `3D Solid` / `Polyline`) |
| **Raw T30 Native (`T30V1` schema)** | Full `TDbWall` 2D + 3D | Degrades to proxy / loses 3D & wall height | Proxy graphics only | T30 only |
| **T30 exported via `TSaveAs -> T20V6 / T20V8`** | Full `TDbWall` 2D + 3D | Full `TDbWall` 2D + 3D | Proxy graphics only | Both T20 and T30 |
| **T30 exported via `TSaveAs -> T3`** | 2D CAD lines only | 2D CAD lines only | 2D CAD lines only | No (loses 3D height) |

> Confirmed inside `tch_kernal.arx`: T30 internally distinguishes `T30V1文件` from `T20V2文件`..`T20V9_n1` and `天正3/5/6/7/8文件`.

## 2. Verified Tianzheng T30 Native Commands (`tchcmd.txt`)

- **Walls**: `TGWall` (draw wall), `TSWall` (single line to wall / 单线变墙), `TFillet` (倒墙角), `TFixWall` (修墙角), `TChWallTerm` (墙端封口), `TWallThick`, `TWallAlignroof`
- **Openings**: `TOpening` (door/window), `TBanWin` (bay window / 凸窗), `TCornerWin`, `TGroupOpening`, `TOpSlot`, `TFillOpening`
- **Structure & Circulation**: `TGColumn` (标准柱), `TRStair` (双跑楼梯), `TSlopeRoof` / `TRectRoof` / `TCuspRoof` (攒尖屋顶), `TSlab`
- **Export & Conversion**: `TSaveAs` (图形导出 — supports `T20V6/V8` & `T3`), `TBatSave` (批转旧版), `TConvTch` (旧图转换), `TExplode` (interactive modal — avoid calling via script; use .NET `Entity.Explode()` instead)

## 3. Native Tianzheng COM Properties (In-Process `ent.AcadObject`)

Readable/writable in `<50ms` via `TianzhengNativePlugin` (`set_tianzheng_props`) with zero modal dialogs:

- **Wall (`TDbWall` / `IComWall`)**: `Height`, `LeftWidth`, `RightWidth`, `TotalWidth`, `Elevation`, `Style`, `Usage`, `Label`, `IsExternal`
- **Opening (`TDbOpening` / `IComOpening`)**: `Width`, `Height`, `WinSill`, `DoorSill`, `Label`, `HoleType`, `BreakWallLine`
- **Slab (`IComSlab`)**: `Elevation`, `Thickness`
- **Column (`IComColumn`)**: `Elevation`, `Height`, `Width`, `Deep`, `Diameter`, `Rotation`, `Label`
- **Stair (`IComRectStair`)**: `Elevation`, `StairHeight`, `StairWidth`, `StepNum`, `StepHeight`, `StepWidth`, `SlabThick`
- **Roof (`IComSlopeRoof` / `IComCuspRoof`)**: `Elevation`, `SlopeAngle`, `Height`, `SideNum`, `Radius`, `EavesLen`

## 4. Zero-UI Side-Database `TDbWall` Cloning Pattern

In `SideDbEngine.cs` (`bg_clone_walls`):
1. Open `unit_wall.dwg` containing a prototype `TDbWall`.
2. Clone via `srcDb.WblockCloneObjects(ids, dstMsId, mapping, DuplicateRecordCloning.Ignore, false)`.
3. Reposition endpoints cleanly via `ent.GetGripPoints(...)` + `ent.MoveGripPointsAt(...)` (zero `TGWALL` command-line overlap popups!).
4. Apply vertical elevation via `ent.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, elevation)))`.
5. Set `Height`, `LeftWidth`, `RightWidth`, `Usage` through `ent.AcadObject`.
