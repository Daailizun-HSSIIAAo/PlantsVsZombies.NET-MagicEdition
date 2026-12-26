# 魔法版 · 法术系统 Mod（magic_edition）

PlantsVsZombies.NET 的数据驱动法术系统 MOD。仓库分为两部分：

- **`MagicLib`（库，不含任何具体内容）**：法术定义/实例、四轴施法谱系、查询语言、效果图、
  释放预览、资源/属性公式、拦截器、元素反应、自动施法与对象绑定、图鉴与法术书 UI、
  跨关卡进度存档等通用 API。
- **`MagicEdition`（改版核心，具体内容）**：注册 15 个派系及对应的卡槽按钮/默认法术图绘制，
  提供 `spells.json` / `loc.json` 数据入口与 MOD 生命周期接线。**当前不内置任何示例法术**，
  由开发者自行加入；历史 18 个示例法术完整备份在 `Backup/ExampleSpells/`。

运行需要 PlantsVsZombies.NET 宿主（.NET Core 3.1，提供 `LAWN.dll` / `LAWN.exe`
与通用 MOD API），本仓库不含宿主源码或原版游戏素材。

---

## 1. 快速开始

### 1.1 安装与构建

前置：已有一份可运行的 PlantsVsZombies.NET 宿主（例如 `D:\PlantsVsZombies.NET`），
并已构建出 `DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1\LAWN.exe` / `LAWN.dll`。

```powershell
# 在本仓库根目录执行：从宿主复制 LAWN.dll 到 refs/，构建并部署到 DX / GL 的
# bin\Release\netcoreapp3.1\Mods\魔法版
.\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
# 省略 -GameRoot 时自动探测同级目录的 PlantsVsZombies.NET
```

- `refs/LAWN.dll` 为本机编译引用，已加入 `.gitignore`，不会提交；换机器后重新执行
  `install.ps1` 会自动准备。
- NuGet 依赖 `Newtonsoft.Json 13.0.1` 与 `Lib.Harmony 2.4.3`，均以
  `ExcludeAssets="runtime"` 引用，运行时使用宿主自带版本。
- 可选外观：把 `choose_button_bg.png`（建议 160×52 RGBA）放到
  `<运行目录>/Mods/魔法版/art/images/`，即可替换选卡界面「法术选择」入口按钮的背景；
  未提供时使用紫色金边占位按钮。重启游戏或热重载后生效。

### 1.2 自检

在宿主执行目录内运行：

```powershell
cd 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1'
.\LAWN.exe --mod-verify       # 宿主与全部 MOD 自检
.\LAWN.exe --magic-selftest   # 魔法版专项自检
```

当前结果：`--mod-verify` PASS，`--magic-selftest` **232 passed, 0 failed**（自检通过
`MagicLib/Tests/Fixtures/` 中嵌入的历史示例法术夹具运行，不向实际游戏注册任何示例法术）。
报告输出至 `mod_verify_report.txt` 与 `Mods\魔法版\magic_selftest_report.txt`。
内容加载有错误时会在启动时自动弹出诊断面板，也可用 **F8** 手动开关。

### 1.3 游戏内操作

| 场景 | 入口 | 行为 |
|---|---|---|
| 局外 | **B** 键或菜单「魔法版 · 法术图鉴」 | 浏览模式：查看已遭遇法术、解锁条件与进度 |
| 选卡界面 | 模仿者按钮正下方的「法术选择」 | 选择模式：最多选 6 个已解锁法术带入本关 |
| 关卡内 | 右下角「释放法术」按钮或 **B** 键 | 释放模式：点击法术直接释放或进入选点/选目标 |

- **浏览模式**：顶部一排派系卡槽可横向滑动，点击筛选该派系；**只有至少遇到过一个该派系
  法术时才渲染该派系卡槽**（其它模式仅过滤空派系与隐藏载体）。左侧法术网格连续纵向滚动；
  右侧详情显示大图、名称、派系、介绍、消耗、冷却、目标类型与解锁进度。未解锁法术显示
  `?` 占位，不泄露名称、图片与介绍。
- **选择模式**：点击法术按钮切换是否带入（`✓` 标记），配置保存在进度存档。非玩家可用
  法术不可选入。
- **释放模式**：单页展示本关已带入的法术，不打开详情。无目标法术点击即释放；
  需要位置或目标的法术进入选点/选目标叠层，实时高亮棋子、实体与范围圈，并显示当前
  不可释放的原因。点击位置/目标释放；右上角「✕ 取消选择」按钮支持触摸/点击，桌面另支持
  右键 / B / Esc 取消。
- 左下角「专属」「排序」弹出菜单提供使用归属筛选与排序（解锁在前、字母正序、专属排序）。
- 法术书打开时暂停游戏；进入手动选点/选目标叠层或成功释放后关闭法术书，恢复游戏。
- 关卡内右下角按钮仅在可操作阶段且存在可释放法术时显示；通关奖励界面与不可交互阶段隐藏。

---

## 2. 派系与内容

### 2.1 已注册的 15 个派系

改版核心在 `Gameplay/MagicPresentation.cs` 的 `MagicSchools.RegisterAll()` 中注册下列
派系（顺序即浏览页默认展示顺序），名称/简介/字形可在 `loc.json` 中覆盖；新增派系只需
追加定义或继承 `SpellSchool` 调用 `.Register()`。

| 分组 | 派系 Id | 显示名 |
|---|---|---|
| 四元素 | `earth` / `water` / `fire` / `wind` | 土 / 水 / 火 / 风 |
| 时空 | `time` / `space` | 时间 / 空间 |
| 独立派系 | `flesh` / `plague` / `undead` / `holy_light` | 血肉派系 / 疫病派系 / 亡灵派系 / 圣光派系 |
| 独立派系 | `arcane` / `curse` / `mind` / `thunder` / `physical` | 奥术派系 / 诅咒派系 / 心灵派系 / 雷霆派系 / 物理派系 |

**核心 `spells.json` 当前 `spells: []`，不注册任何示例法术**；旧的 18 个示例法术、
自定义植物/格位物品/金币与对应源码均完整备份于 `Backup/ExampleSpells/`，需要时可按
`spells.json` 的 `schemaVersion: 1` 格式加入或复用。

### 2.2 解锁与遭遇

解锁状态由玩家统计与每张法术自己的 `unlock` 条件实时计算，达成后自动解锁，无需消耗货币。
击杀数由 `ModLevelEventApi.ZombieDied` 累计，通关由 `LevelWon` 记录，施法次数由
`SpellCastCompleted` 累计。可用条件工厂见 `MagicUnlockConditions`（`Always` /
`KillZombies` / `ClearLevel` / `Wins` / `CastCount` / `All` / `Any` / 自定义谓词）。

非玩家可用的法术（植物/僵尸/特殊专属）不配置解锁条件，在游戏内遇到并使用后记录于
Profile 的 `EncounteredSpells`。浏览页据此只渲染「至少遇到过一个该派系法术」的派系。

### 2.3 基础资源、状态与反应

