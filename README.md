# 魔法版 · 法术系统 Mod（magic_edition）

PlantsVsZombies.NET 的数据驱动法术系统 MOD。仓库分为两部分：

- **`MagicLib`（库，不含任何具体内容）**：法术定义/实例、四轴施法谱系、查询语言、效果图、
  释放预览、资源/属性公式、拦截器、元素反应、自动施法与对象绑定、图鉴与法术书 UI、
  跨关卡进度存档等通用 API。
- **`MagicEdition`（改版核心，具体内容）**：内置注册 16 个派系（含独立天气派系）及对应的卡槽按钮/默认法术图绘制，
  提供 `spells.json` / `loc.json` 数据入口与 MOD 生命周期接线。**当前不内置任何示例法术**，
  由开发者自行加入；历史 18 个示例法术完整备份在 `Backup/ExampleSpells/`。

运行需要 PlantsVsZombies.NET 宿主（.NET 10，提供 `LAWN.dll` / `LAWN.exe`
与通用 MOD API），本仓库不含宿主源码或原版游戏素材。

---

## 1. 快速开始

### 1.1 安装与构建

目标框架为 .NET 10。安装脚本会刷新 `refs/LAWN.dll`，优先使用 GL 的跨平台程序集。第三方 MOD 若需要共享法术注册表，在 `mod.json` 中添加 `"dependencies": ["magic_edition"]`，按实际情况与原有依赖合并。档案被占用或损坏时本次会话保护原文件，解除占用或恢复备份后重新载入。

请先升级并构建 .NET 10 版 PlantsVsZombies.NET 宿主。不要将新版魔法版安装到 .NET Core 3.1 运行目录。确认新版运行目录中有 `LAWN.exe` 和 `LAWN.dll`。
宿主 DX / GL 构建会自动运行 `tools\ModHooksGen` 注入动态 Hook 桥并生成
`artifacts\mod_hooks_catalog.json`（`--mod-verify` 会执行注入后的动态桥自检）。
在本仓库根目录执行以下命令，选择一种安装范围即可。

```powershell
# 指定宿主根目录，部署到已构建的 DX 和 GL 运行目录
.\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
# 只部署到指定的 DX 运行目录
.\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\net10.0-windows'
```

省略 `-GameRoot` 时，脚本从同级的 `PlantsVsZombies.NET` 等候选目录和当前目录向上探测宿主。
安装目标是每个运行目录下的 `Mods\魔法版`。

**更新时默认保留本地修改。** 脚本用 `.magic-edition-content.json` 记录已部署的文件哈希。
对 `mod.json`、`spells.json`、`loc.json` 和 `art/` 中的发行文件，脚本补齐缺失文件，
更新未改动的旧版本。遇到本地修改，或旧安装没有清单且同名文件内容不同，脚本保留现有文件。
DLL 等构建产物照常更新，目录中的额外文件保留。

确需用发行内容覆盖本地修改时，给安装命令加 `-OverwriteContent`。脚本先将要替换的本地文件
按相对路径备份到 `<运行目录>\MagicEdition-backups\<时间戳和唯一标识>`，校验通过后再覆盖。
在仓库根目录运行 `.\tests\Install.Tests.ps1` 可用临时目录和模拟宿主验证安装、更新和备份。

- `refs/LAWN.dll` 为本机编译引用，已加入 `.gitignore`，不会提交；换机器后重新执行
  `install.ps1` 会自动准备。
- NuGet 依赖 `Newtonsoft.Json 13.0.1` 与 `Lib.Harmony 2.4.3`（兼容保留），均以
  `ExcludeAssets="runtime"` 引用，运行时使用宿主自带版本；当前存档/档案生命周期通过宿主事件接入，不再依赖 Harmony 补丁。
- 可选外观：把 `choose_button_bg.png`（建议 160×52 RGBA）放到
  `<运行目录>/Mods/魔法版/art/images/`，即可替换选卡界面「法术选择」入口按钮的背景；
  未提供时使用紫色金边占位按钮。重启游戏或热重载后生效。

### 1.2 自检

在 DX 宿主运行目录中用 `--mod-verify` 执行无头自检。

```powershell
cd 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\net10.0-windows'
.\LAWN.exe --mod-verify
# 需要验证精英波次联动时，先启用 elite_waves，再运行
.\LAWN.exe --mod-verify --magic-require-elite-waves
```

默认情况下，未加载 `elite_waves` 时相关联动用例标记为 `SKIP`。
加上 `--magic-require-elite-waves` 后，缺少联动模块或钩子会导致自检失败。
魔法版使用隔离的临时档案和 `MagicLib/Tests/Fixtures/` 中的示例法术，正常游戏不会加载这些示例。
请查看本次生成的宿主报告 `mod_verify_report.txt` 和魔法版报告 `Mods\魔法版\magic_selftest_report.txt`。
魔法版自检失败或报告写入失败时，宿主会收到加载错误。

如果其他 MOD 通过 `ZombieTakeDamage` 前置钩子调整伤害，固定数值用例会临时对自建测试僵尸使用原始伤害。
自检结束前会移除临时钩子，单独比较宿主在测试前后和魔法施法时的实际扣血，结果写入报告的
`External damage integration` 行。这个检查假设同种目标受到相同基础伤害时的倍率稳定。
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
- **选择模式**下点击法术按钮切换是否带入（`✓` 标记），也可点击底部槽位移除。
  清空配置后重启仍为空。非玩家可用法术不可选入。
- **释放模式**：单页展示本关已带入的法术，不打开详情。无目标法术点击即释放；
  需要位置或目标的法术进入选点/选目标叠层，实时高亮棋子、实体与范围圈，并显示当前
  不可释放的原因。点击位置/目标释放；右上角「✕ 取消选择」按钮支持触摸/点击，桌面另支持
  右键 / B / Esc 取消。
- 左下角「专属」「排序」弹出菜单提供使用归属筛选与排序（解锁在前、字母正序、专属排序）。
- 法术书打开时暂停棋盘模拟，冷却、引导、延迟效果和自动施法都暂停计时。
  进入手动选点或成功释放后关闭法术书，恢复游戏。
- 关卡内右下角按钮仅在可操作阶段且存在可释放法术时显示；通关奖励界面与不可交互阶段隐藏。

---

## 2. 派系与内容

### 2.1 已注册的 16 个派系

改版核心在 `Gameplay/MagicPresentation.cs` 的 `MagicSchools.RegisterAll()` 中注册下列
派系（顺序即浏览页默认展示顺序），名称/简介/字形可在 `loc.json` 中覆盖；新增派系只需
追加定义或继承 `SpellSchool` 调用 `.Register()`。

| 分组 | 派系 Id | 显示名 |
|---|---|---|
| 四元素 | `earth` / `water` / `fire` / `wind` | 土 / 水 / 火 / 风 |
| 时空 | `time` / `space` | 时间 / 空间 |
| 独立派系 | `flesh` / `plague` / `undead` / `holy_light` | 血肉派系 / 疫病派系 / 亡灵派系 / 圣光派系 |
| 独立派系 | `arcane` / `curse` / `mind` / `thunder` / `physical` | 奥术派系 / 诅咒派系 / 心灵派系 / 雷霆派系 / 物理派系 |
| 天象 | `weather` | 天气派系（酸雨/血雾/阴云等天候法术；酸雨归属此派系） |

