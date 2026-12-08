# GB/T 50001 A3 Architectural Blueprint Frame & Vector PDF Plotting Spec

## 1. ISO A3 Landscape Sheet Coordinates (420 × 297 mm)

Matching standard Chinese architectural atlas (`12YJ9-1`) visual proportions:

| Element | Coordinates (mm, origin bottom-left) | Lineweight / Style |
|---|---|---|
| Paper Trim Bounds | `[0, 0]` to `[420, 297]` | Plot Window exact bounds |
| Bold Inner Frame (`内图框`) | `[25, 10]` to `[410, 287]` (`a=25mm` left binding margin, `c=10mm` others) | `0.50 mm` (`const_width = 0.45 * S`) |
| Left Signature Strip (`会签栏`) | `[9, 107]` to `[25, 287]` (4 stacked sections × `45mm`, flush left of inner frame) | `0.20 mm`; each section = `25mm` 2-col name/sign box + `20mm` role box (`审核`/`校对`/`设计`/`制图`, rotated `90°` CCW) |
| Bottom-Right Title Block (`标题栏`) | `[258, 10]` to `[410, 34]` (`152 × 24 mm`, flush inside bottom-right corner) | Outer `0.50 mm`, inner grid `0.18 mm`; left `96mm` = Project + Sheet Title, right `56mm` = 3 rows (`图号`/`比例`/`页次`) |
| Usable Drawing Area | `[36, 39]` to `[399, 276]` (`363 × 237 mm`, clears title block by `5mm+`) | Scale `S = max(dw / 363, dh / 237)` |

## 2. GB/T Architectural Lineweight Hierarchy

| Layer Role | Lineweight (mm) | Linetype |
|---|---|---|
| Ground Baseline / Section Cut Bold / Inner Frame | `0.40 – 0.50` | `Continuous` |
| Cut Structural Walls (`WALL`), Columns (`COL`), Roof Eaves | `0.35` | `Continuous` |
| Facade Outlines, Roof Ridges, Dimension Oblique Ticks (`45°`) | `0.25 – 0.30` | `Continuous` |
| Windows, Doors, Arcs, Stairs, Balustrades, Room Text | `0.18` | `Continuous` |
| Sanitary/Kitchen Fixtures, Lower Floor Projections | `0.13` | `Continuous` / `DASHED` |
| Grid Axes (`AXIS`), Dimensions (`DIM`), Hatches (`HATCH`) | `0.09` | `CENTER` / `Continuous` |

## 3. Chinese Typography Rules (Zero `???` Glyphs)

- Set **both** `GB_FS` and `Standard` text styles to `simfang.ttf` (`FangSong`, GB2312 charset `134`, width factor `0.78 – 0.80`).
- When aligning `DBText` via .NET (`TextHorizontalMode.TextCenter` + `TextVerticalMode.TextVerticalMid`), always set BOTH `Position` and `AlignmentPoint` and call `t.AdjustAlignment(db)`.
- For `90°` CCW vertical Chinese text in `会签栏`, nudge `X` by `-0.5 mm` to compensate TrueType cap-height midline offset.

## 4. Headless `accoreconsole.exe` Monochrome Vector PDF Script

Save script in `gb18030` encoding for Chinese AutoCAD (`zh-CN`):

```text
_-PLOT
Y
Model
DWG To PDF.pc3
ISO full bleed A3 (420.00 x 297.00 毫米)
M
L
N
W
<wx1>,<wy1>
<wx2>,<wy2>
F
C
Y
monochrome.ctb
Y
A
"<output_pdf>"
N
Y
```

- For 3D Hidden-line verification renders, replace `W / coords` with `E` and replace `A` (`按显示`) with `H` (`传统隐藏`) after `_VPOINT -1,-1,0.72` + `_ZOOM E`.
- In .NET (`PlotEngineApi.cs`), always temporarily set `BACKGROUNDPLOT = 0` and `FILEDIA = 0`, inspect `ps.PlotPaperSize.X >= ps.PlotPaperSize.Y` before setting `PlotRotation`, and use unique GUID temp DWG filenames to avoid async `CloseAndDiscard()` file locks.