`spells.json` 预置了一组通用引擎基础定义（非示例法术）：1 个资源（魔力，每 5 tick 恢复 1
点，跨关卡保留）、6 种状态（灼烧、中毒、霜冻、诅咒、麻痹、守护）和 3 种反应（融化、超导、
超载，同实体冷却 30~40t，每棋盘每 tick 最多 12 次触发，递归深度上限 4）。开发者可按需
修改或扩充。

---

## 3. 仓库结构

```text
<仓库根目录>/
├─ mod.json / MagicEdition.sln / LICENSE / .gitignore / .gitattributes
├─ install.ps1                 构建与部署（-GameRoot 指定宿主）
├─ refs/                       本机编译引用 LAWN.dll（自动准备，不提交）
├─ spells.json                 改版核心数据入口（当前 spells: []）
├─ loc.json                    派系/界面/基础资源状态反应文案（loc key）
├─ art/images/                 可选自绘贴图（选卡入口按钮背景等）
├─ MagicMod.cs                 入口、卸载清理、Board.SaveToFile 保存前快照补丁
├─ Gameplay/                   【改版核心】具体内容
│  └─ MagicPresentation.cs     15 个派系定义、卡槽按钮与默认法术图绘制
├─ Backup/ExampleSpells/       历史 18 个示例法术与相关源码备份（不参与编译）
├─ MagicLib/                   【通用库】不含任何具体派系或法术内容
│  ├─ MagicLib.csproj          库工程（嵌入自检夹具资源）
│  ├─ Spells/                  法术系统公开 API（供第三方扩展）
│  │  ├─ SpellTypes.cs            定义/实例/释放者/目标/属性/上下文/公式
│  │  ├─ SpellTargets.cs          SpellTarget 广义实体联合、SpellCaster、选择器、SpellBoard
│  │  ├─ SpellAbstraction.cs      代码法术 Spell、抽象派系 SpellSchool、渲染上下文
│  │  ├─ SpellPreview.cs          释放预览范围圈与受影响圈样式及绘制
│  │  ├─ SpellAttachments.cs      形态级法术绑定表
│  │  ├─ SpellBindings.cs         通用对象绑定服务
│  │  ├─ SpellEffects.cs          效果基类与全部内置效果
│  │  ├─ SpellCosts.cs            消耗两阶段与全部内置消耗
│  │  ├─ SpellSystem.cs           主流程、状态机、tick 管线、事件、冷却/充能
│  │  ├─ SpellQuery.cs            可组合可序列化查询语言
│  │  ├─ SpellRelease.cs          释放规则与判定
│  │  ├─ EffectGraph.cs           效果图节点与 JSON 解析/序列化
│  │  ├─ JsonBehaviour.cs         植物/僵尸/子弹纯 JSON 行为脚本
│  │  ├─ ResourcesStatsFormula.cs 通用资源、StatSystem、公式求值器
│  │  ├─ SpellInterceptors.cs     六阶段拦截器管线
│  │  ├─ SpellReactions.cs        元素标签/反应规则/防风暴
│  │  ├─ SpellCurseEffect.cs      诅咒持续效果
│  │  ├─ AutoCastAndPolicies.cs   自动施法、节流、AI 策略、Director
│  │  ├─ SpellPresentation.cs     派系注册/按钮与默认图渲染委托、图片定义、解锁条件
│  │  ├─ MagicContentLoader.cs / MagicCatalog.cs  JSON 加载/注册表/本地化
│  │  ├─ SpellEffectJson.cs / SpellVfxStyles.cs / OwnedSpellEvent.cs
│  └─ Gameplay/                运行支撑：内容初始化、事件、UI、存档、自检
│     ├─ MagicContent.cs          内容目录与加载报告
│     ├─ MagicGameplay.cs         生命周期、tick、打断、反应联动、进度、运行态存读档
│     ├─ MagicLevelLoadout.cs     按关卡号/棋盘实例配置法术规则
│     ├─ MagicProfile.cs          跨关卡/重启的进度存档
│     ├─ MagicUI.cs               三模式图鉴、选点叠层、世界覆盖层与释放按钮
│     ├─ MagicInput.cs            解锁/带入/消耗校验、无目标直放、选点/选目标入口
│     ├─ MagicDiagnosticsUi.cs    内容加载诊断面板（F8）
│     ├─ MagicSpellArtResolver.cs 法术图像解析
│     └─ MagicSelfTest.cs / MagicSelfTestUi.cs  自检用例
│  └─ Tests/
│     ├─ ExampleFixtures.cs       仅无头自检使用的历史示例法术夹具
│     └─ Fixtures/                嵌入资源：example_spells.json / loc.json
```

宿主 `DotNETPvZ_Shared/Modding/` 提供的通用能力（通过 `LAWN.dll` 调用，不在本仓库内）：
`ModStatusRegistry`、`ModSavePersistence`（MOD 段 v4）、`ModWorldExtensionApi`、
`ModMapRegistry`、`ModNativeWorldApi`、`ModVisualBoundsApi`、`ModWorldRenderOrderApi`、
`ModRuntimeSaveSelfTest`。

---

## 4. 数据驱动配置（`spells.json`）

`spells.json` 根字段 `schemaVersion: 1`，支持资源、状态、反应、法术、金币、格位物品、
僵尸原型、植物、子弹、VFX、形态绑定与 `locale` 等数据段。加载器具备错误隔离与严格报告
（未知 effect target / op 写入 `Errors`，未知根或法术字段写入 `Warnings`），并对全部
`statusId`、`resourceId` 与资源公式引用做全量交叉校验。法术还支持 `"power"`（法术强度，默认 1.0）与 `"fusionOnly"`（仅合成获得、禁直接选入），见 6.5 节。

### 4.1 成长与公式

每张法术自己定义数值与公式，不依赖全局属性模板，**不设法术升级/等级系统**：

- 已移除法术等级设定（无 `MaxLevel`、`AutoCastLevel`、`SpellCast.Level`、`SpellBindingOptions.Level`，公式中也不再提供 `level` 变量）；所有法术按固定数值或其自身资源/属性公式施放。
- `cost.sunFormula` 定义阳光费用公式（如 `75 * (1 - 0.15)` 或结合 `resource()` 的动态公式）。
- `lifecycle.durationFormula` 定义持续时长公式（如固定时长 `300` 或自定义公式）。
- 效果图节点 `amount` / `duration` / `radius` 支持公式字符串，默认逐目标求值
  （`perTarget: false` 可恢复共享值）。
- `SpellFormula` 白名单递归下降，支持 `+ - * / % ^`、比较、逻辑 `&& || !`、
  `if(cond,a,b)`、`sign(x)`、`min/max/abs/floor/ceil/round/clamp/sqrt/lerp`，
  以及 `stat/var/query/random/resource/resourceMax/res`、`target.*`、`pi/e`；
  有长度与深度限制，不使用 `eval` 或反射。
- `StatSystem` 提供 Add/Multiply/Override 与来源清理，供第三方按需使用。

### 4.2 释放规则（`release`）

