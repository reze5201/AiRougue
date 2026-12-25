# MODULES.md — 项目模块索引（V4 大平原生存 + 五类栏位造句构筑版）

> 用途：让 Antigravity 快速定位相关文件与引擎约定，只记当前现状，保持精简。

## 项目概览

- **项目类型**：俯视角 2.5D 肉鸽（3D 大平原地形 + 2D 纸片人角色与怪物）
- **核心玩法**：50 分钟三天昼夜（及 15 分钟 3 区 MVP）大平原六生态区生存 + BFS 连通毒圈缩圈 + 五类栏位造句构筑（触发扳机 / 触发效果 / 局部独立乘区 / 限制与代价 / 结构化 `RulePatch` 自定义法则）+ 强绑定词组与清洗液解绑 + 5 项硬上限安全阀
- **引擎 / 语言**：Unity `2021.3.45f1c1`（Built-in 3D 渲染管线）/ C#
- **已装关键包**：`com.unity.ugui`、`com.unity.textmeshpro` (3.0.6)、`com.unity.test-framework` (1.1.33)（未装 URP/HDRP、未装新版 InputSystem，使用旧版 `UnityEngine.Input`）
- **Git 仓库**：已初始化（根目录已配置 `.gitignore`）

## 现有关键文件与目录

| 路径 | 用途 |
| :--- | :--- |
| `AGENTS.md` | 通用协作规范与 Unity 防踩坑约束 |
| `GEMINI.md` | Antigravity 架构师与工程执行规范 |
| `MODULES.md` | 本文件：项目现状、模块索引与高频约定 |
| `Assets/Art/` | 第一批正式美术包（Art Pack 1）：11 张 512×512 透明 Sprite、2 张无缝石砖纹理、4 个 Built-in 自定义 Shader、材质/Prefab 与 `AssetCatalog_Main.asset` |
| `Assets/Code/` | 游戏业务脚本根目录（4 个 `.asmdef`：`Core` / `Runtime` / `Editor` / `Tests.EditMode`） |
| `Assets/StreamingAssets/Config/V4/` | V4 静态 JSON 配置（12 载体 `carriers.json`、44 单字 `affixes_v4.json`、20 绑定词组 `bound_phrases.json`、16 法则 `laws.json`、6 生态区 `regions.json`） |
| `Assets/Scenes/` | V4 场景目录（`V4_PlainsMvp.unity` / `V4_PlainsFull50Min.unity`） |

## 业务模块清单

> 架构分层：**JSON 数据（`StreamingAssets/Config/V4`） → 纯 C# 核心层（`AiRougue.Core`，零 Unity 依赖） → 轻量资源映射层（`Runtime/Assets`） → Unity 表现/交互层（`AiRougue.Runtime`）**。

| 模块 | 路径 | 职责 | 关键入口 / 对外接口 | 依赖 | 测试 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| V4 静态配置 | `Assets/StreamingAssets/Config/V4/` | 12 载体（6 武器+6 核心）、44 单字词条、20 强绑定词组、16 结构化 `RulePatch` 法则、6 生态区邻接图 | `carriers.json`, `affixes_v4.json`, `bound_phrases.json`, `laws.json`, `regions.json` | 无 | `V4SentenceEngineTests`, `V4M5FullValidationTests` |
| 通用纯 C# 基础 | `Assets/Code/Core/Data/`, `Core/Combat/` | 零引擎依赖递归下降 JSON 解析器与轻量三维向量 | `SimpleJson`, `JsonReader`, `Vec3` | 无 | `V4SentenceEngineTests` |
| V4 数据与 6 元素 | `Assets/Code/Core/V4/Data/` (`AiRougue.Core`) | 6 元素循环克制（`火→毒→土→雷→冰→风→火`：`×1.60 / ×1.35 / ×1.00 / ×0.80`）、5 表 JSON 跨表校验加载 | `V4ElementUtil`, `V4ConfigLoader`, `V4ConfigDatabase` | `Core/Data` | `V4SentenceEngineTests` |
| V4 造句引擎与安全阀 | `Assets/Code/Core/V4/Engine/` (`AiRougue.Core`) | 五类栏位造句编译（局部乘区公式+法则优先级覆写+负载校验）、12 格背包/绑定词组/清洗液解绑、5 项硬上限安全阀、局内等级与全链路溯源 | `V4SentenceEngine`, `V4CarrierCompiler`, `V4SafetyGuard`, `V4Inventory`, `V4LevelingSystem` | `Core/V4/Data`, `Core/Combat` | `V4SentenceEngineTests`, `V4M5FullValidationTests` |
| V4 大平原与自动存档 | `Assets/Code/Core/V4/OpenWorld/` (`AiRougue.Core`) | 15 分钟 3 区 / 50 分钟 6 区三天昼夜状态机、Voronoi 分区与 BFS 连通缩圈、生态掉率、1 次不灭信物复活、夜 Boss 自动局内存档序列化 | `V4OpenWorldSession`, `V4PoisonRingPlanner`, `V4DropTableService`, `V4RunSnapshotSerializer` | `Core/V4/Engine` | `V4OpenWorldTests`, `V4M5FullValidationTests` |
| 资源映射与 2.5D 表现 | `Assets/Code/Runtime/Assets/`, `Camera/`, `Combat/Visual/` | `AssetCatalog`（Sprite/Prefab/Audio/Material 映射与占位回退）、严格跟随俯视角相机、2D 纸片人程序化动效+闪白/染色 Shader、Shader 剑气与冲击波 | `AssetCatalog`, `TopDownCameraFollow`, `SpriteBillboard`, `AnimatedShaderVfx` | 无 | `AssetCatalogTests` |
| V4 战斗、流式大平原与拆分 UI | `Assets/Code/Runtime/V4/` (`AiRougue.Runtime`) | 对象池敌人(局部避障+终局破妄重击)/骨偶随从/弹幕(120 FIFO 上限)、区分走动与翻滚的玩家控制器、38m 流式营地大平原、主控与 4 个独立 UI（HUD/造句工坊清洗与读档/战略大地图/商店法则弹窗） | `V4PlainsRunManager`, `V4PlayerController`, `V4CombatPoolManager`, `V4PlainsWorldBuilder`, `V4WorkshopUiController`, `V4WorldMapUiController` | `Core/V4`, `Assets`, `Camera`, `Combat/Visual` | 编辑器手测 |
| 编辑器一键工具 | `Assets/Code/Editor/` (`AiRougue.Editor`) | 美术导入绑定与 V4 场景一键生成：`Setup Art Pack 1 (Import & Bind)`、`Create V4 Plains MVP Scene`、`Create V4 Full 50-Min Scene` | `ArtPack1Importer`, `V4PlainsMvpSceneCreator` | `Core/V4`, `Runtime` | 编辑器手测 |

