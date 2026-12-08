#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""End-to-end live test for TianzhengNativePlugin v0.2.0 (http://127.0.0.1:18924/mcp)."""

import json
import time
import urllib.request

MCP_URL = "http://127.0.0.1:18924/mcp"
HEALTH_URL = "http://127.0.0.1:18924/health"


def http_get(url):
    with urllib.request.urlopen(url, timeout=10) as r:
        return json.loads(r.read().decode("utf-8"))


def mcp_call(tool_name, arguments=None, req_id=1):
    payload = {
        "jsonrpc": "2.0",
        "id": req_id,
        "method": "tools/call",
        "params": {"name": tool_name, "arguments": arguments or {}},
    }
    data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        MCP_URL,
        data=data,
        headers={"Content-Type": "application/json; charset=utf-8"},
        method="POST",
    )
    t0 = time.time()
    with urllib.request.urlopen(req, timeout=60) as r:
        resp = json.loads(r.read().decode("utf-8"))
    dt = time.time() - t0
    if "error" in resp:
        raise RuntimeError(f"RPC error ({dt:.2f}s): {resp['error']}")
    text = resp["result"]["content"][0]["text"]
    return json.loads(text), dt


def main():
    print("1) Checking /health ...")
    h = http_get(HEALTH_URL)
    print("  ", h)

    print("\n2) Creating fresh Tianzheng drawing ...")
    res, dt = mcp_call("new_drawing")
    print(f"   ({dt:.2f}s)", res)

    print("\n3) Batch creating 1F exterior walls (height=3900, thickness=240, elevation=0) ...")
    res, dt = mcp_call("batch_create_walls", {
        "walls": [
            {"x1": 0, "y1": 0, "x2": 11760, "y2": 0},
            {"x1": 11760, "y1": 0, "x2": 11760, "y2": 12764},
            {"x1": 11760, "y1": 12764, "x2": 0, "y2": 12764},
            {"x1": 0, "y1": 12764, "x2": 0, "y2": 0},
        ],
        "height": 3900,
        "thickness": 240,
        "elevation": 0,
        "usage": "外墙",
    })
    print(f"   ({dt:.2f}s) ok={res.get('ok')} created={res.get('created_walls')} errors={res.get('prop_errors')}")

    print("\n4) Batch creating 1F interior partition walls (height=3900, thickness=120, elevation=0) ...")
    res2, dt = mcp_call("batch_create_walls", {
        "walls": [
            {"x1": 4080, "y1": 0, "x2": 4080, "y2": 12764},
            {"x1": 7680, "y1": 0, "x2": 7680, "y2": 12764},
        ],
        "height": 3900,
        "thickness": 120,
        "elevation": 0,
        "usage": "内墙",
    })
    print(f"   ({dt:.2f}s) ok={res2.get('ok')} created={res2.get('created_walls')} errors={res2.get('prop_errors')}")

    print("\n5) Batch creating 2F exterior walls stacked on top (height=3600, thickness=240, elevation=3900) ...")
    res3, dt = mcp_call("batch_create_walls", {
        "walls": [
            {"x1": 0, "y1": 2500, "x2": 11760, "y2": 2500},
            {"x1": 11760, "y1": 2500, "x2": 11760, "y2": 12764},
            {"x1": 11760, "y1": 12764, "x2": 0, "y2": 12764},
            {"x1": 0, "y1": 12764, "x2": 0, "y2": 2500},
        ],
        "height": 3600,
        "thickness": 240,
        "elevation": 3900,
        "usage": "外墙",
    })
    print(f"   ({dt:.2f}s) ok={res3.get('ok')} created={res3.get('created_walls')} errors={res3.get('prop_errors')}")

    print("\n6) Switching to SW Isometric 3D Conceptual view ...")
    res4, dt = mcp_call("set_view_3d", {"view": "sw", "visual_style": "Conceptual"})
    print(f"   ({dt:.2f}s) ok={res4.get('ok')} style={res4.get('applied_visual_style')}")

    time.sleep(0.5)
    shot = r"%USERPROFILE%\.gemini\antigravity\scratch\tianzheng-native-mcp\test_3d_view_v2.png"
    res5, dt = mcp_call("capture_viewport", {"path": shot})
    print(f"\n7) Captured 2-story 3D viewport ({dt:.2f}s):", res5)

    print("\n8) Opening existing 一层平面图_132.dwg, upgrading ALL 26 walls to Height=3900, switching to 3D ...")
    res6, dt = mcp_call("open_drawing", {"path": r"%USERPROFILE%\.gemini\antigravity\scratch\hkd_cad_132\一层平面图_132.dwg"})
    print(f"   open ({dt:.2f}s):", res6)
    res7, dt = mcp_call("set_tianzheng_props", {"filter_class": "Wall", "properties": {"Height": 3900}})
    print(f"   set Height=3900 ({dt:.2f}s): updated={res7.get('updated_count')} errors={res7.get('errors')}")
    res8, dt = mcp_call("set_view_3d", {"view": "sw", "visual_style": "Conceptual"})
    print(f"   3D view ({dt:.2f}s):", res8.get("ok"), res8.get("applied_visual_style"))
    time.sleep(0.5)
    shot2 = r"%USERPROFILE%\.gemini\antigravity\scratch\tianzheng-native-mcp\test_1F_3d_view.png"
    res9, dt = mcp_call("capture_viewport", {"path": shot2})
    print(f"   Captured 1F 3D viewport ({dt:.2f}s):", res9)


if __name__ == "__main__":
    main()
