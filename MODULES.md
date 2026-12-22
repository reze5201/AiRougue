# MODULES.md — 项目模块索引

> 用途：让 Antigravity 和 `dsh` 在开始任务前快速定位相关文件与引擎约定，节省全局扫描开销。
> 维护规则：**只记当前现状**，保持精简；由 Antigravity 在任务验收后统一更新，不堆流水账。

## 项目概览

- **项目类型**：俯视角 2.5D 肉鸽（Unity 3D 项目）
- **引擎 / 语言**：Unity `2021.3.45f1c1`（Built-in 3D 渲染管线）/ C#
- **已装关键包**：`com.unity.ugui`、`com.unity.textmeshpro` (3.0.6)、`com.unity.test-framework` (1.1.33)（当前**未安装** URP/HDRP、**未安装**新版 `com.unity.inputsystem`，使用旧版 `UnityEngine.Input`）
- **构建 / 验证命令**：
  - 已有 `.csproj` 语法检查：`dotnet build AiRougue.sln`（注意：新增 `.cs` 后需先切回 Unity 编辑器刷新项目文件）
  - 运行与测试：在 Unity 编辑器内执行 Play / Test Runner（EditMode & PlayMode）
- **Git 仓库**：尚未初始化（根目录已配好 `.gitignore`，开工前建议执行 `git init` 便于审 diff 与回滚）

## 现有关键文件与目录

| 路径 | 用途 |
| :--- | :--- |
| `AGENTS.md` | 通用协作规范与 Unity 防踩坑约束（Antigravity 与 `dsh` 共同读取） |
| `GEMINI.md` | Antigravity 角色与派发/接管策略 |
| `MODULES.md` | 本文件：项目现状、模块索引与高频约定 |
| `.gitignore` | Unity 标准 Git 忽略配置 |
| `Assets/Docs/方案.txt` | 部件化 Buff 系统可执行规格 v3.0（140 件：触发器/效果/修饰器/整体池/元素链/套装/双生共鸣/两两协同） |
| `Assets/Code/` | 游戏业务脚本根目录（目前为空） |
| `Assets/Scenes/` | Unity 场景目录 |

## 业务模块清单

> 架构分层：**数据层（JSON） → 纯 C# 核心逻辑层（`AiRougue.Core`） → 轻量资源映射层（`Runtime/Assets`） → Unity 表现/交互层（`AiRougue.Runtime`）**。
> 暂无已实现代码模块，以下为已定稿的目标目录与职责规划（随各阶段落地逐步更新）：

| 模块 | 路径 | 职责 | 关键入口 / 对外接口 | 依赖 | 测试 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| 配置数据 | `Assets/StreamingAssets/Config/` | 全量静态数值与规则 JSON（140 Buff含稀有度、3职业、怪物、层数、商店、局外成长） | `*.json` | 无 | `Tests/EditMode` 校验加载 |
| 核心逻辑层 | `Assets/Code/Core/` (`AiRougue.Core`) | 零 Unity 依赖纯 C#：属性公式、Buff引擎（事件/ICD/拼装/分池/元素链/协同/预兆）、商店重铸、元气骑士拓扑生成、局内/局外状态 | `BuffEngine`, `ShopReforgeService`, `DungeonGenerator`, `RunSession` | 无 | `Assets/Code/Tests/EditMode/` |
| 资源映射层 | `Assets/Code/Runtime/Assets/` | ID → Sprite/Prefab/VFX/Audio 轻量映射表（缺省自动回退灰盒占位） | `AssetCatalog` | `Core` | 编辑器校验 |
| 战斗与地牢表现 | `Assets/Code/Runtime/Combat/`, `Dungeon/`, `Camera/` | 3D XZ 地形与物理、2D 纸片人 Billboard 表现、CombatBridge（事件进/指令出）、房间拼接与锁门刷怪 | `CombatBridge`, `RoomController`, `SpriteBillboard` | `Core`, `Assets` | PlayMode / 编辑器手测 |
| UI 与流程 | `Assets/Code/Runtime/App/`, `UI/` | 启动引导、存档 IO、选角、局外养成、HUD、三选一、组合拖拽改绑、商店与重铸、小地图 | `GameBootstrap`, `UIManager` | `Core`, `Runtime` | 编辑器手测 |

## 高频约定与注意点

- **严格分层与可拓展性**：逻辑、数据、表现三者解耦；新增角色/Buff/效果/怪物/房间优先通过 **JSON 数据 + 接口注册表（Registry/Handler）** 扩展，禁止在核心循环里写巨型 `switch` 硬编码。
- **2.5D 视觉与物理方案**：**3D 地形 + 2D 纸片人**。逻辑与碰撞统一在 3D **XZ 平面（Y 轴朝上）**，视觉节点独立挂在子物体 `SpriteBillboard`（2D Sprite 朝向俯视角相机 + 脚底投影），方便随时替换美术资源。
- **商店重铸（合成）规则**：消耗 **金币 + 2 个不需要的 Buff/部件** → 按 `min(最高稀有度, max(A, B) + 1)` 触发 1 次更高稀有度等级的三选一（所有 Buff 在 JSON 中维护 `rarity` 字段）。
- **JSON + 轻量资源映射**：数值与机制统一存 `Assets/StreamingAssets/Config/*.json`（纯 C# 单测可直接读盘）；Sprite/Prefab/特效/音效仅通过字符串 ID 在 `AssetCatalog` 中映射，核心逻辑不持有任何 Unity 资源引用。
- **API 兼容约束**：严格基于 Unity 2021.3 Built-in 管线与旧版 Input Manager，未显式装包前禁止引用 URP、`UnityEngine.InputSystem` 或 Unity 6 API。
- **元数据保护**：新建 `.cs` 不手写 `.meta`；不擅自重命名或移动已被 Scene / Prefab 引用的脚本。

## 最近变更（最多保留最近 5 条）

- `2026-12-22`：定稿四层解耦架构（JSON 数据 / 纯 C# `Core` / 轻量 `AssetCatalog` / 3D地形+2D纸片人 `Runtime`）及商店高一阶重铸规则。
- `2026-12-22`：将 `AGENTS.md` / `GEMINI.md` / `MODULES.md` 移至项目根目录，补齐 Unity 2021.3 环境信息、`.gitignore` 与 Unity 协作防踩坑规则。
