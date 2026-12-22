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
- **Git 仓库**：已初始化（根目录已配置 `.gitignore`）

## 现有关键文件与目录

| 路径 | 用途 |
| :--- | :--- |
| `AGENTS.md` | 通用协作规范与 Unity 防踩坑约束（Antigravity 与 `dsh` 共同读取） |
| `GEMINI.md` | Antigravity 角色与派发/接管策略 |
| `MODULES.md` | 本文件：项目现状、模块索引与高频约定 |
| `.gitignore` | Unity 标准 Git 忽略配置 |
| `Assets/Docs/方案.txt` | 部件化 Buff 系统可执行规格 v3.0（140 件：触发器/效果/修饰器/整体池/元素链/套装/双生共鸣/两两协同） |
| `Assets/Code/` | 游戏业务脚本根目录（4 个 `.asmdef`：`Core` / `Runtime` / `Editor` / `Tests.EditMode`） |
| `Assets/StreamingAssets/Config/` | JSON 静态配置目录（`characters.json` / `items.json` / `floors.json`） |
| `Assets/Scenes/` | Unity 场景目录 |

## 业务模块清单

> 架构分层：**数据层（JSON） → 纯 C# 核心逻辑层（`AiRougue.Core`） → 轻量资源映射层（`Runtime/Assets`） → Unity 表现/交互层（`AiRougue.Runtime`）**。

| 模块 | 路径 | 职责 | 关键入口 / 对外接口 | 依赖 | 测试 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| 配置数据 | `Assets/StreamingAssets/Config/` | 静态数值与规则 JSON（3 职业、P2 MVP 76 条 Buff/部件配置、1–6 层配置） | `characters.json`, `items.json`, `floors.json` | 无 | `ConfigLoaderTests` |
| 核心数据层 | `Assets/Code/Core/Data/` (`AiRougue.Core`) | 零 Unity 依赖纯 C#：递归下降 `SimpleJson`、`JsonReader`、`RarityUtil`、DTO、只读库与加载校验 | `SimpleJson.Parse()`, `ConfigLoader.LoadFromDirectory()`, `GameConfigDatabase` | 无 | `ConfigLoaderTests` |
| 核心战斗契约 | `Assets/Code/Core/Combat/` (`AiRougue.Core`) | 零 Unity 依赖事件/指令协议：10 种 `GameEventKind`、`CombatCommand`、`ICombatEventSink`、`Vec3` | `GameEvent`, `CombatCommand`, `ICombatEventSink` | 无 | `CombatP1Tests` |
| 属性与继承层 | `Assets/Code/Core/Stats/` (`AiRougue.Core`) | 方案 §1.4–1.5 属性公式（加/乘区、全硬上限、召唤物 14 项继承、`cost_exempt`、`stat_convert`） | `StatSheet`, `StatType` | `Core/Data` | `BuffCoreP2Tests` |
| 部件化 Buff 引擎 | `Assets/Code/Core/Buff/` (`AiRougue.Core`) | 方案 v3.0 核心引擎：28 元素反应+15 顺序终态、隐式 `T_hit_0`/自动迁移/拖拽改绑、9 分池+前置解锁+商店高阶重铸、13 效果注册表、事件上下文/链深/ICD/回响/预兆保底 | `BuffEngine`, `PartAssembly`, `ElementChainEngine`, `PoolDrawer`, `EffectHandlerRegistry` | `Core/Data`, `Combat`, `Stats` | `BuffCoreP2Tests` |
| 地牢拓扑生成 | `Assets/Code/Core/Dungeon/` (`AiRougue.Core`) | 元气骑士式纯 C# 网格房间生成（无 2×2 粘连、Start→Boss 距离、支路商店/Buff 房、小地图迷雾揭露） | `DungeonGenerator`, `FloorMap`, `RoomNode` | `Core/Data` | `DungeonAndRunP3Tests` |
| 单局与商店重铸 | `Assets/Code/Core/Run/` (`AiRougue.Core`) | 5–6 层单局状态机、金币与商店货架、`ShopReforgeService`（金币+2件原料→高一阶稀有度三选一） | `RunSession`, `ShopReforgeService`, `ShopInventory` | `Core/Buff`, `Dungeon`, `Stats` | `DungeonAndRunP3Tests` |
| 资源映射层 | `Assets/Code/Runtime/Assets/` (`AiRougue.Runtime`) | ID → Sprite/Prefab/Audio 轻量 `ScriptableObject` 映射表，缺失自动回退确定性 2D 占位图 | `AssetCatalog`, `PlaceholderVisualFactory` | `Core` | `AssetCatalogTests` |
| 2.5D 相机与表现 | `Assets/Code/Runtime/Camera/`, `Combat/Visual/` | 固定倾角俯视角平滑跟随相机（含前探/震屏）与 2D 纸片人 Billboard（翻转/闪白/脚底阴影） | `TopDownCameraFollow`, `SpriteBillboard` | 无 | 编辑器手测 |
| 战斗桥接与实体 | `Assets/Code/Runtime/Combat/Bridge/`, `Player/`, `Projectile/`, `Enemy/` | 重入安全 `CombatBridge`（实现 `ICombatWorldQuery`）、对象池投射物、3 职业注册表普攻、玩家控制、占位近/远程敌人与层 `BossController` | `CombatBridge`, `PlayerController`, `AttackBehaviorRegistry`, `ProjectilePool`, `EnemyController`, `BossController` | `Core`, `Assets` | `CombatP1Tests` |
| 地牢、UI 与总控 | `Assets/Code/Runtime/Dungeon/`, `App/`, `UI/` | 元气骑士式 3D 楼层建造与锁门房间控制、单局总控 `DungeonRunManager`、全流程 UI（选角/HUD/Boss血条/小地图/三选一/商店重铸/Tab 组合改绑/结算） | `FloorRuntimeBuilder`, `DungeonRoomController`, `DungeonRunManager`, `RunHudController` | `Core`, `Combat` | 编辑器手测 |
| 编辑器工具 | `Assets/Code/Editor/` (`AiRougue.Editor`) | 一键生成场景菜单：`Create P1 Greybox Combat Scene` & `Create P3 Full Run Scene` | `P1GreyboxSceneCreator`, `P3FullRunSceneCreator` | `Core`, `Runtime` | 编辑器手测 |