```json
"release": {
  "mode": "cell",
  "predicate": "cell.in == 1 && cell.row == 2",
  "rejectReason": "只能选择棋盘内的格子",
  "render": { "shape": "ring", "radius": 80, "thickness": 2, "color": [120, 220, 255, 200] }
}
```

- `mode`：`Default` / `Object` / `Cell` / `Anywhere`；未配置时按 `Targeting` 推导。
- `predicate` 可用 `pointer.*`、`field.in`、`cell.in,row,col,pool,roof,grass,dirt,land,plantable,hasPlant`、`target.*`、`target.kind.*`。
- `render.shape`：`none` / `cell` / `ring` / `circle` / `crosshair` / `cross`。
- 代码法术可重写 `Spell.ReleaseMode / CanReleaseAt / RenderRelease` 完全接管判定与选择渲染；
  `CastAtHit` 同样强制校验释放规则。

### 4.3 释放预览自定义（`preview`）

青色范围圈与黄色受影响圈可各自独立配置，未配置时沿用内置配色与半径换算：

```json
"preview": {
  "range":    { "shape": "ring", "color": [255, 90, 90, 255], "thickness": 4, "fillAlpha": 40, "radius": 130 },
  "affected": { "shape": "crosshair", "color": [90, 255, 90, 255], "thickness": 3 }
}
```

两个圈均支持 `visible`、`shape`（`default`/`ring`/`disc`/`crosshair`/`none`）、`color`、
`secondaryColor`、`thickness`、`fillAlpha`、`radius`、`extraRing`；
`visible: false` 或 `shape: "none"` 可单独隐藏某一个圈。
`range.radius` 为设计像素（经 `DesignToScreenLength` 换算，与实际施加范围同源），
`affected.radius` 为屏幕像素最小半径。

代码层可重写 `Spell.RenderPreviewRange / RenderPreviewAffected`（或设置
`SpellDefinition.Preview.RangeRenderer / AffectedRenderer`）返回 `true` 接管某一圈；
`SpellPreviewRenderContext.DrawDefault()` 可复用默认圈样式。若通过 `RenderRelease`
整层接管，可调用 `SpellReleaseRenderContext.DrawRangePreview / DrawAffectedPreview`。
范围施加与受影响提示均基于视觉包围盒（`ModVisualBoundsApi` 按重动画可见轨道贴图计算，
回退原版碰撞箱），确保预览圈与实际命中一致。

### 4.4 查询与效果图

- `SpellQuery`：`And / Or / Not / Entity / Spatial(Circle,Row,Column,Rect) / Nearest / Random / Self / All / Aim`，
  支持 JSON 无损往返；`withinRadiusOf` 为紧凑圆形写法。实体标签查询包含 kind、阵营、
  来源（zombie_projectile / plant_projectile）、当前状态 Id 与内容定义 Id。
- 效果图节点：`Damage / Heal / ApplyStatus / RemoveStatus / Spawn / SpawnPlant /
  PlaceObstacle / RemoveObstacle / Delay / Condition / Loop / ForEachTarget / Random /
  EmitEvent / PlayVfx / SetVariable / Zone / AddSun / AddResource / SpendResource /
  ChainDamage / AbsorbProjectiles / CollectCoins / PurifyObstacles / SunRain / Curse`
  （完整分发与别名见 `Spells/EffectGraph.cs`）。`Damage / Heal / ApplyStatus /
  ForEachTarget` 的 `target` 可直接写查询 JSON 对象；`Zone` 支持 `circle|row|column|rect`。
- 触发器 `trigger.when` / `trigger.event` 支持 `plant_died / plant_eaten / plant_planted /
  plant_removed / zombie_spawned / zombie_died / projectile_hit / plant_produced_sun /
  obstacle_placed / obstacle_removed / spell_completed` 与自定义事件名；
  `zombie_in_cell` 为轮询条件。

### 4.5 自动施法、行为脚本与形态绑定

- 声明式自动施法：`autocast: { intervalTicks, initialDelayTicks, jitterTicks, maxCasts,
  when, persistId, target }`；`target` 支持 `"plant:owner:content"`、
  `griditem:...`、`coin:...`、`zombie:...`、`projectile:...` 或结构化对象，
  由 `MagicGameplay.SyncDeclarativeAutoCasts` 幂等注册，读档时按实体存档 Id/位置重建。
  全局调用 `SpellAutoCastApi.RegisterDefinition(board, entity, def)` 可从模板一键注册。
- JSON 行为脚本：`plants[]` / `zombieArchetypes[]` / `projectiles[]` 的 `behavior` 字段
  支持植物 `onInitialize / onTick / onFire / onFormEnter / onFormExit / onClick / onDie`、
  僵尸 `onSpawn / onUpdate / onTakeDamage / onDeath`、
  子弹 `onInitialize / onUpdate / onImpact / onPlantHit / onDie`；
  事件值为效果图数组或 `{"interval":N,"effects":[...]}`。
- 形态绑定：根 `attachments` 支持 `target`（或 `kind/seedType/formIndex/contentId`）及
  `active` / `passive`；植物形态键 `PlantKey(seedType 或 contentId, formIndex)` 每形态
  最多 1 个 Active + 任意多个 Passive；其他对象仅允许 Passive。
- 使用归属与激活模式：`usableBy`（`plant`/`zombie`/`player`/`special`）与
  `activation`（`active`/`passive`）控制归属筛选、玩家权限与自动施法资格。
- 本地化：根 `locale` 段按内容 `owner` 进入独立命名空间表，与全局 `loc.json` 回退配合，
  不同 MOD 同名键互不覆盖，卸载时按 Owner 清理。

---

## 5. 存档设计

### 5.1 入档内容

| 数据 | 入档 | 说明 |
|---|---|---|
| `ModStatus` 活跃实例 | 是（引擎 v4） | `PersistAcrossSave` 默认 true；保存剩余 tick、层数、下次周期计数、着色 |
| 自定义 `ModGridItem` | 是（引擎 v4 + 实体 KV） | 命名空间 Id、格位/像素坐标、宽高、层序、Age/Timer/Timer2/CustomFloat；任意对象数据存 `mModData` |
| 自定义 `ModCoin` | 是（引擎 v4 + 实体 KV） | 定义 Id、坐标、速度、宽高/层序、计时字段、UseDefaultMotion；已收集/死亡不写入 |
| 自定义格位属性 `ModGridAttribute` | 是（引擎 v4） | 仅活跃定义的命名空间 Id 与有值的单格/非默认行值 |
| 生效自定义地图 | 是（引擎 v4） | 保存生效地图 Id，读档只重挂接规则元数据 |
| 法术运行态 | 是（Board KV `magic.runtime.v1`） | 冷却、充能池、活跃/吟唱/休眠 Cast、落点/目标/施法者、原语变量、延迟/周期到期、资源、自动施法代理、对象绑定、Zap 蓄能池；保存前由 Harmony 前缀同步 |
| 进度 / 战斗配置 / 解锁统计 | 是（Profile 级 `Documents/userdata/magic_edition_profile.json`） | `BattleLoadout`（最多 6 个）、`HighestClearedLevel`、`ZombiesKilled`、`Wins`、`TotalCasts`、`PersistentResources`、`EncounteredSpells`；原子写、坏档降级、未知 Id 清理 |
| 派系法术能量 | **仅关卡内**（棋盘 Board KV `magic.faction_energy.v1`，随关卡存档 MOD 段写入/读回；不进 Profile 档案） | 各非综合派系 `float` 能量；新开/重开关卡清零，`LevelLoaded` 自动从本关存档恢复；`comprehensive` 本身不建池 |
| 僵尸法术星星渲染开关 | 是（`Mods/<ownerId>/mod_config.ini`） | `ModConfigRegistry` Toggle 项 `zombie_spell_stars_render`，默认开 |
| 原版格位物品/金币/作物/棋盘 | 原版负责 | v4 仅追加，不重复写 |
| 临时 VFX / Toast / 瞄准状态 | 否 | 瞬时视觉与 UI 状态 |

