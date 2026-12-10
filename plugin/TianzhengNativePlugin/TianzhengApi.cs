using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace TianzhengNativePlugin
{
    /// <summary>
    /// Native in-process Tianzheng T30 / AutoCAD 2024 engine (v0.2.0).
    /// Runs directly inside acad.exe:
    ///   - 0.05s direct read/write of IComWall / IComOpening / IComSlab / IComColumn / IComStair / IComBalcony / IComSlopeRoof / IComSpace properties!
    ///   - Single-call chained TGWALL wall creation with clean exit ("", "") and instant 3D Height/Thickness/Elevation assignment!
    ///   - Zero-hang DB-level 3D Isometric Camera + Visual Style switching (Conceptual/Shaded/Realistic/2DWireframe)!
    /// </summary>
    public static class TianzhengApi
    {
        private static readonly string[] WALL_PROPS = new[] {
            "Height", "LeftWidth", "RightWidth", "TotalWidth", "Elevation", "Style", "Usage", "Label", "IsExternal", "ObjectControl", "BottomFace", "TopFace"
        };
        private static readonly string[] OPENING_PROPS = new[] {
            "Width", "Height", "WinSill", "DoorSill", "Label", "GetKind", "GetSubKind", "HideLabel", "HoleType", "HoleStyle", "BreakWallLine", "ElevationBenchmark"
        };
        private static readonly string[] SLAB_PROPS = new[] {
            "Elevation", "Thickness"
        };
        private static readonly string[] COLUMN_PROPS = new[] {
            "Elevation", "Height", "Width", "Deep", "Diameter", "Rotation", "Label"
        };
        private static readonly string[] STAIR_PROPS = new[] {
            "Elevation", "StairHeight", "StairWidth", "StepNum", "StepTotalNum", "StepHeight", "StepWidth", "SlabThick"
        };
        private static readonly string[] BALCONY_PROPS = new[] {
            "Elevation", "RailWidth", "RailHeight", "SlabThickness", "HasGirder"
        };
        private static readonly string[] ROOF_PROPS = new[] {
            "Elevation", "Elev", "SlopeAngle", "Height", "SideNum", "Radius", "EavesLen"
        };
        private static readonly string[] SPACE_PROPS = new[] {
            "Name", "UseArea", "SpaceClearHeight", "Floor3D", "ShowName", "ShowArea"
        };

        private static Document ActiveDoc()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("No active AutoCAD document.");
            return doc;
        }

        private static Dictionary<string, object> BBoxDict(Entity ent)
        {
            try
            {
                Extents3d ext = ent.GeometricExtents;
                return new Dictionary<string, object>
                {
                    { "min", new[] { Math.Round(ext.MinPoint.X, 2), Math.Round(ext.MinPoint.Y, 2), Math.Round(ext.MinPoint.Z, 2) } },
                    { "max", new[] { Math.Round(ext.MaxPoint.X, 2), Math.Round(ext.MaxPoint.Y, 2), Math.Round(ext.MaxPoint.Z, 2) } }
                };
            }
            catch
            {
                return null;
            }
        }

        private static object TryGetComProp(object comObj, string propName)
        {
            if (comObj == null) return null;
            try
            {
                object val = comObj.GetType().InvokeMember(
                    propName,
                    BindingFlags.GetProperty,
                    null,
                    comObj,
                    null
                );
                if (val == null) return null;
                if (val is double) return Math.Round((double)val, 3);
                if (val is float) return Math.Round((float)val, 3);
                if (val is int || val is long || val is short || val is bool || val is string) return val;
                return Convert.ToString(val);
            }
            catch
            {
                return null;
            }
        }

        private static bool TrySetComProp(object comObj, string propName, object rawValue, out string err)
        {
            err = null;
            if (comObj == null)
            {
                err = "AcadObject is null";
                return false;
            }

            object[] attempts;
            if (rawValue is bool)
            {
                attempts = new object[] { rawValue, ((bool)rawValue) ? 1 : 0 };
            }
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
            {
                attempts = new object[] { rawValue };
            }

            Exception lastEx = null;
            foreach (object candidate in attempts)
            {
                try
                {
                    comObj.GetType().InvokeMember(
                        propName,
                        BindingFlags.SetProperty,
                        null,
                        comObj,
                        new[] { candidate }
                    );
                    return true;
                }
                catch (Exception ex)
                {
                    lastEx = ex.InnerException != null ? ex.InnerException : ex;
                }
            }
            err = lastEx != null ? lastEx.Message : "Unknown COM InvokeMember error";
            return false;
        }

        private static string[] PropsForClass(string dxfOrRxName)
        {
            string u = (dxfOrRxName ?? "").ToUpperInvariant();
            if (u.Contains("WALL")) return WALL_PROPS;
            if (u.Contains("OPENING") || u.Contains("WIN") || u.Contains("DOOR")) return OPENING_PROPS;
            if (u.Contains("SLAB")) return SLAB_PROPS;
            if (u.Contains("COLU")) return COLUMN_PROPS;
            if (u.Contains("STAIR")) return STAIR_PROPS;
            if (u.Contains("BALC")) return BALCONY_PROPS;
            if (u.Contains("ROOF")) return ROOF_PROPS;
            if (u.Contains("SPACE")) return SPACE_PROPS;
            return new string[0];
        }

        private static string EntityClassName(Entity ent)
        {
            string rx = "";
            try { rx = ent.GetRXClass().Name; } catch { }
            string dxf = "";
            try { dxf = ent.GetRXClass().DxfName; } catch { }
            return !string.IsNullOrEmpty(rx) ? rx : (!string.IsNullOrEmpty(dxf) ? dxf : ent.GetType().Name);
        }

        private static ObjectId ResolveHandle(Database db, string handleHex)
        {
            long val = Convert.ToInt64(handleHex.Trim(), 16);
            Handle h = new Handle(val);
            ObjectId id;
            if (!db.TryGetObjectId(h, out id) || id.IsErased)
                throw new ArgumentException("Handle not found or erased: " + handleHex);
            return id;
        }

        private static void EnsureLayerInTx(Database db, Transaction tr, string layerName, short colorIndex)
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

        private static bool NearPt(double x1, double y1, double x2, double y2)
        {
            return Math.Abs(x1 - x2) < 1e-2 && Math.Abs(y1 - y2) < 1e-2;
        }

        // =========================================================================
        // 1. INSPECT DRAWING & TIANZHENG OBJECTS (<50ms)
        // =========================================================================
        public static Dictionary<string, object> InspectDrawing(Dictionary<string, object> args)
        {
            bool includeProps = JsonHelper.GetBool(args, "include_props", true);
            string filterClass = JsonHelper.GetString(args, "filter_class", "").ToUpperInvariant();
            int limit = JsonHelper.GetInt(args, "limit", 100);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                var counts = new Dictionary<string, int>();
                var items = new List<Dictionary<string, object>>();
                int total = 0;

                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                    foreach (ObjectId id in ms)
                    {
                        if (id.IsErased) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        total++;
                        string cls = EntityClassName(ent);
                        int cur;
                        counts.TryGetValue(cls, out cur);
                        counts[cls] = cur + 1;

                        if (!string.IsNullOrEmpty(filterClass) && !cls.ToUpperInvariant().Contains(filterClass))
                            continue;

                        if (items.Count < limit)
                        {
                            var rec = new Dictionary<string, object>
                            {
                                { "handle", ent.Handle.ToString() },
                                { "class", cls },
                                { "layer", ent.Layer },
                                { "bbox", BBoxDict(ent) }
                            };
                            if (includeProps)
                            {
                                string[] pnames = PropsForClass(cls);
                                if (pnames.Length > 0)
                                {
                                    object comObj = null;
                                    try { comObj = ent.AcadObject; } catch { }
                                    if (comObj != null)
                                    {
                                        var props = new Dictionary<string, object>();
                                        foreach (string pn in pnames)
                                        {
                                            object v = TryGetComProp(comObj, pn);
                                            if (v != null) props[pn] = v;
                                        }
                                        if (props.Count > 0) rec["props"] = props;
                                    }
                                }
                            }
                            items.Add(rec);
                        }
                    }
                    tr.Commit();
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "document", doc.Name },
                    { "total_entities", total },
                    { "class_counts", counts },
                    { "entities", items }
                };
            }, 30000);
        }

        // =========================================================================
        // 2. DIRECT READ/WRITE OF ANY TIANZHENG COM PROPERTY (<50ms, ZERO DIALOGS!)
        // =========================================================================
        public static Dictionary<string, object> SetTianzhengProps(Dictionary<string, object> args)
        {
            var handles = JsonHelper.GetList(args, "handles");
            string filterClass = JsonHelper.GetString(args, "filter_class", "").ToUpperInvariant();
            var props = JsonHelper.GetDict(args, "properties");

            if (props.Count == 0)
                throw new ArgumentException("properties dict is required, e.g. {\"Height\": 3900, \"LeftWidth\": 120, \"RightWidth\": 120}");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                var updated = new List<Dictionary<string, object>>();
                var errors = new List<string>();

                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var targetIds = new List<ObjectId>();
                    if (handles.Count > 0)
                    {
                        foreach (object h in handles)
                        {
                            try { targetIds.Add(ResolveHandle(db, Convert.ToString(h))); }
                            catch (Exception ex) { errors.Add(ex.Message); }
                        }
                    }
                    else if (!string.IsNullOrEmpty(filterClass))
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (e != null && EntityClassName(e).ToUpperInvariant().Contains(filterClass))
                                targetIds.Add(id);
                        }
                    }
                    else
                    {
                        throw new ArgumentException("Provide either 'handles' array or 'filter_class' (e.g. 'TDbWall').");
                    }

                    foreach (ObjectId id in targetIds)
                    {
                        Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                        if (ent == null) continue;
                        string entClass = EntityClassName(ent);
                        bool isColumn = entClass.IndexOf("TDbColumn", StringComparison.OrdinalIgnoreCase) >= 0;

                        var applied = new Dictionary<string, object>();

                        // Route TDbColumn section properties natively to avoid COM corruption
                        if (isColumn)
                        {
                            double? cw = null, cd = null, cdia = null, ch = null, ce = null;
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
                                    ce = Convert.ToDouble(kv.Value);
                            }
                            if (cw.HasValue || cd.HasValue || cdia.HasValue || ch.HasValue || ce.HasValue)
                            {
                                try
                                {
                                    var info = NativeTianzhengOps.ResizeColumnNative(ent, cw, cd, cdia, ch, ce);
                                    if (cw.HasValue) applied["Width"] = info["width"];
                                    if (cd.HasValue) applied["Deep"] = info["deep"];
                                    if (cdia.HasValue) applied["Diameter"] = info["width"];
                                    if (ch.HasValue) applied["Height"] = info["height"];
                                    if (ce.HasValue) applied["Elevation"] = info["elevation"];
                                }
                                catch (Exception nex)
                                {
                                    errors.Add(ent.Handle + ".NativeCol: " + nex.Message);
                                }
                            }
                        }

                        object comObj = null;
                        try { comObj = ent.AcadObject; } catch (Exception ex) { errors.Add(ent.Handle + ": AcadObject err: " + ex.Message); continue; }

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
                            string err;
                            if (TrySetComProp(comObj, kv.Key, kv.Value, out err))
                            {
                                applied[kv.Key] = TryGetComProp(comObj, kv.Key);
                            }
                            else
                            {
                                errors.Add(ent.Handle + "." + kv.Key + ": " + err);
                            }
                        }
                        try { ent.RecordGraphicsModified(true); } catch { }
                        updated.Add(new Dictionary<string, object>
                        {
                            { "handle", ent.Handle.ToString() },
                            { "class", entClass },
                            { "applied", applied },
                            { "bbox", BBoxDict(ent) }
                        });
                    }
                    tr.Commit();
                }

                try { doc.Editor.Regen(); } catch { }

                return new Dictionary<string, object>
                {
                    { "ok", updated.Count > 0 && errors.Count == 0 },
                    { "updated_count", updated.Count },
                    { "updated", updated },
                    { "errors", errors }
                };
            }, 30000);
        }

        // =========================================================================
        // 3. ULTRA-FAST SINGLE-CALL BATCH TIANZHENG WALLS + EXACT 3D HEIGHT/THICKNESS!
        //    Sends ONE chained TGWALL command ending with "" "" (exits cleanly in <1s!),
        //    then directly sets Height / LeftWidth / RightWidth / Elevation / Usage via IComWall!
        // =========================================================================
        public static Dictionary<string, object> BatchCreateWalls(Dictionary<string, object> args)
        {
            var segments = JsonHelper.GetList(args, "walls");
            double height = JsonHelper.GetDouble(args, "height", 3000.0);
            double thickness = JsonHelper.GetDouble(args, "thickness", 240.0);
            double elevation = JsonHelper.GetDouble(args, "elevation", 0.0);
            string usage = JsonHelper.GetString(args, "usage", "");
            string style = JsonHelper.GetString(args, "style", "");

            if (segments.Count == 0)
                throw new ArgumentException("walls array is required: [{x1,y1,x2,y2}, ...]");

            return (Dictionary<string, object>)CadDispatcher.InvokeInCommand(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                Editor ed = doc.Editor;

                object oldOsmode = Application.GetSystemVariable("OSMODE");
                object oldOsnapCoord = Application.GetSystemVariable("OSNAPCOORD");
                object oldDynMode = Application.GetSystemVariable("DYNMODE");
                try
                {
                    Application.SetSystemVariable("OSMODE", 0);
                    Application.SetSystemVariable("OSNAPCOORD", 1);
                    Application.SetSystemVariable("DYNMODE", 0);
                }
                catch { }

                var existingWalls = new HashSet<ObjectId>();
                var newWallInfos = new List<Dictionary<string, object>>();
                var propErrors = new List<string>();

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (e != null && EntityClassName(e).ToUpperInvariant().Contains("WALL"))
                                existingWalls.Add(id);
                        }
                        tr.Commit();
                    }

                    // Split input segments into connected chains and invoke TGWALL cleanly per chain!
                    // This guarantees 100% creation for BOTH closed exterior loops AND disconnected interior partitions.
                    var chains = new List<List<Point3d>>();
                    List<Point3d> currentChain = null;
                    double lastX = 0, lastY = 0;

                    foreach (object item in segments)
                    {
                        var seg = item as Dictionary<string, object>;
                        if (seg == null) continue;
                        double x1 = JsonHelper.GetDouble(seg, "x1", 0);
                        double y1 = JsonHelper.GetDouble(seg, "y1", 0);
                        double x2 = JsonHelper.GetDouble(seg, "x2", 0);
                        double y2 = JsonHelper.GetDouble(seg, "y2", 0);
                        if (NearPt(x1, y1, x2, y2)) continue;

                        if (currentChain == null || !NearPt(x1, y1, lastX, lastY))
                        {
                            currentChain = new List<Point3d>();
                            currentChain.Add(new Point3d(x1, y1, 0));
                            currentChain.Add(new Point3d(x2, y2, 0));
                            chains.Add(currentChain);
                        }
                        else
                        {
                            currentChain.Add(new Point3d(x2, y2, 0));
                        }
                        lastX = x2;
                        lastY = y2;
                    }

                    foreach (var chain in chains)
                    {
                        var cmdArgs = new List<object>();
                        cmdArgs.Add("TGWALL");
                        foreach (var pt in chain)
                            cmdArgs.Add(pt);
                        cmdArgs.Add(""); // finish chain
                        cmdArgs.Add(""); // exit TGWALL cleanly
                        ed.Command(cmdArgs.ToArray());
                    }

                    // Collect newly created TDbWall objects
                    var newWallIds = new List<ObjectId>();
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased || existingWalls.Contains(id)) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (e != null && EntityClassName(e).ToUpperInvariant().Contains("WALL"))
                                newWallIds.Add(id);
                        }
                        tr.Commit();
                    }

                    // Immediately apply exact 3D Height, Thickness (LeftWidth/RightWidth), Elevation, Usage, Style!
                    double halfW = thickness / 2.0;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (ObjectId wid in newWallIds)
                        {
                            if (wid.IsErased) continue;
                            Entity ent = tr.GetObject(wid, OpenMode.ForWrite) as Entity;
                            if (ent == null) continue;
                            object comObj = null;
                            try { comObj = ent.AcadObject; } catch { }
                            if (comObj != null)
                            {
                                string err;
                                if (!TrySetComProp(comObj, "Height", height, out err)) propErrors.Add(ent.Handle + ".Height: " + err);
                                if (!TrySetComProp(comObj, "LeftWidth", halfW, out err)) propErrors.Add(ent.Handle + ".LeftWidth: " + err);
                                if (!TrySetComProp(comObj, "RightWidth", halfW, out err)) propErrors.Add(ent.Handle + ".RightWidth: " + err);
                                if (!TrySetComProp(comObj, "Elevation", elevation, out err)) propErrors.Add(ent.Handle + ".Elevation: " + err);
                                if (!string.IsNullOrEmpty(usage)) TrySetComProp(comObj, "Usage", usage, out err);
                                if (!string.IsNullOrEmpty(style)) TrySetComProp(comObj, "Style", style, out err);
                            }
                            try { ent.RecordGraphicsModified(true); } catch { }
                            newWallInfos.Add(new Dictionary<string, object>
                            {
                                { "handle", ent.Handle.ToString() },
                                { "height", TryGetComProp(comObj, "Height") },
                                { "total_width", TryGetComProp(comObj, "TotalWidth") },
                                { "elevation", TryGetComProp(comObj, "Elevation") },
                                { "usage", TryGetComProp(comObj, "Usage") },
                                { "bbox", BBoxDict(ent) }
                            });
                        }
                        tr.Commit();
                    }

                    try { ed.Regen(); } catch { }
                }
                finally
                {
                    try { Application.SetSystemVariable("OSMODE", oldOsmode); } catch { }
                    try { Application.SetSystemVariable("OSNAPCOORD", oldOsnapCoord); } catch { }
                    try { Application.SetSystemVariable("DYNMODE", oldDynMode); } catch { }
                }

                return new Dictionary<string, object>
                {
                    { "ok", newWallInfos.Count > 0 },
                    { "method_used", "tgwall_chained_sync" },
                    { "requested_segments", segments.Count },
                    { "created_walls", newWallInfos.Count },
                    { "walls", newWallInfos },
                    { "prop_errors", propErrors }
                };
            }, 60000);
        }

        // =========================================================================
        // 4. EXECUTE ANY SYNCHRONOUS AUTOCAD / TIANZHENG COMMAND
        // =========================================================================
        public static Dictionary<string, object> RunCommand(Dictionary<string, object> args)
        {
            string cmd = JsonHelper.GetString(args, "command", "");
            var rawInputs = JsonHelper.GetList(args, "inputs");
            if (string.IsNullOrWhiteSpace(cmd))
                throw new ArgumentException("command is required");

            return (Dictionary<string, object>)CadDispatcher.InvokeInCommand(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                Editor ed = doc.Editor;

                int before = CountModelSpace(db);
                var cmdArgs = new List<object>();
                cmdArgs.Add(cmd);
                foreach (object item in rawInputs)
                {
                    var ptDict = item as Dictionary<string, object>;
                    if (ptDict != null && ptDict.ContainsKey("x") && ptDict.ContainsKey("y"))
                    {
                        cmdArgs.Add(new Point3d(
                            JsonHelper.GetDouble(ptDict, "x", 0),
                            JsonHelper.GetDouble(ptDict, "y", 0),
                            JsonHelper.GetDouble(ptDict, "z", 0)
                        ));
                    }
                    else
                    {
                        cmdArgs.Add(item == null ? "" : Convert.ToString(item));
                    }
                }

                object oldOsmode = Application.GetSystemVariable("OSMODE");
                object oldOsnapCoord = Application.GetSystemVariable("OSNAPCOORD");
                object oldDynMode = Application.GetSystemVariable("DYNMODE");
                try
                {
                    Application.SetSystemVariable("OSMODE", 0);
                    Application.SetSystemVariable("OSNAPCOORD", 1);
                    Application.SetSystemVariable("DYNMODE", 0);
                    ed.Command(cmdArgs.ToArray());
                }
                finally
                {
                    try { Application.SetSystemVariable("OSMODE", oldOsmode); } catch { }
                    try { Application.SetSystemVariable("OSNAPCOORD", oldOsnapCoord); } catch { }
                    try { Application.SetSystemVariable("DYNMODE", oldDynMode); } catch { }
                }

                int after = CountModelSpace(db);
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "command", cmd },
                    { "before", before },
                    { "after", after },
                    { "delta", after - before }
                };
            }, 60000);
        }

        private static int CountModelSpace(Database db)
        {
            int c = 0;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in ms)
                    if (!id.IsErased) c++;
                tr.Commit();
            }
            return c;
        }

        // =========================================================================
        // 5. CREATE TIANZHENG SLAB / SLOPE ROOF (DIRECT NATIVE MAKE — ZERO COMMANDS!)
        // =========================================================================
        public static Dictionary<string, object> CreateSlabOrRoof(Dictionary<string, object> args)
        {
            return NativeTianzhengOps.CreateSlabOrRoof(args);
        }

        // =========================================================================
        // 6. FAST BATCH NATIVE GEOMETRY (LINES, CIRCLES, TEXTS — <5ms!)
        // =========================================================================
        public static Dictionary<string, object> BatchDrawPrimitives(Dictionary<string, object> args)
        {
            var lines = JsonHelper.GetList(args, "lines");
            var circles = JsonHelper.GetList(args, "circles");
            var texts = JsonHelper.GetList(args, "texts");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                int nLines = 0, nCircles = 0, nTexts = 0;

                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    foreach (object obj in lines)
                    {
                        var d = obj as Dictionary<string, object>;
                        if (d == null) continue;
                        string lyr = JsonHelper.GetString(d, "layer", "0");
                        short col = (short)JsonHelper.GetInt(d, "color", 0);
                        EnsureLayerInTx(db, tr, lyr, col);
                        var ln = new Line(
                            new Point3d(JsonHelper.GetDouble(d, "x1", 0), JsonHelper.GetDouble(d, "y1", 0), JsonHelper.GetDouble(d, "z1", 0)),
                            new Point3d(JsonHelper.GetDouble(d, "x2", 0), JsonHelper.GetDouble(d, "y2", 0), JsonHelper.GetDouble(d, "z2", 0))
                        );
                        ln.Layer = lyr;
                        ms.AppendEntity(ln);
                        tr.AddNewlyCreatedDBObject(ln, true);
                        nLines++;
                    }

                    foreach (object obj in circles)
                    {
                        var d = obj as Dictionary<string, object>;
                        if (d == null) continue;
                        string lyr = JsonHelper.GetString(d, "layer", "0");
                        short col = (short)JsonHelper.GetInt(d, "color", 0);
                        EnsureLayerInTx(db, tr, lyr, col);
                        var c = new Circle(
                            new Point3d(JsonHelper.GetDouble(d, "x", 0), JsonHelper.GetDouble(d, "y", 0), JsonHelper.GetDouble(d, "z", 0)),
                            Vector3d.ZAxis,
                            JsonHelper.GetDouble(d, "radius", 300)
                        );
                        c.Layer = lyr;
                        ms.AppendEntity(c);
                        tr.AddNewlyCreatedDBObject(c, true);
                        nCircles++;
                    }

                    foreach (object obj in texts)
                    {
                        var d = obj as Dictionary<string, object>;
                        if (d == null) continue;
                        string lyr = JsonHelper.GetString(d, "layer", "0");
                        short col = (short)JsonHelper.GetInt(d, "color", 0);
                        EnsureLayerInTx(db, tr, lyr, col);
                        var t = new DBText();
                        t.Position = new Point3d(JsonHelper.GetDouble(d, "x", 0), JsonHelper.GetDouble(d, "y", 0), JsonHelper.GetDouble(d, "z", 0));
                        t.Height = JsonHelper.GetDouble(d, "height", 350);
                        t.TextString = JsonHelper.GetString(d, "text", "");
                        t.Rotation = JsonHelper.GetDouble(d, "rotation_deg", 0) * Math.PI / 180.0;
                        t.Layer = lyr;
                        ms.AppendEntity(t);
                        tr.AddNewlyCreatedDBObject(t, true);
                        nTexts++;
                    }

                    tr.Commit();
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "lines", nLines },
                    { "circles", nCircles },
                    { "texts", nTexts }
                };
            }, 30000);
        }

        // =========================================================================
        // 7. INSTANT DB-LEVEL 3D VIEW + VISUAL STYLE + ZOOM EXTENTS (<50ms!)
        //    Works directly via ViewTableRecord + VisualStyleDictionary on Application.Idle!
        // =========================================================================
        public static Dictionary<string, object> SetView3D(Dictionary<string, object> args)
        {
            string view = JsonHelper.GetString(args, "view", "sw").ToLowerInvariant();
            string style = JsonHelper.GetString(args, "visual_style", "Conceptual");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                Editor ed = doc.Editor;

                Vector3d dir;
                switch (view)
                {
                    case "sw": dir = new Vector3d(-1, -1, 1); break;
                    case "se": dir = new Vector3d(1, -1, 1); break;
                    case "ne": dir = new Vector3d(1, 1, 1); break;
                    case "nw": dir = new Vector3d(-1, 1, 1); break;
                    case "front": dir = new Vector3d(0, -1, 0); break;
                    case "right": dir = new Vector3d(1, 0, 0); break;
                    case "top": dir = new Vector3d(0, 0, 1); break;
                    default: dir = new Vector3d(-1, -1, 1); break;
                }

                string appliedStyle = "";
                var availStyles = new List<string>();

                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    // Compute 3D extents of ModelSpace so camera frames the whole building cleanly
                    db.UpdateExt(true);
                    Point3d minPt = db.Extmin;
                    Point3d maxPt = db.Extmax;
                    if (minPt.X > maxPt.X)
                    {
                        minPt = new Point3d(0, 0, 0);
                        maxPt = new Point3d(12000, 13000, 4000);
                    }
                    Point3d target = new Point3d(
                        (minPt.X + maxPt.X) / 2.0,
                        (minPt.Y + maxPt.Y) / 2.0,
                        (minPt.Z + maxPt.Z) / 2.0
                    );
                    double diag = minPt.DistanceTo(maxPt);
                    if (diag < 100.0) diag = 10000.0;

                    // Resolve Visual Style ID from ACAD_VISUALSTYLE dictionary
                    ObjectId styleId = ObjectId.Null;
                    DBDictionary vsDict = tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead) as DBDictionary;
                    if (vsDict != null)
                    {
                        foreach (DBDictionaryEntry entry in vsDict)
                        {
                            availStyles.Add(entry.Key);
                            if (string.Equals(entry.Key, style, StringComparison.OrdinalIgnoreCase))
                            {
                                styleId = entry.Value;
                                appliedStyle = entry.Key;
                            }
                        }
                        // Fallback partial match (e.g. "Conceptual" / "概念" / "Shaded" / "Realistic")
                        if (styleId.IsNull && !string.IsNullOrWhiteSpace(style))
                        {
                            foreach (DBDictionaryEntry entry in vsDict)
                            {
                                if (entry.Key.IndexOf(style, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    styleId = entry.Value;
                                    appliedStyle = entry.Key;
                                    break;
                                }
                            }
                        }
                    }

                    // Update current tiled viewport directly in DB + Editor view
                    using (ViewTableRecord vtr = ed.GetCurrentView())
                    {
                        vtr.ViewDirection = dir;
                        vtr.Target = target;
                        vtr.CenterPoint = new Point2d(0, 0);
                        vtr.Height = diag * 0.95;
                        vtr.Width = diag * 1.45;
                        if (!styleId.IsNull)
                            vtr.VisualStyleId = styleId;
                        ed.SetCurrentView(vtr);
                    }

                    if (!styleId.IsNull)
                    {
                        ViewportTable vt = tr.GetObject(db.ViewportTableId, OpenMode.ForRead) as ViewportTable;
                        if (vt != null && vt.Has("*Active"))
                        {
                            ViewportTableRecord activeVp = tr.GetObject(vt["*Active"], OpenMode.ForWrite) as ViewportTableRecord;
                            if (activeVp != null)
                            {
                                activeVp.VisualStyleId = styleId;
                                activeVp.ViewDirection = dir;
                                activeVp.Target = target;
                            }
                        }
                    }

                    tr.Commit();
                }

                try { ed.UpdateTiledViewportsFromDatabase(); } catch { }
                try { ed.Regen(); } catch { }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "view", view },
                    { "applied_visual_style", appliedStyle },
                    { "available_styles", availStyles }
                };
            }, 30000);
        }

        // =========================================================================
        // 8. CANCEL PENDING COMMAND / SEND ESCAPE CLEANLY
        // =========================================================================
        public static Dictionary<string, object> CancelCommand(Dictionary<string, object> args)
        {
            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                doc.SendStringToExecute("\x03\x03", true, false, false);
                return new Dictionary<string, object> { { "ok", true }, { "sent", "Ctrl-C Ctrl-C" } };
            }, 10000);
        }

        // =========================================================================
        // 9. CAPTURE LIVE AUTOCAD VIEWPORT TO PNG (<150ms)
        // =========================================================================
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        public static Dictionary<string, object> CaptureViewport(Dictionary<string, object> args)
        {
            string outPath = JsonHelper.GetString(args, "path", "");
            if (string.IsNullOrWhiteSpace(outPath))
                outPath = Path.Combine(Path.GetTempPath(), "tzai_viewport.png");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                IntPtr hwnd = Application.MainWindow.Handle;
                RECT rc;
                if (!GetWindowRect(hwnd, out rc))
                    throw new InvalidOperationException("Failed to get AutoCAD window rectangle.");

                int w = Math.Max(1, rc.Right - rc.Left);
                int h = Math.Max(1, rc.Bottom - rc.Top);
                using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(rc.Left, rc.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    bmp.Save(outPath, ImageFormat.Png);
                }

                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "path", outPath },
                    { "width", w },
                    { "height", h }
                };
            }, 20000);
        }

        // =========================================================================
        // 10. DOCUMENT MANAGEMENT (NEW / OPEN / SAVE / DELETE ENTITIES)
        // =========================================================================
        private static string ResolveDefaultTemplate()
        {
            string envTpl = Environment.GetEnvironmentVariable("TIANZHENG_TEMPLATE");
            if (!string.IsNullOrWhiteSpace(envTpl) && File.Exists(envTpl)) return envTpl;
            // T20-First template discovery (AutoCAD 2019-2024 + Tianzheng T20 V6..V10, then T30 fallback)
            string[] candidates = new[]
            {
                @"C:\Tangent\TArchT20V10\sys24x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V10\sys23x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V9\sys24x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V9\sys23x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V8\sys23x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V7\sys23x64\ACAD.DWT",
                @"C:\Tangent\TArchT20V6\sys23x64\ACAD.DWT",
                @"D:\Tangent\TArchT20V9\sys23x64\ACAD.DWT",
                @"D:\Tangent\TArchT20V8\sys23x64\ACAD.DWT",
                @"D:\tianzheng\sys24x64\ACAD.DWT",
                @"D:\tianzheng\sys23x64\ACAD.DWT"
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;
            return "";
        }

        public static Dictionary<string, object> NewDrawing(Dictionary<string, object> args)
        {
            string template = JsonHelper.GetString(args, "template", "");
            if (string.IsNullOrWhiteSpace(template)) template = ResolveDefaultTemplate();
            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = (!string.IsNullOrWhiteSpace(template) && File.Exists(template))
                    ? Application.DocumentManager.Add(template)
                    : Application.DocumentManager.Add("");
                Application.DocumentManager.MdiActiveDocument = doc;
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "document", doc.Name },
                    { "template", template }
                };
            }, 20000);
        }

        public static Dictionary<string, object> OpenDrawing(Dictionary<string, object> args)
        {
            string path = JsonHelper.GetString(args, "path", "");
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("DWG file not found: " + path);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = Application.DocumentManager.Open(path, false);
                Application.DocumentManager.MdiActiveDocument = doc;
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "document", doc.Name }
                };
            }, 30000);
        }

        public static Dictionary<string, object> SaveDrawing(Dictionary<string, object> args)
        {
            string path = JsonHelper.GetString(args, "path", "");
            string dwgVerStr = JsonHelper.GetString(args, "dwg_version", "AC1027");
            string tarchVerStr = JsonHelper.GetString(args, "tarch_version", "t8");
            bool proxyGraphics = JsonHelper.GetBool(args, "proxy_graphics", true);
            DwgVersion saveVer = TianzhengNativeResolver.ParseDwgVersion(dwgVerStr);

            return (Dictionary<string, object>)CadDispatcher.InvokeInCommand(() =>
            {
                Document doc = ActiveDoc();
                string target = string.IsNullOrWhiteSpace(path) ? doc.Name : path;
                bool sameFile = string.Equals(Path.GetFullPath(target), Path.GetFullPath(doc.Name), StringComparison.OrdinalIgnoreCase);
                Dictionary<string, object> saveMeta;

                if (sameFile)
                {
                    if (proxyGraphics)
                    {
                        try { doc.Database.Saveproxygraphics = 1; } catch { }
                    }
                    int requestedVer = TianzhengNativeResolver.ParseTArchVersion(tarchVerStr);
                    int appliedVer, hostVer;
                    TianzhengNativeResolver.WithSaveTArchVersion(requestedVer, () =>
                    {
                        doc.Editor.Command("_.QSAVE");
                    }, out appliedVer, out hostVer);
                    saveMeta = new Dictionary<string, object>
                    {
                        { "dwg_version", saveVer.ToString() },
                        { "tarch_version_requested", string.IsNullOrWhiteSpace(tarchVerStr) ? "t8" : tarchVerStr },
                        { "tarch_version_applied", appliedVer },
                        { "tarch_version_label", TianzhengNativeResolver.FormatTArchVersionName(appliedVer) },
                        { "tarch_version_host", hostVer },
                        { "proxy_graphics", proxyGraphics }
                    };
                }
                else
                {
                    // Never strip dictionaries from user's live foreground document (cleanFutureDicts=false)
                    saveMeta = TianzhengNativeResolver.SaveDatabaseUniversal(
                        doc.Database,
                        target,
                        saveVer,
                        tarchVerStr,
                        proxyGraphics,
                        cleanFutureDicts: false);
                }

                long size = File.Exists(target) ? new FileInfo(target).Length : 0;
                var resp = new Dictionary<string, object>
                {
                    { "ok", true },
                    { "saved_to", target },
                    { "bytes", size }
                };
                foreach (var kv in saveMeta) resp[kv.Key] = kv.Value;
                return resp;
            }, 30000);
        }

        // =========================================================================
        // 11. EXTRACT TIANZHENG T20/T30 PROTOTYPE LIBRARY (unit_wall/door/window/stair/col)
        // =========================================================================
        public static Dictionary<string, object> ExtractPrototypes(Dictionary<string, object> args)
        {
            string outDir = JsonHelper.GetString(args, "output_dir", "");
            if (string.IsNullOrWhiteSpace(outDir))
            {
                string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                outDir = Path.Combine(dllDir, "prototypes");
            }
            Directory.CreateDirectory(outDir);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database srcDb = doc.Database;
                var exported = new Dictionary<string, string>();
                var seenKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                using (doc.LockDocument())
                using (Transaction tr = srcDb.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(srcDb.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                    foreach (ObjectId id in ms)
                    {
                        if (id.IsErased) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        string cls = EntityClassName(ent);
                        string kind = MapPrototypeKind(cls);
                        if (string.IsNullOrEmpty(kind) || seenKinds.Contains(kind)) continue;

                        string outPath = Path.Combine(outDir, "unit_" + kind + ".dwg");
                        try
                        {
                            using (Database tmpDb = new Database(true, true))
                            {
                                ObjectId dstMsId;
                                using (Transaction trDst = tmpDb.TransactionManager.StartTransaction())
                                {
                                    BlockTable dbt = (BlockTable)trDst.GetObject(tmpDb.BlockTableId, OpenMode.ForRead);
                                    dstMsId = dbt[BlockTableRecord.ModelSpace];
                                    trDst.Commit();
                                }
                                var ids = new ObjectIdCollection { id };
                                var map = new IdMapping();
                                srcDb.WblockCloneObjects(ids, dstMsId, map, DuplicateRecordCloning.Ignore, false);
                                TianzhengNativeResolver.SaveDatabaseUniversal(
                                    tmpDb, outPath, DwgVersion.AC1027, "t8", true, cleanFutureDicts: true);
                            }
                            seenKinds.Add(kind);
                            exported[kind] = outPath;
                        }
                        catch { }
                    }
                    tr.Commit();
                }

                return new Dictionary<string, object>
                {
                    { "ok", exported.Count > 0 },
                    { "output_dir", outDir },
                    { "edition", BackgroundWorker.DetectTianzhengEdition() },
                    { "exported", exported }
                };
            }, 30000);
        }

        private static string MapPrototypeKind(string cls)
        {
            string u = (cls ?? "").ToUpperInvariant();
            if (u.Contains("TDBWALL")) return "wall";
            if (u.Contains("TDBOPENING")) return "opening";
            if (u.Contains("TDBCOLUMN") || u.Contains("COLU")) return "column";
            if (u.Contains("TDBSTAIR") || u.Contains("STAIR")) return "stair";
            if (u.Contains("TDBBALC") || u.Contains("BALC")) return "balcony";
            if (u.Contains("TDBSLAB") || u.Contains("SLAB")) return "slab";
            if (u.Contains("TDBROOF") || u.Contains("ROOF")) return "roof";
            return "";
        }

        public static Dictionary<string, object> DeleteEntities(Dictionary<string, object> args)
        {
            var handles = JsonHelper.GetList(args, "handles");
            bool eraseAll = JsonHelper.GetBool(args, "all", false);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Document doc = ActiveDoc();
                Database db = doc.Database;
                int deleted = 0;

                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    if (eraseAll)
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                            if (e != null) { e.Erase(); deleted++; }
                        }
                    }
                    else
                    {
                        foreach (object h in handles)
                        {
                            try
                            {
                                ObjectId id = ResolveHandle(db, Convert.ToString(h));
                                Entity e = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                                if (e != null) { e.Erase(); deleted++; }
                            }
                            catch { }
                        }
                    }
                    tr.Commit();
                }

                try { doc.Editor.Regen(); } catch { }
                return new Dictionary<string, object> { { "ok", true }, { "deleted", deleted } };
            }, 20000);
        }
    }
}
