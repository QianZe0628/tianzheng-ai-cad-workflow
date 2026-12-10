// NativeTianzhengOps.cs
// ---------------------------------------------------------------------------
// Direct native Tianzheng T30 (sys24x64 / AutoCAD 2024 R24.3) entity APIs via
// tch_kernal.arx exports. Zero Editor.Command calls, zero UI dialogs, works
// identically in both active documents and off-screen Side-DB sessions.
//
// Reverse-engineered & verified RVAs (tch_kernal.arx, ImageBase 0x1C000000):
//
//   --- TColumnData (embedded at TDbColumn + 0x1D8) ---
//   0x0C6C10  TColumnData::GetLocation(out TADSGePoint3d)
//   0x0C7730  TColumnData::SetLocation(const TADSGePoint3d&)
//   0x0C7310  TColumnData::GetRotation() -> double (rad)
//   0x0C6CF0  TColumnData::GetParameters(out TADSGePoint3d) -> (W, D, rot)
//   0x0340B0  TColumnData::GetSectionShape() -> int (1=Rect, 2=Circle, 0=Poly)
//   0x034180  TColumnData::SetSectionShape(int)
//   0x0C7760  TColumnData::SetOutlinePoly(const TGGePoly2D&)
//   0x0C7720  TColumnData::SetHeight(double)
//   0x0C7710  TColumnData::SetElevation(double)
//
//   --- TDbColumn ---
//   0x0ECE30  TDbColumn::SetSecParaB(double)        (calls assertWriteEnabled)
//   0x0ECEC0  TDbColumn::SetSecParaH(double)        (calls assertWriteEnabled)
//   0x0ED510  TDbColumn::UpdateAssocWallGraphics()
//
//   --- TGGePoly2D / TGGeRectAngle / TGGeCircle / TGGeCurveSegment ---
//   0x4CF5C0  TGGePoly2D::TGGePoly2D()
//   0x4CF6F0  TGGePoly2D::~TGGePoly2D()
//   0x215990  TGGePoly2D::SetFlag(int)              (1 = closed)
//   0x4CFA40  TGGePoly2D::AppendNode(const TADSGePoint3d&, double bulge, int vis)
//   0x4D5C60  TGGePoly2D::SetClosed()
//   0x4C9600  TADSGePointList::SetElevation(double) (base of TGGePoly2D)
//   0x4C9BC0  TGGeCircle::TGGeCircle(const double* center3d, double radius)
//   0x4C9C60  TGGeCircle::~TGGeCircle()
//   0x499920  TGGeCurveSegment::TGGeCurveSegment(int)
//   0x499AA0  TGGeCurveSegment::~TGGeCurveSegment()
//   0x034910  TGGeCurveSegment::operator=(const TGGeCircle&)
//   0x499DA0  TGGeCurveSegment::AsPoly2D(TGGePoly2D&)
//
//   --- TDbSlab ---
//   0x31ABA0  TDbSlab::make() -> TDbSlab* (AcHeapOperators::new(0x260) + ctor)
//   0x08B7E0  TDbSlab::SetOutline(const TGGePoly2D&)
//   0x088F40  TDbSlab::SetThickness(double)
//   0x31F7F0  TDbSlab::SetElevation(double)
//   0x31ADE0  TDbSlab::AddHole(const TGGePoly2D&) -> int
//
//   --- TDbSlopeRoof (TSlopeRoof embedded at TDbSlopeRoof + 0x218) ---
//   0x45FFD0  TDbSlopeRoof::make() -> TDbSlopeRoof* (AcHeapOperators::new(0x2F0) + ctor)
//   0x46BA90  TSlopeRoof::InitEqualSlope(const TGGePoly2D&, double slopeRad)
//   0x0888F0  TSlopeRoof::SetElevation(double)
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        // ---- Struct offsets ----
        private const int OFF_COLUMN_DATA = 0x1D8;      // TColumnData inside TDbColumn
        private const int OFF_SLOPE_ROOF_DATA = 0x218;  // TSlopeRoof inside TDbSlopeRoof
        private const int OFF_OPENING_DATA = 0x150;     // TOpeningData inside TDbOpening
        private const int OFF_OPENING_LOC = 0x158;      // AcGePoint3d Location inside TDbOpening
        private const int OFF_OPENING_ROT = 0x188;      // double Rotation (rad) inside TDbOpening
        private const int OFF_OPENING_STYLE2D = 0x1C0;  // AcDbHardPointerId m_idStyle2d inside TDbOpening
        private const int OFF_OPENING_STYLE3D = 0x1C8;  // AcDbHardPointerId m_idStyle3d inside TDbOpening

        // ---- RVAs (tch_kernal.arx, sys24x64 / T30 V1.0) ----
        private const int RVA_Opening_SetKind = 0x2E5F20;
        private const int RVA_OpeningData_SetQuadrant = 0x08BBF0;
        private const int RVA_OpeningData_SetRotation = 0x08BE10;
        private const int RVA_ColData_GetLocation = 0x0C6C10;
        private const int RVA_ColData_SetLocation = 0x0C7730;
        private const int RVA_ColData_GetRotation = 0x0C7310;
        private const int RVA_ColData_GetParameters = 0x0C6CF0;
        private const int RVA_ColData_GetSectionShape = 0x0340B0;
        private const int RVA_ColData_SetSectionShape = 0x034180;
        private const int RVA_ColData_SetOutlinePoly = 0x0C7760;
        private const int RVA_ColData_SetHeight = 0x0C7720;
        private const int RVA_ColData_SetElevation = 0x0C7710;

        private const int RVA_Col_SetSecParaB = 0x0ECE30;
        private const int RVA_Col_SetSecParaH = 0x0ECEC0;
        private const int RVA_Col_UpdateAssocWallGraphics = 0x0ED510;

        private const int RVA_Poly2D_Ctor = 0x4CF5C0;
        private const int RVA_Poly2D_Dtor = 0x4CF6F0;
        private const int RVA_Poly2D_SetFlag = 0x215990;
        private const int RVA_Poly2D_AppendNode = 0x4CFA40;
        private const int RVA_Poly2D_SetClosed = 0x4D5C60;
        private const int RVA_PointList_SetElevation = 0x4C9600;

        private const int RVA_Circle_Ctor = 0x4C9BC0;
        private const int RVA_Circle_Dtor = 0x4C9C60;
        private const int RVA_CurveSeg_Ctor = 0x499920;
        private const int RVA_CurveSeg_Dtor = 0x499AA0;
        private const int RVA_CurveSeg_AssignCircle = 0x034910;
        private const int RVA_CurveSeg_AsPoly2D = 0x499DA0;

        private const int RVA_Slab_Make = 0x31ABA0;
        private const int RVA_Slab_SetOutline = 0x08B7E0;
        private const int RVA_Slab_SetThickness = 0x088F40;
        private const int RVA_Slab_SetElevation = 0x31F7F0;
        private const int RVA_Slab_AddHole = 0x31ADE0;

        private const int RVA_SlopeRoof_Make = 0x45FFD0;
        private const int RVA_SlopeRoof_InitEqualSlope = 0x46BA90;
        private const int RVA_SlopeRoof_SetElevation = 0x0888F0;

        // ---- Delegates (x64 single calling convention) ----
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_Make0();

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
        private delegate int Del_IntThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate double Del_DoubleThis(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThisDouble(IntPtr self, double v);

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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);

        private static IntPtr _cachedBase = IntPtr.Zero;

        public static IntPtr GetTchKernalBase()
        {
            if (_cachedBase != IntPtr.Zero) return _cachedBase;
            if (GetModuleHandle("tch_kernal.arx") == IntPtr.Zero)
                throw new InvalidOperationException("tch_kernal.arx is not loaded (start AutoCAD via TGStart.exe).");
            Process p = Process.GetCurrentProcess();
            foreach (ProcessModule m in p.Modules)
            {
                if (string.Equals(m.ModuleName, "tch_kernal.arx", StringComparison.OrdinalIgnoreCase))
                {
                    _cachedBase = m.BaseAddress;
                    return _cachedBase;
                }
            }
            throw new InvalidOperationException("Cannot resolve tch_kernal.arx module base address.");
        }

        private static T Fn<T>(IntPtr baseAddr, int rva) where T : class
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(IntPtr.Add(baseAddr, rva), typeof(T));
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
        private static IntPtr CreateClosedPoly2D(IntPtr baseAddr, IList<Point2d> pts, double z)
        {
            var ctor = Fn<Del_Ctor0>(baseAddr, RVA_Poly2D_Ctor);
            var setFlag = Fn<Del_VoidThisInt>(baseAddr, RVA_Poly2D_SetFlag);
            var appendNode = Fn<Del_PolyAppendNode>(baseAddr, RVA_Poly2D_AppendNode);
            var setClosed = Fn<Del_BoolThis>(baseAddr, RVA_Poly2D_SetClosed);
            var setElev = Fn<Del_VoidThisDouble>(baseAddr, RVA_PointList_SetElevation);

            IntPtr poly = AllocZeroed(512);
            IntPtr ptBuf = AllocZeroed(32);
            try
            {
                ctor(poly);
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
                DestroyPoly2D(baseAddr, poly);
                throw;
            }
            finally
            {
                Marshal.FreeHGlobal(ptBuf);
            }
        }

        private static void DestroyPoly2D(IntPtr baseAddr, IntPtr poly)
        {
            if (poly == IntPtr.Zero) return;
            try
            {
                var dtor = Fn<Del_VoidThis>(baseAddr, RVA_Poly2D_Dtor);
                dtor(poly);
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(poly);
            }
        }

        /// <summary>
        /// Read native column parameters (Width, Deep, RotationRad, Shape, LocX, LocY, LocZ).
        /// </summary>
        public static Dictionary<string, object> ReadColumnNativeInfo(Entity colEnt)
        {
            IntPtr baseAddr = GetTchKernalBase();
            IntPtr pCol = colEnt.UnmanagedObject;
            IntPtr pData = IntPtr.Add(pCol, OFF_COLUMN_DATA);

            var getLoc = Fn<Del_PtrThisPtr>(baseAddr, RVA_ColData_GetLocation);
            var getParams = Fn<Del_PtrThisPtr>(baseAddr, RVA_ColData_GetParameters);
            var getShape = Fn<Del_IntThis>(baseAddr, RVA_ColData_GetSectionShape);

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
            double? elevation)
        {
            if (colEnt == null) throw new ArgumentNullException("colEnt");
            IntPtr baseAddr = GetTchKernalBase();
            IntPtr pCol = colEnt.UnmanagedObject;
            if (pCol == IntPtr.Zero) throw new InvalidOperationException("Column UnmanagedObject is null.");
            IntPtr pData = IntPtr.Add(pCol, OFF_COLUMN_DATA);

            var getLoc = Fn<Del_PtrThisPtr>(baseAddr, RVA_ColData_GetLocation);
            var setLoc = Fn<Del_VoidThisPtr>(baseAddr, RVA_ColData_SetLocation);
            var getRot = Fn<Del_DoubleThis>(baseAddr, RVA_ColData_GetRotation);
            var getParams = Fn<Del_PtrThisPtr>(baseAddr, RVA_ColData_GetParameters);
            var setShape = Fn<Del_VoidThisInt>(baseAddr, RVA_ColData_SetSectionShape);
            var setOutline = Fn<Del_VoidThisPtr>(baseAddr, RVA_ColData_SetOutlinePoly);
            var setHeight = Fn<Del_VoidThisDouble>(baseAddr, RVA_ColData_SetHeight);
            var setElev = Fn<Del_VoidThisDouble>(baseAddr, RVA_ColData_SetElevation);
            var setSecB = Fn<Del_VoidThisDouble>(baseAddr, RVA_Col_SetSecParaB);
            var setSecH = Fn<Del_VoidThisDouble>(baseAddr, RVA_Col_SetSecParaH);
            var updateWalls = Fn<Del_VoidThis>(baseAddr, RVA_Col_UpdateAssocWallGraphics);

            IntPtr bufLoc = AllocZeroed(32);
            IntPtr bufPar = AllocZeroed(32);
            try
            {
                getLoc(pData, bufLoc);
                getParams(pData, bufPar);
                double[] loc = ReadPoint3(bufLoc);
                double[] curPar = ReadPoint3(bufPar);
                double rot = getRot(pData);
                if (double.IsNaN(rot) || double.IsInfinity(rot)) rot = 0.0;

                double targetZ = elevation.HasValue ? elevation.Value : loc[2];

                bool wantCircle = diameter.HasValue && diameter.Value > 1.0 && !width.HasValue && !depth.HasValue;
                bool wantRect = width.HasValue || depth.HasValue;

                if (wantCircle)
                {
                    double dia = diameter.Value;
                    double rad = dia * 0.5;
                    IntPtr poly = AllocZeroed(512);
                    IntPtr circle = AllocZeroed(256);
                    IntPtr seg = AllocZeroed(256);
                    IntPtr centerBuf = AllocZeroed(32);
                    try
                    {
                        WritePoint3(centerBuf, loc[0], loc[1], targetZ);
                        Fn<Del_Ctor0>(baseAddr, RVA_Poly2D_Ctor)(poly);
                        Fn<Del_CircleCtor>(baseAddr, RVA_Circle_Ctor)(circle, centerBuf, rad);
                        Fn<Del_CtorInt>(baseAddr, RVA_CurveSeg_Ctor)(seg, 1);
                        Fn<Del_PtrThisPtr>(baseAddr, RVA_CurveSeg_AssignCircle)(seg, circle);
                        Fn<Del_VoidThisPtr>(baseAddr, RVA_CurveSeg_AsPoly2D)(seg, poly);

                        // SetSecParaB/H calls assertWriteEnabled(true, true)
                        setSecB(pCol, dia);
                        setSecH(pCol, dia);
                        setShape(pData, 2); // Circular
                        setOutline(pData, poly);
                        WritePoint3(bufLoc, loc[0], loc[1], targetZ);
                        setLoc(pData, bufLoc);
                    }
                    finally
                    {
                        try { Fn<Del_VoidThis>(baseAddr, RVA_CurveSeg_Dtor)(seg); } catch { }
                        try { Fn<Del_VoidThis>(baseAddr, RVA_Circle_Dtor)(circle); } catch { }
                        DestroyPoly2D(baseAddr, poly);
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

                    // CCW rectangle matching TGGeRectAngle::AsPoly2D:
                    // edge 0 (LowLeft -> LowRight) = Width along rot,
                    // edge 1 (LowRight -> UpRight) = Deep perpendicular to rot.
                    var corners = new List<Point2d>(4)
                    {
                        new Point2d(cx + (-hw * cos - (-hd) * sin), cy + (-hw * sin + (-hd) * cos)),
                        new Point2d(cx + ( hw * cos - (-hd) * sin), cy + ( hw * sin + (-hd) * cos)),
                        new Point2d(cx + ( hw * cos - ( hd) * sin), cy + ( hw * sin + ( hd) * cos)),
                        new Point2d(cx + (-hw * cos - ( hd) * sin), cy + (-hw * sin + ( hd) * cos))
                    };

                    IntPtr poly = CreateClosedPoly2D(baseAddr, corners, targetZ);
                    try
                    {
                        // SetSecParaB/H calls assertWriteEnabled(true, true) on TDbColumn
                        setSecB(pCol, w);
                        setSecH(pCol, d);
                        setShape(pData, 1); // Rectangular
                        setOutline(pData, poly);
                        WritePoint3(bufLoc, cx, cy, targetZ);
                        setLoc(pData, bufLoc);
                    }
                    finally
                    {
                        DestroyPoly2D(baseAddr, poly);
                    }
                }

                if (height.HasValue && height.Value > 0)
                {
                    // Ensure write enabled if only height/elevation was changed
                    if (!wantRect && !wantCircle)
                        setSecB(pCol, curPar[0] > 1.0 ? curPar[0] : 400.0);
                    setHeight(pData, height.Value);
                }

                if (elevation.HasValue)
                {
                    if (!wantRect && !wantCircle && !height.HasValue)
                        setSecB(pCol, curPar[0] > 1.0 ? curPar[0] : 400.0);
                    setElev(pData, elevation.Value);
                    // Also keep outline Z synchronized with elevation
                    IntPtr pOutline = IntPtr.Add(pData, 0x28);
                    Fn<Del_VoidThisDouble>(baseAddr, RVA_PointList_SetElevation)(pOutline, elevation.Value);
                }

                try { colEnt.RecordGraphicsModified(true); } catch { }
                try { updateWalls(pCol); } catch { }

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
        // NATIVE TDbSlab & TDbSlopeRoof CREATION (ZERO Editor.Command!)
        // =========================================================================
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
                    ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static List<Point2d> ParsePoint2List(System.Collections.IList rawPts)
        {
            var pts = new List<Point2d>();
            foreach (object item in rawPts)
            {
                var p = item as Dictionary<string, object>;
                if (p == null) continue;
                pts.Add(new Point2d(JsonHelper.GetDouble(p, "x", 0), JsonHelper.GetDouble(p, "y", 0)));
            }
            // Remove duplicate closing point if caller repeated first point at end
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
            string layer = JsonHelper.GetString(args, "layer", kind == "roof" ? "ROOF" : "SLAB");
            short colorIdx = (short)JsonHelper.GetInt(args, "color", kind == "roof" ? 1 : 8);

            List<Point2d> outlinePts = ParsePoint2List(rawPts);
            if (outlinePts.Count < 3)
                throw new ArgumentException("points requires at least 3 {x,y} vertices.");

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                IntPtr baseAddr = GetTchKernalBase();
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

                        IntPtr outlinePoly = CreateClosedPoly2D(baseAddr, outlinePts, elevation);
                        try
                        {
                            if (kind == "roof" || kind == "sloperoof")
                            {
                                IntPtr pRoof = Fn<Del_Make0>(baseAddr, RVA_SlopeRoof_Make)();
                                if (pRoof == IntPtr.Zero)
                                    throw new InvalidOperationException("TDbSlopeRoof::make returned null.");

                                Entity ent = (Entity)RXObject.Create(pRoof, true);
                                ent.SetDatabaseDefaults(db);
                                ent.Layer = layer;
                                ms.AppendEntity(ent);
                                tr.AddNewlyCreatedDBObject(ent, true);

                                IntPtr pSlopeData = IntPtr.Add(pRoof, OFF_SLOPE_ROOF_DATA);
                                double slopeRad = slopeAngleDeg * Math.PI / 180.0;
                                Fn<Del_InitEqualSlope>(baseAddr, RVA_SlopeRoof_InitEqualSlope)(pSlopeData, outlinePoly, slopeRad);
                                Fn<Del_VoidThisDouble>(baseAddr, RVA_SlopeRoof_SetElevation)(pSlopeData, elevation);

                                if (eaves > 0)
                                {
                                    try
                                    {
                                        object comObj = ent.AcadObject;
                                        if (comObj != null)
                                        {
                                            comObj.GetType().InvokeMember(
                                                "EavesLen",
                                                System.Reflection.BindingFlags.SetProperty,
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
                                try
                                {
                                    Extents3d ext = ent.GeometricExtents;
                                    bbox = new Dictionary<string, object>
                                    {
                                        { "min", new[] { Math.Round(ext.MinPoint.X, 2), Math.Round(ext.MinPoint.Y, 2), Math.Round(ext.MinPoint.Z, 2) } },
                                        { "max", new[] { Math.Round(ext.MaxPoint.X, 2), Math.Round(ext.MaxPoint.Y, 2), Math.Round(ext.MaxPoint.Z, 2) } }
                                    };
                                }
                                catch { }
                            }
                            else
                            {
                                IntPtr pSlab = Fn<Del_Make0>(baseAddr, RVA_Slab_Make)();
                                if (pSlab == IntPtr.Zero)
                                    throw new InvalidOperationException("TDbSlab::make returned null.");

                                Entity ent = (Entity)RXObject.Create(pSlab, true);
                                ent.SetDatabaseDefaults(db);
                                ent.Layer = layer;
                                ms.AppendEntity(ent);
                                tr.AddNewlyCreatedDBObject(ent, true);

                                Fn<Del_VoidThisPtr>(baseAddr, RVA_Slab_SetOutline)(pSlab, outlinePoly);
                                Fn<Del_VoidThisDouble>(baseAddr, RVA_Slab_SetThickness)(pSlab, thickness);
                                Fn<Del_VoidThisDouble>(baseAddr, RVA_Slab_SetElevation)(pSlab, elevation);

                                if (rawHoles.Count > 0)
                                {
                                    var fnAddHole = Fn<Del_IntThisPtr>(baseAddr, RVA_Slab_AddHole);
                                    foreach (object holeObj in rawHoles)
                                    {
                                        var holeList = holeObj as System.Collections.IList;
                                        if (holeList == null) continue;
                                        var hPts = ParsePoint2List(holeList);
                                        if (hPts.Count < 3) continue;
                                        IntPtr hPoly = CreateClosedPoly2D(baseAddr, hPts, elevation);
                                        try
                                        {
                                            fnAddHole(pSlab, hPoly);
                                            holesAdded++;
                                        }
                                        finally
                                        {
                                            DestroyPoly2D(baseAddr, hPoly);
                                        }
                                    }
                                }

                                try { ent.RecordGraphicsModified(true); } catch { }
                                createdHandle = ent.Handle.ToString();
                                createdClass = ent.GetRXClass().Name;
                                try
                                {
                                    Extents3d ext = ent.GeometricExtents;
                                    bbox = new Dictionary<string, object>
                                    {
                                        { "min", new[] { Math.Round(ext.MinPoint.X, 2), Math.Round(ext.MinPoint.Y, 2), Math.Round(ext.MinPoint.Z, 2) } },
                                        { "max", new[] { Math.Round(ext.MaxPoint.X, 2), Math.Round(ext.MaxPoint.Y, 2), Math.Round(ext.MaxPoint.Z, 2) } }
                                    };
                                }
                                catch { }
                            }
                        }
                        finally
                        {
                            DestroyPoly2D(baseAddr, outlinePoly);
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
                    { "method", "native_direct_make" },
                    { "created", new object[] { rec } },
                    { "notes", notes }
                };
            }, 30000);
        }
        // =========================================================================
        // 3. NATIVE TDbOpening CONFIGURATION (Window / Door / WallHole / Quadrant)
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
                case "door": case "门": case "普通门": case "door_single": return 0;
                case "window": case "win": case "窗": case "普通窗": return 1;
                case "hole": case "wallhole": case "墙洞": case "洞": case "洞口": return 2;
                case "arc_window": case "弧窗": return 3;
                case "bay_window": case "凸窗": return 4;
                case "band_window": case "带型窗": return 5;
                case "door_win": case "门连窗": return 6;
                case "two_door": case "子母门": return 7;
                case "group": case "组合门窗": return 8;
                default: return null;
            }
        }

        public static bool TryGetOpeningLocation(Entity openingEnt, out Point3d loc)
        {
            loc = Point3d.Origin;
            if (openingEnt == null) return false;
            IntPtr p = openingEnt.UnmanagedObject;
            if (p == IntPtr.Zero) return false;
            try
            {
                double[] xyz = new double[3];
                Marshal.Copy(IntPtr.Add(p, OFF_OPENING_LOC), xyz, 0, 3);
                if (double.IsNaN(xyz[0]) || double.IsInfinity(xyz[0])) return false;
                loc = new Point3d(xyz[0], xyz[1], xyz[2]);
                return true;
            }
            catch { return false; }
        }

        public static double GetOpeningRotation(Entity openingEnt)
        {
            if (openingEnt == null) return 0.0;
            IntPtr p = openingEnt.UnmanagedObject;
            if (p == IntPtr.Zero) return 0.0;
            try
            {
                double[] r = new double[1];
                Marshal.Copy(IntPtr.Add(p, OFF_OPENING_ROT), r, 0, 1);
                return double.IsNaN(r[0]) ? 0.0 : r[0];
            }
            catch { return 0.0; }
        }

        public static void ConfigureOpeningNative(
            Entity openingEnt,
            int? openingKind,
            int? quadrant,
            bool clearStyle2d,
            bool clearStyle3d)
        {
            if (openingEnt == null) throw new ArgumentNullException("openingEnt");
            IntPtr baseAddr = GetTchKernalBase();
            IntPtr pEnt = openingEnt.UnmanagedObject;
            if (pEnt == IntPtr.Zero)
                throw new InvalidOperationException("TDbOpening UnmanagedObject is null");

            if (openingKind.HasValue)
            {
                Fn<Del_VoidThisInt>(baseAddr, RVA_Opening_SetKind)(pEnt, openingKind.Value);
            }
            if (quadrant.HasValue)
            {
                IntPtr pData = IntPtr.Add(pEnt, OFF_OPENING_DATA);
                Fn<Del_VoidThisByte>(baseAddr, RVA_OpeningData_SetQuadrant)(pData, (byte)(quadrant.Value & 3));
            }
            if (clearStyle2d)
            {
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, OFF_OPENING_STYLE2D), IntPtr.Zero);
            }
            if (clearStyle3d)
            {
                Marshal.WriteIntPtr(IntPtr.Add(pEnt, OFF_OPENING_STYLE3D), IntPtr.Zero);
            }
            try { openingEnt.RecordGraphicsModified(true); } catch { }
        }
    }
}