存档容量遵循 `ModSavePersistence` 的 64KB / 256KB / 1MB 上限；超限时按
「金币 → 自定义物品 → 地图 Id → 格位属性 → 状态 → 旧内容表 → 防具」裁剪，
棋盘与实体 KV、实体系统字段优先保留。

### 5.2 读档顺序

1. 原版 `Board.LoadFromFile` 恢复原生字段、实体、地形、背景与内容 Id 重映射。
2. `ModSavePersistence.ReadSection` 解析 v4；`ApplyLoaded` 依次还原 `ModStatus`、
   格位属性、生效地图、自定义 `ModGridItem` / `ModCoin`，再应用普通/实体 KV 与系统字段。
3. `ModLevelEventApi.LevelLoaded` 触发 `MagicGameplay.OnLevelLoaded`，读取 `magic.runtime.v1`
   并重建 Cast、冷却、充能、资源、自动施法与对象绑定（按实体 SaveId 或自定义物品定义+坐标重定位）；
   诅咒恢复时重订阅事件，不重复扣费。
4. `Board.SaveToFile` Harmony 前缀在 v3/v4 段写入前同步魔法运行态；异常只记录日志，不阻塞原版保存。

---

## 6. 第三方扩展 API

所有 API 为 public，支持三层创作：公式（数据）、效果图与行为脚本（低代码）、C# 插件程序集。

### 6.1 代码法术与派系

继承 `Spell`（实现 `Render` 与 `SideEffect`，可选重写 `RenderCast`）与 `SpellSchool`
（实现 `RenderButton` 与 `RenderDefaultSpellImage`）：

```csharp
using MagicEdition.Spells;

public sealed class EmberSpell : Spell
{
    public EmberSpell() : base(new SpellDefinition
    {
        Id = "my_mod:ember", Name = "余烬", School = SpellSchoolKind.Fire, SchoolId = "fire",
        Targeting = SpellTargetingMode.None,
        Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board },
        Cost = new SunCost(25), UnlockCondition = MagicUnlockConditions.Always()
    }) { }

    public override void Render(SpellRenderContext ctx) => ctx.DrawDefaultImage();

    public override void RenderCast(SpellCastRenderContext ctx) =>
        ctx.DrawDefaultMagicCircle(42, ctx.Progress * 6.28f);

    public override void SideEffect(SpellSideEffectContext ctx)
    {
        if (!ctx.PayCost()) return;   // 费用在副作用内聚校验与扣除
        ctx.Board.AddSun(10);
    }
}

new EmberSpell().Register();
```

- `SideEffect` 内 `ctx.PayCost()` 校验并扣除 `Definition.Cost`，失败调用 `ctx.Fail` 并自动退款；
  打断/移除时框架对已付费用自动退款。`ValidateSideEffect` 可在执行前无副作用校验。
- `RenderCast` 每帧对活跃施法调用（`IsActive=true`），成功结束后按
  `CastRenderDurationTicks`（默认 24t）继续绘制余辉（`IsAfterglow=true`）；
  辅助方法 `DrawMagicCircle / DrawDefaultMagicCircle / DrawRing / DrawGlow / DrawLine`。
- 抽象 `Spell` 的可选生命周期钩子：`OnChargeStart / OnChannelTick / CanInterrupt /
  OnTick / OnFire / OnExpire / OnInterrupt / OnRemove`。
- 自定义派系继承 `SpellSchool` 并 `.Register()`；`SpellSchoolRegistry` 存实例。
  改版核心已注册 15 个派系（见 2.1），由 `MagicSchools` 实现；`MagicLib` 自身不注册
  任何具体派系。
- 解锁条件用 `MagicUnlockConditions`（`Always / KillZombies / ClearLevel / Wins / CastCount /
  All / Any / 自定义谓词`）；自定义状态走 `ModStatusRegistry`；反应走 `ReactionRegistry`；
  拦截器走 `SpellInterceptorPipeline`；绑定走 `SpellBindings`。

### 6.2 对象绑定（`SpellBindings`）

任意 `SpellTarget`（植物、僵尸、子弹、格位物品、金币、小推车）都可绑定法术：

```csharp
// 亡语触发
SpellBindings.BindOnDeath(board, zombieTarget, deathrattleSpell, new SpellBindingOptions {
    PersistId = "my_mod:deathrattle_spore",
    AimFactory = ctx => new SpellAimPoint { Valid = true, Row = ctx.Bound.Row, Col = ctx.Bound.Col },
    CasterFactory = ctx => new NullCaster(),
});

// 周期触发（带抖动、最大次数、冷却）
SpellBindings.BindInterval(board, plantTarget, passiveSpell, 300, new SpellBindingOptions {
    InitialDelayTicks = 60, JitterTicks = 30, MaxCasts = 3, CooldownTicks = 20,
    PersistId = "my_mod:sunflower_aura",
});

// 条件轮询 + 命名条件 + 施放前取消
SpellBindingConditionRegistry.Register("my_mod:low_hp",
    ctx => ctx.Bound.IsValid && ctx.Bound.Kind == SpellEntityKind.Zombie && ctx.Bound.Health < 100);
SpellBindings.BindWhen(board, zombieTarget, enrageSpell, ctx => ctx.Board.Sun >= 50, 20,
    new SpellBindingOptions {
        ConditionIds = new List<string> { "my_mod:low_hp" },
        BeforeCast = ctx => { if (someBlock) ctx.Cancel("blocked by mod"); },
    });

// 事件触发 / 主动释放
SpellBindings.BindOnEvent(board, projectileTarget, onHitSpell, SpellBindingTriggers.ProjectileHit);
SpellBindings.BindActive(board, plantTarget, activeSpell);
SpellBindings.CastActive(board, plantTarget, activeSpell, aim);
```