## 高频约定与注意点

- **严格分层与纯 C# 测试**：`Assets/Code/Core/` 禁止引用 `UnityEngine` / `UnityEditor`，所有规则改写、安全阀、缩圈连通性与存档序列化均通过 EditMode 纯 C# 单元测试保障。
- **V4 全局不可覆盖硬上限**：单载体 `ICD ≥ 0.05s`（`20次/s`）、全角色 `40次/s`、`MaxChainDepth = 4`、`ActorDeathDedup` 死亡去重、随从 `12/24` 上限与溢出灵魂震荡、无敌不叠加 + `0.20s` 强制空窗期、翻滚位移绝不反馈 `T_MOVE`（下限 `1.8m`）、同屏我方弹幕 `120` FIFO 上限。
- **API 兼容约束**：严格基于 Unity 2021.3 Built-in 管线与旧版 Input Manager，禁止引用 URP、`UnityEngine.InputSystem` 或 Unity 6 API；新建 `.cs` 不手写 `.meta`。

## 最近变更（最多保留最近 5 条）

- `2026-12-25`：补齐 V4 设计文档全部收口项：开局选模式/选武器/读档面板、工坊单字/法则卸下与 `L_CHAIN_LINK` 链接切换及局部公式实时预览、商店 12 载体图纸换装、法则祭坛 4 守卫高危试炼、迷雾沼泽减速泥潭与焦土火山间歇地火、夜 Boss 超时狂暴、`OnDodge`/`OnElementReaction`/`L_ALLY_HURT` 随从受击全事件接通与单帧随从延后队列，并增补 EditMode 单测。
- `2026-12-25`：完成 V4 **M5 + 旧 P1–P5 代码彻底清理**：扩充内容池至 12 载体（6 武器+6 核心）/ 44 单字 / 20 绑定词组 / 16 法则 / 6 生态区；新增每晚夜 Boss 局内自动存档 `V4RunSnapshotSerializer`；清理 76 个废弃旧 P1–P5 路径，代码库收敛为 38 个极简 V4 脚本。
- `2026-12-25`：完成 V4 **M2 + M3 + M4**：大平原昼夜/BFS 连通毒圈/掉率引擎（`Core/V4/OpenWorld/`）与 `V4OpenWorldTests`；Runtime 对象池战斗、38m 流式营地大平原、4 个独立拆分 UI 及一键场景工具。
- `2026-12-25`：完成 V4 **M0 + M1**：5 份 V4 JSON 配置与纯 C# `Core/V4/`（6 元素循环克制、五类栏位造句编译、12 格背包/绑定词组/清洗液、5 项硬上限安全阀、局内等级）及 `V4SentenceEngineTests`（含核裂变召唤与近似永久无敌 1000 帧压测）。
- `2026-12-23`：完成 Art Pack 1 正式美术实装与 2.5D 动效/Shader 升级（11 张透明 Sprite、2 张石砖纹理、4 个 Built-in Shader、`SpriteBillboard` 程序化动效与 `ArtPack1Importer`）。
