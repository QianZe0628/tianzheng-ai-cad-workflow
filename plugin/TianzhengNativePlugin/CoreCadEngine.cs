using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(TianzhengCoreEngine.CoreCommands))]

namespace TianzhengCoreEngine
{
    /// <summary>
    /// Headless AutoCAD Core Engine (accoreconsole.exe) — Zero GUI, <1s execution,
    /// 100% Universal AC1027 (AutoCAD 2013/2018/2020/2024 + Tianzheng T20 & T30 identical!) DWG Builder
    /// + Native Vector GB/T 50001 A3 Monochrome PDF Plotter!
    /// </summary>
    public class CoreCommands
    {
        private const double PAPER_W = 420.0;
        private const double PAPER_H = 297.0;
        private const double MARGIN_L = 25.0;
        private const double MARGIN_R = 10.0;
        private const double MARGIN_T = 10.0;
        private const double MARGIN_B = 10.0;

        [CommandMethod("TZCOREBUILD", CommandFlags.Session)]
        public void CmdBuild()
        {
            Editor ed = Application.DocumentManager.MdiActiveDocument.Editor;
            string specPath = Environment.GetEnvironmentVariable("TZCORE_SPEC");
            if (string.IsNullOrWhiteSpace(specPath) || !File.Exists(specPath))
            {
                ed.WriteMessage("\n[TZCORE] ERROR: TZCORE_SPEC env var missing or file not found.");
                return;
            }

            try
            {
                string json = File.ReadAllText(specPath, System.Text.Encoding.UTF8);
                var spec = TianzhengNativePlugin.JsonHelper.DeserializeDict(json);
                RunBuild(spec, ed);
                ed.WriteMessage("\n[TZCORE] SUCCESS!");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\n[TZCORE] EXCEPTION: " + ex.ToString());
            }
        }

        private static void RunBuild(Dictionary<string, object> spec, Editor ed)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;

            string outDwg = TianzhengNativePlugin.JsonHelper.GetString(spec, "output_dwg", "");
            string outPdf = TianzhengNativePlugin.JsonHelper.GetString(spec, "output_pdf", "");
            string outFramedDwg = TianzhengNativePlugin.JsonHelper.GetString(spec, "output_framed_dwg", "");
            bool is3d = TianzhengNativePlugin.JsonHelper.GetBool(spec, "is_3d", false);
            string view3d = TianzhengNativePlugin.JsonHelper.GetString(spec, "view_3d", "sw");
            string visualStyle = TianzhengNativePlugin.JsonHelper.GetString(spec, "visual_style", is3d ? "Conceptual" : "2dWireframe");
            string dwgVerStr = TianzhengNativePlugin.JsonHelper.GetString(spec, "dwg_version", "AC1027");

            DwgVersion saveVer = DwgVersion.AC1027; // AutoCAD 2013-2017/2018/2020/2024 universal!
            if (string.Equals(dwgVerStr, "AC1032", StringComparison.OrdinalIgnoreCase)) saveVer = DwgVersion.AC1032;
            else if (string.Equals(dwgVerStr, "AC1024", StringComparison.OrdinalIgnoreCase)) saveVer = DwgVersion.AC1024;

            using (doc.LockDocument())
            {
                // Ensure pure clean slate in ModelSpace
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    foreach (ObjectId eid in ms)
                    {
                        if (!eid.IsErased)
                        {
                            Entity e = tr.GetObject(eid, OpenMode.ForWrite) as Entity;
                            if (e != null) e.Erase();
                        }
                    }

                    // 1. Setup standard engineering linetypes (CENTER / DASHED), FangSong font, GB/T DimStyle
                    EnsureEngineeringLinetypes(db, tr);
                    ObjectId gbTextStyleId = EnsureChineseFontStyle(db, tr, "GB_FS", "FangSong", 0.78);
                    EnsureChineseFontStyle(db, tr, "Standard", "FangSong", 0.80);
                    ObjectId gbDimStyleId = EnsureGbDimStyle(db, tr, gbTextStyleId);

                    // 2. Setup custom layers from spec
                    var layersSpec = TianzhengNativePlugin.JsonHelper.GetList(spec, "layers");
                    foreach (object o in layersSpec)
                    {
                        var ld = o as Dictionary<string, object>;
                        if (ld == null) continue;
                        EnsureLayer(db, tr,
                            TianzhengNativePlugin.JsonHelper.GetString(ld, "name", "0"),
                            (short)TianzhengNativePlugin.JsonHelper.GetInt(ld, "color", 7),
                            ParseLineWeight(TianzhengNativePlugin.JsonHelper.GetDouble(ld, "lineweight", 0.18)),
                            TianzhengNativePlugin.JsonHelper.GetString(ld, "linetype", "Continuous"));
                    }

                    // 3. Draw all entities from spec!
                    DrawSpecEntities(db, tr, ms, spec, gbTextStyleId, gbDimStyleId, ed);

                    tr.Commit();
                }

                // Set LTSCALE cleanly for 1:100 architectural millimeter scale (1000mm dashed/axis pattern!)
                try
                {
                    db.Ltscale = TianzhengNativePlugin.JsonHelper.GetDouble(spec, "ltscale", 100.0);
                    db.Celtscale = 1.0;
                    db.Pdmode = 0;
                    db.Insunits = UnitsValue.Millimeters;
                }
                catch { }

                db.UpdateExt(true);

                // Set camera view & visual style (top 2D or 3D SW/SE/NE/NW)
                ApplyViewportCamera(db, view3d, visualStyle, is3d);

                // Save clean editable DWG (AC1027 universal for T20/CAD2020 & T30/CAD2024!)
                if (!string.IsNullOrWhiteSpace(outDwg))
                {
                    string dir = Path.GetDirectoryName(outDwg);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    db.SaveAs(outDwg, saveVer);
                    ed.WriteMessage("\n[TZCORE] Saved DWG: " + outDwg);
                }

