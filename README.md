# Tianzheng AI CAD Workflow (`tianzheng-ai-cad-workflow`)

[![AutoCAD](https://img.shields.io/badge/AutoCAD-2020--2025%20(AC1027)-blue)](https://www.autodesk.com/)
[![Tianzheng](https://img.shields.io/badge/天正建筑-T20%20%2F%20T30-brightgreen)](#)
[![Agent Skill](https://img.shields.io/badge/Agent%20Skill-SKILL.md-purple)](skills/tianzheng-cad-workflow/SKILL.md)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

面向 **AutoCAD + 天正建筑（T20 / T30）** 的全链路 AI 建筑施工图自动化生成工作流、原生进程内 .NET MCP 插件、全闭合布尔建墙/三维 ACIS 引擎与跨平台 Agent Skill。

---

## 核心特性

1. **全闭合布尔墙体 + 二三维一体化引擎（`engine/arch_engine.py`）**
   - 使用 `shapely` 对外墙闭合回路（含斜角八角塔）与内墙进行精确斜接并集与门窗洞口扣减，彻底消除墙角不闭合、V 型缺口与 T 型接缝线。
   - 同一套布尔墙体轮廓同时驱动 **2D 施工平面图** 与 **3D ACIS `Solid3d` 实体墙高/窗台/过梁/楼板/坡屋顶**，每张单层 DWG 均自带真实三维实体高度。
   - 统一经由 AutoCAD 官方无头核心引擎 `accoreconsole.exe` 导出 **`AC1027`（AutoCAD 2013/2020/2024 通用原生格式）**，**天正 T20+CAD2020 与天正 T30+CAD2024 打开效果 100% 一致**、零代理框、零干扰前台窗口（单张约 1.5–2.4 秒）。
2. **国标 GB/T 50001 A3 黑白矢量施工图集 PDF 一键出图**
   - 原生调用 `DWG To PDF.pc3` + `monochrome.ctb` + `ISO full bleed A3 (420×297mm)`，自动统一仿宋（`simfang.ttf`）防乱码字体与建筑规范线宽分级（内图框 `0.50mm`、墙体 `0.35mm`、门窗 `0.18mm`、轴线标注 `0.09mm`）。
   - 自动套绘标准 **加粗内图框 + 左侧竖向会签栏（审核/校对/设计/制图）+ 右下角标题栏（图名/图号/比例/页次）** 并合并多页图集 PDF。
3. **天正 / AutoCAD 原生进程内 C# MCP 插件 v0.5.1（`plugin/`）**
   - 嵌入 Streamable HTTP MCP Server（默认 `http://127.0.0.1:18924/mcp`），毫秒级直接读写天正 `IComWall` / `IComOpening` / `IComSlab` / `IComStair` / `IComSlopeRoof` 等 COM 属性。
   - **双后台模式**：支持离屏侧数据库 `SideDbEngine`（`bg_new` / `bg_walls` / `bg_draw` / `bg_save`，零 UI 触碰克隆生成真实 `TDbWall`）与隐藏后台工作进程 `BackgroundWorker`（`TZAIBGSTART`），以及天正内一键出图命令 `TZAIPLOT`。
4. **即装即用 Agent Skill（`skills/tianzheng-cad-workflow/`）**
   - 标准 `SKILL.md` + 参考文档（天正命令与 COM 属性速查、GB/T A3 蓝图打印规范），可直接复用到 Antigravity、Claude Code、Codex、Cursor 等 AI Coding Agent。

---

## 示例成图效果（欧式三层别墅 1:1 全套 7 页）

> 完整 7 张 `AC1027` 2D+3D DWG 与 7 页国标 A3 矢量图集 PDF 见 [`examples/european_villa/outputs/`](examples/european_villa/outputs/)。

| 一层平面图（全闭合布尔墙体 + 真弧门窗 + CENTER 轴网） | ①-⑧ 欧式正立面图（矢量西班牙瓦 + 宝瓶栏杆） |
| :---: | :---: |
| ![一层平面图](examples/european_villa/previews/01_1f_plan.png) | ![立面图](examples/european_villa/previews/05_elevation.png) |

| 东西向 + 南北向双剖面图（16.900 塔尖 + 38.5° 坡角） | 三维轴测总图（真 ACIS Solid3d 西南/东南双视角） |
| :---: | :---: |
| ![剖面图](examples/european_villa/previews/06_sections.png) | ![三维轴测总图](examples/european_villa/previews/00_3d_iso_sheet.png) |

---

## 目录结构

```text
tianzheng-ai-cad-workflow/
├── docs/
│   └── WORKFLOW.md                        # 端到端建筑 CAD 自动化制图与 360° 质检工作流
├── skills/
│   └── tianzheng-cad-workflow/
│       ├── SKILL.md                       # 可复用 Agent Skill 主文件
│       └── references/
│           ├── tianzheng-commands.md      # 天正 T20/T30 命令、COM 属性与跨版本兼容矩阵
│           └── gbt-a3-plotting.md         # GB/T 50001 A3 图框坐标、线宽与打印脚本规范
├── engine/
│   └── arch_engine.py                     # Shapely 全闭合布尔墙体 + 3D ACIS + A3 PDF 引擎
├── pytianzheng/
│   └── __init__.py                        # 天正原生 MCP 插件 Python 客户端 (v0.5.0)
├── plugin/
│   ├── build.ps1                          # 自动探测 AutoCAD SDK 并编译 .NET 4.8 DLL
│   ├── install_bundle.ps1                 # 一键部署到 Autodesk ApplicationPlugins 自动加载
│   ├── PackageContents.xml                # Autodesk 官方自动加载清单
│   ├── assets/unit_wall.dwg               # Side-DB 离屏克隆真实 TDbWall 原型墙
│   └── TianzhengNativePlugin/             # C# 原生插件全量源码
└── examples/
    └── european_villa/
        ├── build_villa_master.py          # 欧式三层别墅 7 图 + A3 PDF 图集一键生成脚本
        ├── plot_all_blueprints.py         # 批量套绘 GB/T A3 图框并打印 PDF 图集工具
        ├── previews/                      # 成图预览 PNG
        └── outputs/                       # 7 张 AC1027 DWG + 7 页国标 A3 矢量 PDF 图集
```

---

## 快速开始

### 1. 安装 Python 依赖
```bash
pip install -r requirements.txt
```

### 2. 无头一键生成全套 2D+3D 通用 DWG（`AC1027`）与 A3 施工图集 PDF
确保本机已安装 AutoCAD 2020–2025（含 `accoreconsole.exe`，如在自定义路径可设置环境变量 `AUTOCAD_CORE_CONSOLE`）：
```bash
python examples/european_villa/build_villa_master.py
```
全套 7 张 DWG 与合并后的 7 页 A3 矢量 PDF 将在 ~18 秒内输出至 `examples/european_villa/outputs/`。

### 3. 编译并安装天正 / AutoCAD 原生进程内 MCP 插件（可选）
```powershell
powershell -ExecutionPolicy Bypass -File plugin\install_bundle.ps1
```
重启天正建筑 / AutoCAD 后自动加载，命令行支持：
- `TZAISTART` / `TZAISTOP` / `TZAISTATUS`：启停与检查本地 HTTP MCP 服务
- `TZAIBGSTART` / `TZAIBGSTOP` / `TZAIBGMODE`：启停隐藏后台工作进程、切换默认后台绘图模式
- `TZAIPLOT`：一键为当前图纸套绘国标 GB/T A3 图框并打印黑白矢量 PDF

### 4. 安装 Agent Skill 到本地 AI 工具
将 `skills/tianzheng-cad-workflow/` 复制到你的 Agent 技能目录即可自动发现：
```powershell
Copy-Item -Recurse skills\tianzheng-cad-workflow "$env:USERPROFILE\.agents\skills\tianzheng-cad-workflow"
```

---

## 已知局限与后续改进方向
- 示例别墅的二、三层楼梯细节（踏步切线与三层梯井口造型）仍保留为当前快照版本，可在 `examples/european_villa/build_villa_master.py` 中直接按需继续微调。
- 如项目强制要求在 **天正 T20** 的 `Ctrl+1` 特性栏中显示天正专有 `TDbWall` 参数对象（而非通用三维实体 `Solid3d`），需在天正 T30 中通过 **文件布图 → 图形导出 (`TSaveAs`) → `T20V6/V8`** 降级保存；详细说明见 [`skills/tianzheng-cad-workflow/references/tianzheng-commands.md`](skills/tianzheng-cad-workflow/references/tianzheng-commands.md)。

## License
[MIT](LICENSE)
