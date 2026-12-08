#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
building_ir.py — Unified Single-Source-of-Truth Architectural Intermediate Representation (v0.6.0).

Every architectural project (Tianzheng T20 native OR universal AC1027 2D+3D fallback) compiles from
ONE validated BuildingIR object so that:
  - 1F/2F/3F plans, 3D model, elevations, and sections NEVER drift out of sync.
  - Unclosed exterior loops, dangling interior wall stubs, floating openings, duplicate columns,
    and misaligned 2F/3F staircases are caught mathematically BEFORE any CAD entity is drawn.
  - Upper floor slabs automatically subtract stairwell shaft polygons (never sealing a staircase!).
  - A concise 30-second Chinese pre-flight checklist is generated for human sign-off before drafting.
"""

from __future__ import annotations

import json
import math
from dataclasses import asdict, dataclass, field
from typing import Any, Sequence

from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import unary_union


@dataclass
class WallLoop:
    points: list[tuple[float, float]]
    thickness: float = 240.0
    closed: bool = True
    usage: str = "外墙"

    def segments(self) -> list[tuple[float, float, float, float]]:
        pts = list(self.points)
        if len(pts) < 2:
            return []
        segs = [(float(pts[i][0]), float(pts[i][1]), float(pts[i + 1][0]), float(pts[i + 1][1]))
                for i in range(len(pts) - 1)]
        if self.closed and len(pts) >= 3:
            if math.hypot(pts[-1][0] - pts[0][0], pts[-1][1] - pts[0][1]) > 1e-3:
                segs.append((float(pts[-1][0]), float(pts[-1][1]), float(pts[0][0]), float(pts[0][1])))
        return segs


@dataclass
class WallSegment:
    x1: float
    y1: float
    x2: float
    y2: float
    thickness: float = 200.0
    usage: str = "内墙"

    def length(self) -> float:
        return math.hypot(self.x2 - self.x1, self.y2 - self.y1)


@dataclass
class OpeningSpec:
    id: str
    kind: str  # "door_single" | "door_double" | "window" | "bay_window" | "arch"
    x1: float
    y1: float
    x2: float
    y2: float
    sill_h: float = 900.0
    head_h: float = 2400.0
    hinge_end: int = 0  # 0 = (x1, y1), 1 = (x2, y2)
    swing_side: str = "N"  # "N" | "S" | "E" | "W" | "left" | "right" | ""
    bay_depth: float = 0.0
    mullions: int = 1
    room_from: str = ""
    room_to: str = ""

    def width(self) -> float:
        return math.hypot(self.x2 - self.x1, self.y2 - self.y1)

    def midpoint(self) -> tuple[float, float]:
        return ((self.x1 + self.x2) / 2.0, (self.y1 + self.y2) / 2.0)

    def angle_deg(self) -> float:
        return math.degrees(math.atan2(self.y2 - self.y1, self.x2 - self.x1))


@dataclass
class ColumnSpec:
    id: str
    cx: float
    cy: float
    shape: str = "round"  # "round" | "square"
    radius: float = 200.0  # radius for round, half-width for square
    height: float | None = None


@dataclass
class StairwellSpec:
    id: str
    x1: float
    y1: float
    x2: float
    y2: float
    kind: str = "double_run"  # "double_run" | "single_run"
    up_flight_side: str = "west"  # "west" | "east" | "south" | "north"
    up_direction: str = "north"  # "north" | "south" | "east" | "west"
    has_up: bool = True
    has_down: bool = True
    step_count: int = 18
    flight_width: float = 1100.0
    well_gap: float = 100.0
    landing_depth: float = 1200.0

    def bounds_polygon(self) -> Polygon:
        return box(min(self.x1, self.x2), min(self.y1, self.y2), max(self.x1, self.x2), max(self.y1, self.y2))


@dataclass
class RoomSpec:
    name: str
    cx: float
    cy: float
    elevation_label: str = ""


@dataclass
class BalconySpec:
    name: str
    polygon: list[tuple[float, float]]
    railing_height: float = 1050.0
    slab_thick: float = 120.0


@dataclass
class FloorSpec:
    floor_index: int
    name: str
    drawing_no: str
    z_base: float
    height: float
    slab_thick: float = 120.0
    slab_polygon: list[tuple[float, float]] = field(default_factory=list)
    wall_loops: list[WallLoop] = field(default_factory=list)
    interior_walls: list[WallSegment] = field(default_factory=list)
    openings: list[OpeningSpec] = field(default_factory=list)
    columns: list[ColumnSpec] = field(default_factory=list)
    stairwells: list[StairwellSpec] = field(default_factory=list)
    rooms: list[RoomSpec] = field(default_factory=list)
    balconies: list[BalconySpec] = field(default_factory=list)

    def all_wall_segments(self) -> list[tuple[float, float, float, float, float, str]]:
        """Return list of (x1, y1, x2, y2, thickness, usage) across loops + interior walls."""
        out: list[tuple[float, float, float, float, float, str]] = []
        for lp in self.wall_loops:
            for x1, y1, x2, y2 in lp.segments():
                out.append((x1, y1, x2, y2, lp.thickness, lp.usage))
        for w in self.interior_walls:
            out.append((w.x1, w.y1, w.x2, w.y2, w.thickness, w.usage))
        return out

    def gross_slab_polygon(self) -> Polygon | None:
        """Compute outer floor slab footprint (explicit slab_polygon or union of closed exterior WallLoops)."""
        if len(self.slab_polygon) >= 3:
            p = Polygon(self.slab_polygon).buffer(0)
            if not p.is_empty and p.area > 100.0:
                return p
        polys = []
        for lp in self.wall_loops:
            if lp.closed and len(lp.points) >= 3:
                p = Polygon(lp.points).buffer(lp.thickness / 2.0, join_style=2).buffer(0)
                if not p.is_empty and p.area > 100.0:
                    polys.append(p)
        if not polys:
            return None
        return unary_union(polys).buffer(0)

    def slab_with_stair_cutouts(self) -> Polygon | Any | None:
        """Return floor slab geometry with ALL stairwell shafts cleanly cut out (for floors with has_down=True)."""
        gross = self.gross_slab_polygon()
        if gross is None:
            return None
        cutouts = [st.bounds_polygon() for st in self.stairwells if st.has_down]
        if not cutouts:
            return gross
        return gross.difference(unary_union(cutouts)).buffer(0)


@dataclass
class RoofSpec:
    name: str = "屋顶平面图"
    drawing_no: str = "建施-04"
    z_eave: float = 10200.0
    ridge_height: float = 2400.0
    overhang: float = 600.0
    slopes: list[dict[str, Any]] = field(default_factory=list)


@dataclass
class ValidationReport:
    ok: bool
    errors: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)

    def summary(self) -> str:
        status = "PASS" if self.ok else "FAIL"
        lines = [f"[BuildingIR Validation: {status}] errors={len(self.errors)}, warnings={len(self.warnings)}"]
        for e in self.errors:
            lines.append(f"  ERROR: {e}")
        for w in self.warnings:
            lines.append(f"  WARN : {w}")
        return "\n".join(lines)


@dataclass
class BuildingIR:
    project_name: str
    grid_x: list[tuple[str, float]] = field(default_factory=list)
    grid_y: list[tuple[str, float]] = field(default_factory=list)
    floors: list[FloorSpec] = field(default_factory=list)
    roof: RoofSpec | None = None
    drawing_prefix: str = "建施"
    scale_text: str = "1:100"
    target_edition: str = "T20"

    def validate(self, wall_snap_tol_mm: float = 15.0) -> ValidationReport:
        """Run chief-architect mathematical topology & continuity checks before emitting CAD."""
        errors: list[str] = []
        warnings: list[str] = []

        if not self.floors:
            errors.append("BuildingIR has zero floors.")
            return ValidationReport(ok=False, errors=errors, warnings=warnings)

        sorted_floors = sorted(self.floors, key=lambda f: f.floor_index)

        # 1. Per-floor geometry checks
        for fl in sorted_floors:
            if fl.height <= 1500.0:
                errors.append(f"[{fl.name}] Floor height {fl.height}mm is invalid (must be > 1500mm).")

            # 1a. Exterior wall loops closure
            if not fl.wall_loops:
                warnings.append(f"[{fl.name}] No exterior WallLoop defined.")
            wall_lines: list[tuple[LineString, float, str]] = []
            for idx, lp in enumerate(fl.wall_loops):
                if lp.closed:
                    if len(lp.points) < 3:
                        errors.append(f"[{fl.name}] WallLoop#{idx} marked closed=True has < 3 vertices.")
                    else:
                        poly = Polygon(lp.points)
                        if not poly.is_valid or poly.area < 1000.0:
                            errors.append(f"[{fl.name}] WallLoop#{idx} is self-intersecting or degenerate (area={poly.area:.1f}).")
                for x1, y1, x2, y2 in lp.segments():
                    if math.hypot(x2 - x1, y2 - y1) < 10.0:
                        warnings.append(f"[{fl.name}] WallLoop#{idx} contains micro-segment < 10mm.")
                    else:
                        wall_lines.append((LineString([(x1, y1), (x2, y2)]), lp.thickness, lp.usage))

            # 1b. Interior wall connectivity check (every interior wall endpoint should connect to another wall)
            int_lines = [LineString([(w.x1, w.y1), (w.x2, w.y2)]) for w in fl.interior_walls]
            all_wall_polys = [ls.buffer(th / 2.0 + wall_snap_tol_mm, cap_style=3, join_style=2) for ls, th, _ in wall_lines]
            for i, w in enumerate(fl.interior_walls):
                if w.length() < 50.0:
                    errors.append(f"[{fl.name}] Interior wall #{i} length {w.length():.1f}mm is too short.")
                    continue
                other_polys = list(all_wall_polys) + [
                    int_lines[j].buffer(fl.interior_walls[j].thickness / 2.0 + wall_snap_tol_mm, cap_style=3)
                    for j in range(len(fl.interior_walls)) if j != i
                ]
                if other_polys:
                    network = unary_union(other_polys)
                    p_start = Point(w.x1, w.y1)
                    p_end = Point(w.x2, w.y2)
                    if not network.contains(p_start):
                        warnings.append(f"[{fl.name}] Interior wall #{i} start ({w.x1:.0f},{w.y1:.0f}) does not snap to any host wall (possible unclosed stub).")
                    if not network.contains(p_end):
                        warnings.append(f"[{fl.name}] Interior wall #{i} end ({w.x2:.0f},{w.y2:.0f}) does not snap to any host wall (possible unclosed stub).")
                wall_lines.append((int_lines[i], w.thickness, w.usage))

            # 1c. Opening containment & vertical sanity
            for op in fl.openings:
                w_len = op.width()
                if w_len < 300.0:
                    errors.append(f"[{fl.name}] Opening '{op.id}' width {w_len:.1f}mm < 300mm.")
                if op.head_h <= op.sill_h:
                    errors.append(f"[{fl.name}] Opening '{op.id}' head_h ({op.head_h}) <= sill_h ({op.sill_h}).")
                if op.head_h > fl.height:
                    errors.append(f"[{fl.name}] Opening '{op.id}' head_h ({op.head_h}) exceeds floor height ({fl.height}).")
                mx, my = op.midpoint()
                mid_pt = Point(mx, my)
                on_wall = any(ls.distance(mid_pt) <= th / 2.0 + 25.0 for ls, th, _ in wall_lines)
                if not on_wall:
                    errors.append(f"[{fl.name}] Opening '{op.id}' midpoint ({mx:.0f},{my:.0f}) is not on any wall centerline!")

            # 1d. Column deduplication check
            for i in range(len(fl.columns)):
                for j in range(i + 1, len(fl.columns)):
                    c1, c2 = fl.columns[i], fl.columns[j]
                    d = math.hypot(c1.cx - c2.cx, c1.cy - c2.cy)
                    if d < 150.0:
                        errors.append(f"[{fl.name}] Duplicate/overlapping columns '{c1.id}' and '{c2.id}' (dist={d:.1f}mm).")

            # 1e. Stairwell geometry sanity
            for st in fl.stairwells:
                sw = abs(st.x2 - st.x1)
                sh = abs(st.y2 - st.y1)
                if sw < 900.0 or sh < 1800.0:
                    warnings.append(f"[{fl.name}] Stairwell '{st.id}' size {sw:.0f}x{sh:.0f}mm looks unusually small.")
                if fl.floor_index == sorted_floors[0].floor_index and st.has_down:
                    warnings.append(f"[{fl.name}] Lowest floor stairwell '{st.id}' has has_down=True (verify basement exists).")
                if fl.floor_index == sorted_floors[-1].floor_index and st.has_up:
                    warnings.append(f"[{fl.name}] Top floor stairwell '{st.id}' has has_up=True (verify roof stair access exists).")

        # 2. Multi-floor vertical elevation & stairwell shaft alignment
        for i in range(len(sorted_floors) - 1):
            f_low = sorted_floors[i]
            f_up = sorted_floors[i + 1]
            expected_z = f_low.z_base + f_low.height
            if abs(f_up.z_base - expected_z) > 1.0:
                errors.append(
                    f"Elevation gap/overlap between {f_low.name} (top={expected_z:.0f}) and {f_up.name} (z_base={f_up.z_base:.0f})."
                )
            for st_low in f_low.stairwells:
                if not st_low.has_up:
                    continue
                p_low = st_low.bounds_polygon()
                matched = None
                for st_up in f_up.stairwells:
                    p_up = st_up.bounds_polygon()
                    inter = p_low.intersection(p_up).area
                    union = p_low.union(p_up).area
                    if union > 0 and (inter / union) >= 0.75:
                        matched = st_up
                        break
                if matched is None:
                    errors.append(
                        f"Stairwell '{st_low.id}' goes UP from {f_low.name}, but {f_up.name} has NO aligned stairwell opening above it!"
                    )
                elif not matched.has_down:
                    errors.append(
                        f"Stairwell '{matched.id}' on {f_up.name} aligns above '{st_low.id}' ({f_low.name}) but has_down=False (slab would seal stairwell!)."
                    )

        return ValidationReport(ok=(len(errors) == 0), errors=errors, warnings=warnings)

    def render_preflight_checklist(self) -> str:
        """Render a concise 30-second Chinese engineering pre-flight checklist for user sign-off BEFORE drafting."""
        rep = self.validate()
        badge = "✅ 通过" if rep.ok else "❌ 存在阻断错误"
        lines = [
            f"## 施工图前置工程核对单 — {self.project_name}",
            f"- **基准平台**: 天正 {self.target_edition} (AC1027 向上兼容 T30) | **比例**: `{self.scale_text}` | **拓扑校验**: {badge}",
        ]
        if self.grid_x or self.grid_y:
            gx_str = " / ".join(f"{lbl}({v:.0f})" for lbl, v in self.grid_x)
            gy_str = " / ".join(f"{lbl}({v:.0f})" for lbl, v in self.grid_y)
            lines.append(f"- **X 轴网**: {gx_str}")
            lines.append(f"- **Y 轴网**: {gy_str}")

        lines.append("\n### 1. 楼层标高与构件统计")
        lines.append("| 楼层 | 图号 | 底标高 (m) | 层高 (mm) | 闭合外墙圈 | 内墙段 | 门窗数 | 柱数 | 楼梯间 |")
        lines.append("| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |")
        for fl in sorted(self.floors, key=lambda f: f.floor_index):
            lines.append(
                f"| {fl.name} | {fl.drawing_no} | {fl.z_base / 1000.0:+.3f} | {fl.height:.0f} | "
                f"{len(fl.wall_loops)} | {len(fl.interior_walls)} | {len(fl.openings)} | "
                f"{len(fl.columns)} | {len(fl.stairwells)} |"
            )

        lines.append("\n### 2. 楼梯上下跑方向核对（防二/三层楼梯错位）")
        lines.append("| 楼层 | 编号 | 梯井范围 (mm) | 上跑侧/方向 | 本层可上 | 本层可下 | 踏步数 |")
        lines.append("| :--- | :--- | :--- | :--- | :---: | :---: | :---: |")
        any_stair = False
        for fl in sorted(self.floors, key=lambda f: f.floor_index):
            for st in fl.stairwells:
                any_stair = True
                lines.append(
                    f"| {fl.name} | {st.id} | X[{st.x1:.0f},{st.x2:.0f}] Y[{st.y1:.0f},{st.y2:.0f}] | "
                    f"{st.up_flight_side} 侧向 {st.up_direction} | {'是' if st.has_up else '否'} | "
                    f"{'是' if st.has_down else '否'} | {st.step_count} |"
                )
        if not any_stair:
            lines.append("| — | 无楼梯 | — | — | — | — | — |")

        lines.append("\n### 3. 门窗开启方向与洞口核对")
        lines.append("| 楼层 | 编号 | 类型 | 宽×高 (mm) | 窗台 (mm) | 开启/朝向 | 关联房间 |")
        lines.append("| :--- | :--- | :--- | :---: | :---: | :---: | :--- |")
        for fl in sorted(self.floors, key=lambda f: f.floor_index):
            for op in fl.openings:
                h = op.head_h - op.sill_h
                rel = f"{op.room_from}->{op.room_to}" if (op.room_from or op.room_to) else "外墙"
                lines.append(
                    f"| {fl.name} | {op.id} | {op.kind} | {op.width():.0f}×{h:.0f} | "
                    f"{op.sill_h:.0f} | {op.swing_side or '-'} | {rel} |"
                )

        if rep.errors or rep.warnings:
            lines.append("\n### 4. 自动校验告警")
            for e in rep.errors:
                lines.append(f"- ❌ **ERROR**: {e}")
            for w in rep.warnings:
                lines.append(f"- ⚠️ **WARN**: {w}")

        return "\n".join(lines)

    def to_dict(self) -> dict[str, Any]:
        return asdict(self)

    def to_json(self, indent: int = 2) -> str:
        return json.dumps(self.to_dict(), ensure_ascii=False, indent=indent)

    @classmethod
    def from_dict(cls, data: dict[str, Any]) -> "BuildingIR":
        floors: list[FloorSpec] = []
        for fd in data.get("floors", []):
            floors.append(
                FloorSpec(
                    floor_index=int(fd["floor_index"]),
                    name=str(fd["name"]),
                    drawing_no=str(fd["drawing_no"]),
                    z_base=float(fd["z_base"]),
                    height=float(fd["height"]),
                    slab_thick=float(fd.get("slab_thick", 120.0)),
                    slab_polygon=[(float(p[0]), float(p[1])) for p in fd.get("slab_polygon", [])],
                    wall_loops=[
                        WallLoop(
                            points=[(float(p[0]), float(p[1])) for p in lp["points"]],
                            thickness=float(lp.get("thickness", 240.0)),
                            closed=bool(lp.get("closed", True)),
                            usage=str(lp.get("usage", "外墙")),
                        )
                        for lp in fd.get("wall_loops", [])
                    ],
                    interior_walls=[WallSegment(**w) for w in fd.get("interior_walls", [])],
                    openings=[OpeningSpec(**op) for op in fd.get("openings", [])],
                    columns=[ColumnSpec(**c) for c in fd.get("columns", [])],
                    stairwells=[StairwellSpec(**st) for st in fd.get("stairwells", [])],
                    rooms=[RoomSpec(**r) for r in fd.get("rooms", [])],
                    balconies=[
                        BalconySpec(
                            name=str(b["name"]),
                            polygon=[(float(p[0]), float(p[1])) for p in b["polygon"]],
                            railing_height=float(b.get("railing_height", 1050.0)),
                            slab_thick=float(b.get("slab_thick", 120.0)),
                        )
                        for b in fd.get("balconies", [])
                    ],
                )
            )
        roof_data = data.get("roof")
        roof = RoofSpec(**roof_data) if roof_data else None
        return cls(
            project_name=str(data["project_name"]),
            grid_x=[(str(lbl), float(v)) for lbl, v in data.get("grid_x", [])],
            grid_y=[(str(lbl), float(v)) for lbl, v in data.get("grid_y", [])],
            floors=floors,
            roof=roof,
            drawing_prefix=str(data.get("drawing_prefix", "建施")),
            scale_text=str(data.get("scale_text", "1:100")),
            target_edition=str(data.get("target_edition", "T20")),
        )

    @classmethod
    def from_json(cls, text: str) -> "BuildingIR":
        return cls.from_dict(json.loads(text))


def sample_t20_villa_ir() -> BuildingIR:
    """Reference 3-story residential villa BuildingIR for self-tests and T20 compiler demos."""
    outer_pts = [(0.0, 0.0), (12000.0, 0.0), (12000.0, 9000.0), (0.0, 9000.0)]
    f1 = FloorSpec(
        floor_index=1,
        name="一层平面图",
        drawing_no="建施-01",
        z_base=0.0,
        height=3600.0,
        wall_loops=[WallLoop(points=outer_pts, thickness=240.0, closed=True, usage="外墙")],
        interior_walls=[
            WallSegment(4200.0, 0.0, 4200.0, 9000.0, thickness=200.0),
            WallSegment(7800.0, 0.0, 7800.0, 9000.0, thickness=200.0),
            WallSegment(4200.0, 4500.0, 7800.0, 4500.0, thickness=200.0),
        ],
        openings=[
            OpeningSpec("M1", "door_double", 5100.0, 0.0, 6900.0, 0.0, sill_h=0.0, head_h=2400.0, swing_side="N", room_from="门廊", room_to="门厅"),
            OpeningSpec("M2", "door_single", 4200.0, 1500.0, 4200.0, 2400.0, sill_h=0.0, head_h=2100.0, swing_side="W", room_from="门厅", room_to="客厅"),
            OpeningSpec("C1", "window", 900.0, 0.0, 3300.0, 0.0, sill_h=900.0, head_h=2700.0, mullions=2),
            OpeningSpec("C2", "window", 8700.0, 0.0, 11100.0, 0.0, sill_h=900.0, head_h=2700.0, mullions=2),
        ],
        columns=[
            ColumnSpec("KZ1", 4200.0, -1500.0, shape="round", radius=200.0),
            ColumnSpec("KZ2", 7800.0, -1500.0, shape="round", radius=200.0),
        ],
        stairwells=[
            StairwellSpec("LT1", 4300.0, 4600.0, 7700.0, 8880.0, up_flight_side="west", up_direction="north", has_up=True, has_down=False, step_count=20),
        ],
        rooms=[
            RoomSpec("客厅", 2100.0, 4500.0, "±0.000"),
            RoomSpec("门厅", 6000.0, 2200.0, "±0.000"),
            RoomSpec("餐厅", 9900.0, 4500.0, "±0.000"),
        ],
        balconies=[
            BalconySpec("入口门廊", [(4200.0, -1500.0), (7800.0, -1500.0), (7800.0, 0.0), (4200.0, 0.0)]),
        ],
    )
    f2 = FloorSpec(
        floor_index=2,
        name="二层平面图",
        drawing_no="建施-02",
        z_base=3600.0,
        height=3300.0,
        wall_loops=[WallLoop(points=outer_pts, thickness=240.0, closed=True, usage="外墙")],
        interior_walls=[
            WallSegment(4200.0, 0.0, 4200.0, 9000.0, thickness=200.0),
            WallSegment(7800.0, 0.0, 7800.0, 9000.0, thickness=200.0),
            WallSegment(4200.0, 4500.0, 7800.0, 4500.0, thickness=200.0),
        ],
        openings=[
            OpeningSpec("M3", "door_single", 4200.0, 1500.0, 4200.0, 2400.0, sill_h=0.0, head_h=2100.0, swing_side="W", room_from="起居厅", room_to="主卧"),
            OpeningSpec("M4", "door_single", 7800.0, 1500.0, 7800.0, 2400.0, sill_h=0.0, head_h=2100.0, swing_side="E", room_from="起居厅", room_to="次卧"),
            OpeningSpec("C3", "window", 900.0, 0.0, 3300.0, 0.0, sill_h=900.0, head_h=2400.0, mullions=2),
            OpeningSpec("C4", "window", 8700.0, 0.0, 11100.0, 0.0, sill_h=900.0, head_h=2400.0, mullions=2),
        ],
        stairwells=[
            StairwellSpec("LT1", 4300.0, 4600.0, 7700.0, 8880.0, up_flight_side="west", up_direction="north", has_up=True, has_down=True, step_count=18),
        ],
        rooms=[
            RoomSpec("主卧", 2100.0, 4500.0, "+3.600"),
            RoomSpec("起居厅", 6000.0, 2200.0, "+3.600"),
            RoomSpec("次卧", 9900.0, 4500.0, "+3.600"),
        ],
        balconies=[
            BalconySpec("南向阳台", [(4200.0, -1500.0), (7800.0, -1500.0), (7800.0, 0.0), (4200.0, 0.0)]),
        ],
    )
    f3 = FloorSpec(
        floor_index=3,
        name="三层平面图",
        drawing_no="建施-03",
        z_base=6900.0,
        height=3300.0,
        wall_loops=[WallLoop(points=outer_pts, thickness=240.0, closed=True, usage="外墙")],
        interior_walls=[
            WallSegment(4200.0, 0.0, 4200.0, 9000.0, thickness=200.0),
            WallSegment(7800.0, 0.0, 7800.0, 9000.0, thickness=200.0),
            WallSegment(4200.0, 4500.0, 7800.0, 4500.0, thickness=200.0),
        ],
        openings=[
            OpeningSpec("M5", "door_single", 4200.0, 1500.0, 4200.0, 2400.0, sill_h=0.0, head_h=2100.0, swing_side="W", room_from="露台厅", room_to="书房"),
            OpeningSpec("C5", "window", 900.0, 0.0, 3300.0, 0.0, sill_h=900.0, head_h=2400.0, mullions=2),
        ],
        stairwells=[
            StairwellSpec("LT1", 4300.0, 4600.0, 7700.0, 8880.0, up_flight_side="west", up_direction="north", has_up=False, has_down=True, step_count=18),
        ],
        rooms=[
            RoomSpec("书房", 2100.0, 4500.0, "+6.900"),
            RoomSpec("过厅", 6000.0, 2200.0, "+6.900"),
            RoomSpec("客房", 9900.0, 4500.0, "+6.900"),
        ],
    )
    return BuildingIR(
        project_name="欧式三层别墅 (T20 基准示例)",
        grid_x=[("1", 0.0), ("2", 4200.0), ("3", 7800.0), ("4", 12000.0)],
        grid_y=[("A", 0.0), ("B", 4500.0), ("C", 9000.0)],
        floors=[f1, f2, f3],
        roof=RoofSpec(z_eave=10200.0, ridge_height=2400.0, overhang=600.0),
        target_edition="T20",
    )
