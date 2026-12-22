# ART_ASSET_MANIFEST — 正式美术资源替换清单

> 适用环境：Unity `2021.3.45f1c1`（Built-in 3D 渲染管线）+ 2.5D 纸片人表现。
> 所有美术资源只通过 `AssetCatalog`（`ScriptableObject`）按字符串 **ID** 映射；未填写或找不到的 ID 会自动回退到确定性占位图/灰盒，不会报错，也不需要改代码。

---

## 1. 替换流程（策划 / 美术 / 程序共用）

1. 在 Unity Project 窗口空白处右键：`Create > AiRougue > Asset Catalog`，创建 `AssetCatalog` 资产（文件名默认 `AssetCatalog`）。
2. 打开目标场景，选中 `DungeonRunManager`，把该资产拖到 Inspector 的 `assetCatalog` 字段（P1 灰盒场景对应 `P1GreyboxBootstrapper.assetCatalog`）。
3. 在 `AssetCatalog` Inspector 的四个列表中，按本文档的 **精确 ID** 新增条目并拖入对应 `Sprite` / `Prefab` / `AudioClip`：
   - `characterAndEntitySprites`：2D 纸片人 Sprite（含 6 层 Boss 与跟班）
   - `iconSprites`：UI 图标 Sprite
   - `prefabs`：3D 房间 / 走廊 / 门闸 / 交互物 Prefab
   - `audioClips`：音效 / 音乐 AudioClip
4. 保存资产与场景，运行游戏即自动替换灰盒；删除某条目即可恢复占位/灰盒。
5. 注意：ID 会去除首尾空格后按 **区分大小写** 精确匹配，必须与下表的全小写 ID 完全一致；不要手改 `.meta` / `.asset` 序列化文件。

### 通用回退规则

| 槽位 | 代码查找 API | 未配置 / 为 null 时的回退 |
| :--- | :--- | :--- |
| `characterAndEntitySprites` | `AssetCatalog.GetVisualSprite(id)` | 生成 `32 × 32`、PPU `32`、Pivot `(0.5, 0)` 的确定性纯色占位 Sprite（按 ID 缓存） |
| `iconSprites` | `AssetCatalog.GetIconSprite(id)` | 生成 `32 × 32`、PPU `32`、Pivot `(0.5, 0.5)` 的确定性纯色占位图标 |
| `prefabs` | `AssetCatalog.TryGetPrefab(id)` | 由调用方回退灰盒几何体；房间/走廊/门闸/中心交互台支持 `floor_{N}_{id}` 按层覆写（见第 4 节） |
| `audioClips` | `AssetCatalog.TryGetAudio(id, out clip)` | 返回 `false`（无占位音频）；当前 Runtime 尚无固定音频 ID 调用，属预留槽位 |

> 找不到 ID、ID 为空/纯空白、资源引用为 `null` 时均安全忽略并走回退；同一 ID 重复登记时以列表中最后一个非空资源为准。

---

## 2. 2D 纸片人 Sprite（`characterAndEntitySprites`）

**导入规范（代码硬约束 + 美术建议）**

- 资源类型：透明底 PNG，Texture Type = `Sprite (2D and UI)`，Sprite Mode = `Single`。
- Pivot：**Bottom Center `(0.5, 0)`**（脚底锚点，`SpriteBillboard` 依赖此锚点贴地并生成脚底阴影）。
- Pixels Per Unit：`32`（与占位一致，1 世界单位 = 32 px）。
- 建议画布：职业 / 普通敌人 / 跟班 `64 × 64`，Boss `128 × 128`；主体脚底贴齐画布底边、水平居中。
- 朝向：默认面朝右；运行时会按瞄准/移动方向 `flipX` 左右翻转。
- 运行时缩放：Boss 为 `2.2×`；主跟班基础 `0.85×`、微型体 `0.55×`（再乘 Buff 体型倍率）；职业与普通敌人按原始比例显示。

