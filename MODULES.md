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
| V4 战斗、流式大平原与暗曜撞色 UGUI | `Assets/Code/Runtime/V4/` (`AiRougue.Runtime`) | 对象池敌人(含朱批追记与勇者洛恩试炼)/骨偶随从/弹幕(寻踪/回旋/弹射/锯轮/重力井)、锁定武器 12 器铭普攻、38m 流式大平原、主控与 90/10 暗黑撞色动效 UGUI（`UI/Persona/`：`UiTween` 零GC无缩放缓动引擎 + 悬停按压微动效、斜切暗曜面板/延迟残影血条/4刀片转场/Cut-In/阿句Navi/连击标尺/工坊器铭/商店/三选一/校勘记） | `V4PlainsRunManager`, `V4PlayerController`, `V4CombatPoolManager`, `PersonaUiRoot`, `UiTween`, `PersonaHudLayer`, `PersonaModalsLayer`, `PersonaOverlaysAndTitle` | `Core/V4`, `Assets`, `Camera`, `Combat/Visual`, `UnityEngine.UI` | 编辑器手测 |
| 编辑器一键工具 | `Assets/Code/Editor/` (`AiRougue.Editor`) | 美术导入绑定与 V4 场景一键生成：`Setup Art Pack 1 (Import & Bind)`、`Create V4 Plains MVP Scene`、`Create V4 Full 50-Min Scene` | `ArtPack1Importer`, `V4PlainsMvpSceneCreator` | `Core/V4`, `Runtime` | 编辑器手测 |

## 高频约定与注意点

- **严格分层与纯 C# 测试**：`Assets/Code/Core/` 禁止引用 `UnityEngine` / `UnityEditor`，所有规则改写、安全阀、缩圈连通性与存档序列化均通过 EditMode 纯 C# 单元测试保障。
- **V4 全局不可覆盖硬上限**：单载体 `ICD ≥ 0.05s`（`20次/s`）、全角色 `40次/s`、`MaxChainDepth = 4`、`ActorDeathDedup` 死亡去重、随从 `12/24` 上限与溢出灵魂震荡、无敌不叠加 + `0.20s` 强制空窗期、翻滚位移绝不反馈 `T_MOVE`（平衡后下限 `3.8m`，常态 `9.0m` / `ICD 1.75s` / 威力 `×0.72` 且仅战时累计+停步衰减）、同屏我方弹幕 `120` FIFO 上限。
- **API 兼容约束**：严格基于 Unity 2021.3 Built-in 管线与旧版 Input Manager，禁止引用 URP、`UnityEngine.InputSystem` 或 Unity 6 API；新建 `.cs` 不手写 `.meta`。

## 最近变更（最多保留最近 5 条）

- `2026-12-29`：全套 UI 收敛为「极暗黑灰白 + 唯一朱绯红（`#E5283B`）」单色极简美学并接入类 DOTween 动效引擎：新增零依赖、零 GC 且支持暂停态（`unscaledDeltaTime`）的 `UiTween.cs`（`UiTweenRunner` / `UiTween` / `UiMotionInteractable`）；全面重构 `PersonaUiTheme` / `PersonaHudLayer` / `PersonaOverlaysAndTitle` / `PersonaModalsLayer` 与 `[M]` 圆形六境图志 `V4WorldMapUiController`，彻底清除所有黄/金/蓝/青/绿/紫同屏混色（HUD 血条朱红+银白残影护盾，耐力/法力灰阶区分，三选一/工坊/商店/标题/Cut-In 全单色统一；仅 `[M]` 大地图六扇区保留极暗微弱地形底色便于认区，所有标点/文字/边框均严格黑灰白+朱红）。
- `2026-12-29`：全面替换分件刚体 2D 骨骼角色美术素材（保留 14 骨骼流畅动画体系）：AI 生成并无绿边抠图 22 张 256×256 透明 PNG 至 `Assets/Resources/RigParts/`（主角余白全套 7 分件：头/外套躯干/披风/手臂/腿靴/围巾领与尾带；4 把专属武器：双生短刃/星陨长弓/蘸墨长杖/句点重印；全 6 境怪物与折纸墨偶手绘头部；4 张可染色手绘躯干/披风/四肢基底）；新增 `RigPartsImporter.cs` 自动导入为无压缩透明 Sprite，`RiggedCharacter2D` 自动零配置加载并挂载至对应骨骼关节。
- `2026-12-28`：大地图全面对齐原版《未竟之页》（`d:\airougue-unfinished-page`）环形六扇区结构，并落地「中央绝对安全区」「区域敌人严禁跨区」与「升级只加基础数值」：`regions.json` / `V4PoisonRingPlanner` / `V4OpenWorldSession` 默认 6 区开局，六大扇区按「左上极寒冰原 / 右上枯骨荒原 / 正右迷雾沼泽 / 右下风蚀高地 / 左下腐化林地 / 正左焦土火山」环绕中央绝对安全区起笔台（`r=15m`），缩圈由 `105m` 沿半径向 `15m` 渐进推进；`V4CombatPoolManager` / `V4EnemyActor` / `V4ProjectileActor` 严格约束所有敌人与敌方弹幕不得进入中央起笔台、普通/精英敌人不可跨出所属扇区（含引力黑洞拉扯）；`V4PlainsWorldBuilder` 与 `V4WorldMapUiController` 实现零闪烁水彩扇区与圆形六境图志；`V4ExpansionCatalog.LevelBoons` 改为 10 项纯基础属性强化。
- `2026-12-27`：修复组合技 8 类隐性 Bug（重入命令缓冲池防嵌套吞技、血税/敌伤反馈、`L_CHAIN_LINK` 跨队合成、`T_STAND` 阈值、墨影分身嘲讽自爆、闪电链真弹射、`L_PROJ_NOVA`/`L_VAMP_ALL` 武器继承、词组重复词条校验），并实装 14 骨骼程序化流畅 2D 绑骨动画系统（`RiggedCharacter2D`：呼吸眨眼/奔跑/3段连招/360°翻滚/3节物理围巾/实时换武器）与 `SpriteBillboard` 平滑翻面。
- `2026-12-27`：按《未竟之页》世界观提案 v4.0 升级大地图、人物/敌人/Boss 美术与世界观同步：生成并绑定阿句/折纸墨偶/冰甲守卫/三夜审官(朱点/折页/删)/缄默王/勇者洛恩透明立绘与纸墨大平原无缝地砖；主角新增悬浮伴随阿句，终局 Boss 同步为终稿三相（烬冠王/千目王/无面王）。
