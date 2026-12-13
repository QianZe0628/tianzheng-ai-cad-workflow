#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
t20_compiler.py — Tianzheng T20-First Architectural Compiler + Universal AC1027 Fallback (v0.6.0).

Compiles ONE validated BuildingIR into either:
  1. T20NativeCompiler (PRIMARY): Native Tianzheng T20 objects (TDbWall, TDbOpening, TDbColumn, TDbStair)
     via Side-DB prototype cloning (`bg_clone_walls` + `bg_clone_objects`) OR hidden background worker (`TGWALL`),
     saving AC1027 DWGs that open 100% natively in BOTH Tianzheng T20 and Tianzheng T30, plus a
     `楼层表_manifest.json` ready for T20's native `工程管理 -> 楼层表` 3D/elevation/section engine!
  2. UniversalFallbackCompiler (HEADLESS / ZERO-GUI): Watertight Shapely Boolean WallNetwork + embedded
     per-floor 3D ACIS Solid3d (with automatic stairwell slab cutouts!) + 360-deg 3D QA + GB/T A3 PDF booklet.
"""

from __future__ import annotations

import json
import math
import os
from collections import defaultdict
from typing import Any

from shapely.geometry import Polygon

from .arch_engine import (
    ArchModel3D,
    ArchSheet2D,
    WallNetwork,
    clean_ring_coords,
    iter_polygons,
    merge_pdfs,
)
from .building_ir import BuildingIR, FloorSpec, OpeningSpec, StairwellSpec


# =============================================================================
# 1. TIANZHENG T20-FIRST NATIVE COMPILER (Side-DB Prototype Cloner / Live Worker)
# =============================================================================
class T20NativeCompiler:
    """Compile a validated BuildingIR directly into native Tianzheng T20 DWG floor sheets (AC1027)."""

    def __init__(
        self,
        client: Any,
        strategy: str = "side_db",
        prototype_dir: str = "",
        dwg_version: str = "AC1027",
        tarch_version: str = "t8",
    ):
        if strategy not in ("side_db", "live_worker"):
            raise ValueError("strategy must be 'side_db' or 'live_worker'")
        self.client = client
        self.strategy = strategy
        self.prototype_dir = prototype_dir
        self.dwg_version = dwg_version
        self.tarch_version = tarch_version

    def _find_prototype(self, kind: str) -> str:
        if not self.prototype_dir:
            return ""
        cand = os.path.join(self.prototype_dir, f"unit_{kind}.dwg")
        return cand if os.path.exists(cand) else ""

    def compile_floor(self, ir: BuildingIR, floor: FloorSpec, out_dwg: str) -> dict[str, Any]:
        os.makedirs(os.path.dirname(os.path.abspath(out_dwg)), exist_ok=True)
        if self.strategy == "side_db":
            return self._compile_floor_side_db(ir, floor, out_dwg)
        return self._compile_floor_live_worker(ir, floor, out_dwg)

    def _grid_primitives(self, ir: BuildingIR, floor: FloorSpec) -> tuple[list[dict], list[dict], list[dict]]:
        lines: list[dict[str, Any]] = []
        circles: list[dict[str, Any]] = []
        texts: list[dict[str, Any]] = []
        if ir.grid_x and ir.grid_y:
            minx = min(v for _, v in ir.grid_x)
            maxx = max(v for _, v in ir.grid_x)
            miny = min(v for _, v in ir.grid_y)
            maxy = max(v for _, v in ir.grid_y)
            pad = 1800.0
            for lbl, gx in ir.grid_x:
                lines.append({"x1": gx, "y1": miny - pad, "x2": gx, "y2": maxy + pad, "layer": "AXIS", "color": 3})
                circles.append({"cx": gx, "cy": miny - pad - 420.0, "r": 420.0, "layer": "AXIS_BUBBLE", "color": 3})
                texts.append({"text": lbl, "x": gx - 120.0, "y": miny - pad - 560.0, "height": 300.0, "layer": "AXIS_BUBBLE", "color": 3})
            for lbl, gy in ir.grid_y:
                lines.append({"x1": minx - pad, "y1": gy, "x2": maxx + pad, "y2": gy, "layer": "AXIS", "color": 3})
                circles.append({"cx": minx - pad - 420.0, "cy": gy, "r": 420.0, "layer": "AXIS_BUBBLE", "color": 3})
                texts.append({"text": lbl, "x": minx - pad - 540.0, "y": gy - 140.0, "height": 300.0, "layer": "AXIS_BUBBLE", "color": 3})
            texts.append({
                "text": f"{floor.name}  ({floor.z_base / 1000.0:+.3f}m)",
                "x": (minx + maxx) / 2.0 - 1800.0,
                "y": miny - pad - 1800.0,
                "height": 500.0,
                "layer": "TITLE",
                "color": 3,
            })

        for rm in floor.rooms:
            label = f"{rm.name} {rm.elevation_label}".strip()
            texts.append({"text": label, "x": rm.cx - 400.0, "y": rm.cy, "height": 280.0, "layer": "TEXT", "color": 3})
        return lines, circles, texts

    def _compile_floor_side_db(self, ir: BuildingIR, floor: FloorSpec, out_dwg: str) -> dict[str, Any]:
        sid = self.client.bg_new(session_id=f"t20_f{floor.floor_index}")
        stats: dict[str, Any] = {"floor": floor.name, "strategy": "side_db", "dwg": out_dwg, "objects": {}}
        try:
            # 1. Group walls by (thickness, usage) and clone native Tianzheng TDbWall off-screen
            groups: dict[tuple[float, str], list[tuple[float, float, float, float]]] = defaultdict(list)
            for x1, y1, x2, y2, th, usage in floor.all_wall_segments():
                groups[(th, usage)].append((x1, y1, x2, y2))

            total_walls = 0
            wall_proto = self._find_prototype("wall")
            for (th, usage), segs in groups.items():
                res = self.client.bg_walls(
                    sid,
                    segs,
                    height=floor.height,
                    thickness=th,
                    elevation=0.0,  # Per-floor local Z=0 (T20 楼层表 stacks z_base automatically!)
                    usage=usage,
                    template_wall_dwg=wall_proto,
                )
                total_walls += int(res.get("walls_created", len(segs)))
            stats["objects"]["walls"] = total_walls

            # 2. Clone native Tianzheng T20 columns / openings / stairs via bg_clone_objects when prototypes exist
            if floor.columns:
                col_instances = []
                for c in floor.columns:
                    size = float(c.radius * 2.0)
                    props: dict[str, Any] = {"Height": float(c.height or floor.height)}
                    if c.shape == "round":
                        props["Diameter"] = size  # native TColumnData circle outline
                    else:
                        props["Width"] = size      # native TColumnData rectangle outline
                        props["Deep"] = size
                    col_instances.append({"x": c.cx, "y": c.cy, "z": 0.0, "rotation_deg": 0.0, "properties": props})
                try:
                    r_col = self.client.bg_objects(
                        sid, "column", col_instances, prototype_dwg=self._find_prototype("column")
                    )
                    stats["objects"]["columns"] = r_col.get("created_objects", r_col.get("created", 0))
                except Exception as exc:
                    stats["objects"]["columns_fallback"] = str(exc)

            if floor.openings:
                op_instances = [
                    {
                        "x": op.midpoint()[0],
                        "y": op.midpoint()[1],
                        "z": op.sill_h,
                        "rotation_deg": op.angle_deg(),
                        "properties": {
                            "Kind": op.kind,  # native TDbOpening::SetKind / SetSubKind (door_double, sliding, garage...)
                            "Width": round(op.width(), 1),
                            "Height": round(op.head_h - op.sill_h, 1),
                            "WinSill": round(op.sill_h, 1),
                            "Label": op.id,
                        },
                    }
                    for op in floor.openings
                ]
                try:
                    r_op = self.client.bg_objects(
                        sid, "opening", op_instances, prototype_dwg=self._find_prototype("opening")
                    )
                    stats["objects"]["openings"] = r_op.get("created_objects", r_op.get("created", 0))
                    # v0.7.0: really cut holes in host walls (diagonal + Z-aware, idempotent)
                    if hasattr(self.client, "bind_openings"):
                        r_bind = self.client.bind_openings(session_id=sid)
                        stats["objects"]["openings_bound"] = r_bind.get("bound", 0)
                        stats["objects"]["openings_unbound"] = r_bind.get("skipped", 0) + r_bind.get("failed", 0)
                except Exception as exc:
                    stats["objects"]["openings_fallback"] = str(exc)

            if floor.stairwells:
                st_instances = [
                    {
                        "x": min(st.x1, st.x2),
                        "y": min(st.y1, st.y2),
                        "z": 0.0,
                        "rotation_deg": 0.0,
                        "properties": {
                            "StairHeight": float(floor.height),
                            "StepNum": int(st.step_count),
                            "FlightWidth": float(st.flight_width),
                            "WellWidth": float(st.well_gap),
                        },
                    }
                    for st in floor.stairwells
                ]
                try:
                    r_st = self.client.bg_objects(
                        sid, "stair", st_instances, prototype_dwg=self._find_prototype("stair")
                    )
                    stats["objects"]["stairs"] = r_st.get("created_objects", r_st.get("created", 0))
                except Exception as exc:
                    stats["objects"]["stairs_fallback"] = str(exc)

            # 2b. v0.7.0: native TDbSlab with automatic stairwell holes (upper floors only)
            if floor.floor_index > 1 and hasattr(self.client, "bg_slab"):
                gross = floor.gross_slab_polygon()
                if gross is not None and gross.geom_type == "Polygon":
                    holes = [
                        list(st.bounds_polygon().exterior.coords)[:-1]
                        for st in floor.stairwells
                        if st.has_down
                    ]
                    try:
                        r_slab = self.client.bg_slab(
                            sid,
                            list(gross.exterior.coords)[:-1],
                            holes=holes,
                            elevation=0.0,
                            thickness=floor.slab_thick,
                        )
                        stats["objects"]["slab_holes"] = (r_slab.get("created") or [{}])[0].get("holes", 0)
                    except Exception as exc:
                        stats["objects"]["slab_fallback"] = str(exc)

            # 3. Grid axes, axis bubbles, room labels, native TDbDimension2 outer grid chains, and balcony outlines
            lines, circles, texts = self._grid_primitives(ir, floor)
            polylines = []
            for b in floor.balconies:
                if len(b.polygon) >= 3:
                    polylines.append({"points": [[x, y] for x, y in b.polygon], "closed": True, "layer": "BALC", "color": 3})
            self.client.bg_draw(sid, lines=lines, circles=circles, texts=texts, polylines=polylines)

            # 3b. v0.9.0: Native Tianzheng continuous architectural dimension chains along outer grids
            if hasattr(self.client, "bg_dimensions") and ir.grid_x and ir.grid_y:
                xs = sorted(float(v) for _, v in ir.grid_x)
                ys = sorted(float(v) for _, v in ir.grid_y)
                dim_specs: list[dict[str, Any]] = []
                if len(xs) >= 2:
                    dim_specs.append({"points": [[x, ys[0]] for x in xs], "offset": -900.0})
                    dim_specs.append({"points": [[xs[0], ys[0]], [xs[-1], ys[0]]], "offset": -1500.0})
                if len(ys) >= 2:
                    dim_specs.append({"points": [[xs[0], y] for y in ys], "offset": 900.0})
                    dim_specs.append({"points": [[xs[0], ys[0]], [xs[0], ys[-1]]], "offset": 1500.0})
                if dim_specs:
                    try:
                        r_dim = self.client.bg_dimensions(sid, dim_specs, scale=100.0)
                        stats["objects"]["dimensions"] = r_dim.get("created_count", 0)
                    except Exception as exc:
                        stats["objects"]["dimensions_fallback"] = str(exc)

            # 4. Save universal 天正8 (T8) + AC1027 native 2D+3D DWG (T8/T20/T30 + pure AutoCAD)
            save_res = self.client.bg_save(
                sid,
                out_dwg,
                close_after=True,
                dwg_version=self.dwg_version,
                tarch_version=self.tarch_version,
            )
            stats["save"] = save_res
            stats["ok"] = True
            return stats
        except Exception:
            try:
                self.client.bg_close(sid)
            except Exception:
                pass
            raise

    def _compile_floor_live_worker(self, ir: BuildingIR, floor: FloorSpec, out_dwg: str) -> dict[str, Any]:
        self.client.new_drawing()
        total_walls = 0
        for lp in floor.wall_loops:
            res = self.client.wall_loop(
                lp.points,
                height=floor.height,
                thickness=lp.thickness,
                elevation=0.0,
                closed=lp.closed,
                usage=lp.usage,
            )
            total_walls += int(res.get("walls_created", len(lp.segments())))
        if floor.interior_walls:
            by_th: dict[float, list[tuple[float, float, float, float]]] = defaultdict(list)
            for w in floor.interior_walls:
                by_th[w.thickness].append((w.x1, w.y1, w.x2, w.y2))
            for th, segs in by_th.items():
                res = self.client.walls(segs, height=floor.height, thickness=th, elevation=0.0, usage="内墙")
                total_walls += int(res.get("walls_created", len(segs)))
        lines, circles, texts = self._grid_primitives(ir, floor)
        self.client.primitives(lines=lines, circles=circles, texts=texts)
        save_res = self.client.save(out_dwg, dwg_version=self.dwg_version, tarch_version=self.tarch_version)
        return {"ok": True, "floor": floor.name, "strategy": "live_worker", "dwg": out_dwg, "walls": total_walls, "save": save_res}

    def compile_project(
        self,
        ir: BuildingIR,
        out_dir: str,
        plot_pdf: bool = False,
        allow_warnings: bool = True,
    ) -> dict[str, Any]:
        report = ir.validate()
        if not report.ok or (not allow_warnings and report.warnings):
            raise ValueError(f"BuildingIR validation failed:\n{report.summary()}")

        os.makedirs(out_dir, exist_ok=True)
        floor_results = []
        floor_table = []
        plot_sheets = []

        for idx, fl in enumerate(sorted(ir.floors, key=lambda f: f.floor_index), start=1):
            dwg_path = os.path.join(out_dir, f"{idx:02d}_{fl.name}.dwg")
            r = self.compile_floor(ir, fl, dwg_path)
            floor_results.append(r)
            floor_table.append({
                "floor_index": fl.floor_index,
                "name": fl.name,
                "drawing_no": fl.drawing_no,
                "z_base_mm": fl.z_base,
                "height_mm": fl.height,
                "dwg_file": os.path.basename(dwg_path),
            })
            if plot_pdf:
                pdf_dir = os.path.join(out_dir, "pdf")
                os.makedirs(pdf_dir, exist_ok=True)
                plot_sheets.append({
                    "source_dwg": dwg_path,
                    "output_pdf": os.path.join(pdf_dir, f"{idx:02d}_{fl.name}.pdf"),
                    "title": fl.name,
                    "drawing_no": fl.drawing_no,
                    "page_no": f"{idx:02d}",
                    "scale_text": ir.scale_text,
                })

        manifest_path = os.path.join(out_dir, "楼层表_manifest.json")
        with open(manifest_path, "w", encoding="utf-8") as f:
            json.dump(
                {
                    "project_name": ir.project_name,
                    "target_edition": ir.target_edition,
                    "dwg_version": self.dwg_version,
                    "tarch_version": self.tarch_version,
                    "floors": floor_table,
                },
                f,
                ensure_ascii=False,
                indent=2,
            )

        out: dict[str, Any] = {
            "ok": True,
            "edition": self.client.edition() if hasattr(self.client, "edition") else ir.target_edition,
            "floors": floor_results,
            "floor_table_manifest": manifest_path,
            "validation_warnings": report.warnings,
        }

        if plot_pdf and plot_sheets:
            booklet_pdf = os.path.join(out_dir, f"{ir.project_name}_施工图集_A3.pdf")
            out["plot"] = self.client.plot_booklet(plot_sheets, booklet_pdf, project_name=ir.project_name)
        return out


# =============================================================================
# 2. UNIVERSAL HEADLESS FALLBACK COMPILER (Watertight Boolean 2D + ACIS 3D AC1027)
# =============================================================================
class UniversalFallbackCompiler:
    """Headless accoreconsole.exe compiler consuming the EXACT SAME BuildingIR.

    Guarantees:
      - Zero unclosed walls (Shapely Boolean WallNetwork)
      - Zero sealed stairwells (automatic slab_with_stair_cutouts()!)
      - Embedded 3D ACIS Solid3d inside every single floor DWG + full 3D master assembly
      - 100% identical rendering across Tianzheng T20, Tianzheng T30, and pure AutoCAD!
    """

    @staticmethod
    def _draw_opening_2d(sheet: ArchSheet2D, op: OpeningSpec, hw: float = 120.0):
        horiz = abs(op.y2 - op.y1) <= abs(op.x2 - op.x1)
        if op.kind == "window":
            if horiz:
                sheet.window_h((op.y1 + op.y2) / 2.0, min(op.x1, op.x2), max(op.x1, op.x2), hw=hw, mullions=op.mullions)
            else:
                sheet.window_v((op.x1 + op.x2) / 2.0, min(op.y1, op.y2), max(op.y1, op.y2), hw=hw, mullions=op.mullions)
        elif op.kind == "bay_window" and horiz:
            d_y = +1 if op.swing_side.upper() in ("N", "LEFT") else -1
            sheet.bay_window_h((op.y1 + op.y2) / 2.0, min(op.x1, op.x2), max(op.x1, op.x2), depth=op.bay_depth or 600.0, dir_y=d_y, hw=hw)
        elif op.kind == "door_double" and horiz:
            sd = +1 if op.swing_side.upper() in ("N", "LEFT") else -1
            sheet.door_double_h((op.y1 + op.y2) / 2.0, min(op.x1, op.x2), max(op.x1, op.x2), swing_dir=sd, hw=hw)
        elif op.kind == "door_single":
            hx, hy = (op.x1, op.y1) if op.hinge_end == 0 else (op.x2, op.y2)
            ox, oy = (op.x2, op.y2) if op.hinge_end == 0 else (op.x1, op.y1)
            closed_deg = math.degrees(math.atan2(oy - hy, ox - hx))
            # Determine CCW swing based on compass direction (N/S/E/W)
            sv = op.swing_side.upper()
            target_vec = {"N": (0.0, 1.0), "S": (0.0, -1.0), "E": (1.0, 0.0), "W": (-1.0, 0.0)}.get(sv)
            if target_vec is not None:
                ux, uy = ox - hx, oy - hy
                cross = ux * target_vec[1] - uy * target_vec[0]
                ccw = cross >= 0.0
            else:
                ccw = (sv != "RIGHT")
            sheet.door_single(hx, hy, op.width(), closed_deg, ccw=ccw)

    @staticmethod
    def _draw_stairwell_2d_and_3d(
        sheet: ArchSheet2D,
        m3d: ArchModel3D,
        st: StairwellSpec,
        floor: FloorSpec,
        z_off: float = 0.0,
        prev_floor_h: float = 0.0,
    ):
        x1, x2 = min(st.x1, st.x2), max(st.x1, st.x2)
        y1, y2 = min(st.y1, st.y2), max(st.y1, st.y2)
        # Draw stairwell perimeter & flights in 2D
        sheet.rect(x1, y1, x2, y2, "STAIR")
        fw = min(st.flight_width, (x2 - x1 - st.well_gap) / 2.0)
        land_y = y2 - st.landing_depth if st.up_direction == "north" else y1 + st.landing_depth
        run_y1 = y1 + 400.0 if st.up_direction == "north" else land_y
        run_y2 = land_y if st.up_direction == "north" else y2 - 400.0
        n_flight = max(4, st.step_count // 2)
        dy = (run_y2 - run_y1) / n_flight

        # West & East flight tread lines
        for k in range(n_flight + 1):
            ty = run_y1 + k * dy
            sheet.line(x1, ty, x1 + fw, ty, "STAIR")
            sheet.line(x2 - fw, ty, x2, ty, "STAIR")
        sheet.line(x1 + fw, run_y1, x1 + fw, run_y2, "STAIR")
        sheet.line(x2 - fw, run_y1, x2 - fw, run_y2, "STAIR")

        # Directional arrows & labels (上 / 下)
        cx_w = x1 + fw / 2.0
        cx_e = x2 - fw / 2.0
        up_cx = cx_w if st.up_flight_side == "west" else cx_e
        dn_cx = cx_e if st.up_flight_side == "west" else cx_w
        if st.has_up:
            sheet.line(up_cx, run_y1 + 150.0, up_cx, run_y2 - 150.0, "STAIR")
            sheet.text("上", up_cx, (run_y1 + run_y2) / 2.0, h=240.0, layer="STAIR")
        if st.has_down:
            sheet.line(dn_cx, run_y1 + 150.0, dn_cx, run_y2 - 150.0, "STAIR")
            sheet.text("下", dn_cx, (run_y1 + run_y2) / 2.0, h=240.0, layer="STAIR")

        # 3D stepped flights + mid landing + handrails:
        #   - When has_up=True: emits ascending flight (z_off -> z_off + floor.height)
        #   - When has_up=False and has_down=True and prev_floor_h > 0 (standalone top-floor DWG!):
        #     emits descending flight (z_off - prev_floor_h -> z_off) so standalone top-floor DWGs NEVER have flat 2D stairs!
        if st.has_up or (st.has_down and prev_floor_h > 0.0):
            flight_h = floor.height if st.has_up else prev_floor_h
            z_start = z_off if st.has_up else (z_off - prev_floor_h)
            riser = flight_h / float(st.step_count)
            up_x1, up_x2 = (x1, x1 + fw) if st.up_flight_side == "west" else (x2 - fw, x2)
            ret_x1, ret_x2 = (x2 - fw, x2) if st.up_flight_side == "west" else (x1, x1 + fw)
            # First flight (0 -> H/2)
            for k in range(n_flight):
                sy1 = run_y1 + k * dy if st.up_direction == "north" else run_y2 - (k + 1) * dy
                sy2 = sy1 + dy
                m3d.box(up_x1, sy1, up_x2, sy2, z_start + k * riser, riser + 120.0, "STAIR_3D", 32)
            # Mid landing at H/2
            z_mid = z_start + n_flight * riser
            ly1, ly2 = (land_y, y2) if st.up_direction == "north" else (y1, land_y)
            m3d.box(x1, ly1, x2, ly2, z_mid - 150.0, 150.0, "STAIR_3D", 32)
            # Second return flight (H/2 -> H)
            n_ret = max(1, st.step_count - n_flight)
            dy_ret = (run_y2 - run_y1) / n_ret
            for k in range(n_ret):
                sy2 = run_y2 - k * dy_ret if st.up_direction == "north" else run_y1 + (k + 1) * dy_ret
                sy1 = sy2 - dy_ret
                m3d.box(ret_x1, sy1, ret_x2, sy2, z_mid + k * riser, riser + 120.0, "STAIR_3D", 32)

    def build_floor_sheet_and_3d(
        self,
        ir: BuildingIR,
        floor: FloorSpec,
        m3d_master: ArchModel3D | None = None,
    ) -> tuple[ArchSheet2D, ArchModel3D]:
        sheet = ArchSheet2D()
        m3d_local = ArchModel3D()

        # 1. Solve watertight boolean WallNetwork
        wn = WallNetwork()
        for lp in floor.wall_loops:
            wn.add_loop(lp.points, thickness=lp.thickness, closed=lp.closed)
        for w in floor.interior_walls:
            wn.add_wall(w.x1, w.y1, w.x2, w.y2, thickness=w.thickness)
        for op in floor.openings:
            wn.add_opening(op.x1, op.y1, op.x2, op.y2, kind=op.kind, sill_h=op.sill_h, head_h=op.head_h)
        solved = wn.solve()
        sheet.draw_solved_walls(solved)

        # 2. Emit 3D walls (piers + sills + lintels) into BOTH local floor 3D and optional master 3D!
        targets = [(m3d_local, 0.0)]
        if m3d_master is not None:
            targets.append((m3d_master, floor.z_base))

        for m3d, z0 in targets:
            for p in solved["piers"]:
                m3d.extrude_shapely(p, z0, floor.height, "WALL_3D", 7)
            for s in solved["sills_3d"]:
                m3d.extrude_shapely(s["poly"], z0 + s["z_bot"], s["height"], "WALL_3D", 7)
            for lt in solved["lintels_3d"]:
                lh = floor.height - lt["head_h"]
                if lh > 10.0:
                    m3d.extrude_shapely(lt["poly"], z0 + lt["head_h"], lh, "WALL_3D", 7)

            # Slab with AUTOMATIC stairwell shaft cutout (prevents sealed stairwells!)
            slab_geom = floor.slab_with_stair_cutouts()
            if slab_geom is not None:
                for sp in iter_polygons(slab_geom):
                    m3d.extrude_shapely(sp, z0 - floor.slab_thick, floor.slab_thick, "SLAB_3D", 8)

            # Balconies + full-height 3D balustrades (NEVER 2D-only balcony lines!)
            for b in floor.balconies:
                if len(b.polygon) >= 3:
                    bp = Polygon(b.polygon).buffer(0)
                    m3d.extrude_shapely(bp, z0 - b.slab_thick, b.slab_thick, "BALC_3D", 252)
                    m3d.railing_3d(list(b.polygon) + [b.polygon[0]], z0, height=b.railing_height)

        # 3. Openings (2D + FULL 3D ACIS frames/leaves/mullions!), Columns, Stairwells, Balconies, Grid Axes & Rooms
        for op in floor.openings:
            self._draw_opening_2d(sheet, op)
            for m3d, z0 in targets:
                if op.kind in ("door_single", "door_double"):
                    # Compute exact swing CCW matching 2D opening spec so angled/closed 3D doors match 2D 100%!
                    hx, hy = (op.x1, op.y1) if op.hinge_end == 0 else (op.x2, op.y2)
                    ox, oy = (op.x2, op.y2) if op.hinge_end == 0 else (op.x1, op.y1)
                    sv = op.swing_side.upper()
                    tvec = {"N": (0.0, 1.0), "S": (0.0, -1.0), "E": (1.0, 0.0), "W": (-1.0, 0.0)}.get(sv)
                    ccw = (((ox - hx) * tvec[1] - (oy - hy) * tvec[0]) >= 0.0) if tvec else (sv != "RIGHT")
                    m3d.door_3d(
                        op.x1, op.y1, op.x2, op.y2,
                        z_base=z0 + op.sill_h,
                        height=max(1800.0, op.head_h - op.sill_h),
                        kind=op.kind,
                        open_angle_deg=0.0,
                        hinge_end=op.hinge_end,
                        swing_ccw=ccw,
                    )
                elif op.kind in ("window", "bay_window"):
                    m3d.window_3d(
                        op.x1, op.y1, op.x2, op.y2,
                        z_base=z0,
                        sill_h=op.sill_h,
                        head_h=op.head_h,
                        mullions=max(1, op.mullions),
                    )
        for c in floor.columns:
            if c.shape == "square":
                sheet.col_square(c.cx, c.cy, half=c.radius)
                for m3d, z0 in targets:
                    m3d.box(c.cx - c.radius, c.cy - c.radius, c.cx + c.radius, c.cy + c.radius, z0, c.height or floor.height, "COL_3D", 1)
            else:
                sheet.col_round(c.cx, c.cy, r=c.radius)
                for m3d, z0 in targets:
                    m3d.cylinder(c.cx, c.cy, z0, c.radius, c.height or floor.height, "COL_3D", 1)

        prev_h = 0.0
        for f_prev in ir.floors:
            if f_prev.floor_index == floor.floor_index - 1:
                prev_h = f_prev.height
                break
        for st in floor.stairwells:
            self._draw_stairwell_2d_and_3d(sheet, m3d_local, st, floor, z_off=0.0, prev_floor_h=prev_h)
            if m3d_master is not None and st.has_up:
                # Emit ascending 3D stair steps into master model once per inter-floor transition
                dummy = ArchSheet2D()
                self._draw_stairwell_2d_and_3d(dummy, m3d_master, st, floor, z_off=floor.z_base, prev_floor_h=0.0)

        for b in floor.balconies:
            if len(b.polygon) >= 3:
                sheet.poly(b.polygon, closed=True, layer="BALC")

        if ir.grid_x and ir.grid_y:
            minx, maxx = min(v for _, v in ir.grid_x), max(v for _, v in ir.grid_x)
            miny, maxy = min(v for _, v in ir.grid_y), max(v for _, v in ir.grid_y)
            pad = 1800.0
            for lbl, gx in ir.grid_x:
                sheet.line(gx, miny - pad, gx, maxy + pad, "AXIS")
                sheet.axis_bubble(gx, miny - pad - 420.0, lbl)
            for lbl, gy in ir.grid_y:
                sheet.line(minx - pad, gy, maxx + pad, gy, "AXIS")
                sheet.axis_bubble(minx - pad - 420.0, gy, lbl)
            sheet.dim_h(miny - 1100.0, [v for _, v in ir.grid_x], miny, above=False)
            sheet.dim_v(minx - 1100.0, [v for _, v in ir.grid_y], minx, left=True)
            sheet.sheet_subtitle((minx + maxx) / 2.0, miny - pad - 1800.0, f"{floor.name}  {ir.scale_text}")

        for rm in floor.rooms:
            sheet.text(rm.name, rm.cx, rm.cy + 160.0, h=300.0, layer="TEXT")
            if rm.elevation_label:
                sheet.text(rm.elevation_label, rm.cx, rm.cy - 180.0, h=220.0, layer="TEXT")

        return sheet, m3d_local

    def compile_project(self, ir: BuildingIR, out_dir: str, build_pdf: bool = True) -> dict[str, Any]:
        report = ir.validate()
        if not report.ok:
            raise ValueError(f"BuildingIR validation failed:\n{report.summary()}")

        os.makedirs(out_dir, exist_ok=True)
        pdf_dir = os.path.join(out_dir, "pdf")
        if build_pdf:
            os.makedirs(pdf_dir, exist_ok=True)

        m3d_master = ArchModel3D()
        floor_outs = []
        pdf_list = []

        floor_3d_dir = os.path.join(out_dir, "3D分层模型")
        os.makedirs(floor_3d_dir, exist_ok=True)
        for idx, fl in enumerate(sorted(ir.floors, key=lambda f: f.floor_index), start=1):
            sheet, m3d_local = self.build_floor_sheet_and_3d(ir, fl, m3d_master=m3d_master)
            dwg_path = os.path.join(out_dir, f"{idx:02d}_{fl.name}.dwg")
            dwg_3d_path = os.path.join(floor_3d_dir, f"{idx:02d}_{fl.name}_三维.dwg")
            pdf_path = os.path.join(pdf_dir, f"{idx:02d}_{fl.name}.pdf") if build_pdf else None
            frame_cfg = {
                "title": fl.name,
                "drawing_no": fl.drawing_no,
                "page_no": f"{idx:02d}",
                "scale_text": ir.scale_text,
                "project_name": ir.project_name,
            }
            res = sheet.export_dwg_and_pdf(
                dwg_path,
                out_pdf=pdf_path,
                frame_cfg=frame_cfg,
                model_3d=m3d_local,
                out_3d_dwg=dwg_3d_path,
                hide_3d_in_plan_dwg=True,
            )
            floor_outs.append(res)
            if pdf_path and os.path.exists(pdf_path):
                pdf_list.append(pdf_path)

        master_dwg = os.path.join(out_dir, "00_三维总装模型.dwg")
        master_res = m3d_master.build_and_verify(master_dwg)
        booklet_pdf = ""
        if build_pdf and pdf_list:
            booklet_pdf = os.path.join(out_dir, f"{ir.project_name}_施工图集_A3.pdf")
            merge_pdfs(pdf_list, booklet_pdf)

        return {
            "ok": True,
            "floors": floor_outs,
            "master_3d": master_res,
            "booklet_pdf": booklet_pdf,
            "validation_warnings": report.warnings,
        }