                // Multi-angle 3D verification PDF renders (if requested!)
                var views3d = TianzhengNativePlugin.JsonHelper.GetList(spec, "verify_views_3d");
                foreach (object vo in views3d)
                {
                    var vd = vo as Dictionary<string, object>;
                    if (vd == null) continue;
                    string vname = TianzhengNativePlugin.JsonHelper.GetString(vd, "view", "sw");
                    string vpdf = TianzhengNativePlugin.JsonHelper.GetString(vd, "pdf", "");
                    string vctb = TianzhengNativePlugin.JsonHelper.GetString(vd, "ctb", "acad.ctb");
                    string vshade = TianzhengNativePlugin.JsonHelper.GetString(vd, "shade", "Hidden");
                    if (string.IsNullOrWhiteSpace(vpdf)) continue;
                    ApplyViewportCamera(db, vname, "Conceptual", true);
                    PlotCurrentLayout(doc, vpdf, "DWG To PDF.pc3", vctb, "ISO_full_bleed_A3_(420.00_x_297.00_MM)",
                        true, false, 0, 0, 0, 0, vshade);
                    ed.WriteMessage("\n[TZCORE] Plotted 3D verify view [" + vname + "]: " + vpdf);
                }

                // Plot GB/T A3 Landscape Framed PDF if output_pdf is requested!
                if (!string.IsNullOrWhiteSpace(outPdf))
                {
                    var frameDict = TianzhengNativePlugin.JsonHelper.GetDict(spec, "frame");
                    bool addFrame = frameDict.Count > 0 && TianzhengNativePlugin.JsonHelper.GetBool(frameDict, "enabled", true);
                    string ctb = TianzhengNativePlugin.JsonHelper.GetString(spec, "ctb", is3d ? "acad.ctb" : "monochrome.ctb");

                    if (!is3d)
                    {
                        double wx1 = 0, wy1 = 0, wx2 = PAPER_W, wy2 = PAPER_H;
                        bool hasWin = false;

                        if (addFrame)
                        {
                            using (Transaction tr = db.TransactionManager.StartTransaction())
                            {
                                ObjectId gbTextStyleId = EnsureChineseFontStyle(db, tr, "GB_FS", "FangSong", 0.78);
                                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                                Extents3d ext = ComputeVisibleExtents(tr, ms);
                                double padFactor = TianzhengNativePlugin.JsonHelper.GetDouble(frameDict, "pad_factor", 1.0);
                                double ux1 = MARGIN_L + 11.0 * padFactor;
                                double ux2 = PAPER_W - MARGIN_R - 11.0 * padFactor;
                                double uy1 = MARGIN_B + 28.0 * padFactor; // clears 24mm title block completely!
                                double uy2 = PAPER_H - MARGIN_T - 11.0 * padFactor;

                                double dw = Math.Max(100.0, ext.MaxPoint.X - ext.MinPoint.X);
                                double dh = Math.Max(100.0, ext.MaxPoint.Y - ext.MinPoint.Y);
                                double S = Math.Max(dw / (ux2 - ux1), dh / (uy2 - uy1));

                                double cxModel = (ext.MinPoint.X + ext.MaxPoint.X) / 2.0;
                                double cyModel = (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0;
                                double ox = cxModel - ((ux1 + ux2) / 2.0) * S;
                                double oy = cyModel - ((uy1 + uy2) / 2.0) * S;

                                DrawGbA3Frame(db, tr, ms, gbTextStyleId, ox, oy, S, frameDict);
                                wx1 = ox; wy1 = oy; wx2 = ox + PAPER_W * S; wy2 = oy + PAPER_H * S;
                                hasWin = true;
                                tr.Commit();
                            }
                            if (!string.IsNullOrWhiteSpace(outFramedDwg))
                            {
                                string fdir = Path.GetDirectoryName(outFramedDwg);
                                if (!string.IsNullOrEmpty(fdir)) Directory.CreateDirectory(fdir);
                                db.SaveAs(outFramedDwg, saveVer);
                            }
                        }

                        ApplyViewportCamera(db, "top", "2dWireframe", false);
                        db.UpdateExt(true);
                        PlotCurrentLayout(doc, outPdf, "DWG To PDF.pc3", ctb,
                            "ISO_full_bleed_A3_(420.00_x_297.00_MM)", true, hasWin, wx1, wy1, wx2, wy2, "Wireframe");
                        ed.WriteMessage("\n[TZCORE] Plotted 2D A3 PDF: " + outPdf);
                    }
                    else
                    {
                        // 3D Sheet: plot clean isometric view directly
                        ApplyViewportCamera(db, view3d, visualStyle, true);
                        db.UpdateExt(true);
                        PlotCurrentLayout(doc, outPdf, "DWG To PDF.pc3", ctb,
                            "ISO_full_bleed_A3_(420.00_x_297.00_MM)", true, false, 0, 0, 0, 0, "Hidden");
                        ed.WriteMessage("\n[TZCORE] Plotted 3D A3 PDF: " + outPdf);
                    }
                }
            }
        }

