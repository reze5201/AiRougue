# MODULES.md — 项目模块索引（V4 大平原生存 + 五类栏位造句构筑版）

> 用途：让 Antigravity 快速定位相关文件与引擎约定，只记当前现状，保持精简。

## 项目概览

- **项目类型**：俯视角 2.5D 肉鸽（3D 大平原地形 + 2D 纸片人角色与怪物）
- **核心玩法**：《未竟之页》50 分钟三天昼夜（及 15 分钟 3 区 MVP）大平原六生态区生存 + BFS 连通毒圈缩圈 + 五类栏位造句构筑（58 单字 / 28 绑定词组 / 21 结构化 `RulePatch` 法则）+ 开局 6 职业与 4 锁定专属武器（12 种器铭普攻形态改写）+ 10 文房秘宝 / 10 升级赐福 / 16 奇句称号 + 三稿六古字与勇者洛恩终页试炼 + 程序化 P5R/P3R 双魂动效 UGUI
- **引擎 / 语言**：Tuanjie / Unity `2022.3.62t20`（兼容 Unity `2021.3` Built-in 3D 渲染管线）/ C#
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
| `Assets/StreamingAssets/Config/V4/` | V4 静态 JSON 配置（12 载体 `carriers.json`、58 单字 `affixes_v4.json`、28 绑定词组 `bound_phrases.json`、21 法则 `laws.json`、6 生态区 `regions.json`） |
| `Assets/Scenes/` | V4 场景目录（`V4_PlainsMvp.unity` / `V4_PlainsFull50Min.unity`） |

## 业务模块清单

> 架构分层：**JSON 数据（`StreamingAssets/Config/V4`） → 纯 C# 核心层（`AiRougue.Core`，零 Unity 依赖） → 轻量资源映射层（`Runtime/Assets`） → Unity 表现/交互层（`AiRougue.Runtime`）**。

