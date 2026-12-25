# 魔法版 · 法术系统 Mod（magic_edition）

PlantsVsZombies.NET 的数据驱动法术系统 MOD：提供 18 个法术、8 个学派、图鉴与法术书界面、
元素反应、自动施法、对象绑定与跨关卡进度存档，并通过 JSON 与 C# API 支持第三方扩展。

本仓库只包含 MOD 自身源码、配置与自绘贴图；运行需要 PlantsVsZombies.NET 宿主
（.NET Core 3.1，提供 `LAWN.dll` / `LAWN.exe` 与通用 MOD API），不含宿主源码或原版游戏素材。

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

当前结果：`--mod-verify` PASS，`--magic-selftest` **230 passed, 0 failed**。
报告输出至 `mod_verify_report.txt` 与 `Mods\魔法版\magic_selftest_report.txt`。
内容加载有错误时会在启动时自动弹出诊断面板，也可用 **F8** 手动开关。

### 1.3 游戏内操作

| 场景 | 入口 | 行为 |
|---|---|---|
| 局外 | **B** 键或菜单「魔法版 · 法术图鉴」 | 浏览模式：查看全部法术、解锁条件与进度 |
| 选卡界面 | 模仿者按钮正下方的「法术选择」 | 选择模式：最多选 6 个已解锁法术带入本关 |
| 关卡内 | 右下角「释放法术」按钮或 **B** 键 | 释放模式：点击法术直接释放或进入选点/选目标 |

- **浏览模式**：顶部一排学派卡槽可横向滑动，点击筛选该学派；左侧法术网格连续纵向滚动；
  右侧详情显示大图、名称、学派、介绍、消耗、冷却、目标类型与解锁进度。未解锁法术显示
  `?` 占位，不泄露名称、图片与介绍。
- **选择模式**：点击法术按钮切换是否带入（`✓` 标记），配置保存在进度存档。非玩家可用
  法术不可选入。
- **释放模式**：单页展示本关已带入的法术，不打开详情。无目标法术（如阳光雨）点击即释放；
  需要位置或目标的法术进入选点/选目标叠层，实时高亮棋子、实体与范围圈，并显示当前
  不可释放的原因。点击位置/目标释放；右上角「✕ 取消选择」按钮支持触摸/点击，桌面另支持
  右键 / B / Esc 取消。
- 左下角「专属」「排序」弹出菜单提供使用归属筛选与排序（解锁在前、字母正序、专属排序）。
- 法术书打开时暂停游戏；进入手动选点/选目标叠层或成功释放后关闭法术书，恢复游戏。
- 关卡内右下角按钮仅在可操作阶段且存在可释放法术时显示；通关奖励界面与不可交互阶段隐藏。

---

## 2. 内容与解锁

### 2.1 解锁条件

解锁状态由玩家统计与每张法术自己的 `unlock` 条件实时计算，达成后自动解锁，无需消耗货币。
击杀数由 `ModLevelEventApi.ZombieDied` 累计，通关由 `LevelWon` 记录，施法次数由
`SpellCastCompleted` 累计。

| 条件 | 法术 |
|---|---|
| 初始解锁 | 火球术、毒雾术、冰墙术、冰霜新星、阳光雨、血祭 |
| 累计击杀 10 | 尖刺陷阱 |
| 累计击杀 15 | 点金术 |
| 累计击杀 20 | 法术汲取 |
| 累计击杀 25 | 唤灵墓碑 |
| 累计击杀 30 | 诅咒术 |
| 累计击杀 60 | 陨石术 |
| 通关第 2 关 | 净化术 |
| 通关第 3 关 | 闪电链 |
| 通关第 4 关 | 召唤阵 |
| 通关第 6 关 | 奥术充能 |

非玩家可用的法术（植物/僵尸/特殊专属）不配置解锁条件，在游戏内遇到并使用后自动解锁，
记录于 Profile 的 `EncounteredSpells`。

### 2.2 法术一览