**核心 `spells.json` 当前 `spells: []`，不注册任何示例法术**；旧的 18 个示例法术、
自定义植物/格位物品/金币与对应源码均完整备份于 `Backup/ExampleSpells/`，需要时可按
`spells.json` 的 `schemaVersion: 1` 格式加入或复用。

### 2.2 解锁与遭遇

解锁状态由玩家统计与每张法术自己的 `unlock` 条件实时计算，达成后自动解锁，无需消耗货币。
击杀数由 `ModLevelEventApi.ZombieDied` 累计，通关由 `LevelWon` 记录，施法次数由
`SpellCastCompleted` 累计。可用条件工厂见 `MagicUnlockConditions`（`Always` /
`KillZombies` / `ClearLevel` / `Wins` / `CastCount` / `All` / `Any` / 自定义谓词）。

非玩家可用的法术（植物/僵尸/特殊专属）不配置解锁条件，在游戏内遇到并使用后记录于
当前原版玩家档案对应魔法 Profile 的 `EncounteredSpells`（按原版档案 Id 分文件保存，切换档案互不共用）。浏览页据此只渲染「至少遇到过一个该派系法术」的派系。

### 2.3 基础资源、状态与反应

`spells.json` 预置了一组通用引擎基础定义（非示例法术）：1 个资源（魔力，每 5 tick 恢复 1
点，跨关卡保留）、6 种状态（灼烧、中毒、霜冻、诅咒、麻痹、守护）和 3 种反应（融化、超导、
超载，同实体冷却 30~40t，每棋盘每 tick 最多 12 次触发，递归深度上限 4）。开发者可按需
修改或扩充。

战斗时间跟随棋盘的 `UpdateGameObjects`，每完成一次模拟推进一个 tick。选卡和暂停期间的
界面刷新不计入战斗时间，恢复后也不会补算。各资源独立累计回复进度，满值时不积攒额外回复。
只有已完成开局初始化或读档的棋盘才能回写跨关卡资源。

---

## 3. 仓库结构

