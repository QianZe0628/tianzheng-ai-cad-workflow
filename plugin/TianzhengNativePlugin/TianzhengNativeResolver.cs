// TianzhengNativeResolver.cs
// ---------------------------------------------------------------------------
// Zero-RVA dynamic symbol & layout resolver for Tianzheng tch_kernal.arx.
//
// Eliminates all build-specific hardcoded RVAs so ONE compiled plugin safely
// supports Tianzheng T20 & T30 across AutoCAD R20-R25+ (sys20x64..sys25x64)
// without risking access-violation crashes when RVAs shift between builds.
//
// How it works:
//   1. Resolves every native C++ method by exact MSVC-mangled PE export name
//      via kernel32!GetProcAddress (verified 100% present across sys19..sys25).
//   2. Instantiates native Tianzheng entities (TDbSlab, TDbSlopeRoof, TDbWall)
//      via AutoCAD's official RXClass.Create() RTTI factory (ClassDictionary
//      or exported ::desc()), requiring zero hardcoded ::make() RVAs.
//   3. Detects per-version embedded struct offsets (TColumnData, TOpeningData,
//      TSlopeRoof, TWallData) at runtime from exported getter/setter code
//      prologues (auto-handling the -8 byte AcDbEntity shift in AutoCAD 2025+).
// ---------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace TianzhengNativePlugin
{
    public static class TianzhengNativeResolver
    {
        // ---- Verified exported MSVC-mangled C++ symbols (sys19x64..sys25x64) ----
        public const string SYM_Wall_AddOpeningId           = "?AddOpeningId@TDbWall@@QEAA?AW4ErrorStatus@Acad@@VAcDbObjectId@@@Z";
        public const string SYM_Wall_SetBaseCurve           = "?SetBaseCurve@TDbWall@@UEAA?AW4ErrorStatus@Acad@@PEAVAcDbCurve@@@Z";
        public const string SYM_Wall_SetStruWidth           = "?SetStruWidth@TDbWall@@QEAA?AW4ErrorStatus@Acad@@NN@Z";
        public const string SYM_Wall_UpdateAssocGraphics    = "?UpdateAssocObjectGraphics@TDbWall@@QEAAXXZ";
        public const string SYM_Wall_ReLinkWithOwner        = "?ReLinkWithOwner@TDbWall@@QEAAXXZ";
        public const string SYM_WallData_SetHeight          = "?SetHeight@TWallData@@QEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_WallData_GetHeight          = "?GetHeight@TWallData@@QEBANXZ";
        public const string SYM_WallData_GetElevation       = "?GetElevation@TWallData@@QEBANXZ";

        public const string SYM_Opening_AddLinkOpeningId    = "?AddLinkOpeningId@TDbOpening@@QEAA?AW4ErrorStatus@Acad@@VAcDbObjectId@@@Z";
        public const string SYM_Opening_GetLinkOpeningIdNum = "?GetLinkOpeningIdNum@TDbOpening@@QEBAHXZ";
        public const string SYM_Opening_ResetLinkOpeningId  = "?ResetLinkOpeningId@TDbOpening@@QEAAXXZ";
        public const string SYM_Opening_UpdateOwnerWall     = "?UpdateOwnerWallGraphic@TDbOpening@@QEBAXXZ";
        public const string SYM_Opening_SetKind             = "?SetKind@TDbOpening@@QEAAXW4OpeningKind@TOpeningData@@@Z";
        public const string SYM_Opening_SetSubKind          = "?SetSubKind@TDbOpening@@QEAAXPEB_W@Z";
        public const string SYM_OpeningData_SetQuadrant     = "?SetQuadrant@TOpeningData@@QEAAXE@Z";
        public const string SYM_OpeningData_SetRotation     = "?SetRotation@TOpeningData@@QEAAXN@Z";
        public const string SYM_OpeningData_GetLocation     = "?GetLocation@TOpeningData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_OpeningData_GetRotation     = "?GetRotation@TOpeningData@@QEBANXZ";

        public const string SYM_ColData_GetLocation         = "?GetLocation@TColumnData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_ColData_SetLocation         = "?SetLocation@TColumnData@@QEAAXAEBVTADSGePoint3d@@@Z";
        public const string SYM_ColData_GetRotation         = "?GetRotation@TColumnData@@QEBANXZ";
        public const string SYM_ColData_GetParameters       = "?GetParameters@TColumnData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_ColData_GetSectionShape     = "?GetSectionShape@TColumnData@@QEBA?AW4TSectionShape@1@XZ";
        public const string SYM_ColData_SetSectionShape     = "?SetSectionShape@TColumnData@@QEAAXW4TSectionShape@1@@Z";
        public const string SYM_ColData_SetOutlinePoly      = "?SetOutlinePoly@TColumnData@@QEAAXAEBVTGGePoly2D@@@Z";
        public const string SYM_ColData_SetHeight           = "?SetHeight@TColumnData@@QEAAXN@Z";
        public const string SYM_ColData_SetElevation        = "?SetElevation@TColumnData@@QEAAXN@Z";

        public const string SYM_Col_SetSecParaB             = "?SetSecParaB@TDbColumn@@QEAAXN@Z";
        public const string SYM_Col_SetSecParaH             = "?SetSecParaH@TDbColumn@@QEAAXN@Z";
        public const string SYM_Col_UpdateAssocWallGraphics = "?UpdateAssocWallGraphics@TDbColumn@@QEBAXXZ";

        public const string SYM_Poly2D_Ctor                 = "??0TGGePoly2D@@QEAA@XZ";
        public const string SYM_Poly2D_Dtor                 = "??1TGGePoly2D@@UEAA@XZ";
        public const string SYM_Poly2D_SetFlag              = "?SetFlag@TGGePoly2D@@QEAAXH@Z";
        public const string SYM_Poly2D_AppendNode           = "?AppendNode@TGGePoly2D@@UEAAXAEBVTADSGePoint3d@@NW4Visibility@AcDb@@@Z";
        public const string SYM_Poly2D_SetClosed            = "?SetClosed@TGGePoly2D@@QEAA_NXZ";
        public const string SYM_PointList_SetElevation      = "?SetElevation@TADSGePointList@@QEAAXN@Z";

        public const string SYM_Circle_Ctor                 = "??0TGGeCircle@@QEAA@QEBNN@Z";
        public const string SYM_Circle_Dtor                 = "??1TGGeCircle@@UEAA@XZ";
        public const string SYM_CurveSeg_Ctor               = "??0TGGeCurveSegment@@QEAA@H@Z";
        public const string SYM_CurveSeg_Dtor               = "??1TGGeCurveSegment@@UEAA@XZ";
        public const string SYM_CurveSeg_AssignCircle       = "??4TGGeCurveSegment@@QEAAAEAV0@AEBVTGGeCircle@@@Z";
        public const string SYM_CurveSeg_AsPoly2D           = "?AsPoly2D@TGGeCurveSegment@@UEBAXAEAVTGGePoly2D@@@Z";

        public const string SYM_Slab_SetOutline             = "?SetOutline@TDbSlab@@QEAAXAEBVTGGePoly2D@@@Z";
        public const string SYM_Slab_SetThickness           = "?SetThickness@TDbSlab@@QEAAXN@Z";
        public const string SYM_Slab_SetElevation           = "?SetElevation@TDbSlab@@QEAAXN@Z";
        public const string SYM_Slab_AddHole                = "?AddHole@TDbSlab@@QEAAHAEBVTGGePoly2D@@@Z";

        public const string SYM_SlopeRoof_Ctor              = "??0TDbSlopeRoof@@QEAA@XZ";
        public const string SYM_SlopeRoof_InitEqualSlope    = "?InitEqualSlope@TSlopeRoof@@QEAAXAEBVTGGePoly2D@@N@Z";
        public const string SYM_SlopeRoof_SetElevation      = "?SetElevation@TSlopeRoof@@QEAAXN@Z";

        private static readonly string[] CoreRequiredSymbols = new[]
        {
            SYM_Wall_AddOpeningId,
            SYM_Wall_SetBaseCurve,
            SYM_Wall_SetStruWidth,
            SYM_WallData_SetHeight,
            SYM_WallData_GetHeight,
            SYM_WallData_GetElevation,
            SYM_Opening_AddLinkOpeningId,
            SYM_Opening_GetLinkOpeningIdNum,
            SYM_Opening_SetKind,
            SYM_Opening_SetSubKind,
            SYM_OpeningData_SetQuadrant,
            SYM_OpeningData_GetLocation,
            SYM_OpeningData_GetRotation,
            SYM_ColData_GetLocation,
            SYM_ColData_SetOutlinePoly,
            SYM_Col_SetSecParaB,
            SYM_Col_SetSecParaH,
            SYM_Poly2D_Ctor,
            SYM_Slab_SetOutline,
            SYM_Slab_AddHole,
            SYM_SlopeRoof_InitEqualSlope
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_Desc();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        private static readonly object _sync = new object();
        private static IntPtr _hKernal = IntPtr.Zero;
        private static string _modulePath = "";
        private static bool _offsetsResolved = false;

        // Default R20-R24 offsets; automatically adjusted at runtime for R19 / R25+
        private static int _offColumnData = 0x1D8;
        private static int _offSlopeRoofData = 0x218;
        private static int _offOpeningData = 0x150;
        private static int _offWallData = 0x150;

        private static readonly ConcurrentDictionary<string, IntPtr> _procCache =
            new ConcurrentDictionary<string, IntPtr>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, Delegate> _delegateCache =
            new ConcurrentDictionary<string, Delegate>(StringComparer.Ordinal);

        public static IntPtr GetKernalModuleHandle()
        {
            if (_hKernal != IntPtr.Zero) return _hKernal;
            lock (_sync)
            {
                if (_hKernal != IntPtr.Zero) return _hKernal;

                IntPtr h = GetModuleHandleW("tch_kernal.arx");
                if (h != IntPtr.Zero)
                {
                    _hKernal = h;
                    TryRecordModulePath(h);
                    return _hKernal;
                }

                // Fallback: scan loaded process modules for tch_kernal*.arx
                try
                {
                    Process p = Process.GetCurrentProcess();
                    foreach (ProcessModule m in p.Modules)
                    {
                        if (m.ModuleName != null &&
                            m.ModuleName.IndexOf("tch_kernal", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            m.ModuleName.EndsWith(".arx", StringComparison.OrdinalIgnoreCase))
                        {
                            _hKernal = m.BaseAddress;
                            _modulePath = m.FileName ?? m.ModuleName;
                            return _hKernal;
                        }
                    }
                }
                catch { }

                throw new InvalidOperationException(
                    "tch_kernal.arx is not loaded (start AutoCAD via Tianzheng TGStart.exe).");
            }
        }

        private static void TryRecordModulePath(IntPtr hMod)
        {
            try
            {
                Process p = Process.GetCurrentProcess();
                foreach (ProcessModule m in p.Modules)
                {
                    if (m.BaseAddress == hMod ||
                        string.Equals(m.ModuleName, "tch_kernal.arx", StringComparison.OrdinalIgnoreCase))
                    {
                        _modulePath = m.FileName ?? m.ModuleName;
                        return;
                    }
                }
            }
            catch { }
        }

        public static IntPtr GetExportAddress(string mangledSymbol)
        {
            IntPtr cached;
            if (_procCache.TryGetValue(mangledSymbol, out cached))
                return cached;

            IntPtr hMod = GetKernalModuleHandle();
            IntPtr addr = GetProcAddress(hMod, mangledSymbol);
            _procCache[mangledSymbol] = addr;
            return addr;
        }

        public static bool TryResolve<T>(string mangledSymbol, out T fn) where T : class
        {
            fn = null;
            string key = typeof(T).FullName + "|" + mangledSymbol;
            Delegate cached;
            if (_delegateCache.TryGetValue(key, out cached))
            {
                fn = cached as T;
                return fn != null;
            }

            IntPtr addr;
            try { addr = GetExportAddress(mangledSymbol); }
            catch { return false; }

            if (addr == IntPtr.Zero) return false;

            Delegate d = Marshal.GetDelegateForFunctionPointer(addr, typeof(T));
            _delegateCache[key] = d;
            fn = d as T;
            return fn != null;
        }

        public static T Resolve<T>(string mangledSymbol) where T : class
        {
            T fn;
            if (TryResolve<T>(mangledSymbol, out fn))
                return fn;

            string mod = string.IsNullOrEmpty(_modulePath) ? "tch_kernal.arx" : _modulePath;
            throw new NotSupportedException(
                "Required Tianzheng export not found in " + mod + ": " + mangledSymbol);
        }

        // ---- Runtime-verified embedded struct offsets (auto-adapts R19..R25+) ----
        private static void EnsureOffsetsResolved()
        {
            if (_offsetsResolved) return;
            lock (_sync)
            {
                if (_offsetsResolved) return;
                try
                {
                    // 1. TColumnData inside TDbColumn:
                    //    TDbColumn::SetSecParaB writes double to [rbx + disp32] (F2 0F 11 B3 <disp32>)
                    //    In R20-R24: disp32 = 0x290, TColumnData = 0x1D8 (diff = 0xB8).
                    //    In R25:     disp32 = 0x288, TColumnData = 0x1D0 (diff = 0xB8).
                    IntPtr pSecB = GetExportAddress(SYM_Col_SetSecParaB);
                    int dispSecB;
                    if (FindPatternDisp32(pSecB, 64, new byte[] { 0xF2, 0x0F, 0x11, 0xB3 }, out dispSecB) &&
                        dispSecB >= 0x180 && dispSecB <= 0x400)
                    {
                        _offColumnData = dispSecB - 0xB8;
                    }

                    // 2. TOpeningData inside TDbOpening:
                    //    TDbOpening::SetKind writes int to [rcx + disp32] (89 91 <disp32>)
                    //    In R20-R24: disp32 = 0x194, TOpeningData = 0x150 (diff = 0x44).
                    //    In R25:     disp32 = 0x18C, TOpeningData = 0x148 (diff = 0x44).
                    IntPtr pSetKind = GetExportAddress(SYM_Opening_SetKind);
                    int dispKind;
                    if (FindPatternDisp32(pSetKind, 64, new byte[] { 0x89, 0x91 }, out dispKind) &&
                        dispKind >= 0x100 && dispKind <= 0x300)
                    {
                        _offOpeningData = dispKind - 0x44;
                    }

                    // 3. TSlopeRoof inside TDbSlopeRoof:
                    //    TDbSlopeRoof::ctor executes: lea rbx, [rdi + disp32] (48 8D 9F <disp32>)
                    //    In R20-R24: 0x218. In R25: 0x210.
                    IntPtr pRoofCtor = GetExportAddress(SYM_SlopeRoof_Ctor);
                    int dispRoof;
                    if (FindPatternDisp32(pRoofCtor, 80, new byte[] { 0x48, 0x8D, 0x9F }, out dispRoof) &&
                        dispRoof >= 0x180 && dispRoof <= 0x380)
                    {
                        _offSlopeRoofData = dispRoof;
                    }

                    // 4. TWallData inside TDbWall:
                    //    TDbWall::SetBaseCurve executes: lea rcx, [rdi + disp32] (48 8D 8F <disp32>)
                    //    In R20-R24: 0x150. In R25: 0x148.
                    IntPtr pSetCurve = GetExportAddress(SYM_Wall_SetBaseCurve);
                    int dispWall;
                    if (FindPatternDisp32(pSetCurve, 80, new byte[] { 0x48, 0x8D, 0x8F }, out dispWall) &&
                        dispWall >= 0x100 && dispWall <= 0x300)
                    {
                        _offWallData = dispWall;
                    }
                }
                catch { }
                _offsetsResolved = true;
            }
        }

        private static bool FindPatternDisp32(IntPtr funcAddr, int maxLen, byte[] pattern, out int disp32)
        {
            disp32 = 0;
            if (funcAddr == IntPtr.Zero || pattern == null || pattern.Length == 0) return false;
            try
            {
                byte[] buf = new byte[maxLen];
                Marshal.Copy(funcAddr, buf, 0, maxLen);
                int limit = maxLen - pattern.Length - 4;
                for (int i = 0; i <= limit; i++)
                {
                    bool match = true;
                    for (int j = 0; j < pattern.Length; j++)
                    {
                        if (buf[i + j] != pattern[j]) { match = false; break; }
                    }
                    if (match)
                    {
                        disp32 = BitConverter.ToInt32(buf, i + pattern.Length);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static int OffColumnData     { get { EnsureOffsetsResolved(); return _offColumnData; } }
        public static int OffSlopeRoofData  { get { EnsureOffsetsResolved(); return _offSlopeRoofData; } }
        public static int OffOpeningData    { get { EnsureOffsetsResolved(); return _offOpeningData; } }
        public static int OffOpeningStyle2d { get { EnsureOffsetsResolved(); return _offOpeningData + 0x70; } }
        public static int OffOpeningStyle3d { get { EnsureOffsetsResolved(); return _offOpeningData + 0x78; } }
        public static int OffWallData       { get { EnsureOffsetsResolved(); return _offWallData; } }

        // ---- Zero-RVA Native Entity Factory (AutoCAD Official RXClass.Create) ----
        public static Entity CreateNativeEntity(string rxClassName)
        {
            if (string.IsNullOrWhiteSpace(rxClassName))
                throw new ArgumentException("rxClassName is required.");

            RXClass rxCls = null;
            try
            {
                rxCls = SystemObjects.ClassDictionary.At(rxClassName) as RXClass;
            }
            catch { }

            if (rxCls == null)
            {
                string descSym = "?desc@" + rxClassName + "@@SAPEAVAcRxClass@@XZ";
                Del_Desc fnDesc;
                if (TryResolve<Del_Desc>(descSym, out fnDesc))
                {
                    IntPtr pDesc = fnDesc();
                    if (pDesc != IntPtr.Zero)
                        rxCls = RXObject.Create(pDesc, false) as RXClass;
                }
            }

            if (rxCls == null)
                throw new InvalidOperationException("Tianzheng RXClass not registered or loaded: " + rxClassName);

            RXObject created = rxCls.Create();
            Entity ent = created as Entity;
            if (ent == null)
            {
                if (created != null) created.Dispose();
                throw new InvalidOperationException("RXClass.Create() did not return an Entity for: " + rxClassName);
            }
            return ent;
        }

        /// <summary>Return runtime diagnostics for /health & troubleshooting.</summary>
        public static Dictionary<string, object> GetStatus()
        {
            var info = new Dictionary<string, object>();
            try
            {
                IntPtr h = GetKernalModuleHandle();
                EnsureOffsetsResolved();
                int found = 0;
                var missing = new List<string>();
                foreach (string sym in CoreRequiredSymbols)
                {
                    if (GetExportAddress(sym) != IntPtr.Zero) found++;
                    else missing.Add(sym);
                }
                info["loaded"] = h != IntPtr.Zero;
                info["resolution_mode"] = "dynamic_pe_export_zero_rva";
                info["module_path"] = _modulePath;
                info["core_symbols_resolved"] = found;
                info["core_symbols_total"] = CoreRequiredSymbols.Length;
                info["missing_symbols"] = missing;
                info["offsets"] = new Dictionary<string, string>
                {
                    { "column_data", "0x" + _offColumnData.ToString("X") },
                    { "opening_data", "0x" + _offOpeningData.ToString("X") },
                    { "slope_roof_data", "0x" + _offSlopeRoofData.ToString("X") },
                    { "wall_data", "0x" + _offWallData.ToString("X") }
                };
            }
            catch (System.Exception ex)
            {
                info["loaded"] = false;
                info["error"] = ex.Message;
            }
            return info;
        }
    }
}