| 精确 ID | 对应对象 / 配置来源 | 资源类型 | Pivot | 回退规则 |
| :--- | :--- | :--- | :--- | :--- |
| `char_melee` | 近战战士（`characters.json` → `visualId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `char_archer` | 游侠射手（`characters.json` → `visualId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `char_mage` | 奥术法师（`characters.json` → `visualId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `enemy_melee` | 普通近战敌人（`DungeonRoomController` 刷怪） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `enemy_ranged` | 普通远程敌人（`DungeonRoomController` 刷怪） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_1` | 第 1 层 Boss「废墟入口守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_2` | 第 2 层 Boss「幽暗回廊守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_3` | 第 3 层 Boss「熔火工坊守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_4` | 第 4 层 Boss「霜蚀地窟守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_5` | 第 5 层 Boss「星陨祭坛守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `boss_floor_6` | 第 6 层 Boss「深渊王座守卫者」（`floors.json` → `bossId`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `familiar_main` | 2D 纸片人主跟班（`FamiliarController`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |
| `familiar_micro` | 2D 纸片人微型跟班（`FamiliarController`） | 2D Sprite（透明 PNG） | `(0.5, 0)` 底部居中 | `32×32` 同 Pivot 占位图 |

---

## 3. 3D 地形、走廊与交互物 Prefab（`prefabs`）

**通用规范**

- 资源类型：Prefab（Built-in 3D，Standard / Lit 材质）；Prefab 只承担视觉与必要碰撞，逻辑由运行时组件挂载。
- 根节点原点：房间/走廊放在地面中心 `(0, 0, 0)`，地板表面位于 `Y = 0`；道具/宝箱/药剂根节点在底部中心（地面 `Y = 0`）。Prefab 内部不要再加额外偏移。
- 墙体说明：配置了房间/走廊 Prefab 后，**仅替换地板/装饰层**；四周墙体（厚 `1`、高 `2.2`）与门洞仍由 `FloorRuntimeBuilder` 生成，Prefab 内部装饰和碰撞不得堵住门口。
- 按层主题覆写：下表标注「支持」的 ID 按 `floor_{N}_{id}`（`N = 1..6`，对应 `FloorDef.FloorIndex`）优先查找，未命中再查基础 `id`，仍未命中才回退灰盒。`prop_chest` / `prop_boss_chest` / `prop_potion` 由 `DungeonRoomController` 直接按基础 ID 查找，**不支持** `floor_N_` 前缀。
- 碰撞建议：`door_barrier` 必须自带 Collider 才能在锁门时挡住玩家；房间/走廊地板可按需带碰撞但不得封门；祭坛/商店台/传送门/宝箱/药剂采用距离交互，请勿放实心碰撞体（或使用 Trigger）。

### 3.1 房间模板（占地 `16 × 14`）

- 占地：X 方向宽 `16`、Z 方向深 `14`，根节点位于房间中心地面。
- 四面门口：门口宽 `6`，分别对齐房间边界中点 `(0, +7)`、`(0, -7)`、`(+8, 0)`、`(-8, 0)`；未连通方向由代码补整面墙。
- 房间类型键映射：`Start → room_start`、`Combat → room_combat`、`BuffReward → room_buff`、`Shop → room_shop`、`Boss → room_boss`。

| 精确 ID | 用途 | 占地 / 门洞规范 | 按层覆写 | 回退规则 |
| :--- | :--- | :--- | :--- | :--- |
| `room_start` | 起始房地板/装饰 | `16 × 14`，四面门洞宽 `6` 对齐 `(0, ±7)`、`(±8, 0)` | 支持 `floor_{1..6}_room_start` | `floor_N_room_start` → `room_start` → 灰盒地板方块 |
| `room_combat` | 战斗房地板/装饰 | `16 × 14`，四面门洞宽 `6` 对齐 `(0, ±7)`、`(±8, 0)` | 支持 `floor_{1..6}_room_combat` | `floor_N_room_combat` → `room_combat` → 灰盒地板方块 |
| `room_buff` | Buff 奖励房地板/装饰 | `16 × 14`，四面门洞宽 `6` 对齐 `(0, ±7)`、`(±8, 0)` | 支持 `floor_{1..6}_room_buff` | `floor_N_room_buff` → `room_buff` → 灰盒地板方块 |
| `room_shop` | 商店房地板/装饰 | `16 × 14`，四面门洞宽 `6` 对齐 `(0, ±7)`、`(±8, 0)` | 支持 `floor_{1..6}_room_shop` | `floor_N_room_shop` → `room_shop` → 灰盒地板方块 |
| `room_boss` | Boss 房地板/装饰 | `16 × 14`，四面门洞宽 `6` 对齐 `(0, ±7)`、`(±8, 0)` | 支持 `floor_{1..6}_room_boss` | `floor_N_room_boss` → `room_boss` → 灰盒地板方块 |

