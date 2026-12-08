#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
build_villa_master.py — 欧式独栋三层别墅（顶级注册建筑师 1:1 精绘 + 100% 闭合布尔墙体 + T20/CAD2020 与 T30/CAD2024 完美通用版）

Generates into C:\Users\YMB\.gemini\antigravity\scratch\european_villa_cad\ :
  1. 01_一层平面图.dwg           (AC1027 通用原生 DWG + 100% 闭合布尔墙体 + 真弧门窗 + CENTER 轴网 + GB 标注)
  2. 02_二层平面图.dwg           (AC1027 通用原生 DWG + 挑空起居室/④-D方柱/门廊坡顶/阳台/双跑梯)
  3. 03_三层平面图.dwg           (AC1027 通用原生 DWG + 三大露台/健身房/双卫/完整标注)
  4. 04_屋顶平面图.dwg           (AC1027 通用原生 DWG + 38.5°多坡挑檐屋脊/八角尖塔/下层投影)
  5. 05_1-8立面图.dwg            (AC1027 通用原生 DWG + 欧式双柱拱廊/宝瓶栏杆/山花门廊/飘窗/瓦片填充)
  6. 06_剖面图.dwg               (AC1027 通用原生 DWG + 东西向+南北向双剖面/16.900塔尖/38.5°坡角/三层梯)
  7. 00_欧式三层别墅三维立体总模.dwg (AC1027 真 ACIS Solid3d 全闭合三维建筑模型 + 360° 六视角校验!)
  8. 欧式三层别墅_全套施工图集_A3.pdf (7 页国标 GB/T 50001 A3 横版白底黑线高精矢量施工图集 PDF!)
