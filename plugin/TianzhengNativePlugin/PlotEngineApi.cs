using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// Native AutoCAD 2024 / Tianzheng T30 Vector PDF Plotting & GB/T 50001 A3 Architectural Frame Engine (v0.5.0).
    /// Produces publication-grade Chinese architectural blueprint PDFs matching standard atlas (12YJ9-1) style:
    ///   - Pure white paper, crisp black monochrome vector CAD lines (TDbWall, Hatch, Doors, Windows, Axes, Dims)
    ///   - Standard GB/T A3 landscape sheet frame (25mm left binding margin, 10mm top/right/bottom margins)
    ///   - Left vertical signature/approval strip (会签栏: 审核 / 校对 / 设计 / 制图)
    ///   - Bottom-right title block (标题栏: 图名 / 图号 / 比例 / 页次)
    ///   - Automatic Chinese FangSong (仿宋) TrueType font normalization so zero '???' glyphs ever occur
    ///   - Architectural lineweight hierarchy (0.50mm frame, 0.35mm walls/cut, 0.18mm symbols, 0.09mm dims/hatches)
    ///   - Supports both 2D ModelSpace framing and 3D PaperSpace Layout framing!
    /// </summary>
    public static class PlotEngineApi
    {
        private const double PAPER_W = 420.0;
        private const double PAPER_H = 297.0;

        // GB/T 50001 A3 Landscape inner frame margins (mm)
        private const double MARGIN_L = 25.0;
        private const double MARGIN_R = 10.0;
        private const double MARGIN_T = 10.0;
        private const double MARGIN_B = 10.0;

        // =========================================================================
        // 1. OFF-SCREEN PREPARE PLOT DWG (ZERO UI INTERFERENCE!)
        //    Loads source_dwg into Side-Database, fixes fonts/lineweights/layers,
        //    adds GB/T A3 frame + 会签栏 + 标题栏, saves copy to output_dwg.
        // =========================================================================
        public static Dictionary<string, object> PreparePlotDwg(Dictionary<string, object> args)
        {
            string sourceDwg = JsonHelper.GetString(args, "source_dwg", "");
            string outputDwg = JsonHelper.GetString(args, "output_dwg", "");
            if (string.IsNullOrWhiteSpace(sourceDwg) || !File.Exists(sourceDwg))
                throw new ArgumentException("source_dwg not found: " + sourceDwg);
            if (string.IsNullOrWhiteSpace(outputDwg))
                throw new ArgumentException("output_dwg is required.");

            string title = JsonHelper.GetString(args, "title", Path.GetFileNameWithoutExtension(sourceDwg));
            string drawingNo = JsonHelper.GetString(args, "drawing_no", "建施-01");
            string pageNo = JsonHelper.GetString(args, "page_no", "1");
            string scaleText = JsonHelper.GetString(args, "scale_text", "1:100");
            string projectName = JsonHelper.GetString(args, "project_name", "");
            string signDraw = JsonHelper.GetString(args, "sign_draw", "");
            string signDesign = JsonHelper.GetString(args, "sign_design", "");
            string signCheck = JsonHelper.GetString(args, "sign_check", "");
            string signAudit = JsonHelper.GetString(args, "sign_audit", "");

            bool hide3dLayers = JsonHelper.GetBool(args, "hide_3d_layers", true);
            bool addFrame = JsonHelper.GetBool(args, "add_frame", true);
            bool is3dSheet = JsonHelper.GetBool(args, "is_3d_sheet", false);
            bool forceMono = JsonHelper.GetBool(args, "force_monochrome", true);
            bool showOuterTrim = JsonHelper.GetBool(args, "show_outer_trim", false);
            double padFactor = JsonHelper.GetDouble(args, "pad_factor", 1.0);
            string view3d = JsonHelper.GetString(args, "view_3d", "sw");
            string visualStyle3d = JsonHelper.GetString(args, "visual_style_3d", "Conceptual");

            string dir = Path.GetDirectoryName(outputDwg);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                double winX1 = 0, winY1 = 0, winX2 = PAPER_W, winY2 = PAPER_H;
                double frameScale = 1.0;
                int visibleCount = 0;
                string targetLayout = "Model";

                using (var db = new Database(false, true))
                {
                    try
                    {
                        db.ReadDwgFile(sourceDwg, FileOpenMode.OpenForReadAndAllShare, true, "");
                        db.CloseInput(true);
                        HostApplicationServices.WorkingDatabase = db;

                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            // A. Ensure crisp Chinese GB/T FangSong text style & upgrade Standard/SHX styles
                            ObjectId gbTextStyleId = EnsureChineseFonts(db, tr);

                            // B. Configure architectural layer visibility & lineweights
                            var hiddenLayers = ConfigureLayersForPlot(db, tr, hide3dLayers && !is3dSheet, forceMono && !is3dSheet);

                            // C. Compute exact visible 2D/3D model extents & normalize entity lineweights/colors
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double minX = double.MaxValue, minY = double.MaxValue;
                            double maxX = double.MinValue, maxY = double.MinValue;
                            double minZ = double.MaxValue, maxZ = double.MinValue;

                            foreach (ObjectId id in ms)
                            {
                                if (id.IsErased) continue;
                                Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                string lyrUp = (ent.Layer ?? "0").ToUpperInvariant();
                                if (hiddenLayers.Contains(lyrUp)) continue;

                                string cls = "";
                                try { cls = ent.GetRXClass().Name; } catch { }

                                // Normalize entity lineweight & TrueColor overrides for clean monochrome print
                                if (!is3dSheet)
                                {
                                    bool needWrite = false;
                                    LineWeight desiredLw = GetEntityDesiredLineWeight(cls, lyrUp);
                                    if (ent.LineWeight != desiredLw) needWrite = true;
                                    if (forceMono && ent.Color != null && ent.Color.ColorMethod == ColorMethod.ByColor) needWrite = true;
                                    if (needWrite)
                                    {
                                        try
                                        {
                                            ent.UpgradeOpen();
                                            ent.LineWeight = desiredLw;
                                            if (forceMono && ent.Color != null && ent.Color.ColorMethod == ColorMethod.ByColor)
                                                ent.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                                        }
                                        catch { }
                                    }
                                }

                                // Accumulate clean geometric extents
                                try
                                {
                                    Extents3d ext = ent.GeometricExtents;
                                    if (IsFinite(ext.MinPoint.X) && IsFinite(ext.MaxPoint.X) &&
                                        Math.Abs(ext.MinPoint.X) < 1e8 && Math.Abs(ext.MaxPoint.X) < 1e8 &&
                                        Math.Abs(ext.MinPoint.Y) < 1e8 && Math.Abs(ext.MaxPoint.Y) < 1e8)
                                    {
                                        if (ext.MinPoint.X < minX) minX = ext.MinPoint.X;
                                        if (ext.MinPoint.Y < minY) minY = ext.MinPoint.Y;
                                        if (ext.MinPoint.Z < minZ) minZ = ext.MinPoint.Z;
                                        if (ext.MaxPoint.X > maxX) maxX = ext.MaxPoint.X;
                                        if (ext.MaxPoint.Y > maxY) maxY = ext.MaxPoint.Y;
                                        if (ext.MaxPoint.Z > maxZ) maxZ = ext.MaxPoint.Z;
                                        visibleCount++;
                                    }
                                }
                                catch { }
                            }

                            if (visibleCount == 0 || minX >= maxX || minY >= maxY)
                            {
                                minX = 0; minY = 0; maxX = 20000; maxY = 15000;
                                minZ = 0; maxZ = 10000;
                            }

                            if (!is3dSheet)
                            {
                                // Ensure active ModelSpace viewport is strict TOP 2DWireframe
                                SetModelViewportTop2D(db, tr, (minX + maxX) / 2.0, (minY + maxY) / 2.0,
                                    Math.Max(maxX - minX, maxY - minY) * 1.25);

                                if (addFrame)
                                {
                                    // Usable drawing area inside inner frame [25..410] x [10..287],
                                    // keeping generous clearance ABOVE bottom-right 24mm title block (y=10..34)!
                                    double padL = 12.0 * padFactor;
                                    double padR = 12.0 * padFactor;
                                    double padT = 12.0 * padFactor;
                                    double padB = 30.0 * padFactor; // clears 24mm title block + 6mm breathing space!

                                    double ux1 = MARGIN_L + padL;
                                    double ux2 = PAPER_W - MARGIN_R - padR;
                                    double uy1 = MARGIN_B + padB;
                                    double uy2 = PAPER_H - MARGIN_T - padT;

                                    double usableW = ux2 - ux1;
                                    double usableH = uy2 - uy1;
                                    double dw = Math.Max(100.0, maxX - minX);
                                    double dh = Math.Max(100.0, maxY - minY);

                                    frameScale = Math.Max(dw / usableW, dh / usableH);
                                    double cxModel = (minX + maxX) / 2.0;
                                    double cyModel = (minY + maxY) / 2.0;
                                    double cxPaper = (ux1 + ux2) / 2.0;
                                    double cyPaper = (uy1 + uy2) / 2.0;

                                    double ox = cxModel - cxPaper * frameScale;
                                    double oy = cyModel - cyPaper * frameScale;

                                    DrawGbA3Frame(db, tr, ms, gbTextStyleId, ox, oy, frameScale,
                                        title, drawingNo, pageNo, scaleText, projectName,
                                        signDraw, signDesign, signCheck, signAudit, showOuterTrim);

                                    winX1 = ox;
                                    winY1 = oy;
                                    winX2 = ox + PAPER_W * frameScale;
                                    winY2 = oy + PAPER_H * frameScale;
                                }
                                else
                                {
                                    double margin = Math.Max(maxX - minX, maxY - minY) * 0.05;
                                    winX1 = minX - margin;
                                    winY1 = minY - margin;
                                    winX2 = maxX + margin;
                                    winY2 = maxY + margin;
                                }
                                targetLayout = "Model";
                            }
                            else
                            {
                                // 3D Sheet: Place GB/T A3 Frame on Paper Space ("Layout1") at exact 1:1 mm + 3D Viewport!
                                targetLayout = Setup3DPaperSpaceSheet(db, tr, gbTextStyleId,
                                    minX, minY, minZ, maxX, maxY, maxZ,
                                    view3d, visualStyle3d,
                                    title, drawingNo, pageNo, scaleText, projectName,
                                    signDraw, signDesign, signCheck, signAudit, showOuterTrim);
                                winX1 = 0; winY1 = 0; winX2 = PAPER_W; winY2 = PAPER_H;
                                frameScale = 1.0;
                            }

                            tr.Commit();
                        }

                        db.UpdateExt(true);
                        db.SaveAs(outputDwg, DwgVersion.Current);
                    }
                    finally
                    {
                        if (prevDb != null && !prevDb.IsDisposed)
                            HostApplicationServices.WorkingDatabase = prevDb;
                    }
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "source_dwg", sourceDwg },
                    { "output_dwg", outputDwg },
                    { "layout", targetLayout },
                    { "visible_entities", visibleCount },
                    { "frame_scale", Math.Round(frameScale, 3) },
                    { "window", new Dictionary<string, object> {
                        { "x1", Math.Round(winX1, 3) }, { "y1", Math.Round(winY1, 3) },
                        { "x2", Math.Round(winX2, 3) }, { "y2", Math.Round(winY2, 3) }
                    }}
                };
            }, 60000);
        }

        // =========================================================================
        // 2. NATIVE AUTOCAD VECTOR PDF PLOT (PlotEngine, ZERO DIALOGS!)
        // =========================================================================
        public static Dictionary<string, object> PlotPdf(Dictionary<string, object> args)
        {
            string outputPdf = JsonHelper.GetString(args, "output_pdf", "");
            if (string.IsNullOrWhiteSpace(outputPdf))
                throw new ArgumentException("output_pdf is required.");

            string dwgPath = JsonHelper.GetString(args, "dwg_path", "");
            string plotter = JsonHelper.GetString(args, "plotter", "DWG To PDF.pc3");
            string ctb = JsonHelper.GetString(args, "ctb", "monochrome.ctb");
            string paper = JsonHelper.GetString(args, "paper", "ISO_full_bleed_A3_(420.00_x_297.00_MM)");
            string layoutName = JsonHelper.GetString(args, "layout", "Model");
            bool landscape = JsonHelper.GetBool(args, "landscape", true);
            var winDict = JsonHelper.GetDict(args, "window");

            string dir = Path.GetDirectoryName(outputPdf);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(outputPdf))
            {
                try { File.Delete(outputPdf); } catch { }
            }

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                return PlotSingleDocOnIdle(dwgPath, outputPdf, plotter, ctb, paper, layoutName, landscape, winDict);
            }, 120000);
        }

        // =========================================================================
        // 3. ONE-CALL BATCH PLOT MULTI-SHEET ARCHITECTURAL DWG SET TO PDFS!
        // =========================================================================
        public static Dictionary<string, object> BatchPlotPdf(Dictionary<string, object> args)
        {
            var sheets = JsonHelper.GetList(args, "sheets");
            if (sheets.Count == 0)
                throw new ArgumentException("sheets array is required: [{dwg_path, output_pdf, title, drawing_no, page_no, ...}]");

            string defaultPlotter = JsonHelper.GetString(args, "plotter", "DWG To PDF.pc3");
            string defaultCtb = JsonHelper.GetString(args, "ctb", "monochrome.ctb");
            string defaultPaper = JsonHelper.GetString(args, "paper", "ISO_full_bleed_A3_(420.00_x_297.00_MM)");
            string defaultDraw = JsonHelper.GetString(args, "sign_draw", "");
            string defaultDesign = JsonHelper.GetString(args, "sign_design", "");
            string defaultCheck = JsonHelper.GetString(args, "sign_check", "");
            string defaultAudit = JsonHelper.GetString(args, "sign_audit", "");
            string defaultProject = JsonHelper.GetString(args, "project_name", "");
            string tempDir = JsonHelper.GetString(args, "temp_dir", Path.Combine(Path.GetTempPath(), "tzai_plot_framed"));
            bool keepFramed = JsonHelper.GetBool(args, "keep_framed_dwg", false);
            Directory.CreateDirectory(tempDir);

            var results = new List<Dictionary<string, object>>();
            int succeeded = 0;

            for (int i = 0; i < sheets.Count; i++)
            {
                var sh = sheets[i] as Dictionary<string, object>;
                if (sh == null) continue;

                string srcDwg = JsonHelper.GetString(sh, "dwg_path", "");
                string outPdf = JsonHelper.GetString(sh, "output_pdf", "");
                bool addFrame = JsonHelper.GetBool(sh, "add_frame", true);
                bool is3d = JsonHelper.GetBool(sh, "is_3d_sheet", false);
                string plotter = JsonHelper.GetString(sh, "plotter", defaultPlotter);
                string ctb = JsonHelper.GetString(sh, "ctb", is3d ? "acad.ctb" : defaultCtb);
                string paper = JsonHelper.GetString(sh, "paper", defaultPaper);

                string uid = Guid.NewGuid().ToString("N").Substring(0, 8);
                string framedDwg = Path.Combine(tempDir, string.Format("framed_{0:D2}_{1}.dwg", i + 1, uid));

                try
                {
                    var prepArgs = new Dictionary<string, object>
                    {
                        { "source_dwg", srcDwg },
                        { "output_dwg", framedDwg },
                        { "title", JsonHelper.GetString(sh, "title", Path.GetFileNameWithoutExtension(srcDwg)) },
                        { "drawing_no", JsonHelper.GetString(sh, "drawing_no", string.Format("建施-{0:D2}", i + 1)) },
                        { "page_no", JsonHelper.GetString(sh, "page_no", (i + 1).ToString()) },
                        { "scale_text", JsonHelper.GetString(sh, "scale_text", is3d ? "轴测" : "1:100") },
                        { "project_name", JsonHelper.GetString(sh, "project_name", defaultProject) },
                        { "sign_draw", JsonHelper.GetString(sh, "sign_draw", defaultDraw) },
                        { "sign_design", JsonHelper.GetString(sh, "sign_design", defaultDesign) },
                        { "sign_check", JsonHelper.GetString(sh, "sign_check", defaultCheck) },
                        { "sign_audit", JsonHelper.GetString(sh, "sign_audit", defaultAudit) },
                        { "hide_3d_layers", JsonHelper.GetBool(sh, "hide_3d_layers", !is3d) },
                        { "add_frame", addFrame },
                        { "is_3d_sheet", is3d },
                        { "force_monochrome", JsonHelper.GetBool(sh, "force_monochrome", !is3d) },
                        { "view_3d", JsonHelper.GetString(sh, "view_3d", "sw") },
                        { "visual_style_3d", JsonHelper.GetString(sh, "visual_style_3d", "Conceptual") }
                    };

                    var prepRes = PreparePlotDwg(prepArgs);
                    string targetLayout = JsonHelper.GetString(prepRes, "layout", "Model");
                    var winDict = JsonHelper.GetDict(prepRes, "window");

                    var plotArgs = new Dictionary<string, object>
                    {
                        { "dwg_path", framedDwg },
                        { "output_pdf", outPdf },
                        { "plotter", plotter },
                        { "ctb", ctb },
                        { "paper", paper },
                        { "layout", targetLayout },
                        { "landscape", true },
                        { "window", winDict }
                    };

                    var plotRes = PlotPdf(plotArgs);
                    plotRes["source_dwg"] = srcDwg;
                    plotRes["frame_scale"] = prepRes["frame_scale"];
                    if (keepFramed) plotRes["framed_dwg"] = framedDwg;
                    else
                    {
                        try { if (File.Exists(framedDwg)) File.Delete(framedDwg); } catch { }
                    }
                    results.Add(plotRes);
                    if (JsonHelper.GetBool(plotRes, "ok", false)) succeeded++;
                }
                catch (Exception ex)
                {
                    results.Add(new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "source_dwg", srcDwg },
                        { "output_pdf", outPdf },
                        { "error", ex.Message }
                    });
                }
            }

            return new Dictionary<string, object>
            {
                { "ok", succeeded == sheets.Count && succeeded > 0 },
                { "total", sheets.Count },
                { "succeeded", succeeded },
                { "results", results }
            };
        }

        // =========================================================================
        // INTERNAL: SILENT NATIVE AUTOCAD PLOT ENGINE EXECUTION
        // =========================================================================
        private static Dictionary<string, object> PlotSingleDocOnIdle(
            string dwgPath, string outputPdf, string plotter, string ctb,
            string paper, string layoutName, bool landscape, Dictionary<string, object> winDict)
        {
            Document prevDoc = Application.DocumentManager.MdiActiveDocument;
            Document openedDoc = null;
            object oldBgPlot = null;
            object oldFiledia = null;
            string matchedMedia = paper;
            string matchedCtb = ctb;

            try
            {
                oldBgPlot = Application.GetSystemVariable("BACKGROUNDPLOT");
                oldFiledia = Application.GetSystemVariable("FILEDIA");
                Application.SetSystemVariable("BACKGROUNDPLOT", 0);
                Application.SetSystemVariable("FILEDIA", 0);

                Document doc;
                if (!string.IsNullOrWhiteSpace(dwgPath))
                {
                    if (!File.Exists(dwgPath))
                        throw new FileNotFoundException("DWG file not found: " + dwgPath);
                    // Guard against AutoCAD auto-destroying a sole virgin Drawing1 tab on Open(),
                    // which would leave 0 open documents after CloseAndDiscard() during batch plotting.
                    if (Application.DocumentManager.Count <= 1 && (prevDoc == null || !File.Exists(prevDoc.Name)))
                    {
                        try { prevDoc = Application.DocumentManager.Add(""); } catch { }
                    }
                    openedDoc = Application.DocumentManager.Open(dwgPath, true);
                    Application.DocumentManager.MdiActiveDocument = openedDoc;
                    doc = openedDoc;
                }
                else
                {
                    doc = prevDoc;
                    if (doc == null)
                        throw new InvalidOperationException("No active AutoCAD document to plot.");
                }

                if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
                    throw new InvalidOperationException("AutoCAD PlotEngine is busy (ProcessPlotState=" + PlotFactory.ProcessPlotState + ").");

                Database db = doc.Database;
                HostApplicationServices.WorkingDatabase = db;

                using (doc.LockDocument())
                {
                    // Switch active layout if requested (e.g. "Layout1" for 3D sheets or "Model" for 2D sheets)
                    LayoutManager lm = LayoutManager.Current;
                    if (!string.IsNullOrWhiteSpace(layoutName) &&
                        !string.Equals(lm.CurrentLayout, layoutName, StringComparison.OrdinalIgnoreCase))
                    {
                        try { lm.CurrentLayout = layoutName; } catch { }
                    }

                    // If plotting a Paper Space layout, ensure all viewports are turned ON in live document context
                    if (!string.Equals(lm.CurrentLayout, "Model", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using (Transaction trVp = db.TransactionManager.StartTransaction())
                            {
                                ObjectId lidVp = lm.GetLayoutId(lm.CurrentLayout);
                                Layout layVp = (Layout)trVp.GetObject(lidVp, OpenMode.ForRead);
                                BlockTableRecord btrVp = (BlockTableRecord)trVp.GetObject(layVp.BlockTableRecordId, OpenMode.ForRead);
                                bool first = true;
                                foreach (ObjectId eid in btrVp)
                                {
                                    if (eid.IsErased) continue;
                                    Viewport vp = trVp.GetObject(eid, OpenMode.ForRead) as Viewport;
                                    if (vp == null) continue;
                                    if (first) { first = false; continue; }
                                    vp.UpgradeOpen();
                                    vp.On = true;
                                    try { vp.UpdateDisplay(); } catch { }
                                }
                                trVp.Commit();
                            }
                        }
                        catch { }
                    }

                    db.UpdateExt(true);
                    try { doc.Editor.Regen(); } catch { }

                    ObjectId layoutId = lm.GetLayoutId(lm.CurrentLayout);
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        Layout layout = (Layout)tr.GetObject(layoutId, OpenMode.ForRead);
                        using (PlotSettings ps = new PlotSettings(layout.ModelType))
                        {
                            ps.CopyFrom(layout);
                            PlotSettingsValidator psv = PlotSettingsValidator.Current;

                            // 1. Configure PDF Plotter (.pc3)
                            psv.SetPlotConfigurationName(ps, plotter, null);
                            psv.RefreshLists(ps);

                            // 2. Match exact canonical A3 media name cleanly regardless of AutoCAD language
                            matchedMedia = ResolveCanonicalMedia(psv, ps, paper);
                            psv.SetCanonicalMediaName(ps, matchedMedia);

                            // 3. Smart orientation detection from actual paper dimensions!
                            Point2d psize = ps.PlotPaperSize;
                            PlotRotation rot;
                            if (landscape)
                                rot = (psize.X >= psize.Y) ? PlotRotation.Degrees000 : PlotRotation.Degrees090;
                            else
                                rot = (psize.Y >= psize.X) ? PlotRotation.Degrees000 : PlotRotation.Degrees090;
                            psv.SetPlotRotation(ps, rot);

                            // 4. Configure Plot Area (exact Window if supplied, otherwise Extents)
                            bool hasWindow = winDict != null && winDict.ContainsKey("x1") && winDict.ContainsKey("x2") &&
                                             winDict.ContainsKey("y1") && winDict.ContainsKey("y2");
                            if (hasWindow)
                            {
                                double x1 = JsonHelper.GetDouble(winDict, "x1", 0);
                                double y1 = JsonHelper.GetDouble(winDict, "y1", 0);
                                double x2 = JsonHelper.GetDouble(winDict, "x2", PAPER_W);
                                double y2 = JsonHelper.GetDouble(winDict, "y2", PAPER_H);
                                Extents2d win = new Extents2d(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
                                psv.SetPlotWindowArea(ps, win);
                                psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                            }
                            else
                            {
                                psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Extents);
                            }

                            psv.SetUseStandardScale(ps, true);
                            psv.SetStdScaleType(ps, StdScaleType.ScaleToFit);
                            psv.SetPlotCentered(ps, true);

                            // 5. Apply Plot Style Table (monochrome.ctb / acad.ctb / TArch30V1.ctb) + Lineweights!
                            if (!string.IsNullOrWhiteSpace(ctb))
                            {
                                matchedCtb = ResolveStyleSheet(psv, ps, ctb);
                                if (!string.IsNullOrEmpty(matchedCtb))
                                    psv.SetCurrentStyleSheet(ps, matchedCtb);
                            }
                            ps.PlotPlotStyles = true;
                            ps.PrintLineweights = true;
                            ps.ScaleLineweights = false;

                            // 6. Validate PlotInfo
                            using (PlotInfo pi = new PlotInfo())
                            {
                                pi.Layout = layout.ObjectId;
                                pi.OverrideSettings = ps;

                                using (PlotInfoValidator piv = new PlotInfoValidator())
                                {
                                    piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
                                    piv.Validate(pi);
                                }

                                // 7. Execute Silent In-Process Vector PDF Generation!
                                using (PlotEngine pe = PlotFactory.CreatePublishEngine())
                                {
                                    pe.BeginPlot(null, null);
                                    pe.BeginDocument(pi, doc.Name, null, 1, true, outputPdf);
                                    using (PlotPageInfo ppi = new PlotPageInfo())
                                    {
                                        pe.BeginPage(ppi, pi, true, null);
                                        pe.BeginGenerateGraphics(null);
                                        pe.EndGenerateGraphics(null);
                                        pe.EndPage(null);
                                    }
                                    pe.EndDocument(null);
                                    pe.EndPlot(null);
                                }
                            }
                        }
                        tr.Commit();
                    }
                }
            }
            finally
            {
                if (prevDoc != null && !prevDoc.IsDisposed)
                {
                    try
                    {
                        Application.DocumentManager.MdiActiveDocument = prevDoc;
                        HostApplicationServices.WorkingDatabase = prevDoc.Database;
                    }
                    catch { }
                }
                if (openedDoc != null && !openedDoc.IsDisposed)
                {
                    try { openedDoc.CloseAndDiscard(); } catch { }
                }
                try { if (oldBgPlot != null) Application.SetSystemVariable("BACKGROUNDPLOT", oldBgPlot); } catch { }
                try { if (oldFiledia != null) Application.SetSystemVariable("FILEDIA", oldFiledia); } catch { }
            }

            bool exists = File.Exists(outputPdf);
            long size = exists ? new FileInfo(outputPdf).Length : 0;

            return new Dictionary<string, object>
            {
                { "ok", exists && size > 500 },
                { "output_pdf", outputPdf },
                { "size_bytes", size },
                { "plotter", plotter },
                { "media", matchedMedia },
                { "ctb", matchedCtb },
                { "layout", layoutName }
            };
        }

        private static string ResolveCanonicalMedia(PlotSettingsValidator psv, PlotSettings ps, string requested)
        {
            var list = psv.GetCanonicalMediaNameList(ps);
            if (list == null || list.Count == 0) return requested;

            // Exact match
            foreach (string m in list)
                if (string.Equals(m, requested, StringComparison.OrdinalIgnoreCase))
                    return m;

            // Prefer full bleed A3 landscape (420 x 297)
            foreach (string m in list)
                if (m.IndexOf("full_bleed", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("420", StringComparison.OrdinalIgnoreCase) >= 0)
                    return m;

            // Any A3 420x297
            foreach (string m in list)
                if (m.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("420", StringComparison.OrdinalIgnoreCase) >= 0)
                    return m;

            // Any A3
            foreach (string m in list)
                if (m.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0)
                    return m;

            return list[0];
        }

        private static string ResolveStyleSheet(PlotSettingsValidator psv, PlotSettings ps, string requested)
        {
            var list = psv.GetPlotStyleSheetList();
            if (list == null || list.Count == 0) return requested;
            foreach (string s in list)
                if (string.Equals(s, requested, StringComparison.OrdinalIgnoreCase))
                    return s;
            foreach (string s in list)
                if (s.IndexOf("monochrome", StringComparison.OrdinalIgnoreCase) >= 0)
                    return s;
            return "";
        }

        // =========================================================================
        // INTERNAL: CHINESE FANGSONG FONT & ARCHITECTURAL LAYER NORMALIZATION
        // =========================================================================
        private static ObjectId EnsureChineseFonts(Database db, Transaction tr)
        {
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            // Charset 134 = GB2312_CHARSET, PitchAndFamily 49 = FF_MODERN | FIXED_PITCH
            var gbFont = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("FangSong", false, false, 134, 49);

            // Upgrade Standard (and any SHX-only text styles lacking Chinese bigfont) so existing Chinese labels never become '???'
            foreach (ObjectId sid in tst)
            {
                if (sid.IsErased) continue;
                TextStyleTableRecord tstr = tr.GetObject(sid, OpenMode.ForRead) as TextStyleTableRecord;
                if (tstr == null) continue;
                string name = tstr.Name ?? "";
                bool isStd = string.Equals(name, "Standard", StringComparison.OrdinalIgnoreCase);
                bool hasNoBigFont = string.IsNullOrWhiteSpace(tstr.BigFontFileName) &&
                                    (tstr.Font == null || string.IsNullOrWhiteSpace(tstr.Font.TypeFace));
                if (isStd || hasNoBigFont)
                {
                    try
                    {
                        tstr.UpgradeOpen();
                        tstr.FileName = "";
                        tstr.BigFontFileName = "";
                        tstr.Font = gbFont;
                        if (tstr.XScale <= 0.1 || tstr.XScale > 1.2) tstr.XScale = 0.80;
                    }
                    catch { }
                }
            }

            // Create/update dedicated GB_FS style for our GB/T engineering frame & title block
            if (tst.Has("GB_FS"))
            {
                ObjectId id = tst["GB_FS"];
                TextStyleTableRecord rec = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForWrite);
                rec.Font = gbFont;
                rec.XScale = 0.78;
                return id;
            }
            else
            {
                tst.UpgradeOpen();
                var rec = new TextStyleTableRecord();
                rec.Name = "GB_FS";
                rec.Font = gbFont;
                rec.XScale = 0.78;
                ObjectId id = tst.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
                return id;
            }
        }

        private static HashSet<string> ConfigureLayersForPlot(Database db, Transaction tr, bool hide3dLayers, bool forceMono)
        {
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

            foreach (ObjectId lid in lt)
            {
                if (lid.IsErased) continue;
                LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lid, OpenMode.ForWrite);
                string up = (ltr.Name ?? "").ToUpperInvariant();

                // Always hide hatch construction boundary layer & Defpoints
                bool shouldHide = (up == "HATCH_BOUND" || up == "DEFPOINTS");
                if (hide3dLayers && (up.EndsWith("_3D") || up == "SLAB_3D" || up == "WALL_3D" || up == "WINDOW_3D" ||
                                     up == "DOOR_3D" || up == "COL_3D" || up == "STAIR_3D" || up == "ROOF_3D" || up == "BALC_3D"))
                {
                    shouldHide = true;
                }

                if (shouldHide)
                {
                    ltr.IsOff = true;
                    ltr.IsPlottable = false;
                    hidden.Add(up);
                    continue;
                }

                if (ltr.IsOff || ltr.IsFrozen)
                {
                    hidden.Add(up);
                    continue;
                }

                ltr.LineWeight = GetLayerDesiredLineWeight(up);
                if (forceMono && ltr.Color != null && ltr.Color.ColorMethod == ColorMethod.ByColor)
                {
                    ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                }
            }
            return hidden;
        }

        private static LineWeight GetLayerDesiredLineWeight(string lyrUp)
        {
            if (lyrUp.Contains("GB_FRAME_INNER")) return LineWeight.LineWeight050;
            if (lyrUp.Contains("GB_FRAME_THIN") || lyrUp.Contains("GB_FRAME_TEXT")) return LineWeight.LineWeight018;
            if (lyrUp.Contains("GB_FRAME_OUTER")) return LineWeight.LineWeight013;

            if (lyrUp.Contains("WALL") || lyrUp.Contains("COL") || lyrUp.Contains("SEC_CUT") || lyrUp.Contains("GROUND"))
                return LineWeight.LineWeight035;
            if (lyrUp.Contains("AXIS") || lyrUp.Contains("DOTE") || lyrUp.Contains("DIM") || lyrUp.Contains("HATCH"))
                return LineWeight.LineWeight009;
            if (lyrUp.Contains("TITLE") || lyrUp.Contains("ROOF") || lyrUp.Contains("ELEV") || lyrUp.Contains("SEC"))
                return LineWeight.LineWeight025;
            if (lyrUp.Contains("WINDOW") || lyrUp.Contains("DOOR") || lyrUp.Contains("STAIR") || lyrUp.Contains("FIXTURE") ||
                lyrUp.Contains("SYMBOL") || lyrUp.Contains("TEXT") || lyrUp.Contains("BALC"))
                return LineWeight.LineWeight018;
            return LineWeight.LineWeight018;
        }

        private static LineWeight GetEntityDesiredLineWeight(string cls, string lyrUp)
        {
            string cu = (cls ?? "").ToUpperInvariant();
            if (cu.Contains("TDBWALL")) return LineWeight.LineWeight035;
            if (cu.Contains("HATCH")) return LineWeight.LineWeight009;
            return LineWeight.ByLayer;
        }

        private static void EnsureFrameLayer(Database db, Transaction tr, string name, LineWeight lw, short aci)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(name))
            {
                lt.UpgradeOpen();
                var ltr = new LayerTableRecord();
                ltr.Name = name;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
                ltr.LineWeight = lw;
                ltr.IsPlottable = true;
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
            else
            {
                var ltr = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite);
                ltr.IsOff = false;
                ltr.IsFrozen = false;
                ltr.IsPlottable = true;
                ltr.LineWeight = lw;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
            }
        }

        // =========================================================================
        // INTERNAL: EXACT GB/T 50001 A3 LANDSCAPE ARCHITECTURAL FRAME BUILDER
        //           (Matches 12YJ9-1 Blueprint Atlas Style 1-to-1!)
        // =========================================================================
        private static void DrawGbA3Frame(
            Database db, Transaction tr, BlockTableRecord space, ObjectId textStyleId,
            double ox, double oy, double S,
            string title, string drawingNo, string pageNo, string scaleText, string projectName,
            string signDraw, string signDesign, string signCheck, string signAudit, bool showOuterTrim)
        {
            EnsureFrameLayer(db, tr, "GB_FRAME_OUTER", LineWeight.LineWeight013, 7);
            EnsureFrameLayer(db, tr, "GB_FRAME_INNER", LineWeight.LineWeight050, 7);
            EnsureFrameLayer(db, tr, "GB_FRAME_THIN", LineWeight.LineWeight018, 7);
            EnsureFrameLayer(db, tr, "GB_FRAME_TEXT", LineWeight.LineWeight018, 7);

            Func<double, double> X = px => ox + px * S;
            Func<double, double> Y = py => oy + py * S;

            // Optional fine outer paper trim border (at [0..420] x [0..297])
            if (showOuterTrim)
            {
                AddPolyRect(tr, space, X(0), Y(0), X(PAPER_W), Y(PAPER_H), "GB_FRAME_OUTER", 0.0);
            }

            // 1. BOLD INNER DRAWING FRAME (内图框: x=25..410, y=10..287, constant width = 0.50mm)
            double fx1 = MARGIN_L;
            double fx2 = PAPER_W - MARGIN_R;
            double fy1 = MARGIN_B;
            double fy2 = PAPER_H - MARGIN_T;
            double boldW = 0.45 * S;
            double medW = 0.20 * S;

            AddPolyRect(tr, space, X(fx1), Y(fy1), X(fx2), Y(fy2), "GB_FRAME_INNER", boldW);

            // 2. LEFT VERTICAL SIGNATURE / APPROVAL STRIP (会签栏: flush against left edge of inner frame!)
            //    Matches 12YJ9-1 exactly: top y=287 down to y=107 (4 sections x 45mm = 180mm), width 16mm (x=9..25)
            double sx1 = 9.0;
            double sx2 = fx1; // 25.0 (flush with inner frame!)
            double sxMid = (sx1 + sx2) / 2.0; // 17.0
            double secH = 45.0;  // 20mm role box + 25mm name/sign box
            double roleH = 20.0;
            double topY = fy2;   // 287.0
            double botY = topY - 4.0 * secH; // 107.0

            // Outer rectangle of 会签栏
            AddPolyRect(tr, space, X(sx1), Y(botY), X(sx2), Y(topY), "GB_FRAME_THIN", medW);

            string[] roles = new[] { "审  核", "校  对", "设  计", "制  图" };
            string[] names = new[] { signAudit, signCheck, signDesign, signDraw };

            for (int i = 0; i < 4; i++)
            {
                double yTopSec = topY - i * secH;
                double ySplit = yTopSec - (secH - roleH); // bottom of name/sign box, top of role box
                double yBotSec = yTopSec - secH;

                // Horizontal divider between name/sign box and role box
                AddLine(tr, space, X(sx1), Y(ySplit), X(sx2), Y(ySplit), "GB_FRAME_THIN");

                // Horizontal divider below role box (between sections)
                if (i < 3)
                    AddLine(tr, space, X(sx1), Y(yBotSec), X(sx2), Y(yBotSec), "GB_FRAME_THIN");

                // Vertical split line inside the upper name/sign box (left = printed name, right = signature)
                AddLine(tr, space, X(sxMid), Y(ySplit), X(sxMid), Y(yTopSec), "GB_FRAME_THIN");

                // Role label centered vertically rotated 90 deg CCW (reading bottom-to-top just like 12YJ9-1!)
                // Slight -0.55mm X nudge compensates TrueType cap-height midline on 90deg rotated Chinese glyphs
                AddCenteredText(db, tr, space, textStyleId, roles[i],
                    X((sx1 + sx2) / 2.0 - 0.55), Y((yBotSec + ySplit) / 2.0),
                    4.2 * S, Math.PI / 2.0, "GB_FRAME_TEXT");

                // Optional name inside left sub-column of name/sign box
                if (!string.IsNullOrWhiteSpace(names[i]))
                {
                    AddCenteredText(db, tr, space, textStyleId, names[i],
                        X((sx1 + sxMid) / 2.0 - 0.45), Y((ySplit + yTopSec) / 2.0),
                        3.8 * S, Math.PI / 2.0, "GB_FRAME_TEXT");
                }
            }

            // 3. BOTTOM-RIGHT TITLE BLOCK (标题栏: flush inside bottom-right corner of inner frame!)
            //    Width = 152mm (x=258..410), Height = 24mm (y=10..34)
            //    Left main box (258..354, 96mm): Sheet Title (and optional project subtitle)
            //    Right 3-row info table (354..410, 56mm): 图号 / 比例 / 页次 (each row 8mm tall!)
            double tx1 = 258.0;
            double tx2 = fx2;  // 410.0
            double ty1 = fy1;  // 10.0
            double ty2 = fy1 + 24.0; // 34.0
            double txSplit = 354.0;  // 96mm for title, 56mm for right table
            double txLabel = 376.0;  // 22mm for label, 34mm for value

            // Bold outer title block frame (matching 12YJ9-1 bold title box)
            AddPolyRect(tr, space, X(tx1), Y(ty1), X(tx2), Y(ty2), "GB_FRAME_INNER", boldW);

            // Inner vertical dividers
            AddLine(tr, space, X(txSplit), Y(ty1), X(txSplit), Y(ty2), "GB_FRAME_THIN");
            AddLine(tr, space, X(txLabel), Y(ty1), X(txLabel), Y(ty2), "GB_FRAME_THIN");

            // Inner horizontal dividers for 3 rows (8mm each: y=18, y=26)
            AddLine(tr, space, X(txSplit), Y(ty1 + 8.0), X(tx2), Y(ty1 + 8.0), "GB_FRAME_THIN");
            AddLine(tr, space, X(txSplit), Y(ty1 + 16.0), X(tx2), Y(ty1 + 16.0), "GB_FRAME_THIN");

            // Main Title inside left cell
            double titleCx = (tx1 + txSplit) / 2.0;
            if (!string.IsNullOrWhiteSpace(projectName))
            {
                AddLine(tr, space, X(tx1), Y(ty1 + 16.0), X(txSplit), Y(ty1 + 16.0), "GB_FRAME_THIN");
                AddCenteredText(db, tr, space, textStyleId, projectName,
                    X(titleCx), Y(ty1 + 20.0), 4.2 * S, 0.0, "GB_FRAME_TEXT");
                double th = title.Length > 14 ? 4.6 : (title.Length > 10 ? 5.2 : 6.0);
                AddCenteredText(db, tr, space, textStyleId, title,
                    X(titleCx), Y(ty1 + 8.0), th * S, 0.0, "GB_FRAME_TEXT");
            }
            else
            {
                double th = title.Length > 14 ? 5.0 : (title.Length > 10 ? 5.8 : 6.8);
                AddCenteredText(db, tr, space, textStyleId, title,
                    X(titleCx), Y((ty1 + ty2) / 2.0), th * S, 0.0, "GB_FRAME_TEXT");
            }

            // Right table rows (top to bottom): 图集号/图号, 比例, 页次
            double lblCx = (txSplit + txLabel) / 2.0;
            double valCx = (txLabel + tx2) / 2.0;
            AddCenteredText(db, tr, space, textStyleId, "图  号", X(lblCx), Y(ty1 + 20.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, textStyleId, drawingNo, X(valCx), Y(ty1 + 20.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");

            AddCenteredText(db, tr, space, textStyleId, "比  例", X(lblCx), Y(ty1 + 12.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, textStyleId, scaleText, X(valCx), Y(ty1 + 12.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");

            AddCenteredText(db, tr, space, textStyleId, "页  次", X(lblCx), Y(ty1 + 4.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, textStyleId, pageNo, X(valCx), Y(ty1 + 4.0), 3.8 * S, 0.0, "GB_FRAME_TEXT");
        }

        // =========================================================================
        // INTERNAL: 3D PAPER SPACE LAYOUT WITH GB/T A3 FRAME + 3D ISOMETRIC VIEWPORT
        // =========================================================================
        private static string Setup3DPaperSpaceSheet(
            Database db, Transaction tr, ObjectId textStyleId,
            double minX, double minY, double minZ, double maxX, double maxY, double maxZ,
            string view3d, string visualStyle3d,
            string title, string drawingNo, string pageNo, string scaleText, string projectName,
            string signDraw, string signDesign, string signCheck, string signAudit, bool showOuterTrim)
        {
            DBDictionary layoutDict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            string chosenName = "Layout1";
            ObjectId layoutId = ObjectId.Null;

            foreach (DBDictionaryEntry entry in layoutDict)
            {
                if (!string.Equals(entry.Key, "Model", StringComparison.OrdinalIgnoreCase))
                {
                    chosenName = entry.Key;
                    layoutId = entry.Value;
                    break;
                }
            }

            if (layoutId.IsNull)
                throw new InvalidOperationException("No Paper Space layout found for 3D sheet.");

            Layout layout = (Layout)tr.GetObject(layoutId, OpenMode.ForWrite);
            BlockTableRecord ps = (BlockTableRecord)tr.GetObject(layout.BlockTableRecordId, OpenMode.ForWrite);

            // Clear any existing paper space entities (except the mandatory first paperspace viewport #1)
            bool keptFirstVp = false;
            foreach (ObjectId eid in ps)
            {
                if (eid.IsErased) continue;
                Entity e = tr.GetObject(eid, OpenMode.ForWrite) as Entity;
                if (e == null) continue;
                if (e is Viewport && !keptFirstVp)
                {
                    keptFirstVp = true;
                    continue;
                }
                e.Erase();
            }

            // Create clean 3D Viewport inside inner frame above title block: [28..407] x [36..284]
            EnsureFrameLayer(db, tr, "VP_BOUND", LineWeight.LineWeight009, 7);
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has("VP_BOUND"))
            {
                var vpl = (LayerTableRecord)tr.GetObject(lt["VP_BOUND"], OpenMode.ForWrite);
                vpl.IsPlottable = false;
            }

            double vx1 = 28.0, vx2 = 407.0, vy1 = 36.0, vy2 = 284.0;
            var vp = new Viewport();
            vp.SetDatabaseDefaults();
            vp.Layer = "VP_BOUND";
            vp.CenterPoint = new Point3d((vx1 + vx2) / 2.0, (vy1 + vy2) / 2.0, 0);
            vp.Width = vx2 - vx1;
            vp.Height = vy2 - vy1;

            Vector3d dir;
            switch ((view3d ?? "sw").ToLowerInvariant())
            {
                case "se": dir = new Vector3d(1, -1, 0.85); break;
                case "ne": dir = new Vector3d(1, 1, 0.85); break;
                case "nw": dir = new Vector3d(-1, 1, 0.85); break;
                case "front": dir = new Vector3d(0, -1, 0.25); break;
                default: dir = new Vector3d(-1, -1, 0.85); break;
            }

            Point3d target = new Point3d((minX + maxX) / 2.0, (minY + maxY) / 2.0, (minZ + maxZ) / 2.0);
            double diag = Math.Max(5000.0, new Point3d(minX, minY, minZ).DistanceTo(new Point3d(maxX, maxY, maxZ)));

            vp.ViewDirection = dir;
            vp.ViewTarget = target;
            vp.ViewCenter = Point2d.Origin;
            vp.ViewHeight = diag * 0.78;
            vp.ShadePlot = ShadePlotType.AsDisplayed;

            // Assign Conceptual / Shaded visual style to viewport
            DBDictionary vsDict = tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
            if (vsDict != null)
            {
                foreach (DBDictionaryEntry entry in vsDict)
                {
                    if (string.Equals(entry.Key, visualStyle3d, StringComparison.OrdinalIgnoreCase) ||
                        entry.Key.IndexOf(visualStyle3d, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        vp.VisualStyleId = entry.Value;
                        break;
                    }
                }
            }

            ps.AppendEntity(vp);
            tr.AddNewlyCreatedDBObject(vp, true);
            try { vp.On = true; } catch { }

            // Draw matching GB/T A3 Frame directly on Paper Space at exact 1:1 mm!
            DrawGbA3Frame(db, tr, ps, textStyleId, 0.0, 0.0, 1.0,
                title, drawingNo, pageNo, scaleText, projectName,
                signDraw, signDesign, signCheck, signAudit, showOuterTrim);

            return chosenName;
        }

        private static void SetModelViewportTop2D(Database db, Transaction tr, double cx, double cy, double span)
        {
            ObjectId wireId = ObjectId.Null;
            DBDictionary vsDict = tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
            if (vsDict != null)
            {
                foreach (DBDictionaryEntry entry in vsDict)
                {
                    if (string.Equals(entry.Key, "2dWireframe", StringComparison.OrdinalIgnoreCase))
                    {
                        wireId = entry.Value;
                        break;
                    }
                }
            }

            ViewportTable vt = (ViewportTable)tr.GetObject(db.ViewportTableId, OpenMode.ForRead);
            if (vt.Has("*Active"))
            {
                ViewportTableRecord vp = (ViewportTableRecord)tr.GetObject(vt["*Active"], OpenMode.ForWrite);
                vp.ViewDirection = new Vector3d(0, 0, 1);
                vp.Target = new Point3d(cx, cy, 0);
                vp.CenterPoint = Point2d.Origin;
                vp.Height = Math.Max(1000.0, span);
                vp.Width = Math.Max(1400.0, span * (PAPER_W / PAPER_H));
                if (!wireId.IsNull) vp.VisualStyleId = wireId;
            }
        }

        private static void AddPolyRect(Transaction tr, BlockTableRecord btr, double x1, double y1, double x2, double y2, string layer, double constWidth)
        {
            var pl = new Polyline();
            pl.AddVertexAt(0, new Point2d(x1, y1), 0, constWidth, constWidth);
            pl.AddVertexAt(1, new Point2d(x2, y1), 0, constWidth, constWidth);
            pl.AddVertexAt(2, new Point2d(x2, y2), 0, constWidth, constWidth);
            pl.AddVertexAt(3, new Point2d(x1, y2), 0, constWidth, constWidth);
            pl.Closed = true;
            pl.Layer = layer;
            pl.LineWeight = LineWeight.ByLayer;
            btr.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
        }

        private static void AddLine(Transaction tr, BlockTableRecord btr, double x1, double y1, double x2, double y2, string layer)
        {
            var ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            ln.Layer = layer;
            ln.LineWeight = LineWeight.ByLayer;
            btr.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
        }

        private static void AddCenteredText(Database db, Transaction tr, BlockTableRecord btr, ObjectId styleId,
            string text, double cx, double cy, double height, double rotRad, string layer)
        {
            var t = new DBText();
            t.SetDatabaseDefaults(db);
            t.Layer = layer;
            t.TextStyleId = styleId;
            t.Height = height;
            t.WidthFactor = 0.78;
            t.Rotation = rotRad;
            t.TextString = text ?? "";
            t.HorizontalMode = TextHorizontalMode.TextCenter;
            t.VerticalMode = TextVerticalMode.TextVerticalMid;
            t.Position = new Point3d(cx, cy, 0);
            t.AlignmentPoint = new Point3d(cx, cy, 0);
            t.LineWeight = LineWeight.ByLayer;
            btr.AppendEntity(t);
            tr.AddNewlyCreatedDBObject(t, true);
            try { t.AdjustAlignment(db); } catch { }
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