### 3.2 走廊模板

- 房间中心间距：X 方向 `24`（`16 + 8`）、Z 方向 `22`（`14 + 8`），因此走廊净长均为 `8`，宽均为门口宽 `6`。
- 根节点位于两房之间缺口中心，地板顶面 `Y = 0`；两侧墙体仍由代码生成（厚 `1`、高 `2.2`）。

| 精确 ID | 走向 / 尺寸（X × Z） | 按层覆写 | 回退规则 |
| :--- | :--- | :--- | :--- |
| `corridor_ns` | 南北走向，宽 `6` × 长 `8` | 支持 `floor_{1..6}_corridor_ns` | `floor_N_corridor_ns` → `corridor_ns` → 灰盒地板方块（`6 × 1 × 8.2`） |
| `corridor_ew` | 东西走向，长 `8` × 宽 `6` | 支持 `floor_{1..6}_corridor_ew` | `floor_N_corridor_ew` → `corridor_ew` → 灰盒地板方块（`8.2 × 1 × 6`） |

### 3.3 门闸与交互物

| 精确 ID | 用途 | 尺寸 / 位置规范（米） | 按层覆写 | 回退规则 |
| :--- | :--- | :--- | :--- | :--- |
| `door_barrier` | 战斗 / Boss 房锁门门闸（连接方向的门口） | 宽 `6` × 高 `2.2` × 厚约 `0.7`；根节点底部中心落地。北/南门放在本地 `(0, 0, ±7.5)` 无旋转；东/西门放在本地 `(±8.5, 0, 0)` 并绕 Y 轴 `90°`（门洞中心对齐房间边界 `(0, ±7)` / `(±8, 0)`）。需带 Collider；初始由代码隐藏，战斗开始激活 | 支持 `floor_{1..6}_door_barrier` | `floor_N_door_barrier` → `door_barrier` → 灰盒红色方块（`6 × 2.2 × 0.7`） |
| `prop_buff_altar` | Buff 奖励房中心祭坛 | 位于房间中心 `(0, 0, 0)`，建议约 `1.4 × 1.5 × 1.4`（高度可到 1.5；交互半径 `2.35`） | 支持 `floor_{1..6}_prop_buff_altar` | `floor_N_prop_buff_altar` → `prop_buff_altar` → 灰盒金色方块 |
| `prop_shop_kiosk` | 商店房中心商店/重铸台 | 位于房间中心 `(0, 0, 0)`，建议约 `2.2 × 1.3 × 1.2`（交互半径 `2.35`） | 支持 `floor_{1..6}_prop_shop_kiosk` | `floor_N_prop_shop_kiosk` → `prop_shop_kiosk` → 灰盒绿色方块 |
| `prop_portal` | Boss 房清怪后的下一层传送门 | 放在房间本地 `(0, 0, 2.2)`，建议约 `2.4 × 0.5 × 2.4`；Boss 未击杀前由代码隐藏 | 支持 `floor_{1..6}_prop_portal` | `floor_N_prop_portal` → `prop_portal` → 灰盒青色方块 |
| `prop_chest` | 普通战斗房通关宝箱 | 房间内世界坐标放置（`Y = 0`），建议约 `1.1 × 0.75 × 0.85`，根节点底部中心 | 不支持（直接按基础 ID） | `prop_chest` → 灰盒金色方块 |
| `prop_boss_chest` | Boss 房通关宝箱 | 房间内世界坐标放置（`Y = 0`），建议约 `1.35 × 0.9 × 1.05`，根节点底部中心 | 不支持（直接按基础 ID） | `prop_boss_chest` → `prop_chest` → 灰盒橙色方块 |
| `prop_potion` | Boss 房掉落的随机基础能力药剂 | 房间内世界坐标放置（`Y = 0`），建议约 `0.55 × 0.9 × 0.55`（瓶形/圆柱） | 不支持（直接按基础 ID） | `prop_potion` → 灰盒彩色圆柱（颜色由药剂种类决定） |

