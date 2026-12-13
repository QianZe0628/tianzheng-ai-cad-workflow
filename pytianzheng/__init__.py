#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
pytianzheng (v0.9.0) - 100% Zero-Prototype Native Tianzheng T20 & T30 Python Client
(Supports Tianzheng T20 V6-V10 & T30 across AutoCAD 2019-2025 [R23/R24/R25];
 100% zero-prototype RXClass.Create() for Wall/Column/Opening/RectStair/ArcStair/CurtainWall/Slab/Roof/Dimension2,
 and defaults to zero-dialog universal 天正8 [T8] + AC1027 saving with PROXYGRAPHICS=1!).

Supports:
  1. Foreground mode: tz.connect() or tz.connect_t20() -> live Tianzheng T20/T30 GUI (port 18924)
  2. True Background Worker mode: tz.connect_background() or tz.connect(background=True)
     -> hidden background Tianzheng T20/T30 worker (port 18925), ZERO interference to main window!
  3. Zero-RAM Off-Screen Side-Database + Prototype Cloner mode:
     client.extract_prototypes() -> extracts clean T20 unit_*.dwg prototypes once via TZAIGENPROTO
     client.bg_new() / bg_walls() / bg_objects() / bg_draw() / bg_save(dwg_version="AC1027")
     -> builds complete 2D/3D DWGs with native T20 entities in off-screen memory (<50ms, zero UI touch!)
  4. Native GB/T A3 Architectural Blueprint PDF Plotting:
     prepare_plot_dwg() / plot_pdf() / batch_plot_pdf() / plot_booklet()
     -> crisp monochrome black-on-white vector PDFs with standard GB/T 图框 + 会签栏 + 标题栏!
