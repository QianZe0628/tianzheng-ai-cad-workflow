// WallOpeningBinder.cs
// ---------------------------------------------------------------------------
// Bind floating TDbOpening clones onto their host TDbWall.
//
// A cloned TDbOpening carries geometry only: the wall does not know about it,
// so no hole is cut and the opening renders floating in space. Tianzheng
// provides the missing link through two exported member functions inside
// tch_kernal.arx:
//
//   TDbWall::AddOpeningId(AcDbObjectId)                RVA 0x1A5860
//   TDbOpening::AddLinkOpeningId(AcDbObjectId)         RVA 0x2C8850
//   TDbWall::CanInsertOpening(pt,d,d,d,OpeningKind)    RVA 0x1A7660  (probe only)
//
// Both are __thiscall member functions. On x64 there is a single calling
// convention, so `this` is simply the first argument: a function pointer typed
// as delegate(IntPtr self, AcDbObjectId id) calls them correctly.
//
// The RVAs are per-build. They are resolved against the loaded module base of
// tch_kernal.arx (NOT the HMODULE, which differs from the image base).
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace TianzhengNativePlugin
{
    public static class WallOpeningBinder
    {
        // ---- per-build RVAs (sys24x64 / T30 V1.0) --------------------------
        private const int RVA_AddOpeningId = 0x1A5860;
        private const int RVA_AddLinkOpeningId = 0x2C8850;
        private const int RVA_CanInsertOpening_Pt = 0x1A7660;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_AddOpeningId(IntPtr self, IntPtr id);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_AddLinkOpeningId(IntPtr self, IntPtr id);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr h, IntPtr addr,
            byte[] buf, IntPtr size, out IntPtr read);

        private const int PROCESS_QUERY_INFORMATION = 0x0400;
        private const int PROCESS_VM_READ = 0x0010;

        /// <summary>
        /// HMODULE != image base. Walk the module list to get the real load base
        /// so that RVA + base lands on the function.
        /// </summary>
        private static IntPtr GetModuleImageBase(string moduleName)
        {
            try
            {
                Process p = Process.GetCurrentProcess();
                foreach (ProcessModule m in p.Modules)
                {
                    if (string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                        return m.BaseAddress;
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        /// <summary>Extract the raw AcDbObjectId bits (the struct is a single pointer).</summary>
        private static IntPtr IdToPtr(ObjectId id)
        {
            // AcDbObjectId is a single pointer-sized handle. Box it, read the field.
            byte[] raw = new byte[IntPtr.Size];
            IntPtr addr = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.StructureToPtr(id, addr, false);
                Marshal.Copy(addr, raw, 0, IntPtr.Size);
            }
            finally
            {
                Marshal.FreeHGlobal(addr);
            }
            if (IntPtr.Size == 8)
                return (IntPtr)BitConverter.ToInt64(raw, 0);
            return (IntPtr)BitConverter.ToInt32(raw, 0);
        }

        /// <summary>Open the entity for write and get its raw native pointer.</summary>
        private static IntPtr EntityPointer(Transaction tr, ObjectId id)
        {
            DBObject obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
            if (obj == null) return IntPtr.Zero;
            return obj.UnmanagedObject;
        }

        private sealed class Seg
        {
            public ObjectId Id;
            public double X1, Y1, X2, Y2;
        }

        private sealed class Op
        {
            public ObjectId Id;
            public double Cx, Cy;
        }

        /// <summary>
        /// Tianzheng openings frequently report no GeometricExtents. Resolve the
        /// centre from grip points instead.
        /// </summary>
        private static bool TryOpeningCentre(Entity e, out double cx, out double cy)
        {
            cx = cy = 0;
            Point3d loc;
            if (NativeTianzhengOps.TryGetOpeningLocation(e, out loc))
            {
                cx = loc.X;
                cy = loc.Y;
                return true;
            }
            double a, b, c, d;
            if (TryExtents(e, out a, out b, out c, out d))
            {
                cx = (a + c) / 2.0;
                cy = (b + d) / 2.0;
                return true;
            }
            try
            {
                Point3dCollection gp = new Point3dCollection();
                IntegerCollection osnaps = new IntegerCollection();
                IntegerCollection geomIds = new IntegerCollection();
                e.GetGripPoints(gp, osnaps, geomIds);
                if (gp.Count > 0)
                {
                    double sx = 0, sy = 0;
                    for (int i = 0; i < gp.Count; i++) { sx += gp[i].X; sy += gp[i].Y; }
                    cx = sx / gp.Count;
                    cy = sy / gp.Count;
                    if (Math.Abs(cx) > 0.01 || Math.Abs(cy) > 0.01) return true;
                }
            }
            catch { }
            return false;
        }
        private static bool TryExtents(Entity e, out double minx, out double miny,
                                       out double maxx, out double maxy)
        {
            minx = miny = maxx = maxy = 0;
            try
            {
                Extents3d ext = e.GeometricExtents;
                minx = ext.MinPoint.X; miny = ext.MinPoint.Y;
                maxx = ext.MaxPoint.X; maxy = ext.MaxPoint.Y;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Bind every opening in model space to the nearest wall segment whose
        /// axis passes through it. Returns a summary dictionary.
        /// </summary>
        public static Dictionary<string, object> Bind(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            double tol = JsonHelper.GetDouble(args, "tolerance", 260.0);
            bool dryRun = JsonHelper.GetBool(args, "dry_run", false);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                IntPtr hMod = GetModuleHandle("tch_kernal.arx");
                if (hMod == IntPtr.Zero)
                    throw new InvalidOperationException("tch_kernal.arx is not loaded (is Tianzheng running?)");

                IntPtr baseAddr = GetModuleImageBase("tch_kernal.arx");
                if (baseAddr == IntPtr.Zero)
                    throw new InvalidOperationException("cannot resolve tch_kernal.arx image base");

                IntPtr pAddOpening = baseAddr + RVA_AddOpeningId;
                IntPtr pAddLink = baseAddr + RVA_AddLinkOpeningId;

                Del_AddOpeningId fnAddOpening = (Del_AddOpeningId)Marshal.GetDelegateForFunctionPointer(
                    pAddOpening, typeof(Del_AddOpeningId));
                Del_AddLinkOpeningId fnAddLink = (Del_AddLinkOpeningId)Marshal.GetDelegateForFunctionPointer(
                    pAddLink, typeof(Del_AddLinkOpeningId));

                var walls = new List<Seg>();
                var openings = new List<Op>();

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
                    if (doc == null)
                        throw new InvalidOperationException("No active AutoCAD document.");
                    docLock = doc.LockDocument();
                    db = doc.Database;
                }

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(
                            bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                        foreach (ObjectId id in ms)
                        {
                            if (id.IsErased) continue;
                            Entity e = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                            if (e == null) continue;
                            string cls = e.GetRXClass().Name;

                            if (cls.IndexOf("TDbWall", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                double a, b, c, d;
                                if (!TryExtents(e, out a, out b, out c, out d)) continue;
                                var s = new Seg { Id = id };
                                double dx = c - a, dy = d - b;
                                if (dx >= dy)
                                {
                                    s.X1 = a; s.Y1 = (b + d) / 2.0;
                                    s.X2 = c; s.Y2 = s.Y1;
                                }
                                else
                                {
                                    s.X1 = (a + c) / 2.0; s.Y1 = b;
                                    s.X2 = s.X1; s.Y2 = d;
                                }
                                walls.Add(s);
                            }
                            else if (cls.IndexOf("TDbOpening", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                     cls.IndexOf("Detail", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                double cx, cy;
                                if (!TryOpeningCentre(e, out cx, out cy)) continue;
                                openings.Add(new Op { Id = id, Cx = cx, Cy = cy });
                            }
                        }

                        var notes = new List<string>();
                        int bound = 0, failed = 0, skipped = 0;
                        var details = new List<Dictionary<string, object>>();

                        foreach (Op o in openings)
                        {
                            double best = double.MaxValue;
                            int bestIdx = -1;
                            for (int j = 0; j < walls.Count; j++)
                            {
                                Seg w = walls[j];
                                double vx = w.X2 - w.X1, vy = w.Y2 - w.Y1;
                                double wx = o.Cx - w.X1, wy = o.Cy - w.Y1;
                                double len2 = vx * vx + vy * vy;
                                double t = len2 > 1e-9 ? (wx * vx + wy * vy) / len2 : 0.0;
                                if (t < -0.02 || t > 1.02) continue;
                                if (t < 0) t = 0;
                                if (t > 1) t = 1;
                                double px = w.X1 + t * vx, py = w.Y1 + t * vy;
                                double dist = Math.Sqrt((o.Cx - px) * (o.Cx - px) + (o.Cy - py) * (o.Cy - py));
                                if (dist < best) { best = dist; bestIdx = j; }
                            }

                            if (bestIdx < 0 || best > tol)
                            {
                                skipped++;
                                if (notes.Count < 8)
                                    notes.Add(string.Format("opening {0} has no wall within {1}mm (best={2:F1})",
                                        o.Id.Handle, tol, best == double.MaxValue ? -1 : best));
                                continue;
                            }

                            if (dryRun)
                            {
                                bound++;
                                if (details.Count < 12)
                                    details.Add(new Dictionary<string, object> {
                                        { "opening", o.Id.Handle.ToString() },
                                        { "wall", walls[bestIdx].Id.Handle.ToString() },
                                        { "dist", Math.Round(best, 2) }
                                    });
                                continue;
                            }

                            try
                            {
                                IntPtr pOp = EntityPointer(tr, o.Id);
                                IntPtr pWall = EntityPointer(tr, walls[bestIdx].Id);
                                if (pOp == IntPtr.Zero || pWall == IntPtr.Zero) { failed++; continue; }

                                IntPtr opIdPtr = IdToPtr(o.Id);
                                IntPtr wallIdPtr = IdToPtr(walls[bestIdx].Id);

                                int es1 = fnAddLink(pOp, wallIdPtr);     // opening -> wall
                                int es2 = fnAddOpening(pWall, opIdPtr);  // wall -> opening

                                if (es1 == 0 || es2 == 0)
                                {
                                    bound++;
                                    if (details.Count < 12)
                                        details.Add(new Dictionary<string, object> {
                                            { "opening", o.Id.Handle.ToString() },
                                            { "wall", walls[bestIdx].Id.Handle.ToString() },
                                            { "dist", Math.Round(best, 2) },
                                            { "es_link", es1 },
                                            { "es_add", es2 }
                                        });
                                }
                                else
                                {
                                    failed++;
                                    if (notes.Count < 8)
                                        notes.Add(string.Format("opening {0}: AddLink={1} AddOpeningId={2}",
                                            o.Id.Handle, es1, es2));
                                }
                            }
                            catch (Exception ex)
                            {
                                failed++;
                                if (notes.Count < 8) notes.Add(ex.Message);
                            }
                        }

                        if (!dryRun) tr.Commit();

                        return new Dictionary<string, object>
                        {
                            { "ok", bound > 0 || openings.Count == 0 },
                            { "mode", dryRun ? "dry_run" : "bound" },
                            { "walls", walls.Count },
                            { "openings", openings.Count },
                            { "bound", bound },
                            { "skipped_no_wall", skipped },
                            { "failed", failed },
                            { "tolerance", tol },
                            { "module_base", "0x" + baseAddr.ToInt64().ToString("X") },
                            { "details", details },
                            { "notes", notes }
                        };
                    }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (!string.IsNullOrWhiteSpace(sessionId) && prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }
            }, 30000);
        }
    }
}