触发源：`Interval / ConditionPoll / Death / Spawn / Damaged / ProjectileHit /
PlantProducedSun / CustomEvent`；每 tick 全局预算 `MaxCastsPerTick=16`、嵌套深度上限 8，
触发前快照、异常隔离。带 `PersistId` 的绑定进入 `magic.runtime.v1` 的 `bindings` 段，
第三方可用 `SpellBindings.RegisterPersistFactory` 重建委托。主动法术不能注册被动触发。
`CastActive` 对同一实体上同法术且 `CountActiveCasts = true`（默认）的有效绑定会先执行 `BeforeCast`（可 `ctx.Cancel` 取消），施法成功后累加该绑定的 `CastsDone`、触发 `AfterCast` 并受 `MaxCasts` 限制（到顶后移除绑定）；`CountActiveCasts = false` 或无匹配绑定时直接施法、不计数也不触发绑定回调。
绑定触发（`TryFire` 与 `CastActive` 命中绑定）会自动把本次前的成功次数 `bindingCasts`（int）写入 `cast.Variables`：伤害等效果图公式可直接写 `10 + bindingCasts * 2` 或 `var('bindingCasts')`，`DurationFormula` 同样可读取该变量与 `cast.Variables` 中的数值/布尔项。回调中 `BeforeCast` 的 `ctx.CastsDone` 为本次前次数，`AfterCast` 已回写为本次后的新次数；效果内部通过 `SpellBindings.GetAll(board)` 读到的也是本次前的已成功次数（第 1 次为 0、第 2 次为 1），均可直接用于“越用越强”。

### 6.3 关卡法术配置（`MagicLevelLoadout`）

为传送带等无选卡界面的关卡配置法术，优先级为「棋盘实例规则 > 关卡号规则 > 玩家存档配置」：

```csharp
// 在 LevelStarted 中调用，例如：
MagicLevelLoadout.SetLevelSpells(level, "magic_edition:fireball", "magic_edition:ice_wall");
// 只影响当前一局：
MagicLevelLoadout.SetBoardSpells(board, ids, allowLocked: true);
```

规则存在时完全替代玩家带入法术（空集合表示本关禁用全部法术）；`allowLocked` 默认 true
可强制配发未解锁法术。查询接口：`ResolveRule / HasRule / GetAvailableSpellIds /
IsAvailable / IsUnlockedFor / ClearAll`；规则只在运行时存在，不写入玩家存档。

### 6.4 视觉边界与渲染顺序

- `SpellTarget.VisualBounds / VisualCenterX / VisualCenterY / VisualRadius /
  DistanceToPoint / IntersectsCircle / DistanceTo` 基于 `ModVisualBoundsApi` 计算，
  用于对象吸附、选择判定、范围施加与受影响圈，保证判定与图像一致。
- 世界特效通过 `ModWorldRenderOrderApi.Register` 注册于
  `ModWorldRenderLayer.BeforePlants`（植物、僵尸、子弹、小推车、粒子之前）；
  法术产物类自定义格位物品可将其 `WorldZOrder` 设为 `BeforePlants`。
- 可组合查询与效果图的详细接口见 `Spells/SpellQuery.cs`、`Spells/EffectGraph.cs`、
  `Spells/SpellTargets.cs`，零额外依赖即可在宿主 MOD 环境中引用。

### 6.5 法术强度 `Power` 与法术合成（`SpellFusion`）

- `SpellDefinition.Power`（JSON `"power"`，浮点，默认 `1.0`）：法术强度，用于僵尸/精英抽法术点数预算（`ceil(基础点数 × Power × 当次倍率)`）、击杀能量结算（能量 += `Power`）与僵尸星星颜色分档。
- **合成产物法强自动推断**：如果合成产物**没有显式设定法强**（代码未给 `Power` 赋值，且 JSON 中未写 `"power"` 字段，`HasExplicitPower == false`），其 `Power` 自动按配方推断：
  - 公式：`产物 Power = 各原料有效 Power 的乘积 × 原料数量对应的倍率`；倍率直接复用抽取序号倍率规则（`ZombieSpellRollModule.GetCostMultiplier(null, 原料数 - 1)`），即 **2 个原料 ×1.5、3 个原料 ×2.25、4 个原料 ×3.375**……（默认步进 1.5 累乘）。
  - 若某原料本身也是未显式设定法强的合成产物，先递归推断该原料的法强（带环状配方保护），再参与乘积。
  - 显式设定的产物法强不会被覆盖：只要代码给 `Power` 赋过值，或 JSON 显式写了 `"power"`（哪怕写的是 `"power": 1.0`），`HasExplicitPower` 即为 `true`，始终按设定值算。
  - 自动维护时机：`SpellFusion.RegisterRecipe / UnregisterRecipe / RemoveRecipesByOwner / ClearAllRecipes`、`MagicSpellCatalog.Register`、`MagicContentLoader.LoadJson` 后自动调用 `SpellFusion.RefreshInferredPowers()`；非显式设定的产物在配方移除后回退默认 `1.0`。可用 `SpellFusion.ComputeInferredPower(resultSpellId)` 按配方直接计算推断值，`resultDef.SetInferredPower(v)` 写入不标显式。
- `SpellDefinition.FusionOnly`（JSON `"fusionOnly"`，默认 `false`）：标记「仅能通过特殊机制（如合成）获得」；即使已解锁也不会在选卡候选池出现，`MagicProfileStore.TryToggleLoadout` 也会拒绝直接选入。
- `SpellDefinition.Weight`（JSON `"weight"`，浮点，默认 `1.0`）：法术默认抽取权重，与僵尸/精英法术表条目 `ZombieSpellPoolEntry.Weight` **同时存在、共同生效**（见 6.6 节）。
- **「综合」派系**：`SpellFusion.EnsureSchool()` 幂等注册 `SchoolId = "comprehensive"`、`Name = "综合"` 的派系（Id 常量 `SpellFusion.SchoolId`）。浏览页遵循「未遇到过该派系法术不显示」；产物一旦合成会自动 `MagicProfileStore.GrantUnlock` 加入已解锁图鉴（写入 `GrantedSpells` 持久保存），但在浏览页仍保持 `FusionOnly` 不能直接选入。第三方手动 `OnModUnloading` 时 `SpellFusion` 配方由 `OnAnyModUnloading` 按 `OwnerId` 自动清理。

注册配方（材料至少 2 个；注册后自动把产物设为 `SchoolId = "comprehensive"` 与 `FusionOnly = true`）：

```csharp
using MagicEdition.Spells;

// A + B -> R（Unordered 默认 false 参数 Ordered=false：相邻即可，顺序不限）
SpellFusion.RegisterRecipe("my_mod:fusion_result", "my_mod:mat_a", "my_mod:mat_b");
// 或完整参数：Id、材料列表、产物 Id、是否严格顺序匹配
SpellFusion.RegisterRecipe("my_mod:ord_recipe", new[] { "my_mod:a", "my_mod:b", "my_mod:c" }, "my_mod:r2", theOrdered: true);
```

两种触发方式均按最终规则实现：

1. **方式一：同一对象绑定多个法术合成**（`EnableOnBinding` 默认 true）
   - 只针对 `SpellBindings` 绑定到**植物/僵尸等世界实体**（`RawTarget != null`）身上的法术集合；玩家本人已选法术不参与。
   - `SpellBindings.BindingAdded` 只把棋盘标脏，`SpellFusion.Tick(board)` 在安全时机检查：某配方材料多重集齐备时移除原料绑定、替换为产物绑定（继承首个原料 Options；产物为主动法术走 `BindActive`，被动法术走 `Bind`），每个目标每轮上限 8 次防死循环，产物自动授予图鉴解锁。不同实体之间不会跨对象凑材料。
