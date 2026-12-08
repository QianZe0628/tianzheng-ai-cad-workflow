#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Batch plot any directory of Tianzheng/AutoCAD DWGs into a GB/T 50001 A3 vector PDF booklet via TianzhengNativePlugin v0.5+."""

from __future__ import annotations

import argparse
import glob
import json
import os
import sys
import time
import urllib.request

import pymupdf

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, REPO_ROOT)
import pytianzheng as tz


def find_plugin_port() -> int:
    for port in range(18924, 18936):
        try:
            with urllib.request.urlopen(f"http://127.0.0.1:{port}/health", timeout=1.5) as r:
                d = json.loads(r.read().decode("utf-8"))
                if str(d.get("version", "")).startswith("0.5"):
                    return port
        except Exception:
            pass
    raise RuntimeError("No running TianzhengNativePlugin v0.5+ HTTP MCP server found on ports 18924..18935.")


def main():
    ap = argparse.ArgumentParser(description="Batch plot DWGs into a GB/T 50001 A3 monochrome vector PDF booklet.")
    ap.add_argument("input_dir", help="Directory containing .dwg files")
    ap.add_argument("-o", "--output", default="施工图集_A3.pdf", help="Output merged PDF booklet path")
    ap.add_argument("--project", default="建筑施工图", help="Project name in title block")
    ap.add_argument("--draw", default="注册建筑师", help="Drafter name in left signature strip")
    ap.add_argument("--port", type=int, default=0, help="Plugin HTTP port (auto-detect if omitted)")
    args = ap.parse_args()

    port = args.port or find_plugin_port()
    client = tz.TianzhengClient(base_url=f"http://127.0.0.1:{port}", timeout=180.0)
    dwgs = sorted(glob.glob(os.path.join(args.input_dir, "*.dwg")))
    if not dwgs:
        raise SystemExit(f"No .dwg files found in {args.input_dir}")

    pdf_dir = os.path.join(args.input_dir, "pdf_sheets")
    os.makedirs(pdf_dir, exist_ok=True)
    out_doc = pymupdf.open()
    t0 = time.time()

    for idx, src in enumerate(dwgs, 1):
        stem = os.path.splitext(os.path.basename(src))[0]
        out_pdf = os.path.join(pdf_dir, f"{stem}_A3.pdf")
        is3d = ("三维" in stem or "3d" in stem.lower())
        sheet = {
            "dwg_path": os.path.abspath(src),
            "output_pdf": os.path.abspath(out_pdf),
            "title": stem,
            "drawing_no": f"建施-{idx:02d}",
            "page_no": str(idx),
            "scale_text": "轴测" if is3d else "1:100",
            "hide_3d_layers": not is3d,
            "is_3d_sheet": is3d,
            "force_monochrome": not is3d,
            "ctb": "acad.ctb" if is3d else "monochrome.ctb",
        }
        print(f"[{idx}/{len(dwgs)}] Plotting {stem} ...", flush=True)
        res = client.batch_plot_pdf([sheet], project_name=args.project, sign_draw=args.draw)
        item = (res.get("results") or [res])[0]
        if item.get("ok") and os.path.exists(out_pdf):
            with pymupdf.open(out_pdf) as sdoc:
                out_doc.insert_pdf(sdoc)

    out_path = args.output if os.path.isabs(args.output) else os.path.join(args.input_dir, args.output)
    out_doc.save(out_path, deflate=True, garbage=3)
    pages = len(out_doc)
    out_doc.close()
    print(f"Done in {time.time() - t0:.2f}s -> {out_path} ({pages} pages)")


if __name__ == "__main__":
    main()
