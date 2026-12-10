// WallOpeningBinder.cs
// ---------------------------------------------------------------------------
// Native wall-opening binder for Tianzheng TDbWall / TDbOpening entities.
//
// Calls Tianzheng's exported tch_kernal.arx methods dynamically by MSVC
// mangled name (zero hardcoded RVAs; works across R20-R25+ / T20 & T30):
//   - TDbOpening::GetLinkOpeningIdNum()      (idempotency check)
//   - TDbOpening::ResetLinkOpeningId()       (when force_rebind=true)
//   - TDbOpening::AddLinkOpeningId(wallId)   (opening -> wall link)
//   - TDbWall::AddOpeningId(openingId)       (wall -> opening cutout)
//   - TDbOpening::UpdateOwnerWallGraphic()   (refresh wall cut graphics)
//
// Improvements over v0.6:
//   1. Zero hardcoded RVAs or dead P/Invokes (delegates to TianzhengNativeResolver).
//   2. True wall centerline via GetGripPoints() -> supports diagonal/angled walls.
//   3. Vertical Z elevation span matching via TWallData::GetElevation/GetHeight
//      -> prevents cross-floor misbinding in multi-story assemblies.
//   4. Idempotent (skips already-bound openings unless force_rebind=true) &
//      strict bidirectional check (es1 == 0 && es2 == 0).
//   5. Uses ObjectId.OldIdPtr directly (zero per-opening Marshal.AllocHGlobal).
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace TianzhengNativePlugin
{
    public static class WallOpeningBinder
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_AddOpeningId(IntPtr self, IntPtr id);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_AddLinkOpeningId(IntPtr self, IntPtr id);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Del_GetLinkOpeningIdNum(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Del_VoidThis(IntPtr self);

        private sealed class WallSeg
        {
            public ObjectId Id;
            public double X1, Y1, X2, Y2;
            public double ZMin, ZMax;
            public bool HasZSpan;
        }

        private sealed class OpeningRec
        {
            public ObjectId Id;
            public double Cx, Cy, Cz;
            public bool HasZ;
        }

        private static bool TryExtents(Entity e, out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = minY = maxX = maxY = 0;
            try
            {
                Extents3d ext = e.GeometricExtents;
                if (ext.MaxPoint.X - ext.MinPoint.X > 1e-3 || ext.MaxPoint.Y - ext.MinPoint.Y > 1e-3)
                {
                    minX = ext.MinPoint.X; minY = ext.MinPoint.Y;
                    maxX = ext.MaxPoint.X; maxY = ext.MaxPoint.Y;
                    return true;
                }
            }
            catch { }
            try
            {
                if (e.Bounds.HasValue)
                {
                    Extents3d ext = e.Bounds.Value;
                    minX = ext.MinPoint.X; minY = ext.MinPoint.Y;
                    maxX = ext.MaxPoint.X; maxY = ext.MaxPoint.Y;
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Extract exact wall axis endpoints (works for BOTH orthogonal AND angled/diagonal walls!)
        /// using the farthest grip-point pair from TDbWall.GetGripPoints, falling back to AABB only
        /// if grip points are unavailable.
        /// </summary>
        private static bool TryWallCenterline(Entity e, out WallSeg seg)
        {
            seg = new WallSeg { Id = e.ObjectId };
            double zMin, zMax;
            if (NativeTianzhengOps.TryGetWallVerticalSpan(e, out zMin, out zMax))
            {
                seg.ZMin = zMin;
                seg.ZMax = zMax;
                seg.HasZSpan = true;
            }

            try
            {
                var grips = new Point3dCollection();
                e.GetGripPoints(grips, new IntegerCollection(), new IntegerCollection());
                if (grips.Count >= 2)
                {
                    int idxA = 0, idxB = 1;
                    double bestDist2 = -1.0;
                    for (int i = 0; i < grips.Count; i++)
                    {
                        for (int j = i + 1; j < grips.Count; j++)
                        {
                            double dx = grips[j].X - grips[i].X;
                            double dy = grips[j].Y - grips[i].Y;
                            double d2 = dx * dx + dy * dy;
                            if (d2 > bestDist2)
                            {
                                bestDist2 = d2;
                                idxA = i;
                                idxB = j;
                            }
                        }
                    }
                    if (bestDist2 > 1.0)
                    {
                        seg.X1 = grips[idxA].X;
                        seg.Y1 = grips[idxA].Y;
                        seg.X2 = grips[idxB].X;
                        seg.Y2 = grips[idxB].Y;
                        if (!seg.HasZSpan)
                        {
                            double gz = Math.Min(grips[idxA].Z, grips[idxB].Z);
                            seg.ZMin = gz;
                            seg.ZMax = gz + 4000.0;
                            seg.HasZSpan = true;
                        }
                        return true;
                    }
                }
            }
            catch { }

            // Fallback: AABB centerline (orthogonal walls only)
            double a, b, c, d;
            if (!TryExtents(e, out a, out b, out c, out d)) return false;
            double ex = c - a, ey = d - b;
            if (ex >= ey)
            {
                seg.X1 = a; seg.Y1 = (b + d) * 0.5;
                seg.X2 = c; seg.Y2 = seg.Y1;
            }
            else
            {
                seg.X1 = (a + c) * 0.5; seg.Y1 = b;
                seg.X2 = seg.X1; seg.Y2 = d;
            }
            return true;
        }

        private static bool TryOpeningCentre(Entity e, out double cx, out double cy, out double cz, out bool hasZ)
        {
            cx = cy = cz = 0;
            hasZ = false;
            Point3d loc;
            if (NativeTianzhengOps.TryGetOpeningLocation(e, out loc))
            {
                cx = loc.X;
                cy = loc.Y;
                cz = loc.Z;
                hasZ = true;
                return true;
            }
            try
            {
                Extents3d ext = e.GeometricExtents;
                cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5;
                cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5;
                cz = ext.MinPoint.Z;
                hasZ = true;
                if (Math.Abs(cx) > 0.01 || Math.Abs(cy) > 0.01) return true;
            }
            catch { }
            try
            {
                var gp = new Point3dCollection();
                e.GetGripPoints(gp, new IntegerCollection(), new IntegerCollection());
                if (gp.Count > 0)
                {
                    double sx = 0, sy = 0, sz = 0;
                    for (int i = 0; i < gp.Count; i++) { sx += gp[i].X; sy += gp[i].Y; sz += gp[i].Z; }
                    cx = sx / gp.Count;
                    cy = sy / gp.Count;
                    cz = sz / gp.Count;
                    hasZ = true;
                    if (Math.Abs(cx) > 0.01 || Math.Abs(cy) > 0.01) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// MCP tool: bind_openings_to_walls
        /// Args:
        ///   session_id   : optional Side-DB session id (empty -> active document)
        ///   tolerance    : max perpendicular distance (mm) from opening centre to wall axis (default 260)
        ///   z_margin     : vertical tolerance (mm) around wall [zMin, zMax] span (default 200)
        ///   dry_run      : if true, report planned bindings without mutating entities
        ///   force_rebind : if true, re-bind openings even when GetLinkOpeningIdNum() > 0
        /// </summary>
        public static Dictionary<string, object> Bind(Dictionary<string, object> args)
        {
            string sessionId = JsonHelper.GetString(args, "session_id", "");
            double tol = JsonHelper.GetDouble(args, "tolerance", 260.0);
            double zMargin = JsonHelper.GetDouble(args, "z_margin", 200.0);
            bool dryRun = JsonHelper.GetBool(args, "dry_run", false);
            bool forceRebind = JsonHelper.GetBool(args, "force_rebind", false);

            return (Dictionary<string, object>)CadDispatcher.InvokeOnIdle(() =>
            {
                var fnAddOpening = TianzhengNativeResolver.Resolve<Del_AddOpeningId>(
                    TianzhengNativeResolver.SYM_Wall_AddOpeningId);
                var fnAddLink = TianzhengNativeResolver.Resolve<Del_AddLinkOpeningId>(
                    TianzhengNativeResolver.SYM_Opening_AddLinkOpeningId);

                Del_GetLinkOpeningIdNum fnGetLinkNum;
                TianzhengNativeResolver.TryResolve<Del_GetLinkOpeningIdNum>(
                    TianzhengNativeResolver.SYM_Opening_GetLinkOpeningIdNum, out fnGetLinkNum);

                Del_VoidThis fnResetLink;
                TianzhengNativeResolver.TryResolve<Del_VoidThis>(
                    TianzhengNativeResolver.SYM_Opening_ResetLinkOpeningId, out fnResetLink);

                Del_VoidThis fnUpdateWallGfx;
                TianzhengNativeResolver.TryResolve<Del_VoidThis>(
                    TianzhengNativeResolver.SYM_Opening_UpdateOwnerWall, out fnUpdateWallGfx);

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

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        var walls = new List<WallSeg>();
                        var openings = new List<OpeningRec>();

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
                                WallSeg seg;
                                if (TryWallCenterline(e, out seg))
                                    walls.Add(seg);
                            }
                            else if (cls.IndexOf("TDbOpening", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                     cls.IndexOf("Detail", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                double cx, cy, cz;
                                bool hasZ;
                                if (TryOpeningCentre(e, out cx, out cy, out cz, out hasZ))
                                    openings.Add(new OpeningRec { Id = id, Cx = cx, Cy = cy, Cz = cz, HasZ = hasZ });
                            }
                        }

                        var notes = new List<string>();
                        int bound = 0, alreadyBound = 0, partial = 0, failed = 0, skipped = 0;
                        var details = new List<Dictionary<string, object>>();

                        foreach (OpeningRec o in openings)
                        {
                            double bestScore = double.MaxValue;
                            double bestDist = double.MaxValue;
                            int bestIdx = -1;

                            for (int j = 0; j < walls.Count; j++)
                            {
                                WallSeg w = walls[j];

                                // Multi-story Z elevation guard: opening must fall inside host wall's vertical span
                                if (o.HasZ && w.HasZSpan)
                                {
                                    if (o.Cz < w.ZMin - zMargin || o.Cz > w.ZMax - 50.0 + zMargin)
                                        continue;
                                }

                                double vx = w.X2 - w.X1, vy = w.Y2 - w.Y1;
                                double wx = o.Cx - w.X1, wy = o.Cy - w.Y1;
                                double len2 = vx * vx + vy * vy;
                                double t = len2 > 1e-9 ? (wx * vx + wy * vy) / len2 : 0.0;
                                if (t < -0.02 || t > 1.02) continue;
                                if (t < 0) t = 0;
                                if (t > 1) t = 1;
                                double px = w.X1 + t * vx, py = w.Y1 + t * vy;
                                double dist = Math.Sqrt((o.Cx - px) * (o.Cx - px) + (o.Cy - py) * (o.Cy - py));
                                if (dist > tol) continue;

                                // Prefer closest XY distance, tie-breaking by closest base Z
                                double zPenalty = (o.HasZ && w.HasZSpan) ? Math.Abs(o.Cz - w.ZMin) * 0.001 : 0.0;
                                double score = dist + zPenalty;
                                if (score < bestScore)
                                {
                                    bestScore = score;
                                    bestDist = dist;
                                    bestIdx = j;
                                }
                            }

                            if (bestIdx < 0)
                            {
                                skipped++;
                                if (notes.Count < 8)
                                    notes.Add(string.Format("opening {0} (z={1:F0}) has no matching wall within {2}mm",
                                        o.Id.Handle, o.Cz, tol));
                                continue;
                            }

                            if (dryRun)
                            {
                                bound++;
                                if (details.Count < 12)
                                    details.Add(new Dictionary<string, object> {
                                        { "opening", o.Id.Handle.ToString() },
                                        { "wall", walls[bestIdx].Id.Handle.ToString() },
                                        { "dist", Math.Round(bestDist, 2) },
                                        { "op_z", Math.Round(o.Cz, 1) },
                                        { "wall_z", new[] { Math.Round(walls[bestIdx].ZMin, 1), Math.Round(walls[bestIdx].ZMax, 1) } }
                                    });
                                continue;
                            }

                            try
                            {
                                Entity opEnt = tr.GetObject(o.Id, OpenMode.ForWrite, false, true) as Entity;
                                Entity wallEnt = tr.GetObject(walls[bestIdx].Id, OpenMode.ForWrite, false, true) as Entity;
                                if (opEnt == null || wallEnt == null) { failed++; continue; }

                                IntPtr pOp = opEnt.UnmanagedObject;
                                IntPtr pWall = wallEnt.UnmanagedObject;
                                if (pOp == IntPtr.Zero || pWall == IntPtr.Zero) { failed++; continue; }

                                // Idempotency check: skip already-linked openings unless force_rebind=true
                                if (fnGetLinkNum != null)
                                {
                                    int existingLinks = fnGetLinkNum(pOp);
                                    if (existingLinks > 0)
                                    {
                                        if (!forceRebind)
                                        {
                                            alreadyBound++;
                                            continue;
                                        }
                                        if (fnResetLink != null)
                                        {
                                            try { fnResetLink(pOp); } catch { }
                                        }
                                    }
                                }

                                IntPtr opIdPtr = o.Id.OldIdPtr;
                                IntPtr wallIdPtr = walls[bestIdx].Id.OldIdPtr;

                                int es1 = fnAddLink(pOp, wallIdPtr);     // opening -> wall
                                int es2 = fnAddOpening(pWall, opIdPtr);  // wall -> opening

                                if (es1 == 0 && es2 == 0)
                                {
                                    bound++;
                                    if (fnUpdateWallGfx != null) { try { fnUpdateWallGfx(pOp); } catch { } }
                                    try { opEnt.RecordGraphicsModified(true); } catch { }
                                    try { wallEnt.RecordGraphicsModified(true); } catch { }

                                    if (details.Count < 12)
                                        details.Add(new Dictionary<string, object> {
                                            { "opening", o.Id.Handle.ToString() },
                                            { "wall", walls[bestIdx].Id.Handle.ToString() },
                                            { "dist", Math.Round(bestDist, 2) },
                                            { "es_link", es1 },
                                            { "es_add", es2 }
                                        });
                                }
                                else if (es1 == 0 || es2 == 0)
                                {
                                    partial++;
                                    try { opEnt.RecordGraphicsModified(true); } catch { }
                                    try { wallEnt.RecordGraphicsModified(true); } catch { }
                                    if (notes.Count < 8)
                                        notes.Add(string.Format("partial bind opening {0} -> wall {1}: AddLink={2} AddOpeningId={3}",
                                            o.Id.Handle, walls[bestIdx].Id.Handle, es1, es2));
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
                            { "ok", failed == 0 && partial == 0 },
                            { "resolution_mode", "dynamic_pe_export_zero_rva" },
                            { "dry_run", dryRun },
                            { "force_rebind", forceRebind },
                            { "walls_found", walls.Count },
                            { "openings_found", openings.Count },
                            { "bound", bound },
                            { "already_bound", alreadyBound },
                            { "partial", partial },
                            { "skipped", skipped },
                            { "failed", failed },
                            { "sample_bindings", details },
                            { "notes", notes }
                        };
                    }
                }
                finally
                {
                    if (docLock != null) docLock.Dispose();
                    if (prevDb != null && !prevDb.IsDisposed)
                        HostApplicationServices.WorkingDatabase = prevDb;
                }
            }, 60000);
        }
    }
}