        // =========================================================================
        // ENTITY BUILDER (2D POLYLINES/ARCS/HATCHES/DIMS + 3D WATERTIGHT SOLIDS!)
        // =========================================================================
        private static void DrawSpecEntities(Database db, Transaction tr, BlockTableRecord ms,
            Dictionary<string, object> spec, ObjectId textStyleId, ObjectId dimStyleId, Editor ed)
        {
            // 1. Hatches FIRST (so wall outlines & linework draw crisp ON TOP!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "hatches"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                try
                {
                    string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "HATCH");
                    short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 8);
                    string pat = TianzhengNativePlugin.JsonHelper.GetString(d, "pattern", "ANSI31");
                    double sc = TianzhengNativePlugin.JsonHelper.GetDouble(d, "scale", 80.0);
                    double ang = TianzhengNativePlugin.JsonHelper.GetDouble(d, "angle_deg", 0.0);
                    EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight009, "Continuous");

                    var h = new Hatch();
                    h.SetDatabaseDefaults(db);
                    h.Layer = lyr;
                    h.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                    h.LineWeight = LineWeight.ByLayer;
                    h.SetHatchPattern(HatchPatternType.PreDefined, pat);
                    if (!string.Equals(pat, "SOLID", StringComparison.OrdinalIgnoreCase))
                    {
                        h.PatternScale = sc;
                        h.PatternAngle = ang * Math.PI / 180.0;
                    }
                    ms.AppendEntity(h);
                    tr.AddNewlyCreatedDBObject(h, true);
                    h.Associative = false;

                    // Outer loop
                    var outerPts = TianzhengNativePlugin.JsonHelper.GetList(d, "points");
                    if (outerPts.Count >= 3)
                    {
                        AppendHatchPolyLoop(h, outerPts, HatchLoopTypes.External | HatchLoopTypes.Polyline);
                    }
                    // Optional interior cutout holes!
                    var holes = TianzhengNativePlugin.JsonHelper.GetList(d, "holes");
                    foreach (object ho in holes)
                    {
                        var hpts = ho as System.Collections.IEnumerable;
                        if (hpts == null) continue;
                        var hlist = new List<object>();
                        foreach (var item in hpts) hlist.Add(item);
                        if (hlist.Count >= 3)
                            AppendHatchPolyLoop(h, hlist, HatchLoopTypes.Default | HatchLoopTypes.Polyline);
                    }
                    h.EvaluateHatch(true);
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage("\n[TZCORE WARN] hatch: " + ex.Message);
                }
            }

            // 2. Lines
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "lines"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "0");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                string lt = TianzhengNativePlugin.JsonHelper.GetString(d, "linetype", "");
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                var ln = new Line(
                    new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x1", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "y1", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "z1", 0)),
                    new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x2", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "y2", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "z2", 0)));
                ln.Layer = lyr;
                if (d.ContainsKey("color")) ln.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                if (!string.IsNullOrEmpty(lt)) ln.Linetype = lt;
                if (d.ContainsKey("lineweight")) ln.LineWeight = ParseLineWeight(TianzhengNativePlugin.JsonHelper.GetDouble(d, "lineweight", 0.18));
                ms.AppendEntity(ln);
                tr.AddNewlyCreatedDBObject(ln, true);
            }

            // 3. Polylines (with exact constant width for bold architectural walls / cuts!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "polylines"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var pts = TianzhengNativePlugin.JsonHelper.GetList(d, "points");
                if (pts.Count < 2) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "0");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                bool closed = TianzhengNativePlugin.JsonHelper.GetBool(d, "closed", false);
                double width = TianzhengNativePlugin.JsonHelper.GetDouble(d, "width", 0.0);
                double elev = TianzhengNativePlugin.JsonHelper.GetDouble(d, "z", 0.0);
                string lt = TianzhengNativePlugin.JsonHelper.GetString(d, "linetype", "");
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");

                var pl = new Polyline();
                for (int i = 0; i < pts.Count; i++)
                {
                    Point2d p2 = ReadPt2(pts[i]);
                    pl.AddVertexAt(i, p2, 0, width, width);
                }
                pl.Closed = closed;
                pl.Elevation = elev;
                pl.Layer = lyr;
                if (d.ContainsKey("color")) pl.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                if (!string.IsNullOrEmpty(lt)) pl.Linetype = lt;
                if (d.ContainsKey("lineweight")) pl.LineWeight = ParseLineWeight(TianzhengNativePlugin.JsonHelper.GetDouble(d, "lineweight", 0.18));
                ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
            }

            // 4. True Geometric Arcs (smooth door swings & classical arches!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "arcs"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "DOOR");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 3);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                var arc = new Arc(
                    new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "z", 0)),
                    TianzhengNativePlugin.JsonHelper.GetDouble(d, "radius", 800),
                    TianzhengNativePlugin.JsonHelper.GetDouble(d, "start_deg", 0) * Math.PI / 180.0,
                    TianzhengNativePlugin.JsonHelper.GetDouble(d, "end_deg", 90) * Math.PI / 180.0);
                arc.Layer = lyr;
                if (d.ContainsKey("color")) arc.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                ms.AppendEntity(arc);
                tr.AddNewlyCreatedDBObject(arc, true);
            }

            // 5. Circles
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "circles"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "0");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                var c = new Circle(
                    new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(d, "z", 0)),
                    Vector3d.ZAxis,
                    TianzhengNativePlugin.JsonHelper.GetDouble(d, "radius", 300));
                c.Layer = lyr;
                if (d.ContainsKey("color")) c.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                ms.AppendEntity(c);
                tr.AddNewlyCreatedDBObject(c, true);
            }

            // 6. Crisp Chinese FangSong Texts
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "texts"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "TEXT");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 3);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                string align = TianzhengNativePlugin.JsonHelper.GetString(d, "align", "mc").ToLowerInvariant();
                double tx = TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0);
                double ty = TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0);
                double tz = TianzhengNativePlugin.JsonHelper.GetDouble(d, "z", 0);
                double th = TianzhengNativePlugin.JsonHelper.GetDouble(d, "height", 300);
                double wf = TianzhengNativePlugin.JsonHelper.GetDouble(d, "width_factor", 0.78);
                double rot = TianzhengNativePlugin.JsonHelper.GetDouble(d, "rotation_deg", 0) * Math.PI / 180.0;
                string str = TianzhengNativePlugin.JsonHelper.GetString(d, "text", "");

                var t = new DBText();
                t.SetDatabaseDefaults(db);
                t.Layer = lyr;
                t.TextStyleId = textStyleId;
                t.Height = th;
                t.WidthFactor = wf;
                t.Rotation = rot;
                t.TextString = str;
                if (d.ContainsKey("color")) t.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                if (align == "left" || align == "bl")
                {
                    t.Position = new Point3d(tx, ty, tz);
                }
                else
                {
                    t.HorizontalMode = (align == "right" || align == "mr") ? TextHorizontalMode.TextRight : TextHorizontalMode.TextCenter;
                    t.VerticalMode = TextVerticalMode.TextVerticalMid;
                    t.Position = new Point3d(tx, ty, tz);
                    t.AlignmentPoint = new Point3d(tx, ty, tz);
                }
                ms.AppendEntity(t);
                tr.AddNewlyCreatedDBObject(t, true);
                if (align != "left" && align != "bl")
                {
                    try { t.AdjustAlignment(db); } catch { }
                }
            }

            // 7. Native Editable Architectural Dimensions (RotatedDimension with GB/T oblique ticks!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "dims"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                try
                {
                    string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "DIM");
                    short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 3);
                    EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight009, "Continuous");
                    Point3d p1 = new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x1", 0),
                                             TianzhengNativePlugin.JsonHelper.GetDouble(d, "y1", 0), 0);
                    Point3d p2 = new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x2", 0),
                                             TianzhengNativePlugin.JsonHelper.GetDouble(d, "y2", 0), 0);
                    Point3d pl = new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "lx", 0),
                                             TianzhengNativePlugin.JsonHelper.GetDouble(d, "ly", 0), 0);
                    double rot = TianzhengNativePlugin.JsonHelper.GetDouble(d, "rotation_deg", 0) * Math.PI / 180.0;
                    string txt = TianzhengNativePlugin.JsonHelper.GetString(d, "text", "");
                    var dim = new RotatedDimension(rot, p1, p2, pl, txt, dimStyleId);
                    dim.Layer = lyr;
                    dim.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                    ms.AppendEntity(dim);
                    tr.AddNewlyCreatedDBObject(dim, true);
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage("\n[TZCORE WARN] dim: " + ex.Message);
                }
            }

            // 8. 3D Solid Boxes
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "boxes"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                double x1 = TianzhengNativePlugin.JsonHelper.GetDouble(d, "x1", 0);
                double y1 = TianzhengNativePlugin.JsonHelper.GetDouble(d, "y1", 0);
                double x2 = TianzhengNativePlugin.JsonHelper.GetDouble(d, "x2", 0);
                double y2 = TianzhengNativePlugin.JsonHelper.GetDouble(d, "y2", 0);
                double zb = TianzhengNativePlugin.JsonHelper.GetDouble(d, "z_base", 0);
                double h = TianzhengNativePlugin.JsonHelper.GetDouble(d, "height", 0);
                double dx = Math.Abs(x2 - x1), dy = Math.Abs(y2 - y1), dz = Math.Abs(h);
                if (dx < 1 || dy < 1 || dz < 1) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "WALL_3D");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                var s = new Solid3d();
                s.SetDatabaseDefaults(db);
                s.CreateBox(dx, dy, dz);
                s.TransformBy(Matrix3d.Displacement(new Vector3d((x1 + x2) / 2.0, (y1 + y2) / 2.0, zb + h / 2.0)));
                s.Layer = lyr;
                if (d.ContainsKey("color")) s.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                ms.AppendEntity(s);
                tr.AddNewlyCreatedDBObject(s, true);
            }

            // 9. 3D Cylinders / Cones / Frustums (columns & conical spire!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "cylinders"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                double cx = TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0);
                double cy = TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0);
                double zb = TianzhengNativePlugin.JsonHelper.GetDouble(d, "z_base", 0);
                double rBot = TianzhengNativePlugin.JsonHelper.GetDouble(d, "radius", 200);
                double rTop = TianzhengNativePlugin.JsonHelper.GetDouble(d, "top_radius", rBot);
                double h = TianzhengNativePlugin.JsonHelper.GetDouble(d, "height", 3000);
                if (rBot < 1 || Math.Abs(h) < 1) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "COL_3D");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 2);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");
                var s = new Solid3d();
                s.SetDatabaseDefaults(db);
                s.CreateFrustum(Math.Abs(h), rBot, rBot, Math.Max(0.0, rTop));
                s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, zb + h / 2.0)));
                s.Layer = lyr;
                if (d.ContainsKey("color")) s.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                ms.AppendEntity(s);
                tr.AddNewlyCreatedDBObject(s, true);
            }

            // 10. Watertight 3D Extruded Polygons WITH optional interior holes (boolean Region subtraction -> Solid3d.Extrude!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "extrudes"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var pts = TianzhengNativePlugin.JsonHelper.GetList(d, "points");
                double zb = TianzhengNativePlugin.JsonHelper.GetDouble(d, "z_base", 0);
                double h = TianzhengNativePlugin.JsonHelper.GetDouble(d, "height", 150);
                if (pts.Count < 3 || Math.Abs(h) < 1) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "WALL_3D");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");

                try
                {
                    Region mainReg = CreateRegionFromPoints(pts, zb);
                    if (mainReg == null) continue;

                    var holes = TianzhengNativePlugin.JsonHelper.GetList(d, "holes");
                    foreach (object ho in holes)
                    {
                        var hlist = ToObjList(ho);
                        if (hlist.Count < 3) continue;
                        Region hReg = CreateRegionFromPoints(hlist, zb);
                        if (hReg != null)
                        {
                            try { mainReg.BooleanOperation(BooleanOperationType.BoolSubtract, hReg); } catch { }
                            hReg.Dispose();
                        }
                    }

                    var s = new Solid3d();
                    s.SetDatabaseDefaults(db);
                    s.Extrude(mainReg, h, 0.0);
                    s.Layer = lyr;
                    if (d.ContainsKey("color")) s.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                    ms.AppendEntity(s);
                    tr.AddNewlyCreatedDBObject(s, true);
                    mainReg.Dispose();
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage("\n[TZCORE WARN] extrude: " + ex.Message);
                }
            }

            // 11. 3D Arbitrary-Plane Extruded Polygons (pediment gables, arched lintels, roof fascias!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "extrudes_xz"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var pts = TianzhengNativePlugin.JsonHelper.GetList(d, "points"); // [{x, z}, ...]
                double yBase = TianzhengNativePlugin.JsonHelper.GetDouble(d, "y_base", 0);
                double depth = TianzhengNativePlugin.JsonHelper.GetDouble(d, "depth", 240); // extrudes along +Y!
                if (pts.Count < 3 || Math.Abs(depth) < 1) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "WALL_3D");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 7);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight018, "Continuous");

                try
                {
                    // Build in XY plane (X = x, Y = z), extrude by depth along +Z, then rotate +90deg around X axis -> (x, -z_ext, y_orig)
                    // Easier: rotate -90 deg around X maps (x, y, z) -> (x, z, -y); rotate +90 deg around X maps (x, y, z) -> (x, -z, y)!
                    // So extrude from z=0 to z=-depth, rotate +90 around X -> Y goes from 0 to +depth, Z = original y!
                    using (var pl = new Polyline())
                    {
                        for (int i = 0; i < pts.Count; i++)
                        {
                            var pd = pts[i] as Dictionary<string, object>;
                            pl.AddVertexAt(i, new Point2d(
                                TianzhengNativePlugin.JsonHelper.GetDouble(pd, "x", 0),
                                TianzhengNativePlugin.JsonHelper.GetDouble(pd, "z", 0)), 0, 0, 0);
                        }
                        pl.Closed = true;
                        using (var curves = new DBObjectCollection { pl })
                        using (var regs = Region.CreateFromCurves(curves))
                        {
                            if (regs.Count > 0)
                            {
                                Region reg = regs[0] as Region;
                                var s = new Solid3d();
                                s.SetDatabaseDefaults(db);
                                s.Extrude(reg, -depth, 0.0);
                                s.TransformBy(Matrix3d.Rotation(Math.PI / 2.0, Vector3d.XAxis, Point3d.Origin));
                                s.TransformBy(Matrix3d.Displacement(new Vector3d(0, yBase, 0)));
                                s.Layer = lyr;
                                if (d.ContainsKey("color")) s.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                                ms.AppendEntity(s);
                                tr.AddNewlyCreatedDBObject(s, true);
                                reg.Dispose();
                            }
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage("\n[TZCORE WARN] extrude_xz: " + ex.Message);
                }
            }

            // 12. 3D Faces (sloped hipped roof surfaces & octagonal conical turret roof!)
            foreach (object o in TianzhengNativePlugin.JsonHelper.GetList(spec, "faces"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                var pts = TianzhengNativePlugin.JsonHelper.GetList(d, "points");
                if (pts.Count < 3) continue;
                string lyr = TianzhengNativePlugin.JsonHelper.GetString(d, "layer", "ROOF_3D");
                short col = (short)TianzhengNativePlugin.JsonHelper.GetInt(d, "color", 1);
                EnsureLayer(db, tr, lyr, col, LineWeight.LineWeight025, "Continuous");
                Point3d p0 = ReadPt3(pts[0]);
                Point3d p1 = ReadPt3(pts[1]);
                Point3d p2 = ReadPt3(pts[2]);
                Point3d p3 = pts.Count >= 4 ? ReadPt3(pts[3]) : p2;
                var f = new Face(p0, p1, p2, p3, true, true, true, true);
                f.Layer = lyr;
                if (d.ContainsKey("color")) f.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
                ms.AppendEntity(f);
                tr.AddNewlyCreatedDBObject(f, true);
            }
        }

        private static Region CreateRegionFromPoints(List<object> pts, double elev)
        {
            using (var pl = new Polyline())
            {
                int idx = 0;
                Point2d? prev = null;
                for (int i = 0; i < pts.Count; i++)
                {
                    Point2d p = ReadPt2(pts[i]);
                    if (prev.HasValue && p.GetDistanceTo(prev.Value) < 1e-2) continue;
                    pl.AddVertexAt(idx++, p, 0, 0, 0);
                    prev = p;
                }
                if (idx >= 3 && pl.GetPoint2dAt(idx - 1).GetDistanceTo(pl.GetPoint2dAt(0)) < 1e-2)
                {
                    pl.RemoveVertexAt(idx - 1);
                    idx--;
                }
                if (idx < 3) return null;
                pl.Closed = true;
                pl.Elevation = elev;
                using (var curves = new DBObjectCollection { pl })
                using (var regs = Region.CreateFromCurves(curves))
                {
                    if (regs.Count == 0) return null;
                    Region best = regs[0] as Region;
                    for (int k = 1; k < regs.Count; k++)
                        try { regs[k].Dispose(); } catch { }
                    return best;
                }
            }
        }

        private static void AppendHatchPolyLoop(Hatch h, List<object> pts, HatchLoopTypes loopType)
        {
            var p2c = new Point2dCollection();
            var bulges = new DoubleCollection();
            Point2d? prev = null;
            for (int i = 0; i < pts.Count; i++)
            {
                Point2d p = ReadPt2(pts[i]);
                if (prev.HasValue && p.GetDistanceTo(prev.Value) < 1e-2) continue;
                p2c.Add(p);
                bulges.Add(0.0);
                prev = p;
            }
            if (p2c.Count < 3) return;
            if (p2c[p2c.Count - 1].GetDistanceTo(p2c[0]) > 1e-2)
            {
                p2c.Add(p2c[0]);
                bulges.Add(0.0);
            }
            h.AppendLoop(loopType, p2c, bulges);
        }

        private static List<object> ToObjList(object o)
        {
            var res = new List<object>();
            var en = o as System.Collections.IEnumerable;
            if (en != null && !(o is string))
                foreach (var x in en) res.Add(x);
            return res;
        }

        private static Point2d ReadPt2(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
                return new Point2d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0),
                                   TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0));
            var arr = o as object[];
            if (arr != null && arr.Length >= 2)
                return new Point2d(Convert.ToDouble(arr[0]), Convert.ToDouble(arr[1]));
            var al = o as System.Collections.IList;
            if (al != null && al.Count >= 2)
                return new Point2d(Convert.ToDouble(al[0]), Convert.ToDouble(al[1]));
            return Point2d.Origin;
        }

        private static Point3d ReadPt3(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
                return new Point3d(TianzhengNativePlugin.JsonHelper.GetDouble(d, "x", 0),
                                   TianzhengNativePlugin.JsonHelper.GetDouble(d, "y", 0),
                                   TianzhengNativePlugin.JsonHelper.GetDouble(d, "z", 0));
            var al = o as System.Collections.IList;
            if (al != null && al.Count >= 3)
                return new Point3d(Convert.ToDouble(al[0]), Convert.ToDouble(al[1]), Convert.ToDouble(al[2]));
            return Point3d.Origin;
        }

        // =========================================================================
        // STYLES, LINETYPES, LAYERS & GB/T A3 FRAME
        // =========================================================================
        private static void EnsureEngineeringLinetypes(Database db, Transaction tr)
        {
            LinetypeTable ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            if (!ltt.Has("CENTER"))
            {
                ltt.UpgradeOpen();
                var lt = new LinetypeTableRecord();
                lt.Name = "CENTER";
                lt.AsciiDescription = "Center ____ _ ____ _ ____";
                lt.PatternLength = 20.0;
                lt.NumDashes = 4;
                lt.SetDashLengthAt(0, 12.0);
                lt.SetDashLengthAt(1, -2.5);
                lt.SetDashLengthAt(2, 3.0);
                lt.SetDashLengthAt(3, -2.5);
                ltt.Add(lt);
                tr.AddNewlyCreatedDBObject(lt, true);
            }
            if (!ltt.Has("DASHED"))
            {
                ltt.UpgradeOpen();
                var lt = new LinetypeTableRecord();
                lt.Name = "DASHED";
                lt.AsciiDescription = "Dashed __ __ __ __";
                lt.PatternLength = 10.0;
                lt.NumDashes = 2;
                lt.SetDashLengthAt(0, 6.5);
                lt.SetDashLengthAt(1, -3.5);
                ltt.Add(lt);
                tr.AddNewlyCreatedDBObject(lt, true);
            }
        }

        private static ObjectId EnsureChineseFontStyle(Database db, Transaction tr, string styleName, string face, double xScale)
        {
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            var fd = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor(face, false, false, 134, 49);
            if (tst.Has(styleName))
            {
                ObjectId id = tst[styleName];
                var rec = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForWrite);
                rec.FileName = "";
                rec.BigFontFileName = "";
                rec.Font = fd;
                rec.XScale = xScale;
                return id;
            }
            tst.UpgradeOpen();
            var nrec = new TextStyleTableRecord();
            nrec.Name = styleName;
            nrec.Font = fd;
            nrec.XScale = xScale;
            ObjectId nid = tst.Add(nrec);
            tr.AddNewlyCreatedDBObject(nrec, true);
            return nid;
        }

        private static ObjectId EnsureGbDimStyle(Database db, Transaction tr, ObjectId textStyleId)
        {
            DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            string name = "GB_ARCH_100";
            DimStyleTableRecord dsr;
            ObjectId id;
            if (dst.Has(name))
            {
                id = dst[name];
                dsr = (DimStyleTableRecord)tr.GetObject(id, OpenMode.ForWrite);
            }
            else
            {
                dst.UpgradeOpen();
                dsr = new DimStyleTableRecord();
                dsr.Name = name;
                id = dst.Add(dsr);
                tr.AddNewlyCreatedDBObject(dsr, true);
            }
            dsr.Dimtxsty = textStyleId;
            dsr.Dimtxt = 240.0;       // 2.4mm text at 1:100
            dsr.Dimasz = 150.0;       // tick size
            dsr.Dimtsz = 140.0;       // GB/T architectural oblique tick!
            dsr.Dimexe = 160.0;       // extension beyond dim line
            dsr.Dimexo = 150.0;       // offset from origin
            dsr.Dimgap = 90.0;        // gap between text and dim line
            dsr.Dimdle = 140.0;       // dim line extend beyond tick
            dsr.Dimtad = 1;           // text above dim line
            dsr.Dimtih = false;       // aligned with dim line
            dsr.Dimtoh = false;
            dsr.Dimdec = 0;           // integer mm
            dsr.Dimclrd = Color.FromColorIndex(ColorMethod.ByAci, 3);
            dsr.Dimclre = Color.FromColorIndex(ColorMethod.ByAci, 3);
            dsr.Dimclrt = Color.FromColorIndex(ColorMethod.ByAci, 3);
            return id;
        }

        private static void EnsureLayer(Database db, Transaction tr, string name, short aci, LineWeight lw, string ltName)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            LinetypeTable ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            LayerTableRecord ltr;
            if (!lt.Has(name))
            {
                lt.UpgradeOpen();
                ltr = new LayerTableRecord();
                ltr.Name = name;
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
            else
            {
                ltr = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite);
            }
            if (aci > 0 && aci <= 255) ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
            ltr.LineWeight = lw;
            ltr.IsPlottable = true;
            if (!string.IsNullOrEmpty(ltName) && ltt.Has(ltName))
                ltr.LinetypeObjectId = ltt[ltName];
        }

        private static LineWeight ParseLineWeight(double mm)
        {
            if (mm <= 0.06) return LineWeight.LineWeight005;
            if (mm <= 0.10) return LineWeight.LineWeight009;
            if (mm <= 0.14) return LineWeight.LineWeight013;
            if (mm <= 0.16) return LineWeight.LineWeight015;
            if (mm <= 0.20) return LineWeight.LineWeight018;
            if (mm <= 0.27) return LineWeight.LineWeight025;
            if (mm <= 0.32) return LineWeight.LineWeight030;
            if (mm <= 0.38) return LineWeight.LineWeight035;
            if (mm <= 0.45) return LineWeight.LineWeight040;
            if (mm <= 0.55) return LineWeight.LineWeight050;
            return LineWeight.LineWeight060;
        }

        private static Extents3d ComputeVisibleExtents(Transaction tr, BlockTableRecord ms)
        {
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            int cnt = 0;
            foreach (ObjectId eid in ms)
            {
                if (eid.IsErased) continue;
                Entity e = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                if (e == null) continue;
                try
                {
                    Extents3d ex = e.GeometricExtents;
                    if (Math.Abs(ex.MinPoint.X) < 1e8 && Math.Abs(ex.MaxPoint.X) < 1e8)
                    {
                        if (ex.MinPoint.X < minX) minX = ex.MinPoint.X;
                        if (ex.MinPoint.Y < minY) minY = ex.MinPoint.Y;
                        if (ex.MinPoint.Z < minZ) minZ = ex.MinPoint.Z;
                        if (ex.MaxPoint.X > maxX) maxX = ex.MaxPoint.X;
                        if (ex.MaxPoint.Y > maxY) maxY = ex.MaxPoint.Y;
                        if (ex.MaxPoint.Z > maxZ) maxZ = ex.MaxPoint.Z;
                        cnt++;
                    }
                }
                catch { }
            }
            if (cnt == 0) return new Extents3d(new Point3d(0, 0, 0), new Point3d(20000, 15000, 10000));
            return new Extents3d(new Point3d(minX, minY, minZ), new Point3d(maxX, maxY, maxZ));
        }

        private static void DrawGbA3Frame(Database db, Transaction tr, BlockTableRecord space, ObjectId styleId,
            double ox, double oy, double S, Dictionary<string, object> fd)
        {
            string title = TianzhengNativePlugin.JsonHelper.GetString(fd, "title", "建筑施工图");
            string drawingNo = TianzhengNativePlugin.JsonHelper.GetString(fd, "drawing_no", "建施-01");
            string pageNo = TianzhengNativePlugin.JsonHelper.GetString(fd, "page_no", "1");
            string scaleText = TianzhengNativePlugin.JsonHelper.GetString(fd, "scale_text", "1:100");
            string projectName = TianzhengNativePlugin.JsonHelper.GetString(fd, "project_name", "");
            string signDraw = TianzhengNativePlugin.JsonHelper.GetString(fd, "sign_draw", "");
            string signDesign = TianzhengNativePlugin.JsonHelper.GetString(fd, "sign_design", "");
            string signCheck = TianzhengNativePlugin.JsonHelper.GetString(fd, "sign_check", "");
            string signAudit = TianzhengNativePlugin.JsonHelper.GetString(fd, "sign_audit", "");

            EnsureLayer(db, tr, "GB_FRAME_INNER", 7, LineWeight.LineWeight050, "Continuous");
            EnsureLayer(db, tr, "GB_FRAME_THIN", 7, LineWeight.LineWeight018, "Continuous");
            EnsureLayer(db, tr, "GB_FRAME_TEXT", 7, LineWeight.LineWeight018, "Continuous");

            Func<double, double> X = px => ox + px * S;
            Func<double, double> Y = py => oy + py * S;

            double fx1 = MARGIN_L, fx2 = PAPER_W - MARGIN_R, fy1 = MARGIN_B, fy2 = PAPER_H - MARGIN_T;
            double boldW = 0.45 * S;
            double medW = 0.20 * S;

            // Bold inner drawing frame
            AddPolyRect(tr, space, X(fx1), Y(fy1), X(fx2), Y(fy2), "GB_FRAME_INNER", boldW);

            // Left vertical 会签栏 (4 sections x 45mm = 180mm, flush left of inner frame)
            double sx1 = 9.0, sx2 = fx1, sxMid = (sx1 + sx2) / 2.0;
            double secH = 45.0, roleH = 20.0, topY = fy2, botY = topY - 4.0 * secH;
            AddPolyRect(tr, space, X(sx1), Y(botY), X(sx2), Y(topY), "GB_FRAME_THIN", medW);

            string[] roles = new[] { "审  核", "校  对", "设  计", "制  图" };
            string[] names = new[] { signAudit, signCheck, signDesign, signDraw };
            for (int i = 0; i < 4; i++)
            {
                double yTopSec = topY - i * secH;
                double ySplit = yTopSec - (secH - roleH);
                double yBotSec = yTopSec - secH;
                AddLine(tr, space, X(sx1), Y(ySplit), X(sx2), Y(ySplit), "GB_FRAME_THIN");
                if (i < 3) AddLine(tr, space, X(sx1), Y(yBotSec), X(sx2), Y(yBotSec), "GB_FRAME_THIN");
                AddLine(tr, space, X(sxMid), Y(ySplit), X(sxMid), Y(yTopSec), "GB_FRAME_THIN");

                AddCenteredText(db, tr, space, styleId, roles[i],
                    X((sx1 + sx2) / 2.0 - 0.55), Y((yBotSec + ySplit) / 2.0), 4.2 * S, Math.PI / 2.0, "GB_FRAME_TEXT");
                if (!string.IsNullOrWhiteSpace(names[i]))
                    AddCenteredText(db, tr, space, styleId, names[i],
                        X((sx1 + sxMid) / 2.0 - 0.45), Y((ySplit + yTopSec) / 2.0), 3.8 * S, Math.PI / 2.0, "GB_FRAME_TEXT");
            }

            // Bottom-right 标题栏 (152mm x 24mm)
            double tx1 = 258.0, tx2 = fx2, ty1 = fy1, ty2 = fy1 + 24.0;
            double txSplit = 354.0, txLabel = 376.0;
            AddPolyRect(tr, space, X(tx1), Y(ty1), X(tx2), Y(ty2), "GB_FRAME_INNER", boldW);
            AddLine(tr, space, X(txSplit), Y(ty1), X(txSplit), Y(ty2), "GB_FRAME_THIN");
            AddLine(tr, space, X(txLabel), Y(ty1), X(txLabel), Y(ty2), "GB_FRAME_THIN");
            AddLine(tr, space, X(txSplit), Y(ty1 + 8.0), X(tx2), Y(ty1 + 8.0), "GB_FRAME_THIN");
            AddLine(tr, space, X(txSplit), Y(ty1 + 16.0), X(tx2), Y(ty1 + 16.0), "GB_FRAME_THIN");

            double titleCx = (tx1 + txSplit) / 2.0;
            if (!string.IsNullOrWhiteSpace(projectName))
            {
                AddLine(tr, space, X(tx1), Y(ty1 + 16.0), X(txSplit), Y(ty1 + 16.0), "GB_FRAME_THIN");
                AddCenteredText(db, tr, space, styleId, projectName, X(titleCx), Y(ty1 + 20.0), 4.2 * S, 0.0, "GB_FRAME_TEXT");
                double th = title.Length > 14 ? 4.6 : (title.Length > 10 ? 5.2 : 6.0);
                AddCenteredText(db, tr, space, styleId, title, X(titleCx), Y(ty1 + 8.0), th * S, 0.0, "GB_FRAME_TEXT");
            }
            else
            {
                double th = title.Length > 14 ? 5.0 : (title.Length > 10 ? 5.8 : 6.8);
                AddCenteredText(db, tr, space, styleId, title, X(titleCx), Y((ty1 + ty2) / 2.0), th * S, 0.0, "GB_FRAME_TEXT");
            }

            double lblCx = (txSplit + txLabel) / 2.0;
            double valCx = (txLabel + tx2) / 2.0;
            AddCenteredText(db, tr, space, styleId, "图  号", X(lblCx), Y(ty1 + 20.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, styleId, drawingNo, X(valCx), Y(ty1 + 20.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, styleId, "比  例", X(lblCx), Y(ty1 + 12.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, styleId, scaleText, X(valCx), Y(ty1 + 12.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, styleId, "页  次", X(lblCx), Y(ty1 + 4.0), 3.6 * S, 0.0, "GB_FRAME_TEXT");
            AddCenteredText(db, tr, space, styleId, pageNo, X(valCx), Y(ty1 + 4.0), 3.8 * S, 0.0, "GB_FRAME_TEXT");
        }

        private static void AddPolyRect(Transaction tr, BlockTableRecord btr, double x1, double y1, double x2, double y2, string layer, double w)
        {
            var pl = new Polyline();
            pl.AddVertexAt(0, new Point2d(x1, y1), 0, w, w);
            pl.AddVertexAt(1, new Point2d(x2, y1), 0, w, w);
            pl.AddVertexAt(2, new Point2d(x2, y2), 0, w, w);
            pl.AddVertexAt(3, new Point2d(x1, y2), 0, w, w);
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

        private static void ApplyViewportCamera(Database db, string view, string visualStyle, bool is3d)
        {
            Vector3d dir;
            switch ((view ?? "top").ToLowerInvariant())
            {
                case "sw": dir = new Vector3d(-1, -1, 0.72); break;
                case "se": dir = new Vector3d(1, -1, 0.72); break;
                case "ne": dir = new Vector3d(1, 1, 0.72); break;
                case "nw": dir = new Vector3d(-1, 1, 0.72); break;
                case "front": case "south": dir = new Vector3d(0, -1, 0.08); break;
                case "back": case "north": dir = new Vector3d(0, 1, 0.08); break;
                case "left": case "west": dir = new Vector3d(-1, 0, 0.08); break;
                case "right": case "east": dir = new Vector3d(1, 0, 0.08); break;
                default: dir = new Vector3d(0, 0, 1); break;
            }

            db.UpdateExt(true);
            Point3d pmin = db.Extmin, pmax = db.Extmax;
            if (pmin.X > pmax.X) { pmin = Point3d.Origin; pmax = new Point3d(20000, 20000, 15000); }
            Point3d target = new Point3d((pmin.X + pmax.X) / 2.0, (pmin.Y + pmax.Y) / 2.0, (pmin.Z + pmax.Z) / 2.0);
            double diag = Math.Max(4000.0, pmin.DistanceTo(pmax));

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId styleId = ObjectId.Null;
                DBDictionary vsDict = tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
                if (vsDict != null && !string.IsNullOrWhiteSpace(visualStyle))
                {
                    foreach (DBDictionaryEntry entry in vsDict)
                    {
                        if (string.Equals(entry.Key, visualStyle, StringComparison.OrdinalIgnoreCase) ||
                            entry.Key.IndexOf(visualStyle, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            styleId = entry.Value;
                            break;
                        }
                    }
                }
                ViewportTable vt = (ViewportTable)tr.GetObject(db.ViewportTableId, OpenMode.ForRead);
                if (vt.Has("*Active"))
                {
                    ViewportTableRecord vp = (ViewportTableRecord)tr.GetObject(vt["*Active"], OpenMode.ForWrite);
                    vp.ViewDirection = dir;
                    vp.Target = target;
                    vp.CenterPoint = Point2d.Origin;
                    vp.Height = diag * (is3d ? 0.85 : 1.0);
                    vp.Width = vp.Height * (PAPER_W / PAPER_H);
                    if (!styleId.IsNull) vp.VisualStyleId = styleId;
                }
                tr.Commit();
            }
        }

        private static void PlotCurrentLayout(Autodesk.AutoCAD.ApplicationServices.Document doc,
            string outputPdf, string plotter, string ctb, string paper, bool landscape,
            bool hasWin, double wx1, double wy1, double wx2, double wy2, string shadePlot)
        {
            string dir = Path.GetDirectoryName(outputPdf);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(outputPdf)) { try { File.Delete(outputPdf); } catch { } }

            Database db = doc.Database;
            LayoutManager lm = LayoutManager.Current;
            ObjectId layoutId = lm.GetLayoutId(lm.CurrentLayout);

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Layout layout = (Layout)tr.GetObject(layoutId, OpenMode.ForRead);
                using (PlotSettings ps = new PlotSettings(layout.ModelType))
                {
                    ps.CopyFrom(layout);
                    PlotSettingsValidator psv = PlotSettingsValidator.Current;
                    psv.SetPlotConfigurationName(ps, plotter, null);
                    psv.RefreshLists(ps);

                    string media = ResolveMedia(psv, ps, paper);
                    psv.SetCanonicalMediaName(ps, media);

                    Point2d psize = ps.PlotPaperSize;
                    PlotRotation rot = landscape
                        ? ((psize.X >= psize.Y) ? PlotRotation.Degrees000 : PlotRotation.Degrees090)
                        : ((psize.Y >= psize.X) ? PlotRotation.Degrees000 : PlotRotation.Degrees090);
                    psv.SetPlotRotation(ps, rot);

                    if (hasWin)
                    {
                        psv.SetPlotWindowArea(ps, new Extents2d(Math.Min(wx1, wx2), Math.Min(wy1, wy2), Math.Max(wx1, wx2), Math.Max(wy1, wy2)));
                        psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                    }
                    else
                    {
                        psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Extents);
                    }

                    psv.SetUseStandardScale(ps, true);
                    psv.SetStdScaleType(ps, StdScaleType.ScaleToFit);
                    psv.SetPlotCentered(ps, true);

                    string matchedCtb = ResolveCtb(psv, ctb);
                    if (!string.IsNullOrEmpty(matchedCtb)) psv.SetCurrentStyleSheet(ps, matchedCtb);
                    ps.PlotPlotStyles = true;
                    ps.PrintLineweights = true;
                    ps.ScaleLineweights = false;

                    if (string.Equals(shadePlot, "Hidden", StringComparison.OrdinalIgnoreCase))
                        ps.ShadePlot = PlotSettingsShadePlotType.Hidden;
                    else if (string.Equals(shadePlot, "Wireframe", StringComparison.OrdinalIgnoreCase))
                        ps.ShadePlot = PlotSettingsShadePlotType.Wireframe;
                    else
                        ps.ShadePlot = PlotSettingsShadePlotType.AsDisplayed;

                    using (PlotInfo pi = new PlotInfo())
                    {
                        pi.Layout = layout.ObjectId;
                        pi.OverrideSettings = ps;
                        using (PlotInfoValidator piv = new PlotInfoValidator())
                        {
                            piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
                            piv.Validate(pi);
                        }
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

        private static string ResolveMedia(PlotSettingsValidator psv, PlotSettings ps, string requested)
        {
            var list = psv.GetCanonicalMediaNameList(ps);
            if (list == null || list.Count == 0) return requested;
            foreach (string m in list)
                if (string.Equals(m, requested, StringComparison.OrdinalIgnoreCase)) return m;
            foreach (string m in list)
                if (m.IndexOf("full_bleed", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    m.IndexOf("420", StringComparison.OrdinalIgnoreCase) >= 0) return m;
            foreach (string m in list)
                if (m.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0) return m;
            return list[0];
        }

        private static string ResolveCtb(PlotSettingsValidator psv, string requested)
        {
            var list = psv.GetPlotStyleSheetList();
            if (list == null || list.Count == 0) return requested;
            foreach (string s in list)
                if (string.Equals(s, requested, StringComparison.OrdinalIgnoreCase)) return s;
            foreach (string s in list)
                if (s.IndexOf("monochrome", StringComparison.OrdinalIgnoreCase) >= 0) return s;
            return "";
        }
    }
}