---

## 4. UI 图标与音效（`iconSprites` / `audioClips`）

### 4.1 Buff / 部件图标（`iconSprites`）

- 资源类型：透明底 PNG，Texture Type = `Sprite (2D and UI)`，Sprite Mode = `Single`，建议 `128 × 128`。
- 锚点：**Pivot Center `(0.5, 0.5)`**（与 `PlaceholderVisualFactory.GetIconPlaceholder` 一致）。
- 映射规则：每条 Buff/部件的图标 ID 取自 `Assets/StreamingAssets/Config/items.json` 的 **`iconId`** 字段；在 `AssetCatalog.iconSprites` 中登记相同的 `id` 并拖入图标 Sprite 即可。
- 当前现状：`items.json` 共 140 条，`iconId` 目前均为空字符串 `""`。请策划/美术确定命名后，同步填写 `items.json` 的 `iconId` 与 `AssetCatalog.iconSprites` 的 `id`（建议统一使用 `icon_<ItemId>` 约定，例如 `icon_T_hit`、`icon_form_orbital`）。
- 回退规则：`iconId` 为空、未在 `iconSprites` 中登记或 Sprite 为 `null` 时，`GetIconSprite` 返回 `32 × 32`、Pivot `(0.5, 0.5)` 的确定性颜色占位图标，不会报错。

| 槽位 | ID 来源 | 资源类型 / Pivot | 回退规则 |
| :--- | :--- | :--- | :--- |
| `iconSprites` | `items.json` → 每条 `iconId`（当前为空，需补齐） | UI Sprite（透明 PNG），Pivot `(0.5, 0.5)`，建议 `128 × 128` | `32 × 32` 中心锚点占位图标 |

### 4.2 音效 / 音乐（`audioClips`）

- 资源类型：`AudioClip`（推荐 WAV / OGG，短音效统一单声道，BGM 可立体声）。
- 映射规则：`AssetCatalog` 通过 `TryGetAudio(id, out clip)` 按字符串 ID 查找；缺失时返回 `false`，不会产生占位音频，也不会抛异常。
- 当前现状：Runtime 层**尚未硬编码任何固定音效/音乐 ID**，该槽位为后续接入预留（单元测试中的 `sfx_hit` 仅为测试样例，不是运行时契约）。接入音效时请统一使用 `sfx_*` / `bgm_*` 前缀并在本清单补充精确 ID 后，由代码调用 `TryGetAudio` 绑定。

| 槽位 | 精确 ID | 资源类型 | 回退规则 |
| :--- | :--- | :--- | :--- |
| `audioClips` | 预留（当前无固定运行时 ID；建议 `sfx_*` / `bgm_*`） | `AudioClip` | 未配置时 `TryGetAudio` 返回 `false`，无占位音频 |

---

## 5. 交付核对清单

- [ ] `AssetCatalog` 资产已创建并拖到场景 `DungeonRunManager.assetCatalog`。
- [ ] 13 个 `characterAndEntitySprites` 槽位已填（3 职业 + 2 普通敌人 + 6 层 Boss + 2 跟班），Pivot 均为 `(0.5, 0)`。
- [ ] 14 个基础 `prefabs` 槽位已填或确认使用灰盒；需要差异化主题时再补 `floor_{1..6}_{id}`（支持 11 个 ID：5 房间 + 2 走廊 + 门闸 + 3 个中心交互物）。
- [ ] 房间 Prefab 占地 `16 × 14`、走廊 `corridor_ns` = `6 × 8` / `corridor_ew` = `8 × 6`，门口宽 `6` 不封堵；`door_barrier` 含 Collider。
- [ ] `items.json` 的 `iconId` 已补齐并与 `iconSprites` 的 ID 一一对应（Pivot `(0.5, 0.5)`）。
- [ ] `audioClips` 按需扩展登记（当前预留，无固定 ID）。