| 模块 | 路径 | 职责 | 关键入口 / 对外接口 | 依赖 | 测试 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| V4 静态配置 | `Assets/StreamingAssets/Config/V4/` | 12 载体（6 武器+6 核心）、58 单字词条（含平衡后 `T_MOVE` 与 14 新词条）、28 强绑定词组、21 结构化 `RulePatch` 法则、6 生态区邻接图 | `carriers.json`, `affixes_v4.json`, `bound_phrases.json`, `laws.json`, `regions.json` | 无 | `V4SentenceEngineTests`, `V4M5FullValidationTests`, `V4ExpansionAndStoryTests` |
| 通用纯 C# 基础 | `Assets/Code/Core/Data/`, `Core/Combat/` | 零引擎依赖递归下降 JSON 解析器与轻量三维向量 | `SimpleJson`, `JsonReader`, `Vec3` | 无 | `V4SentenceEngineTests` |
| V4 数据与 6 元素 | `Assets/Code/Core/V4/Data/` (`AiRougue.Core`) | 6 元素循环克制（`火→毒→土→雷→冰→风→火`：`×1.60 / ×1.35 / ×1.00 / ×0.80`）、5 表 JSON 跨表校验加载 | `V4ElementUtil`, `V4ConfigLoader`, `V4ConfigDatabase` | `Core/Data` | `V4SentenceEngineTests` |
| V4 造句引擎与安全阀 | `Assets/Code/Core/V4/Engine/` (`AiRougue.Core`) | 五类栏位造句编译（局部乘区公式+法则优先级覆写+负载校验）、12 格背包/绑定词组/清洗液解绑、5 项硬上限安全阀、局内等级与全链路溯源 | `V4SentenceEngine`, `V4CarrierCompiler`, `V4SafetyGuard`, `V4Inventory`, `V4LevelingSystem` | `Core/V4/Data`, `Core/Combat` | `V4SentenceEngineTests`, `V4M5FullValidationTests` |
| V4 大平原与自动存档 | `Assets/Code/Core/V4/OpenWorld/` (`AiRougue.Core`) | 15 分钟 3 区 / 50 分钟 6 区三天昼夜状态机、Voronoi 分区与 BFS 连通缩圈、生态掉率、1 次不灭信物复活、夜 Boss 自动局内存档序列化 | `V4OpenWorldSession`, `V4PoisonRingPlanner`, `V4DropTableService`, `V4RunSnapshotSerializer` | `Core/V4/Engine` | `V4OpenWorldTests`, `V4M5FullValidationTests` |
| 资源映射与 2.5D 表现 | `Assets/Code/Runtime/Assets/`, `Camera/`, `Combat/Visual/` | `AssetCatalog`（Sprite/Prefab/Audio/Material 映射与占位回退）、严格跟随俯视角相机、14 骨骼流畅 2D 绑骨动画系统（`RiggedCharacter2D`：待机呼吸眨眼/双腿奔跑/3段连招/360°翻滚/3节物理飘带围巾/实时换武器）、纸片人平滑翻面 `SpriteBillboard` 与 Shader 剑气/冲击波 | `AssetCatalog`, `TopDownCameraFollow`, `RiggedCharacter2D`, `SpriteBillboard`, `AnimatedShaderVfx` | 无 | `AssetCatalogTests` |
| V4 扩充构筑与《未竟之页》剧情 | `Assets/Code/Core/V4/Expansion/`, `Core/V4/Story/` (`AiRougue.Core`) | 6 开局职业、4 锁定武器×3 器铭普攻改写、10 文房秘宝、10 升级赐福、16 奇句称号；三稿跨周目元存档、6 枚古字与勇者洛恩公平试炼状态机 | `V4ExpansionCatalog`, `V4RunBuildState`, `V4UnfinishedPageMeta`, `V4LornTrialState` | `Core/V4/Engine`, `Core/Data` | `V4ExpansionAndStoryTests` |
| V4 战斗、流式大平原与 P5R/P3R UGUI | `Assets/Code/Runtime/V4/` (`AiRougue.Runtime`) | 对象池敌人(含朱批追记与勇者洛恩试炼)/骨偶随从/弹幕(寻踪/回旋/弹射/锯轮/重力井)、锁定武器 12 器铭普攻、38m 流式大平原、主控与程序化 P5R/P3R 双魂动效 UGUI（`UI/Persona/`：斜切卡片/延迟残影血条/4刀片转场/Cut-In/阿句Navi/连击标尺/工坊器铭/商店/三选一/校勘记） | `V4PlainsRunManager`, `V4PlayerController`, `V4CombatPoolManager`, `PersonaUiRoot`, `PersonaHudLayer`, `PersonaModalsLayer`, `PersonaOverlaysAndTitle` | `Core/V4`, `Assets`, `Camera`, `Combat/Visual`, `UnityEngine.UI` | 编辑器手测 |
| 编辑器一键工具 | `Assets/Code/Editor/` (`AiRougue.Editor`) | 美术导入绑定与 V4 场景一键生成：`Setup Art Pack 1 (Import & Bind)`、`Create V4 Plains MVP Scene`、`Create V4 Full 50-Min Scene` | `ArtPack1Importer`, `V4PlainsMvpSceneCreator` | `Core/V4`, `Runtime` | 编辑器手测 |

## 高频约定与注意点

- **严格分层与纯 C# 测试**：`Assets/Code/Core/` 禁止引用 `UnityEngine` / `UnityEditor`，所有规则改写、安全阀、缩圈连通性与存档序列化均通过 EditMode 纯 C# 单元测试保障。
- **V4 全局不可覆盖硬上限**：单载体 `ICD ≥ 0.05s`（`20次/s`）、全角色 `40次/s`、`MaxChainDepth = 4`、`ActorDeathDedup` 死亡去重、随从 `12/24` 上限与溢出灵魂震荡、无敌不叠加 + `0.20s` 强制空窗期、翻滚位移绝不反馈 `T_MOVE`（平衡后下限 `3.8m`，常态 `9.0m` / `ICD 1.75s` / 威力 `×0.72` 且仅战时累计+停步衰减）、同屏我方弹幕 `120` FIFO 上限。
- **API 兼容约束**：严格基于 Unity 2021.3 Built-in 管线与旧版 Input Manager，禁止引用 URP、`UnityEngine.InputSystem` 或 Unity 6 API；新建 `.cs` 不手写 `.meta`。