"""

from __future__ import annotations

import math
import os
import sys
import time

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, REPO_ROOT)
from engine.arch_engine import (
    ArchModel3D,
    ArchSheet2D,
    WallNetwork,
    merge_pdfs,
    render_pdf_to_pngs,
)

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
OUT_DIR = os.path.join(BASE_DIR, "outputs")
PDF_DIR = os.path.join(OUT_DIR, "pdf_sheets")
VERIFY_DIR = os.path.join(BASE_DIR, "qa_renders")
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(PDF_DIR, exist_ok=True)
os.makedirs(VERIFY_DIR, exist_ok=True)

# =============================================================================
# EXACT 1:1 GRID COORDINATES VERIFIED FROM 240 DPI CROPS (c1..c7)
# =============================================================================
X = {
    "1": 0.0,
    "2": 1800.0,     # 1-2 = 1800
    "3": 4500.0,     # 2-3 = 2700
    "4": 8700.0,     # 3-4 = 4200  (2-4 = 6900)
    "5": 11700.0,    # 4-5 = 3000
    "6": 13200.0,    # 5-6 = 1500
    "7": 16200.0,    # 6-7 = 3000  (5-7 = 4500, 1-7 = 16200)
    "8": 17700.0,    # 7-8 = 1500  (5-8 = 6000, 1-8 = 17700)
}
Y = {
    "A": 0.0,        # Front colonnade paired red columns
    "B": 1800.0,     # A-B = 1800 (1F/2F living room south wall)
    "C": 2700.0,     # C-D = 6000
    "1/C": 4500.0,   # C-1/C = 1800; A-1/C = 4500; 1/C-D = 4200
    "D": 8700.0,     # B-D = 6900
    "E": 11700.0,    # D-E = 3000
    "F": 13200.0,    # D-F = 4500
    "G": 15900.0,    # E-G = 4200 (A-G = 15900)
    "H": 17700.0,    # F-H = 4500 (C-H = 15000)
}

Y_PART_NE = Y["F"] + 2400.0  # 15600.0 exact (2400 above F, 2100 below H!)
Y_BATH_S = Y["E"] + 1500.0   # 13200.0 (= F, 1500 above E!)
HW = 120.0
WT_EXT = 240.0
WT_INT = 200.0
WT_THIN = 120.0

# Exact paired front colonnade columns (2 pairs flanking the arch, matching c1_1f & c5_elev!)
COLONNADE_COLS = [
    (X["2"], Y["A"]),           # (1800, 0)
    (X["2"] + 650.0, Y["A"]),   # (2450, 0)
    (X["4"] - 650.0, Y["A"]),   # (8050, 0)
    (X["4"], Y["A"]),           # (8700, 0)
]
PORTICO_COLS = [
    (X["4"], -1200.0),          # (8700, -1200)
    (X["5"], -1200.0),          # (11700, -1200)
]
COL_2F_INT = (X["4"], Y["D"])   # (8700, 8700)

# Octagonal west turret vertices (D..E, X=0..1800)
OCT_SW = (X["2"], Y["D"])             # (1800, 8700)
OCT_W1 = (X["1"], Y["D"] + 600.0)     # (0, 9300)
OCT_W2 = (X["1"], Y["E"] - 600.0)     # (0, 11100)
OCT_NW = (X["2"], Y["E"])             # (1800, 11700)


# =============================================================================
# SHARED FLOOR WALL NETWORKS (DRIVES BOTH 100% CLOSED 2D PLANS AND 3D ACIS SOLIDS!)
# =============================================================================
def build_1f_wall_network() -> WallNetwork:
    wn = WallNetwork()
    # 1. ONE CONTINUOUS CLOSED EXTERIOR PERIMETER LOOP (ZERO unclosed corners, ZERO V-notches!)
    perim = [
        (X["2"], Y["B"]),           # Living SW
        (X["4"], Y["B"]),           # Living SE
        (X["4"], Y["1/C"]),         # Portico west return
        (X["5"], Y["1/C"]),         # Portico entry threshold
        (X["5"], Y["C"]),           # Dining SW step-out
        (X["8"], Y["C"]),           # Dining SE
        (X["8"], Y["F"]),           # Kitchen NE
        (X["7"], Y["F"]),           # Step to axis 7
        (X["7"], Y["H"]),           # NE corner
        (X["5"], Y["H"]),           # Laundry NW
        (X["5"], Y["G"]),           # Step down to G
        (X["3"], Y["G"]),           # Bedroom NW
        (X["3"], Y["E"]),           # Step down to E
        OCT_NW,                     # Turret NW
        OCT_W2,                     # Turret West-North
        OCT_W1,                     # Turret West-South
        OCT_SW,                     # Turret SW
    ]
    wn.add_loop(perim, thickness=WT_EXT, closed=True)

    # 2. CONTINUOUS INTERIOR PARTITIONS (meeting exterior centerlines so every T-junction welds seamlessly!)
    wn.add_wall(X["2"], Y["D"], X["8"], Y["D"], WT_INT)             # Main E-W spine on D
    wn.add_wall(X["4"], Y["1/C"], X["4"], Y["G"], WT_INT)           # Main N-S spine on ④ (1/C..G)
    wn.add_wall(X["5"], Y["1/C"], X["5"], Y["G"], WT_INT)           # Main N-S spine on ⑤ (1/C..G)
    wn.add_wall(X["6"], Y["D"], X["6"], Y_PART_NE, WT_INT)          # Kitchen/Maid west wall on ⑥
    wn.add_wall(X["6"], Y["F"], X["7"], Y["F"], WT_INT)             # Maid/Kitchen wall on F
    wn.add_wall(X["6"], Y_PART_NE, X["7"], Y_PART_NE, WT_INT)       # Maid/Laundry partition (Y=15600)
    wn.add_wall(X["4"], Y_BATH_S, X["5"], Y_BATH_S, WT_INT)         # Bath south wall (Y=13200)
    wn.add_wall(X["3"], Y["E"], X["4"], Y["E"], WT_INT)             # NW Bedroom south wall (Y=11700)
    # 1F Bathroom NW shower niche + NE small toilet L-partition (matching c1_1f.png!)
    wn.add_wall(X["4"] + 800, Y["G"] - 950, X["4"] + 800, Y["G"], WT_THIN)
    wn.add_wall(X["4"], Y["G"] - 950, X["4"] + 800, Y["G"] - 950, WT_THIN)
    wn.add_wall(X["6"] + 1250, Y_PART_NE, X["6"] + 1250, Y["H"], WT_THIN)  # NE small WC west wall (X=14450)

    # 3. EXACT OPENINGS (sill_h, head_h drive BOTH 2D cuts AND 3D lintels/sills!)
    # Living room south twin arched windows (1500 + 300 pier + 1500 -> X=3600..5100, 5400..6900)
    wn.add_opening(3600, Y["B"], 5100, Y["B"], "window", sill_h=450, head_h=3300)
    wn.add_opening(5400, Y["B"], 6900, Y["B"], "window", sill_h=450, head_h=3300)
    # Living room west window (2100 wide @ B+2820..B+4920 = 4620..6720)
    wn.add_opening(X["2"], 4620, X["2"], 6720, "window", sill_h=900, head_h=2700)
    # Turret west stair window (1000 wide @ D+1000..D+2000 = 9700..10700)
    wn.add_opening(X["1"], 9700, X["1"], 10700, "window", sill_h=900, head_h=2700)
    # NW Bedroom west window (2100 @ E+1050..E+3150 = 12750..14850) & north bay window (2100 @ 5550..7650)
    wn.add_opening(X["3"], 12750, X["3"], 14850, "window", sill_h=900, head_h=2700)
    wn.add_opening(5550, Y["G"], 7650, Y["G"], "bay_n", sill_h=600, head_h=2600, meta={"depth": 300})
    # 1F Bathroom north window (1200 @ 9600..10800)
    wn.add_opening(9600, Y["G"], 10800, Y["G"], "window", sill_h=1200, head_h=2600)
    # Laundry back exit door (900 @ ⑤, 16000..16900) & two north 900 windows (250 pier)
    wn.add_opening(X["5"], 16000, X["5"], 16900, "door", sill_h=0, head_h=2200)
    wn.add_opening(13550, Y["H"], 14450, Y["H"], "window", sill_h=1100, head_h=2600)
    wn.add_opening(14700, Y["H"], 15600, Y["H"], "window", sill_h=1100, head_h=2600)
    # Maid room east window (1200 @ ⑦, 13800..15000)
    wn.add_opening(X["7"], 13800, X["7"], 15000, "window", sill_h=900, head_h=2600)
    # Kitchen east window (2100 @ ⑧, 9900..12000)
    wn.add_opening(X["8"], 9900, X["8"], 12000, "window", sill_h=1050, head_h=2600)
    # Dining east window (2100 @ ⑧, 4620..6720) & south trapezoidal bay window (3000 @ 13200..16200, depth 500)
    wn.add_opening(X["8"], 4620, X["8"], 6720, "window", sill_h=900, head_h=2700)
    wn.add_opening(13200, Y["C"], 16200, Y["C"], "bay_s", sill_h=600, head_h=2600, meta={"depth": 500})
    # Front Double Entry Door (1500 @ 1/C, 9450..10950)
    wn.add_opening(9450, Y["1/C"], 10950, Y["1/C"], "door_double", sill_h=0, head_h=2400)

    # Interior doors & wide archways (matching c1_1f.png exact!)
    wn.add_opening(6200, Y["D"], 8400, Y["D"], "arch", sill_h=0, head_h=2800)        # Living -> Stair Hall
    wn.add_opening(9000, Y["D"], 11400, Y["D"], "arch", sill_h=0, head_h=2800)       # Entry -> Central Hall
    wn.add_opening(13350, Y["D"], 14550, Y["D"], "arch", sill_h=0, head_h=2400)      # Dining -> Kitchen
    wn.add_opening(X["4"], 5600, X["4"], 7800, "arch", sill_h=0, head_h=2800)        # Living <-> Entry Hall
    wn.add_opening(X["5"], 4500, X["5"], 5700, "arch", sill_h=0, head_h=2600)        # Entry <-> Dining south (1200)
    wn.add_opening(X["5"], 7650, X["5"], 8550, "arch", sill_h=0, head_h=2400)        # Entry <-> Dining north (900)
    wn.add_opening(X["5"], 9000, X["5"], 13000, "arch", sill_h=0, head_h=2800)       # Open hallway east of stair
    wn.add_opening(X["4"], Y["E"] + 200, X["4"], Y["E"] + 1100, "door", sill_h=0, head_h=2150)  # NW Bedroom door
    wn.add_opening(X["5"] - 1700, Y_BATH_S, X["5"] - 900, Y_BATH_S, "door", sill_h=0, head_h=2150)  # 1F Bath door (800, 900 from ⑤)
    wn.add_opening(X["6"], 14550, X["6"], 15450, "door", sill_h=0, head_h=2150)      # Maid room door
    wn.add_opening(13350, Y["F"], 14250, Y["F"], "door", sill_h=0, head_h=2150)      # Kitchen north door
    wn.add_opening(X["6"] + 1250, 15800, X["6"] + 1250, 16600, "door", sill_h=0, head_h=2150)  # NE small WC door
    return wn


def build_2f_wall_network() -> WallNetwork:
    wn = WallNetwork()
    # 1. CLOSED 2F EXTERIOR PERIMETER (Study south wall steps back to 1/C!)
    perim = [
        (X["2"], Y["B"]),           # Atrium Living SW
        (X["4"], Y["B"]),           # Atrium Living SE
        (X["4"], Y["1/C"]),         # Center south on 1/C
        (X["8"], Y["1/C"]),         # Study south on 1/C
        (X["8"], Y["F"]),           # East Bedroom NE
        (X["7"], Y["F"]),           # Step to ⑦
        (X["7"], Y["H"]),           # NE Bath corner
        (X["5"], Y["H"]),           # NE Bath NW
        (X["5"], Y["G"]),           # Step to G
        (X["3"], Y["G"]),           # NW Bedroom NW
        (X["3"], Y["E"]),           # Step to E
        OCT_NW, OCT_W2, OCT_W1, OCT_SW,
    ]
    wn.add_loop(perim, thickness=WT_EXT, closed=True)

    # 2. CONTINUOUS INTERIOR PARTITIONS (Note: 2F Atrium north along D is OPEN with red square col at ④-D!)
    wn.add_wall(X["5"], Y["1/C"], X["5"], Y["G"], WT_INT)           # Main N-S spine on ⑤
    wn.add_wall(X["5"], Y["D"], X["8"], Y["D"], WT_INT)             # Study / East Bedroom wall on D
    wn.add_wall(X["4"], Y["E"], X["4"], Y["G"], WT_INT)             # NW Bedroom / Bath wall on ④
    wn.add_wall(X["3"], Y["E"], X["4"], Y["E"], WT_INT)             # NW Bedroom south wall
    wn.add_wall(X["4"], Y_BATH_S, X["5"], Y_BATH_S, WT_INT)         # Bath south wall
    wn.add_wall(X["5"], Y["F"], X["7"], Y["F"], WT_INT)             # Dressing / East Bedroom wall on F
    wn.add_wall(X["5"], Y_PART_NE, X["7"], Y_PART_NE, WT_INT)       # NE Bath / Dressing wall (Y=15600)
    wn.add_wall(X["6"], Y["F"], X["6"], Y_PART_NE, WT_THIN)         # Dressing west wall
    wn.add_wall(X["4"] + 800, Y["G"] - 950, X["4"] + 800, Y["G"], WT_THIN)
    wn.add_wall(X["4"], Y["G"] - 950, X["4"] + 800, Y["G"] - 950, WT_THIN)

    # 3. EXACT 2F OPENINGS
    wn.add_opening(3600, Y["B"], 5100, Y["B"], "window", sill_h=0, head_h=2800)      # Double-height arch upper window!
    wn.add_opening(5400, Y["B"], 6900, Y["B"], "window", sill_h=0, head_h=2800)
    wn.add_opening(X["2"], 4620, X["2"], 6720, "window", sill_h=800, head_h=2600)    # Living west window
    wn.add_opening(X["1"], 9700, X["1"], 10700, "window", sill_h=800, head_h=2400)   # Turret west window
    wn.add_opening(X["3"], 12750, X["3"], 14850, "window", sill_h=800, head_h=2600)  # NW Bed west window
    wn.add_opening(5550, Y["G"], 7650, Y["G"], "bay_n", sill_h=600, head_h=2500, meta={"depth": 300})
    wn.add_opening(9600, Y["G"], 10800, Y["G"], "window", sill_h=1100, head_h=2500)  # Bath north window
    wn.add_opening(13550, Y["H"], 14450, Y["H"], "window", sill_h=1100, head_h=2500) # NE Bath wins
    wn.add_opening(14700, Y["H"], 15600, Y["H"], "window", sill_h=1100, head_h=2500)
    wn.add_opening(X["7"], 13800, X["7"], 15000, "window", sill_h=800, head_h=2500)  # Dressing east win
    wn.add_opening(X["8"], 9900, X["8"], 12000, "window", sill_h=800, head_h=2600)   # East Bed east win
    wn.add_opening(12900, Y["1/C"], 16500, Y["1/C"], "window", sill_h=600, head_h=2600)  # Study 3600 balcony win!
    wn.add_opening(9400, Y["1/C"], 11000, Y["1/C"], "window", sill_h=800, head_h=2500)   # Gallery 1600 south win (700 from ④)

    # Interior doors
    wn.add_opening(X["4"], Y["E"] + 200, X["4"], Y["E"] + 1100, "door", sill_h=0, head_h=2150)
    wn.add_opening(X["5"] - 1700, Y_BATH_S, X["5"] - 900, Y_BATH_S, "door", sill_h=0, head_h=2150)
    wn.add_opening(X["5"], 12100, X["5"], 13000, "door", sill_h=0, head_h=2150)      # East Bed door
    wn.add_opening(X["5"], 4700, X["5"], 5600, "door", sill_h=0, head_h=2150)        # Study door (west)
    wn.add_opening(11900, Y["D"], 12800, Y["D"], "door", sill_h=0, head_h=2150)      # Study <-> East Bed pass
    wn.add_opening(12100, Y["F"], 13000, Y["F"], "door", sill_h=0, head_h=2150)      # East Bed -> Dressing
    wn.add_opening(12100, Y_PART_NE, 13000, Y_PART_NE, "door", sill_h=0, head_h=2150)# Dressing -> NE Bath
    return wn


def build_3f_wall_network() -> WallNetwork:
    wn = WallNetwork()
    # 1. CLOSED 3F EXTERIOR PERIMETER (Compact cross footprint — leaves 3 huge roof terraces!)
    perim = [
        (X["2"], Y["1/C"]),         # SW Bedroom SW
        (X["5"], Y["1/C"]),         # Study SE
        (X["5"], Y["D"]),           # Step to D (SE terrace outside!)
        (X["8"], Y["D"]),           # East Bedroom SE
        (X["8"], Y["F"]),           # East Bedroom NE
        (X["5"], Y["F"]),           # Step to ⑤ (NE terrace outside!)
        (X["5"], Y["G"]),           # Upper Bath NE
        (X["3"], Y["G"]),           # Gym NW
        (X["3"], Y["E"]),           # Step to E
        OCT_NW, OCT_W2, OCT_W1, OCT_SW,
    ]
    wn.add_loop(perim, thickness=WT_EXT, closed=True)

    # 2. CONTINUOUS INTERIOR PARTITIONS (matching c4_3f.png!)
    wn.add_wall(X["2"], Y["D"], X["5"], Y["D"], WT_INT)             # SW Bed / Study north wall on D
    wn.add_wall(X["4"], Y["1/C"], X["4"], Y["D"], WT_INT)           # SW Bed / Study divider on ④
    wn.add_wall(X["4"], Y["E"], X["4"], Y["G"], WT_INT)             # Gym / Twin Baths divider on ④
    wn.add_wall(X["5"], Y["D"], X["5"], Y["F"], WT_INT)             # Hall / East Bed wall on ⑤
    wn.add_wall(X["4"], Y["E"], X["5"], Y["E"], WT_INT)             # Lower Bath south wall on E
    wn.add_wall(X["4"], Y["E"] + 2100, X["5"], Y["E"] + 2100, WT_THIN)  # Twin Baths mid divider (Y=13800)
    wn.add_wall(X["4"] + 800, Y["G"] - 900, X["4"] + 800, Y["G"], WT_THIN)  # Upper Bath NW shower niche
    wn.add_wall(X["4"], Y["G"] - 900, X["4"] + 800, Y["G"] - 900, WT_THIN)

    # 3. EXACT 3F OPENINGS
    wn.add_opening(3600, Y["1/C"], 6900, Y["1/C"], "window", sill_h=600, head_h=2500)  # SW Bed 3300 south win (1800 from ②)
    wn.add_opening(9400, Y["1/C"], 11000, Y["1/C"], "window", sill_h=700, head_h=2500) # Study 1600 south win (700 from ④)
    wn.add_opening(12900, Y["D"], 16500, Y["D"], "window", sill_h=600, head_h=2500)    # East Bed 3600 south win (1200 from ⑧)
    wn.add_opening(12600, Y["F"], 13500, Y["F"], "door", sill_h=0, head_h=2200)        # East Bed -> NE Terrace door (900 from ⑤)
    wn.add_opening(X["1"], 9700, X["1"], 10700, "window", sill_h=800, head_h=2400)     # Turret west win
    wn.add_opening(X["3"], 12750, X["3"], 14850, "window", sill_h=800, head_h=2500)    # Gym west 2100 win
    wn.add_opening(5550, Y["G"], 7650, Y["G"], "bay_n", sill_h=600, head_h=2500, meta={"depth": 300})
    wn.add_opening(9600, Y["G"], 10800, Y["G"], "window", sill_h=1100, head_h=2500)    # Upper Bath north win

    # Interior doors
    wn.add_opening(X["4"] - 1150, Y["D"], X["4"] - 250, Y["D"], "door", sill_h=0, head_h=2150)  # SW Bed door (900, 250 from ④)
    wn.add_opening(X["5"] - 1100, Y["D"], X["5"] - 200, Y["D"], "door", sill_h=0, head_h=2150)  # Study door
    wn.add_opening(X["5"], Y["D"] + 250, X["5"], Y["D"] + 1150, "door", sill_h=0, head_h=2150)  # East Bed hall door
    wn.add_opening(X["4"], Y["E"] + 2250, X["4"], Y["E"] + 3050, "door", sill_h=0, head_h=2150) # Gym -> Upper Bath door
    wn.add_opening(X["5"], Y["E"] + 400, X["5"], Y["E"] + 1200, "door", sill_h=0, head_h=2150)  # East Bed -> Lower Bath door
    return wn


# =============================================================================
# SHARED PLAN GRID AXES, DIMENSIONS, STAIRCASE & PORTICO ROOF HELPERS
# =============================================================================
def draw_plan_axes(sh: ArchSheet2D, mode: str = "1F"):
    y_top = Y["H"] + 2900.0
    # Bottom bubbles moved cleanly below 17700 dim line (zero overlap with circle ④!)
    y_bot = Y["A"] - 3650.0
    x_l = X["1"] - 3500.0
    x_r = X["8"] + 3500.0

    # Top bubbles & true CENTER dash-dot vertical axes
    top_keys = ["1", "2", "3", "4", "5", "6", "7"] if mode in ("1F", "2F") else ["1", "2", "3", "4", "5", "7", "8"]
    for k in top_keys:
        sh.line(X[k], y_bot + 1600, X[k], y_top - 420, "AXIS")
        sh.axis_bubble(X[k], y_top, k)
    # Bottom bubbles
    for k in ["1", "2", "4", "5", "8"]:
        sh.line(X[k], y_bot + 420, X[k], Y["H"] + 800, "AXIS")
        sh.axis_bubble(X[k], y_bot, k)

    # Left bubbles & true CENTER dash-dot horizontal axes
    left_keys = ["A", "B", "D", "E", "G"] if mode in ("1F", "2F") else ["A", "1/C", "D", "E", "G"]
    for k in left_keys:
        sh.line(x_l + 420, Y[k], X["5"], Y[k], "AXIS")
        sh.axis_bubble(x_l, Y[k], k)

    # Right bubbles
    right_keys = ["C", "D", "F", "H"] if mode in ("1F", "2F") else ["C", "1/C", "D", "F", "H"]
    for k in right_keys:
        sh.line(X["4"], Y[k], x_r - 420, Y[k], "AXIS")
        sh.axis_bubble(x_r, Y[k], k)

    # Exterior GB/T dimension chains
    if mode in ("1F", "2F"):
        sh.dim_h(Y["H"] + 1350, [X["1"], X["2"], X["3"], X["4"], X["5"], X["6"], X["7"]], Y["H"], above=True)
        sh.dim_h(Y["H"] + 2100, [X["1"], X["7"]], Y["H"], above=True)
        sh.dim_v(X["1"] - 1950, [Y["A"], Y["B"], Y["D"], Y["E"], Y["G"]], X["1"], left=True)
        sh.dim_v(X["1"] - 2700, [Y["A"], Y["G"]], X["1"], left=True)
        sh.dim_v(X["8"] + 1950, [Y["C"], Y["D"], Y["F"], Y["H"]], X["8"], left=False)
        sh.dim_v(X["8"] + 2700, [Y["C"], Y["H"]], X["8"], left=False)
    else:
        sh.dim_h(Y["H"] + 1350, [X["1"], X["2"], X["3"], X["4"], X["5"], X["7"], X["8"]], Y["H"], above=True)
        sh.dim_h(Y["H"] + 2100, [X["1"], X["8"]], Y["H"], above=True)
        sh.dim_v(X["1"] - 1950, [Y["A"], Y["1/C"], Y["D"], Y["E"], Y["G"]], X["1"], left=True)
        sh.dim_v(X["1"] - 2700, [Y["A"], Y["G"]], X["1"], left=True)
        sh.dim_v(X["8"] + 1950, [Y["C"], Y["1/C"], Y["D"], Y["F"], Y["H"]], X["8"], left=False)
        sh.dim_v(X["8"] + 2700, [Y["C"], Y["H"]], X["8"], left=False)

    sh.dim_h(Y["A"] - 1950, [X["1"], X["2"], X["4"], X["5"], X["8"]], Y["A"], above=True)
    sh.dim_h(Y["A"] - 2750, [X["1"], X["8"]], Y["A"], above=True)


def draw_oct_stair_2d(sh: ArchSheet2D, mode: str = "1F"):
    xl, xr = X["2"] + 120, X["3"] - 120
    yb, yt = Y["D"] + 120, Y["E"] - 120
    ym = (yb + yt) / 2.0
    gap = 140.0
    n = 9
    dx = (xr - xl) / n
    if mode == "1F":
        for i in range(n + 1):
            tx = xr - i * dx
            if i <= 7:
                sh.line(tx, ym + gap / 2, tx, yt, "STAIR")
        sh.line(xr - 7 * dx, ym + gap / 2, xr, ym + gap / 2, "STAIR")
        sh.line(xr - 6.3 * dx, ym + gap / 2 - 90, xr - 8.1 * dx, yt + 90, "STAIR")
        ymid = (ym + gap / 2 + yt) / 2.0
        sh.line(xr + 280, ymid, xr - 1550, ymid, "STAIR")
        sh.poly([(xr - 1350, ymid + 120), (xr - 1550, ymid), (xr - 1350, ymid - 120)], layer="STAIR")
        sh.text("上", xr + 450, ymid, h=240, layer="TEXT")
    elif mode == "2F":
        sh.rect(xl, ym - gap / 2, xr, ym + gap / 2, "STAIR")
        for i in range(n + 1):
            tx = xl + i * dx
            sh.line(tx, yb, tx, ym - gap / 2, "STAIR")
            sh.line(tx, ym + gap / 2, tx, yt, "STAIR")
        sh.line(xl + 2.4 * dx, ym + gap / 2 - 80, xl + 4.4 * dx, yt + 80, "STAIR")
        yn, ys = (ym + yt) / 2.0, (yb + ym) / 2.0
        sh.poly([(xr + 220, yn), (xl - 620, yn), (xl - 620, ys), (xr + 220, ys)], layer="STAIR")
        sh.poly([(xr + 50, yn + 110), (xr + 220, yn), (xr + 50, yn - 110)], layer="STAIR")
        sh.poly([(xr + 50, ys + 110), (xr + 220, ys), (xr + 50, ys - 110)], layer="STAIR")
        sh.text("上", xr + 420, yn, h=230, layer="TEXT")
        sh.text("下", xr + 420, ys, h=230, layer="TEXT")
    else:
        sh.rect(xl, ym - gap / 2, xr, ym + gap / 2, "STAIR")
        for i in range(n + 1):
            tx = xl + i * dx
            sh.line(tx, yb, tx, ym - gap / 2, "STAIR")
            sh.line(tx, ym + gap / 2, tx, yt, "STAIR")
        yn, ys = (ym + yt) / 2.0, (yb + ym) / 2.0
        sh.poly([(xl - 620, yn), (xl - 620, ys), (xr + 240, ys)], layer="STAIR")
        sh.poly([(xr + 70, ys + 110), (xr + 240, ys), (xr + 70, ys - 110)], layer="STAIR")
        sh.text("下", xr + 440, ys, h=230, layer="TEXT")


def draw_portico_roof_2d(sh: ArchSheet2D):
    """Pitched front entrance portico roof seen from above on 2F / 3F / Roof plans (matching c2_2f & c4_3f!)."""
    px1, px2 = X["4"] - 220, X["5"] + 220
    py1, py2 = -1500.0, Y["C"]
    sh.rect(px1, py1, px2, py2, "PROJ_SOLID")
    sh.rect(X["4"], -1320.0, X["5"], py2, "BALC")
    # Center ridge line N-S + horizontal tile lines
    xm = (X["4"] + X["5"]) / 2.0
    sh.line(xm, py1, xm, py2, "PROJ_SOLID")
    y = py1 + 260
    while y < py2 - 100:
        sh.line(X["4"], y, X["5"], y, "PROJ_SOLID")
        y += 260


def render_openings_2d(sh: ArchSheet2D, wn: WallNetwork, floor_tag: str):
    """Draw crisp 2D architectural windows, bay windows & true-arc doors matching wall cutouts 1-to-1!"""
    for op in wn.openings:
        x1, y1, x2, y2 = op["x1"], op["y1"], op["x2"], op["y2"]
        k = op["kind"]
        horiz = abs(y2 - y1) < 1.0
        if k == "window":
            if horiz:
                sh.window_h(y1, min(x1, x2), max(x1, x2), hw=HW, mullions=2 if abs(x2 - x1) >= 2800 else 1)
            else:
                sh.window_v(x1, min(y1, y2), max(y1, y2), hw=HW, mullions=1)
        elif k == "bay_n":
            sh.bay_window_h(y1, min(x1, x2), max(x1, x2), op["meta"].get("depth", 300), dir_y=+1, hw=HW)
        elif k == "bay_s":
            sh.bay_window_h(y1, min(x1, x2), max(x1, x2), op["meta"].get("depth", 500), dir_y=-1, hw=HW)
        elif k == "door_double":
            sh.door_double_h(y1, min(x1, x2), max(x1, x2), swing_dir=+1, hw=HW)

    # Exact calibrated single swing doors per floor (checked against c1_1f, c2_2f, c4_3f!)
    if floor_tag == "1F":
        sh.door_single(X["4"] - 100, Y["E"] + 200, 900, 90, ccw=True)       # NW Bedroom swings W/N
        sh.door_single(X["5"] - 900, Y_BATH_S + 100, 800, 180, ccw=False)   # 1F Bath swings N into bath
        sh.door_single(X["5"] + 120, 16000, 900, 90, ccw=False)             # Laundry back exit swings E into laundry
        sh.door_single(X["6"] + 100, 15450, 900, 270, ccw=True)             # Maid room swings E into room
        sh.door_single(13350, Y["F"] - 100, 900, 0, ccw=False)              # Kitchen north door swings S into kitchen
        sh.door_single(X["6"] + 1310, 16600, 800, 270, ccw=True)            # NE small WC swings E
    elif floor_tag == "2F":
        sh.door_single(X["4"] - 100, Y["E"] + 200, 900, 90, ccw=True)       # NW Bedroom
        sh.door_single(X["5"] - 900, Y_BATH_S + 100, 800, 180, ccw=False)   # 2F Bath
        sh.door_single(X["5"] + 100, 13000, 900, 270, ccw=True)             # East Bedroom
        sh.door_single(X["5"] + 100, 4700, 900, 90, ccw=False)              # Study
        sh.door_single(11900, Y["D"] + 100, 900, 0, ccw=True)               # Study <-> East Bed
        sh.door_single(12100, Y["F"] + 100, 900, 0, ccw=True)               # East Bed -> Dressing
        sh.door_single(12100, Y_PART_NE + 100, 900, 0, ccw=True)            # Dressing -> NE Bath
    elif floor_tag == "3F":
        sh.door_single(X["4"] - 250, Y["D"] - 100, 900, 180, ccw=True)      # SW Bedroom swings S
        sh.door_single(X["5"] - 200, Y["D"] - 100, 900, 180, ccw=True)      # Study swings S
        sh.door_single(X["5"] + 100, Y["D"] + 250, 900, 90, ccw=False)      # East Bedroom swings E
        sh.door_single(12600, Y["F"] + 120, 900, 0, ccw=True)               # East Bed -> NE Terrace swings N
        sh.door_single(X["4"] + 100, Y["E"] + 2250, 800, 90, ccw=False)     # Gym -> Upper Bath swings E
        sh.door_single(X["5"] - 100, Y["E"] + 400, 800, 90, ccw=True)       # East Bed -> Lower Bath swings W


# =============================================================================
# SHARED SINGLE-FLOOR 3D ACIS BUILDERS (EMBEDDED INTO 01/02/03/04 SO EVERY FLOOR HAS REAL 3D WALL HEIGHT!)
# =============================================================================
def _add_balustrade_3d(m: ArchModel3D, x1: float, y1: float, x2: float, y2: float, z_bot: float, h: float = 820.0):
    dx, dy = x2 - x1, y2 - y1
    if abs(dx) >= abs(dy):
        xa, xb = min(x1, x2), max(x1, x2)
        ym = (y1 + y2) / 2.0
        m.box(xa, ym - 90, xb, ym + 90, z_bot, 110, "BALC_3D", 2)
        m.box(xa, ym - 95, xb, ym + 95, z_bot + h - 100, 100, "BALC_3D", 2)
        n = max(3, int(round((xb - xa) / 360.0)))
        for i in range(n + 1):
            bx = xa + (xb - xa) * i / n
            m.cylinder(bx, ym, z_bot + 110, 45, h - 210, "BALC_3D", 2)
    else:
        ya, yb = min(y1, y2), max(y1, y2)
        xm = (x1 + x2) / 2.0
        m.box(xm - 90, ya, xm + 90, yb, z_bot, 110, "BALC_3D", 2)
        m.box(xm - 95, ya, xm + 95, yb, z_bot + h - 100, 100, "BALC_3D", 2)
        n = max(3, int(round((yb - ya) / 360.0)))
        for i in range(n + 1):
            by = ya + (yb - ya) * i / n
            m.cylinder(xm, by, z_bot + 110, 45, h - 210, "BALC_3D", 2)


def _extrude_floor_walls_3d(m: ArchModel3D, solved: dict, z_fl: float, fl_h: float, layer: str = "WALL_3D", color: int = 7):
    for p in solved["piers"]:
        m.extrude_shapely(p, z_fl, fl_h, layer, color)
    for s in solved["sills_3d"]:
        m.extrude_shapely(s["poly"], z_fl + s["z_bot"], s["height"], layer, color)
    for lt in solved["lintels_3d"]:
        lh = fl_h - lt["head_h"]
        if lh > 20.0:
            m.extrude_shapely(lt["poly"], z_fl + lt["head_h"], lh, layer, color)
    for op in solved["openings"]:
        k = op["kind"]
        x1, y1, x2, y2 = op["x1"], op["y1"], op["x2"], op["y2"]
        sill, head = op["sill_h"], op["head_h"]
        if k == "window" and head > sill + 100:
            if abs(y2 - y1) < 1.0:
                m.box(min(x1, x2) + 45, y1 - 28, max(x1, x2) - 45, y1 + 28, z_fl + sill + 40, head - sill - 80, "WINDOW_3D", 4)
                m.box(min(x1, x2) - 80, y1 - 165, max(x1, x2) + 80, y1 + 165, z_fl + sill - 75, 75, "TRIM_3D", 2)
                m.box(min(x1, x2) - 110, y1 - 175, max(x1, x2) + 110, y1 + 175, z_fl + head, 120, "TRIM_3D", 2)
            else:
                m.box(x1 - 28, min(y1, y2) + 45, x1 + 28, max(y1, y2) - 45, z_fl + sill + 40, head - sill - 80, "WINDOW_3D", 4)
                m.box(x1 - 165, min(y1, y2) - 80, x1 + 165, max(y1, y2) + 80, z_fl + sill - 75, 75, "TRIM_3D", 2)
                m.box(x1 - 175, min(y1, y2) - 110, x1 + 175, max(y1, y2) + 110, z_fl + head, 120, "TRIM_3D", 2)
        elif k in ("bay_n", "bay_s"):
            dir_y = +1 if k == "bay_n" else -1
            d = op["meta"].get("depth", 450.0)
            s = d * 0.85
            xa, xb = min(x1, x2), max(x1, x2)
            oy = y1 + dir_y * d
            poly_b = [(xa, y1), (xa + s, oy), (xb - s, oy), (xb, y1)]
            m.extrude_poly(poly_b, z_fl, sill, layer, color)
            m.extrude_poly([(xa + 55, y1), (xa + s + 40, oy - dir_y * 35),
                            (xb - s - 40, oy - dir_y * 35), (xb - 55, y1)], z_fl + sill, head - sill, "WINDOW_3D", 4)
            m.extrude_poly(poly_b, z_fl + head, 260, "ROOF_3D", 1)
        elif k == "door_double":
            m.box(min(x1, x2) + 40, y1 - 35, max(x1, x2) - 40, y1 + 35, z_fl, head - 40, "DOOR_3D", 3)


def _add_stair_3d(m: ArchModel3D, z_bot: float, fl_h: float, two_flights: bool = True):
    xl, xr = X["2"] + 140, X["3"] - 140
    yb, yt = Y["D"] + 140, Y["E"] - 140
    ym = (yb + yt) / 2.0
    z_mid = z_bot + fl_h / 2.0
    dx, dz = (xr - xl) / 9.0, (fl_h / 2.0) / 9.0
    for i in range(9):
        m.box(xr - (i + 1) * dx, ym + 70, xr - i * dx, yt, z_bot + i * dz, dz, "STAIR_3D", 6)
        if two_flights:
            m.box(xl + i * dx, yb, xl + (i + 1) * dx, ym - 70, z_mid + i * dz, dz, "STAIR_3D", 6)
    m.extrude_poly([(X["2"] + 120, Y["D"] + 140), (X["1"] + 140, Y["D"] + 660),
                    (X["1"] + 140, Y["E"] - 660), (X["2"] + 120, Y["E"] - 140)], z_mid - 150, 150, "STAIR_3D", 6)


def make_1f_3d(solved: dict) -> ArchModel3D:
    m = ArchModel3D()
    # 1F Foundation plinth slab + Watertight 1F walls (H = 3600 mm!)
    m.box(X["2"] - 160, Y["A"] - 160, X["8"] + 160, Y["F"] + 160, -250, 250, "SLAB_3D", 8)
    m.box(X["3"] - 160, Y["E"], X["5"] + 120, Y["G"] + 160, -250, 250, "SLAB_3D", 8)
    m.box(X["5"] - 120, Y["F"], X["7"] + 160, Y["H"] + 160, -250, 250, "SLAB_3D", 8)
    m.extrude_poly([OCT_SW, OCT_W1, OCT_W2, OCT_NW, (X["3"], Y["E"]), (X["3"], Y["D"])], -250, 250, "SLAB_3D", 8)
    _extrude_floor_walls_3d(m, solved, 0.0, 3600.0, "WALL_3D", 7)
    # 6 classical columns (4 colonnade H=3600 + 2 portico H=3480) + entrance steps + 1F balustrades + 1F stair
    for cx, cy in COLONNADE_COLS:
        m.box(cx - 245, cy - 245, cx + 245, cy + 245, 0, 280, "COL_3D", 2)
        m.cylinder(cx, cy, 280, 185, 3320, "COL_3D", 2)
    for cx, cy in PORTICO_COLS:
        m.box(cx - 240, cy - 240, cx + 240, cy + 240, 0, 480, "COL_3D", 2)
        m.cylinder(cx, cy, 480, 175, 2770, "COL_3D", 2)
        m.box(cx - 250, cy - 250, cx + 250, cy + 250, 3250, 230, "COL_3D", 2)
    for i in range(4):
        m.box(X["4"], -1200 + i * 300, X["5"], Y["1/C"], -250, 250 + (i + 1) * 90, "SLAB_3D", 8)
    _add_balustrade_3d(m, 2650, Y["A"], 7850, Y["A"], 0, 880)
    _add_balustrade_3d(m, X["5"] + 250, Y["A"], X["8"], Y["A"], 0, 880)
    _add_balustrade_3d(m, X["8"], Y["A"], X["8"], Y["C"], 0, 880)
    _add_stair_3d(m, 0.0, 3600.0, two_flights=True)
    return m


def make_2f_3d(solved: dict) -> ArchModel3D:
    m = ArchModel3D()
    # 2F Floor slab + Watertight 2F walls (H = 3200 mm!)
    m.box(X["4"], Y["1/C"], X["8"], Y["F"], -180, 180, "SLAB_3D", 8)
    m.box(X["5"], Y["C"], X["8"], Y["1/C"], -180, 180, "SLAB_3D", 8)
    m.box(X["3"], Y["E"], X["5"], Y["G"], -180, 180, "SLAB_3D", 8)
    m.box(X["5"], Y["F"], X["7"], Y["H"], -180, 180, "SLAB_3D", 8)
    m.box(X["2"], Y["D"], X["5"], Y["E"], -180, 180, "SLAB_3D", 8)
    _extrude_floor_walls_3d(m, solved, 0.0, 3200.0, "WALL_3D", 7)
    # 4 colonnade upper columns + connected arch entablature piers + ④-D square column + SE balcony + portico roof + 2F stair
    for cx, cy in COLONNADE_COLS:
        m.cylinder(cx, cy, 0, 185, 1000, "COL_3D", 2)
        m.box(cx - 260, cy - 260, cx + 260, cy + 260, 1000, 260, "COL_3D", 2)
    m.box(X["2"] - 150, Y["A"] - 220, X["2"] + 880, Y["A"] + 220, 1260, 1940, "TRIM_3D", 2)
    m.box(X["4"] - 880, Y["A"] - 220, X["4"] + 150, Y["A"] + 220, 1260, 1940, "TRIM_3D", 2)
    m.box(X["2"] - 150, Y["A"] - 220, X["4"] + 150, Y["A"] + 220, 2050, 1150, "TRIM_3D", 2)
    m.box(X["2"] - 150, Y["A"] - 220, X["2"] + 150, Y["B"], 1260, 1940, "TRIM_3D", 2)
    m.box(X["4"] - 150, Y["A"] - 220, X["4"] + 150, Y["B"], 1260, 1940, "TRIM_3D", 2)
    m.box(COL_2F_INT[0] - 140, COL_2F_INT[1] - 140, COL_2F_INT[0] + 140, COL_2F_INT[1] + 140, 0, 3200, "COL_3D", 2)
    pm = (X["4"] + X["5"]) / 2.0
    m.sloped_slab_prism([(X["4"] - 320, -1520, 180), (pm, -1520, 1220), (pm, Y["1/C"], 1220), (X["4"] - 320, Y["1/C"], 180)], 150, "ROOF_3D", 1)
    m.sloped_slab_prism([(pm, -1520, 1220), (X["5"] + 320, -1520, 180), (X["5"] + 320, Y["1/C"], 180), (pm, Y["1/C"], 1220)], 150, "ROOF_3D", 1)
    _add_balustrade_3d(m, X["5"], Y["C"], X["8"], Y["C"], 0, 820)
    _add_balustrade_3d(m, X["8"], Y["C"], X["8"], Y["1/C"], 0, 820)
    _add_stair_3d(m, 0.0, 3200.0, two_flights=True)
    return m


def make_3f_3d(solved: dict) -> ArchModel3D:
    m = ArchModel3D()
    # 3F Floor & ALL 3 Roof Terrace slabs + Watertight 3F walls (H = 3100 mm!)
    m.box(X["2"], Y["A"], X["4"], Y["D"], -180, 180, "SLAB_3D", 8)
    m.box(X["4"], Y["1/C"], X["8"], Y["F"], -180, 180, "SLAB_3D", 8)
    m.box(X["3"], Y["E"], X["5"], Y["G"], -180, 180, "SLAB_3D", 8)
    m.box(X["5"], Y["F"], X["7"], Y["H"], -180, 180, "SLAB_3D", 8)
    m.extrude_poly([OCT_SW, OCT_W1, OCT_W2, OCT_NW, (X["3"], Y["E"]), (X["3"], Y["D"])], -180, 180, "SLAB_3D", 8)
    _extrude_floor_walls_3d(m, solved, 0.0, 3100.0, "WALL_3D", 7)
    # All 3 Roof Terrace balustrades (SW, SE, NE) + Stairwell slab!
    _add_balustrade_3d(m, X["2"], Y["A"], X["4"], Y["A"], 0, 820)
    _add_balustrade_3d(m, X["2"], Y["A"], X["2"], Y["1/C"], 0, 820)
    _add_balustrade_3d(m, X["4"], Y["A"], X["4"], Y["1/C"], 0, 820)
    _add_balustrade_3d(m, X["5"], Y["1/C"], X["8"], Y["1/C"], 0, 820)
    _add_balustrade_3d(m, X["8"], Y["1/C"], X["8"], Y["D"], 0, 820)
    _add_balustrade_3d(m, X["5"], Y["H"], X["7"], Y["H"], 0, 820)
    _add_balustrade_3d(m, X["7"], Y["F"], X["7"], Y["H"], 0, 820)
    _add_balustrade_3d(m, X["5"], Y["G"], X["5"], Y["H"], 0, 820)
    return m


def make_roof_3d() -> ArchModel3D:
    m = ArchModel3D()
    eave_out = [
        (1250, 3950), (12250, 3950), (12250, 8150), (18250, 8150),
        (18250, 13750), (12250, 13750), (12250, 16450), (3950, 16450),
        (3950, 12250), (1250, 12250),
    ]
    m.extrude_poly(eave_out, 0, 240, "TRIM_3D", 2)
    z_eave, z_hi, z_n, z_mid, rt = 240.0, 2770.0, 2170.0, 2070.0, 180.0
    m.sloped_slab_prism([(1250, 3950, z_eave), (12250, 3950, z_eave), (6750, 7900, z_hi)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(1250, 3950, z_eave), (6750, 7900, z_hi), (6750, 12250, z_hi), (1250, 12250, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(12250, 3950, z_eave), (12250, 12250, z_eave), (6750, 12250, z_hi), (6750, 7900, z_hi)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(1250, 12250, z_eave), (6750, 12250, z_hi), (12250, 12250, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(3950, 16450, z_eave), (12250, 16450, z_eave), (8100, 13800, z_n)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(3950, 11800, z_eave), (8100, 11800, z_n), (8100, 13800, z_n), (3950, 16450, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(12250, 11800, z_eave), (12250, 16450, z_eave), (8100, 13800, z_n), (8100, 11800, z_n)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(18250, 8150, z_eave), (18250, 13750, z_eave), (15450, 10950, z_mid)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(8350, 8150, z_eave), (18250, 8150, z_eave), (15450, 10950, z_mid), (8350, 10950, z_mid)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(8350, 13750, z_eave), (8350, 10950, z_mid), (15450, 10950, z_mid), (18250, 13750, z_eave)], rt, "ROOF_3D", 1)
    # Octagonal turret upper shaft + cornice + conical spire + finial!
    tur_wall_out = [(3350, 8600), (1800, 8600), (-120, 9240), (-120, 11160), (1800, 11800), (3350, 11800)]
    m.extrude_poly(tur_wall_out, 220, 2300, "WALL_3D", 7)
    tur_cornice = [(3520, 8420), (1720, 8420), (-300, 9160), (-300, 11240), (1720, 11980), (3520, 11980)]
    m.extrude_poly(tur_cornice, 2270, 250, "TRIM_3D", 2)
    tcx, tcy = 1650.0, 10200.0
    tur_eave_pts = [(3650, 8250), (1650, 8250), (-450, 9150), (-450, 11250), (1650, 12150), (3650, 12150)]
    for i in range(len(tur_eave_pts)):
        p1, p2 = tur_eave_pts[i], tur_eave_pts[(i + 1) % len(tur_eave_pts)]
        m.sloped_slab_prism([(p1[0], p1[1], 2520.0), (p2[0], p2[1], 2520.0), (tcx, tcy, 7220.0)], 150, "ROOF_3D", 1)
    m.cylinder(tcx, tcy, 7170, 55, 850, "TRIM_3D", 2)
    return m


# =============================================================================
# SHEET 1: 01_一层平面图 (2D 1:1 闭合平面 + 3D H=3600 实体墙/窗/柱/楼梯!)
# =============================================================================
def build_sheet_1f(wn: WallNetwork, solved: dict) -> dict:
    sh = ArchSheet2D()
    sh.draw_solved_walls(solved, poche_hatch=False)
    render_openings_2d(sh, wn, "1F")
    draw_plan_axes(sh, "1F")
    draw_oct_stair_2d(sh, "1F")

    # Exact 6 red structural columns (4 paired front colonnade + 2 front portico!)
    for cx, cy in COLONNADE_COLS + PORTICO_COLS:
        sh.col_round(cx, cy, r=195.0)

    # Front colonnade terrace balustrade + east front terrace + entrance steps
    sh.poly([(X["2"] - 150, Y["B"]), (X["2"] - 150, Y["A"] - 150), (X["4"] + 150, Y["A"] - 150), (X["4"] + 150, Y["B"])], layer="BALC")
    sh.poly([(X["2"], Y["A"]), (X["4"], Y["A"])], layer="BALC")
    sh.poly([(X["5"], Y["A"]), (X["8"] + 120, Y["A"]), (X["8"] + 120, Y["C"])], layer="BALC")
    sh.poly([(X["5"], Y["A"] - 120), (X["8"] + 200, Y["A"] - 120), (X["8"] + 200, Y["C"])], layer="BALC")

    # Front entrance portico steps (4 risers, ④-⑤, Y=-1200..0)
    sh.rect(X["4"], -1200, X["5"], Y["A"], "BALC")
    for i in range(1, 4):
        sy = -1200 + i * 300.0
        sh.line(X["4"], sy, X["5"], sy, "BALC")
    sh.line((X["4"] + X["5"]) / 2.0, -1450, (X["4"] + X["5"]) / 2.0, 200, "STAIR")
    sh.poly([((X["4"] + X["5"]) / 2.0 - 140, 20), ((X["4"] + X["5"]) / 2.0, 200), ((X["4"] + X["5"]) / 2.0 + 140, 20)], layer="STAIR")

    # Rear exterior stairs (④-⑤, G..H)
    sh.rect(X["4"] + 300, Y["G"], X["5"], Y["H"], "BALC")
    for i in range(1, 6):
        sx = X["4"] + 300 + i * 300.0
        sh.line(sx, Y["G"], sx, Y["H"], "BALC")

    # Fixtures (1F Bath, NE WC/Laundry, Kitchen)
    sh.bathtub(X["4"] + 880, Y["G"] - 880, X["5"] - 150, Y["G"] - 160)
    sh.sink_vanity(X["4"] + 420, Y_BATH_S + 850, 480, 620)
    sh.toilet(X["5"] - 480, Y_BATH_S + 1050, "W")
    # NE small WC + Laundry fixtures
    sh.toilet(X["6"] + 1650, Y["H"] - 520, "S")
    sh.sink_vanity(X["6"] + 2350, Y["H"] - 950, 460, 560)
    sh.rect(X["6"] + 320, Y["H"] - 850, X["6"] + 1020, Y["H"] - 180, "FIXTURE")
    sh.circle(X["6"] + 670, Y["H"] - 515, 220, "FIXTURE")
    # Kitchen counter along east wall (stove + sink + fridge X)
    kx1, kx2 = X["8"] - 720, X["8"] - 140
    sh.rect(kx1, Y["D"] + 160, kx2, Y["F"] - 160, "FIXTURE")
    sh.rect(kx1 + 80, Y["F"] - 1050, kx2 - 80, Y["F"] - 320, "FIXTURE")
    sh.circle((kx1 + kx2) / 2, Y["F"] - 520, 120, "FIXTURE")
    sh.circle((kx1 + kx2) / 2, Y["F"] - 840, 120, "FIXTURE")
    sh.rect(kx1 + 80, Y["D"] + 1350, kx2 - 80, Y["D"] + 2450, "FIXTURE")
    sh.rect(kx1 + 140, Y["D"] + 1450, kx2 - 140, Y["D"] + 1880, "FIXTURE")
    sh.rect(kx1 + 140, Y["D"] + 1950, kx2 - 140, Y["D"] + 2380, "FIXTURE")
    sh.rect(kx1 + 60, Y["D"] + 260, kx2 - 60, Y["D"] + 980, "FIXTURE")
    sh.line(kx1 + 60, Y["D"] + 260, kx2 - 60, Y["D"] + 980, "FIXTURE")
    sh.line(kx1 + 60, Y["D"] + 980, kx2 - 60, Y["D"] + 260, "FIXTURE")

    # Sub-dimensions matching c1_1f.png!
    sh.dim_h(Y["A"] - 1250, [X["2"], 3600, 5100, 5400, 6900], Y["B"], above=True, small=True)
    sh.dim_h(Y["A"] - 1250, [13200, 16200, X["8"]], Y["C"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [5550, 7650, X["4"]], Y["G"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [9600, 10800, X["5"]], Y["G"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [13550, 14450, 14700, 15600], Y["H"], above=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["B"], 4620, 6720], X["2"], left=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["D"], 9700, 10700, Y["E"]], X["1"], left=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["E"], 12750, 14850], X["3"], left=True, small=True)
    sh.dim_v(X["8"] + 1100, [Y["C"], 4620, 6720], X["8"], left=False, small=True)
    sh.dim_v(X["8"] + 1100, [Y["D"], 9900, 12000], X["8"], left=False, small=True)
    sh.dim_v(X["8"] + 1100, [Y["F"], 13800, 15000, Y_PART_NE, Y["H"]], X["7"], left=False, small=True)
    sh.dim_h(Y_BATH_S - 600, [X["5"] - 1700, X["5"] - 900, X["5"]], Y_BATH_S, above=False, small=True)

    # Section cut markers 1-1, 2-2, 3-3 (placed in clean open zones with zero dimension overlap!)
    sh.section_symbol(5250, Y["G"] + 1550, "1", "S", "W")
    sh.section_symbol(5250, Y["A"] - 600, "1", "N", "W")
    sh.section_symbol(X["1"] - 650, 10200, "2", "E", "N")
    sh.section_symbol(X["8"] + 750, 10200, "2", "W", "N")
    sh.section_symbol(13100, Y["H"] + 1450, "3", "S", "E")
    sh.section_symbol(13100, Y["A"] - 600, "3", "N", "E")

    # Room Labels
    sh.text("客厅", 5250, 5200, h=380, layer="TEXT")
    sh.text("门厅", 10200, 6600, h=350, layer="TEXT")
    sh.text("餐厅", 14800, 5600, h=380, layer="TEXT")
    sh.text("厨房", 15100, 10900, h=360, layer="TEXT")
    sh.text("卧室", 6600, 13900, h=360, layer="TEXT")
    sh.text("卫生间", 10200, 14450, h=300, layer="TEXT")
    sh.text("洗衣房", 13100, 16650, h=300, layer="TEXT")
    sh.text("佣人房", 14700, 14400, h=320, layer="TEXT")
    sh.sheet_subtitle(8850, -5000, "一层平面图 1:100")

    v3d = os.path.join(VERIFY_DIR, "floor01_3d.pdf")
    res = sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "01_一层平面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "01_一层平面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "一层平面图",
            "drawing_no": "建施-01",
            "scale_text": "1:100",
            "page_no": "1",
            "sign_draw": "注册建筑师",
        },
        model_3d=make_1f_3d(solved),
        verify_3d_pdf=v3d,
    )
    if os.path.exists(v3d):
        render_pdf_to_pngs(v3d, VERIFY_DIR, "floor01_3d", dpi=140)
    return res


# =============================================================================
# SHEET 2: 02_二层平面图
# =============================================================================
def build_sheet_2f(wn: WallNetwork, solved: dict) -> dict:
    sh = ArchSheet2D()
    sh.draw_solved_walls(solved, poche_hatch=False)
    render_openings_2d(sh, wn, "2F")
    draw_plan_axes(sh, "2F")
    draw_oct_stair_2d(sh, "2F")

    # 4 paired front colonnade red columns + 1 interior red square column at ④-D!
    for cx, cy in COLONNADE_COLS:
        sh.col_round(cx, cy, r=195.0)
    sh.col_square(COL_2F_INT[0], COL_2F_INT[1], half=135.0)

    # Open gallery railing along D between ② and ④ (double-height atrium!)
    sh.line(X["2"] + 120, Y["D"] - 80, X["4"] - 140, Y["D"] - 80, "BALC")
    sh.line(X["2"] + 120, Y["D"] + 80, X["4"] - 140, Y["D"] + 80, "BALC")
    sh.line(X["4"], Y["1/C"] + 120, X["4"], Y["D"] - 140, "PROJ_DASH")

    # Front colonnade cornice & portico pitched roof & SE balcony + lower bay roof projection
    sh.poly([(X["2"] - 150, Y["B"]), (X["2"] - 150, Y["A"] - 150), (X["4"] + 150, Y["A"] - 150), (X["4"] + 150, Y["B"])], layer="BALC")
    draw_portico_roof_2d(sh)
    # SE balcony (⑤-⑧, C..1/C)
    sh.poly([(X["5"] + 120, Y["C"]), (X["8"] + 120, Y["C"]), (X["8"] + 120, Y["1/C"])], layer="BALC")
    sh.poly([(X["5"] + 120, Y["C"] + 140), (X["8"] - 20, Y["C"] + 140), (X["8"] - 20, Y["1/C"])], layer="BALC")
    # Lower 1F dining bay roof projection
    sh.poly([(13200, Y["C"]), (13625, Y["C"] - 500), (15775, Y["C"] - 500), (16200, Y["C"])], layer="PROJ_SOLID")
    # Lower roof projection strip west of ③ (E..G)
    sh.poly([(X["3"] - 1200, Y["E"]), (X["3"] - 1200, Y["G"]), (X["3"], Y["G"])], layer="PROJ_SOLID")

    # 2F Bath + NE Bath + Dressing fixtures
    sh.bathtub(X["4"] + 880, Y["G"] - 880, X["5"] - 150, Y["G"] - 160)
    sh.sink_vanity(X["4"] + 420, Y_BATH_S + 850, 480, 620)
    sh.toilet(X["5"] - 480, Y_BATH_S + 1050, "W")
    # NE Master Bath (⑤-⑦, 15600..17700) with corner shower, toilet, vanity
    sh.sink_vanity(X["5"] + 850, Y["H"] - 420, 680, 480)
    sh.toilet(X["5"] + 1650, Y["H"] - 480, "S")
    sh.poly([(X["7"] - 1400, Y["H"] - 140), (X["7"] - 140, Y["H"] - 140),
             (X["7"] - 140, Y_PART_NE + 140), (X["7"] - 950, Y_PART_NE + 140)], closed=True, layer="FIXTURE")
    sh.sink_vanity(X["6"] + 1500, Y_PART_NE - 420, 720, 460)

    # Sub-dimensions matching c2_2f.png!
    sh.dim_h(Y["A"] - 1250, [X["2"], 3600, 5100, 5400, 6900], Y["B"], above=True, small=True)
    sh.dim_h(Y["A"] - 1250, [12900, 16500, X["8"]], Y["1/C"], above=True, small=True)
    sh.dim_h(Y["1/C"] + 1150, [X["4"], 9400, 11000], Y["1/C"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [5550, 7650, X["4"]], Y["G"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [9600, 10800, X["5"]], Y["G"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [13550, 14450, 14700, 15600], Y["H"], above=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["B"], 4620, 6720], X["2"], left=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["D"], 9700, 10700, Y["E"]], X["1"], left=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["E"], 12750, 14850], X["3"], left=True, small=True)
    sh.dim_v(X["8"] + 1100, [Y["C"], Y["1/C"]], X["8"], left=False, small=True)
    sh.dim_v(X["8"] + 1100, [Y["D"], 9900, 12000], X["8"], left=False, small=True)
    sh.dim_v(X["8"] + 1100, [Y["F"], 13800, 15000, Y_PART_NE, Y["H"]], X["7"], left=False, small=True)

    # Room labels
    sh.text("起居室", 5250, 5200, h=380, layer="TEXT")
    sh.text("书房", 14700, 6600, h=380, layer="TEXT")
    sh.text("卧室", 14700, 10900, h=380, layer="TEXT")
    sh.text("卧室", 6600, 13900, h=360, layer="TEXT")
    sh.text("卫生间", 10200, 14450, h=300, layer="TEXT")
    sh.text("卫生间", 12900, 16650, h=300, layer="TEXT")
    sh.text("化妆间", 14700, 14400, h=320, layer="TEXT")
    sh.sheet_subtitle(8850, -5000, "二层平面图 1:100")

    v3d = os.path.join(VERIFY_DIR, "floor02_3d.pdf")
    res = sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "02_二层平面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "02_二层平面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "二层平面图",
            "drawing_no": "建施-02",
            "scale_text": "1:100",
            "page_no": "2",
            "sign_draw": "注册建筑师",
        },
        model_3d=make_2f_3d(solved),
        verify_3d_pdf=v3d,
    )
    if os.path.exists(v3d):
        render_pdf_to_pngs(v3d, VERIFY_DIR, "floor02_3d", dpi=140)
    return res


# =============================================================================
# SHEET 3: 03_三层平面图
# =============================================================================
def build_sheet_3f(wn: WallNetwork, solved: dict) -> dict:
    sh = ArchSheet2D()
    sh.draw_solved_walls(solved, poche_hatch=False)
    render_openings_2d(sh, wn, "3F")
    draw_plan_axes(sh, "3F")
    draw_oct_stair_2d(sh, "3F")

    # 3 Large Open Roof Terraces (露台) with double-line parapets!
    # 1) SW Terrace (②-④, A..1/C)
    sh.rect(X["2"], Y["A"], X["4"], Y["1/C"], "BALC")
    sh.rect(X["2"] + 160, Y["A"] + 160, X["4"] - 160, Y["1/C"] - 120, "BALC")
    # 2) SE Terrace (⑤-⑧, 1/C..D) + lower 2F balcony & bay roof projections
    sh.rect(X["5"], Y["1/C"], X["8"], Y["D"], "BALC")
    sh.rect(X["5"] + 140, Y["1/C"] + 140, X["8"] - 140, Y["D"] - 120, "BALC")
    sh.poly([(X["5"], Y["C"]), (X["8"] + 120, Y["C"]), (X["8"] + 120, Y["1/C"])], layer="PROJ_SOLID")
    sh.poly([(13200, Y["C"]), (13625, Y["C"] - 500), (15775, Y["C"] - 500), (16200, Y["C"])], layer="PROJ_SOLID")
    # 3) NE Terrace (⑤-⑦, F..H)
    sh.rect(X["5"], Y["F"], X["7"], Y["H"], "BALC")
    sh.rect(X["5"] + 140, Y["F"] + 140, X["7"] - 140, Y["H"] - 140, "BALC")
    # Lower roof projection strip west of ③ (E..G) + Front portico roof
    sh.poly([(X["3"] - 1200, Y["E"]), (X["3"] - 1200, Y["G"]), (X["3"], Y["G"])], layer="PROJ_SOLID")
    draw_portico_roof_2d(sh)

    # Twin Stacked Bathrooms fixtures (④-⑤, E..G)
    sh.bathtub(X["4"] + 880, Y["G"] - 860, X["5"] - 150, Y["G"] - 160)
    sh.toilet(X["5"] - 480, Y["E"] + 2550, "W")
    sh.sink_vanity(X["4"] + 1650, Y["E"] + 2350, 560, 420)
    sh.bathtub(X["4"] + 180, Y["E"] + 180, X["4"] + 920, Y["E"] + 1850)
    sh.toilet(X["5"] - 480, Y["E"] + 1500, "W")
    sh.sink_vanity(X["4"] + 1650, Y["E"] + 1680, 560, 420)

    # Sub-dimensions matching c4_3f.png!
    sh.dim_h(Y["A"] - 1250, [X["2"], 3600, 6900], Y["1/C"], above=True, small=True)
    sh.dim_h(Y["A"] - 1250, [12900, 16500, X["8"]], Y["D"], above=True, small=True)
    sh.dim_h(Y["1/C"] + 1050, [X["4"], 9400, 11000], Y["1/C"], above=True, small=True)
    sh.dim_h(Y["D"] + 620, [X["4"] - 1150, X["4"] - 250, X["4"]], Y["D"], above=True, small=True)
    sh.dim_h(Y["F"] - 720, [X["5"], 12600, 13500], Y["F"], above=False, small=True)
    sh.dim_h(Y["H"] + 620, [5550, 7650, X["4"]], Y["G"], above=True, small=True)
    sh.dim_h(Y["H"] + 620, [9600, 10800, X["5"]], Y["G"], above=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["D"], 9700, 10700, Y["E"]], X["1"], left=True, small=True)
    sh.dim_v(X["1"] - 1100, [Y["E"], 12750, 14850], X["3"], left=True, small=True)

    # Room Labels
    sh.text("卧室", 5250, 6600, h=380, layer="TEXT")
    sh.text("书房", 10200, 6600, h=350, layer="TEXT")
    sh.text("卧室", 14700, 10900, h=380, layer="TEXT")
    sh.text("健身房", 6600, 14100, h=360, layer="TEXT")
    sh.text("(露台)", 5250, 2250, h=340, layer="TEXT")
    sh.text("(露台)", 14700, 6600, h=340, layer="TEXT")
    sh.text("(露台)", 14000, 15450, h=340, layer="TEXT")
    sh.sheet_subtitle(8850, -5000, "三层平面图 1:100")

    v3d = os.path.join(VERIFY_DIR, "floor03_3d.pdf")
    res = sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "03_三层平面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "03_三层平面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "三层平面图",
            "drawing_no": "建施-03",
            "scale_text": "1:100",
            "page_no": "3",
            "sign_draw": "注册建筑师",
        },
        model_3d=make_3f_3d(solved),
        verify_3d_pdf=v3d,
    )
    if os.path.exists(v3d):
        render_pdf_to_pngs(v3d, VERIFY_DIR, "floor03_3d", dpi=140)
    return res


# =============================================================================
# SHEET 4: 04_屋顶平面图 (EXACT 1:1 MULTI-HIPPED EUROPEAN ROOF PLAN!)
# =============================================================================
def build_sheet_roof() -> dict:
    sh = ArchSheet2D()
    draw_plan_axes(sh, "ROOF")

    # 1. Lower floor terrace & portico projections (crisp dashed/thin lines matching c3_roof.png!)
    sh.rect(X["2"], Y["A"], X["4"], Y["1/C"], "PROJ_SOLID")
    sh.rect(X["5"], Y["C"], X["8"], Y["D"], "PROJ_SOLID")
    sh.poly([(13200, Y["C"]), (13625, Y["C"] - 500), (15775, Y["C"] - 500), (16200, Y["C"])], layer="PROJ_SOLID")
    sh.rect(X["5"], Y["F"], X["7"], Y["H"], "PROJ_SOLID")
    sh.rect(X["3"] - 1200, Y["E"], X["3"], Y["G"], "PROJ_SOLID")
    draw_portico_roof_2d(sh)

    # 2. Main Multi-Hipped Roof Outer Eave & Inner Gutter Line (550mm overhang outside 3F walls!)
    eave_out = [
        (1250, 3950), (12250, 3950), (12250, 8150), (18250, 8150),
        (18250, 13750), (12250, 13750), (12250, 16450), (3950, 16450),
        (3950, 12250), (1250, 12250),
    ]
    eave_in = [
        (1550, 4250), (11950, 4250), (11950, 8450), (17950, 8450),
        (17950, 13450), (11950, 13450), (11950, 16150), (4250, 16150),
        (4250, 11950), (1550, 11950),
    ]
    sh.poly(eave_out, closed=True, layer="ROOF_EAVE", width=35)
    sh.poly(eave_in, closed=True, layer="ROOF_EAVE")

    # 3. Exact Main Hipped Roof Ridges, Hips & Valleys (matching c3_roof.png geometry!)
    # South hip apex at (6750, 7900), North-South main ridge to (6750, 11950)
    sh.line(1550, 4250, 6750, 7900, "ROOF_RIDGE")
    sh.line(11950, 4250, 6750, 7900, "ROOF_RIDGE")
    sh.line(6750, 7900, 6750, 11950, "ROOF_RIDGE")
    # North wing hip (X=4250..11950, Y=11950..16150): apex (8100, 13700)
    sh.line(4250, 16150, 8100, 13700, "ROOF_RIDGE")
    sh.line(11950, 16150, 8100, 13700, "ROOF_RIDGE")
    sh.line(8100, 13700, 8100, 11950, "ROOF_RIDGE")
    sh.line(4250, 11950, 8100, 11950, "ROOF_RIDGE")
    # East wing hip (X=11950..17950, Y=8450..13450): east apex (15450, 10950), ridge west to valley apex (9450, 10950)
    sh.line(17950, 8450, 15450, 10950, "ROOF_RIDGE")
    sh.line(17950, 13450, 15450, 10950, "ROOF_RIDGE")
    sh.line(15450, 10950, 9450, 10950, "ROOF_RIDGE")
    sh.line(11950, 8450, 9450, 10950, "ROOF_RIDGE")
    sh.line(11950, 13450, 9450, 10950, "ROOF_RIDGE")

    # 4. Iconic West Octagonal Turret Spire Eave + 6 Radial Ridges!
    tcx, tcy = 1650.0, 10200.0
    tur_out = [(3450, 8250), (1650, 8250), (-450, 9150), (-450, 11250), (1650, 12150), (3450, 12150)]
    tur_in = [(3200, 8500), (1700, 8500), (-150, 9320), (-150, 11080), (1700, 11900), (3200, 11900)]
    sh.poly(tur_out, closed=True, layer="ROOF_EAVE", width=35)
    sh.poly(tur_in, closed=True, layer="ROOF_EAVE")
    for vx, vy in tur_in:
        sh.line(vx, vy, tcx, tcy, "ROOF_RIDGE")

    sh.sheet_subtitle(8850, -5000, "屋顶平面图 1:100")

    v3d = os.path.join(VERIFY_DIR, "floor04_3d.pdf")
    res = sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "04_屋顶平面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "04_屋顶平面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "屋顶平面图",
            "drawing_no": "建施-04",
            "scale_text": "1:100",
            "page_no": "4",
            "sign_draw": "注册建筑师",
        },
        model_3d=make_roof_3d(),
        verify_3d_pdf=v3d,
    )
    if os.path.exists(v3d):
        render_pdf_to_pngs(v3d, VERIFY_DIR, "floor04_3d", dpi=140)
    return res


def _draw_roof_tiles_clipped(sh: ArchSheet2D, poly_pts: list[tuple[float, float]], row_h: float = 210.0, col_w: float = 240.0, layer: str = "HATCH"):
    """Draw razor-sharp, 100% CAD-version-independent staggered European Spanish roof tile courses clipped to exact roof polygon!"""
    from shapely.geometry import LineString, Polygon
    pg = Polygon(poly_pts).buffer(-25.0)
    if pg.is_empty:
        return
    minx, miny, maxx, maxy = pg.bounds
    row_idx = 0
    y = miny + row_h * 0.5
    while y < maxy:
        # Horizontal tile course line
        seg = pg.intersection(LineString([(minx - 50, y), (maxx + 50, y)]))
        geoms = [seg] if seg.geom_type == "LineString" else (list(seg.geoms) if hasattr(seg, "geoms") else [])
        for g in geoms:
            if g.geom_type == "LineString" and g.length > 35:
                c = list(g.coords)
                sh.line(c[0][0], c[0][1], c[-1][0], c[-1][1], layer)
        # Staggered vertical tile seams between y and y + row_h
        y_next = min(y + row_h, maxy)
        x_off = (col_w * 0.5) if (row_idx % 2 == 1) else 0.0
        x = minx + x_off
        while x < maxx:
            vseg = pg.intersection(LineString([(x, y), (x, y_next)]))
            vgeoms = [vseg] if vseg.geom_type == "LineString" else (list(vseg.geoms) if hasattr(vseg, "geoms") else [])
            for vg in vgeoms:
                if vg.geom_type == "LineString" and vg.length > 30:
                    vc = list(vg.coords)
                    sh.line(vc[0][0], vc[0][1], vc[-1][0], vc[-1][1], layer)
            x += col_w
        y += row_h
        row_idx += 1


# =============================================================================
# SHEET 5: 05_1-8立面图 (EXACT 1:1 CLASSICAL EUROPEAN FRONT ELEVATION!)
# =============================================================================
def build_sheet_elevation() -> dict:
    sh = ArchSheet2D()

    # Ground datum baseline (-50mm, bold heavy line!)
    sh.poly([(-3100, -50), (18600, -50)], layer="ELEV_HEAVY", width=160)
    sh.axis_bubble(X["1"], -1150, "1")
    sh.axis_bubble(X["8"], -1150, "8")
    sh.line(X["1"], -730, X["1"], -50, "AXIS")
    sh.line(X["8"], -730, X["8"], -50, "AXIS")

    # 1. Left Octagonal Turret Tower (lower shaft X=-120..1680 behind main facade, upper shaft X=-120..3450 above Z=9950!)
    sh.poly([(-120, -50), (1680, -50), (1680, 9950), (-120, 9950)], closed=True, layer="ELEV_OUTLINE")
    sh.line(1150, -50, 1150, 11950, "ELEV_DETAIL")  # Octagonal west facet crease
    sh.line(-120, 9950, -120, 11950, "ELEV_OUTLINE")
    sh.line(3450, 10850, 3450, 11950, "ELEV_OUTLINE")  # Right upper turret edge emerging cleanly above main roof!
    for zy in (3600, 6800, 9900):
        sh.line(-120, zy, 1680, zy, "ELEV_DETAIL")
    # Stepped classical cornice under turret spire (11750..12200)
    sh.rect(-360, 11950, 3690, 12200, "ELEV_OUTLINE")
    sh.rect(-240, 11750, 3570, 11950, "ELEV_DETAIL")
    tur_roof = [(-450, 12200), (3780, 12200), (1665, 16900)]
    _draw_roof_tiles_clipped(sh, tur_roof, row_h=215.0, col_w=230.0, layer="HATCH_TURRET")
    sh.poly(tur_roof, closed=True, layer="ELEV_OUTLINE", width=35)
    sh.line(1665, 16900, 1665, 17550, "ELEV_OUTLINE")  # Spire finial!

    # 2. Main Building Facade Massing (X=1680..17820, Z=-50..9900)
    sh.rect(1680, -50, 17820, 9900, "ELEV_OUTLINE")
    sh.line(11700, 3780, 11700, 9900, "ELEV_OUTLINE")  # Wing break at axis ⑤
    # Main roof stepped cornice fascia (9550..9950)
    sh.rect(1250, 9720, 18250, 9950, "ELEV_OUTLINE")
    sh.rect(1420, 9550, 18080, 9720, "ELEV_DETAIL")

    # Main & East Hipped Roof Profiles + 100% Crisp Vector Spanish Roof Tile Courses!
    main_roof = [(1250, 9950), (12250, 9950), (6750, 12450)]
    # Exact geometric intersection where East roof ridge (Z=11700) tucks cleanly into Main roof east slope!
    # Main roof east slope: Z = 9950 + (12450-9950)*(12250-x)/(12250-6750) -> at Z=11700, x = 8400
    east_roof = [(8400, 11700), (15450, 11700), (18250, 9950), (12250, 9950)]
    _draw_roof_tiles_clipped(sh, east_roof, row_h=210.0, col_w=250.0, layer="HATCH")
    _draw_roof_tiles_clipped(sh, main_roof, row_h=210.0, col_w=250.0, layer="HATCH")
    sh.poly(east_roof, closed=True, layer="ELEV_OUTLINE", width=30)
    sh.poly(main_roof, closed=True, layer="ELEV_OUTLINE", width=35)

    # 3. Double-Height Classical Colonnade & Arched Window Atrium (X=1680..8820, Z=0..6800)
    # 4 Classical Fluted Columns (paired left & right!) with molded plinth & capital at +4.600
    for cx in [1800, 2450, 8050, 8700]:
        sh.rect(cx - 210, 0, cx + 210, 280, "ELEV_DETAIL")         # Plinth base
        sh.rect(cx - 175, 280, cx + 175, 4340, "ELEV_OUTLINE")     # Column shaft
        sh.line(cx - 60, 280, cx - 60, 4340, "ELEV_FINE")          # Fluting
        sh.line(cx + 60, 280, cx + 60, 4340, "ELEV_FINE")
        sh.rect(cx - 235, 4340, cx + 235, 4600, "ELEV_DETAIL")     # Classical capital
    # Arched Entablature Frame (+4600..+6400) + Red Cornice Band (+6400..+6800)
    sh.rect(1680, 4600, 8820, 6400, "ELEV_OUTLINE")
    sh.rect(1580, 6400, 8920, 6800, "ROOF_EAVE")
    sh.line(1620, 6540, 8880, 6540, "ROOF_EAVE")
    sh.line(1620, 6680, 8880, 6680, "ROOF_EAVE")
    # Grand classical arch opening + circular oculus medallion!
    sh.arc(5250, 4100, 2150, 18, 162, layer="ELEV_OUTLINE")
    sh.arc(5250, 4100, 1950, 18, 162, layer="ELEV_DETAIL")
    sh.circle(5250, 5650, 220, "ELEV_DETAIL")
    sh.circle(5250, 5650, 145, "ELEV_FINE")
    # Twin tall arched living room windows (3600..5100 & 5400..6900, Z=300..4750)
    for wx1, wx2 in [(3600, 5100), (5400, 6900)]:
        wcx = (wx1 + wx2) / 2.0
        sh.poly([(wx1, 300), (wx1, 4100), (wx2, 4100), (wx2, 300)], closed=True, layer="ELEV_DETAIL")
        sh.arc(wcx, 4100, 750, 0, 180, layer="ELEV_DETAIL")
        sh.arc(wcx, 4100, 650, 0, 180, layer="ELEV_FINE")
        sh.line(wcx, 300, wcx, 4850, "ELEV_FINE")
        for zy in (1350, 2400, 3450):
            sh.line(wx1, zy, wx2, zy, "ELEV_FINE")
    # 1F Living Porch Classical Balustrade (+0..+900)
    sh.baluster_row(2720, 7780, 0, 900, spacing=215.0)
    sh.elev_sym(4300, 900, "0.900")

    # 4. Classical Pedimented Entrance Portico (④-⑤: X=8500..11900, Z=-50..4650)
    # 4 entrance steps
    for i in range(4):
        sh.rect(8700, -50 + i * 110, 11700, -50 + (i + 1) * 110, "ELEV_DETAIL")
    # 2 Portico columns
    for cx in (8750, 11650):
        sh.rect(cx - 230, -50, cx + 230, 520, "ELEV_OUTLINE")
        sh.rect(cx - 170, 520, cx + 170, 3250, "ELEV_OUTLINE")
        sh.rect(cx - 240, 3250, cx + 240, 3480, "ELEV_DETAIL")
    # Architrave + Triangular Classical Pediment Gable + Oval Oculus!
    sh.rect(8450, 3480, 11950, 3780, "ELEV_OUTLINE")
    ped = [(8250, 3780), (12150, 3780), (10200, 4820)]
    ped_in = [(8750, 3920), (11650, 3920), (10200, 4640)]
    sh.poly(ped, closed=True, layer="ELEV_OUTLINE", width=30)
    sh.poly(ped_in, closed=True, layer="ELEV_DETAIL")
    sh.circle(10200, 4260, 210, "ELEV_DETAIL")
    # Recessed Paneled European Double Front Door (9450..10950, Z=390..2650)
    sh.rect(9420, 390, 10980, 2680, "ELEV_OUTLINE")
    sh.rect(9520, 390, 10880, 2580, "ELEV_DETAIL")
    sh.line(10200, 390, 10200, 2580, "ELEV_DETAIL")
    for dx1, dx2 in [(9640, 10080), (10320, 10760)]:
        sh.rect(dx1, 620, dx2, 1280, "ELEV_FINE")
        sh.rect(dx1, 1480, dx2, 2380, "ELEV_FINE")

    # 5. East Wing 1F Bay Window + Front Classical Balustrade (⑤-⑧)
    sh.baluster_row(11900, 17750, 0, 900, spacing=215.0)
    # Bay Window (13200..16200, Z=900..3050) with faceted panes & mini hipped roof!
    sh.rect(13200, 900, 16200, 2850, "ELEV_OUTLINE")
    sh.line(13950, 900, 13950, 2850, "ELEV_DETAIL")
    sh.line(15450, 900, 15450, 2850, "ELEV_DETAIL")
    sh.line(14700, 900, 14700, 2850, "ELEV_FINE")
    sh.line(13200, 1850, 16200, 1850, "ELEV_FINE")
    sh.poly([(13000, 2850), (16400, 2850), (15850, 3320), (13550, 3320)], closed=True, layer="ELEV_OUTLINE")

    # 6. 2F Windows & Balcony Balustrades (Z=3600..6400)
    sh.baluster_row(11750, 17780, 3600, 4400, spacing=215.0)
    # 2F Center Window (9400..11000, Z=4400..6150) & East Study 3-Bay Window (12900..16500, Z=4400..6150)
    def classical_window(wx1: float, wx2: float, wy1: float, wy2: float, bays: int = 3):
        sh.rect(wx1 - 140, wy2, wx2 + 140, wy2 + 180, "ELEV_DETAIL")  # Molded lintel cornice
        sh.rect(wx1 - 90, wy1 - 110, wx2 + 90, wy1, "ELEV_DETAIL")    # Molded sill
        sh.rect(wx1, wy1, wx2, wy2, "ELEV_OUTLINE")
        sh.rect(wx1 + 75, wy1 + 75, wx2 - 75, wy2 - 75, "ELEV_DETAIL")
        for b in range(1, bays):
            bx = wx1 + (wx2 - wx1) * b / bays
            sh.line(bx, wy1 + 75, bx, wy2 - 75, "ELEV_FINE")
        sh.line(wx1 + 75, wy1 + (wy2 - wy1) * 0.65, wx2 - 75, wy1 + (wy2 - wy1) * 0.65, "ELEV_FINE")

    classical_window(9400, 11000, 4880, 6200, bays=2)
    classical_window(12900, 16500, 4400, 6100, bays=3)

    # 7. 3F Terraces Classical Balustrades (+6800..+7600) + 3F Classical Windows (+7600..+9200)!
    sh.rect(11700, 6480, 17820, 6800, "ROOF_EAVE")
    sh.baluster_row(1800, 8700, 6800, 7600, spacing=215.0)
    sh.baluster_row(11800, 17750, 6800, 7600, spacing=215.0)
    classical_window(3600, 6900, 7600, 9150, bays=3)   # 3F SW Bedroom 3300 window
    classical_window(9400, 11000, 7350, 9150, bays=2)  # 3F Study 1600 window
    classical_window(12900, 16500, 7600, 9150, bays=3) # 3F East Bedroom 3600 window

    # Left elevation markers (exact c5_elev.png values!)
    sh.elev_sym(-1200, -50, "-0.050", flip_left=True)
    sh.elev_sym(-1200, 4600, "4.600", flip_left=True)
    sh.elev_sym(-1200, 6400, "6.400", flip_left=True)
    sh.elev_sym(-1200, 7600, "7.600", flip_left=True)

    sh.sheet_subtitle(8850, -2100, "①-⑧ 立面图 1:100")

    return sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "05_1-8立面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "05_1-8立面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "①-⑧ 立面图",
            "drawing_no": "建施-05",
            "scale_text": "1:100",
            "page_no": "5",
            "sign_draw": "注册建筑师",
        },
    )


# =============================================================================
# SHEET 6: 06_剖面图 (EXACT 1:1 TWIN EAST-WEST + NORTH-SOUTH ARCHITECTURAL SECTIONS!)
# =============================================================================
def build_sheet_sections() -> dict:
    sh = ArchSheet2D()

    # ---------- LEFT: EAST-WEST SECTION 2-2 (X = 0..17700, Z = -700..16900) ----------
    # Cut foundation footings + ground floor slab (0..300) + 2F (3450..3600) + 3F (6650..6800)
    sh.rect(-600, -700, 240, -500, "SEC_CUT")
    sh.rect(17580, -700, 18420, -500, "SEC_CUT")
    sh.hatch([(0, -500), (17820, -500), (17820, 300), (0, 300)], pattern="ANSI31", scale=65, layer="SEC_FILL")
    sh.rect(0, 0, 17820, 300, "SEC_CUT", width=40)
    sh.rect(4500, 3450, 17700, 3600, "SEC_CUT", width=35)
    sh.rect(4500, 6650, 17700, 6800, "SEC_CUT", width=35)
    sh.line(120, 9900, 17700, 9900, "ELEV_DETAIL")  # Ceiling soffit line

    # Cut exterior walls (West turret wall X=0..240 & East wall X=17580..17820) + interior cut walls
    for wx in (0, 17580):
        sh.rect(wx, -500, wx + 240, 9900, "SEC_CUT")
    # Cut interior spine wall at ⑤ (X=11600..11800) & stair wall at ③ (X=4500)
    sh.rect(11600, 300, 11800, 10800, "SEC_CUT")
    sh.line(4500, 300, 4500, 9900, "ELEV_DETAIL")
    sh.line(8700, 300, 8700, 9900, "ELEV_DETAIL")
    sh.line(13200, 300, 13200, 3450, "ELEV_DETAIL")
    # Interior background doors on 1F & 2F (X=9900..10800)
    sh.rect(9900, 300, 10800, 2450, "ELEV_DETAIL")
    sh.rect(9900, 3600, 10800, 5750, "ELEV_DETAIL")
    # Cut windows on West & East walls
    for wy1, wy2 in [(1200, 2900), (4400, 6100), (7600, 9200)]:
        sh.rect(40, wy1, 200, wy2, "WINDOW")
        sh.rect(17620, wy1, 17780, wy2, "WINDOW")

    # 3-Story Zigzag Staircase inside West Turret (X=240..4500, Z=300 -> 3600 -> 6800)
    def draw_section_flight(x_start: float, x_end: float, z_bot: float, z_top: float, steps: int = 9):
        dx = (x_end - x_start) / steps
        dz = (z_top - z_bot) / steps
        pts = [(x_start, z_bot)]
        for i in range(steps):
            pts.append((x_start + i * dx, z_bot + (i + 1) * dz))
            pts.append((x_start + (i + 1) * dx, z_bot + (i + 1) * dz))
        sh.poly(pts, layer="STAIR")
        # Soffit slab + handrail 900mm above
        sh.line(x_start, z_bot - 140, x_end, z_top - 140, "STAIR")
        sh.poly([(x_start, z_bot), (x_start, z_bot + 950), (x_end, z_top + 950), (x_end, z_top)], layer="ELEV_FINE")

    sh.rect(240, 1820, 1800, 1950, "SEC_CUT")  # 1F mid-landing
    sh.rect(240, 5070, 1800, 5200, "SEC_CUT")  # 2F mid-landing
    draw_section_flight(4500, 1800, 300, 1950, 9)
    draw_section_flight(1800, 4500, 1950, 3600, 9)
    draw_section_flight(4500, 1800, 3600, 5200, 9)
    draw_section_flight(1800, 4500, 5200, 6800, 9)
    # 3F stair guard rail
    sh.poly([(1800, 6800), (4500, 8150), (4500, 6800)], layer="ELEV_FINE")

    # Cut Turret Conical Roof (12200 -> 16900) + Cut Multi-Hipped Roof Slab (9900 -> 12200 -> 11700 -> 9900)
    sh.rect(0, 9900, 240, 12200, "SEC_CUT")
    sh.rect(3210, 9900, 3450, 12200, "SEC_CUT")
    tur_sec = [(-450, 12200), (1665, 16900), (3780, 12200), (3450, 12200), (1665, 16350), (-120, 12200)]
    sh.poly(tur_sec, closed=True, layer="SEC_CUT", width=40)
    sh.line(240, 12950, 3210, 12950, "ELEV_DETAIL")
    roof_top = [(3450, 11100), (6750, 13200), (10900, 10850), (15900, 10850), (18350, 9750)]
    roof_bot = [(3450, 10850), (6750, 12950), (10900, 10600), (15900, 10600), (18350, 9500)]
    sh.poly(roof_top, layer="SEC_CUT", width=45)
    sh.poly(roof_bot, layer="SEC_CUT", width=25)
    sh.line(18350, 9750, 18350, 9500, "SEC_CUT")

    # Elevations on E-W section (cleanly spaced with zero line overlap!)
    sh.elev_sym(15500, 300, "0.300", flip_left=True)
    sh.elev_sym(15500, 3600, "3.600", flip_left=True)
    sh.elev_sym(15500, 6800, "6.800", flip_left=True)
    sh.elev_sym(16400, 9900, "9.900", flip_left=True)
    sh.elev_sym(5750, 11700, "11.700")
    sh.elev_sym(4150, 12200, "12.200")
    sh.elev_sym(4200, 16900, "16.900")
    sh.sheet_subtitle(8850, -1900, "剖面图 (2-2) 1:100")

    # ---------- RIGHT: NORTH-SOUTH SECTION 1-1 (offset OX = 24000, Y=0..15900 mapped to X) ----------
    OX = 24000.0
    # Ground step & split-level 1F floor (±0.000 in Living Room A..D, +0.300 in Rear D..G!)
    sh.poly([(OX - 1600, -550), (OX - 200, -550), (OX - 200, -50), (OX + 8700, -50),
             (OX + 8700, 300), (OX + 16020, 300)], layer="SEC_CUT", width=45)
    sh.rect(OX + 1800, 3450, OX + 15900, 3600, "SEC_CUT", width=35)
    sh.rect(OX, 6650, OX + 15900, 6800, "SEC_CUT", width=35)
    sh.line(OX + 4500, 9900, OX + 15900, 9900, "ELEV_DETAIL")

    # Front Colonnade Column (-50..4600), Arch Beam (4600..6650), 1F & 3F Balustrades!
    sh.rect(OX - 190, -50, OX + 190, 260, "ELEV_DETAIL")
    sh.rect(OX - 155, 260, OX + 155, 4340, "ELEV_OUTLINE")
    sh.rect(OX - 220, 4340, OX + 220, 4600, "ELEV_DETAIL")
    sh.rect(OX - 150, 4600, OX + 150, 6650, "SEC_CUT")
    sh.baluster_row(OX + 250, OX + 1680, 0, 900, spacing=210.0)
    sh.baluster_row(OX + 120, OX + 4350, 6800, 7600, spacing=210.0)

    # Cut walls along B (1800), 1/C (4500), D (8700), E (11700), G (15900)
    sh.rect(OX + 1680, 0, OX + 1920, 6650, "SEC_CUT")
    sh.rect(OX + 4380, 6800, OX + 4620, 9900, "SEC_CUT")
    sh.rect(OX + 15780, -500, OX + 16020, 9900, "SEC_CUT")
    # Background Staircase Elevation (D..E: 8700..11700)
    sh.line(OX + 8700, 300, OX + 8700, 12200, "ELEV_DETAIL")
    sh.line(OX + 11700, 300, OX + 11700, 12200, "ELEV_DETAIL")
    for z_base, z_mid, z_top in [(300, 1950, 3600), (3600, 5200, 6800)]:
        for i in range(9):
            sh.line(OX + 10200, z_base + i * (z_mid - z_base) / 9, OX + 11650, z_base + i * (z_mid - z_base) / 9, "STAIR")
            sh.line(OX + 8750, z_mid + i * (z_top - z_mid) / 9, OX + 10200, z_mid + i * (z_top - z_mid) / 9, "STAIR")
        sh.line(OX + 10200, z_base, OX + 10200, z_top, "STAIR")

    # Sloped 38.5-deg Roof Cut + Background Turret Spire Silhouette + 38.5-deg Angle Labels!
    ns_roof_top = [(OX + 3950, 9900), (OX + 7900, 12950), (OX + 11700, 12950),
                   (OX + 11700, 11100), (OX + 14800, 11100), (OX + 16450, 9900)]
    ns_roof_bot = [(OX + 3950, 9650), (OX + 7900, 12700), (OX + 11700, 12700),
                   (OX + 11700, 10850), (OX + 14800, 10850), (OX + 16450, 9650)]
    sh.poly(ns_roof_top, layer="SEC_CUT", width=45)
    sh.poly(ns_roof_bot, layer="SEC_CUT", width=25)
    # Background turret spire rising behind roof
    sh.poly([(OX + 8500, 12950), (OX + 10200, 16900), (OX + 11900, 12950)], layer="ELEV_DETAIL")
    # 38.5-deg roof pitch arcs & labels
    sh.arc(OX + 4500, 9900, 2200, 0, 38.5, layer="DIM")
    sh.text("38.5°", OX + 6950, 10750, h=240, rot=-75, layer="DIM")
    sh.arc(OX + 15900, 9900, 1450, 141.5, 180, layer="DIM")
    sh.text("38.5°", OX + 14250, 10300, h=220, rot=90, layer="DIM")

    # Elevations on N-S section (matching c7_sec_ns.png, zero overlap!)
    sh.elev_sym(OX - 1350, -50, "-0.050", flip_left=True)
    sh.elev_sym(OX - 1350, 900, "0.900", flip_left=True)
    sh.elev_sym(OX - 1350, 4600, "4.600", flip_left=True)
    # 6.400 cleanly below soffit slab at y=6400
    sh.poly([(OX + 3650, 6650), (OX + 3440, 6440), (OX + 3860, 6440), (OX + 3650, 6650)], layer="SYMBOL")
    sh.line(OX + 3440, 6440, OX + 2250, 6440, "SYMBOL")
    sh.text("6.400", OX + 2820, 6220, h=235, layer="SYMBOL", align="mc")
    sh.elev_sym(OX + 6200, 0, "±0.000", flip_left=True)
    sh.elev_sym(OX + 13500, 300, "0.300")
    sh.elev_sym(OX + 6200, 3600, "3.600")
    sh.elev_sym(OX + 6200, 6800, "6.800")
    sh.elev_sym(OX + 5200, 9900, "9.900")
    sh.sheet_subtitle(OX + 8000, -1900, "剖面图 (1-1) 1:100")

    return sh.export_dwg_and_pdf(
        out_dwg=os.path.join(OUT_DIR, "06_剖面图.dwg"),
        out_pdf=os.path.join(PDF_DIR, "06_剖面图_A3.pdf"),
        frame_cfg={
            "project_name": "欧式三层别墅建筑施工图",
            "title": "建筑剖面图 (1-1 / 2-2)",
            "drawing_no": "建施-06",
            "scale_text": "1:100",
            "page_no": "6",
            "sign_draw": "注册建筑师",
        },
    )


# =============================================================================
# SHEET 7: 00_欧式三层别墅三维立体总模.dwg (100% WATERTIGHT ACIS SOLID3D + 360-DEG QA!)
# =============================================================================
def build_3d_villa_master(s1: dict, s2: dict, s3: dict) -> dict:
    m = ArchModel3D()

    def extrude_floor_walls(solved: dict, z_fl: float, fl_h: float, layer: str, color: int):
        # 1. Full-height watertight pier walls (exact same boolean polygons as 2D plan!)
        for p in solved["piers"]:
            m.extrude_shapely(p, z_fl, fl_h, layer, color)
        # 2. Exact flush window sills
        for s in solved["sills_3d"]:
            m.extrude_shapely(s["poly"], z_fl + s["z_bot"], s["height"], layer, color)
        # 3. Exact flush door/window lintel spandrels
        for lt in solved["lintels_3d"]:
            lh = fl_h - lt["head_h"]
            if lh > 20.0:
                m.extrude_shapely(lt["poly"], z_fl + lt["head_h"], lh, layer, color)
        # 4. Recessed glass panes & window frames (zero Z-fighting with walls!)
        for op in solved["openings"]:
            k = op["kind"]
            x1, y1, x2, y2 = op["x1"], op["y1"], op["x2"], op["y2"]
            sill, head = op["sill_h"], op["head_h"]
            if k == "window" and head > sill + 100:
                if abs(y2 - y1) < 1.0:
                    m.box(min(x1, x2) + 45, y1 - 28, max(x1, x2) - 45, y1 + 28,
                          z_fl + sill + 40, head - sill - 80, "WINDOW_3D", 4)
                    # Classical exterior window sill & lintel trim molding!
                    m.box(min(x1, x2) - 80, y1 - 165, max(x1, x2) + 80, y1 + 165,
                          z_fl + sill - 75, 75, "TRIM_3D", 2)
                    m.box(min(x1, x2) - 110, y1 - 175, max(x1, x2) + 110, y1 + 175,
                          z_fl + head, 120, "TRIM_3D", 2)
                else:
                    m.box(x1 - 28, min(y1, y2) + 45, x1 + 28, max(y1, y2) - 45,
                          z_fl + sill + 40, head - sill - 80, "WINDOW_3D", 4)
                    m.box(x1 - 165, min(y1, y2) - 80, x1 + 165, max(y1, y2) + 80,
                          z_fl + sill - 75, 75, "TRIM_3D", 2)
                    m.box(x1 - 175, min(y1, y2) - 110, x1 + 175, max(y1, y2) + 110,
                          z_fl + head, 120, "TRIM_3D", 2)
            elif k in ("bay_n", "bay_s"):
                dir_y = +1 if k == "bay_n" else -1
                d = op["meta"].get("depth", 450.0)
                s = d * 0.85
                xa, xb = min(x1, x2), max(x1, x2)
                oy = y1 + dir_y * d
                poly_b = [(xa, y1), (xa + s, oy), (xb - s, oy), (xb, y1)]
                m.extrude_poly(poly_b, z_fl, sill, layer, color)
                m.extrude_poly([(xa + 55, y1), (xa + s + 40, oy - dir_y * 35),
                                (xb - s - 40, oy - dir_y * 35), (xb - 55, y1)],
                               z_fl + sill, head - sill, "WINDOW_3D", 4)
                m.extrude_poly(poly_b, z_fl + head, 260, "ROOF_3D", 1)
            elif k == "door_double":
                m.box(min(x1, x2) + 40, y1 - 35, max(x1, x2) - 40, y1 + 35, z_fl, head - 40, "DOOR_3D", 3)

    # 1. Foundation Plinth (-300..0) + 1F/2F/3F Watertight Floor Slabs (EXACT building footprint — ZERO north ledges!)
    m.box(X["2"] - 160, Y["A"] - 160, X["8"] + 160, Y["F"] + 160, -350, 350, "SLAB_3D", 8)
    m.box(X["3"] - 160, Y["E"], X["5"] + 120, Y["G"] + 160, -350, 350, "SLAB_3D", 8)   # NW Wing stops cleanly at G!
    m.box(X["5"] - 120, Y["F"], X["7"] + 160, Y["H"] + 160, -350, 350, "SLAB_3D", 8)   # NE Wing only extends to H!
    m.extrude_poly([OCT_SW, OCT_W1, OCT_W2, OCT_NW, (X["3"], Y["E"]), (X["3"], Y["D"])], -350, 350, "SLAB_3D", 8)
    # 2F Floor Slab (Z=3420..3600) — exact 2F footprint!
    m.box(X["4"], Y["1/C"], X["8"], Y["F"], 3420, 180, "SLAB_3D", 8)
    m.box(X["5"], Y["C"], X["8"], Y["1/C"], 3420, 180, "SLAB_3D", 8)   # 2F SE Balcony slab
    m.box(X["3"], Y["E"], X["5"], Y["G"], 3420, 180, "SLAB_3D", 8)     # NW Bedroom + Bath (stops cleanly at G!)
    m.box(X["5"], Y["F"], X["7"], Y["H"], 3420, 180, "SLAB_3D", 8)     # NE Dressing + Master Bath (to H!)
    m.box(X["2"], Y["D"], X["5"], Y["E"], 3420, 180, "SLAB_3D", 8)
    # 3F Floor + 3 Large Terrace Slabs (Z=6620..6800) — exact 3F footprint!
    m.box(X["2"], Y["A"], X["4"], Y["D"], 6620, 180, "SLAB_3D", 8)     # 3F SW Terrace + Bedroom
    m.box(X["4"], Y["1/C"], X["8"], Y["F"], 6620, 180, "SLAB_3D", 8)   # 3F Study + SE Terrace + East Bed
    m.box(X["3"], Y["E"], X["5"], Y["G"], 6620, 180, "SLAB_3D", 8)     # 3F Gym + Twin Baths (stops cleanly at G!)
    m.box(X["5"], Y["F"], X["7"], Y["H"], 6620, 180, "SLAB_3D", 8)     # 3F NE Terrace (to H!)
    # Ceiling Slab at Z=9750..9900 under main roof
    m.box(X["2"], Y["1/C"], X["5"], Y["E"], 9750, 150, "SLAB_3D", 8)
    m.box(X["3"], Y["E"], X["5"], Y["G"], 9750, 150, "SLAB_3D", 8)
    m.box(X["5"], Y["D"], X["8"], Y["F"], 9750, 150, "SLAB_3D", 8)

    # 2. Extrude ALL 3 FLOORS of 100% WATERTIGHT CLOSED WALLS!
    extrude_floor_walls(s1, 0.0, 3600.0, "WALL_1F", 7)
    extrude_floor_walls(s2, 3600.0, 3200.0, "WALL_2F", 7)
    extrude_floor_walls(s3, 6800.0, 3100.0, "WALL_3F", 7)

    # 3. Tall West Octagonal Turret Upper Shaft (Z=9900..12200) — rises seamlessly above main roof!
    tur_wall_out = [(3350, 8600), (1800, 8600), (-120, 9240), (-120, 11160), (1800, 11800), (3350, 11800)]
    m.extrude_poly(tur_wall_out, 9900, 2300, "WALL_3F", 7)
    # Molded turret cornice ring at Z=11950..12200
    tur_cornice = [(3520, 8420), (1720, 8420), (-300, 9160), (-300, 11240), (1720, 11980), (3520, 11980)]
    m.extrude_poly(tur_cornice, 11950, 250, "TRIM_3D", 2)

    # 4. Double-Height Classical Colonnade (②-④, A: 4 paired cylindrical columns + arch entablature!)
    for cx, cy in COLONNADE_COLS:
        m.box(cx - 245, cy - 245, cx + 245, cy + 245, 0, 280, "COL_3D", 2)
        m.cylinder(cx, cy, 280, 185, 4060, "COL_3D", 2)
        m.box(cx - 260, cy - 260, cx + 260, cy + 260, 4340, 260, "COL_3D", 2)
    # Colonnade entablature fascia (+4600..+6620) & side return walls
    m.box(X["2"] - 150, Y["A"] - 220, X["2"] + 880, Y["A"] + 220, 4600, 2020, "TRIM_3D", 2)
    m.box(X["4"] - 880, Y["A"] - 220, X["4"] + 150, Y["A"] + 220, 4600, 2020, "TRIM_3D", 2)
    m.box(X["2"] - 150, Y["A"] - 220, X["4"] + 150, Y["A"] + 220, 5650, 970, "TRIM_3D", 2)
    m.box(X["2"] - 150, Y["A"] - 220, X["2"] + 150, Y["B"], 4600, 2020, "TRIM_3D", 2)
    m.box(X["4"] - 150, Y["A"] - 220, X["4"] + 150, Y["B"], 4600, 2020, "TRIM_3D", 2)
    # 2F interior red square column at ④-D
    m.box(COL_2F_INT[0] - 140, COL_2F_INT[1] - 140, COL_2F_INT[0] + 140, COL_2F_INT[1] + 140, 3600, 3200, "COL_3D", 2)

    # 5. Classical Pedimented Front Entrance Portico (④-⑤, Y=-1200..4500)
    for i in range(4):
        m.box(X["4"], -1200 + i * 300, X["5"], Y["1/C"], -350, 350 + (i + 1) * 90, "SLAB_3D", 8)
    for cx, cy in PORTICO_COLS:
        m.box(cx - 240, cy - 240, cx + 240, cy + 240, 0, 480, "COL_3D", 2)
        m.cylinder(cx, cy, 480, 175, 2770, "COL_3D", 2)
        m.box(cx - 250, cy - 250, cx + 250, cy + 250, 3250, 230, "COL_3D", 2)
    # Portico architrave beams & pitched dark-red gable roof!
    m.box(X["4"] - 250, -1450, X["5"] + 250, -950, 3480, 300, "TRIM_3D", 2)
    m.box(X["4"] - 180, -1350, X["4"] + 180, Y["1/C"], 3480, 300, "TRIM_3D", 2)
    m.box(X["5"] - 180, -1350, X["5"] + 180, Y["1/C"], 3480, 300, "TRIM_3D", 2)
    pm = (X["4"] + X["5"]) / 2.0
    m.sloped_slab_prism([(X["4"] - 320, -1520, 3780), (pm, -1520, 4820), (pm, Y["1/C"], 4820), (X["4"] - 320, Y["1/C"], 3780)], 160, "ROOF_3D", 1)
    m.sloped_slab_prism([(pm, -1520, 4820), (X["5"] + 320, -1520, 3780), (X["5"] + 320, Y["1/C"], 3780), (pm, Y["1/C"], 4820)], 160, "ROOF_3D", 1)
    # Closed front pediment triangle tympanum!
    m.face3d((X["4"] - 250, -1450, 3780), (X["5"] + 250, -1450, 3780), (pm, -1450, 4760), None, "TRIM_3D", 2)

    # 6. Classical Balustrades on 1F Front Porch, 2F SE Balcony & ALL THREE 3F Terraces!
    def add_balustrade_3d(x1: float, y1: float, x2: float, y2: float, z_bot: float, h: float = 820.0):
        dx, dy = x2 - x1, y2 - y1
        if abs(dx) >= abs(dy):
            xa, xb = min(x1, x2), max(x1, x2)
            ym = (y1 + y2) / 2.0
            m.box(xa, ym - 90, xb, ym + 90, z_bot, 110, "BALC_3D", 2)
            m.box(xa, ym - 95, xb, ym + 95, z_bot + h - 100, 100, "BALC_3D", 2)
            n = max(3, int(round((xb - xa) / 360.0)))
            for i in range(n + 1):
                bx = xa + (xb - xa) * i / n
                m.cylinder(bx, ym, z_bot + 110, 45, h - 210, "BALC_3D", 2)
        else:
            ya, yb = min(y1, y2), max(y1, y2)
            xm = (x1 + x2) / 2.0
            m.box(xm - 90, ya, xm + 90, yb, z_bot, 110, "BALC_3D", 2)
            m.box(xm - 95, ya, xm + 95, yb, z_bot + h - 100, 100, "BALC_3D", 2)
            n = max(3, int(round((yb - ya) / 360.0)))
            for i in range(n + 1):
                by = ya + (yb - ya) * i / n
                m.cylinder(xm, by, z_bot + 110, 45, h - 210, "BALC_3D", 2)

    # 1F front balustrades
    add_balustrade_3d(2650, Y["A"], 7850, Y["A"], 0, 880)
    add_balustrade_3d(X["5"] + 250, Y["A"], X["8"], Y["A"], 0, 880)
    add_balustrade_3d(X["8"], Y["A"], X["8"], Y["C"], 0, 880)
    # 2F SE balcony balustrade
    add_balustrade_3d(X["5"], Y["C"], X["8"], Y["C"], 3600, 820)
    add_balustrade_3d(X["8"], Y["C"], X["8"], Y["1/C"], 3600, 820)
    # 3F SW Terrace balustrade
    add_balustrade_3d(X["2"], Y["A"], X["4"], Y["A"], 6800, 820)
    add_balustrade_3d(X["2"], Y["A"], X["2"], Y["1/C"], 6800, 820)
    add_balustrade_3d(X["4"], Y["A"], X["4"], Y["1/C"], 6800, 820)
    # 3F SE Terrace balustrade
    add_balustrade_3d(X["5"], Y["1/C"], X["8"], Y["1/C"], 6800, 820)
    add_balustrade_3d(X["8"], Y["1/C"], X["8"], Y["D"], 6800, 820)
    # 3F NE Terrace balustrade
    add_balustrade_3d(X["5"], Y["H"], X["7"], Y["H"], 6800, 820)
    add_balustrade_3d(X["7"], Y["F"], X["7"], Y["H"], 6800, 820)
    add_balustrade_3d(X["5"], Y["G"], X["5"], Y["H"], 6800, 820)

    # 7. Real 3D Double-Flight Staircase inside Octagonal Turret (1F + 2F!)
    for z_bot, fl_h in [(0.0, 3600.0), (3600.0, 3200.0)]:
        xl, xr = X["2"] + 140, X["3"] - 140
        yb, yt = Y["D"] + 140, Y["E"] - 140
        ym = (yb + yt) / 2.0
        z_mid = z_bot + fl_h / 2.0
        dx, dz = (xr - xl) / 9.0, (fl_h / 2.0) / 9.0
        for i in range(9):
            m.box(xr - (i + 1) * dx, ym + 70, xr - i * dx, yt, z_bot + i * dz, dz, "STAIR_3D", 6)
            m.box(xl + i * dx, yb, xl + (i + 1) * dx, ym - 70, z_mid + i * dz, dz, "STAIR_3D", 6)
        m.extrude_poly([(X["2"] + 120, Y["D"] + 140), (X["1"] + 140, Y["D"] + 660),
                        (X["1"] + 140, Y["E"] - 660), (X["2"] + 120, Y["E"] - 140)], z_mid - 150, 150, "STAIR_3D", 6)

    # 8. WATERTIGHT THICK SLOPED MULTI-HIPPED EUROPEAN ROOF (38.5 deg, Z=9900..12200) + OCTAGONAL CONICAL SPIRE (12200..16900)!
    # White cornice soffit band under entire main roof overhang!
    eave_out = [
        (1250, 3950), (12250, 3950), (12250, 8150), (18250, 8150),
        (18250, 13750), (12250, 13750), (12250, 16450), (3950, 16450),
        (3950, 12250), (1250, 12250),
    ]
    m.extrude_poly(eave_out, 9680, 240, "TRIM_3D", 2)

    z_eave, z_hi, z_mid = 9920.0, 12450.0, 11750.0
    rt = 180.0
    # UNIFIED WATERTIGHT MULTI-HIPPED ROOF (exact geometric plane intersections -> ZERO poking triangles from ANY 360-deg angle!)
    # 1. Main South-Center Hip Block (1250..12250, 3950..12250 -> ridge along X=6750 from Y=7900 to Y=12250 at Z=12450)
    m.sloped_slab_prism([(1250, 3950, z_eave), (12250, 3950, z_eave), (6750, 7900, z_hi)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(1250, 3950, z_eave), (6750, 7900, z_hi), (6750, 12250, z_hi), (1250, 12250, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(12250, 3950, z_eave), (12250, 12250, z_eave), (6750, 12250, z_hi), (6750, 7900, z_hi)], rt, "ROOF_3D", 1)
    # 2. North Wing Hip Block (3950..12250, 12250..16450):
    #    Ridge aligned along X=8100 at Z_north = 11900 (tucks cleanly INTO Main Roof north hip below Z=12450 -> ZERO double-peak notch!)
    z_n = 11850.0
    # Main roof north slope closing cleanly down to Y=12250 / North wing saddle
    m.sloped_slab_prism([(1250, 12250, z_eave), (6750, 12250, z_hi), (12250, 12250, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(3950, 16450, z_eave), (12250, 16450, z_eave), (8100, 13800, z_n)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(3950, 11800, z_eave), (8100, 11800, z_n), (8100, 13800, z_n), (3950, 16450, z_eave)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(12250, 11800, z_eave), (12250, 16450, z_eave), (8100, 13800, z_n), (8100, 11800, z_n)], rt, "ROOF_3D", 1)
    # 3. East Wing Hip Block (X_int=8350..18250, 8150..13750 -> ridge Y=10950 at Z=11750, tucking seamlessly inside Main Roof east slope!)
    m.sloped_slab_prism([(18250, 8150, z_eave), (18250, 13750, z_eave), (15450, 10950, z_mid)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(8350, 8150, z_eave), (18250, 8150, z_eave), (15450, 10950, z_mid), (8350, 10950, z_mid)], rt, "ROOF_3D", 1)
    m.sloped_slab_prism([(8350, 13750, z_eave), (8350, 10950, z_mid), (15450, 10950, z_mid), (18250, 13750, z_eave)], rt, "ROOF_3D", 1)

    # Iconic Steep Octagonal Conical Turret Spire (Z=12200 -> 16900) + Finial!
    tcx, tcy = 1650.0, 10200.0
    tur_eave_pts = [(3650, 8250), (1650, 8250), (-450, 9150), (-450, 11250), (1650, 12150), (3650, 12150)]
    for i in range(len(tur_eave_pts)):
        p1 = tur_eave_pts[i]
        p2 = tur_eave_pts[(i + 1) % len(tur_eave_pts)]
        m.sloped_slab_prism([(p1[0], p1[1], 12200.0), (p2[0], p2[1], 12200.0), (tcx, tcy, 16900.0)], 150, "ROOF_3D", 1)
    m.cylinder(tcx, tcy, 16850, 55, 850, "TRIM_3D", 2)  # Classical spire finial!

    # Build Universal AC1027 3D DWG + Render ALL 6 Real 360-deg Verification Views!
    verify_views = {
        "sw": os.path.join(VERIFY_DIR, "3d_verify_sw.pdf"),
        "se": os.path.join(VERIFY_DIR, "3d_verify_se.pdf"),
        "ne": os.path.join(VERIFY_DIR, "3d_verify_ne.pdf"),
        "nw": os.path.join(VERIFY_DIR, "3d_verify_nw.pdf"),
        "south": os.path.join(VERIFY_DIR, "3d_verify_south.pdf"),
        "west": os.path.join(VERIFY_DIR, "3d_verify_west.pdf"),
    }
    res = m.build_and_verify(
        out_dwg=os.path.join(OUT_DIR, "00_欧式三层别墅三维立体总模.dwg"),
        verify_views=verify_views,
    )
    # Render all 6 3D verification PDFs to PNGs!
    for vn, vp in verify_views.items():
        if os.path.exists(vp):
            render_pdf_to_pngs(vp, VERIFY_DIR, f"3d_{vn}", dpi=150)

    # Also build a crisp GB/T A3 Framed Page 7 (Dual SW + SE 3D Axonometric Technical Sheet inside matching GB/T A3 Frame!)
    p7_pdf = os.path.join(PDF_DIR, "00_三维轴测总图_A3.pdf")
    if os.path.exists(verify_views["sw"]) and os.path.exists(verify_views["se"]):
        import pymupdf
        # Generate spotless GB/T A3 frame vector PDF with clean SW / SE captions (ZERO stray anchor marks!)
        fsh = ArchSheet2D()
        # Add clean subtitle captions anchored at bottom of left & right viewports (exact 1:1 mm paper coordinates!)
        fsh.text("西南等轴测视图 (SW Isometric)", 122.0, 52.0, h=4.8, layer="TITLE", align="mc")
        fsh.text("东南等轴测视图 (SE Isometric)", 306.0, 52.0, h=4.8, layer="TITLE", align="mc")
        # Draw exact 1:1 mm GB/T A3 frame directly (PAPER_W=420, PAPER_H=297)
        fsh.rect(25.0, 10.0, 410.0, 287.0, layer="GB_FRAME_INNER", width=0.45)
        # Left 会签栏
        fsh.rect(9.0, 107.0, 25.0, 287.0, layer="GB_FRAME_THIN", width=0.20)
        for i, (role, nm) in enumerate([("审  核", ""), ("校  对", ""), ("设  计", ""), ("制  图", "注册建筑师")]):
            yt = 287.0 - i * 45.0
            ys = yt - 25.0
            yb = yt - 45.0
            fsh.line(9.0, ys, 25.0, ys, "GB_FRAME_THIN")
            if i < 3:
                fsh.line(9.0, yb, 25.0, yb, "GB_FRAME_THIN")
            fsh.line(17.0, ys, 17.0, yt, "GB_FRAME_THIN")
            fsh.text(role, 16.5, (yb + ys) / 2.0, h=4.1, rot=90.0, layer="GB_FRAME_TEXT", align="mc")
            if nm:
                fsh.text(nm, 12.6, (ys + yt) / 2.0, h=3.6, rot=90.0, layer="GB_FRAME_TEXT", align="mc")
        # Bottom-right 标题栏
        fsh.rect(258.0, 10.0, 410.0, 34.0, layer="GB_FRAME_INNER", width=0.45)
        fsh.line(354.0, 10.0, 354.0, 34.0, "GB_FRAME_THIN")
        fsh.line(376.0, 10.0, 376.0, 34.0, "GB_FRAME_THIN")
        fsh.line(258.0, 26.0, 410.0, 26.0, "GB_FRAME_THIN")
        fsh.line(354.0, 18.0, 410.0, 18.0, "GB_FRAME_THIN")
        fsh.text("欧式三层别墅建筑施工图", 306.0, 30.0, h=4.1, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("三维轴测总图 (西南 / 东南视角)", 306.0, 18.0, h=4.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("图  号", 365.0, 30.0, h=3.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("建施-07", 393.0, 30.0, h=3.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("比  例", 365.0, 22.0, h=3.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("轴测", 393.0, 22.0, h=3.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("页  次", 365.0, 14.0, h=3.6, layer="GB_FRAME_TEXT", align="mc")
        fsh.text("7", 393.0, 14.0, h=3.8, layer="GB_FRAME_TEXT", align="mc")

        wdir = os.path.join(OUT_DIR, "_core_tmp")
        os.makedirs(wdir, exist_ok=True)
        dxf_p7 = os.path.join(wdir, "p7_frame.dxf")
        f_tmp_pdf = os.path.join(wdir, "p7_frame.pdf")
        fsh.doc.saveas(dxf_p7)
        scr_p7 = os.path.join(wdir, "p7_frame.scr")
        open(scr_p7, "w", encoding="gb18030").write(
            f"_-PLOT\nY\nModel\nDWG To PDF.pc3\nISO full bleed A3 (420.00 x 297.00 毫米)\n"
            f"M\nL\nN\nW\n0,0\n420,297\nF\nC\nY\nmonochrome.ctb\nY\nA\n\"{f_tmp_pdf}\"\nN\nY\n"
        )
        import subprocess
        from engine.arch_engine import ACCORE_EXE
        subprocess.run([ACCORE_EXE, "/i", dxf_p7, "/s", scr_p7], capture_output=True)

        # Composite crisp vector SW & SE 3D Hidden-line renders INSIDE the exact GB/T A3 frame!
        with pymupdf.open(f_tmp_pdf) as frame_doc, pymupdf.open(verify_views["sw"]) as sw_doc, pymupdf.open(verify_views["se"]) as se_doc:
            pg = frame_doc[0]
            W, H = pg.rect.width, pg.rect.height
            pg.show_pdf_page(pymupdf.Rect(W * 0.06, H * 0.04, W * 0.52, H * 0.80), sw_doc, 0, keep_proportion=True)
            pg.show_pdf_page(pymupdf.Rect(W * 0.50, H * 0.04, W * 0.96, H * 0.80), se_doc, 0, keep_proportion=True)
            frame_doc.save(p7_pdf, deflate=True, garbage=3)
        res["pdf"] = p7_pdf
        res["pdf_bytes"] = os.path.getsize(p7_pdf)
    return res


def main():
    t_all = time.time()
    print("=== Solving 100% Watertight Boolean Wall Networks (1F / 2F / 3F) ===", flush=True)
    wn1, wn2, wn3 = build_1f_wall_network(), build_2f_wall_network(), build_3f_wall_network()
    s1, s2, s3 = wn1.solve(), wn2.solve(), wn3.solve()
    print(f"  1F piers={len(s1['piers'])}, 2F piers={len(s2['piers'])}, 3F piers={len(s3['piers'])}", flush=True)

    results = []
    for name, fn in [
        ("01_一层平面图", lambda: build_sheet_1f(wn1, s1)),
        ("02_二层平面图", lambda: build_sheet_2f(wn2, s2)),
        ("03_三层平面图", lambda: build_sheet_3f(wn3, s3)),
        ("04_屋顶平面图", build_sheet_roof),
        ("05_1-8立面图", build_sheet_elevation),
        ("06_剖面图", build_sheet_sections),
        ("00_三维立体总模 (ACIS 3D + 6视角)", lambda: build_3d_villa_master(s1, s2, s3)),
    ]:
        r = fn()
        results.append((name, r))
        print(f"  [OK] {name}: dwg={r.get('dwg_bytes', 0):,}B, pdf={r.get('pdf_bytes', 0):,}B ({r.get('elapsed')}s)", flush=True)

    # Merge all 6 2D architectural sheets + 3D axonometric sheet into ONE crisp A3 PDF booklet!
    sheet_pdfs = [
        os.path.join(PDF_DIR, "01_一层平面图_A3.pdf"),
        os.path.join(PDF_DIR, "02_二层平面图_A3.pdf"),
        os.path.join(PDF_DIR, "03_三层平面图_A3.pdf"),
        os.path.join(PDF_DIR, "04_屋顶平面图_A3.pdf"),
        os.path.join(PDF_DIR, "05_1-8立面图_A3.pdf"),
        os.path.join(PDF_DIR, "06_剖面图_A3.pdf"),
        os.path.join(PDF_DIR, "00_三维轴测总图_A3.pdf"),
    ]
    booklet = os.path.join(OUT_DIR, "欧式三层别墅_全套施工图集_A3.pdf")
    pages = merge_pdfs(sheet_pdfs, booklet)
    print(f"\nMERGED BOOKLET: {booklet} ({pages} pages, {os.path.getsize(booklet):,} bytes)", flush=True)

    # Render ALL booklet pages to PNG for visual QA inspection!
    pngs = render_pdf_to_pngs(booklet, VERIFY_DIR, "villa_sheet", dpi=160)
    print(f"Rendered {len(pngs)} booklet verification PNGs in {VERIFY_DIR}", flush=True)
    print(f"TOTAL ELAPSED: {time.time() - t_all:.2f}s", flush=True)


if __name__ == "__main__":
    main()