| 法术 | 目标 | 生命周期 / 轨迹 | 归属 | 消耗 | 效果 |
|---|---|---|---|---|---|
| 火球术 | PointAndEntity | 延迟 20t → 瞬时 | Location | 阳光 150 / CD 120t | AoE `48×(1+0.25×level)`，灼烧 |
| 毒雾术 | Point | Duration `300×(1+0.25×max(0,level-1))` / 25t | Location | 阳光 175 / CD 180t | 区域中毒 DoT + 减速 |
| 冰墙术 | Point | Instant / 永久局内 | Location | 阳光 50 / CD 80t | 自定义格位物品；占格互斥、挡种植；僵尸贴墙冰缚并磨损冰墙；可净化/摧毁 |
| 尖刺陷阱 | Point | Triggered 休眠 / OnFire | Location | 充能 1（池 2）/ CD 40t | 僵尸入格触发 `46×(1+0.25×level)`，触发一次耗尽 |
| 陨石术 | PointAndEntity | CastTime 120t | Caster | 阳光 250 / CD 300t | 吟唱可被打断并退款；大 AoE + 2 层灼烧 + 落点坑洞 |
| 召唤阵 | Point | Repeating 100t×3 | Location | 充能 1（池 3）/ CD 60t | 每次生成 `magic_edition:summoned_zombie` |
| 阳光雨 | None（全局） | Duration 200t / 20t | Board | 免费 / CD 360t | 随机格生成自定义阳光投影 `sun_drop` |
| 血祭 | Entity（自身） | 瞬时 | Target | 生命 20% / CD 60t | 两阶段非致命抽血；伤害 = 实际支付生命 × 2，取最近敌方目标 |
| 诅咒术 | Entity | Duration 250t / 25t | Target | 阳光 100 / CD 220t | 易伤 +25%；受击按 35% 伤害周期反弹附近另一敌人 |
| 闪电链 | Entity（最近目标） | 瞬时 / 链式 | Caster | 阳光 200 / CD 120t | 最多 4 跳、每跳 `34×(1+0.25×level)` 伤害 + 麻痹 |
| 法术汲取 | Entity（本行敌方子弹） | 瞬时 | Location | 阳光 75 / CD 90t | `And(Projectile fromZombie, Row aim)` 吸收并生成阳光投影 |
| 点金术 | Entity（Coin 半径） | 瞬时 | Location | 阳光 100 / CD 45t | 收集范围内原版与自定义金币 |
| 净化术 | Entity（GridItem 半径） | 瞬时 | Location | 阳光 125 / CD 90t | 移除范围内自定义/原版格位物品 |
| 冰霜新星 | PointAndEntity | 瞬时 AoE | Location | 阳光 `75×(1-0.15×level)` / CD 80t | 范围冰伤 + 霜冻 |
| 奥术充能 | PointAndEntity | Charged（3 层） | Location | 每次 30 魔力 / CD 20t | 满 3 层按锁定落点/目标自动释放 3 发 |
| 唤灵墓碑 | Point | 放置格位物品 | Location | 阳光 125 / CD 120t | 放置传送门墓碑 |
| 法师向日葵 | 自动施法 300t | — | Caster | 免费 | 自定义植物；每 300t(±30 抖动) 阳光不足或本行无敌人时施放「阳光爆发」(+50 阳光) |
| 传送门墓碑 | 自动施法 400t×3 | — | Location | 无 | 自定义格位物品；每 400t 自位置出 1 僵尸，3 次后自毁 |

隐藏载体法术：阳光爆发（植物专属）、传送门召唤（特殊专属）。

### 2.3 状态与元素反应

- 六种状态：灼烧、中毒、霜冻、诅咒、麻痹、守护；另有仅运行时生效的冰缚 `ice_bind`。
- 三种反应：融化（火 + 冰 → 32 伤害）、超导（冰 + 雷 → 22 连锁）、超载（火 + 雷 → 42 爆发）。
  同实体规则冷却 30~40t，每棋盘每 tick 最多 12 次触发，递归深度上限 4。

---

## 3. 仓库结构

