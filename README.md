# Tianzheng AI CAD Workflow (`tianzheng-ai-cad-workflow`) — v0.9.0 (100% Zero-Prototype All-Native BIM + Universal T8 Export)

[![Tianzheng](https://img.shields.io/badge/全版本原生兼容-天正%20T7%20%2F%20T8%20%2F%20T20%20%2F%20T30%20零原型直出-brightgreen)](#)
[![AutoCAD](https://img.shields.io/badge/AutoCAD-2013--2025%20(R23%2FR24%2FR25%20AC1027)-blue)](https://www.autodesk.com/)
[![Agent Skill](https://img.shields.io/badge/Agent%20Skill-SKILL.md-purple)](skills/tianzheng-cad-workflow/SKILL.md)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

面向 **天正建筑 T20（V6–V10）与 T30 + AutoCAD 2019–2025（`R23` / `R24` / `R25`）** 的全链路 AI 建筑施工图自动化生成工作流：实现 **9 大天正原生实体 100% 零原型（Zero-Prototype）纯代码直出**、**零弹窗全版本通用天正 8 (`T8`) + `AC1027` 原生 2D+3D 直存**、统一单一事实源 `BuildingIR`、零硬编码 RVA 进程内 .NET MCP 插件、国标 GB/T 50001 A3 黑白矢量出图引擎与跨平台 Agent Skill。

---

## v0.9.0 核心突破：9 大天正原生构件 100% 零原型直出 + 多层全原生实战加固

- **彻底告别 `unit_*.dwg` 原型依赖（100% `RXClass.Create()` 纯代码直造全部 9 大天正原生实体！）**：
  - 无需预先运行 `TZAIGENPROTO` 提取原型库，像写 Python 绘图库一样直接在离屏 Side-DB 毫秒级创建完整 2D+3D 原生天正构件（单栋 5 层 51m×43m L 形办公楼 **226 墙 + 12 弧形幕墙 + 218 自动开洞门窗 + 265 方/圆柱 + 10 双跑楼梯 + 5 楼板** 仅耗时 **`~500 ms`**！）：
    1. `TDbWall`（直墙/内外墙/女儿墙，`bg_walls`）
    2. `TDbCurtainWall`（直/弧形玻璃幕墙含立柱横梁分格，`bg_curtain_walls`）
    3. `TDbOpening`（5 类门窗：`door_single` / `door_double` / `door_sliding` / `door_garage` / `window` + `hole`，自带原生 2D/3D 样式块，自动绑墙真开洞且支持多层绝对标高 Z，`bg_openings`）
    4. `TDbColumn`（方柱 / 旋转柱 / 圆柱，`bg_columns`）
    5. `TDbRectStair`（双跑直梯含休息平台与 2D 折断箭头，`bg_stairs`）
    6. `TDbArcStair`（真实踏步三维弧形/旋转楼梯，`bg_arc_stair`）
    7. `TDbSlab`（支持多边形边界与楼梯井洞口扣减，`bg_slab`）
    8. `TDbSlopeRoof`（等坡度坡屋顶，`bg_roof`）
    9. `TDbDimension2`（天正原生连续建筑尺寸标注，已修正 `SetDist2DimLine(signedDist, 0)` 精准偏移，`bg_dimensions` / `bg_dim_chain`）
- **实测精确 `TArch` 存档版本映射 & 工程级稳定性加固**：
  - 依据 `TDbWall::dwgOutFields` 反汇编实测校准全系列版本号：`t3=3`、`t7=7`（不加密 `TDbWall v6`）、`t8=8`（默认全版本通用）、`t9=9`、`t2013=10`、`t2014=11`、`t20v6=14`、`t20v7=15`、`t20v8=16`、`t20v9=19`、`t20v10=20`、`t30=21`。
  - 修复多层总装中 `CreateOpeningNative` 的 `SetSill` 覆盖高层 `Location.Z` 的问题（现在 2F–5F 高层门窗自动精准绑定到对应楼层墙体并 3D 开洞）。
  - 修复 `PlotEngineApi` 在 AutoCAD 仅打开唯一空白 `Drawing1.dwg` 时连续批量打印导致 `CloseAndDiscard` 后文档数归零的保护逻辑。

---

## v0.8.0 里程碑：零弹窗直存全版本通用 `天正8 (T8) + AC1027` & 实测 T20 V10 全栈打通

- **一次出图，全版本天正 100% 一致打开（彻底终结 T30/T20 版本墙！）**：
  - 逆向验证 `tch_kernal.arx` 导出全局变量 `TchGeLib::g_nSaveTArchVer`（T20 `sys23x64` 与 T30 `sys20..sys25x64` 100% 导出同名符号，驱动全内核 2,012 处 `dwgOutFields` 序列化分支）。
  - `bg_save_drawing` / `save_drawing` / `extract_prototypes` **默认自动以 `tarch_version="t8"`（值 `8` = 天正 8）+ `dwg_version="AC1027"` + `Saveproxygraphics=1` 离屏保存**（并在 Side-DB 下自动清理 T30 独有全局字典 `TDbBuildingManager` / `TDbOpeningDetailManager`，完整复刻天正官方「整图导出 → 天正8文件」但耗时 `<5ms`、零弹窗！）。
  - **在天正 T30 + CAD 2024 上直出的原生图纸，发给天正 T8 / T2014 / T20 V1–V10 + CAD 2013–2020 无需手动「整图导出」或「旧图转换」，打开即 100% 原生天正构件 + 完整 2D/3D 立体模型**；纯 AutoCAD 无天正也可通过内嵌代理图形直接看图！如需保存宿主原版格式，传 `tarch_version="native"` 即可。
- **实测打通真实天正 T20 V10 (`sys23x64`) + T30 (`sys23..25x64`) 一套代码通用**：
  - **多锚点投票偏移探测（`FindLeaToCallee` + `VirtualQuery`）**：`column_data` / `opening_data` / `wall_data` / `slope_roof_data` 全部由多独立调用点反汇编投票确认（实测 T20 V10 为 `6/3/3/2` 票，T30 R24 为 `5/1/2/3` 票，AutoCAD 2025 R25 自动捕获 `-8` 字节位移），未探出明确报 `"unresolved"`，绝不静默回退危险常量。
  - **T20/T30 能力分组与真回退**：针对真实 T20 V10 缺少的 4 个 T30 导出（`AddLinkOpeningId` / `GetLinkOpeningIdNum` / `SetSecParaB` / `SetSecParaH`），`WallOpeningBinder` 自动切换 T20 原生 `TDbOpening::InsertIntoWall(TDbWall*)` 绑墙开洞，`ResizeColumnNative` 将 `SetSecParaB/H` 降级为可选 `TryResolve`，两端 `/health` 均实现 `core_symbols_resolved == core_symbols_total` 且 `offsets_all_probed == true`。
  - **`pytianzheng.connect()` 端口自动发现**：默认自动探测 `18924..18934` 活跃天正实例，不再因多开天正端口顺延（如 `18925`）报错。

---

## v0.7.0–v0.7.1 架构底座：零硬编码地址原生天正内核与完整 2D+3D 门窗样式

- **`TianzhengNativeResolver`（零 RVA）**：所有原生方法均按 `tch_kernal.arx` 导出的 C++ 符号名经 `GetProcAddress` 动态解析，实体通过 AutoCAD 官方 `RXClass.Create()` 创建，结构体偏移运行时从导出函数机器码自动识别。已核对 `sys19x64`–`sys25x64` 共 7 个版本 **44/44 符号全部存在**；v0.6.x 中写死的 `sys24x64` 地址在 T20/CAD2020 上 **35/35 全部错位**（会直接崩溃 `acad.exe`），现已彻底消除。
- **直造原生墙 `TDbWall`**：`bg_walls()` 不再依赖 `unit_wall.dwg` 原型（`SetBaseCurve` + `SetStruWidth` + `TWallData::SetHeight`），失败时自动回退原型克隆。
- **门窗真开洞 `bind_openings()`**：支持斜墙（夹点求真实轴线）、多层总装 Z 标高过滤、幂等去重、双向成功校验。
- **门窗子类型**：`door_double` / `door_sliding` / `door_garage` / `bay_window` 等语义类型自动映射到 `TDbOpening::SetKind` + `SetSubKind`。
- **`T20NativeCompiler` 全链路接入**：门窗自动绑墙、方/圆柱原生截面、二层及以上自动生成带楼梯洞的原生 `TDbSlab`。
- `/health` 新增 `native_resolver` 字段（已解析符号数 / 偏移量 / 模块路径），Python 端 `client.native_status()`。

---

## 为什么 v0.6.0 以天正 T20 为基准？

天正自定义对象格式**严格向上兼容、不向下兼容**（实测 `tch_kernal.arx`：T30 写入 `T30V1`，T20 最高识别至 `T20V9`）：
- **在 T20 基准下生成的原生构件（`TDbWall` / `TDbOpening` / `TDbColumn` / `TDbStair`）+ `AC1027` 格式**：在 **天正 T20 + AutoCAD 2020** 与 **天正 T30 + AutoCAD 2024** 中均可 **100% 原生打开**、双击/特性栏参数可编辑、自带真实三维高度，彻底告别 T30→T20 代理框降级！
- **单源驱动消除细节漂移**：v0.6.0 引入 `engine/building_ir.py`，所有楼层平面、三维、立面、剖面均由同一份经过数学拓扑校验的 `BuildingIR` 编译生成，出图前自动校验墙体闭合、内墙端点贴合、洞口归属、柱位去重、跨层楼梯井上下贯通，并生成 **30 秒中文前置工程核对单**。

---

## 核心特性（v0.6.0）

1. **统一单一事实源与前置拓扑校验（`engine/building_ir.py`）**
   - 自动校验：闭合外墙圈非退化、内墙端点 15mm 内贴合主墙（消灭悬空未闭合墙段）、门窗洞口归属墙体且标高合法、柱位自动去重、相邻楼层标高零缝隙、以及 **1F→2F→3F 楼梯井 XY 重叠率与上下跑方向贯通校验**。
   - 自动计算 `floor.slab_with_stair_cutouts()`，在楼板建模时自动扣减梯井洞口，从根源避免“上层楼板封死楼梯”或“二/三层楼梯错位”。
   - 一键输出 `ir.render_preflight_checklist()`，30 秒人工核对门窗开启方向与楼梯上下跑后再出图。
2. **天正 T20 原生编译器 + 无头通用 `AC1027` 双后端（`engine/t20_compiler.py` & `engine/arch_engine.py`）**
   - **主路径 `T20NativeCompiler`**：通过 `pytianzheng` 离屏 Side-DB（`<50ms/层`，零干扰主界面）批量克隆原生 T20 墙体与 `TZAIGENPROTO` 提取的门窗/柱/楼梯原型，默认保存 **`AC1027`** 格式并输出 `楼层表_manifest.json`（可直接导入 T20 **工程管理 → 楼层表** 一键生成原生三维、立面、剖面）。
   - **通用兜底 `UniversalFallbackCompiler`**：无需打开天正 GUI，使用 `shapely` 全闭合布尔墙体 + `accoreconsole.exe` 无头引擎生成每层自带真实 3D ACIS `Solid3d`（含 **`ArchModel3D.door_3d()` 全高三维门框/门扇/把手**、**`ArchModel3D.window_3d()` 四边窗框/中挺/上亮/玻璃**、**`ArchModel3D.railing_3d()` 三维挑空/阳台玻璃栏杆** 及 **`ArchModel3D.curved_stair_3d()` 三维直/弧形上下跑楼梯与扶手**）的通用 `AC1027` DWG 与国标 A3 矢量 PDF 图集。
3. **双架构天正 / AutoCAD 原生进程内 C# MCP 插件 v0.6.0（`plugin/`）**
   - **双 ABI Autoloader（`PackageContents.xml`）**：同时原生适配 **`Win64_R23`（AutoCAD 2019–2020 / 天正 T20 主基准）** 与 **`Win64_R24`（AutoCAD 2021–2024 / 天正 T20 V8–V10 & T30）**。
   - **零弹窗原生原型克隆器**：新增 `TZAIGENPROTO` 命令与 `extract_prototypes` / `bg_clone_objects` MCP 工具，一次提取 `unit_wall / opening / column / stair / balcony / slab / roof.dwg`，离屏毫秒级生成真实天正构件并反射写入 COM 属性。
   - **自动识别版本 & T20 模板优先**：`/health` 返回当前识别版本（`T20` / `T30`），后台工作进程自动继承当前 `CPROFILE`（不再硬编码 `TArch30V1`），所有保存接口默认 `AC1027`。
4. **国标 GB/T 50001 A3 黑白矢量施工图集 PDF 一键出图**
   - 原生调用 `DWG To PDF.pc3` + `monochrome.ctb` + `ISO full bleed A3 (420×297mm)`，自动统一仿宋（`simfang.ttf`）防乱码字体与建筑规范线宽分级，套绘标准 **加粗内图框 + 左侧竖向会签栏 + 右下角标题栏** 并合并多页图集 PDF。
5. **即装即用 Agent Skill（`skills/tianzheng-cad-workflow/`）**
   - 标准 `SKILL.md` + 参考文档（T20/T30 兼容矩阵、原型克隆、COM 属性速查、GB/T A3 蓝图打印规范），可直接复用到 Antigravity、Claude Code、Codex、Cursor 等 AI Coding Agent。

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
│   └── WORKFLOW.md                        # v0.6.0 天正 T20 基准端到端制图与质检工作流
├── skills/
│   └── tianzheng-cad-workflow/
│       ├── SKILL.md                       # 可复用 Agent Skill 主文件 (T20-First)
│       └── references/
│           ├── tianzheng-commands.md      # T20/T30 SDK 矩阵、TZAIGENPROTO 原型克隆与 COM 属性
│           └── gbt-a3-plotting.md         # GB/T 50001 A3 图框坐标、线宽与打印脚本规范
├── engine/
│   ├── building_ir.py                     # 单一事实源 BuildingIR + 拓扑校验 + 30 秒中文核对单
│   ├── t20_compiler.py                    # T20NativeCompiler (主) + UniversalFallbackCompiler (兜底)
│   └── arch_engine.py                     # Shapely 全闭合布尔墙体 + 3D ACIS + A3 PDF 引擎
├── pytianzheng/
│   └── __init__.py                        # 天正原生 MCP 插件 Python 客户端 (v0.9.0, 9 大构件零原型 API)
├── plugin/
│   ├── build.ps1                          # 双架构编译器 (-Target Auto|R23|R24|All)
│   ├── install_bundle.ps1                 # 一键部署双 ABI Autoloader Bundle
│   ├── PackageContents.xml                # Autodesk 官方双系列清单 (R23 + R24)
│   ├── assets/unit_wall.dwg               # 可选兼容回退原型墙（v0.9.0 主路径已 100% 零原型）
│   └── TianzhengNativePlugin/             # C# 原生插件 v0.9.0 全量源码（0 硬编码 RVA）
└── examples/
    ├── v090_zero_proto_test/              # v0.9.0 9 大天正原生对象零原型 + 自动 T8 往返实测样图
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

### 2. 编译并安装双架构天正 T20 / T30 原生 MCP 插件（推荐）
自动探测本机已安装的 AutoCAD 2019–2020 (`R23`) 与/或 AutoCAD 2021–2024 (`R24`) 并一键部署至 `%APPDATA%\Autodesk\ApplicationPlugins\TianzhengNativeAI.bundle`：
```powershell
powershell -ExecutionPolicy Bypass -File plugin\install_bundle.ps1 -Target All
```
如需在 T20 机器上指定 AutoCAD 2020 SDK 路径：
```powershell
powershell -ExecutionPolicy Bypass -File plugin\install_bundle.ps1 -Target R23 -AcadDir "C:\Program Files\Autodesk\AutoCAD 2020"
```
重启天正 T20（或 T30 / AutoCAD）后自动加载，命令行支持：
- `TZAISTATUS` / `TZAISTART` / `TZAISTOP`：查看识别版本（`T20`/`T30`）与启停 MCP 服务
- `TZAIGENPROTO`：**（首次在 T20 中运行一次）** 从当前图纸一键提取原生 T20 构件原型库（`unit_wall / opening / column / stair / balcony / slab / roof.dwg`），供离屏零弹窗批量克隆
- `TZAIBGSTART` / `TZAIBGSTOP` / `TZAIBGMODE`：启停隐藏后台天正进程（自动继承当前 T20/T30 配置）
- `TZAIPLOT`：一键套绘国标 GB/T A3 图框并打印黑白矢量 PDF

### 3. 使用统一 `BuildingIR` 生成天正 T20 原生图集（或无头通用兜底）
```python
from engine import sample_t20_villa_ir, T20NativeCompiler, UniversalFallbackCompiler
import pytianzheng as tz

ir = sample_t20_villa_ir()
assert ir.validate().ok
print(ir.render_preflight_checklist())  # 先核对门窗朝向与 1F-3F 楼梯方向

# 主路径：编译为天正 T20 原生 AC1027 DWG（100% 向上兼容 T30）+ 楼层表清单
T20NativeCompiler(tz.connect_t20(), strategy="side_db").compile_project(ir, "out_t20", plot_pdf=True)

# 无头兜底：无需打开天正 GUI，直接产出 2D+3D ACIS 通用 AC1027 DWG + A3 图集 PDF
UniversalFallbackCompiler().compile_project(ir, "out_universal", build_pdf=True)
```

### 4. 安装 Agent Skill 到本地 AI 工具
```powershell
Copy-Item -Recurse -Force skills\tianzheng-cad-workflow "$env:USERPROFILE\.agents\skills\tianzheng-cad-workflow"
```

---

## License
[MIT](LICENSE)