```text
<仓库根目录>/
├─ mod.json / PlantsVsZombies.NET-MagicEdition.csproj / PlantsVsZombies.NET-MagicEdition.sln / LICENSE / .gitignore / .gitattributes
├─ install.ps1                 构建与部署（-GameRoot 指定宿主）
├─ refs/                       本机编译引用 LAWN.dll（自动准备，不提交）
├─ spells.json                 改版核心数据入口（当前 spells: []）
├─ loc.json                    派系/界面/基础资源状态反应文案（loc key）
├─ art/images/                 可选自绘贴图（选卡入口按钮背景等）
├─ MagicMod.cs                 入口、卸载清理、MOD 事件接线（Board 存档/读档、Profile 生命周期）
├─ Gameplay/                   【改版核心】具体内容
│  └─ MagicPresentation.cs     16 个内置派系定义（含天气派系）、卡槽按钮与默认法术图绘制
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
`statusId`、`resourceId` 与资源公式引用做全量交叉校验。法术还支持 `"power"`（法术强度，默认 1.0）与 `"fusionOnly"`（仅合成获得、禁直接选入），见 6.5 节。状态定义支持 `"polarity"`：`Buff`（增益）、`Debuff`（负面）或 `Neutral`（中性，缺省值）；现有 `burn/poisoned/frostbite/cursed/shocked` 为 `Debuff`，`ward` 为 `Buff`。

### 4.1 成长与公式

每张法术自己定义数值与公式，不依赖全局属性模板，**不设法术升级/等级系统**：

- 已移除法术等级设定（无 `MaxLevel`、`AutoCastLevel`、`SpellCast.Level`、`SpellBindingOptions.Level`，公式中也不再提供 `level` 变量）；所有法术按固定数值或其自身资源/属性公式施放。
- `cost.sunFormula` 定义阳光费用公式（如 `75 * (1 - 0.15)` 或结合 `resource()` 的动态公式）。
- `chargesMax` 设置充能上限，`chargesInitial` 设置初始次数，省略时默认充满。
  界面预检与实际扣费使用相同的可用次数，读档时保留已耗尽的 0 次。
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
  `zombie_in_cell` 为轮询条件。同一施法实例在条件判断或效果执行中不能再次触发自身，
  同步事件链也有嵌套深度和尝试次数上限。

### 4.5 自动施法、行为脚本与形态绑定

- 声明式自动施法：`autocast: { intervalTicks, initialDelayTicks, jitterTicks, maxCasts,
  when, persistId, target }`；`target` 支持 `"plant:owner:content"`、
  `griditem:...`、`coin:...`、`zombie:...`、`projectile:...` 或结构化对象，
  由 `MagicGameplay.SyncDeclarativeAutoCasts` 幂等注册，读档时按实体存档 Id/位置重建。
  `maxCasts` 按同一棋盘、实体和法术累计成功次数。达到上限后，后续扫描不会重新注册，
  可恢复的实体读档后也保留次数。超出 `SpellAutoCastApi.MaxCastsPerTick` 的任务保留原到期时间，
  下次优先处理等待最久的任务。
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
| 法术运行态 | 是（Board KV `magic.runtime.v1`） | 冷却、充能池、活跃/吟唱/休眠 Cast、落点/目标/施法者、原语变量、延迟/周期到期、资源、自动施法代理、对象绑定、僵尸抽取槽位、Zap 蓄能池；保存前由宿主 `ModSaveEvents.BoardSaving` 事件同步 |
| 进度 / 战斗配置 / 解锁统计 | 是（按原版玩家档案 Id 分存 `Documents/userdata/magic_edition_profile_<playerId>.json`） | 每个原版档案独立保存 `BattleLoadout`（最多 6 个）、`HighestClearedLevel`、`ZombiesKilled`、`Wins`、`TotalCasts`、`PersistentResources`、`EncounteredSpells`、`GrantedSpells`；切换原版玩家档案自动切换读写文件；原版删除档案时同步删除对应魔法进度文件；旧全局 `magic_edition_profile.json` 仅迁移给首个实际载入的档案并留 `.migrated` 备份；原子写、坏档降级、未知 Id 清理 |
| 派系法术能量 | **仅关卡内**（棋盘 Board KV `magic.faction_energy.v1`，随关卡存档 MOD 段写入/读回；不进 Profile 档案） | 各非综合派系 `float` 能量；新开/重开关卡清零，`LevelLoaded` 自动从本关存档恢复；`comprehensive` 本身不建池 |
| 僵尸法术星星渲染开关 | 是（`Mods/<ownerId>/mod_config.ini`） | `ModConfigRegistry` Toggle 项 `zombie_spell_stars_render`，默认开 |
| 原版格位物品/金币/作物/棋盘 | 原版负责 | v4 仅追加，不重复写 |
| 临时 VFX / Toast / 瞄准状态 | 否 | 瞬时视觉与 UI 状态 |

**进度档案**先写入同目录的唯一临时文件，刷新并关闭后才替换正式档。保存失败时保留原档。
内容包暂未加载时，档案保留解锁、遭遇记录和出战顺序。缺失的法术暂时隐藏，
注册后恢复到原位置。若期间选满了槽位，以玩家的新选择为准。

**关卡快照**兼容旧的 `magic.runtime.v1` 单值 JSON。按 UTF-8 计算，超过 64 KiB 时分片写入
`magic.runtime.v1.part.0` 等键，逐片回读后再向主键写入版本、片数、总字节数和 SHA-256。
同一 MOD 在一个棋盘上的所有键值合计限 256 KiB，宿主整个 MOD 存档段限 1 MiB。
超过棋盘额度或回读失败时，清除旧快照和未完成的分片，在 `MagicGameplay.LastSnapshotError`
记录原因，原版存档继续。宿主写入总量超限时可能跳过部分键值。读档遇到分片缺失或校验失败时，
跳过该快照并从档案恢复跨关卡资源。

### 5.2 读档顺序

1. 原版 `Board.LoadFromFile` 恢复原生字段、实体、地形、背景与内容 Id 重映射。
2. `ModSavePersistence.ReadSection` 解析 v4；`ApplyLoaded` 依次还原 `ModStatus`、
   格位属性、生效地图、自定义 `ModGridItem` / `ModCoin`，再应用普通/实体 KV 与系统字段。
3. `ModLevelEventApi.LevelLoaded` 触发 `MagicGameplay.OnLevelLoaded`，读取 `magic.runtime.v1`
   并重建 Cast、冷却、充能、资源、自动施法与对象绑定（按实体 SaveId 或自定义物品定义+坐标重定位）；
   诅咒恢复时重订阅事件，不重复扣费。
4. 宿主 `ModSaveEvents.BoardSaving` 事件在 v3/v4 段写入前同步魔法运行态（`MagicGameplay.OnBoardSaving`）；异常只记录日志，不阻塞原版保存。读档完成由 `BoardLoaded` / `LevelLoaded` 通知；玩家档案删除与当前档案切换分别由 `ModProfileEvents.ProfileDeleting` / `ActiveProfileChanged` 驱动。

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

- `SideEffect` 内用 `ctx.PayCost()` 校验并扣除 `Definition.Cost`，组合消耗按实际扣款逐笔回滚。
  持续、周期或永久法术首次生效失败时不进入冷却，也不执行后续周期。
  `InterruptCast` 会退还已付费用，`RemoveCast` 只移除法术。`ValidateSideEffect` 可在执行前无副作用校验。
- `RenderCast` 每帧对活跃施法调用（`IsActive=true`），成功结束后按
  `CastRenderDurationTicks`（默认 24t）继续绘制余辉（`IsAfterglow=true`）；
  辅助方法 `DrawMagicCircle / DrawDefaultMagicCircle / DrawRing / DrawGlow / DrawLine`。
- 抽象 `Spell` 的可选生命周期钩子：`OnChargeStart / OnChannelTick / CanInterrupt /
  OnTick / OnFire / OnExpire / OnInterrupt / OnRemove`。
- 自定义派系继承 `SpellSchool` 并 `.Register()`；`SpellSchoolRegistry` 存实例。
  改版核心内置注册 16 个派系（见 2.1），由 `MagicSchools` 实现；`MagicLib` 自身不注册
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
触发前快照、异常隔离。开启 `PersistAcrossSave` 且带 `PersistId` 的绑定进入 `magic.runtime.v1` 的
`bindings` 段，保存 `CountActiveCasts`，旧档缺少该字段时默认为 `true`。
第三方可用 `SpellBindings.RegisterPersistFactory` 重建委托。**库侧读档安全策略**：快照记录 `RequiresFactory`（原绑定含运行时条件谓词/自定义 CasterFactory/AimFactory/Selector/BeforeCast/AfterCast 时为 true；旧存档缺字段按 true；仅纯标量 Interval 等为 false）。`RestoreSnapshots` 遇到 `RequiresFactory=true` 但工厂尚未注册（或工厂抛异常/返回 null）时**绝不重建丢失委托的无条件绑定**，而是放入延迟队列（`PendingRestoreCount`），在 `RegisterPersistFactory` 后自动补建；工厂选项与快照标量参数由 `ApplySnapshotRuntimeOptions` 合并（快照的 Triggers/IntervalTicks/MaxCasts/ConditionIntervalTicks 等权威）。无自定义委托的纯标量绑定仍可无工厂安全自动重建。`ClearBoard` / `RemoveByOwner` / `UnregisterPersistFactory` / `Shutdown` 会清理相应延迟项。主动法术不能注册被动触发。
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

- `SpellDefinition.Power`（JSON `"power"`，浮点，默认 `1.0`）：法术强度，用于僵尸/精英抽取法术的点数消耗（每个抽中法术原始费用 = 基础点数 × Power，累计后乘总抽取次数倍率并只在最终向上取整，见 6.6）、击杀能量结算（能量 += `Power`）、僵尸星星颜色分档与合成产物法强推断；目前不直接改变伤害、治疗或持续效果数值。
- **合成产物法强自动推断**：如果合成产物**没有显式设定法强**（代码未给 `Power` 赋值，且 JSON 中未写 `"power"` 字段，`HasExplicitPower == false`），其 `Power` 自动按配方推断：
  - 公式：`产物 Power = Σ各原料有效 Power × 原料数量对应的总倍率`，复用抽法术累计法强部分但**不乘基础点数，也不向上取整**，保留浮点结果。倍率由 `ZombieSpellRollModule.GetCostMultiplier(null, 原料数 - 1)` 提供，1~5 个原料默认总倍率为 **1、1、1.5、2、2.5**。例：2 个原料 Power 1.0 + 1.5 → `(1.0+1.5)×1=2.5`。
  - 若某原料本身也是未显式设定法强的合成产物，先递归推断该原料的法强（带环状配方保护），再把各原料有效法强相加后乘总倍率，保留浮点结果。
  - 显式设定的产物法强不会被覆盖：只要代码给 `Power` 赋过值，或 JSON 显式写了 `"power"`（哪怕写的是 `"power": 1.0`），`HasExplicitPower` 即为 `true`，始终按设定值算。
  - 配方和法术定义可按任意顺序注册。`SpellFusion.RefreshInferredPowers()` 自动同步产物派系、直选限制和推断法强。移除最后一条相关配方时恢复原始声明。可用 `SpellFusion.ComputeInferredPower(resultSpellId)` 计算推断值，`resultDef.SetInferredPower(v)` 写入时保留推断标记。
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
   - `SpellBindings.BindingAdded` 标记需要检查的棋盘。`SpellFusion.Tick(board)` 在同一实体上凑齐材料后，先绑定产物，成功后移除原料绑定并解锁图鉴。每个目标每轮最多合成 8 次。
   - 产物继承首个原料的绑定选项，主动法术用 `BindActive`，被动法术用 `Bind`。首个原料可持久化时，产物使用独立的 `magic_edition:fusion:<配方 Id>` 恢复键。
2. **方式二：选卡页相邻紧贴合成**（`EnableOnLoadout` 默认 true）
   - 选卡页提供类似原版的「候选卡池 + 已选槽位顺序条」：法术卡右上角显示已选序号 `1..6`，底部筛选栏右侧显示 6 个已选槽位（按选择顺序排列），点击某槽位即取消该位置法术（不提供拖动/排序按钮，玩家自行取消后按目标顺序重选来调整相邻关系）。
   - **选择阶段不执行合成、也不显示合成结果**：存档 `BattleLoadout` 始终保留玩家原始选择与顺序，方便反复调整。
   - **进游戏后的运行时可用列表才合成**（`MagicLevelLoadout.GetAvailableSpellIds` 经 `SpellFusion.BuildRuntimeLoadout` 折算）：从左到右扫描连续相邻片段（材料数多者优先），命中配方则该段全部填为产物 Id——**产物重复占据原材料的多个槽位（返回列表长度严格不变，不释放空位）**；不相邻不合成。释放法术页与 `IsAvailable` / 释放前校验都使用这份运行时列表（释放页按运行时槽位顺序与重复项绘制卡片）。

### 6.6 精英/僵尸抽取法术子模块（`ZombieSpellRollModule`）

位于 `MagicLib/Gameplay/ZombieSpellRollModule.cs`（namespace `MagicEdition.Gameplay`），不修改全局僵尸原型定义，只对 `elite_waves` 出怪钩子命中的**当前这只僵尸实例**生效：

- **存档与继续游戏**按僵尸的 `SaveId` 恢复法术槽位、释放间隔和剩余等待时间。读档不会重新抽取或扣除预算。旧档没有槽位记录时，从空槽位开始。
- **自动挂载**：模块 `Initialize()` / 关卡开始 / `Tick` 时幂等反射查找 `EliteWaves.EliteWavesPostSpawnHooks` 并 `Register`，卸载时自动 `Dispose` 注销。
- **法术表与双权重**：`rule.Spells` 为 `List<ZombieSpellPoolEntry> { SpellId, Weight }`；法术表权重 `Weight`（默认 1）与法术定义自带默认权重 `SpellDefinition.Weight`（JSON `"weight"`，默认 1）**同时存在**：条目有效权重 = `SpellDefinition.Weight × ZombieSpellPoolEntry.Weight`（两者默认都为 1，因此互不干扰、完全向后兼容；条目默认权重未指定即为 1 时自然等于法术默认权重）。任一项为 `0`（或负数/NaN）则该条目有效权重为 0，不参与当次权重随机。同 Id 多条法术表条目先合并条目权重；同一只僵尸**不允许重复抽中同一个法术**。可用 `ZombieSpellRollModule.GetEffectiveWeight(entry)` 查询某条目的有效权重。
- **链式概率数组**：`rule.Probabilities` 默认 `{1, 0.5, 0.2, 0.1, 0.1}`，每一项可单独调整（如改成 `0.5, 0.25`）。**必须上一次抽中才抽下一次**：第 i 次判定未中（或 `p <= 0`）立即停止后续全部抽取，因此 `p1` 调成 `0.5` 且第 1 次未中时该怪就是 **0 个法术**。`MaxDraws` 默认最多 5 个（且不超过概率数组长度）。
- **总抽取次数倍率（系统 1 专用，默认线性）**：总共抽中 1、2、3、4、5 个法术时，总倍率分别为 `1、1、1.5、2、2.5`；超过 5 个继续每多一个 +0.5。`rule.CostStepMultiplier`（默认 `0.5`，保留旧属性名）是从第 2 个起的线性增量；`rule.CostMultipliers`（`float[]`）可按总抽取数量逐项覆盖总倍率（`0` 表示该总数量下累计费用为 0），未覆盖项回退 `1 + max(0, drawIndex - 1) × CostStepMultiplier`。三档逐字段合并；可用 `ZombieSpellRollModule.GetCostMultiplier(rule, drawIndex)` 查询。
- **系统 1 计费（先累加原始法强费用，再乘总数量倍率，仅最终取整）**：每个抽中法术的原始费用 = `基础点数 × 该法术 Power`；累计费用 = `ceil(基础点数 × ΣPower × Mul(总抽取数量))`。同一组法术无论抽取顺序如何，最终消耗相同；不对单次或中间结果取整。已转化精英以 `ElitePoints` 为基础，容量为 `RemainingBudget + 原精英消耗`，钩子返回 `max(0, 累计费用 − 已扣精英原消耗)` 继续扣精英点数。普通/非精英以 `ZombiePoints` 或原版动态点数为 `basePoints`，容量为独立的 `RemainingZombieBudget`，累计消耗写入 `ZombiePointsSpent` 从僵尸点数扣除，钩子返回0，不占精英点数；当前已有普通/小鬼/路障等仍保持不抽取，只有外部规则显式配置的非精英才走僵尸点数计费。每次试探候选时按「加入该候选后的最终累计费用」与容量比较，超过容量的候选被跳过，候选全买不起才停止；系统 2 两类预算都不看也不扣。
- **三档优先级（逐字段合并）**：**关卡单独设置（最高：自定义关卡 Id `SetCustomLevelRule` > 冒险关号 `SetLevelRule` > 游戏模式 `SetGameModeRule`）> 原型/精英单独设置（较高：`SetArchetypeRule` > 初始原型 > 原版基础类型 `SetVanillaZombieRule`）> 全局默认（最低：`SetGlobalRule`）**。`null` 字段向低层回退；`Spells` 显式设为空列表表示本层禁止抽法术。
- **系统 1 上下文与返回值**：已转化精英以实际扣过的 `ElitePoints` 作为基础点数与 `originalPaid`；普通/未转化非精英以 `ZombiePoints` 或原版点数为 `basePoints`，其消耗记入僵尸点数侧而非精英点数。Power 无效（NaN/∞/负数）按 0 处理；累计费用封顶 `int.MaxValue`。
- **合成冲突过滤（`rule.AvoidFusionDrawConflicts`，默认 `true`，支持三档合并）**：根据 `SpellFusion` 已注册配方，在同一只怪本次抽取链（已抽到的法术列表）中过滤候选——①若某配方的产物 `ResultSpellId` 已被本次抽取抽中，则不再抽该配方的任何材料法术（如已抽中产物 F，A+B→F，则跳过 A 和 B）；②若候选法术 C 本身是某配方产物，且该配方的全部材料（按多重集匹配）已经包含在本次已抽中的法术里（即 C 现在就能合成出来），则不直接抽 C。两者满足其一即跳过该候选；若因此无候选则按原规则停止并保留已抽结果。设 `AvoidFusionDrawConflicts = false` 可关闭该限制。开发者也可直接调用 `ZombieSpellRollModule.IsFusionDrawBlocked(candidate, drawnSoFar)` 查询。
- **系统 2（不考虑精英点数）**：`SystemKind == 2`（含系统 1 下非预定动态怪）直接按「链式概率 + 权重 + 不重复」临时抽取，不校验容量、不扣除预算（钩子恒返回 0）。
- **僵尸施法挂载与费用**：抽中的法术以僵尸为 `EntityCaster`（`ExplicitFaction = Zombie`）按 `CastIntervalTicks`（默认 180 tick）定时 `SpellSystem.TryCast` 释放；僵尸死亡/失效后自动清理调度项。**模块不豁免任何费用**，完全按法术自身的 `Cost` 设计结算——例如配置 `SunCost(25)` 且棋盘阳光足够时会真实扣除阳光并施放，阳光不足则施放失败；开发者也可自定义 `SpellCost` 实现扣能量、扣资源或不消耗等任意规则。

```csharp
using MagicEdition.Gameplay;

ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule {
    Probabilities = new float[] { 1f, 0.2f, 0.05f },
    MaxDraws = 3,
    // 可选：总次数倍率线性增量默认 0.5（1、1、1.5、2、2.5）；也可按总抽取次数逐项覆盖
    // CostStepMultiplier = 1.5f,
    // CostMultipliers = new float[] { 1f, 1f, 1.5f },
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

位于内容工程 `Gameplay/MagicNormalZombieContent.cs`（`MagicEdition.dll`，namespace `MagicEdition.Gameplay`），在 `MagicMod.OnModLoaded` 中初始化、`OnModUnloading` 中回收；基于宿主 `ModZombieBehaviour` / `ModContentRegistry` / `ModStatusRegistry` / `SpellBindings` 及生成僵尸三态精英策略 API（`ModZombieElitePolicy`）。

- **1/3 临界锁血与 idle 3s**：原版 `Zombie.UpdateDamageStates` 的断头阈值为本体血量 `< mBodyMaxHealth / 3`（整数除法）；本体在 `OnTakeDamage` 中一旦本次伤害将到达或跌破该阈值，即取消整次伤害（不触发原版断头/死亡动画），把血量锁为 `mBodyMaxHealth / 3`，`StopEating`、`mVelX=0` 并播放 `anim_idle`。宿主逻辑频率为 `TodLibConstants.TICKS_PER_SECOND = 100`，发呆 **300 ticks（3s）**内所有伤害被取消、位置与血量锁定；3s 后清锁并交回原版伤害管线（`ModZombieDamageApi.Damage` → `TakeBodyDamage` → `PlayDeathAnim` → `UpdateDeath` → `DieNoLoot`），按原版机制播放死亡动画并结算掉战利品/亡语/派系能量。**临界发呆剩余 ticks 与定身 X 经 `ModSaveApi.SetEntityData/GetEntityData` 写入僵尸实体 KV `magic_edition:critical_stun.v1`，随关卡存档 MOD 段保存/还原**，读档重建僵尸时 `OnSpawn` 从 KV 恢复，状态结束或死亡时删除 KV。仅调整了 `MagicLib/Gameplay/MagicSelfTest.cs` A04–A06 的断言范围（改为只检查数据驱动法术，避免与内容侧代码注册法术混淆）。
- **本体与精英怪**：原版普通僵尸注册 `NormalZombieBehaviour`；精英1（点数 1、淡紫 `206,166,255`、血量 `270→370`、继承本体特性）与精英2（点数 2、深橙 `232,118,42`、断手后速度 ×4、继承本体特性）；另注册召唤专用普通/精英原型（出怪权重 0），**不再注册小鬼专用原型 `normal_zombie_imp_summoned`**。**召唤小鬼直接生成原版 `ZombieType.ZOMBIE_IMP`，不套任何自定义 `Behaviour`，因此没有 1/3 临界锁血与死亡呆立特性**，并以 `ModZombieElitePolicy.MustNotBeElite` 保证必为非精英；普通僵尸、精英1/2 与召唤普通/精英仍保留该特性。精英1/2 的 `ZombieWeight=1000`、`ElitePoints=1/2` 参与系统 1/2 精英点数筛选，并通过 `EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id)` 注册为全局兜底允许精英，**所有未单独指定精英白名单的关卡均可出这两种精英怪**（`Shutdown` 时按 Owner 清理）。
- **普通僵尸不抽取法术；精英法术随机抽取**：内容初始化时不注册全局默认法术池，并将原版普通僵尸 `ZOMBIE_NORMAL`、原版小鬼 `ZOMBIE_IMP`、召唤专用普通/精英原型的随机抽取规则显式设为空列表；普通出怪僵尸经过 `elite_waves` PostSpawn 钩子时不会获得随机法术或法术星星。**精英1/精英2 不再在 `Behaviour.OnSpawn` 固定绑定法术**，而是各自配置 `ZombieSpellRollModule` 随机抽取规则，两池不共用：精英1 池 = `尸界唤生` + `小鬼闹市`，精英2 池 = `点火`；`僵尸闹市` 永不进入抽取池（只能选择页合成）。概率/权重/不重复/费用倍率全部走 lib 默认规则（默认链式概率 `{1, 0.5, 0.2, 0.1, 0.1}`，精英1 必中 1 个、50% 再抽中第 2 个；精英2 必中 `点火`）；费用按 `ceil(基础点数 × ΣPower × 总抽取数量倍率)` 计；精英以 ElitePoints 为基础扣精英点数，法强越高消耗越高。抽中后的法术经 `ZombieSpellRollModule.RegisterSpellAttachment` 按各自语义动态绑定（`尸界唤生` 亡语召唤原版普通僵尸、`小鬼闹市` 定时 600 ticks 召唤原版小鬼、`点火` 啃咬条件轮询最多 3 次），绑定施法者使用 `BoundRawCaster` 在死亡后仍保留原始僵尸引用，保证亡语取回原行列。`GetHeldSpells`、派系能量与 `ZombieSpellStarRenderer` 头顶法术星星均按实际抽中结果生效。
- **关联法术与合成**：`尸界唤生`（亡灵，法强 1.0，亡语召唤原版非精英普通僵尸，墓碑/地面出土动画）、`小鬼闹市`（亡灵，法强 **1.5**，每 **600 ticks** 直接召唤原版非精英小鬼，血量百分比跟随召唤者，消耗自身 10% 当前血量）、`僵尸闹市`（综合，**不显式设置法强**，登记配方后由合成推断 `(1.0 + 1.5) × 2原料总倍率1 = **2.5**`（不取整）；尸界唤生 + 小鬼闹市合成，**绑定合成与选择页合成都启用**：同一僵尸同时持有两材料时合成为僵尸闹市，合并触发器 `Death | Interval(600t)` 并移除两原料绑定；效果：**亡语**触发时**必召唤精英怪2**（原版普通僵尸基底 + 召唤选项精英库只含 `magic_edition:normal_zombie_elite2`、权重 1、精英概率 100%，满血墓碑出土）；**每 600 ticks 定时触发**时**必召唤非精英的原版普通僵尸**（原版 `ZOMBIE_NORMAL` + `ModZombieElitePolicy.MustNotBeElite`，满血墓碑出土））、`点火`（火，法强 1.2，啃咬中的植物着火，每 100 ticks 扣 15% 当前血量、持续 3s、最多 3 次、已着火不重复触发）。植物着火状态 Id `magic_edition:ignite_burn` 注册于 `ModStatusRegistry`。召唤使用的三态精英策略为 `ModZombieElitePolicy`，或宿主新扩展选项 `ModVanillaZombieSpawnOptions`（自定义精英库/每项权重/精英概率，见宿主 `docs/LEVEL_SPAWN_API.md` §9；`ModContentRegistry.SpawnVanillaZombieAt/SpawnVanillaZombie` 的 options 重载，内容侧 `SummonVanillaAt(..., ModVanillaZombieSpawnOptions)` 封装）。**召唤落点按动画脚底位置**：由宿主 `ModVisualBoundsApi.TryGetZombieAnimationFoot` 取僵尸身体重动画所有可见轨道贴图包围盒的底部中心 `(CenterX, Bottom)`（逻辑屏），换算回设计像素后决定行列与水平落点，不再使用实体 `mPosX/mPosY/mRow`；`NormalZombieBehaviour.OnUpdate` 每帧缓存存活时脚底位置，亡语时重动画已移除则使用最后存活帧缓存；召唤出的僵尸在 `RiseFromGrave` 后按其自身重动画脚底 CenterX 与目标脚底 X 对齐。**读档恢复绑定**：4 个法术的 `SpellBindings.RegisterPersistFactory` 在 `RegisterRolledSpellAttachments`（内容初始化）时即预注册完整选项（Triggers/IntervalTicks/ConditionIntervalTicks=10/MaxCasts/Conditions/AimFactory/BeforeCast/BoundRawCaster），不再只在首次 BindSpell 时注册；否则新进程读档时 `RestoreSnapshots` 找不到工厂会回退为无条件选项，导致点火不啃咬也每 10 ticks 施放并耗尽 3 次 MaxCasts 后被移除、植物永不着火。`SpellLogger.Warn` 同时落盘 `%TEMP%\\magic_runtime_diag.log`；`MagicGameplay.OnUpdateFrame` 各子系统逐个 try/catch 隔离，单个异常不再阻断后续绑定轮询/合成。
- **定时召唤间隔 600t 与墓碑/地面出土（含 3 处隐藏 bug 修复）**：
  - 小鬼闹市与僵尸闹市的定时召唤间隔（含绑定后首次触发延时）统一为 `ImpSummonIntervalTicks = 600` ticks（6s，原版逻辑 100t/s）。
  - 所有法术召唤物在 `SpawnZombieAt` 后统一调用原版 `Zombie.RiseFromGrave(col, row)`，进入 `PHASE_RISING_FROM_GRAVE`（默认 150t，`mAltitude=-200` 渐升出土，附泥土粒子与墓碑隆隆音效），而非直接出现在地面。
  - 修复亡语落点掉到第 0 列：死亡僵尸 `SpellTarget.IsValid=false`，原绑定 caster 退化为 `NullCaster` 导致瞄点丢失；现通过 `SpellBindingOptions.AimFactory = BuildBindingAim`（读档恢复的 `RegisterPersistFactory` 同步带上）直接从 `Bound` 持有的原始僵尸 `mRow/mPosX` 换算行列，`FindRawZombie` 不再强制要求 `IsValid`。
  - 修复 `僵尸闹市` 亡语召唤物只有 1 血：旧代码误传 `followHealthPercent=true, percent=0f` 被算成 `Max(1, 0)`；现亡语分支满血召唤（`followHealthPercent: false`），并在 `SummonAt` 增加 `percent > 0f` 保护。
  - 修复亡语被 10% 当前血量费用卡死：本体已死亡（无存活有效 caster 目标）时 `CanAfford`/`TryPay` 对当前血量百分比费用豁免通过（应付 0），定时召唤存活时仍正常扣血；读档持久化绑定同样保留上述瞄点与回调。
- **植物着火动态特效**：状态本身保留暖橙 Tint 便于辨识，同时注册世界空间顶层绘制回调（`ModWorldRenderOrderApi` localId `plant_burn_fx`，命名空间 Id `magic_edition:plant_burn_fx`，`Shutdown` 注销）。每帧对持有着火状态的植物（包围盒优先 `ModVisualBoundsApi.GetEntityBounds`，回退 `mX/mY` 转换）绘制两层暖色呼吸光晕、左/中/右三簇三层配色（外焰红橙、中焰亮橙、内焰淡黄）的泪滴形火苗（随逻辑 tick 正弦摇摆与闪烁）以及 4 颗周期上飘淡出的火星；状态移除或燃烧结束即自动消失，纯视觉不落存档。
- **关卡预览/UI 僵尸法术隔离（修复“一进关卡 1行1列 直接召唤僵尸”）**：
  - 根因链：关卡预览（`CutScene` 街头预告）通过 `AddZombieInRow(type, 0, ZOMBIE_WAVE_CUTSCENE=-2)` 生成真实僵尸对象（`mRow` 恒为 0、`mPosX` 在草坪右侧外），并调用 `ApplyZombieArchetype` 触发 `OnSpawn` 绑定法术；同时 `elite_waves.OnZombieAdded` 未排除 `mFromWave=-2/-3`（UI 展示僵尸），会对预览怪做系统2随机转化并触发 PostSpawn 钩子挂上抽到的法术。预览期间 `ModEvents.UpdateFrame` 照常推进 `SpellBindings.Tick` / `ZombieSpellRollModule.Tick`；预览结束时原版 `RemoveCutsceneZombies` 又对所有预览怪统一 `DieNoLoot(false)`，派发 `ZombieDied` 触发亡语。亡语瞄点在 `mRow=0`、x 超出草坪时 `OriginOf` 未检查 `Aim.Valid`（`SpellAimPoint.None` 的 Row/Col 默认是 0）便回退 `(0,0)`，于是进关卡瞬间在 **1行1列** 钻出召唤僵尸；同时预览怪清理还会虚增派系能量与档案击杀数。
  - 隔离措施：非实战判断放在**宿主 MOD API `ModWaveApi.IsNonGameplayZombie(object)`**（识别 `mFromWave=-2` 关卡预览 / `-3` UI 展示，不含 `-1` 调试刷怪；配套 `GetZombieFromWave` / `IsCutscenePreviewZombie` / `IsUiDisplayZombie` 及 `ModZombieEventArgs`/`ModZombieView`/`ModZombieContext.IsNonGameplayZombie` 便捷属性），不再挂在 `MagicGameplay` 上。`SpellBindings`（拒绝绑定、Tick 清理预览绑定、忽略其事件触发）、`ZombieSpellRollModule`（不抽法术挂接、Tick 跳过清理）、`MagicGameplay`（不派发 zombie_spawned/zombie_damaged/zombie_died、不计击杀档案）、`MagicFactionEnergy`（不发派系能量）、`ZombieSpellStarRenderer`（预览怪头顶不画法术星星）及 `MagicNormalZombieContent` 本体/精英 Behaviour 全部通过该 MOD API 跳过非实战僵尸。
  - **预览转化保留**：`elite_waves`（宿主内置 MOD）对预览/UI 僵尸在 `MayBeElite`/`MustBeElite` 下仍按预览路径做精英转化（转化是故意的，用于提供精英外观预览；不消耗系统1队列/预算；`MustNotBeElite` 跳过预览转化），但 `RunPostSpawnHooks` 对非实战僵尸直接跳过，不触发挂法术等玩法后处理。
  - 瞄点兜底加固：`OriginOf` 仅在 `Aim.Valid` 时采用瞄点行列；raw 僵尸在草坪右侧外时回退最右列而非第 0 列；既无 caster 位置又无有效瞄点时返回 `Valid=false`，`SummonAt` 直接取消召唤，绝不落到 `(0,0)`。
- **自检**：`Gameplay/MagicNormalZombieContentSelfTest.cs` 提供 NZ01–NZ14（NZ01–NZ07 覆盖临界锁血 90/270、发呆期伤害免疫、实体 KV 存档/读档恢复、300t 后交回原版死亡并清 KV、法术/配方/状态/4 个原型注册、两种精英全局兜底允许；NZ08 验证精英1/2 随机抽取规则（精英1 抽 3、精英2 抽 2、候选池排除 `僵尸闹市`、系统 1 预算为 0 时仍完整抽取）、`OnSpawn` 不再固定绑定、定时召唤间隔仍为 600t；NZ09/NZ09b 验证死亡僵尸瞄点解析为原 `(3,4)` 而非第 0 列、召唤物进入原版出土阶段 150t；NZ10 验证燃烧植物特效列表、火苗多边形与状态移除清理；NZ11 验证预览/UI 僵尸全链路隔离且模拟预览清理死亡不召唤；NZ12 验证无 caster 且 `Aim.None` 时取消召唤不落到 `(0,0)`；NZ06b 验证召唤小鬼为原版 `ZOMBIE_IMP`、无自定义原型/`Behaviour`/普通僵尸特性且普通与精英保留特性，并校验 `SpawnVanillaZombieAt` 非精英路径与非法类型拒绝；NZ13 验证普通僵尸/小鬼/召唤原型抽取池为空，普通僵尸经真实 `elite_waves` PostSpawn 钩子不会获得法术或星星，精英1/2 经同一钩子分别随机抽中 3/2 个法术并生成对应 3/2 颗星星、动态绑定触发方式正确、经真实 `SpellFusion.ProcessBoardBindings` 不会被合成为 `僵尸闹市`；NZ14 验证 `MayBeElite=0/MustBeElite=1/MustNotBeElite=2` 枚举、事件参数默认值与可写、`OnSpawning` 订阅/释放）。`elite_waves` 算法自检包含 `ModWaveApi` 识别、`PostSpawnHooks` 拦截与系统2强制精英无视概率并保留基底/行限制断言（26 passed）；宿主 `ModLevelEliteSelfTest` 包含 `ModWaveApi` 非实战识别与三态策略事件传递/回写断言。DX 与 GL `--mod-verify` 宿主总报告均为 **PASS**（MOD 加载 10 成功 / 0 失败，注入动态桥自检通过，宿主 Board/Profile 事件自检 14 passed / 0 failed），魔法版自检 **305 passed / 0 failed**。

### 6.10 全关卡僵尸/精英点数倍率（内容侧 `MagicPointMultiplierContent`）

位于 `Gameplay/MagicPointMultiplierContent.cs`（`MagicEdition.dll`），完全基于宿主 `ModConfigRegistry` 与 `ModLevelRegistry.RegisterPointMultipliers` API，**不修改宿主 MOD 系统或 MagicLib**。

- **菜单调整与持久化**：在游戏 MOD 菜单（F9 / modMenu）→ 魔法版（`magic_edition`）→ 配置段提供两个 Choice 配置项，点击循环切换，自动写入该 MOD 实际目录的 `mod_config.ini`（本仓库部署目录为 `Mods/魔法版/mod_config.ini`；宿主 `ModConfigRegistry` 已改为优先经 `ModLoader.GetModDirectory(ownerId)` 解析实际目录，避免在 `Mods/magic_edition` 生成只含配置文件的幻影目录而被 MOD 加载器误报为损坏 MOD）：
  - `magic_global_zombie_points_multiplier`（「全关卡僵尸点数倍率」）：选项 `1/2/3/4/5/6/8/10/12/20`，**默认 4**。
  - `magic_global_elite_points_multiplier`（「全关卡精英点数倍率(独立)」）：选项 `0/0.5/1/1.5/2/3/4/6/8`，**默认 2**。
- **倍率语义（与宿主/elite_waves 一致）**：Z 缩放每波僵尸点数预算；`elite_waves` 系统1先用已乘 Z 的波次点数按比例算出 `rawElitePoints`，再乘 E，故**相对原版波预算的精英总预算倍率 = Z × E**（默认 `4 × 2 = 8`），E 是相对「缩放后僵尸点」的独立倍率。
- **全关卡覆盖**：宿主倍率键不支持通配符，而解析顺序为「自定义关卡 Id > `pvz:adventure:<1..50>` > `pvz:mode:<GameMode>`」。本模块统一为所有 `GameMode` 枚举键、冒险/QuickPlay 1–50 关号键、`ModLevelRegistry.AllLevels` 全部自定义关卡 Id（含其它 MOD 关卡）注册 `priority = 100` 的倍率，并在 `LevelStarted` 时补齐当前棋盘精确键与新注册自定义关卡 Id；卸载时清除本 MOD 全部倍率项并解除事件订阅。
- **生效时机**：普通僵尸波预算在关卡 `InitLevel` → `PickZombieWaves` 时规划，菜单改动对**后续进入或重开的关卡**完整生效（同时刷新当前棋盘缓存的倍率字段）。「我是僵尸」模式精英系统本身由 `elite_waves` 排除。
- **自检**：`Gameplay/MagicPointMultiplierSelfTest.cs` 提供 PM01–PM04（配置项默认值、全关卡上下文解析与 effectiveElite=8、优先级覆盖、清理与重应用）。无头 `--mod-verify` 下启动不预写全局倍率表，自检结束清空注册项，避免干扰宿主点数倍率单测；正常游戏启动立即按菜单值全局生效。

### 6.11 设计文档「路障僵尸」内容侧实现（`MagicRoadblockZombieContent`）

位于内容工程 `Gameplay/MagicRoadblockZombieContent.cs`（`MagicEdition.dll`，namespace `MagicEdition.Gameplay`），在 `MagicMod.OnModLoaded` 中初始化、`OnModUnloading` 中回收。全部内容通过宿主 `ModZombieBehaviour` / `ModContentRegistry` / `ModStatusRegistry` / `ModWorldRenderOrderApi` 与 MagicLib `SpellBindings` / `SpellFusion` / `ZombieSpellRollModule` 实现，**全部法术只进入抽取池，没有固定绑定**。

- **本体与三只精英**：原版路障 `ZOMBIE_TRAFFIC_CONE` 注册 `RoadblockZombieBehaviour`（本体速度 ×2，基准速度写入实体 KV，重复 `OnSpawn`/读档重建不叠乘）；精英1（点数 **1**、权重 1000、淡灰 tint `200,200,200`、速度 ×1.5、本体 270/帽 370）、精英2（点数 **2**、权重 500、亮白 tint `255,255,255`、速度 ×3、本体 270/帽 370）、精英3（点数 **3**、权重 50、几乎透明 tint alpha **40**、速度 ×8、本体 **540**、帽 **740**）。三只精英均 `BaseZombieType=ZOMBIE_TRAFFIC_CONE`、原生路障帽（`OriginalHelmType=HELMType.HELMTYPE_TRAFFIC_CONE`），并通过 `EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id, Elite3Id)` 注册为全关卡默认允许出怪（`Shutdown` 按 Owner 清理）。
- **法术（全部僵尸被动、无消耗）**：
  - `风行`（风，权重 0.8，法强 1.5）：Interval 20t；倍率 `x = 2^(1 - t/3000)`（`t` = 施法路障入场后的 ticks）；每次刷新对以自身为中心的 3×3 圆形范围（碰撞箱判定、不含自身）内其他僵尸写入风环贡献；多只风行重叠**取最高倍率不叠乘**；受影响僵尸显示风环特效。
  - `呼风`（风，权重 1，法强 1）：Interval 500t、最多 3 次；只影响施法者同行且位于其前方约 1 格宽区域内的其他僵尸，使其前进 1 格（80 设计像素）并播放阵风特效。
  - `呼风速行`（综合，权重 0.5，法强由配方自动推断 `(1.5 + 1.0) × 2原料总倍率1 = 2.5`，不取整）：`风行 + 呼风` 合成产物（绑定合成与选择页合成都启用；`ProductBindingTweaks` 固定 Interval 300t、最多 3 次、`PersistId`）；每次使 3×3 圆内全部僵尸（含自身）前进 1 格并共享本次加速 3s，第 1/2/3 次分别为 3×/2×/1.5×；第 3 次施法后自身直接死亡（先移除自身全部绑定、无视防具与锁血、不触发亡语）。
  - `吹飞`（风，权重 1，法强 2）：条件轮询（10t）检测正在啃咬植物；触发后吹飞被啃植物所在格及同列上下各 1 格（最多 3 株）并播放特效，随后自身获得 `magic_edition:roadblock_chuifei_slow`（速度 ×0.25）且法术失效（MaxCasts=1）；被吹飞植物直接置 `mPlantHealth=0` 与 `mDead=true`，不走 `Plant.Die`、不触发 `PlantDied`。
  - `穿梭`（空间，权重 1，法强 2）：条件轮询检测前方接触植物；触发后越过该植物约 45px，每次越过后 3s（300t）冷却，且梭行因子 ×0.8（可累计，最低 0.05，存实体 KV）；最终速度倍率 = `clamp(max(1, max(风环, 共享)) × 梭行因子, 1, 4)`。
- **抽取池**：路障本体原版类型规则为空列表（不抽）；精英1 池 = `风行` + `呼风`，精英2 池 = `穿梭`，精英3 池 = `吹飞`；`呼风速行` 不进池（仅合成）。全部走默认链式概率与费用倍率；抽中后由 `ZombieSpellRollModule.RegisterSpellAttachment` 动态绑定（含读档持久化工厂预注册）。
- **状态与特效**：`magic_edition:roadblock_wind_speed`（Target Zombie、Duration 30t、Refresh、`SpeedMultiplierResolver=EvaluateSpeedFactor`）统一承载风环与共享加速（取最高不叠乘）；`magic_edition:roadblock_chuifei_slow`（速度 ×0.25）承载吹飞减速。世界空间顶层回调 `roadblock_wind_fx` 绘制风环（双层椭圆弧 + 顶部小风旋线，随 tick 旋转）与阵风特效，纯视觉不落存档。
- **伴随的宿主 / MagicLib 扩展**：宿主 `ModZombieArchetypeDefinition.TintA`（默认 255）→ `Zombie.mModTintA`，`DrawReanim` 按 `mModTintA/255` 乘 alpha 实现真半透明；原生防具支持 `HELMType_TRAFFIC_CONE`（`ApplyNativeArmorOnArchetype` 在 `mHelmMaxHealth != OriginalHelmHealth` 时重置帽血量，`RestoreNativeArmorAfterLoad` / `ApplyNativeArmorVisuals` / `MaintainNativeArmorVisuals` 支持 CONE1/2/3 与 `anim_cone`/`anim_hair` 轨道）；MagicLib `SpellFusionRecipe.ProductBindingTweaks` 在 `ProcessBoardBindings` 创建产物绑定前调整选项。
- **自检**：`Gameplay/MagicRoadblockZombieContentSelfTest.cs` 提供 RB01–RB11（原型数值/点数/权重/倍速/血量/透明 alpha/默认允许池；五法术属性；抽取池与点数消费；本体 ×2 速去重；精英3 原型应用；风行范围/取最高/衰减/到期/风环；呼风范围与次数；吹飞三株/不触发 `PlantDied`/减速/失效；穿梭越车/冷却/梭行因子；合成产物 300t×3 次与自杀不触发亡语；真实 `elite_waves` PostSpawn 随机抽取绑定与法术星星数）。DX 与 GL `--mod-verify` 均 PASS，魔法版自检 **305 passed, 0 failed**。

### 6.12 卸载与热重载

`MagicMod.OnModUnloading` 清空运行时、UI、自动施法、拦截器、反应、注册表与资源；
`ModEvents.ModUnloading` 按 Owner 清理其他 MOD 注册的拦截器、反应规则、法术定义、
自动施法、事件订阅、VFX 样式、行为脚本与 locale 表。

---

## 7. 验证与边界

- 自检为无头反射夹具，覆盖真实 Cast / tick / 状态 / 反应 / 伤害 / 存档段读写 /
  运行态 JSON 往返；画面渲染效果需在真实关卡中确认。
- 图形化效果图编辑器未提供；效果图以 JSON 手写、程序生成或往返序列化使用。
- `Channelled` 从施法时刻起计算引导时间。`Projectile` 最后一步最多移动到落点或目标中心。
  `lifecycle.durationTicks` 可设置最长飞行时间，默认 3600 tick。
- `PredicateCaster` 与法术 AI 策略提供 API 与自检覆盖，未内置完整游戏 AI 行为树。
- 游戏内法术内容需由开发者自行配置（`spells.json` 或 C# 注册）；历史示例可从
  `Backup/ExampleSpells/` 取回。
- 状态数值公式与 `on_apply / on_expire` 钩子由宿主 `ModStatusRegistry` 支持；
  纯 JSON 的植物/僵尸/子弹命令式行为仍建议在 C# Behaviour 子类中实现。

## 性能测试

星标性能测试先构建魔法版，再执行以下命令。额外的 `--stress` 会在 250 只僵尸、750 个法术绑定下连续核验 10,000 轮。探针在临时目录运行，输出每次构建标记的中位耗时、P95、分配字节数和标记清单。

~~~powershell
$hostDir = (Resolve-Path ..\PlantsVsZombies.NET-MOD\DotNETPvZ_GL_PC\bin\Release\net10.0).Path
$out = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
dotnet build .\tests\MarkerBench -c Release "-p:GameDir=$hostDir" -o $out
dotnet exec --runtimeconfig "$hostDir\LAWN.runtimeconfig.json" "$out\MagicAuditProbe.dll" --stress
~~~