2. **方式二：选卡页相邻紧贴合成**（`EnableOnLoadout` 默认 true）
   - 选卡页提供类似原版的「候选卡池 + 已选槽位顺序条」：法术卡右上角显示已选序号 `1..6`，底部筛选栏右侧显示 6 个已选槽位（按选择顺序排列），点击某槽位即取消该位置法术（不提供拖动/排序按钮，玩家自行取消后按目标顺序重选来调整相邻关系）。
   - **选择阶段不执行合成、也不显示合成结果**：存档 `BattleLoadout` 始终保留玩家原始选择与顺序，方便反复调整。
   - **进游戏后的运行时可用列表才合成**（`MagicLevelLoadout.GetAvailableSpellIds` 经 `SpellFusion.BuildRuntimeLoadout` 折算）：从左到右扫描连续相邻片段（材料数多者优先），命中配方则该段全部填为产物 Id——**产物重复占据原材料的多个槽位（返回列表长度严格不变，不释放空位）**；不相邻不合成。释放法术页与 `IsAvailable` / 释放前校验都使用这份运行时列表（释放页按运行时槽位顺序与重复项绘制卡片）。

### 6.6 精英/僵尸抽取法术子模块（`ZombieSpellRollModule`）

位于 `MagicLib/Gameplay/ZombieSpellRollModule.cs`（namespace `MagicEdition.Gameplay`），不修改全局僵尸原型定义，只对 `elite_waves` 出怪钩子命中的**当前这只僵尸实例**生效：

- **自动挂载**：模块 `Initialize()` / 关卡开始 / `Tick` 时幂等反射查找 `EliteWaves.EliteWavesPostSpawnHooks` 并 `Register`，卸载时自动 `Dispose` 注销。
- **法术表与双权重**：`rule.Spells` 为 `List<ZombieSpellPoolEntry> { SpellId, Weight }`；法术表权重 `Weight`（默认 1）与法术定义自带默认权重 `SpellDefinition.Weight`（JSON `"weight"`，默认 1）**同时存在**：条目有效权重 = `SpellDefinition.Weight × ZombieSpellPoolEntry.Weight`（两者默认都为 1，因此互不干扰、完全向后兼容；条目默认权重未指定即为 1 时自然等于法术默认权重）。任一项为 `0`（或负数/NaN）则该条目有效权重为 0，不参与当次权重随机。同 Id 多条法术表条目先合并条目权重；同一只僵尸**不允许重复抽中同一个法术**。可用 `ZombieSpellRollModule.GetEffectiveWeight(entry)` 查询某条目的有效权重。
- **链式概率数组**：`rule.Probabilities` 默认 `{1, 0.5, 0.2, 0.1, 0.1}`，每一项可单独调整（如改成 `0.5, 0.25`）。**必须上一次抽中才抽下一次**：第 i 次判定未中（或 `p <= 0`）立即停止后续全部抽取，因此 `p1` 调成 `0.5` 且第 1 次未中时该怪就是 **0 个法术**。`MaxDraws` 默认最多 5 个（且不超过概率数组长度）。
- **第 N 个法术精英点数倍率（系统 1 专用，默认累乘）**：第 1 个抽中时费用倍率为 `1`，第 2 个默认乘 `1.5`，第 3 个在已乘基础上再乘 `1.5`（即基础费用的 `2.25` 倍），第 4、5 个默认依次为 `3.375`、`5.0625`。`rule.CostStepMultiplier`（默认 `1.5`）可调整这个累乘步进；`rule.CostMultipliers`（`float[]`）可按抽取序号**逐项覆盖**最终倍率（索引 0 对应第 1 个，`0` 表示该次免费），数组未覆盖到的序号回退为 `CostStepMultiplier^i` 的累乘值。倍率同时作用于候选预算筛选与命中后的真扣点数（`ceil(basePoints × Power × 当次倍率)`）；`CostStepMultiplier` / `CostMultipliers` 均支持三档逐字段合并。系统 2 不考虑精英点数，倍率对其无效。可用 `ZombieSpellRollModule.GetCostMultiplier(rule, drawIndex)` 查询某次抽取的倍率。
- **三档优先级（逐字段合并）**：**关卡单独设置（最高：自定义关卡 Id `SetCustomLevelRule` > 冒险关号 `SetLevelRule` > 游戏模式 `SetGameModeRule`）> 原型/精英单独设置（较高：`SetArchetypeRule` > 初始原型 > 原版基础类型 `SetVanillaZombieRule`）> 全局默认（最低：`SetGlobalRule`）**。`null` 字段向低层回退；`Spells` 显式设为空列表表示本层禁止抽法术。
- **系统 1（真扣预算）**：基础点数取当前原型 `ZombiePoints`（普通新僵尸）或 `ElitePoints`（精英）或原版动态点数；容量为 `elite_waves` 传入的本波剩余精英预算池 `RemainingBudget`。每次概率判定通过后，先筛出「未抽中 + 当次费用 `ceil(basePoints × Power × 当次抽取倍率)` 不超出剩余容量」的候选，**为空（所有法术都不满足）则立即停止后续抽取并保留当前已抽到的配置**，否则按权重抽 1 个并累计当次费用，钩子返回值把这笔费用从当前波剩余预算中**真扣**。
- **合成冲突过滤（`rule.AvoidFusionDrawConflicts`，默认 `true`，支持三档合并）**：根据 `SpellFusion` 已注册配方，在同一只怪本次抽取链（已抽到的法术列表）中过滤候选——①若某配方的产物 `ResultSpellId` 已被本次抽取抽中，则不再抽该配方的任何材料法术（如已抽中产物 F，A+B→F，则跳过 A 和 B）；②若候选法术 C 本身是某配方产物，且该配方的全部材料（按多重集匹配）已经包含在本次已抽中的法术里（即 C 现在就能合成出来），则不直接抽 C。两者满足其一即跳过该候选；若因此无候选则按原规则停止并保留已抽结果。设 `AvoidFusionDrawConflicts = false` 可关闭该限制。开发者也可直接调用 `ZombieSpellRollModule.IsFusionDrawBlocked(candidate, drawnSoFar)` 查询。
- **系统 2（不考虑精英点数）**：`SystemKind == 2`（含系统 1 下非预定动态怪）直接按「链式概率 + 权重 + 不重复」临时抽取，不校验容量、不扣除预算（钩子恒返回 0）。
- **僵尸施法挂载与费用**：抽中的法术以僵尸为 `EntityCaster`（`ExplicitFaction = Zombie`）按 `CastIntervalTicks`（默认 180 tick）定时 `SpellSystem.TryCast` 释放；僵尸死亡/失效后自动清理调度项。**模块不豁免任何费用**，完全按法术自身的 `Cost` 设计结算——例如配置 `SunCost(25)` 且棋盘阳光足够时会真实扣除阳光并施放，阳光不足则施放失败；开发者也可自定义 `SpellCost` 实现扣能量、扣资源或不消耗等任意规则。

