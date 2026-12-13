// NativeTianzhengOps.cs
// ---------------------------------------------------------------------------
// Direct native Tianzheng T20/T30 (AutoCAD R20-R25+) entity APIs via dynamic
// PE export resolution (TianzhengNativeResolver). Zero hardcoded RVAs, zero
// Editor.Command calls, zero UI dialogs; works identically in both active
// documents and off-screen Side-DB sessions.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace TianzhengNativePlugin
{
    public static class NativeTianzhengOps
    {
        // ---- Delegates (x64 single calling convention) ----
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_Ctor0(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_CtorInt(IntPtr self, int arg);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_CircleCtor(IntPtr self, IntPtr center3d, double radius);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisInt(IntPtr self, int v);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisByte(IntPtr self, byte v);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisWStr(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string s);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisBool(IntPtr self, [MarshalAs(UnmanagedType.I1)] bool v);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisDoubleInt(IntPtr self, double v, int flag);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_IntThisWStr(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string s);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisIntWStr(IntPtr self, int idx, [MarshalAs(UnmanagedType.LPWStr)] string s);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_IntThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate double Del_DoubleThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisDouble(IntPtr self, double v);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_IntThisDouble(IntPtr self, double v);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_IntThisDouble2(IntPtr self, double a, double b);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisPtr(IntPtr self, IntPtr ptr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_PtrThisPtr(IntPtr self, IntPtr ptr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_IntThisPtr(IntPtr self, IntPtr ptr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_PolyAppendNode(IntPtr self, IntPtr pt3, double bulge, int vis);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool Del_BoolThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_InitEqualSlope(IntPtr self, IntPtr poly, double slopeRad);

        private static T Fn<T>(string symbol) where T : class
        {
            return TianzhengNativeResolver.Resolve<T>(symbol);
        }

        private static IntPtr AllocZeroed(int bytes)
        {
            IntPtr p = Marshal.AllocHGlobal(bytes);
            byte[] z = new byte[bytes];
            Marshal.Copy(z, 0, p, bytes);
            return p;
        }

        private static void WritePoint3(IntPtr buf, double x, double y, double z)
        {
            double[] arr = new[] { x, y, z };
            Marshal.Copy(arr, 0, buf, 3);
        }

        private static double[] ReadPoint3(IntPtr buf)
        {
            double[] arr = new double[3];
            Marshal.Copy(buf, arr, 0, 3);
            return arr;
        }

        /// <summary>
        /// Build a native closed TGGePoly2D on the heap from 2D vertices + Z elevation.
        /// Caller MUST destroy with DestroyPoly2D in a finally block!
        /// </summary>
        private static IntPtr CreateClosedPoly2D(IList<Point2d> pts, double z)
        {
            if (pts == null || pts.Count < 3)
                throw new ArgumentException("TGGePoly2D requires at least 3 vertices.");

            var ctor = Fn<Del_Ctor0>(TianzhengNativeResolver.SYM_Poly2D_Ctor);
            var setFlag = Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Poly2D_SetFlag);
            var appendNode = Fn<Del_PolyAppendNode>(TianzhengNativeResolver.SYM_Poly2D_AppendNode);
            var setClosed = Fn<Del_BoolThis>(TianzhengNativeResolver.SYM_Poly2D_SetClosed);
            var setElev = Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_PointList_SetElevation);

            IntPtr poly = AllocZeroed(512);
            IntPtr ptBuf = AllocZeroed(32);
            bool constructed = false;
            try
            {
                ctor(poly);
                constructed = true;
                setFlag(poly, 1);
                for (int i = 0; i < pts.Count; i++)
                {
                    WritePoint3(ptBuf, pts[i].X, pts[i].Y, z);
                    appendNode(poly, ptBuf, 0.0, 0);
                }
                setClosed(poly);
                setElev(poly, z);
                return poly;
            }
            catch
            {
                if (constructed) DestroyPoly2D(poly);
                else Marshal.FreeHGlobal(poly);
                throw;
            }
            finally
            {
                Marshal.FreeHGlobal(ptBuf);
            }
        }

        private static void DestroyPoly2D(IntPtr poly)
        {
            if (poly == IntPtr.Zero) return;
            try
            {
                Del_VoidThis dtor;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThis>(TianzhengNativeResolver.SYM_Poly2D_Dtor, out dtor))
                    dtor(poly);
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(poly);
            }
        }

        // =========================================================================
        // 1. DIRECT NATIVE TDbWall CREATION (ZERO PROTOTYPE DWG NEEDED!)
        // =========================================================================

        /// <summary>
        /// Create a native Tianzheng TDbWall directly in memory via RXClass.Create() +
        /// TDbWall::SetBaseCurve + TWallData::SetHeight + TDbWall::SetStruWidth.
        /// Works identically in both active documents and off-screen Side-DB sessions.
        /// </summary>
        public static Entity CreateWallNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            double x1,
            double y1,
            double x2,
            double y2,
            double height,
            double thickness,
            double elevation,
            string usage)
        {
            double dx = x2 - x1, dy = y2 - y1;
            if (Math.Sqrt(dx * dx + dy * dy) < 1.0)
                throw new ArgumentException("Wall segment length must be >= 1mm.");

            var fnSetBaseCurve = Fn<Del_IntThisPtr>(TianzhengNativeResolver.SYM_Wall_SetBaseCurve);
            var fnSetStruWidth = Fn<Del_IntThisDouble2>(TianzhengNativeResolver.SYM_Wall_SetStruWidth);
            var fnSetHeight = Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_WallData_SetHeight);

            Entity wallEnt = TianzhengNativeResolver.CreateNativeEntity("TDbWall");
            bool appended = false;
            try
            {
                wallEnt.SetDatabaseDefaults(db);

                IntPtr pWall = wallEnt.UnmanagedObject;
                if (pWall == IntPtr.Zero)
                    throw new InvalidOperationException("TDbWall UnmanagedObject is null.");

                using (var baseLine = new Line(new Point3d(x1, y1, elevation), new Point3d(x2, y2, elevation)))
                {
                    int esCurve = fnSetBaseCurve(pWall, baseLine.UnmanagedObject);
                    if (esCurve != 0)
                        throw new InvalidOperationException("TDbWall::SetBaseCurve failed with Acad::ErrorStatus=" + esCurve);
                }

                double half = thickness * 0.5;
                fnSetStruWidth(pWall, half, half);

                IntPtr pWallData = IntPtr.Add(pWall, TianzhengNativeResolver.OffWallData);
                fnSetHeight(pWallData, height);

                ms.AppendEntity(wallEnt);
                tr.AddNewlyCreatedDBObject(wallEnt, true);
                appended = true;

                // Sync COM properties (ensures Tianzheng property inspector & T20/T30 caches match)
                try
                {
                    object comObj = wallEnt.AcadObject;
                    if (comObj != null)
                    {
                        Type ct = comObj.GetType();
                        TryComSet(ct, comObj, "Height", height);
                        TryComSet(ct, comObj, "LeftWidth", half);
                        TryComSet(ct, comObj, "RightWidth", half);
                        if (Math.Abs(elevation) > 0.1)
                            TryComSet(ct, comObj, "Elevation", elevation);
                        if (!string.IsNullOrWhiteSpace(usage))
                            TryComSet(ct, comObj, "Usage", usage);
                    }
                }
                catch { }

                try { wallEnt.RecordGraphicsModified(true); } catch { }
                return wallEnt;
            }
            catch
            {
                if (!appended && wallEnt != null && !wallEnt.IsDisposed)
                {
                    try { wallEnt.Dispose(); } catch { }
                }
                throw;
            }
        }

        /// <summary>
        /// Trigger Tianzheng's native wall-corner relink & neighbor-graphics refresh
        /// (TDbWall::ReLinkWithOwner + UpdateAssocObjectGraphics) so L/T/cross wall
        /// corners clean up cleanly instead of showing overlapping corner squares.
        /// </summary>
        public static void CleanupWallsNative(IList<Entity> walls)
        {
            if (walls == null || walls.Count == 0) return;
            Del_VoidThis fnReLink;
            Del_VoidThis fnUpdateAssoc;
            TianzhengNativeResolver.TryResolve<Del_VoidThis>(TianzhengNativeResolver.SYM_Wall_ReLinkWithOwner, out fnReLink);
            TianzhengNativeResolver.TryResolve<Del_VoidThis>(TianzhengNativeResolver.SYM_Wall_UpdateAssocGraphics, out fnUpdateAssoc);

            foreach (Entity w in walls)
            {
                if (w == null || w.IsDisposed) continue;
                IntPtr p = w.UnmanagedObject;
                if (p == IntPtr.Zero) continue;
                if (fnReLink != null) { try { fnReLink(p); } catch { } }
                if (fnUpdateAssoc != null) { try { fnUpdateAssoc(p); } catch { } }
                try { w.RecordGraphicsModified(true); } catch { }
            }
        }

        private static void TryComSet(Type ct, object comObj, string prop, object val)
        {
            try { ct.InvokeMember(prop, BindingFlags.SetProperty, null, comObj, new[] { val }); }
            catch { }
        }

        /// <summary>
        /// Read exact vertical [zMin, zMax] span of a native TDbWall using exported
        /// TWallData::GetElevation / TWallData::GetHeight (used for multi-story binding).
        /// </summary>
        public static bool TryGetWallVerticalSpan(Entity wallEnt, out double zMin, out double zMax)
        {
            zMin = 0.0;
            zMax = 4000.0;
            if (wallEnt == null) return false;

            IntPtr pWall = wallEnt.UnmanagedObject;
            if (pWall != IntPtr.Zero)
            {
                Del_DoubleThis fnGetElev, fnGetHeight;
                if (TianzhengNativeResolver.TryResolve<Del_DoubleThis>(TianzhengNativeResolver.SYM_WallData_GetElevation, out fnGetElev) &&
                    TianzhengNativeResolver.TryResolve<Del_DoubleThis>(TianzhengNativeResolver.SYM_WallData_GetHeight, out fnGetHeight))
                {
                    try
                    {
                        IntPtr pData = IntPtr.Add(pWall, TianzhengNativeResolver.OffWallData);
                        double elev = fnGetElev(pData);
                        double h = fnGetHeight(pData);
                        if (!double.IsNaN(elev) && !double.IsInfinity(elev) &&
                            !double.IsNaN(h) && !double.IsInfinity(h) && h > 50.0 && h < 50000.0)
                        {
                            zMin = elev;
                            zMax = elev + h;
                            return true;
                        }
                    }
                    catch { }
                }
            }

            try
            {
                Extents3d ext = wallEnt.GeometricExtents;
                if (ext.MaxPoint.Z - ext.MinPoint.Z > 50.0)
                {
                    zMin = ext.MinPoint.Z;
                    zMax = ext.MaxPoint.Z;
                    return true;
                }
            }
            catch { }
            return false;
        }

        // =========================================================================
        // 2. NATIVE TDbColumn SECTION SIZING (ZERO HARDCODED RVAs!)
        // =========================================================================

        /// <summary>
        /// Read native column parameters (Width, Deep, RotationRad, Shape, LocX, LocY, LocZ).
        /// </summary>
        public static Dictionary<string, object> ReadColumnNativeInfo(Entity colEnt)
        {
            IntPtr pCol = colEnt.UnmanagedObject;
            IntPtr pData = IntPtr.Add(pCol, TianzhengNativeResolver.OffColumnData);

            var getLoc = Fn<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_ColData_GetLocation);
            var getParams = Fn<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_ColData_GetParameters);
            var getShape = Fn<Del_IntThis>(TianzhengNativeResolver.SYM_ColData_GetSectionShape);

            IntPtr bufLoc = AllocZeroed(32);
            IntPtr bufPar = AllocZeroed(32);
            try
            {
                getLoc(pData, bufLoc);
                getParams(pData, bufPar);
                double[] loc = ReadPoint3(bufLoc);
                double[] par = ReadPoint3(bufPar);
                int shape = getShape(pData);
                double height = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(pData, 0x18));
                return new Dictionary<string, object>
                {
                    { "shape", shape },
                    { "width", Math.Round(par[0], 3) },
                    { "deep", Math.Round(par[1], 3) },
                    { "rotation_deg", Math.Round(par[2] * 180.0 / Math.PI, 3) },
                    { "height", Math.Round(height, 3) },
                    { "elevation", Math.Round(loc[2], 3) },
                    { "center", new[] { Math.Round(loc[0], 2), Math.Round(loc[1], 2), Math.Round(loc[2], 2) } }
                };
            }
            finally
            {
                Marshal.FreeHGlobal(bufLoc);
                Marshal.FreeHGlobal(bufPar);
            }
        }

        /// <summary>
        /// Resize a TDbColumn's native cross-section outline (TColumnData::m_outline)
        /// cleanly and permanently (survives SaveAs + reopen!).
        /// Entity MUST already be opened OpenMode.ForWrite inside an active Transaction.
        /// </summary>
        public static Dictionary<string, object> ResizeColumnNative(
            Entity colEnt,
            double? width,
            double? depth,
            double? diameter,
            double? height,
            double? elevation,
            double? rotationRadOverride = null)
        {
            if (colEnt == null) throw new ArgumentNullException("colEnt");
            IntPtr pCol = colEnt.UnmanagedObject;
            if (pCol == IntPtr.Zero) throw new InvalidOperationException("Column UnmanagedObject is null.");
            IntPtr pData = IntPtr.Add(pCol, TianzhengNativeResolver.OffColumnData);

            var getLoc = Fn<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_ColData_GetLocation);
            var setLoc = Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_ColData_SetLocation);
            var getRot = Fn<Del_DoubleThis>(TianzhengNativeResolver.SYM_ColData_GetRotation);
            var getParams = Fn<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_ColData_GetParameters);
            var setShape = Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_ColData_SetSectionShape);
            var setOutline = Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_ColData_SetOutlinePoly);
            var setHeight = Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ColData_SetHeight);
            var setElev = Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ColData_SetElevation);
            // SetSecParaB / SetSecParaH exist in T30 (sys24x64) but are absent in real T20 V10 (sys23x64).
            // Use TryResolve so column resizing works cleanly on BOTH T20 V10 and T30!
            Del_VoidThisDouble setSecB = null;
            Del_VoidThisDouble setSecH = null;
            TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Col_SetSecParaB, out setSecB);
            TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Col_SetSecParaH, out setSecH);
            Del_VoidThis updateWalls = null;
            TianzhengNativeResolver.TryResolve<Del_VoidThis>(TianzhengNativeResolver.SYM_Col_UpdateAssocWallGraphics, out updateWalls);

            IntPtr bufLoc = AllocZeroed(32);
            IntPtr bufPar = AllocZeroed(32);
            try
            {
                getLoc(pData, bufLoc);
                double[] loc = ReadPoint3(bufLoc);
                double rot = rotationRadOverride.HasValue ? rotationRadOverride.Value : getRot(pData);
                if (double.IsNaN(rot) || double.IsInfinity(rot)) rot = 0.0;

                double targetZ = elevation.HasValue ? elevation.Value : loc[2];

                bool wantCircle = diameter.HasValue && diameter.Value > 1.0 && !width.HasValue && !depth.HasValue;
                bool wantRect = width.HasValue || depth.HasValue;

                // CRITICAL: On a brand-new RXClass.Create("TDbColumn"), SectionShape==0 with an empty
                // m_outlinePoly; calling TColumnData::GetParameters() dereferences m_outlinePoly[0] (NULL)!
                // Only query existing parameters when resizing an existing column with partial dimensions.
                double[] curPar = new double[] { 400.0, 400.0, 0.0 };
                bool needExistingParams =
                    (!wantCircle && !wantRect) ||
                    (wantRect && (!(width.HasValue && width.Value > 1.0) || !(depth.HasValue && depth.Value > 1.0)));
                if (needExistingParams)
                {
                    getParams(pData, bufPar);
                    curPar = ReadPoint3(bufPar);
                }

                if (wantCircle)
                {
                    double dia = diameter.Value;
                    double rad = dia * 0.5;
                    IntPtr poly = AllocZeroed(512);
                    IntPtr circle = AllocZeroed(256);
                    IntPtr seg = AllocZeroed(256);
                    IntPtr centerBuf = AllocZeroed(32);
                    bool polyInit = false, circInit = false, segInit = false;
                    try
                    {
                        WritePoint3(centerBuf, loc[0], loc[1], targetZ);
                        Fn<Del_Ctor0>(TianzhengNativeResolver.SYM_Poly2D_Ctor)(poly); polyInit = true;
                        Fn<Del_CircleCtor>(TianzhengNativeResolver.SYM_Circle_Ctor)(circle, centerBuf, rad); circInit = true;
                        Fn<Del_CtorInt>(TianzhengNativeResolver.SYM_CurveSeg_Ctor)(seg, 1); segInit = true;
                        Fn<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_CurveSeg_AssignCircle)(seg, circle);
                        Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_CurveSeg_AsPoly2D)(seg, poly);

                        // SetSecParaB/H calls assertWriteEnabled(true, true) when exported (T30)
                        if (setSecB != null) setSecB(pCol, dia);
                        if (setSecH != null) setSecH(pCol, dia);
                        setShape(pData, 2); // Circular
                        setOutline(pData, poly);
                        WritePoint3(bufLoc, loc[0], loc[1], targetZ);
                        setLoc(pData, bufLoc);
                    }
                    finally
                    {
                        if (segInit) { try { Fn<Del_VoidThis>(TianzhengNativeResolver.SYM_CurveSeg_Dtor)(seg); } catch { } }
                        if (circInit) { try { Fn<Del_VoidThis>(TianzhengNativeResolver.SYM_Circle_Dtor)(circle); } catch { } }
                        if (polyInit) DestroyPoly2D(poly); else Marshal.FreeHGlobal(poly);
                        Marshal.FreeHGlobal(seg);
                        Marshal.FreeHGlobal(circle);
                        Marshal.FreeHGlobal(centerBuf);
                    }
                }
                else if (wantRect)
                {
                    double w = width.HasValue && width.Value > 1.0
                        ? width.Value
                        : (curPar[0] > 1.0 ? curPar[0] : (depth ?? 400.0));
                    double d = depth.HasValue && depth.Value > 1.0
                        ? depth.Value
                        : (curPar[1] > 1.0 ? curPar[1] : w);

                    double hw = w * 0.5;
                    double hd = d * 0.5;
                    double cos = Math.Cos(rot);
                    double sin = Math.Sin(rot);
                    double cx = loc[0], cy = loc[1];

                    var corners = new List<Point2d>(4)
                    {
                        new Point2d(cx + (-hw * cos - (-hd) * sin), cy + (-hw * sin + (-hd) * cos)),
                        new Point2d(cx + ( hw * cos - (-hd) * sin), cy + ( hw * sin + (-hd) * cos)),
                        new Point2d(cx + ( hw * cos - ( hd) * sin), cy + ( hw * sin + ( hd) * cos)),
                        new Point2d(cx + (-hw * cos - ( hd) * sin), cy + (-hw * sin + ( hd) * cos))
                    };

                    IntPtr poly = CreateClosedPoly2D(corners, targetZ);
                    try
                    {
                        if (setSecB != null) setSecB(pCol, w);
                        if (setSecH != null) setSecH(pCol, d);
                        setShape(pData, 1); // Rectangular
                        setOutline(pData, poly);
                        WritePoint3(bufLoc, cx, cy, targetZ);
                        setLoc(pData, bufLoc);
                    }
                    finally
                    {
                        DestroyPoly2D(poly);
                    }
                }

                if (height.HasValue && height.Value > 0)
                {
                    if (!wantRect && !wantCircle && setSecB != null)
                        setSecB(pCol, curPar[0] > 1.0 ? curPar[0] : 400.0);
                    setHeight(pData, height.Value);
                }

                if (elevation.HasValue)
                {
                    if (!wantRect && !wantCircle && !height.HasValue && setSecB != null)
                        setSecB(pCol, curPar[0] > 1.0 ? curPar[0] : 400.0);
                    setElev(pData, elevation.Value);
                    IntPtr pOutline = IntPtr.Add(pData, 0x28);
                    Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_PointList_SetElevation)(pOutline, elevation.Value);
                }

                try { colEnt.RecordGraphicsModified(true); } catch { }
                if (updateWalls != null) { try { updateWalls(pCol); } catch { } }

                return ReadColumnNativeInfo(colEnt);
            }
            finally
            {
                Marshal.FreeHGlobal(bufLoc);
                Marshal.FreeHGlobal(bufPar);
            }
        }

        // =========================================================================
        // MCP TOOL: set_column_section (works on active doc OR Side-DB session!)
        // =========================================================================
        public static Dictionary<string, object> SetColumnSection(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            var handles = JsonHelper.GetList(args, "handles");
            var updates = JsonHelper.GetList(args, "updates");

            double? globalW = args.ContainsKey("width") ? (double?)JsonHelper.GetDouble(args, "width", 0) : null;
            double? globalD = args.ContainsKey("depth") ? (double?)JsonHelper.GetDouble(args, "depth", 0) :
                              (args.ContainsKey("deep") ? (double?)JsonHelper.GetDouble(args, "deep", 0) : null);
            double? globalDia = args.ContainsKey("diameter") ? (double?)JsonHelper.GetDouble(args, "diameter", 0) : null;
            double? globalH = args.ContainsKey("height") ? (double?)JsonHelper.GetDouble(args, "height", 0) : null;
            double? globalElev = args.ContainsKey("elevation") ? (double?)JsonHelper.GetDouble(args, "elevation", 0) : null;

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Document doc = null;
                DocumentLock docLock = null;
                Database db;

                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    db = SideDbEngine.GetSessionDatabase(sessionId);
                    HostApplicationServices.WorkingDatabase = db;
                }
                else
                {
                    doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc == null) throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                int updatedCount = 0;
                var results = new List<Dictionary<string, object>>();
                var errors = new List<string>();

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        if (updates.Count > 0)
                        {
                            foreach (object item in updates)
                            {
                                var u = item as Dictionary<string, object>;
                                if (u == null) continue;
                                string h = JsonHelper.GetString(u, "handle", "");
                                if (string.IsNullOrWhiteSpace(h)) continue;
                                try
                                {
                                    long hv = Convert.ToInt64(h.Trim(), 16);
                                    ObjectId id;
                                    if (!db.TryGetObjectId(new Handle(hv), out id) || id.IsErased)
                                    {
                                        errors.Add("Handle not found: " + h);
                                        continue;
                                    }
                                    Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                                    if (ent == null || ent.GetRXClass().Name.IndexOf("TDbColumn", StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        errors.Add("Not a TDbColumn: " + h);
                                        continue;
                                    }
                                    double? w = u.ContainsKey("width") ? (double?)JsonHelper.GetDouble(u, "width", 0) : globalW;
                                    double? d = u.ContainsKey("depth") ? (double?)JsonHelper.GetDouble(u, "depth", 0) :
                                                (u.ContainsKey("deep") ? (double?)JsonHelper.GetDouble(u, "deep", 0) : globalD);
                                    double? dia = u.ContainsKey("diameter") ? (double?)JsonHelper.GetDouble(u, "diameter", 0) : globalDia;
                                    double? ht = u.ContainsKey("height") ? (double?)JsonHelper.GetDouble(u, "height", 0) : globalH;
                                    double? el = u.ContainsKey("elevation") ? (double?)JsonHelper.GetDouble(u, "elevation", 0) : globalElev;

                                    var info = ResizeColumnNative(ent, w, d, dia, ht, el);
                                    info["handle"] = ent.Handle.ToString();
                                    results.Add(info);
                                    updatedCount++;
                                }
                                catch (System.Exception ex)
                                {
                                    errors.Add(h + ": " + ex.Message);
                                }
                            }
                        }
                        else
                        {
                            var targets = new List<ObjectId>();
                            if (handles.Count > 0)
                            {
                                foreach (object hObj in handles)
                                {
                                    string h = Convert.ToString(hObj);
                                    long hv = Convert.ToInt64(h.Trim(), 16);
                                    ObjectId id;
                                    if (db.TryGetObjectId(new Handle(hv), out id) && !id.IsErased)
                                        targets.Add(id);
                                    else
                                        errors.Add("Handle not found: " + h);
                                }
                            }
                            else
                            {
                                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                foreach (ObjectId id in ms)
                                {
                                    if (id.IsErased) continue;
                                    Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                    if (e != null && e.GetRXClass().Name.IndexOf("TDbColumn", StringComparison.OrdinalIgnoreCase) >= 0)
                                        targets.Add(id);
                                }
                            }

                            foreach (ObjectId id in targets)
                            {
                                try
                                {
                                    Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                                    if (ent == null) continue;
                                    var info = ResizeColumnNative(ent, globalW, globalD, globalDia, globalH, globalElev);
                                    info["handle"] = ent.Handle.ToString();
                                    results.Add(info);
                                    updatedCount++;
                                }
                                catch (System.Exception ex)
                                {
                                    errors.Add(id.Handle + ": " + ex.Message);
                                }
                            }
                        }

                        tr.Commit();
                    }

                    if (doc != null)
                    {
                        try { doc.Editor.Regen(); } catch { }
                    }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", updatedCount > 0 && errors.Count == 0 },
                    { "updated", updatedCount },
                    { "columns", results },
                    { "errors", errors }
                };
            }, 30000);
        }

        // =========================================================================
        // 3. NATIVE TDbSlab & TDbSlopeRoof CREATION (ZERO COMMANDS, ZERO RVAs!)
        // =========================================================================
        private static ObjectId EnsureLayerId(Database db, Transaction tr, string layerName, short colorIndex)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return ObjectId.Null;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(layerName)) return lt[layerName];
            lt.UpgradeOpen();
            var ltr = new LayerTableRecord { Name = layerName };
            if (colorIndex > 0 && colorIndex <= 255)
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ObjectId id = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return id;
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            EnsureLayerId(db, tr, layerName, colorIndex);
        }

        private static ObjectId EnsureFangSongTextStyle(Database db, Transaction tr)
        {
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tst.Has("GB_FS")) return tst["GB_FS"];
            try
            {
                tst.UpgradeOpen();
                var rec = new TextStyleTableRecord
                {
                    Name = "GB_FS",
                    XScale = 0.78,
                    Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("FangSong", false, false, 134, 49)
                };
                ObjectId id = tst.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
                return id;
            }
            catch
            {
                return tst.Has("Standard") ? tst["Standard"] : db.Textstyle;
            }
        }

        private static ObjectId EnsureArchDimStyle(Database db, Transaction tr, double scale)
        {
            string styleName = "TZAI_ARCH_DIM";
            DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            if (dst.Has(styleName)) return dst[styleName];

            ObjectId txtStyleId = EnsureFangSongTextStyle(db, tr);
            dst.UpgradeOpen();
            var dsr = new DimStyleTableRecord
            {
                Name = styleName,
                Dimtxsty = txtStyleId,
                Dimtxt = 3.0,
                Dimtsz = 1.5,
                Dimasz = 2.0,
                Dimtad = 1,
                Dimdec = 0,
                Dimscale = scale > 0.01 ? scale : 100.0,
                Dimexo = 1.5,
                Dimexe = 2.0,
                Dimtih = false,
                Dimtoh = false,
                Dimclrd = Color.FromColorIndex(ColorMethod.ByLayer, 256),
                Dimclre = Color.FromColorIndex(ColorMethod.ByLayer, 256),
                Dimclrt = Color.FromColorIndex(ColorMethod.ByLayer, 256)
            };
            ObjectId id = dst.Add(dsr);
            tr.AddNewlyCreatedDBObject(dsr, true);
            return id;
        }

        private static List<Point2d> ParsePoint2List(System.Collections.IList rawPts)
        {
            var pts = new List<Point2d>();
            if (rawPts == null) return pts;
            foreach (object item in rawPts)
            {
                var p = item as Dictionary<string, object>;
                if (p != null)
                {
                    pts.Add(new Point2d(JsonHelper.GetDouble(p, "x", 0), JsonHelper.GetDouble(p, "y", 0)));
                    continue;
                }
                var arr = item as System.Collections.IList;
                if (arr != null && arr.Count >= 2)
                {
                    pts.Add(new Point2d(Convert.ToDouble(arr[0]), Convert.ToDouble(arr[1])));
                }
            }
            if (pts.Count > 3 && pts[0].GetDistanceTo(pts[pts.Count - 1]) < 1e-3)
                pts.RemoveAt(pts.Count - 1);
            return pts;
        }

        /// <summary>
        /// Create a real native TDbSlab or TDbSlopeRoof inside either an active document
        /// (session_id empty) or an off-screen Side-DB session (session_id set).
        /// </summary>
        public static Dictionary<string, object> CreateSlabOrRoof(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            string kind = JsonHelper.GetString(args, "kind", "slab").Trim().ToLowerInvariant();
            var rawPts = JsonHelper.GetList(args, "points");
            var rawHoles = JsonHelper.GetList(args, "holes");
            double elevation = JsonHelper.GetDouble(args, "elevation", 0.0);
            double thickness = JsonHelper.GetDouble(args, "thickness", 120.0);
            double slopeAngleDeg = JsonHelper.GetDouble(args, "slope_angle", 30.0);
            double eaves = JsonHelper.GetDouble(args, "eaves", 0.0);
            string layer = JsonHelper.GetString(args, "layer", (kind == "roof" || kind == "sloperoof") ? "ROOF" : "SLAB");
            short colorIdx = (short)JsonHelper.GetInt(args, "color", (kind == "roof" || kind == "sloperoof") ? 1 : 8);

            List<Point2d> outlinePts = ParsePoint2List(rawPts);
            if (outlinePts.Count < 3)
                throw new ArgumentException("points requires at least 3 {x,y} or [x,y] vertices.");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Document doc = null;
                DocumentLock docLock = null;
                Database db;

                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    db = SideDbEngine.GetSessionDatabase(sessionId);
                    HostApplicationServices.WorkingDatabase = db;
                }
                else
                {
                    doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc == null) throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                string createdHandle = "";
                string createdClass = "";
                int holesAdded = 0;
                Dictionary<string, object> bbox = null;
                var notes = new List<string>();

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        EnsureLayer(db, tr, layer, colorIdx);

                        IntPtr outlinePoly = CreateClosedPoly2D(outlinePts, elevation);
                        try
                        {
                            if (kind == "roof" || kind == "sloperoof")
                            {
                                Entity ent = TianzhengNativeResolver.CreateNativeEntity("TDbSlopeRoof");
                                ent.SetDatabaseDefaults(db);
                                ent.Layer = layer;
                                ms.AppendEntity(ent);
                                tr.AddNewlyCreatedDBObject(ent, true);

                                IntPtr pRoof = ent.UnmanagedObject;
                                IntPtr pSlopeData = IntPtr.Add(pRoof, TianzhengNativeResolver.OffSlopeRoofData);
                                double slopeRad = slopeAngleDeg * Math.PI / 180.0;
                                Fn<Del_InitEqualSlope>(TianzhengNativeResolver.SYM_SlopeRoof_InitEqualSlope)(pSlopeData, outlinePoly, slopeRad);
                                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_SlopeRoof_SetElevation)(pSlopeData, elevation);

                                if (eaves > 0)
                                {
                                    try
                                    {
                                        object comObj = ent.AcadObject;
                                        if (comObj != null)
                                        {
                                            comObj.GetType().InvokeMember(
                                                "EavesLen",
                                                BindingFlags.SetProperty,
                                                null,
                                                comObj,
                                                new object[] { eaves });
                                        }
                                    }
                                    catch (System.Exception cex) { notes.Add("EavesLen: " + cex.Message); }
                                }

                                try { ent.RecordGraphicsModified(true); } catch { }
                                createdHandle = ent.Handle.ToString();
                                createdClass = ent.GetRXClass().Name;
                                bbox = TryBBox(ent);
                            }
                            else
                            {
                                Entity ent = TianzhengNativeResolver.CreateNativeEntity("TDbSlab");
                                ent.SetDatabaseDefaults(db);
                                ent.Layer = layer;
                                ms.AppendEntity(ent);
                                tr.AddNewlyCreatedDBObject(ent, true);

                                IntPtr pSlab = ent.UnmanagedObject;
                                Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Slab_SetOutline)(pSlab, outlinePoly);
                                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Slab_SetThickness)(pSlab, thickness);
                                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Slab_SetElevation)(pSlab, elevation);

                                if (rawHoles.Count > 0)
                                {
                                    var fnAddHole = Fn<Del_IntThisPtr>(TianzhengNativeResolver.SYM_Slab_AddHole);
                                    foreach (object holeObj in rawHoles)
                                    {
                                        var holeList = holeObj as System.Collections.IList;
                                        if (holeList == null) continue;
                                        var hPts = ParsePoint2List(holeList);
                                        if (hPts.Count < 3) continue;
                                        IntPtr hPoly = CreateClosedPoly2D(hPts, elevation);
                                        try
                                        {
                                            fnAddHole(pSlab, hPoly);
                                            holesAdded++;
                                        }
                                        finally
                                        {
                                            DestroyPoly2D(hPoly);
                                        }
                                    }
                                }

                                try { ent.RecordGraphicsModified(true); } catch { }
                                createdHandle = ent.Handle.ToString();
                                createdClass = ent.GetRXClass().Name;
                                bbox = TryBBox(ent);
                            }
                        }
                        finally
                        {
                            DestroyPoly2D(outlinePoly);
                        }

                        tr.Commit();
                    }

                    if (doc != null)
                    {
                        try { doc.Editor.Regen(); } catch { }
                    }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                var rec = new Dictionary<string, object>
                {
                    { "handle", createdHandle },
                    { "class", createdClass },
                    { "layer", layer },
                    { "elevation", elevation },
                    { "bbox", bbox }
                };
                if (kind == "roof" || kind == "sloperoof")
                    rec["slope_angle"] = slopeAngleDeg;
                else
                {
                    rec["thickness"] = thickness;
                    rec["holes"] = holesAdded;
                }

                return new Dictionary<string, object>
                {
                    { "ok", !string.IsNullOrEmpty(createdHandle) },
                    { "kind", kind },
                    { "method", "native_rxclass_zero_rva" },
                    { "created", new object[] { rec } },
                    { "notes", notes }
                };
            }, 30000);
        }

        private static Dictionary<string, object> TryBBox(Entity ent)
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
            catch { return null; }
        }

        // =========================================================================
        // 4. NATIVE TDbOpening CONFIGURATION (Window / Door / WallHole / SubKind / Quadrant)
        //    TOpeningData::OpeningKind:
        //      0=门(door), 1=窗(window), 2=墙洞(hole), 3=弧窗, 4=凸窗, 5=带型窗, 6=门连窗, 7=子母门
        // =========================================================================
        public static int? ParseOpeningKind(object val)
        {
            if (val == null) return null;
            if (val is int || val is long || val is short || val is double)
                return Convert.ToInt32(val);
            string s = Convert.ToString(val).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return null;
            int iv;
            if (int.TryParse(s, out iv)) return iv;
            switch (s)
            {
                case "door":
                case "门":
                case "普通门":
                case "door_single":
                case "single_door":
                case "door_double":
                case "double_door":
                case "双扇门":
                case "door_sliding":
                case "sliding_door":
                case "推拉门":
                case "door_garage":
                case "garage_door":
                case "车库门":
                case "卷帘门":
                    return 0;
                case "window":
                case "win":
                case "窗":
                case "普通窗":
                case "推拉窗":
                case "平开窗":
                    return 1;
                case "hole":
                case "wallhole":
                case "arch":
                case "opening":
                case "墙洞":
                case "洞":
                case "洞口":
                    return 2;
                case "arc_window":
                case "弧窗":
                    return 3;
                case "bay_window":
                case "凸窗":
                case "飘窗":
                    return 4;
                case "band_window":
                case "带型窗":
                    return 5;
                case "door_win":
                case "门连窗":
                    return 6;
                case "two_door":
                case "子母门":
                    return 7;
                case "group":
                case "组合门窗":
                    return 8;
                default:
                    return null;
            }
        }

        /// <summary>Infer a Tianzheng SubKind label from semantic kind (window, door_double, door_sliding, door_garage, etc.).</summary>
        public static string InferDefaultSubKind(object rawKind)
        {
            if (rawKind == null) return null;
            string s = Convert.ToString(rawKind).Trim().ToLowerInvariant();
            switch (s)
            {
                case "door":
                case "门":
                case "普通门":
                case "door_single":
                case "single_door":
                    return "普通门";
                case "door_double":
                case "double_door":
                case "双扇门":
                    return "双扇平开门";
                case "door_sliding":
                case "sliding_door":
                case "推拉门":
                    return "推拉门";
                case "door_garage":
                case "garage_door":
                case "车库门":
                case "卷帘门":
                    return "卷帘门";
                case "two_door":
                case "子母门":
                    return "子母门";
                case "window":
                case "win":
                case "窗":
                case "普通窗":
                case "推拉窗":
                case "平开窗":
                    return "普通窗";
                case "bay_window":
                case "凸窗":
                case "飘窗":
                    return "凸窗";
                case "hole":
                case "wallhole":
                case "arch":
                case "opening":
                case "墙洞":
                case "洞":
                case "洞口":
                    return "墙洞";
                default:
                    return null;
            }
        }

        /// <summary>Map semantic opening kind to a native 2D+3D style profile key.</summary>
        public static string InferOpeningStyleProfile(object rawKind)
        {
            if (rawKind == null) return null;
            string s = Convert.ToString(rawKind).Trim().ToLowerInvariant();
            switch (s)
            {
                case "window":
                case "win":
                case "窗":
                case "普通窗":
                case "推拉窗":
                case "平开窗":
                case "bay_window":
                case "凸窗":
                case "飘窗":
                case "band_window":
                case "带型窗":
                case "1":
                    return "window";
                case "door_double":
                case "double_door":
                case "双扇门":
                case "two_door":
                case "子母门":
                    return "door_double";
                case "door_sliding":
                case "sliding_door":
                case "推拉门":
                    return "door_sliding";
                case "door_garage":
                case "garage_door":
                case "车库门":
                case "卷帘门":
                    return "door_garage";
                case "hole":
                case "wallhole":
                case "arch":
                case "opening":
                case "墙洞":
                case "洞":
                case "洞口":
                case "2":
                    return "hole";
                default:
                    return "door_single";
            }
        }

        // ---- Helper: emit a 6-face 3DFACE box inside a BlockTableRecord ----
        private static void AppendBoxFaces(
            BlockTableRecord btr,
            Transaction tr,
            string layer,
            double x0, double y0, double z0,
            double x1, double y1, double z1)
        {
            var p000 = new Point3d(x0, y0, z0);
            var p100 = new Point3d(x1, y0, z0);
            var p110 = new Point3d(x1, y1, z0);
            var p010 = new Point3d(x0, y1, z0);
            var p001 = new Point3d(x0, y0, z1);
            var p101 = new Point3d(x1, y0, z1);
            var p111 = new Point3d(x1, y1, z1);
            var p011 = new Point3d(x0, y1, z1);

            var faces = new[]
            {
                new Face(p000, p100, p101, p001, true, true, true, true), // front (-Y)
                new Face(p010, p011, p111, p110, true, true, true, true), // back (+Y)
                new Face(p000, p001, p011, p010, true, true, true, true), // left (-X)
                new Face(p100, p110, p111, p101, true, true, true, true), // right (+X)
                new Face(p001, p101, p111, p011, true, true, true, true), // top (+Z)
                new Face(p000, p010, p110, p100, true, true, true, true), // bottom (-Z)
            };
            foreach (Face f in faces)
            {
                f.Layer = layer;
                btr.AppendEntity(f);
                tr.AddNewlyCreatedDBObject(f, true);
            }
        }

        private static void AppendLine2d(BlockTableRecord btr, Transaction tr, double x1, double y1, double x2, double y2)
        {
            var ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            ln.Layer = "0";
            btr.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
        }

        private static void AppendArc2d(BlockTableRecord btr, Transaction tr, double cx, double cy, double r, double startDeg, double endDeg)
        {
            var arc = new Arc(new Point3d(cx, cy, 0), r, startDeg * Math.PI / 180.0, endDeg * Math.PI / 180.0);
            arc.Layer = "0";
            btr.AppendEntity(arc);
            tr.AddNewlyCreatedDBObject(arc, true);
        }

        /// <summary>
        /// Ensure native Tianzheng-convention 2D (unit X=[-0.5,0.5]) and 3D (X=[-450,450], Y=[-80,80], Z=[0,2100])
        /// style BlockTableRecords exist in the target Database for window, double door, sliding door, or garage door.
        /// Eliminates empty 3D wall holes when cloning from a single door prototype!
        /// </summary>
        public static bool EnsureNativeOpeningStyleBlocks(
            Database db,
            Transaction tr,
            string styleProfile,
            out ObjectId style2dId,
            out ObjectId style3dId)
        {
            style2dId = ObjectId.Null;
            style3dId = ObjectId.Null;
            if (string.IsNullOrWhiteSpace(styleProfile) || styleProfile == "hole")
                return false;

            string key = styleProfile.ToUpperInvariant();
            string name2d = "$TZAI_2D$" + key;
            string name3d = "$TZAI_3D$" + key;

            EnsureLayer(db, tr, "3T_BAR", 7);     // White/Gray frames & mullions
            EnsureLayer(db, tr, "3T_GLASS", 4);   // Cyan recessed glass
            EnsureLayer(db, tr, "3T_DOOR", 34);   // Architectural wood/panel door leaves

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);

            // ---- 2D Style Block ----
            if (bt.Has(name2d))
            {
                style2dId = bt[name2d];
            }
            else
            {
                bt.UpgradeOpen();
                var btr2 = new BlockTableRecord { Name = name2d, Origin = Point3d.Origin };
                style2dId = bt.Add(btr2);
                tr.AddNewlyCreatedDBObject(btr2, true);

                if (styleProfile == "door_single")
                {
                    // Classic architectural single-leaf swing door (left hinge at -0.5, 90-deg swing arc to +0.5)
                    AppendLine2d(btr2, tr, -0.50, 0.0, -0.45, 0.0);
                    AppendLine2d(btr2, tr, -0.45, 0.0, -0.45, 0.96);
                    AppendLine2d(btr2, tr, -0.45, 0.96, -0.50, 0.96);
                    AppendLine2d(btr2, tr, -0.50, 0.96, -0.50, 0.0);
                    AppendArc2d(btr2, tr, -0.475, 0.0, 0.96, 0.0, 88.5);
                }
                else if (styleProfile == "window")
                {
                    // Classic GB/T 4-line window sash: for Kind=1 Tianzheng scales X by Width and Y by WallThickness,
                    // so Y=+-0.50 sits flush with both wall faces and Y=+-0.14 draws crisp inner double-glass lines.
                    AppendLine2d(btr2, tr, -0.5, -0.50, 0.5, -0.50);
                    AppendLine2d(btr2, tr, -0.5,  0.50, 0.5,  0.50);
                    AppendLine2d(btr2, tr, -0.5, -0.14, 0.5, -0.14);
                    AppendLine2d(btr2, tr, -0.5,  0.14, 0.5,  0.14);
                    AppendLine2d(btr2, tr, -0.5, -0.50, -0.5, 0.50);
                    AppendLine2d(btr2, tr,  0.5, -0.50,  0.5, 0.50);
                }
                else if (styleProfile == "door_double")
                {
                    // Symmetric double-leaf door (left hinge at -0.5, right hinge at +0.5, 90-deg arcs meeting at 0)
                    AppendLine2d(btr2, tr, -0.50, 0.0, -0.46, 0.0);
                    AppendLine2d(btr2, tr, -0.46, 0.0, -0.46, 0.48);
                    AppendLine2d(btr2, tr, -0.46, 0.48, -0.50, 0.48);
                    AppendLine2d(btr2, tr, -0.50, 0.48, -0.50, 0.0);
                    AppendArc2d(btr2, tr, -0.48, 0.0, 0.48, 0.0, 88.0);

                    AppendLine2d(btr2, tr,  0.46, 0.0,  0.50, 0.0);
                    AppendLine2d(btr2, tr,  0.50, 0.0,  0.50, 0.48);
                    AppendLine2d(btr2, tr,  0.50, 0.48,  0.46, 0.48);
                    AppendLine2d(btr2, tr,  0.46, 0.48,  0.46, 0.0);
                    AppendArc2d(btr2, tr,  0.48, 0.0, 0.48, 92.0, 180.0);
                }
                else if (styleProfile == "door_sliding")
                {
                    // Double-track sliding glass door (two overlapping offset leaves)
                    AppendLine2d(btr2, tr, -0.50, -0.05,  0.50, -0.05);
                    AppendLine2d(btr2, tr, -0.50,  0.05,  0.50,  0.05);
                    AppendLine2d(btr2, tr, -0.50,  0.005, 0.03,  0.005);
                    AppendLine2d(btr2, tr, -0.50,  0.030, 0.03,  0.030);
                    AppendLine2d(btr2, tr,  0.03,  0.005, 0.03,  0.030);
                    AppendLine2d(btr2, tr, -0.03, -0.030, 0.50, -0.030);
                    AppendLine2d(btr2, tr, -0.03, -0.005, 0.50, -0.005);
                    AppendLine2d(btr2, tr, -0.03, -0.030, -0.03, -0.005);
                }
                else if (styleProfile == "door_garage")
                {
                    // Wide sectional / roll-up garage door (jambs + triple shutter lines)
                    AppendLine2d(btr2, tr, -0.50, -0.035, 0.50, -0.035);
                    AppendLine2d(btr2, tr, -0.50,  0.000, 0.50,  0.000);
                    AppendLine2d(btr2, tr, -0.50,  0.035, 0.50,  0.035);
                    AppendLine2d(btr2, tr, -0.50, -0.035, -0.50, 0.035);
                    AppendLine2d(btr2, tr,  0.50, -0.035,  0.50, 0.035);
                }
            }

            // ---- 3D Style Block (exact Tianzheng unit extents: X=[-450,450], Y=[-80,80], Z=[0,2100]) ----
            if (bt.Has(name3d))
            {
                style3dId = bt[name3d];
            }
            else
            {
                if (!bt.IsWriteEnabled) bt.UpgradeOpen();
                var btr3 = new BlockTableRecord { Name = name3d, Origin = Point3d.Origin };
                style3dId = bt.Add(btr3);
                tr.AddNewlyCreatedDBObject(btr3, true);

                if (styleProfile == "door_single")
                {
                    // 3-sided outer door frame + single solid wood door leaf + dual lever handles
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -80,    0, -405, 80, 2100); // left jamb
                    AppendBoxFaces(btr3, tr, "3T_BAR",  405, -80,    0,  450, 80, 2100); // right jamb
                    AppendBoxFaces(btr3, tr, "3T_BAR", -405, -80, 2050,  405, 80, 2100); // head
                    AppendBoxFaces(btr3, tr, "3T_DOOR", -405, -22, 5, 405, 22, 2045);    // wood door leaf
                    AppendBoxFaces(btr3, tr, "3T_BAR",  300, -48, 970, 365, 48, 1050);   // lever handle
                }
                else if (styleProfile == "window")
                {
                    // 4-sided outer frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -70,    0,  450, 70,   60); // bottom sill frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -70, 2040,  450, 70, 2100); // top head frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -70,   60, -400, 70, 2040); // left jamb
                    AppendBoxFaces(btr3, tr, "3T_BAR",  400, -70,   60,  450, 70, 2040); // right jamb
                    // Center vertical mullion + upper transom bar
                    AppendBoxFaces(btr3, tr, "3T_BAR",  -20, -45,   60,   20, 45, 2040);
                    AppendBoxFaces(btr3, tr, "3T_BAR", -400, -45, 1520,  400, 45, 1560);
                    // Recessed blue/cyan double-pane glass
                    AppendBoxFaces(btr3, tr, "3T_GLASS", -400, -12,  60,  400, 12, 2040);
                }
                else if (styleProfile == "door_double")
                {
                    // 3-sided outer door frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -80,    0, -405, 80, 2100); // left jamb
                    AppendBoxFaces(btr3, tr, "3T_BAR",  405, -80,    0,  450, 80, 2100); // right jamb
                    AppendBoxFaces(btr3, tr, "3T_BAR", -405, -80, 2050,  405, 80, 2100); // head
                    // Left & Right door leaves with center reveal
                    AppendBoxFaces(btr3, tr, "3T_DOOR", -405, -24, 5,   -5, 24, 2045);
                    AppendBoxFaces(btr3, tr, "3T_DOOR",    5, -24, 5,  405, 24, 2045);
                    // Dual lever handles on both sides
                    AppendBoxFaces(btr3, tr, "3T_BAR",  -55, -48, 960, -25, 48, 1080);
                    AppendBoxFaces(btr3, tr, "3T_BAR",   25, -48, 960,  55, 48, 1080);
                }
                else if (styleProfile == "door_sliding")
                {
                    // 4-sided aluminum frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -75,    0,  450, 75,   45);
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -75, 2050,  450, 75, 2100);
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -75,   45, -405, 75, 2050);
                    AppendBoxFaces(btr3, tr, "3T_BAR",  405, -75,   45,  450, 75, 2050);
                    // Left offset sliding sash (rails + glass)
                    AppendBoxFaces(btr3, tr, "3T_BAR",  -405,  10,   45,   25, 45,   95);
                    AppendBoxFaces(btr3, tr, "3T_BAR",  -405,  10, 2000,   25, 45, 2050);
                    AppendBoxFaces(btr3, tr, "3T_BAR",  -405,  10,   95, -365, 45, 2000);
                    AppendBoxFaces(btr3, tr, "3T_BAR",   -15,  10,   95,   25, 45, 2000);
                    AppendBoxFaces(btr3, tr, "3T_GLASS", -365, 20,   95,  -15, 35, 2000);
                    // Right offset sliding sash (rails + glass)
                    AppendBoxFaces(btr3, tr, "3T_BAR",   -25, -45,   45,  405,-10,   95);
                    AppendBoxFaces(btr3, tr, "3T_BAR",   -25, -45, 2000,  405,-10, 2050);
                    AppendBoxFaces(btr3, tr, "3T_BAR",   -25, -45,   95,   15,-10, 2000);
                    AppendBoxFaces(btr3, tr, "3T_BAR",   365, -45,   95,  405,-10, 2000);
                    AppendBoxFaces(btr3, tr, "3T_GLASS",  15, -35,   95,  365,-20, 2000);
                }
                else if (styleProfile == "door_garage")
                {
                    // Heavy 3-sided garage portal frame
                    AppendBoxFaces(btr3, tr, "3T_BAR", -450, -80,    0, -410, 80, 2100);
                    AppendBoxFaces(btr3, tr, "3T_BAR",  410, -80,    0,  450, 80, 2100);
                    AppendBoxFaces(btr3, tr, "3T_BAR", -410, -80, 2040,  410, 80, 2100);
                    // 6 horizontal sectional ribbed panels with horizontal joint grooves
                    int slats = 6;
                    double panelH = 2040.0 / slats;
                    for (int i = 0; i < slats; i++)
                    {
                        double z0 = i * panelH + 6.0;
                        double z1 = (i + 1) * panelH - 6.0;
                        AppendBoxFaces(btr3, tr, "3T_DOOR", -410, -28, z0, 410, 28, z1);
                        if (i > 0)
                            AppendBoxFaces(btr3, tr, "3T_BAR", -410, -16, i * panelH - 6.0, 410, 16, i * panelH + 6.0);
                    }
                }
            }

            return !style2dId.IsNull && !style3dId.IsNull;
        }

        public static void AssignOpeningStyleIds(Entity openingEnt, ObjectId style2dId, ObjectId style3dId)
        {
            if (openingEnt == null) return;
            IntPtr pEnt = openingEnt.UnmanagedObject;
            if (pEnt == IntPtr.Zero) return;
            if (!style2dId.IsNull)
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, TianzhengNativeResolver.OffOpeningStyle2d), style2dId.OldIdPtr);
            if (!style3dId.IsNull)
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, TianzhengNativeResolver.OffOpeningStyle3d), style3dId.OldIdPtr);
            try { openingEnt.RecordGraphicsModified(true); } catch { }
        }

        public static bool TryGetOpeningLocation(Entity openingEnt, out Point3d loc)
        {
            loc = Point3d.Origin;
            if (openingEnt == null) return false;
            IntPtr p = openingEnt.UnmanagedObject;
            if (p == IntPtr.Zero) return false;

            Del_PtrThisPtr fnGetLoc;
            if (TianzhengNativeResolver.TryResolve<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_OpeningData_GetLocation, out fnGetLoc))
            {
                IntPtr buf = AllocZeroed(32);
                try
                {
                    IntPtr pData = IntPtr.Add(p, TianzhengNativeResolver.OffOpeningData);
                    fnGetLoc(pData, buf);
                    double[] xyz = ReadPoint3(buf);
                    if (!double.IsNaN(xyz[0]) && !double.IsInfinity(xyz[0]))
                    {
                        loc = new Point3d(xyz[0], xyz[1], xyz[2]);
                        return true;
                    }
                }
                catch { }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return false;
        }

        public static double GetOpeningRotation(Entity openingEnt)
        {
            if (openingEnt == null) return 0.0;
            IntPtr p = openingEnt.UnmanagedObject;
            if (p == IntPtr.Zero) return 0.0;

            Del_DoubleThis fnGetRot;
            if (TianzhengNativeResolver.TryResolve<Del_DoubleThis>(TianzhengNativeResolver.SYM_OpeningData_GetRotation, out fnGetRot))
            {
                try
                {
                    IntPtr pData = IntPtr.Add(p, TianzhengNativeResolver.OffOpeningData);
                    double r = fnGetRot(pData);
                    return (double.IsNaN(r) || double.IsInfinity(r)) ? 0.0 : r;
                }
                catch { }
            }
            return 0.0;
        }

        public static void ConfigureOpeningNative(
            Entity openingEnt,
            int? openingKind,
            int? quadrant,
            bool clearStyle2d,
            bool clearStyle3d,
            string subKind = null)
        {
            if (openingEnt == null) throw new ArgumentNullException("openingEnt");
            IntPtr pEnt = openingEnt.UnmanagedObject;
            if (pEnt == IntPtr.Zero)
                throw new InvalidOperationException("TDbOpening UnmanagedObject is null");

            if (openingKind.HasValue)
            {
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Opening_SetKind)(pEnt, openingKind.Value);
            }
            if (!string.IsNullOrWhiteSpace(subKind))
            {
                Del_VoidThisWStr fnSetSub;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisWStr>(TianzhengNativeResolver.SYM_Opening_SetSubKind, out fnSetSub))
                {
                    try { fnSetSub(pEnt, subKind.Trim()); } catch { }
                }
            }
            if (quadrant.HasValue)
            {
                IntPtr pData = IntPtr.Add(pEnt, TianzhengNativeResolver.OffOpeningData);
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_OpeningData_SetQuadrant)(pData, (byte)(quadrant.Value & 3));
            }
            if (clearStyle2d)
            {
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, TianzhengNativeResolver.OffOpeningStyle2d), IntPtr.Zero);
            }
            if (clearStyle3d)
            {
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, TianzhengNativeResolver.OffOpeningStyle3d), IntPtr.Zero);
            }
            try { openingEnt.RecordGraphicsModified(true); } catch { }
        }

        // =========================================================================
        // 5. ZERO-PROTOTYPE DIRECT NATIVE FACTORIES (v0.9.0)
        //    TDbColumn, TDbOpening, TDbRectStair — 100% RXClass.Create(), ZERO unit_*.dwg!
        // =========================================================================

        public static Entity CreateColumnNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            double x,
            double y,
            double elevation,
            double rotationDeg,
            double? width,
            double? depth,
            double? diameter,
            double height,
            string label,
            string layer)
        {
            string lyr = string.IsNullOrWhiteSpace(layer) ? "COLU" : layer;
            EnsureLayerId(db, tr, lyr, 7);

            Entity colEnt = TianzhengNativeResolver.CreateNativeEntity("TDbColumn");
            bool appended = false;
            try
            {
                colEnt.SetDatabaseDefaults(db);
                colEnt.Layer = lyr;
                ms.AppendEntity(colEnt);
                tr.AddNewlyCreatedDBObject(colEnt, true);
                appended = true;

                IntPtr pCol = colEnt.UnmanagedObject;
                IntPtr pData = IntPtr.Add(pCol, TianzhengNativeResolver.OffColumnData);

                IntPtr bufLoc = AllocZeroed(32);
                try
                {
                    WritePoint3(bufLoc, x, y, elevation);
                    Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_ColData_SetLocation)(pData, bufLoc);
                }
                finally { Marshal.FreeHGlobal(bufLoc); }

                double? w = width;
                double? d = depth;
                if (!diameter.HasValue || diameter.Value <= 1.0)
                {
                    double cw = (w.HasValue && w.Value > 1.0) ? w.Value : ((d.HasValue && d.Value > 1.0) ? d.Value : 400.0);
                    double cd = (d.HasValue && d.Value > 1.0) ? d.Value : cw;
                    w = cw;
                    d = cd;
                    diameter = null;
                }
                else
                {
                    w = null;
                    d = null;
                }

                double rotRad = rotationDeg * Math.PI / 180.0;
                ResizeColumnNative(colEnt, w, d, diameter, height > 0 ? (double?)height : 3600.0, elevation, rotRad);

                if (!string.IsNullOrWhiteSpace(label))
                {
                    Del_VoidThisWStr fnSetLbl;
                    if (TianzhengNativeResolver.TryResolve<Del_VoidThisWStr>(TianzhengNativeResolver.SYM_Col_SetLabel, out fnSetLbl))
                    {
                        try { fnSetLbl(pCol, label.Trim()); } catch { }
                    }
                }

                try { colEnt.RecordGraphicsModified(true); } catch { }
                return colEnt;
            }
            catch
            {
                if (!appended && colEnt != null && !colEnt.IsDisposed) { try { colEnt.Dispose(); } catch { } }
                throw;
            }
        }

        public static void ResetOpeningLabelPosNative(Entity openingEnt)
        {
            if (openingEnt == null) return;
            IntPtr pOp = openingEnt.UnmanagedObject;
            if (pOp == IntPtr.Zero) return;
            Del_PtrThisPtr fnGetDef;
            Del_VoidThisPtr fnSetPos;
            if (!TianzhengNativeResolver.TryResolve<Del_PtrThisPtr>(TianzhengNativeResolver.SYM_Opening_GetDefaultLabPos, out fnGetDef))
                return;
            if (!TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_OpeningData_SetLabelPos, out fnSetPos))
                return;

            IntPtr labBuf = AllocZeroed(32);
            try
            {
                fnGetDef(pOp, labBuf);
                double[] xyz = ReadPoint3(labBuf);
                if (!double.IsNaN(xyz[0]) && !double.IsInfinity(xyz[0]) &&
                    !double.IsNaN(xyz[1]) && !double.IsInfinity(xyz[1]))
                {
                    IntPtr pData = IntPtr.Add(pOp, TianzhengNativeResolver.OffOpeningData);
                    fnSetPos(pData, labBuf);
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(labBuf); }
        }

        public static Entity CreateOpeningNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            double x,
            double y,
            double z,
            double rotationDeg,
            object rawKind,
            string subKind,
            double width,
            double height,
            double sill,
            double thickness,
            int quadrant,
            string label,
            string layer,
            bool clearStyle2d = false,
            bool clearStyle3d = false)
        {
            int parsedKind = ParseOpeningKind(rawKind) ?? 0;
            string styleProfile = InferOpeningStyleProfile(rawKind) ?? (parsedKind == 1 ? "window" : (parsedKind == 2 ? "hole" : "door_single"));
            string resolvedSubKind = !string.IsNullOrWhiteSpace(subKind) ? subKind : InferDefaultSubKind(rawKind);
            bool isWindow = (parsedKind == 1 || parsedKind == 3 || parsedKind == 4 || parsedKind == 5);
            bool isHole = (parsedKind == 2 || styleProfile == "hole");

            string lyr = !string.IsNullOrWhiteSpace(layer) ? layer : (isWindow ? "WINDOW" : "DOOR");
            EnsureLayerId(db, tr, lyr, (short)(isWindow ? 4 : 2));
            ObjectId barLayerId = EnsureLayerId(db, tr, "3T_BAR", 7);
            ObjectId glassLayerId = EnsureLayerId(db, tr, "3T_GLASS", 4);
            ObjectId textStyleId = EnsureFangSongTextStyle(db, tr);

            Entity opEnt = TianzhengNativeResolver.CreateNativeEntity("TDbOpening");
            bool appended = false;
            try
            {
                opEnt.SetDatabaseDefaults(db);
                opEnt.Layer = lyr;
                ms.AppendEntity(opEnt);
                tr.AddNewlyCreatedDBObject(opEnt, true);
                appended = true;

                IntPtr pOp = opEnt.UnmanagedObject;
                IntPtr pData = IntPtr.Add(pOp, TianzhengNativeResolver.OffOpeningData);

                double w = width > 10.0 ? width : (isWindow ? 1500.0 : 900.0);
                double h = height > 10.0 ? height : (isWindow ? 1800.0 : 2100.0);
                double s = sill >= 0.0 ? sill : (isWindow ? 900.0 : 0.0);
                double th = thickness > 10.0 ? thickness : 240.0;
                double locZ = (Math.Abs(z) < 0.01 && s > 0.01) ? s : z;
                // TOpeningData::SetSill writes directly into absolute Location.Z; preserve caller's multi-story Z when z != 0!
                double effectiveSill = Math.Abs(z) > 0.01 ? locZ : s;

                Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_OpeningData_SetSill)(pData, effectiveSill);

                IntPtr ptBuf = AllocZeroed(32);
                try
                {
                    WritePoint3(ptBuf, x, y, locZ);
                    Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_OpeningData_SetLocation)(pData, ptBuf);
                }
                finally { Marshal.FreeHGlobal(ptBuf); }

                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_OpeningData_SetRotation)(pData, rotationDeg * Math.PI / 180.0);
                Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_OpeningData_SetWidth)(pData, w);
                Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_OpeningData_SetHeight)(pData, h);
                Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_OpeningData_SetThickness)(pData, th);

                if (!string.IsNullOrWhiteSpace(label))
                {
                    Fn<Del_IntThisWStr>(TianzhengNativeResolver.SYM_OpeningData_SetLabel)(pData, label.Trim());
                }

                Del_VoidThisPtr fnSetTs, fnSetFrame, fnSetGlass;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Opening_SetTextStyle, out fnSetTs) && !textStyleId.IsNull)
                    try { fnSetTs(pOp, textStyleId.OldIdPtr); } catch { }
                Del_VoidThisDoubleInt fnSetTh;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisDoubleInt>(TianzhengNativeResolver.SYM_Opening_SetTextHeight, out fnSetTh))
                    try { fnSetTh(pOp, 3.0, 1); } catch { }
                Del_VoidThisBool fnSetVis;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisBool>(TianzhengNativeResolver.SYM_Opening_SetLabelVisible, out fnSetVis))
                    try { fnSetVis(pOp, !string.IsNullOrWhiteSpace(label)); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Opening_SetLayerFrame3d, out fnSetFrame) && !barLayerId.IsNull)
                    try { fnSetFrame(pOp, barLayerId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Opening_SetLayerGlass3d, out fnSetGlass) && !glassLayerId.IsNull)
                    try { fnSetGlass(pOp, glassLayerId.OldIdPtr); } catch { }

                ConfigureOpeningNative(opEnt, parsedKind, quadrant, isHole || clearStyle2d, isHole || clearStyle3d, resolvedSubKind);

                // Re-assert requested/semantic layer AFTER SetKind(), because Tianzheng's TDbOpening::SetKind()
                // resets the entity layer to the shared "WINDOW" layer whenever layer "WINDOW" already exists.
                try { opEnt.Layer = lyr; } catch { }

                if (!isHole)
                {
                    ObjectId s2Id, s3Id;
                    if (EnsureNativeOpeningStyleBlocks(db, tr, styleProfile, out s2Id, out s3Id))
                    {
                        AssignOpeningStyleIds(
                            opEnt,
                            clearStyle2d ? ObjectId.Null : s2Id,
                            clearStyle3d ? ObjectId.Null : s3Id);
                    }
                }

                // Compute native Tianzheng default label position so opening tags sit beside each opening (not at 0,0)
                ResetOpeningLabelPosNative(opEnt);

                try { opEnt.RecordGraphicsModified(true); } catch { }
                return opEnt;
            }
            catch
            {
                if (!appended && opEnt != null && !opEnt.IsDisposed) { try { opEnt.Dispose(); } catch { } }
                throw;
            }
        }

        public static Entity CreateRectStairNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            double x,
            double y,
            double elevation,
            double rotationDeg,
            double stairHeight,
            int stepNum,
            int stepNum1,
            int stepNum2,
            double flightWidth,
            double flightWidth2,
            double wellWidth,
            double treadWidth,
            double landingDepth,
            double floorSlab1,
            double floorSlab2,
            double slabThick,
            double railHeight,
            bool showSlab,
            int startSide,
            int viewCtrl,
            bool isRamp,
            string textUp,
            string textDown,
            string layer)
        {
            string lyr = string.IsNullOrWhiteSpace(layer) ? "STAIR" : layer;
            EnsureLayerId(db, tr, lyr, 2);
            ObjectId step3dId = EnsureLayerId(db, tr, "3T_STAIR", 32);
            ObjectId rail3dId = EnsureLayerId(db, tr, "3T_RAIL", 3);
            ObjectId hand3dId = EnsureLayerId(db, tr, "3T_HAND", 34);
            ObjectId textStyleId = EnsureFangSongTextStyle(db, tr);

            Entity stEnt = TianzhengNativeResolver.CreateNativeEntity("TDbRectStair");
            bool appended = false;
            try
            {
                stEnt.SetDatabaseDefaults(db);
                stEnt.Layer = lyr;
                ms.AppendEntity(stEnt);
                tr.AddNewlyCreatedDBObject(stEnt, true);
                appended = true;

                IntPtr pSt = stEnt.UnmanagedObject;

                int totalSteps = stepNum >= 4 ? stepNum : 20;
                int n1 = stepNum1 > 0 ? stepNum1 : Math.Max(2, totalSteps / 2);
                int n2 = stepNum2 > 0 ? stepNum2 : Math.Max(2, totalSteps - n1);
                double h = stairHeight > 100.0 ? stairHeight : 3600.0;
                double stepH = h / (n1 + n2);
                double tw = treadWidth > 50.0 ? treadWidth : 280.0;
                double fw1 = flightWidth > 200.0 ? flightWidth : 1200.0;
                double fw2 = flightWidth2 > 200.0 ? flightWidth2 : fw1;
                double ww = wellWidth >= 0.0 ? wellWidth : 150.0;
                // NOTE: In Tianzheng TDbRectStair, SpaceWidth ([0x1a0], default 3000mm) is the TOTAL stairwell
                // opening width (flightWidth1 + wellWidth + flightWidth2), NOT the inner stairwell gap!
                double totalSpaceW = fw1 + ww + fw2;
                double turnLand = landingDepth > 200.0 ? landingDepth : Math.Max(1200.0, Math.Max(fw1, fw2));
                double fs1 = floorSlab1 >= 0.0 ? floorSlab1 : 0.0;
                double fs2 = floorSlab2 >= 0.0 ? floorSlab2 : 0.0;
                double st = slabThick > 30.0 ? slabThick : 120.0;
                double rh = railHeight > 100.0 ? railHeight : 950.0;

                IntPtr ptBuf = AllocZeroed(32);
                try
                {
                    WritePoint3(ptBuf, x, y, elevation);
                    Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_RectStair_SetLocation)(pSt, ptBuf);
                }
                finally { Marshal.FreeHGlobal(ptBuf); }

                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetRotation)(pSt, rotationDeg * Math.PI / 180.0);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetElevation)(pSt, elevation);
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_RectStair_SetStepNum1)(pSt, (byte)Math.Min(255, n1));
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_RectStair_SetStepNum2)(pSt, (byte)Math.Min(255, n2));
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetStepHeight)(pSt, stepH);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetStepWidth)(pSt, tw);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetStairWidth)(pSt, fw1);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetStairWidth2)(pSt, fw2);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSpaceWidth)(pSt, totalSpaceW);

                // Intermediate turning landing depth ([0x170]) + optional floor-end landing extensions ([0x248]/[0x240])
                Del_VoidThisDouble fnSlabSize;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSlabSize, out fnSlabSize))
                    try { fnSlabSize(pSt, turnLand); } catch { }
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSlabSize1)(pSt, fs1);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSlabSize2)(pSt, fs2);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSlabThick)(pSt, st);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetShowSlab)(pSt, showSlab ? 1 : 0);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetAutoRail)(pSt, 1);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetRailHeight)(pSt, rh);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetArrow)(pSt, 1);
                // NOTE: In Tianzheng TDbStair/TDbRectStair, Ascent=1 means smooth RAMP (坡道 / DrawAscent3d),
                // while Ascent=0 means real 3D stepped staircase (楼梯)!
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetAscent)(pSt, isRamp ? 1 : 0);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetStartSide)(pSt, startSide);
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_RectStair_SetViewCtrl)(pSt, (byte)(viewCtrl & 0xFF));

                Del_VoidThisInt fnSlant;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisInt>(TianzhengNativeResolver.SYM_RectStair_SetSlant, out fnSlant))
                    try { fnSlant(pSt, 1); } catch { }

                // Recompute 2D section break-line cut height & position AFTER setting StepNum1 & StepHeight
                Del_VoidThisDouble fnSectElev;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetSectElev, out fnSectElev))
                    try { fnSectElev(pSt, n1 * stepH * 0.5); } catch { }
                Del_VoidThis fnDefSect;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThis>(TianzhengNativeResolver.SYM_RectStair_SetDefaultSectPos, out fnDefSect))
                    try { fnDefSect(pSt); } catch { }

                Del_VoidThisWStr fnUp, fnDn;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisWStr>(TianzhengNativeResolver.SYM_RectStair_SetTextUp, out fnUp))
                    try { fnUp(pSt, string.IsNullOrEmpty(textUp) ? "上" : textUp); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisWStr>(TianzhengNativeResolver.SYM_RectStair_SetTextDown, out fnDn))
                    try { fnDn(pSt, string.IsNullOrEmpty(textDown) ? "下" : textDown); } catch { }
                // NOTE: SetTextHeight takes PAPER-SPACE mm (3.0 -> 300mm at 1:100), NOT model-space mm!
                Del_VoidThisDouble fnTh;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_RectStair_SetTextHeight, out fnTh))
                    try { fnTh(pSt, 3.0); } catch { }
                Del_VoidThisPtr fnTs, fnLs, fnLr, fnLh;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_RectStair_SetTextStyle, out fnTs) && !textStyleId.IsNull)
                    try { fnTs(pSt, textStyleId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_RectStair_SetLayerStep3d, out fnLs) && !step3dId.IsNull)
                    try { fnLs(pSt, step3dId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_RectStair_SetLayerRail3d, out fnLr) && !rail3dId.IsNull)
                    try { fnLr(pSt, rail3dId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_RectStair_SetLayerHand3d, out fnLh) && !hand3dId.IsNull)
                    try { fnLh(pSt, hand3dId.OldIdPtr); } catch { }

                try { stEnt.RecordGraphicsModified(true); } catch { }
                return stEnt;
            }
            catch
            {
                if (!appended && stEnt != null && !stEnt.IsDisposed) { try { stEnt.Dispose(); } catch { } }
                throw;
            }
        }

        // =========================================================================
        // 6. SPECIALTY NATIVE ENTITIES (v0.9.0):
        //    TDbArcStair (Curved Stair), TDbCurtainWall (Glass Curtain Wall),
        //    TDbDimension2 (Continuous Architectural Dimension)
        // =========================================================================

        public static Entity CreateArcStairNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            double cx,
            double cy,
            double elevation,
            double radiusIn,
            double radiusOut,
            double startAngleDeg,
            double sweepAngleDeg,
            int stepNum,
            double stairHeight,
            double slabThick,
            int ascent,
            string layer)
        {
            if (radiusIn <= 50.0 || radiusOut <= radiusIn + 100.0)
                throw new ArgumentException("TDbArcStair requires radius_in > 50 and radius_out > radius_in + 100.");
            if (Math.Abs(sweepAngleDeg) < 5.0)
                throw new ArgumentException("TDbArcStair requires |sweep_angle| >= 5 degrees.");

            string lyr = string.IsNullOrWhiteSpace(layer) ? "STAIR" : layer;
            EnsureLayerId(db, tr, lyr, 2);
            ObjectId step3dId = EnsureLayerId(db, tr, "3T_STAIR", 32);

            Entity ent = TianzhengNativeResolver.CreateNativeEntity("TDbArcStair");
            bool appended = false;
            try
            {
                ent.SetDatabaseDefaults(db);
                ent.Layer = lyr;
                ms.AppendEntity(ent);
                tr.AddNewlyCreatedDBObject(ent, true);
                appended = true;

                IntPtr pSt = ent.UnmanagedObject;
                int nSteps = stepNum >= 3 ? stepNum : 20;
                double h = stairHeight > 100.0 ? stairHeight : 3600.0;
                double stepH = h / nSteps;
                double st = slabThick > 30.0 ? slabThick : 120.0;

                IntPtr ptBuf = AllocZeroed(32);
                try
                {
                    WritePoint3(ptBuf, cx, cy, elevation);
                    Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_ArcStair_SetCenter)(pSt, ptBuf);
                }
                finally { Marshal.FreeHGlobal(ptBuf); }

                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ArcStair_SetElevation)(pSt, elevation);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ArcStair_SetRadiusIn)(pSt, radiusIn);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ArcStair_SetRadiusOut)(pSt, radiusOut);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ArcStair_SetStartAngle)(pSt, startAngleDeg * Math.PI / 180.0);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_ArcStair_SetSweepAngle)(pSt, sweepAngleDeg * Math.PI / 180.0);

                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Stair_SetStepNum)(pSt, nSteps);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Stair_SetStepHeight)(pSt, stepH);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Stair_SetSlabThick)(pSt, st);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Stair_SetHas3D)(pSt, 1);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Stair_SetArrow)(pSt, 1);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Stair_SetAscent)(pSt, ascent);

                Del_VoidThisInt fnSlant;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Stair_SetSlant, out fnSlant))
                    try { fnSlant(pSt, 1); } catch { }
                Del_VoidThisPtr fnStepLyr;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Stair_SetLayerStep3d, out fnStepLyr) && !step3dId.IsNull)
                    try { fnStepLyr(pSt, step3dId.OldIdPtr); } catch { }

                try { ent.RecordGraphicsModified(true); } catch { }
                return ent;
            }
            catch
            {
                if (!appended && ent != null && !ent.IsDisposed) { try { ent.Dispose(); } catch { } }
                throw;
            }
        }

        public static Entity CreateCurtainWallNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            Curve baseCurve,
            double curveLength,
            double height,
            double thickness,
            double elevation,
            int colNum,
            int rowNum,
            double colU,
            double colV,
            double rowU,
            double rowV,
            string layer)
        {
            if (baseCurve == null) throw new ArgumentNullException("baseCurve");
            string lyr = string.IsNullOrWhiteSpace(layer) ? "CURTAIN" : layer;
            EnsureLayerId(db, tr, lyr, 4);
            ObjectId barLayerId = EnsureLayerId(db, tr, "3T_BAR", 7);
            ObjectId glassLayerId = EnsureLayerId(db, tr, "3T_GLASS", 4);

            Entity cwEnt = TianzhengNativeResolver.CreateNativeEntity("TDbCurtainWall");
            bool appended = false;
            try
            {
                cwEnt.SetDatabaseDefaults(db);
                cwEnt.Layer = lyr;

                IntPtr pCw = cwEnt.UnmanagedObject;
                if (pCw == IntPtr.Zero)
                    throw new InvalidOperationException("TDbCurtainWall UnmanagedObject is null.");

                int esCurve = Fn<Del_IntThisPtr>(TianzhengNativeResolver.SYM_Wall_SetBaseCurve)(pCw, baseCurve.UnmanagedObject);
                if (esCurve != 0)
                    throw new InvalidOperationException("TDbCurtainWall::SetBaseCurve failed with ErrorStatus=" + esCurve);

                double h = height > 100.0 ? height : 3600.0;
                double th = thickness > 20.0 ? thickness : 150.0;
                double half = th * 0.5;

                Fn<Del_IntThisDouble2>(TianzhengNativeResolver.SYM_Wall_SetStruWidth)(pCw, half, half);
                IntPtr pWallData = IntPtr.Add(pCw, TianzhengNativeResolver.OffWallData);
                Fn<Del_IntThisDouble>(TianzhengNativeResolver.SYM_WallData_SetHeight)(pWallData, h);

                ms.AppendEntity(cwEnt);
                tr.AddNewlyCreatedDBObject(cwEnt, true);
                appended = true;

                int cols = colNum > 0 ? colNum : Math.Max(2, (int)Math.Round(curveLength / 1200.0));
                int rows = rowNum > 0 ? rowNum : Math.Max(2, (int)Math.Round(h / 1200.0));

                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Curtain_SetColAverage)(pCw, 1);
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_Curtain_SetColNum)(pCw, (byte)Math.Min(255, cols));
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Curtain_SetColU)(pCw, colU > 5.0 ? colU : 60.0);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Curtain_SetColV)(pCw, colV > 5.0 ? colV : 120.0);

                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Curtain_SetRowAverage)(pCw, 1);
                Fn<Del_VoidThisByte>(TianzhengNativeResolver.SYM_Curtain_SetRowNum)(pCw, (byte)Math.Min(255, rows));
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Curtain_SetRowU)(pCw, rowU > 5.0 ? rowU : 60.0);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Curtain_SetRowV)(pCw, rowV > 5.0 ? rowV : 100.0);

                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Curtain_SetTopRow)(pCw, 1);
                Fn<Del_VoidThisInt>(TianzhengNativeResolver.SYM_Curtain_SetBotRow)(pCw, 1);

                Del_VoidThisPtr fnColLyr, fnRowLyr, fnGlassLyr;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Curtain_SetLayerCol3d, out fnColLyr) && !barLayerId.IsNull)
                    try { fnColLyr(pCw, barLayerId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Curtain_SetLayerRow3d, out fnRowLyr) && !barLayerId.IsNull)
                    try { fnRowLyr(pCw, barLayerId.OldIdPtr); } catch { }
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Curtain_SetLayerGlass3d, out fnGlassLyr) && !glassLayerId.IsNull)
                    try { fnGlassLyr(pCw, glassLayerId.OldIdPtr); } catch { }

                try
                {
                    object comObj = cwEnt.AcadObject;
                    if (comObj != null)
                    {
                        Type ct = comObj.GetType();
                        TryComSet(ct, comObj, "Height", h);
                        if (Math.Abs(elevation) > 0.1) TryComSet(ct, comObj, "Elevation", elevation);
                    }
                }
                catch { }

                try { cwEnt.RecordGraphicsModified(true); } catch { }
                return cwEnt;
            }
            catch
            {
                if (!appended && cwEnt != null && !cwEnt.IsDisposed) { try { cwEnt.Dispose(); } catch { } }
                throw;
            }
        }

        public static Entity CreateDimensionNative(
            Database db,
            BlockTableRecord ms,
            Transaction tr,
            IList<Point2d> points,
            double offset,
            Point2d? dimLinePoint,
            double scale,
            IList<string> textOverrides,
            string layer)
        {
            if (points == null || points.Count < 2)
                throw new ArgumentException("TDbDimension2 requires at least 2 points.");

            string lyr = string.IsNullOrWhiteSpace(layer) ? "DIM" : layer;
            EnsureLayerId(db, tr, lyr, 3);
            double sc = scale > 0.01 ? scale : 100.0;
            ObjectId dimStyleId = EnsureArchDimStyle(db, tr, sc);

            Point2d p0 = points[0];
            Point2d pEnd = points[points.Count - 1];
            double dx = pEnd.X - p0.X, dy = pEnd.Y - p0.Y;
            double totalLen = Math.Sqrt(dx * dx + dy * dy);
            if (totalLen < 1e-3)
                throw new ArgumentException("Dimension start and end points coincide.");

            double ux = dx / totalLen, uy = dy / totalLen;
            double nx = -uy, ny = ux;
            double rotRad = Math.Atan2(uy, ux);

            var projs = new List<double>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                double proj = (points[i].X - p0.X) * ux + (points[i].Y - p0.Y) * uy;
                projs.Add(proj);
            }

            Entity dimEnt = TianzhengNativeResolver.CreateNativeEntity("TDbDimension2");
            bool appended = false;
            try
            {
                dimEnt.SetDatabaseDefaults(db);
                dimEnt.Layer = lyr;
                ms.AppendEntity(dimEnt);
                tr.AddNewlyCreatedDBObject(dimEnt, true);
                appended = true;

                IntPtr pDim = dimEnt.UnmanagedObject;
                Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Dim2_SetStyleId)(pDim, dimStyleId.OldIdPtr);
                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Dim2_SetScaleFactors)(pDim, sc);

                IntPtr ptBuf = AllocZeroed(32);
                try
                {
                    WritePoint3(ptBuf, p0.X, p0.Y, 0.0);
                    Fn<Del_VoidThisPtr>(TianzhengNativeResolver.SYM_Dim2_SetLocation)(pDim, ptBuf);
                }
                finally { Marshal.FreeHGlobal(ptBuf); }

                Fn<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Dim2_SetRotation)(pDim, rotRad);

                var fnAppend = Fn<Del_VoidThisDoubleInt>(TianzhengNativeResolver.SYM_Dim2_AppendSegment);
                int segCount = 0;
                for (int i = 0; i < projs.Count - 1; i++)
                {
                    double segLen = projs[i + 1] - projs[i];
                    if (Math.Abs(segLen) >= 0.5)
                    {
                        fnAppend(pDim, segLen, 0);
                        segCount++;
                    }
                }
                if (segCount == 0)
                    throw new ArgumentException("No non-zero dimension segments found.");

                // Set signed perpendicular distance to dimension line (+offset = left/above normal, -offset = right/below).
                // NOTE: SetDimLinePos drops sign when initial dist==0; SetDist2DimLine(modelDist, 0) divides by drawing
                // scale (100) to store paper-space mm into [this+0x170] AND sets RealDist2DimLine = signedDist (model mm)!
                double signedDist = dimLinePoint.HasValue
                    ? ((dimLinePoint.Value.X - p0.X) * nx + (dimLinePoint.Value.Y - p0.Y) * ny)
                    : offset;
                Del_VoidThisDoubleInt fnSetDist;
                Del_VoidThisDouble fnSetRealDist;
                if (TianzhengNativeResolver.TryResolve<Del_VoidThisDoubleInt>(TianzhengNativeResolver.SYM_Dim2_SetDist2DimLine, out fnSetDist))
                {
                    fnSetDist(pDim, signedDist, 0);
                }
                else if (TianzhengNativeResolver.TryResolve<Del_VoidThisDouble>(TianzhengNativeResolver.SYM_Dim2_SetRealDist2DimLine, out fnSetRealDist))
                {
                    fnSetRealDist(pDim, signedDist);
                }
                else
                {
                    double dlx = dimLinePoint.HasValue ? dimLinePoint.Value.X : (p0.X + nx * offset);
                    double dly = dimLinePoint.HasValue ? dimLinePoint.Value.Y : (p0.Y + ny * offset);
                    IntPtr dlBuf = AllocZeroed(32);
                    try
                    {
                        WritePoint3(dlBuf, dlx, dly, 0.0);
                        Fn<Del_IntThisPtr>(TianzhengNativeResolver.SYM_Dim2_SetDimLinePos)(pDim, dlBuf);
                    }
                    finally { Marshal.FreeHGlobal(dlBuf); }
                }

                if (textOverrides != null && textOverrides.Count > 0)
                {
                    Del_VoidThisIntWStr fnSetTxt;
                    if (TianzhengNativeResolver.TryResolve<Del_VoidThisIntWStr>(TianzhengNativeResolver.SYM_Dim2_SetTextContent, out fnSetTxt))
                    {
                        for (int i = 0; i < Math.Min(segCount, textOverrides.Count); i++)
                        {
                            if (!string.IsNullOrEmpty(textOverrides[i]))
                                try { fnSetTxt(pDim, i, textOverrides[i]); } catch { }
                        }
                    }
                }

                try { dimEnt.RecordGraphicsModified(true); } catch { }
                return dimEnt;
            }
            catch
            {
                if (!appended && dimEnt != null && !dimEnt.IsDisposed) { try { dimEnt.Dispose(); } catch { } }
                throw;
            }
        }

        // ---- MCP Tool Entrypoints (work on BOTH Side-DB session_id AND active document!) ----

        public static Dictionary<string, object> CreateArcStair(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            double cx = JsonHelper.GetDouble(args, "cx", JsonHelper.GetDouble(args, "x", 0.0));
            double cy = JsonHelper.GetDouble(args, "cy", JsonHelper.GetDouble(args, "y", 0.0));
            double elev = JsonHelper.GetDouble(args, "elevation", JsonHelper.GetDouble(args, "z", 0.0));
            double rIn = JsonHelper.GetDouble(args, "radius_in", 1200.0);
            double rOut = JsonHelper.GetDouble(args, "radius_out", 2600.0);
            double startDeg = JsonHelper.GetDouble(args, "start_angle", 0.0);
            double sweepDeg = JsonHelper.GetDouble(args, "sweep_angle", 180.0);
            int stepNum = JsonHelper.GetInt(args, "step_num", 20);
            double stairH = JsonHelper.GetDouble(args, "stair_height", 3600.0);
            double slabThick = JsonHelper.GetDouble(args, "slab_thick", 120.0);
            int ascent = JsonHelper.GetInt(args, "ascent", 0);
            string layer = JsonHelper.GetString(args, "layer", "STAIR");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Document doc = null;
                DocumentLock docLock = null;
                Database db;
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    db = SideDbEngine.GetSessionDatabase(sessionId);
                    HostApplicationServices.WorkingDatabase = db;
                }
                else
                {
                    doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc == null) throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                string handle = "", cls = "";
                Dictionary<string, object> bbox = null;
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        Entity ent = CreateArcStairNative(db, ms, tr, cx, cy, elev, rIn, rOut, startDeg, sweepDeg, stepNum, stairH, slabThick, ascent, layer);
                        handle = ent.Handle.ToString();
                        cls = ent.GetRXClass().Name;
                        bbox = TryBBox(ent);
                        tr.Commit();
                    }
                    if (doc != null) { try { doc.Editor.Regen(); } catch { } }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", !string.IsNullOrEmpty(handle) },
                    { "method", "native_direct_rxclass" },
                    { "handle", handle },
                    { "class", cls },
                    { "step_num", stepNum },
                    { "stair_height", stairH },
                    { "radius_in", rIn },
                    { "radius_out", rOut },
                    { "sweep_angle", sweepDeg },
                    { "bbox", bbox }
                };
            }, 30000);
        }

        public static Dictionary<string, object> CreateCurtainWalls(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            var wallList = JsonHelper.GetList(args, "walls");
            if (wallList.Count == 0 && (args.ContainsKey("x1") || args.ContainsKey("radius")))
                wallList = new List<object> { args };
            if (wallList.Count == 0)
                throw new ArgumentException("walls array (or x1,y1,x2,y2 / cx,cy,radius,start_angle,end_angle) is required.");

            double defHeight = JsonHelper.GetDouble(args, "height", 3600.0);
            double defThick = JsonHelper.GetDouble(args, "thickness", 150.0);
            double defElev = JsonHelper.GetDouble(args, "elevation", 0.0);
            int defCols = JsonHelper.GetInt(args, "col_num", 0);
            int defRows = JsonHelper.GetInt(args, "row_num", 0);
            double defColU = JsonHelper.GetDouble(args, "col_u", 60.0);
            double defColV = JsonHelper.GetDouble(args, "col_v", 120.0);
            double defRowU = JsonHelper.GetDouble(args, "row_u", 60.0);
            double defRowV = JsonHelper.GetDouble(args, "row_v", 100.0);
            string defLayer = JsonHelper.GetString(args, "layer", "CURTAIN");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Document doc = null;
                DocumentLock docLock = null;
                Database db;
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    db = SideDbEngine.GetSessionDatabase(sessionId);
                    HostApplicationServices.WorkingDatabase = db;
                }
                else
                {
                    doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc == null) throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                var created = new List<Dictionary<string, object>>();
                var notes = new List<string>();
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        var createdEnts = new List<Entity>();

                        foreach (object item in wallList)
                        {
                            var d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            double h = JsonHelper.GetDouble(d, "height", defHeight);
                            double th = JsonHelper.GetDouble(d, "thickness", defThick);
                            double elev = JsonHelper.GetDouble(d, "elevation", defElev);
                            int cn = JsonHelper.GetInt(d, "col_num", defCols);
                            int rn = JsonHelper.GetInt(d, "row_num", defRows);
                            double cu = JsonHelper.GetDouble(d, "col_u", defColU);
                            double cv = JsonHelper.GetDouble(d, "col_v", defColV);
                            double ru = JsonHelper.GetDouble(d, "row_u", defRowU);
                            double rv = JsonHelper.GetDouble(d, "row_v", defRowV);
                            string lyr = JsonHelper.GetString(d, "layer", defLayer);

                            try
                            {
                                Curve baseCurve;
                                double len;
                                if (d.ContainsKey("radius"))
                                {
                                    double cx = JsonHelper.GetDouble(d, "cx", 0);
                                    double cy = JsonHelper.GetDouble(d, "cy", 0);
                                    double rad = JsonHelper.GetDouble(d, "radius", 3000);
                                    double a0 = JsonHelper.GetDouble(d, "start_angle", 0) * Math.PI / 180.0;
                                    double a1 = JsonHelper.GetDouble(d, "end_angle", 90) * Math.PI / 180.0;
                                    baseCurve = new Arc(new Point3d(cx, cy, elev), rad, a0, a1);
                                    double sweep = a1 - a0;
                                    if (sweep <= 0) sweep += 2.0 * Math.PI;
                                    len = rad * sweep;
                                }
                                else
                                {
                                    double x1 = JsonHelper.GetDouble(d, "x1", 0);
                                    double y1 = JsonHelper.GetDouble(d, "y1", 0);
                                    double x2 = JsonHelper.GetDouble(d, "x2", 0);
                                    double y2 = JsonHelper.GetDouble(d, "y2", 0);
                                    len = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                                    if (len < 10.0) continue;
                                    baseCurve = new Line(new Point3d(x1, y1, elev), new Point3d(x2, y2, elev));
                                }

                                using (baseCurve)
                                {
                                    Entity ent = CreateCurtainWallNative(db, ms, tr, baseCurve, len, h, th, elev, cn, rn, cu, cv, ru, rv, lyr);
                                    createdEnts.Add(ent);
                                    created.Add(new Dictionary<string, object>
                                    {
                                        { "handle", ent.Handle.ToString() },
                                        { "class", ent.GetRXClass().Name },
                                        { "length", Math.Round(len, 1) },
                                        { "height", h },
                                        { "bbox", TryBBox(ent) }
                                    });
                                }
                            }
                            catch (System.Exception ex)
                            {
                                if (notes.Count < 8) notes.Add(ex.Message);
                            }
                        }

                        if (createdEnts.Count > 1) CleanupWallsNative(createdEnts);
                        tr.Commit();
                    }
                    if (doc != null) { try { doc.Editor.Regen(); } catch { } }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", created.Count > 0 },
                    { "method", "native_direct_rxclass" },
                    { "created_count", created.Count },
                    { "created", created },
                    { "notes", notes }
                };
            }, 30000);
        }

        public static Dictionary<string, object> CreateDimensions(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            var dimList = JsonHelper.GetList(args, "dimensions");
            if (dimList.Count == 0 && (args.ContainsKey("points") || args.ContainsKey("x1")))
                dimList = new List<object> { args };
            if (dimList.Count == 0)
                throw new ArgumentException("dimensions array (or points / x1,y1,x2,y2) is required.");

            double defScale = JsonHelper.GetDouble(args, "scale", 100.0);
            double defOffset = JsonHelper.GetDouble(args, "offset", -800.0);
            string defLayer = JsonHelper.GetString(args, "layer", "DIM");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                Document doc = null;
                DocumentLock docLock = null;
                Database db;
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    db = SideDbEngine.GetSessionDatabase(sessionId);
                    HostApplicationServices.WorkingDatabase = db;
                }
                else
                {
                    doc = Application.DocumentManager.MdiActiveDocument;
                    if (doc == null) throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                var created = new List<Dictionary<string, object>>();
                var notes = new List<string>();
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        foreach (object item in dimList)
                        {
                            var d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            try
                            {
                                List<Point2d> pts;
                                if (d.ContainsKey("points"))
                                {
                                    pts = ParsePoint2List(JsonHelper.GetList(d, "points"));
                                }
                                else
                                {
                                    pts = new List<Point2d>
                                    {
                                        new Point2d(JsonHelper.GetDouble(d, "x1", 0), JsonHelper.GetDouble(d, "y1", 0)),
                                        new Point2d(JsonHelper.GetDouble(d, "x2", 0), JsonHelper.GetDouble(d, "y2", 0))
                                    };
                                }
                                if (pts.Count < 2) continue;

                                double off = JsonHelper.GetDouble(d, "offset", defOffset);
                                double sc = JsonHelper.GetDouble(d, "scale", defScale);
                                string lyr = JsonHelper.GetString(d, "layer", defLayer);

                                Point2d? dlPt = null;
                                if (d.ContainsKey("dim_line_point"))
                                {
                                    var dlList = ParsePoint2List(new List<object> { d["dim_line_point"] });
                                    if (dlList.Count > 0) dlPt = dlList[0];
                                }

                                List<string> overrides = null;
                                if (d.ContainsKey("texts"))
                                {
                                    var rawT = JsonHelper.GetList(d, "texts");
                                    if (rawT.Count > 0)
                                    {
                                        overrides = new List<string>(rawT.Count);
                                        foreach (object t in rawT) overrides.Add(t == null ? "" : Convert.ToString(t));
                                    }
                                }

                                Entity ent = CreateDimensionNative(db, ms, tr, pts, off, dlPt, sc, overrides, lyr);
                                created.Add(new Dictionary<string, object>
                                {
                                    { "handle", ent.Handle.ToString() },
                                    { "class", ent.GetRXClass().Name },
                                    { "segments", pts.Count - 1 },
                                    { "bbox", TryBBox(ent) }
                                });
                            }
                            catch (System.Exception ex)
                            {
                                if (notes.Count < 8) notes.Add(ex.Message);
                            }
                        }
                        tr.Commit();
                    }
                    if (doc != null) { try { doc.Editor.Regen(); } catch { } }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }

                return new Dictionary<string, object>
                {
                    { "ok", created.Count > 0 },
                    { "method", "native_direct_rxclass" },
                    { "created_count", created.Count },
                    { "created", created },
                    { "notes", notes }
                };
            }, 30000);
        }
    }
}