"""

from __future__ import annotations

import json
import urllib.request
from typing import Any, Sequence

__version__ = "0.9.0"

DEFAULT_URL = "http://127.0.0.1:18924"
DEFAULT_BG_URL = "http://127.0.0.1:18925"
_NO_PROXY_OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


class TianzhengError(RuntimeError):
    pass


class TianzhengClient:
    def __init__(self, base_url: str = DEFAULT_URL, timeout: float = 60.0, background: bool = False):
        self.base_url = base_url.rstrip("/")
        self.timeout = timeout
        self.background = background
        self._req_id = 0

    def health(self) -> dict[str, Any]:
        with _NO_PROXY_OPENER.open(f"{self.base_url}/health", timeout=5) as r:
            return json.loads(r.read().decode("utf-8"))

    def edition(self) -> str:
        """Return detected Tianzheng edition string (e.g. 'T20 (TArchT20V9)' or 'T30 (TArch30V1)')."""
        return str(self.health().get("edition", "Unknown"))

    def native_status(self) -> dict[str, Any]:
        """Return zero-RVA native resolver diagnostics (v0.7.0+): resolved symbols, struct offsets, module path."""
        return dict(self.health().get("native_resolver") or {})

    def call(self, tool_name: str, arguments: dict[str, Any] | None = None) -> dict[str, Any]:
        self._req_id += 1
        args = dict(arguments or {})
        if self.background and not args.get("session_id") and not tool_name.startswith("bg_") and tool_name not in (
            "prepare_plot_dwg",
            "start_background_worker",
            "stop_background_worker",
            "background_worker_status",
            "set_default_mode",
        ):
            args.setdefault("background", True)
        payload = {
            "jsonrpc": "2.0",
            "id": self._req_id,
            "method": "tools/call",
            "params": {"name": tool_name, "arguments": args},
        }
        req = urllib.request.Request(
            f"{self.base_url}/mcp",
            data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
            headers={"Content-Type": "application/json; charset=utf-8"},
            method="POST",
        )
        with _NO_PROXY_OPENER.open(req, timeout=self.timeout) as r:
            resp = json.loads(r.read().decode("utf-8"))
        if "error" in resp:
            raise TianzhengError(str(resp["error"]))
        text = resp["result"]["content"][0]["text"]
        out = json.loads(text)
        if resp["result"].get("isError") or out.get("ok") is False:
            if "error" in out:
                raise TianzhengError(out["error"])
        return out

    # --- High-level CAD API (works in foreground OR hidden background worker!) ---
    def new_drawing(self, template: str = "") -> "TianzhengClient":
        self.call("new_drawing", {"template": template})
        return self

    def open_drawing(self, path: str) -> "TianzhengClient":
        self.call("open_drawing", {"path": path})
        return self

    def save(
        self,
        path: str,
        dwg_version: str = "AC1027",
        tarch_version: str = "t8",
        proxy_graphics: bool = True,
    ) -> dict[str, Any]:
        """Save active drawing to disk (defaults to universal 天正8 [tarch_version='t8'] + AC1027 + PROXYGRAPHICS=1
        so the DWG opens 100% natively with identical 2D+3D across T8/T20/T30 and pure AutoCAD! Pass tarch_version='native' for host version)."""
        return self.call(
            "save_drawing",
            {
                "path": path,
                "dwg_version": dwg_version,
                "tarch_version": tarch_version,
                "proxy_graphics": bool(proxy_graphics),
            },
        )

    def inspect(self, filter_class: str = "", include_props: bool = True, limit: int = 100) -> dict[str, Any]:
        return self.call("inspect_drawing", {"filter_class": filter_class, "include_props": include_props, "limit": limit})

    def extract_prototypes(self, output_dir: str = "") -> dict[str, Any]:
        """Extract single-entity native T20/T30 prototype templates (unit_wall/opening/column/stair/balcony/slab/roof.dwg)
        from the active drawing so bg_clone_walls / bg_clone_objects can clone them off-screen with zero dialogs."""
        args: dict[str, Any] = {}
        if output_dir:
            args["output_dir"] = output_dir
        return self.call("extract_prototypes", args)

    def walls(
        self,
        segments: Sequence[tuple[float, float, float, float] | dict[str, float]],
        height: float = 3000.0,
        thickness: float = 240.0,
        elevation: float = 0.0,
        usage: str = "",
        style: str = "",
    ) -> dict[str, Any]:
        wall_dicts = []
        for s in segments:
            if isinstance(s, dict):
                wall_dicts.append(s)
            else:
                x1, y1, x2, y2 = s
                wall_dicts.append({"x1": float(x1), "y1": float(y1), "x2": float(x2), "y2": float(y2)})
        return self.call("batch_create_walls", {
            "walls": wall_dicts,
            "height": float(height),
            "thickness": float(thickness),
            "elevation": float(elevation),
            "usage": usage,
            "style": style,
        })

    def wall_loop(
        self,
        points: Sequence[tuple[float, float]],
        height: float = 3000.0,
        thickness: float = 240.0,
        elevation: float = 0.0,
        closed: bool = True,
        usage: str = "外墙",
    ) -> dict[str, Any]:
        segs = [(points[i][0], points[i][1], points[i + 1][0], points[i + 1][1]) for i in range(len(points) - 1)]
        if closed and len(points) >= 3:
            segs.append((points[-1][0], points[-1][1], points[0][0], points[0][1]))
        return self.walls(segs, height=height, thickness=thickness, elevation=elevation, usage=usage)

    def set_props(
        self,
        properties: dict[str, Any],
        handles: Sequence[str] | None = None,
        filter_class: str = "",
    ) -> dict[str, Any]:
        args: dict[str, Any] = {"properties": properties}
        if handles:
            args["handles"] = list(handles)
        if filter_class:
            args["filter_class"] = filter_class
        return self.call("set_tianzheng_props", args)

    def primitives(self, lines=None, circles=None, texts=None) -> dict[str, Any]:
        return self.call("batch_draw_primitives", {"lines": lines or [], "circles": circles or [], "texts": texts or []})

    def command(self, cmd: str, inputs: list[Any] | None = None) -> dict[str, Any]:
        return self.call("run_command", {"command": cmd, "inputs": inputs or []})

    def view_3d(self, view: str = "sw", visual_style: str = "Conceptual") -> dict[str, Any]:
        return self.call("set_view_3d", {"view": view, "visual_style": visual_style})

    def screenshot(self, path: str) -> dict[str, Any]:
        return self.call("capture_viewport", {"path": path})

    def delete(self, handles: Sequence[str] | None = None, all_entities: bool = False) -> dict[str, Any]:
        return self.call("delete_entities", {"handles": list(handles or []), "all": all_entities})

    def cancel(self) -> dict[str, Any]:
        return self.call("cancel_command", {})

    # --- Mode 1: Off-Screen In-Process Side-Database & Prototype Cloner API (Zero UI Touch, <50ms!) ---
    def bg_new(self, session_id: str = "", template: str = "") -> str:
        r = self.call("bg_new_drawing", {"session_id": session_id, "template": template})
        return str(r["session_id"])

    def bg_draw(self, session_id: str, **kwargs: Any) -> dict[str, Any]:
        payload: dict[str, Any] = {"session_id": session_id}
        payload.update(kwargs)
        return self.call("bg_draw", payload)

    def bg_walls(
        self,
        session_id: str,
        segments: Sequence[tuple[float, float, float, float]],
        height: float = 3600.0,
        thickness: float = 240.0,
        elevation: float = 0.0,
        usage: str = "",
        template_wall_dwg: str = "",
        use_direct: bool | None = None,
    ) -> dict[str, Any]:
        """Create real native Tianzheng 3D TDbWall entities completely OFF-SCREEN in a Side Database.

        v0.7.0: when ``template_wall_dwg`` is omitted, walls are created DIRECTLY via RXClass.Create +
        TDbWall::SetBaseCurve (no unit_wall.dwg prototype needed); falls back to prototype cloning on failure.
        """
        w = [{"x1": float(a), "y1": float(b), "x2": float(c), "y2": float(d)} for a, b, c, d in segments]
        payload: dict[str, Any] = {
            "session_id": session_id,
            "walls": w,
            "height": float(height),
            "thickness": float(thickness),
            "elevation": float(elevation),
        }
        if usage:
            payload["usage"] = usage
        if template_wall_dwg:
            payload["template_wall_dwg"] = template_wall_dwg
        if use_direct is not None:
            payload["use_direct"] = bool(use_direct)
        return self.call("bg_clone_walls", payload)

    def bg_clone_walls(
        self,
        session_id: str,
        template_wall_dwg: str,
        segments: Sequence[tuple[float, float, float, float]],
        height: float = 3600.0,
        thickness: float = 240.0,
        elevation: float = 0.0,
    ) -> dict[str, Any]:
        return self.bg_walls(
            session_id,
            segments,
            height=height,
            thickness=thickness,
            elevation=elevation,
            template_wall_dwg=template_wall_dwg,
        )

    def bg_objects(
        self,
        session_id: str,
        kind: str,
        instances: Sequence[dict[str, Any]],
        prototype_dwg: str = "",
        filter_class: str = "",
        use_direct: bool | None = None,
    ) -> dict[str, Any]:
        """Create native Tianzheng T20/T30 objects off-screen in a Side Database.

        v0.9.0: ``column``, ``opening``, and ``stair`` (``TDbRectStair``) use 100% ZERO-PROTOTYPE
        direct ``RXClass.Create()`` by default when ``prototype_dwg`` is omitted!
        """
        payload: dict[str, Any] = {
            "session_id": session_id,
            "kind": kind,
            "instances": list(instances),
        }
        if prototype_dwg:
            payload["prototype_dwg"] = prototype_dwg
        if filter_class:
            payload["filter_class"] = filter_class
        if use_direct is not None:
            payload["use_direct"] = bool(use_direct)
        return self.call("bg_clone_objects", payload)

    # --- v0.9.0 100% Zero-Prototype Ergonomic Pythonic Builders ---
    def bg_columns(self, session_id: str, instances: Sequence[dict[str, Any]]) -> dict[str, Any]:
        """Create native rectangular or circular TDbColumn entities off-screen with ZERO prototype DWGs."""
        return self.bg_objects(session_id, "column", instances, use_direct=True)

    def bg_openings(
        self,
        session_id: str,
        instances: Sequence[dict[str, Any]],
        auto_bind: bool = False,
        tolerance: float = 260.0,
    ) -> dict[str, Any]:
        """Create native 2D+3D TDbOpening entities (door/window/double/sliding/garage/hole) with ZERO prototype DWGs."""
        res = self.bg_objects(session_id, "opening", instances, use_direct=True)
        if auto_bind and res.get("created_objects", 0) > 0:
            res["bind"] = self.bind_openings(session_id=session_id, tolerance=tolerance)
        return res

    def bg_stairs(self, session_id: str, instances: Sequence[dict[str, Any]]) -> dict[str, Any]:
        """Create native 2D+3D double-flight TDbRectStair entities off-screen with ZERO prototype DWGs."""
        return self.bg_objects(session_id, "stair", instances, use_direct=True)

    def bg_arc_stair(
        self,
        session_id: str,
        cx: float,
        cy: float,
        radius_in: float = 1200.0,
        radius_out: float = 2600.0,
        start_angle: float = 0.0,
        sweep_angle: float = 180.0,
        step_num: int = 20,
        stair_height: float = 3600.0,
        elevation: float = 0.0,
        slab_thick: float = 120.0,
        ascent: int = 0,
        layer: str = "STAIR",
    ) -> dict[str, Any]:
        """Create a native 2D+3D curved/arc staircase (TDbArcStair) directly via RXClass.Create (zero prototypes)."""
        return self.call(
            "bg_create_arc_stair",
            {
                "session_id": session_id,
                "cx": float(cx),
                "cy": float(cy),
                "radius_in": float(radius_in),
                "radius_out": float(radius_out),
                "start_angle": float(start_angle),
                "sweep_angle": float(sweep_angle),
                "step_num": int(step_num),
                "stair_height": float(stair_height),
                "elevation": float(elevation),
                "slab_thick": float(slab_thick),
                "ascent": int(ascent),
                "layer": layer,
            },
        )

    def bg_curtain_walls(
        self,
        session_id: str,
        walls: Sequence[tuple[float, float, float, float] | dict[str, Any]],
        height: float = 3600.0,
        thickness: float = 150.0,
        elevation: float = 0.0,
        col_num: int = 0,
        row_num: int = 0,
        col_u: float = 60.0,
        col_v: float = 120.0,
        row_u: float = 60.0,
        row_v: float = 100.0,
        layer: str = "CURTAIN",
    ) -> dict[str, Any]:
        """Create native 2D+3D straight or curved glass curtain walls (TDbCurtainWall) directly via RXClass.Create."""
        wall_dicts = []
        for w in walls:
            if isinstance(w, dict):
                wall_dicts.append(w)
            else:
                x1, y1, x2, y2 = w
                wall_dicts.append({"x1": float(x1), "y1": float(y1), "x2": float(x2), "y2": float(y2)})
        return self.call(
            "bg_create_curtain_wall",
            {
                "session_id": session_id,
                "walls": wall_dicts,
                "height": float(height),
                "thickness": float(thickness),
                "elevation": float(elevation),
                "col_num": int(col_num),
                "row_num": int(row_num),
                "col_u": float(col_u),
                "col_v": float(col_v),
                "row_u": float(row_u),
                "row_v": float(row_v),
                "layer": layer,
            },
        )

    def bg_dimensions(
        self,
        session_id: str,
        dimensions: Sequence[dict[str, Any]],
        scale: float = 100.0,
        offset: float = -800.0,
        layer: str = "DIM",
    ) -> dict[str, Any]:
        """Create native Tianzheng continuous architectural dimensions (TDbDimension2) directly via RXClass.Create."""
        return self.call(
            "bg_create_dimension",
            {
                "session_id": session_id,
                "dimensions": list(dimensions),
                "scale": float(scale),
                "offset": float(offset),
                "layer": layer,
            },
        )

    def bg_dim_chain(
        self,
        session_id: str,
        points: Sequence[tuple[float, float]],
        offset: float = -800.0,
        scale: float = 100.0,
        texts: Sequence[str] | None = None,
        layer: str = "DIM",
    ) -> dict[str, Any]:
        """Create one continuous native Tianzheng TDbDimension2 chain across 2+ collinear points."""
        item: dict[str, Any] = {
            "points": [[float(x), float(y)] for x, y in points],
            "offset": float(offset),
            "scale": float(scale),
            "layer": layer,
        }
        if texts:
            item["texts"] = list(texts)
        return self.bg_dimensions(session_id, [item], scale=scale, offset=offset, layer=layer)

    # --- v0.7.0 Native Tianzheng operations (zero-RVA, T20 & T30, R20-R25+) ---
    def bind_openings(
        self,
        session_id: str = "",
        tolerance: float = 260.0,
        z_margin: float = 200.0,
        dry_run: bool = False,
        force_rebind: bool = False,
    ) -> dict[str, Any]:
        """Bind floating TDbOpening objects to host TDbWall so walls really cut holes (diagonal walls + multi-story safe)."""
        payload: dict[str, Any] = {
            "tolerance": float(tolerance),
            "z_margin": float(z_margin),
            "dry_run": bool(dry_run),
            "force_rebind": bool(force_rebind),
        }
        if session_id:
            payload["session_id"] = session_id
        return self.call("bind_openings_to_walls", payload)

    def set_column_section(
        self,
        session_id: str = "",
        handles: Sequence[str] | None = None,
        updates: Sequence[dict[str, Any]] | None = None,
        **section: float,
    ) -> dict[str, Any]:
        """Persistently resize native TDbColumn (width/depth or diameter, height, elevation)."""
        payload: dict[str, Any] = {k: float(v) for k, v in section.items() if v is not None}
        if session_id:
            payload["session_id"] = session_id
        if handles:
            payload["handles"] = list(handles)
        if updates:
            payload["updates"] = list(updates)
        return self.call("set_column_section", payload)

    def bg_slab(
        self,
        session_id: str,
        points: Sequence[tuple[float, float]],
        holes: Sequence[Sequence[tuple[float, float]]] | None = None,
        elevation: float = 0.0,
        thickness: float = 120.0,
        layer: str = "SLAB",
    ) -> dict[str, Any]:
        """Create a native TDbSlab (with optional stairwell holes) inside a Side-DB session, zero commands."""
        return self.call("bg_create_slab_or_roof", {
            "session_id": session_id,
            "kind": "slab",
            "points": [{"x": float(x), "y": float(y)} for x, y in points],
            "holes": [[{"x": float(x), "y": float(y)} for x, y in h] for h in (holes or [])],
            "elevation": float(elevation),
            "thickness": float(thickness),
            "layer": layer,
        })

    def bg_roof(
        self,
        session_id: str,
        points: Sequence[tuple[float, float]],
        slope_angle: float = 30.0,
        elevation: float = 0.0,
        eaves: float = 0.0,
        layer: str = "ROOF",
    ) -> dict[str, Any]:
        """Create a native equal-slope TDbSlopeRoof inside a Side-DB session, zero commands."""
        return self.call("bg_create_slab_or_roof", {
            "session_id": session_id,
            "kind": "roof",
            "points": [{"x": float(x), "y": float(y)} for x, y in points],
            "slope_angle": float(slope_angle),
            "elevation": float(elevation),
            "eaves": float(eaves),
            "layer": layer,
        })

    def bg_merge_dwg(
        self,
        session_id: str,
        source_dwg: str,
        include_layers: Sequence[str] | None = None,
        exclude_layers: Sequence[str] | None = None,
        exclude_tianzheng: bool = True,
        exclude_3d: bool = True,
    ) -> dict[str, Any]:
        """Merge filtered annotation layers (axes, dims, labels) from another DWG into a Side-DB session."""
        return self.call("bg_merge_dwg", {
            "session_id": session_id,
            "source_dwg": source_dwg,
            "include_layers": list(include_layers or []),
            "exclude_layers": list(exclude_layers or []),
            "exclude_tianzheng": bool(exclude_tianzheng),
            "exclude_3d": bool(exclude_3d),
        })

    def bg_set_view_3d(self, session_id: str, view: str = "sw", visual_style: str = "Conceptual") -> dict[str, Any]:
        return self.call("bg_set_view_3d", {"session_id": session_id, "view": view, "visual_style": visual_style})

    def bg_inspect(self, session_id: str, limit: int = 200) -> dict[str, Any]:
        return self.call("bg_inspect", {"session_id": session_id, "limit": limit})

    def bg_save(
        self,
        session_id: str,
        path: str,
        close_after: bool = False,
        dwg_version: str = "AC1027",
        tarch_version: str = "t8",
        proxy_graphics: bool = True,
    ) -> dict[str, Any]:
        """Save an off-screen Side Database to disk (defaults to universal 天正8 [tarch_version='t8'] + AC1027 + PROXYGRAPHICS=1
        so the DWG opens 100% natively with identical 2D+3D across T8/T20/T30 and pure AutoCAD! Pass tarch_version='native' for host version)."""
        return self.call(
            "bg_save_drawing",
            {
                "session_id": session_id,
                "path": path,
                "close_after": close_after,
                "dwg_version": dwg_version,
                "tarch_version": tarch_version,
                "proxy_graphics": bool(proxy_graphics),
            },
        )

    def bg_close(self, session_id: str) -> dict[str, Any]:
        return self.call("bg_close_drawing", {"session_id": session_id})

    # --- Mode 2: Hidden Background Tianzheng T20/T30 Worker Process Control ---
    def start_background_worker(self, port: int = 18925, wait_seconds: int = 45, hidden: bool = True) -> dict[str, Any]:
        return self.call("start_background_worker", {"port": port, "wait_seconds": wait_seconds, "hidden": hidden})

    def stop_background_worker(self) -> dict[str, Any]:
        return self.call("stop_background_worker", {})

    def background_worker_status(self) -> dict[str, Any]:
        return self.call("background_worker_status", {})

    def set_default_mode(self, mode: str = "background") -> dict[str, Any]:
        return self.call("set_default_mode", {"mode": mode})

    # --- Mode 3: Native GB/T A3 Vector PDF Blueprint Plotting ---
    def prepare_plot_dwg(self, source_dwg: str, output_dwg: str, **kwargs: Any) -> dict[str, Any]:
        payload: dict[str, Any] = {"source_dwg": source_dwg, "output_dwg": output_dwg}
        payload.update(kwargs)
        return self.call("prepare_plot_dwg", payload)

    def plot_pdf(self, output_pdf: str, **kwargs: Any) -> dict[str, Any]:
        payload: dict[str, Any] = {"output_pdf": output_pdf}
        payload.update(kwargs)
        return self.call("plot_pdf", payload)

    def batch_plot_pdf(self, sheets: list[dict[str, Any]], **kwargs: Any) -> dict[str, Any]:
        payload: dict[str, Any] = {"sheets": sheets}
        payload.update(kwargs)
        return self.call("batch_plot_pdf", payload)

    def plot_booklet(self, sheets: list[dict[str, Any]], booklet_pdf: str, **kwargs: Any) -> dict[str, Any]:
        """Batch-frame & plot all sheets via native AutoCAD PlotEngine, then merge into one multi-page PDF booklet."""
        import os
        import pymupdf

        res = self.batch_plot_pdf(sheets, **kwargs)
        out_doc = pymupdf.open()
        merged_pages = 0
        for item in res.get("results", []):
            p = item.get("output_pdf", "")
            if item.get("ok") and p and os.path.exists(p):
                with pymupdf.open(p) as src:
                    out_doc.insert_pdf(src)
                    merged_pages += len(src)
        if merged_pages > 0:
            os.makedirs(os.path.dirname(os.path.abspath(booklet_pdf)), exist_ok=True)
            out_doc.save(booklet_pdf, deflate=True, garbage=3)
        out_doc.close()
        res["booklet_pdf"] = booklet_pdf
        res["merged_pages"] = merged_pages
        return res


def discover_url(port_start: int = 18924, port_end: int = 18934, timeout: float = 3.5) -> str:
    """Concurrently scan local ports 18924..18934 and return the first live TianzhengNativePlugin base URL."""
    from concurrent.futures import ThreadPoolExecutor

    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def _probe(port: int) -> tuple[int, str | None]:
        url = f"http://127.0.0.1:{port}"
        try:
            with opener.open(f"{url}/health", timeout=timeout) as r:
                data = json.loads(r.read().decode("utf-8"))
                if data.get("ok") and data.get("server") == "tianzheng-native-mcp":
                    return port, url
        except Exception:
            pass
        return port, None

    ports = list(range(port_start, port_end + 1))
    with ThreadPoolExecutor(max_workers=len(ports)) as pool:
        results = sorted(pool.map(_probe, ports), key=lambda x: x[0])
    for _, url in results:
        if url:
            return url
    return DEFAULT_URL


def connect(base_url: str = "", background: bool = False, timeout: float = 60.0) -> TianzhengClient:
    """Connect to TianzhengNativePlugin (auto-discovers active port 18924..18934 when base_url is omitted)."""
    url = base_url.strip() if base_url else discover_url()
    return TianzhengClient(base_url=url, timeout=timeout, background=background)


def connect_t20(
    base_url: str = DEFAULT_URL,
    background: bool = False,
    timeout: float = 60.0,
    strict: bool = False,
) -> TianzhengClient:
    """Connect to the local Tianzheng instance (preferring T20 baseline; T30 is upward compatible).
    If strict=True, raises TianzhengError when the detected edition is not T20."""
    client = TianzhengClient(base_url=base_url, timeout=timeout, background=background)
    ed = client.edition()
    if strict and not ed.upper().startswith("T20"):
        raise TianzhengError(f"Expected Tianzheng T20 baseline, got: {ed}")
    return client


def connect_background(timeout: float = 90.0) -> TianzhengClient:
    """Connect directly to the hidden background Tianzheng T20/T30 worker (auto-starting it via port 18924 if needed!)."""
    fg = TianzhengClient(DEFAULT_URL, timeout=timeout, background=False)
    st = fg.background_worker_status()
    if not st.get("worker_running"):
        fg.start_background_worker(wait_seconds=60, hidden=True)
    return TianzhengClient(DEFAULT_BG_URL, timeout=timeout, background=False)