## 最近变更（最多保留最近 5 条）

- `2026-12-27`：彻底修复地图区域闪烁（Z-fighting）并实装「外围→中心渐进缩毒」：`V4PlainsWorldBuilder` 将重叠圆柱改为 72 段精确 Voronoi 裁剪多边形地面与严格分层高度（底纸 `-0.28` < 生态地面 `0.00` < 宣纸边 `0.014` < 错层石径 `0.028+` < 特效贴地 `0.052+` < 蚀环渐进环带 `0.088~0.110` 透明队列排序）；`V4PoisonRingPlanner` / `V4OpenWorldSession` / `V4PlainsRunManager` / `V4WorldMapUiController` 接入实时 `ShrinkProgress`（`0→1`），缩圈时蚀环从 Voronoi 外围沿半径平滑向中心收缩并同步扣血与大地图动画，新增渐进缩圈单测并通过团结实机 `36/36` EditMode 验证。
- `2026-12-27`：修复组合技 8 类隐性 Bug（重入命令缓冲池防嵌套吞技、血税/敌伤反馈、`L_CHAIN_LINK` 跨队合成、`T_STAND` 阈值、墨影分身嘲讽自爆、闪电链真弹射、`L_PROJ_NOVA`/`L_VAMP_ALL` 武器继承、词组重复词条校验），并实装 14 骨骼程序化流畅 2D 绑骨动画系统（`RiggedCharacter2D`：呼吸眨眼/奔跑/3段连招/360°翻滚/3节物理围巾/实时换武器）与 `SpriteBillboard` 平滑翻面。
- `2026-12-27`：按《未竟之页》世界观提案 v4.0 升级大地图、人物/敌人/Boss 美术与世界观同步：重构 `V4PlainsWorldBuilder`（中央起笔台+悬垂金墨/入夜朱红圈月、六境纸艺配色与专属地标、邻区石径、纸白+墨黑波边蚀环褪稿、六色元素祭坛、墨雀灯书车、昼夜光影联动、洛恩白页圆擂台）；升级 `V4WorldMapUiController` 为暖宣纸六境图志；生成并绑定阿句/折纸墨偶/冰甲守卫/三夜审官(朱点/折页/删)/缄默王/勇者洛恩透明立绘与纸墨大平原无缝地砖；主角新增悬浮伴随阿句，终局 Boss 同步为终稿三相（烬冠王/千目王/无面王）。
- `2026-12-27`：完成 HTML《未竟之页》全量玩法与 P5R/P3R 动效 UI 移植至 Unity：平衡 `T_MOVE`（`9.0m` / `ICD 1.75s` / `×0.72` / 下限 `3.8m` / 仅战时累计与停步衰减）；扩充至 58 单字 / 28 绑定词组 / 21 法则 / 6 职业 / 4 锁定武器×3 器铭普攻形态改写 / 10 文房秘宝 / 10 升级赐福 / 16 奇句称号；落地三稿元存档、6 枚古字与勇者洛恩试炼；新增程序化 P5R/P3R 双魂动效 UGUI（`UI/Persona/`）与 `V4ExpansionAndStoryTests`。
- `2026-12-25`：补齐 V4 设计文档全部收口项与 M0–M5 核心收尾：清理旧 P1–P5 废弃代码，落地 12 载体/每晚夜 Boss 自动局内存档 `V4RunSnapshotSerializer`、法则祭坛守卫试炼、沼泽减速泥潭与火山地火、夜 Boss 狂暴与全事件接通。