## 高频约定与注意点

- **严格分层与可拓展性**：逻辑、数据、表现三者解耦；新增角色/Buff/效果/怪物/房间优先通过 **JSON 数据 + 接口注册表（Registry/Handler）** 扩展，禁止在核心循环里写巨型 `switch` 硬编码。
- **2.5D 视觉与物理方案**：**3D 地形 + 2D 纸片人**。逻辑与碰撞统一在 3D **XZ 平面（Y 轴朝上）**，视觉节点独立挂在子物体 `SpriteBillboard`（2D Sprite 朝向俯视角相机 + 脚底投影），方便随时替换美术资源。
- **商店重铸（合成）规则**：消耗 **金币 + 2 个不需要的 Buff/部件** → 按 `min(最高稀有度, max(A, B) + 1)` 触发 1 次更高稀有度等级的三选一（所有 Buff 在 JSON 中维护 `rarity` 字段）。
- **JSON + 轻量资源映射**：数值与机制统一存 `Assets/StreamingAssets/Config/*.json`（纯 C# 单测可直接读盘）；Sprite/Prefab/特效/音效仅通过字符串 ID 在 `AssetCatalog` 中映射，核心逻辑不持有任何 Unity 资源引用。
- **API 兼容约束**：严格基于 Unity 2021.3 Built-in 管线与旧版 Input Manager，未显式装包前禁止引用 URP、`UnityEngine.InputSystem` 或 Unity 6 API。
- **元数据保护**：新建 `.cs` 不手写 `.meta`；不擅自重命名或移动已被 Scene / Prefab 引用的脚本。

## 最近变更（最多保留最近 5 条）

- `2026-12-22`：完成 P3：纯 C# 元气骑士式地牢生成器、商店高一阶重铸与 `RunSession`、Runtime 楼层建造/Boss/总控器、完整局内 UI（选角/小地图/商店重铸/Tab 组合改绑）、一键 P3 场景工具及 14 个 `DungeonAndRunP3Tests` 用例。
- `2026-12-22`：完成 P2：纯 C# `Core/Stats` 与 `Core/Buff`（元素链/状态池、部件拼装/迁移/改绑、9 分池/前置解锁/商店重铸、`BuffEngine` + 13 效果注册表）、扩充 `items.json` 至 76 条、接入 `CombatBridge`/`PlayerController`/按 `B` 实时三选一 HUD 及 30 个 `BuffCoreP2Tests` 用例。
- `2026-12-22`：完成 P1：纯 C# 战斗事件/指令契约、2.5D 相机与 2D 纸片人 Billboard、重入安全 `CombatBridge`、对象池投射物、3 职业注册表普攻、占位敌人、单房锁门清怪循环、一键灰盒场景生成工具及 `CombatP1Tests`。
- `2026-12-22`：完成 P0：搭建 4 个 `.asmdef`、纯 C# `Core/Data`（含 `SimpleJson` 与 `ConfigLoader`）、初始 3 份 JSON 配置、`AssetCatalog` 占位资源映射层及 EditMode 单元测试。
- `2026-12-22`：定稿四层解耦架构（JSON 数据 / 纯 C# `Core` / 轻量 `AssetCatalog` / 3D地形+2D纸片人 `Runtime`）及商店高一阶重铸规则。
- `2026-12-22`：将 `AGENTS.md` / `GEMINI.md` / `MODULES.md` 移至项目根目录，补齐 Unity 2021.3 环境信息、`.gitignore` 与 Unity 协作防踩坑规则。