```text
<仓库根目录>/
├─ mod.json / MagicEdition.csproj / LICENSE / .gitignore / .gitattributes
├─ install.ps1                 构建与部署（-GameRoot 指定宿主）
├─ refs/                       本机编译引用 LAWN.dll（自动准备，不提交）
├─ spells.json                 数据驱动内容：资源、状态、反应、法术、内容与附件
├─ loc.json                    法术/状态/资源/反应文案（loc key）
├─ art/images/ice_wall.png     冰墙自绘贴图
├─ MagicMod.cs                 入口、卸载清理、Board.SaveToFile 保存前快照补丁
├─ Spells/                     法术系统公开 API（供第三方扩展）
│  ├─ SpellTypes.cs            定义/实例/释放者/目标/属性/上下文/公式
│  ├─ SpellTargets.cs          SpellTarget 广义实体联合、SpellCaster、选择器、SpellBoard
│  ├─ SpellAbstraction.cs      代码法术 Spell、抽象学派 SpellSchool、渲染上下文
│  ├─ SpellPreview.cs          释放预览范围圈与受影响圈样式及绘制
│  ├─ SpellAttachments.cs      形态级法术绑定表
│  ├─ SpellBindings.cs         通用对象绑定服务
│  ├─ SpellEffects.cs          效果基类与全部内置效果
│  ├─ SpellCosts.cs            消耗两阶段与全部内置消耗
│  ├─ SpellSystem.cs           主流程、状态机、tick 管线、事件、冷却/充能
│  ├─ SpellQuery.cs            可组合可序列化查询语言
│  ├─ SpellRelease.cs / SpellBindings.cs  释放规则与对象绑定
│  ├─ EffectGraph.cs           效果图节点与 JSON 解析/序列化
│  ├─ JsonBehaviour.cs         植物/僵尸/子弹纯 JSON 行为脚本
│  ├─ ResourcesStatsFormula.cs 通用资源、StatSystem、公式求值器
│  ├─ SpellInterceptors.cs     六阶段拦截器管线
│  ├─ SpellReactions.cs        元素标签/反应规则/防风暴
│  ├─ SpellCurseEffect.cs      诅咒持续效果
│  ├─ AutoCastAndPolicies.cs   自动施法、节流、AI 策略、Director
│  ├─ SpellPresentation.cs     学派注册/按钮与默认图渲染委托、图片定义、解锁条件
│  ├─ MagicContentLoader.cs / MagicCatalog.cs  JSON 加载/注册表/本地化
│  └─ OwnedSpellEvent.cs       按 Owner 退订的事件槽
└─ Gameplay/                   魔法版内容与表现
   ├─ MagicContent.cs          自定义植物/僵尸原型/格位物品/金币/冰缚状态
   ├─ MagicGameplay.cs         生命周期、tick、打断、反应联动、进度、运行态存读档
   ├─ MagicLevelLoadout.cs     按关卡号/棋盘实例配置法术规则
   ├─ MagicProfile.cs          跨关卡/重启的进度存档
   ├─ MagicPresentation.cs     内置 8 学派按钮/默认图与每张法术的图像
   ├─ MagicInput.cs            解锁/带入/消耗校验、无目标直放、选点/选目标入口
   ├─ MagicUI.cs               三模式图鉴、选点叠层、世界覆盖层与释放按钮
   ├─ MagicDiagnosticsUi.cs    内容加载诊断面板（F8）
   ├─ MagicSelfTest.cs / MagicSelfTestUi.cs  自检用例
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
`statusId`、`resourceId` 与资源公式引用做全量交叉校验。

### 4.1 成长与公式

每张法术自己定义成长与数值，不依赖全局属性模板：

- `SpellCast.Level` 由 `TryCast` 裁剪到 `1..MaxLevel` 并随运行态存档保存；公式可直接用 `level`。
- `cost.sunFormula` 定义阳光费用公式（如冰霜新星 `75 * (1 - 0.15 * level)`）。
- `lifecycle.durationFormula` 定义持续时长公式（如毒雾 `300 * (1 + 0.25 * max(0, level - 1))`）。
- 效果图节点 `amount` / `duration` / `radius` 支持公式字符串，默认逐目标求值
  （`perTarget: false` 可恢复共享值）。
- `SpellFormula` 白名单递归下降，支持 `+ - * / % ^`、比较、逻辑 `&& || !`、
  `if(cond,a,b)`、`sign(x)`、`min/max/abs/floor/ceil/round/clamp/sqrt/lerp`，
  以及 `stat/var/query/random/resource/resourceMax/res`、`target.*`、`level`、`pi/e`；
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
  level, when, persistId, target }`；`target` 支持 `"plant:owner:content"`、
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
| 法术运行态 | 是（Board KV `magic.runtime.v1`） | 冷却、充能池、活跃/吟唱/休眠 Cast、等级、落点/目标/施法者、原语变量、延迟/周期到期、资源、自动施法代理、对象绑定、Zap 蓄能池；保存前由 Harmony 前缀同步 |
| 进度 / 战斗配置 / 解锁统计 | 是（Profile 级 `Documents/userdata/magic_edition_profile.json`） | `BattleLoadout`（最多 6 个）、`HighestClearedLevel`、`ZombiesKilled`、`Wins`、`TotalCasts`、`PersistentResources`、`EncounteredSpells`；原子写、坏档降级、未知 Id 清理 |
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

### 6.1 代码法术与学派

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
- 自定义学派继承 `SpellSchool` 并 `.Register()`；`SpellSchoolRegistry` 存实例，
  内置 8 学派（奥术/火焰/冰霜/自然/光辉/通灵/咒术/雷霆）由 `BuiltinSpellSchool` 实现。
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
  冰墙与传送门墓碑的 `WorldZOrder` 同为 `BeforePlants`。
- 可组合查询与效果图的详细接口见 `Spells/SpellQuery.cs`、`Spells/EffectGraph.cs`、
  `Spells/SpellTargets.cs`，零额外依赖即可在宿主 MOD 环境中引用。

### 6.5 卸载与热重载

`MagicMod.OnModUnloading` 清空运行时、UI、自动施法、拦截器、反应、注册表与资源；
`ModEvents.ModUnloading` 按 Owner 清理其他 MOD 注册的拦截器、反应规则、法术定义、
自动施法、事件订阅、VFX 样式、行为脚本与 locale 表。

---

## 7. 验证与边界

- 自检为无头反射夹具，覆盖真实 Cast / tick / 状态 / 反应 / 伤害 / 存档段读写 /
  运行态 JSON 往返；画面渲染效果需在真实关卡中确认。
- 图形化效果图编辑器未提供；效果图以 JSON 手写、程序生成或往返序列化使用。
- `Channelled` / `Projectile` 生命周期有完整状态机与效果接入，内置示例法术未单独配置；
  `PredicateCaster` 与法术 AI 策略提供 API 与自检覆盖，未内置完整游戏 AI 行为树。
- 状态数值公式与 `on_apply / on_expire` 钩子由宿主 `ModStatusRegistry` 支持；
  纯 JSON 的植物/僵尸/子弹命令式行为仍建议在 C# Behaviour 子类中实现。