```csharp
using MagicEdition.Gameplay;

ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule {
    Probabilities = new float[] { 1f, 0.2f, 0.05f },
    MaxDraws = 3,
    // 可选：第2个起累乘步进默认 1.5；也可逐项覆盖（未覆盖项仍按步进累乘）
    // CostStepMultiplier = 1.5f,
    // CostMultipliers = new float[] { 1f, 1.5f, 2.25f },
    Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry("my_mod:z_fire", 10f), new ZombieSpellPoolEntry("my_mod:z_ice", 3f) }
});
// 关卡覆盖（优先级最高）：本关第 1 次概率调为 0.5、第 2 次调为 0.25
ZombieSpellRollModule.SetLevelRule(5, new ZombieSpellRollRule { Probabilities = new float[] { 0.5f, 0.25f } });
```

### 6.7 派系法术能量（内容侧 `MagicFactionEnergy`）

位于内容工程 `Gameplay/MagicFactionEnergy.cs`（`MagicEdition.dll`，namespace `MagicEdition.Gameplay`），在 `MagicMod.OnModLoaded` 初始化、`OnModUnloading` 卸载清理内存订阅：

- **能量类型与自动注册**：每个派系对应一份 `float` 能量。所有已注册派系（`SpellSchoolRegistry.All()`，含后续新注册的派系）会自动在能量表中注册 0 值条目；查询未知派系 `GetEnergy(id)` 也会自动建池返回 0。`comprehensive`（综合）本身不建能量池。
- **击杀获取**：订阅 `ModLevelEventApi.ZombieDied`。被杀死的僵尸若持有某派系法术，则每个法术为该派系贡献 `Power`（法强）的能量（同一只僵尸有多个同派系法术时累加，例如两个火系 `Power=1.2/0.8` 共加 `2.0`）。非正数、NaN 或无穷的 `Power` 不产生能量。“持有法术”取自 `ZombieSpellRollModule.GetHeldSpells(board, zombie)`（包含抽取挂载的法术槽位与 `SpellBindings` 绑定到该僵尸身上的有效法术，按 Id 去重）。
- **综合法术递归追溯**：`SchoolId == comprehensive` 的法术不直接给综合池加能量，而是查找其 `ResultSpellId` 对应的第一个合成配方（`SpellFusion`），沿 `Materials` 递归：原料仍是综合法术就继续向上追溯原料，直到取得所有底层非综合派系。**去重后每个底层派系各获得一次该综合法术的 `Power`**（例如 A火+B水→中级综合，中级综合+C土→顶级综合 Power 2.4，击杀持有顶级综合的僵尸：火、水、土各 +2.4）。带环状配方访问保护；找不到配方或追不到非综合原料时不产生能量。可用 `MagicFactionEnergy.ResolveEnergyFactions(spell)` 查询解析结果。
- **查询与消耗 API**：每个方法同时提供不带 `board` 的便捷重载（默认作用于 `ActiveBoard` 当前活动棋盘）与显式指定棋盘的 `(object board, ...)` 重载：`GetEnergy([board,] schoolId)`、`GetAllEnergies([board])`、`GetRegisteredFactions([board])`、`AddEnergy([board,] schoolId, amount)`、`TrySpendEnergy([board,] schoolId, amount)`（余额不足不扣）、`ResetEnergy([board])`，以及 `SetActiveBoard(board)` 与变化事件 `event Action<string, float> EnergyChanged`（参数为派系 Id 与变化后的值）。纯计算接口 `ComputeKillRewards(spells)` 与直接结算接口 `GrantKillRewards([board,] spells)` / `NotifyZombieDied(board, zombie)` 也可供自定义触发使用。
- **关卡内保存，不进档案**：能量按棋盘（关卡）隔离保存于内存，并实时写入该棋盘的 Board KV `magic.faction_energy.v1`（`ModSaveApi`），随原版 `Board.SaveToFile` 的 MOD 存档段一起落盘、读档时随 `ModSavePersistence.ApplyLoaded` 回到棋盘。新开/重开关卡触发 `LevelStarted` 时本关能量从 0 开始；读取关卡存档触发 `LevelLoaded` 时自动从 Board KV 恢复本关能量。不同关卡的能量互不干扰，**不写 `MagicProfileStore` 档案、不生成任何全局能量 json 文件**（旧版 `magic_faction_energy.json` 已废弃不再读写）。也可手动调用 `SaveBoard(board)` / `LoadBoard(board)` 或 `ExportBoardJson` / `RestoreFromJson` 序列化。

### 6.8 僵尸法术星星渲染（支持库侧 `ZombieSpellStarRenderer`）

位于 `MagicLib/Gameplay/ZombieSpellStarRenderer.cs`（`MagicLib.dll`，namespace `MagicEdition.Gameplay`），随 `MagicGameplay.BindEvents/UnbindEvents` 自动初始化与卸载：

- **绘制位置与数量**：通过 `ModWorldRenderOrderApi` 在 `ModWorldRenderLayer.Top` 层绘制。对每个存活且持有法术的僵尸（`GetHeldSpells`），在其**动画视觉左上角**（`ModVisualBoundsApi` 左上点）绘制小五角星（外接半径 5 像素），**有几个法术画几颗**，每行 6 颗、行列间距 11 像素。无持有法术的僵尸不画。
- **颜色按法术法强 `Power` 分档**：

| 法强区间 | 颜色 | RGB |
| --- | --- | --- |
| `[0, 1)`（含 0 与负数） | 灰色 | `(152, 152, 160)` |
| `[1, 2)` | 白色 | `(245, 245, 245)` |
| `[2, 3)` | 绿色 | `(80, 225, 85)` |
| `[3, 4)` | 黄色 | `(255, 222, 60)` |
| `[4, +∞)` | 红色 | `(238, 62, 58)` |

- **库配置开关（默认开启）**：在 `ModConfigRegistry` 注册 Toggle 按钮「渲染僵尸法术星星」（Id `zombie_spell_stars_render`，默认开），出现在游戏内 MOD 菜单的 `magic_edition` 配置页中，点击可关闭/开启星星渲染并持久化到 `mod_config.ini`。代码侧也可通过 `ZombieSpellStarRenderer.RenderEnabled` / `SetRenderEnabled(bool)` 控制；`GetStarColor(power)` 与 `BuildMarkers(board)` 为纯查询接口，可独立复用或断言。

### 6.9 设计文档「普通僵尸」内容侧实现（`MagicNormalZombieContent`）

位于内容工程 `Gameplay/MagicNormalZombieContent.cs`（`MagicEdition.dll`，namespace `MagicEdition.Gameplay`），在 `MagicMod.OnModLoaded` 中初始化、`OnModUnloading` 中回收；完全基于宿主既有 `ModZombieBehaviour` / `ModContentRegistry` / `ModStatusRegistry` / `SpellBindings` API，**无需修改宿主 MOD 系统与魔法版 API**。

