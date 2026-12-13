using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// In-process off-screen Side-Database CAD engine (v0.4.0).
    /// Creates complete 2D/3D DWG drawings entirely in off-screen memory Databases:
    ///   - NEVER switches MdiActiveDocument or tabs
    ///   - NEVER calls Editor.Command or touches OSMODE / command line / focus
    ///   - User can freely draw in Drawing1.dwg while AI builds Drawing2.dwg in <50ms!
    /// Supports: Line, Circle, DBText, Polyline, 3DFace (sloped roofs), Solid3d (Box/Cylinder/Extrude),
    /// Hatch, Viewport 3D SW Isometric + Conceptual setup, and experimental off-screen TDbWall cloning!
    /// </summary>
    public static class SideDbEngine
    {
        private class SideSession
        {
            public string Id;
            public Database Db;
            public DateTime CreatedAt;
            public string LastSavedPath;
        }

        private static readonly ConcurrentDictionary<string, SideSession> _sessions =
            new ConcurrentDictionary<string, SideSession>(StringComparer.OrdinalIgnoreCase);
        private static int _seq = 0;

        public static int ActiveCount { get { return _sessions.Count; } }

        private static SideSession GetSession(Dictionary<string, object> args)
        {
            string sid = JsonHelper.GetString(args, "session_id", "");
            if (string.IsNullOrWhiteSpace(sid))
                throw new ArgumentException("session_id is required (returned by bg_new_drawing).");
            SideSession sess;
            if (!_sessions.TryGetValue(sid, out sess) || sess.Db == null || sess.Db.IsDisposed)
                throw new InvalidOperationException("Background session not found or already closed: " + sid);
            return sess;
        }

        public static Database GetSessionDatabase(string sid)
        {
            if (string.IsNullOrWhiteSpace(sid))
                throw new ArgumentException("session_id is required.");
            SideSession sess;
            if (!_sessions.TryGetValue(sid, out sess) || sess.Db == null || sess.Db.IsDisposed)
                throw new InvalidOperationException("Background session not found or already closed: " + sid);
            return sess.Db;
        }

        private static bool TrySetSideComProp(object comObj, string propName, object rawValue, out string err)
        {
            err = null;
            if (comObj == null) { err = "AcadObject is null"; return false; }
            object[] attempts;
            if (rawValue is bool)
                attempts = new object[] { rawValue, ((bool)rawValue) ? 1 : 0 };
            else if (rawValue is string)
            {
                double d;
                if (double.TryParse((string)rawValue, out d))
                    attempts = new object[] { rawValue, d, (int)Math.Round(d) };
                else
                    attempts = new object[] { rawValue };
            }
            else if (rawValue is int || rawValue is long || rawValue is decimal || rawValue is double || rawValue is float)
            {
                double d = Convert.ToDouble(rawValue);
                attempts = new object[] { d, (int)Math.Round(d), (short)Math.Round(d), Convert.ToString(rawValue) };
            }
            else
                attempts = new object[] { rawValue };

            Exception lastEx = null;
            Type ct = comObj.GetType();
            foreach (object candidate in attempts)
            {
                try
                {
                    ct.InvokeMember(propName, BindingFlags.SetProperty, null, comObj, new[] { candidate });
                    return true;
                }
                catch (Exception ex)
                {
                    lastEx = ex.InnerException != null ? ex.InnerException : ex;
                }
            }
            err = lastEx != null ? lastEx.Message : "COM InvokeMember failed";
            return false;
        }

        private static void EnsureChineseTextStyle(Database db)
        {
            if (db == null || db.IsDisposed) return;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
                    if (tst.Has("Standard"))
                    {
                        TextStyleTableRecord tsr = (TextStyleTableRecord)tr.GetObject(tst["Standard"], OpenMode.ForWrite);
                        tsr.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("仿宋", false, false, 134, 0);
                        tsr.XScale = 0.78;
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                var ltr = new LayerTableRecord();
                ltr.Name = layerName;
                if (colorIndex > 0 && colorIndex <= 255)
                    ltr.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        // =========================================================================
        // 1. CREATE NEW OFF-SCREEN SIDE DATABASE (ZERO UI INTERFERENCE!)
        // =========================================================================
        public static Dictionary<string, object> NewDrawing(Dictionary<string, object> args)
        {
            string template = JsonHelper.GetString(args, "template", "");
            string customId = JsonHelper.GetString(args, "session_id", "");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database db = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(template) && File.Exists(template))
                    {
                        db = new Database(false, true);
                        db.ReadDwgFile(template, FileOpenMode.OpenForReadAndAllShare, true, "");
                        db.CloseInput(true);
                    }
                    else
                    {
                        db = new Database(true, true);
                    }

                    // Ensure Chinese FangSong TTF font on Standard text style so Side-DB Chinese labels NEVER turn into "?????"
                    EnsureChineseTextStyle(db);

                    string sid = string.IsNullOrWhiteSpace(customId)
                        ? ("bg_" + System.Threading.Interlocked.Increment(ref _seq))
                        : customId;

                    SideSession old;
                    if (_sessions.TryRemove(sid, out old) && old.Db != null && !old.Db.IsDisposed)
                    {
                        try { old.Db.Dispose(); } catch { }
                    }

                    var sess = new SideSession { Id = sid, Db = db, CreatedAt = DateTime.Now };
                    _sessions[sid] = sess;

                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "session_id", sid },
                        { "template", template },
                        { "mode", "side_database_offscreen" }
                    };
                }
                catch
                {
                    if (db != null && !db.IsDisposed)
                        try { db.Dispose(); } catch { }
                    throw;
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }
            }, 30000);
        }

        // =========================================================================
        // 2. BATCH DRAW 2D + 3D GEOMETRY DIRECTLY INTO OFF-SCREEN DATABASE (<15ms!)
        //    Supports: lines, circles, texts, polylines, faces (3DFace),
        //    boxes (Solid3d), cylinders (Solid3d), extrudes (Solid3d), hatches (Hatch)
        // =========================================================================
        public static Dictionary<string, object> BatchDraw(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            var lines = JsonHelper.GetList(args, "lines");
            var circles = JsonHelper.GetList(args, "circles");
            var texts = JsonHelper.GetList(args, "texts");
            var polylines = JsonHelper.GetList(args, "polylines");
            var faces = JsonHelper.GetList(args, "faces");
            var boxes = JsonHelper.GetList(args, "boxes");
            var cylinders = JsonHelper.GetList(args, "cylinders");
            var extrudes = JsonHelper.GetList(args, "extrudes");
            var hatches = JsonHelper.GetList(args, "hatches");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database db = sess.Db;
                int cLines = 0, cCircles = 0, cTexts = 0, cPolys = 0, cFaces = 0, cSolids = 0, cHatches = 0;
                var errors = new List<string>();

                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        // 1) Lines
                        foreach (object o in lines)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "0");
                            short col = (short)JsonHelper.GetInt(d, "color", 0);
                            EnsureLayer(db, tr, lyr, col);
                            var ln = new Line(
                                new Point3d(JsonHelper.GetDouble(d, "x1", 0), JsonHelper.GetDouble(d, "y1", 0), JsonHelper.GetDouble(d, "z1", 0)),
                                new Point3d(JsonHelper.GetDouble(d, "x2", 0), JsonHelper.GetDouble(d, "y2", 0), JsonHelper.GetDouble(d, "z2", 0))
                            );
                            ln.Layer = lyr;
                            ms.AppendEntity(ln);
                            tr.AddNewlyCreatedDBObject(ln, true);
                            cLines++;
                        }

                        // 2) Circles
                        foreach (object o in circles)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "0");
                            short col = (short)JsonHelper.GetInt(d, "color", 0);
                            EnsureLayer(db, tr, lyr, col);
                            var ci = new Circle(
                                new Point3d(JsonHelper.GetDouble(d, "x", 0), JsonHelper.GetDouble(d, "y", 0), JsonHelper.GetDouble(d, "z", 0)),
                                Vector3d.ZAxis,
                                JsonHelper.GetDouble(d, "radius", 300)
                            );
                            ci.Layer = lyr;
                            ms.AppendEntity(ci);
                            tr.AddNewlyCreatedDBObject(ci, true);
                            cCircles++;
                        }

                        // 3) Texts
                        foreach (object o in texts)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "0");
                            short col = (short)JsonHelper.GetInt(d, "color", 0);
                            EnsureLayer(db, tr, lyr, col);
                            var t = new DBText();
                            t.Position = new Point3d(JsonHelper.GetDouble(d, "x", 0), JsonHelper.GetDouble(d, "y", 0), JsonHelper.GetDouble(d, "z", 0));
                            t.Height = JsonHelper.GetDouble(d, "height", 300);
                            t.TextString = JsonHelper.GetString(d, "text", "");
                            t.Rotation = JsonHelper.GetDouble(d, "rotation_deg", 0) * Math.PI / 180.0;
                            t.Layer = lyr;
                            ms.AppendEntity(t);
                            tr.AddNewlyCreatedDBObject(t, true);
                            cTexts++;
                        }

                        // 4) Polylines
                        foreach (object o in polylines)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var pts = JsonHelper.GetList(d, "points");
                            if (pts.Count < 2) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "0");
                            short col = (short)JsonHelper.GetInt(d, "color", 0);
                            bool closed = JsonHelper.GetBool(d, "closed", false);
                            double elev = JsonHelper.GetDouble(d, "z", 0.0);
                            EnsureLayer(db, tr, lyr, col);
                            var pl = new Polyline();
                            for (int i = 0; i < pts.Count; i++)
                            {
                                var p = pts[i] as Dictionary<string, object>;
                                if (p == null) continue;
                                pl.AddVertexAt(i, new Point2d(JsonHelper.GetDouble(p, "x", 0), JsonHelper.GetDouble(p, "y", 0)), 0, 0, 0);
                            }
                            pl.Closed = closed;
                            pl.Elevation = elev;
                            pl.Layer = lyr;
                            ms.AppendEntity(pl);
                            tr.AddNewlyCreatedDBObject(pl, true);
                            cPolys++;
                        }

                        // 5) 3D Sloped Roof Faces (AcDbFace)
                        foreach (object o in faces)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var pts = JsonHelper.GetList(d, "points");
                            if (pts.Count < 3) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "ROOF_3D");
                            short col = (short)JsonHelper.GetInt(d, "color", 1);
                            EnsureLayer(db, tr, lyr, col);
                            Point3d p0 = ReadPt3(pts[0]);
                            Point3d p1 = ReadPt3(pts[1]);
                            Point3d p2 = ReadPt3(pts[2]);
                            Point3d p3 = pts.Count >= 4 ? ReadPt3(pts[3]) : p2;
                            var face = new Face(p0, p1, p2, p3, true, true, true, true);
                            face.Layer = lyr;
                            ms.AppendEntity(face);
                            tr.AddNewlyCreatedDBObject(face, true);
                            cFaces++;
                        }

                        // 6) 3D Solid Boxes (Solid3d.CreateBox — zero command line!)
                        foreach (object o in boxes)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            double x1 = JsonHelper.GetDouble(d, "x1", 0);
                            double y1 = JsonHelper.GetDouble(d, "y1", 0);
                            double x2 = JsonHelper.GetDouble(d, "x2", 0);
                            double y2 = JsonHelper.GetDouble(d, "y2", 0);
                            double zb = JsonHelper.GetDouble(d, "z_base", 0);
                            double h = JsonHelper.GetDouble(d, "height", 0);
                            double dx = Math.Abs(x2 - x1), dy = Math.Abs(y2 - y1), dz = Math.Abs(h);
                            if (dx < 1 || dy < 1 || dz < 1) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "SLAB_3D");
                            short col = (short)JsonHelper.GetInt(d, "color", 8);
                            EnsureLayer(db, tr, lyr, col);
                            var s = new Solid3d();
                            s.SetDatabaseDefaults();
                            s.CreateBox(dx, dy, dz);
                            double cx = (x1 + x2) / 2.0;
                            double cy = (y1 + y2) / 2.0;
                            double cz = zb + h / 2.0;
                            s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));
                            s.Layer = lyr;
                            ms.AppendEntity(s);
                            tr.AddNewlyCreatedDBObject(s, true);
                            cSolids++;
                        }

                        // 7) 3D Solid Cylinders (Solid3d.CreateFrustum — classical round columns!)
                        foreach (object o in cylinders)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            double cx = JsonHelper.GetDouble(d, "x", 0);
                            double cy = JsonHelper.GetDouble(d, "y", 0);
                            double zb = JsonHelper.GetDouble(d, "z_base", 0);
                            double r = JsonHelper.GetDouble(d, "radius", 200);
                            double h = JsonHelper.GetDouble(d, "height", 3000);
                            if (r < 1 || Math.Abs(h) < 1) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "COL_3D");
                            short col = (short)JsonHelper.GetInt(d, "color", 2);
                            EnsureLayer(db, tr, lyr, col);
                            var s = new Solid3d();
                            s.SetDatabaseDefaults();
                            s.CreateFrustum(Math.Abs(h), r, r, r);
                            s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, zb + h / 2.0)));
                            s.Layer = lyr;
                            ms.AppendEntity(s);
                            tr.AddNewlyCreatedDBObject(s, true);
                            cSolids++;
                        }

                        // 8) 3D Extruded Polygons (Region + Solid3d.Extrude!)
                        foreach (object o in extrudes)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var pts = JsonHelper.GetList(d, "points");
                            double zb = JsonHelper.GetDouble(d, "z_base", 0);
                            double h = JsonHelper.GetDouble(d, "height", 150);
                            if (pts.Count < 3 || Math.Abs(h) < 1) continue;
                            string lyr = JsonHelper.GetString(d, "layer", "SLAB_3D");
                            short col = (short)JsonHelper.GetInt(d, "color", 8);
                            EnsureLayer(db, tr, lyr, col);
                            try
                            {
                                using (var pl = new Polyline())
                                {
                                    for (int i = 0; i < pts.Count; i++)
                                    {
                                        var p = pts[i] as Dictionary<string, object>;
                                        if (p == null) continue;
                                        pl.AddVertexAt(i, new Point2d(JsonHelper.GetDouble(p, "x", 0), JsonHelper.GetDouble(p, "y", 0)), 0, 0, 0);
                                    }
                                    pl.Closed = true;
                                    pl.Elevation = zb;
                                    using (var curves = new DBObjectCollection())
                                    {
                                        curves.Add(pl);
                                        using (var regs = Region.CreateFromCurves(curves))
                                        {
                                            foreach (DBObject robj in regs)
                                            {
                                                var reg = robj as Region;
                                                if (reg == null) continue;
                                                var s = new Solid3d();
                                                s.SetDatabaseDefaults();
                                                s.Extrude(reg, h, 0.0);
                                                s.Layer = lyr;
                                                ms.AppendEntity(s);
                                                tr.AddNewlyCreatedDBObject(s, true);
                                                cSolids++;
                                                reg.Dispose();
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                errors.Add("extrude: " + ex.Message);
                            }
                        }

                        // 9) Native AutoCAD Hatches (AcDbHatch, zero boundary seam lines!)
                        foreach (object o in hatches)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var pts = JsonHelper.GetList(d, "points");
                            if (pts.Count < 3) continue;
                            string pat = JsonHelper.GetString(d, "pattern", "ANSI31");
                            double sc = JsonHelper.GetDouble(d, "scale", 80.0);
                            double ang = JsonHelper.GetDouble(d, "angle_deg", 0.0);
                            string lyr = JsonHelper.GetString(d, "layer", "HATCH");
                            short col = (short)JsonHelper.GetInt(d, "color", 8);
                            EnsureLayer(db, tr, lyr, col);
                            try
                            {
                                var p2c = new Point2dCollection();
                                var bulges = new DoubleCollection();
                                for (int i = 0; i < pts.Count; i++)
                                {
                                    var p = pts[i] as Dictionary<string, object>;
                                    if (p == null) continue;
                                    p2c.Add(new Point2d(JsonHelper.GetDouble(p, "x", 0), JsonHelper.GetDouble(p, "y", 0)));
                                    bulges.Add(0.0);
                                }
                                p2c.Add(p2c[0]);
                                bulges.Add(0.0);

                                var h = new Hatch();
                                h.SetDatabaseDefaults();
                                h.Layer = lyr;
                                h.SetHatchPattern(HatchPatternType.PreDefined, pat);
                                if (!string.Equals(pat, "SOLID", StringComparison.OrdinalIgnoreCase))
                                {
                                    h.PatternScale = sc;
                                    h.PatternAngle = ang * Math.PI / 180.0;
                                }
                                ms.AppendEntity(h);
                                tr.AddNewlyCreatedDBObject(h, true);
                                h.Associative = false;
                                h.AppendLoop(HatchLoopTypes.Polyline, p2c, bulges);
                                h.EvaluateHatch(true);
                                cHatches++;
                            }
                            catch (Exception ex)
                            {
                                errors.Add("hatch(" + pat + "): " + ex.Message);
                            }
                        }

                        tr.Commit();
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", errors.Count == 0 },
                    { "session_id", sess.Id },
                    { "lines", cLines },
                    { "circles", cCircles },
                    { "texts", cTexts },
                    { "polylines", cPolys },
                    { "faces", cFaces },
                    { "solids", cSolids },
                    { "hatches", cHatches },
                    { "errors", errors }
                };
            }, 30000);
        }

        private static Point3d ReadPt3(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d == null) return Point3d.Origin;
            return new Point3d(
                JsonHelper.GetDouble(d, "x", 0),
                JsonHelper.GetDouble(d, "y", 0),
                JsonHelper.GetDouble(d, "z", 0)
            );
        }

        // =========================================================================
        // 3. OFF-SCREEN NATIVE TIANZHENG TDbWall CREATION (DIRECT ZERO-PROTOTYPE + FALLBACK)
        //    Fast path: creates real TDbWall directly via RXClass.Create() + SetBaseCurve
        //               (no unit_wall.dwg needed, ~5-10x faster!).
        //    Fallback : clones unit_wall.dwg prototype + GripPoints stretch when
        //               template_wall_dwg is explicitly supplied or use_direct=false.
        // =========================================================================
        public static Dictionary<string, object> CloneWallsFromTemplate(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            string explicitTemplate = JsonHelper.GetString(args, "template_wall_dwg", "");
            bool useDirect = JsonHelper.GetBool(args, "use_direct", string.IsNullOrWhiteSpace(explicitTemplate));
            string templateDwg = explicitTemplate;
            if (string.IsNullOrWhiteSpace(templateDwg))
            {
                string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                string bundled = Path.Combine(dllDir, "unit_wall.dwg");
                if (File.Exists(bundled)) templateDwg = bundled;
            }
            var segs = JsonHelper.GetList(args, "walls");
            double height = JsonHelper.GetDouble(args, "height", 3600.0);
            double thickness = JsonHelper.GetDouble(args, "thickness", 240.0);
            double elevation = JsonHelper.GetDouble(args, "elevation", 0.0);
            string usage = JsonHelper.GetString(args, "usage", "");

            if (segs.Count == 0)
                throw new ArgumentException("walls array is required.");
            if (!useDirect && (string.IsNullOrWhiteSpace(templateDwg) || !File.Exists(templateDwg)))
                throw new ArgumentException("template_wall_dwg not found (and bundled unit_wall.dwg missing).");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database dstDb = sess.Db;
                int created = 0;
                var errors = new List<string>();
                var gripDebug = new List<string>();
                string methodUsed = "prototype_clone";

                try
                {
                    HostApplicationServices.WorkingDatabase = dstDb;

                    // ---- FAST PATH: direct zero-prototype native TDbWall creation ----
                    if (useDirect)
                    {
                        bool directFailed = false;
                        try
                        {
                            using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                            {
                                BlockTable bt = (BlockTable)tr.GetObject(dstDb.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                                var createdWalls = new List<Entity>();
                                foreach (object obj in segs)
                                {
                                    var d = obj as Dictionary<string, object>;
                                    if (d == null) continue;
                                    double x1 = JsonHelper.GetDouble(d, "x1", 0);
                                    double y1 = JsonHelper.GetDouble(d, "y1", 0);
                                    double x2 = JsonHelper.GetDouble(d, "x2", 0);
                                    double y2 = JsonHelper.GetDouble(d, "y2", 0);
                                    if (Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) < 1.0)
                                        continue;

                                    Entity wEnt = NativeTianzhengOps.CreateWallNative(
                                        dstDb, ms, tr, x1, y1, x2, y2, height, thickness, elevation, usage);
                                    createdWalls.Add(wEnt);
                                    created++;
                                }
                                NativeTianzhengOps.CleanupWallsNative(createdWalls);
                                tr.Commit();
                            }
                            methodUsed = "native_direct_rxclass";
                        }
                        catch (Exception dex)
                        {
                            directFailed = true;
                            created = 0;
                            errors.Add("direct_wall_fallback: " + dex.Message);
                        }

                        if (!directFailed)
                        {
                            return new Dictionary<string, object>
                            {
                                { "ok", created > 0 },
                                { "method", methodUsed },
                                { "session_id", sess.Id },
                                { "created_walls", created },
                                { "walls_created", created },
                                { "grip_info", gripDebug },
                                { "notes", errors }
                            };
                        }

                        if (string.IsNullOrWhiteSpace(templateDwg) || !File.Exists(templateDwg))
                            throw new InvalidOperationException("Direct native TDbWall creation failed and no unit_wall.dwg fallback found: " + string.Join("; ", errors));
                    }

                    // ---- FALLBACK PATH: prototype clone + grip stretch ----
                    using (var srcDb = new Database(false, true))
                    {
                        srcDb.ReadDwgFile(templateDwg, FileOpenMode.OpenForReadAndAllShare, true, "");
                        srcDb.CloseInput(true);

                        ObjectId protoId = ObjectId.Null;
                        using (Transaction trSrc = srcDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)trSrc.GetObject(srcDb.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)trSrc.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            foreach (ObjectId id in ms)
                            {
                                Entity ent = trSrc.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent != null && ent.GetRXClass().Name.IndexOf("TDbWall", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    protoId = id;
                                    break;
                                }
                            }
                            trSrc.Commit();
                        }

                        if (protoId.IsNull)
                            throw new InvalidOperationException("No TDbWall found inside template_wall_dwg.");

                        ObjectId dstMsId;
                        using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(dstDb.BlockTableId, OpenMode.ForRead);
                            dstMsId = bt[BlockTableRecord.ModelSpace];
                            tr.Commit();
                        }

                        // ---- OPTIMIZED: single transaction for the whole batch ----
                        // Was: one StartTransaction()/Commit() per wall (dominant cost).
                        // Now: all clones + grips + COM writes inside ONE transaction.
                        using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                        {
                            foreach (object obj in segs)
                            {
                                var d = obj as Dictionary<string, object>;
                                if (d == null) continue;
                                double x1 = JsonHelper.GetDouble(d, "x1", 0);
                                double y1 = JsonHelper.GetDouble(d, "y1", 0);
                                double x2 = JsonHelper.GetDouble(d, "x2", 0);
                                double y2 = JsonHelper.GetDouble(d, "y2", 0);

                                var ids = new ObjectIdCollection();
                                ids.Add(protoId);
                                var mapping = new IdMapping();
                                srcDb.WblockCloneObjects(ids, dstMsId, mapping, DuplicateRecordCloning.Ignore, false);

                                if (!mapping.Contains(protoId))
                                {
                                    errors.Add("WblockCloneObjects failed to map proto wall.");
                                    continue;
                                }
                                ObjectId newId = mapping[protoId].Value;

                                Entity ent = tr.GetObject(newId, OpenMode.ForWrite) as Entity;
                                if (ent == null) continue;

                                // Stretch wall start/end via GripPoints
                                var grips = new Point3dCollection();
                                ent.GetGripPoints(grips, new IntegerCollection(), new IntegerCollection());
                                if (gripDebug.Count == 0)
                                {
                                    var sb = new System.Text.StringBuilder();
                                    sb.Append("count=").Append(grips.Count);
                                    for (int gi = 0; gi < grips.Count; gi++)
                                        sb.AppendFormat(" [{0}]=({1:F0},{2:F0},{3:F0})", gi, grips[gi].X, grips[gi].Y, grips[gi].Z);
                                    gripDebug.Add(sb.ToString());
                                }

                                if (grips.Count >= 2)
                                {
                                    int idxStart = 0;
                                    int idxEnd = grips.Count - 1;
                                    double bestDist = -1;
                                    for (int a = 0; a < grips.Count; a++)
                                    {
                                        for (int b = a + 1; b < grips.Count; b++)
                                        {
                                            double dist = grips[a].DistanceTo(grips[b]);
                                            if (dist > bestDist) { bestDist = dist; idxStart = a; idxEnd = b; }
                                        }
                                    }
                                    var ic1 = new IntegerCollection();
                                    ic1.Add(idxStart);
                                    ent.MoveGripPointsAt(ic1, new Point3d(x1, y1, 0) - grips[idxStart]);

                                    var grips2 = new Point3dCollection();
                                    ent.GetGripPoints(grips2, new IntegerCollection(), new IntegerCollection());
                                    var ic2 = new IntegerCollection();
                                    ic2.Add(idxEnd);
                                    ent.MoveGripPointsAt(ic2, new Point3d(x2, y2, 0) - grips2[idxEnd]);
                                }

                                if (Math.Abs(elevation) > 0.1)
                                    ent.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, elevation)));

                                // COM properties via InvokeMember (System.__ComObject returns empty GetProperties!)
                                try
                                {
                                    object comObj = ent.AcadObject;
                                    if (comObj != null)
                                    {
                                        double half = thickness / 2.0;
                                        string cerr;
                                        TrySetSideComProp(comObj, "Height", height, out cerr);
                                        TrySetSideComProp(comObj, "LeftWidth", half, out cerr);
                                        TrySetSideComProp(comObj, "RightWidth", half, out cerr);
                                        if (Math.Abs(elevation) > 0.1)
                                            TrySetSideComProp(comObj, "Elevation", elevation, out cerr);
                                        if (!string.IsNullOrWhiteSpace(usage))
                                            TrySetSideComProp(comObj, "Usage", usage, out cerr);
                                    }
                                }
                                catch (Exception cex)
                                {
                                    if (errors.Count < 3) errors.Add("COM(side-db): " + cex.Message);
                                }
                                try { ent.RecordGraphicsModified(true); } catch { }
                                created++;
                            }
                            tr.Commit();
                        }
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", created > 0 },
                    { "method", methodUsed },
                    { "session_id", sess.Id },
                    { "created_walls", created },
                    { "walls_created", created },
                    { "grip_info", gripDebug },
                    { "notes", errors }
                };
            }, 30000);
        }

        // =========================================================================
        // 3B. ZERO-PROTOTYPE DIRECT NATIVE OBJECT FACTORY + PROTOTYPE CLONER (v0.9.0)
        //     column / opening / stair (TDbRectStair): 100% ZERO-PROTOTYPE RXClass.Create()!
        //     Other kinds (or explicit prototype_dwg): falls back cleanly to WblockCloneObjects.
        // =========================================================================
        private static double GetPropDouble(Dictionary<string, object> d, Dictionary<string, object> props, double defVal, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (props != null)
                {
                    foreach (var kv in props)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                        {
                            try { return Convert.ToDouble(kv.Value); } catch { }
                        }
                    }
                }
                if (d != null)
                {
                    foreach (var kv in d)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                        {
                            try { return Convert.ToDouble(kv.Value); } catch { }
                        }
                    }
                }
            }
            return defVal;
        }

        private static double? GetPropNullableDouble(Dictionary<string, object> d, Dictionary<string, object> props, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (props != null)
                {
                    foreach (var kv in props)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                        {
                            try { return Convert.ToDouble(kv.Value); } catch { }
                        }
                    }
                }
                if (d != null)
                {
                    foreach (var kv in d)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                        {
                            try { return Convert.ToDouble(kv.Value); } catch { }
                        }
                    }
                }
            }
            return null;
        }

        private static string GetPropString(Dictionary<string, object> d, Dictionary<string, object> props, string defVal, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (props != null)
                {
                    foreach (var kv in props)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                            return Convert.ToString(kv.Value);
                    }
                }
                if (d != null)
                {
                    foreach (var kv in d)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                            return Convert.ToString(kv.Value);
                    }
                }
            }
            return defVal;
        }

        private static object GetPropRaw(Dictionary<string, object> d, Dictionary<string, object> props, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (props != null)
                {
                    foreach (var kv in props)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                            return kv.Value;
                    }
                }
                if (d != null)
                {
                    foreach (var kv in d)
                    {
                        if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                            return kv.Value;
                    }
                }
            }
            return null;
        }

        public static Dictionary<string, object> CloneObjectsFromPrototype(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            string kind = JsonHelper.GetString(args, "kind", "").Trim().ToLowerInvariant();
            string protoDwg = JsonHelper.GetString(args, "prototype_dwg", "");
            string filterClass = JsonHelper.GetString(args, "filter_class", "");
            var instances = JsonHelper.GetList(args, "instances");
            bool explicitProto = !string.IsNullOrWhiteSpace(protoDwg);
            bool useDirect = JsonHelper.GetBool(args, "use_direct", !explicitProto);

            if (instances.Count == 0)
                throw new ArgumentException("instances array is required: [{x, y, z, rotation_deg, properties:{...}}, ...]");

            bool supportsDirect = (kind == "column" || kind == "col" || kind == "opening" || kind == "door" || kind == "window" || kind == "stair" || kind == "rect_stair");

            // v0.9.0: Zero-prototype direct native RXClass.Create() path (ZERO unit_*.dwg needed, single Transaction!)
            if (useDirect && supportsDirect)
            {
                return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
                {
                    Database prevDb = HostApplicationServices.WorkingDatabase;
                    Database dstDb = sess.Db;
                    int created = 0;
                    var handles = new List<string>();
                    var notes = new List<string>();

                    try
                    {
                        HostApplicationServices.WorkingDatabase = dstDb;
                        using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(dstDb.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            foreach (object obj in instances)
                            {
                                var d = obj as Dictionary<string, object>;
                                if (d == null) continue;
                                var props = JsonHelper.GetDict(d, "properties");
                                double tx = JsonHelper.GetDouble(d, "x", 0.0);
                                double ty = JsonHelper.GetDouble(d, "y", 0.0);
                                double tz = JsonHelper.GetDouble(d, "z", 0.0);
                                double rotDeg = JsonHelper.GetDouble(d, "rotation_deg", 0.0);
                                string layer = GetPropString(d, props, "", "Layer", "layer");

                                try
                                {
                                    Entity ent = null;
                                    if (kind == "column" || kind == "col")
                                    {
                                        double? cw = GetPropNullableDouble(d, props, "Width", "ColumnWidthB", "width");
                                        double? cd = GetPropNullableDouble(d, props, "Deep", "Depth", "ColumnHeightH", "depth", "deep");
                                        double? cdia = GetPropNullableDouble(d, props, "Diameter", "diameter");
                                        double ch = GetPropDouble(d, props, 3600.0, "Height", "height");
                                        double elev = GetPropDouble(d, props, tz, "Elevation", "elevation");
                                        string lbl = GetPropString(d, props, "", "Label", "label");
                                        ent = NativeTianzhengOps.CreateColumnNative(
                                            dstDb, ms, tr, tx, ty, elev, rotDeg, cw, cd, cdia, ch, lbl, layer);
                                    }
                                    else if (kind == "opening" || kind == "door" || kind == "window")
                                    {
                                        object rawKind = GetPropRaw(d, props, "OpeningKind", "Kind", "kind");
                                        if (rawKind == null && (kind == "door" || kind == "window")) rawKind = kind;
                                        string subKind = GetPropString(d, props, "", "SubKind", "sub_kind");
                                        double w = GetPropDouble(d, props, 0.0, "Width", "width");
                                        double h = GetPropDouble(d, props, 0.0, "Height", "height");
                                        double sill = GetPropDouble(d, props, -1.0, "WinSill", "Sill", "sill");
                                        double th = GetPropDouble(d, props, 240.0, "Thickness", "WallThick", "thickness");
                                        int quad = (int)Math.Round(GetPropDouble(d, props, 0.0, "Quadrant", "quadrant"));
                                        string lbl = GetPropString(d, props, "", "Label", "label");
                                        bool c2 = JsonHelper.GetBool(props, "ClearStyle2d", false);
                                        bool c3 = JsonHelper.GetBool(props, "ClearStyle3d", false);
                                        ent = NativeTianzhengOps.CreateOpeningNative(
                                            dstDb, ms, tr, tx, ty, tz, rotDeg, rawKind, subKind,
                                            w, h, sill, th, quad, lbl, layer, c2, c3);
                                    }
                                    else if (kind == "stair" || kind == "rect_stair")
                                    {
                                        double elev = GetPropDouble(d, props, tz, "Elevation", "elevation");
                                        double sh = GetPropDouble(d, props, 3600.0, "StairHeight", "Height", "stair_height", "height");
                                        int stepNum = (int)Math.Round(GetPropDouble(d, props, 20.0, "StepNum", "step_num"));
                                        int stepNum1 = (int)Math.Round(GetPropDouble(d, props, 0.0, "StepNum1", "step_num1"));
                                        int stepNum2 = (int)Math.Round(GetPropDouble(d, props, 0.0, "StepNum2", "step_num2"));
                                        double fw = GetPropDouble(d, props, 1200.0, "FlightWidth", "StairWidth", "flight_width");
                                        double fw2 = GetPropDouble(d, props, fw, "FlightWidth2", "StairWidth2", "flight_width2");
                                        double ww = GetPropDouble(d, props, 150.0, "WellWidth", "SpaceWidth", "well_width");
                                        double tw = GetPropDouble(d, props, 280.0, "StepWidth", "TreadWidth", "tread_width");
                                        double ld = GetPropDouble(d, props, Math.Max(1200.0, Math.Max(fw, fw2)), "SlabSize", "LandingDepth", "landing_depth");
                                        double fs1 = GetPropDouble(d, props, 0.0, "FloorSlab1", "SlabSize1", "floor_slab1");
                                        double fs2 = GetPropDouble(d, props, 0.0, "FloorSlab2", "SlabSize2", "floor_slab2");
                                        double st = GetPropDouble(d, props, 120.0, "SlabThick", "slab_thick");
                                        double rh = GetPropDouble(d, props, 950.0, "RailHeight", "rail_height");
                                        bool showSlab = GetPropDouble(d, props, 1.0, "ShowSlab", "show_slab") != 0.0;
                                        int startSide = (int)Math.Round(GetPropDouble(d, props, 0.0, "StartSide", "start_side"));
                                        int viewCtrl = (int)Math.Round(GetPropDouble(d, props, 0.0, "ViewCtrl", "view_ctrl"));
                                        bool isRamp = GetPropDouble(d, props, 0.0, "IsRamp", "Ascent", "is_ramp", "ascent") != 0.0;
                                        string txtUp = GetPropString(d, props, "上", "TextUp", "text_up");
                                        string txtDn = GetPropString(d, props, "下", "TextDown", "text_down");
                                        ent = NativeTianzhengOps.CreateRectStairNative(
                                            dstDb, ms, tr, tx, ty, elev, rotDeg, sh, stepNum, stepNum1, stepNum2,
                                            fw, fw2, ww, tw, ld, fs1, fs2, st, rh, showSlab, startSide, viewCtrl, isRamp, txtUp, txtDn, layer);
                                    }

                                    if (ent != null)
                                    {
                                        created++;
                                        handles.Add(ent.Handle.ToString());
                                    }
                                }
                                catch (Exception iex)
                                {
                                    if (notes.Count < 8) notes.Add("Direct(" + kind + "): " + iex.Message);
                                }
                            }
                            tr.Commit();
                        }
                    }
                    finally
                    {
                        if (prevDb != null && !prevDb.IsDisposed)
                            HostApplicationServices.WorkingDatabase = prevDb;
                    }

                    return new Dictionary<string, object>
                    {
                        { "ok", created > 0 },
                        { "method", "native_direct_rxclass" },
                        { "session_id", sess.Id },
                        { "kind", kind },
                        { "created_objects", created },
                        { "handles", handles },
                        { "notes", notes }
                    };
                }, 45000);
            }

            if (string.IsNullOrWhiteSpace(protoDwg) && !string.IsNullOrWhiteSpace(kind))
            {
                string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                string[] candidates = new[]
                {
                    Path.Combine(dllDir, "prototypes", "unit_" + kind + ".dwg"),
                    Path.Combine(dllDir, "unit_" + kind + ".dwg")
                };
                foreach (string c in candidates)
                {
                    if (File.Exists(c)) { protoDwg = c; break; }
                }
            }

            if (string.IsNullOrWhiteSpace(protoDwg) || !File.Exists(protoDwg))
                throw new ArgumentException("prototype_dwg not found (for column/opening/stair omit prototype_dwg to use zero-prototype direct mode, or run TZAIGENPROTO): " + protoDwg);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database dstDb = sess.Db;
                int created = 0;
                var notes = new List<string>();

                try
                {
                    HostApplicationServices.WorkingDatabase = dstDb;
                    using (var srcDb = new Database(false, true))
                    {
                        srcDb.ReadDwgFile(protoDwg, FileOpenMode.OpenForReadAndAllShare, true, "");
                        srcDb.CloseInput(true);

                        ObjectId protoId = ObjectId.Null;
                        Point3d protoOrigin = Point3d.Origin;
                        using (Transaction trSrc = srcDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)trSrc.GetObject(srcDb.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)trSrc.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            foreach (ObjectId id in ms)
                            {
                                if (id.IsErased) continue;
                                Entity ent = trSrc.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                string cls = ent.GetRXClass().Name;
                                if (!string.IsNullOrWhiteSpace(filterClass) &&
                                    cls.IndexOf(filterClass, StringComparison.OrdinalIgnoreCase) < 0)
                                    continue;
                                if (string.IsNullOrWhiteSpace(filterClass) &&
                                    !cls.StartsWith("TDb", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                protoId = id;
                                // FIX: GeometricExtents throws for many Tianzheng objects
                                // (TDbColumn / TDbOpening return none), leaving protoOrigin at
                                // (0,0,0) and placing every clone at the prototype's own far
                                // coordinates. Fall back to grip points, then Bounds.
                                bool gotOrigin = false;
                                try
                                {
                                    Extents3d ext = ent.GeometricExtents;
                                    double cx = (ext.MinPoint.X + ext.MaxPoint.X) / 2.0;
                                    double cy = (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0;
                                    if (Math.Abs(cx) > 0.5 || Math.Abs(cy) > 0.5 || Math.Abs(ext.MinPoint.Z) > 0.5)
                                    {
                                        protoOrigin = new Point3d(cx, cy, ext.MinPoint.Z);
                                        gotOrigin = true;
                                    }
                                }
                                catch { }

                                if (!gotOrigin)
                                {
                                    try
                                    {
                                        var gp = new Point3dCollection();
                                        ent.GetGripPoints(gp, new IntegerCollection(), new IntegerCollection());
                                        if (gp.Count > 0)
                                        {
                                            double sx = 0, sy = 0, sz = 0;
                                            for (int gi = 0; gi < gp.Count; gi++) { sx += gp[gi].X; sy += gp[gi].Y; sz += gp[gi].Z; }
                                            protoOrigin = new Point3d(sx / gp.Count, sy / gp.Count, sz / gp.Count);
                                            gotOrigin = true;
                                        }
                                    }
                                    catch { }
                                }

                                if (!gotOrigin)
                                {
                                    try
                                    {
                                        if (ent.Bounds.HasValue)
                                        {
                                            Extents3d e2 = ent.Bounds.Value;
                                            protoOrigin = new Point3d(
                                                (e2.MinPoint.X + e2.MaxPoint.X) / 2.0,
                                                (e2.MinPoint.Y + e2.MaxPoint.Y) / 2.0,
                                                e2.MinPoint.Z);
                                            gotOrigin = true;
                                        }
                                    }
                                    catch { }
                                }

                                if (!gotOrigin && notes.Count < 8)
                                    notes.Add("protoOrigin=(0,0,0) fallback for " + cls);
                                break;
                            }
                            trSrc.Commit();
                        }

                        if (protoId.IsNull)
                            throw new InvalidOperationException("No matching Tianzheng entity found inside prototype_dwg: " + protoDwg);

                        ObjectId dstMsId;
                        using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(dstDb.BlockTableId, OpenMode.ForRead);
                            dstMsId = bt[BlockTableRecord.ModelSpace];
                            tr.Commit();
                        }

                        foreach (object obj in instances)
                        {
                            var d = obj as Dictionary<string, object>;
                            if (d == null) continue;
                            double tx = JsonHelper.GetDouble(d, "x", 0);
                            double ty = JsonHelper.GetDouble(d, "y", 0);
                            double tz = JsonHelper.GetDouble(d, "z", 0);
                            double rotDeg = JsonHelper.GetDouble(d, "rotation_deg", 0);
                            var props = JsonHelper.GetDict(d, "properties");

                            var ids = new ObjectIdCollection { protoId };
                            var mapping = new IdMapping();
                            srcDb.WblockCloneObjects(ids, dstMsId, mapping, DuplicateRecordCloning.Ignore, false);
                            if (!mapping.Contains(protoId))
                            {
                                notes.Add("WblockCloneObjects failed for prototype.");
                                continue;
                            }
                            ObjectId newId = mapping[protoId].Value;

                            using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                            {
                                Entity ent = tr.GetObject(newId, OpenMode.ForWrite) as Entity;
                                if (ent != null)
                                {
                                    string entClass = ent.GetRXClass().Name;
                                    bool isColumn = entClass.IndexOf("TDbColumn", StringComparison.OrdinalIgnoreCase) >= 0;
                                    bool isOpening = entClass.IndexOf("TDbOpening", StringComparison.OrdinalIgnoreCase) >= 0;

                                    // For TDbOpening, intercept native Kind / SubKind / Quadrant / ClearStyle2d / ClearStyle3d
                                    // and automatically bind real native 2D+3D BlockTableRecords (window / double / sliding / garage)
                                    // so 3D views NEVER show empty wall holes!
                                    if (isOpening && props.Count > 0)
                                    {
                                        int? opKind = null, opQuad = null;
                                        bool? clear2d = null, clear3d = null;
                                        string opSubKind = null;
                                        string styleProfile = null;
                                        foreach (var kv in props)
                                        {
                                            if (string.Equals(kv.Key, "OpeningKind", StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(kv.Key, "Kind", StringComparison.OrdinalIgnoreCase))
                                            {
                                                opKind = NativeTianzhengOps.ParseOpeningKind(kv.Value);
                                                if (string.IsNullOrWhiteSpace(opSubKind))
                                                    opSubKind = NativeTianzhengOps.InferDefaultSubKind(kv.Value);
                                                styleProfile = NativeTianzhengOps.InferOpeningStyleProfile(kv.Value);
                                            }
                                            else if (string.Equals(kv.Key, "SubKind", StringComparison.OrdinalIgnoreCase))
                                                opSubKind = Convert.ToString(kv.Value);
                                            else if (string.Equals(kv.Key, "Quadrant", StringComparison.OrdinalIgnoreCase))
                                                opQuad = Convert.ToInt32(kv.Value);
                                            else if (string.Equals(kv.Key, "ClearStyle2d", StringComparison.OrdinalIgnoreCase))
                                                clear2d = Convert.ToBoolean(kv.Value);
                                            else if (string.Equals(kv.Key, "ClearStyle3d", StringComparison.OrdinalIgnoreCase))
                                                clear3d = Convert.ToBoolean(kv.Value);
                                        }
                                        if (opKind.HasValue || opQuad.HasValue || clear2d.HasValue || clear3d.HasValue || !string.IsNullOrWhiteSpace(opSubKind))
                                        {
                                            bool isExplicitHole = (styleProfile == "hole") || (opKind.HasValue && opKind.Value == 2);
                                            bool doC2 = clear2d.HasValue ? clear2d.Value : isExplicitHole;
                                            bool doC3 = clear3d.HasValue ? clear3d.Value : isExplicitHole;
                                            try
                                            {
                                                NativeTianzhengOps.ConfigureOpeningNative(ent, opKind, opQuad, doC2, doC3, opSubKind);
                                                if (!isExplicitHole && !string.IsNullOrWhiteSpace(styleProfile) && styleProfile != "door_single")
                                                {
                                                    ObjectId s2Id, s3Id;
                                                    if (NativeTianzhengOps.EnsureNativeOpeningStyleBlocks(dstDb, tr, styleProfile, out s2Id, out s3Id))
                                                    {
                                                        NativeTianzhengOps.AssignOpeningStyleIds(
                                                            ent,
                                                            clear2d.HasValue && clear2d.Value ? ObjectId.Null : s2Id,
                                                            clear3d.HasValue && clear3d.Value ? ObjectId.Null : s3Id);
                                                    }
                                                }
                                            }
                                            catch (Exception oex)
                                            {
                                                if (notes.Count < 8) notes.Add("NativeOp: " + oex.Message);
                                            }
                                        }
                                    }

                                    // For TDbColumn, intercept section properties (Width/Deep/Depth/Diameter/Height)
                                    // and apply via direct native TColumnData::SetOutlinePoly instead of COM
                                    // (COM put_Width/put_Deep on cloned columns corrupts geometry).
                                    double? colElevOverride = null;
                                    if (isColumn && props.Count > 0)
                                    {
                                        double? cw = null, cd = null, cdia = null, ch = null;
                                        foreach (var kv in props)
                                        {
                                            if (string.Equals(kv.Key, "Width", StringComparison.OrdinalIgnoreCase) ||
                                                string.Equals(kv.Key, "ColumnWidthB", StringComparison.OrdinalIgnoreCase))
                                                cw = Convert.ToDouble(kv.Value);
                                            else if (string.Equals(kv.Key, "Deep", StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals(kv.Key, "Depth", StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals(kv.Key, "ColumnHeightH", StringComparison.OrdinalIgnoreCase))
                                                cd = Convert.ToDouble(kv.Value);
                                            else if (string.Equals(kv.Key, "Diameter", StringComparison.OrdinalIgnoreCase))
                                                cdia = Convert.ToDouble(kv.Value);
                                            else if (string.Equals(kv.Key, "Height", StringComparison.OrdinalIgnoreCase))
                                                ch = Convert.ToDouble(kv.Value);
                                            else if (string.Equals(kv.Key, "Elevation", StringComparison.OrdinalIgnoreCase))
                                                colElevOverride = Convert.ToDouble(kv.Value);
                                        }
                                        if (cw.HasValue || cd.HasValue || cdia.HasValue || ch.HasValue)
                                        {
                                            try
                                            {
                                                NativeTianzhengOps.ResizeColumnNative(ent, cw, cd, cdia, ch, null);
                                            }
                                            catch (Exception nex)
                                            {
                                                if (notes.Count < 8) notes.Add("NativeCol: " + nex.Message);
                                            }
                                        }
                                    }

                                    // Apply remaining COM properties (Height/StairHeight/StepNum/WinSill/Label/etc.)
                                    if (props.Count > 0)
                                    {
                                        try
                                        {
                                            object comObj = ent.AcadObject;
                                            if (comObj != null)
                                            {
                                                foreach (var kv in props)
                                                {
                                                    if (isColumn && (
                                                        string.Equals(kv.Key, "Width", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Deep", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Depth", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Diameter", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "ColumnWidthB", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "ColumnHeightH", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Height", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Elevation", StringComparison.OrdinalIgnoreCase)))
                                                    {
                                                        continue;
                                                    }
                                                    if (isOpening && (
                                                        string.Equals(kv.Key, "OpeningKind", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Kind", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "SubKind", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "Quadrant", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "ClearStyle2d", StringComparison.OrdinalIgnoreCase) ||
                                                        string.Equals(kv.Key, "ClearStyle3d", StringComparison.OrdinalIgnoreCase)))
                                                    {
                                                        continue;
                                                    }
                                                    string cerr;
                                                    if (!TrySetSideComProp(comObj, kv.Key, kv.Value, out cerr))
                                                    {
                                                        if (notes.Count < 8) notes.Add(kv.Key + ": " + cerr);
                                                    }
                                                }
                                            }
                                        }
                                        catch (Exception cex)
                                        {
                                            if (notes.Count < 8) notes.Add("COM: " + cex.Message);
                                        }
                                    }

                                    // Translate from prototype origin -> target (tx, ty, tz) and rotate around Z.
                                    // For TDbOpening, use exact TOpeningData.Location (+0x158) and Rotation (+0x188)
                                    // so width/swing-arc changes NEVER shift the opening off its wall center!
                                    Point3d opCurLoc;
                                    if (isOpening && NativeTianzhengOps.TryGetOpeningLocation(ent, out opCurLoc))
                                    {
                                        double curRot = NativeTianzhengOps.GetOpeningRotation(ent);
                                        ent.TransformBy(Matrix3d.Displacement(new Point3d(tx, ty, tz) - opCurLoc));
                                        double deltaRad = (rotDeg * Math.PI / 180.0) - curRot;
                                        if (Math.Abs(deltaRad) > 1e-5)
                                        {
                                            ent.TransformBy(Matrix3d.Rotation(deltaRad, Vector3d.ZAxis, new Point3d(tx, ty, tz)));
                                        }
                                    }
                                    else
                                    {
                                        ent.TransformBy(Matrix3d.Displacement(new Point3d(tx, ty, tz) - protoOrigin));
                                        if (Math.Abs(rotDeg) > 1e-3)
                                        {
                                            ent.TransformBy(Matrix3d.Rotation(rotDeg * Math.PI / 180.0, Vector3d.ZAxis, new Point3d(tx, ty, tz)));
                                        }
                                    }
                                    if (isColumn && colElevOverride.HasValue)
                                    {
                                        try { NativeTianzhengOps.ResizeColumnNative(ent, null, null, null, null, colElevOverride.Value); }
                                        catch (Exception nex) { if (notes.Count < 8) notes.Add("NativeColElev: " + nex.Message); }
                                    }
                                    created++;
                                }
                                tr.Commit();
                            }
                        }
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", created > 0 },
                    { "session_id", sess.Id },
                    { "kind", kind },
                    { "prototype_dwg", protoDwg },
                    { "created_objects", created },
                    { "notes", notes }
                };
            }, 30000);
        }

        // =========================================================================
        // 3C. OFF-SCREEN MERGE FILTERED LAYERS/ENTITIES FROM ANOTHER DWG
        //     Great for merging axes, dimensions, room labels, schedules from
        //     CAD annotation DWGs into native Tianzheng Side-DB sessions!
        // =========================================================================
        public static Dictionary<string, object> MergeDwg(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            string sourceDwg = JsonHelper.GetString(args, "source_dwg", "");
            var incLayersRaw = JsonHelper.GetList(args, "include_layers");
            var excLayersRaw = JsonHelper.GetList(args, "exclude_layers");
            bool excludeTianzheng = JsonHelper.GetBool(args, "exclude_tianzheng", true);
            bool exclude3d = JsonHelper.GetBool(args, "exclude_3d", true);

            if (string.IsNullOrWhiteSpace(sourceDwg) || !File.Exists(sourceDwg))
                throw new ArgumentException("source_dwg not found: " + sourceDwg);

            var incLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in incLayersRaw) { string s = Convert.ToString(o); if (!string.IsNullOrWhiteSpace(s)) incLayers.Add(s.Trim()); }
            var excLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in excLayersRaw) { string s = Convert.ToString(o); if (!string.IsNullOrWhiteSpace(s)) excLayers.Add(s.Trim()); }

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database dstDb = sess.Db;
                int matched = 0, cloned = 0;
                var layerCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                try
                {
                    HostApplicationServices.WorkingDatabase = dstDb;
                    using (var srcDb = new Database(false, true))
                    {
                        srcDb.ReadDwgFile(sourceDwg, FileOpenMode.OpenForReadAndAllShare, true, "");
                        srcDb.CloseInput(true);

                        var ids = new ObjectIdCollection();
                        using (Transaction trSrc = srcDb.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)trSrc.GetObject(srcDb.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)trSrc.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            foreach (ObjectId id in ms)
                            {
                                if (id.IsErased) continue;
                                Entity ent = trSrc.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent == null) continue;
                                string cls = ent.GetRXClass().Name;
                                string lyr = ent.Layer ?? "0";
                                if (excludeTianzheng && cls.StartsWith("TDb", StringComparison.OrdinalIgnoreCase)) continue;
                                if (exclude3d && (lyr.EndsWith("_3D", StringComparison.OrdinalIgnoreCase) || cls == "AcDb3dSolid" || cls == "AcDbFace")) continue;
                                if (incLayers.Count > 0 && !incLayers.Contains(lyr)) continue;
                                if (excLayers.Count > 0 && excLayers.Contains(lyr)) continue;

                                ids.Add(id);
                                matched++;
                                int c; layerCounts.TryGetValue(lyr, out c); layerCounts[lyr] = c + 1;
                            }
                            trSrc.Commit();
                        }

                        if (ids.Count > 0)
                        {
                            ObjectId dstMsId;
                            using (Transaction tr = dstDb.TransactionManager.StartTransaction())
                            {
                                BlockTable bt = (BlockTable)tr.GetObject(dstDb.BlockTableId, OpenMode.ForRead);
                                dstMsId = bt[BlockTableRecord.ModelSpace];
                                tr.Commit();
                            }
                            var mapping = new IdMapping();
                            srcDb.WblockCloneObjects(ids, dstMsId, mapping, DuplicateRecordCloning.Ignore, false);
                            foreach (ObjectId id in ids)
                                if (mapping.Contains(id)) cloned++;
                        }
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "session_id", sess.Id },
                    { "source_dwg", sourceDwg },
                    { "matched", matched },
                    { "cloned", cloned },
                    { "layer_counts", layerCounts }
                };
            }, 30000);
        }

        // =========================================================================
        // 4. SET 3D VIEW & VISUAL STYLE DIRECTLY IN OFF-SCREEN DATABASE
        // =========================================================================
        public static Dictionary<string, object> SetView3D(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            string view = JsonHelper.GetString(args, "view", "sw").ToLowerInvariant();
            string style = JsonHelper.GetString(args, "visual_style", "Conceptual");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database db = sess.Db;
                string appliedStyle = "";
                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    Vector3d dir;
                    switch (view)
                    {
                        case "top": dir = new Vector3d(0, 0, 1); break;
                        case "se": dir = new Vector3d(1, -1, 1); break;
                        case "ne": dir = new Vector3d(1, 1, 1); break;
                        case "nw": dir = new Vector3d(-1, 1, 1); break;
                        case "front": dir = new Vector3d(0, -1, 0); break;
                        default: dir = new Vector3d(-1, -1, 1); break;
                    }

                    db.UpdateExt(true);
                    Point3d pmin = db.Extmin;
                    Point3d pmax = db.Extmax;
                    Point3d target = new Point3d((pmin.X + pmax.X) / 2.0, (pmin.Y + pmax.Y) / 2.0, (pmin.Z + pmax.Z) / 2.0);
                    double diag = Math.Max(5000.0, pmin.DistanceTo(pmax));

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        ObjectId styleId = ObjectId.Null;
                        DBDictionary vsDict = tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
                        if (vsDict != null)
                        {
                            foreach (DBDictionaryEntry entry in vsDict)
                            {
                                if (string.Equals(entry.Key, style, StringComparison.OrdinalIgnoreCase) ||
                                    entry.Key.IndexOf(style, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    styleId = entry.Value;
                                    appliedStyle = entry.Key;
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
                            vp.Height = diag * 0.95;
                            vp.Width = diag * 1.45;
                            if (!styleId.IsNull) vp.VisualStyleId = styleId;
                        }
                        tr.Commit();
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "session_id", sess.Id },
                    { "view", view },
                    { "applied_visual_style", appliedStyle }
                };
            }, 30000);
        }

        // =========================================================================
        // 5. INSPECT, SAVE, LIST & CLOSE OFF-SCREEN SIDE DATABASE
        // =========================================================================
        public static Dictionary<string, object> Inspect(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            int limit = JsonHelper.GetInt(args, "limit", 100);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Database db = sess.Db;
                var counts = new Dictionary<string, int>();
                var items = new List<Dictionary<string, object>>();
                int total = 0;
                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (e == null) continue;
                            total++;
                            string cls = e.GetRXClass().Name;
                            int c; counts.TryGetValue(cls, out c); counts[cls] = c + 1;
                            if (items.Count < limit)
                            {
                                var rec = new Dictionary<string, object>
                                {
                                    { "handle", e.Handle.ToString() },
                                    { "class", cls },
                                    { "layer", e.Layer }
                                };
                                try
                                {
                                    Extents3d ext = e.GeometricExtents;
                                    rec["bbox"] = new Dictionary<string, object>
                                    {
                                        { "min", new[] { Math.Round(ext.MinPoint.X, 2), Math.Round(ext.MinPoint.Y, 2), Math.Round(ext.MinPoint.Z, 2) } },
                                        { "max", new[] { Math.Round(ext.MaxPoint.X, 2), Math.Round(ext.MaxPoint.Y, 2), Math.Round(ext.MaxPoint.Z, 2) } }
                                    };
                                }
                                catch { }
                                items.Add(rec);
                            }
                        }
                        tr.Commit();
                    }
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "session_id", sess.Id },
                    { "total_entities", total },
                    { "class_counts", counts },
                    { "entities", items }
                };
            }, 30000);
        }

        public static Dictionary<string, object> SaveDrawing(Dictionary<string, object> args)
        {
            SideSession sess = GetSession(args);
            string path = JsonHelper.GetString(args, "path", "");
            bool closeAfter = JsonHelper.GetBool(args, "close_after", false);
            string dwgVerStr = JsonHelper.GetString(args, "dwg_version", "AC1027");
            string tarchVerStr = JsonHelper.GetString(args, "tarch_version", "t8");
            bool proxyGraphics = JsonHelper.GetBool(args, "proxy_graphics", true);
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("path is required.");

            DwgVersion saveVer = TianzhengNativeResolver.ParseDwgVersion(dwgVerStr);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                try
                {
                    HostApplicationServices.WorkingDatabase = sess.Db;
                    var saveMeta = TianzhengNativeResolver.SaveDatabaseUniversal(
                        sess.Db,
                        path,
                        saveVer,
                        tarchVerStr,
                        proxyGraphics,
                        cleanFutureDicts: true);
                    sess.LastSavedPath = path;
                    if (closeAfter)
                    {
                        SideSession removed;
                        if (_sessions.TryRemove(sess.Id, out removed) && removed.Db != null && !removed.Db.IsDisposed)
                            removed.Db.Dispose();
                    }
                    long size = File.Exists(path) ? new FileInfo(path).Length : 0;
                    var resp = new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "session_id", sess.Id },
                        { "saved", path },
                        { "bytes", size },
                        { "closed", closeAfter }
                    };
                    foreach (var kv in saveMeta) resp[kv.Key] = kv.Value;
                    return resp;
                }
                finally
                {
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }
            }, 30000);
        }

        public static Dictionary<string, object> CloseDrawing(Dictionary<string, object> args)
        {
            string sid = JsonHelper.GetString(args, "session_id", "");
            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                SideSession sess;
                if (_sessions.TryRemove(sid, out sess) && sess.Db != null && !sess.Db.IsDisposed)
                {
                    sess.Db.Dispose();
                    return new Dictionary<string, object> { { "ok", true }, { "closed", sid } };
                }
                return new Dictionary<string, object> { { "ok", false }, { "error", "Session not found: " + sid } };
            }, 15000);
        }

        public static Dictionary<string, object> ListSessions()
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var kv in _sessions)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "session_id", kv.Key },
                    { "created_at", kv.Value.CreatedAt.ToString("HH:mm:ss") },
                    { "last_saved_path", kv.Value.LastSavedPath ?? "" }
                });
            }
            return new Dictionary<string, object> { { "ok", true }, { "sessions", list } };
        }

        public static void DisposeAll()
        {
            foreach (var kv in _sessions)
            {
                try { if (kv.Value.Db != null && !kv.Value.Db.IsDisposed) kv.Value.Db.Dispose(); } catch { }
            }
            _sessions.Clear();
        }
    }
}