- **1/3 临界锁血与 idle 3s**：原版 `Zombie.UpdateDamageStates` 的断头阈值为本体血量 `< mBodyMaxHealth / 3`（整数除法）；本体在 `OnTakeDamage` 中一旦本次伤害将到达或跌破该阈值，即取消整次伤害（不触发原版断头/死亡动画），把血量锁为 `mBodyMaxHealth / 3`，`StopEating`、`mVelX=0` 并播放 `anim_idle`。宿主逻辑频率为 `TodLibConstants.TICKS_PER_SECOND = 100`，发呆 **300 ticks（3s）**内所有伤害被取消、位置与血量锁定；3s 后清锁并交回原版伤害管线（`ModZombieDamageApi.Damage` → `TakeBodyDamage` → `PlayDeathAnim` → `UpdateDeath` → `DieNoLoot`），按原版机制播放死亡动画并结算掉战利品/亡语/派系能量。**临界发呆剩余 ticks 与定身 X 经 `ModSaveApi.SetEntityData/GetEntityData` 写入僵尸实体 KV `magic_edition:critical_stun.v1`，随关卡存档 MOD 段保存/还原**，读档重建僵尸时 `OnSpawn` 从 KV 恢复，状态结束或死亡时删除 KV。仅调整了 `MagicLib/Gameplay/MagicSelfTest.cs` A04–A06 的断言范围（改为只检查数据驱动法术，避免与内容侧代码注册法术混淆）。
- **本体与精英怪**：原版普通僵尸注册 `NormalZombieBehaviour`；精英1（点数 1、淡紫 `206,166,255`、血量 `270→370`、继承本体特性）与精英2（点数 2、深橙 `232,118,42`、断手后速度 ×4、继承本体特性）；另注册召唤专用原型（普通僵尸/小鬼/精英，出怪权重 0）。精英1/2 的 `ZombieWeight=1000`、`ElitePoints=1/2` 参与系统 1/2 精英点数筛选，并通过 `EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id)` 注册为全局兜底允许精英，**所有未单独指定精英白名单的关卡均可出这两种精英怪**（`Shutdown` 时按 Owner 清理）。
- **关联法术与合成**：`尸界唤生`（亡灵，亡语召唤非精英普通僵尸，墓碑钻出特效）、`小鬼闹市`（亡灵，每 300 ticks 召唤非精英小鬼，血量百分比跟随召唤者，消耗自身 10% 当前血量）、`僵尸闹市`（综合，尸界唤生 + 小鬼闹市合成，亡语召唤可能为精英的普通僵尸，定时召唤同小鬼闹市）、`点火`（火，啃咬中的植物着火，每 100 ticks 扣 15% 当前血量、持续 3s、最多 3 次、已着火不重复触发）。植物着火状态 Id `magic_edition:ignite_burn` 注册于 `ModStatusRegistry`。
- **自检**：`Gameplay/MagicNormalZombieContentSelfTest.cs` 提供 NZ01–NZ07，覆盖非临界穿透、临界锁血 90/270、发呆期 1800 伤害免疫、实体 KV 存档与读档恢复、300 ticks 后交接原版死亡动画并清理 KV、法术/配方/状态/原型注册，以及两种精英进入全局兜底允许池；无头自检合计 272 passed / 0 failed。

### 6.10 全关卡僵尸/精英点数倍率（内容侧 `MagicPointMultiplierContent`）

位于 `Gameplay/MagicPointMultiplierContent.cs`（`MagicEdition.dll`），完全基于宿主 `ModConfigRegistry` 与 `ModLevelRegistry.RegisterPointMultipliers` API，**不修改宿主 MOD 系统或 MagicLib**。

- **菜单调整与持久化**：在游戏 MOD 菜单（F9 / modMenu）→ 魔法版（`magic_edition`）→ 配置段提供两个 Choice 配置项，点击循环切换，自动写入 `Mods/magic_edition/mod_config.ini`：
  - `magic_global_zombie_points_multiplier`（「全关卡僵尸点数倍率」）：选项 `1/2/3/4/5/6/8/10/12/20`，**默认 6**。
  - `magic_global_elite_points_multiplier`（「全关卡精英点数倍率(独立)」）：选项 `0/0.5/1/1.5/2/3/4/6/8`，**默认 2**。
- **倍率语义（与宿主/elite_waves 一致）**：Z 缩放每波僵尸点数预算；`elite_waves` 系统1先用已乘 Z 的波次点数按比例算出 `rawElitePoints`，再乘 E，故**相对原版波预算的精英总预算倍率 = Z × E**（默认 `6 × 2 = 12`），E 是相对「缩放后僵尸点」的独立倍率。
- **全关卡覆盖**：宿主倍率键不支持通配符，而解析顺序为「自定义关卡 Id > `pvz:adventure:<1..50>` > `pvz:mode:<GameMode>`」。本模块统一为所有 `GameMode` 枚举键、冒险/QuickPlay 1–50 关号键、`ModLevelRegistry.AllLevels` 全部自定义关卡 Id（含其它 MOD 关卡）注册 `priority = 100` 的倍率，并在 `LevelStarted` 时补齐当前棋盘精确键与新注册自定义关卡 Id；卸载时清除本 MOD 全部倍率项并解除事件订阅。
- **生效时机**：普通僵尸波预算在关卡 `InitLevel` → `PickZombieWaves` 时规划，菜单改动对**后续进入或重开的关卡**完整生效（同时刷新当前棋盘缓存的倍率字段）。「我是僵尸」模式精英系统本身由 `elite_waves` 排除。
- **自检**：`Gameplay/MagicPointMultiplierSelfTest.cs` 提供 PM01–PM04（配置项默认值、全关卡上下文解析与 effectiveElite=12、优先级覆盖、清理与重应用）。无头 `--mod-verify` 下启动不预写全局倍率表，自检结束清空注册项，避免干扰宿主点数倍率单测；正常游戏启动立即按菜单值全局生效。

### 6.11 卸载与热重载

`MagicMod.OnModUnloading` 清空运行时、UI、自动施法、拦截器、反应、注册表与资源；
`ModEvents.ModUnloading` 按 Owner 清理其他 MOD 注册的拦截器、反应规则、法术定义、
自动施法、事件订阅、VFX 样式、行为脚本与 locale 表。

---

## 7. 验证与边界

- 自检为无头反射夹具，覆盖真实 Cast / tick / 状态 / 反应 / 伤害 / 存档段读写 /
  运行态 JSON 往返；画面渲染效果需在真实关卡中确认。
- 图形化效果图编辑器未提供；效果图以 JSON 手写、程序生成或往返序列化使用。
- `Channelled` / `Projectile` 生命周期有完整状态机与效果接入；`PredicateCaster` 与
  法术 AI 策略提供 API 与自检覆盖，未内置完整游戏 AI 行为树。
- 游戏内法术内容需由开发者自行配置（`spells.json` 或 C# 注册）；历史示例可从
  `Backup/ExampleSpells/` 取回。
- 状态数值公式与 `on_apply / on_expire` 钩子由宿主 `ModStatusRegistry` 支持；
  纯 JSON 的植物/僵尸/子弹命令式行为仍建议在 C# Behaviour 子类中实现。
