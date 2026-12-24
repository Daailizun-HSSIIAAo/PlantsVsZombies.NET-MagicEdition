# 魔法版 · 法术系统 Mod（magic_edition）

> 独立 MOD 项目。运行需要 PlantsVsZombies.NET 宿主（.NET Core 3.1，
> 提供 `LAWN.dll` / `LAWN.exe` 与通用 MOD API）。
> 本仓库只包含魔法版 MOD 自身源码、配置与自绘贴图，不包含宿主源码或原版游戏素材。

## 1. 快速使用（独立仓库）

前置：已有一份可正常运行的 PlantsVsZombies.NET 宿主（例如 `D:\PlantsVsZombies.NET`），
且已构建出 `DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1\LAWN.exe` / `LAWN.dll`。

```powershell
# 在本仓库根目录执行：自动从宿主复制 LAWN.dll 到 refs/，构建并部署到 DX / GL 的
# bin\Release\netcoreapp3.1\Mods\魔法版
.\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
# 省略 -GameRoot 时会自动探测同级目录的 PlantsVsZombies.NET

# 无头全套自检（宿主执行目录内执行；模组自检 + 引擎存档 v4 自检 + 原有全部自检）
cd 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1'
.\LAWN.exe --mod-verify
.\LAWN.exe --magic-selftest
# 退出码 0；报告：
#   mod_verify_report.txt
#   Mods\魔法版\magic_selftest_report.txt
```

`refs/LAWN.dll` 只是本机编译引用，已加入 `.gitignore`，**不要提交**；换机器后重新执行
`install.ps1` 会自动准备。NuGet 依赖 `Newtonsoft.Json 13.0.1` 与 `Lib.Harmony 2.4.3`
均以 `ExcludeAssets="runtime"` 引用，运行时使用宿主自带版本，不会重复打包。

游戏中：

- **旧版局内底部法术快捷栏已取消**。局内右下角保留一个「释放法术」按钮；**B** 键或菜单「魔法版 · 法术图鉴」也可打开/关闭界面。
- **三种模式**：`浏览 / 选择 / 释放`。游戏外（主菜单/无棋盘）打开默认是**浏览模式**；关卡内打开默认是**释放模式**（标题栏可切换浏览）；在选卡界面点「法术选择」进入**选择模式**。
- **浏览模式**：图鉴泥板背景，顶部一排学派卡槽可横向滑动；下方左侧是小游戏风格法术按钮（上框图片、下条名字），法术按钮网格**连续纵向滑动**（无翻页箭头/页码）；右侧厚框羊皮纸式图鉴详情显示大图、名称、学派、介绍、消耗、冷却、解锁条件/进度，文字区域可滚动阅读。图片由法术自己设置，未设置则用所属学派注册的默认图像；详情大图可单独设置，未设置继承按钮图。
- **选择模式**：在选卡界面的**模仿者按钮正下方**新增「法术选择」入口（背景图待提供，见 §8）；进入后最多选 **6** 个已解锁法术带入本关。点击法术按钮切换是否带入（`✓` 标记），右栏同步显示说明；已选上限/未解锁会提示原因。配置保存在进度存档并在关卡中作为释放模式的可用法术。
- **释放模式**：不再分左右两栏，法术按钮网格占满整宽；点击法术按钮**不显示图鉴详情**。无目标法术（如阳光雨）点击即直接释放；需要位置或目标的法术关闭图鉴进入**手动选点/选目标界面**：移动/触摸高亮格子/最近植物/僵尸/格位物品/金币/子弹，点击位置或目标释放；右上角有触摸友好的大号「✕ 取消选择」按钮，Android 无需右键；桌面另支持右键/B/Esc 取消。界面同时预览范围圈、命中目标圈与当前不可释放原因。成功后给冷却并按规则扣费。主动法术点击释放，被动法术由自动施法/触发管线执行，主动法术不允许注册为自动施法。
- **取消奥术参悟**：不再有领悟货币、点数卡组、参悟解锁或消耗领悟升阶。每张法术通过 `unlock` 定义自己的解锁条件；内置包括初始解锁、累计击杀 N 只僵尸、通关第 N 关（记录最高通关关卡）；框架还提供通关次数、施法次数、任意自定义谓词与 All/Any 组合。未解锁法术在浏览/选择中只显示灰化占位（`?`），不泄露名称、图片与介绍，只在右侧显示解锁任务和当前进度；达成后自动解锁，无需消耗任何资源。
- 世界覆盖层仍以轻量程序绘制：毒雾区域、休眠尖刺陷阱、召唤阵、陨石吟唱、延迟火球、弹体与临时 VFX；界面主题为图鉴泥板/羊皮纸（无额外美术文件也可运行）。
- **普通僵尸不渲染修复（保留铁门游泳动画）**：PlantZombiePlus 的 `zombie.reanim` 覆盖完整保留；根因是 raw XML 重动画在 `AtlasResources` 就绪前构建时把 `IMAGE_REANIM_ZOMBIE_*` 解析成 null 并永久缓存。现已在 `Reanimation.GetTransformAtTime` 首次采样时延迟 `ReanimatorTransform.ExtractImages()`，并停止提前失败查询，普通僵尸与铁门游泳轨道均能正常显示；详见 `Mods/Samples/PlantZombiePlus/README.md`。

## 2. 目录结构

```text
<本仓库根目录>/
├─ mod.json / MagicEdition.csproj / LICENSE / .gitignore
├─ refs/                  本机编译引用 LAWN.dll（由 install.ps1 准备，不提交）
├─ loc.json               法术/状态/资源/反应文案（loc key）
├─ spells.json            数据驱动内容：资源、状态、反应、18 个法术（16 个可见 + 2 个自动施法载体）
├─ install.ps1            本地构建+部署（-GameRoot 指定宿主目录，部署到 DX/GL）
├─ art/images/ice_wall.png 冰墙自绘贴图
├─ MagicMod.cs            入口、卸载清理、Board.SaveToFile 保存前快照补丁
├─ Spells/                法术系统公开 API（供第三方全代码/低代码扩展）
│  ├─ SpellTypes.cs       定义/实例/释放者/目标/属性/上下文/公式...
│  ├─ SpellTargets.cs     SpellTarget 广义实体联合、SpellCaster、选择器、SpellBoard 门面
│  ├─ SpellEffects.cs     效果基类与全部内置效果、区域/召唤/吸收/净化等
│  ├─ SpellCosts.cs       消耗两阶段与全部内置消耗
│  ├─ SpellSystem.cs      主流程、状态机、tick 管线、事件、冷却/充能/Charged 存储
│  ├─ SpellQuery.cs       可组合可序列化查询语言
│  ├─ EffectGraph.cs      效果图节点 + JSON 解析/序列化 + GraphEffect
│  ├─ ResourcesStatsFormula.cs 通用资源、StatSystem、公式求值器
│  ├─ SpellInterceptors.cs 六阶段拦截器管线
│  ├─ SpellReactions.cs   元素标签/反应规则/防风暴
│  ├─ SpellCurseEffect.cs 诅咒持续效果
│  ├─ AutoCastAndPolicies.cs 自动施法、节流、AI 策略、Director
│  ├─ SpellPresentation.cs 学派注册/按钮与默认图渲染委托、法术图片定义、自定义解锁条件
│  ├─ MagicContentLoader.cs / MagicCatalog.cs JSON 加载/注册表/本地化
│  └─ OwnedSpellEvent.cs  按 Owner 退订的事件槽
└─ Gameplay/              具体「魔法版」内容与表现
   ├─ MagicContent.cs     自定义植物/僵尸原型/格位物品/金币/冰缚状态/自动施法工厂
   ├─ MagicRuntime...     （MagicGameplay.cs：生命周期、tick、打断、反应联动、进度、运行态存读档）
   ├─ MagicProfile.cs     跨关卡/重启的进度存档
   ├─ MagicPresentation.cs 内置 8 学派按钮/默认图的程序绘制、每张法术自己的图像
   ├─ MagicInput.cs       解锁/带入/消耗校验、无目标直放、选点/选目标 CastAtHit 入口
   ├─ MagicUI.cs          三模式图鉴界面、顶栏学派横滑、法术纵向连续滚动、厚框可滚详情、拖动内容滚动、五个使用归属筛选、手动选点/目标叠层、白色自动隐藏滚动条、选卡入口、右下释放入口、世界覆盖层
   ├─ MagicSelfTest.cs    主自检（含存档/法术/运行时/UI 核心）
   └─ MagicSelfTestUi.cs  Profile/解锁/选择模式/三模式 UI 自检
```

以下引擎通用扩展位于 **PlantsVsZombies.NET 宿主仓库**的 `DotNETPvZ_Shared/Modding/`（不在本仓库内），本 MOD 通过 `LAWN.dll` 调用：

- `DotNETPvZ_Shared/Modding/ModStatusRegistry.cs`：`ModStatusDefinition.PersistAcrossSave` + 导出/导入。
- `DotNETPvZ_Shared/Modding/ModSavePersistence.cs`：MOD 段 **v4**、状态/自定义物品/金币/格位属性/地图块、实体 KV 支持自定义物品/金币。
- `DotNETPvZ_Shared/Modding/ModWorldExtensionApi.cs`：`ModGridItem.mModData`、`ModCoin.mModData`、`ModGridItemBehaviour.BlocksPlantingAt`、格位属性导出/导入。
- `DotNETPvZ_Shared/Modding/ModMapRegistry.cs`：生效地图 Id 导出/读档重挂接。
- `DotNETPvZ_Shared/Modding/ModNativeWorldApi.cs`：原版格位/硬币/小推车公开句柄门面。
- `DotNETPvZ_Shared/Modding/ModRuntimeSaveSelfTest.cs`：v4 运行时持久化 15 条自检（已加入 `--mod-verify`）。

## 3. 法术内容

### 3.1 示例法术（设计文档第 9 节）

| 法术 | 目标 | 生命周期/轨迹 | 归属 | 消耗 | 效果/实现要点 |
|---|---|---|---|---|---|
| 火球术 | PointAndEntity | 延迟 20t → 瞬时 | Location | 阳光150 / CD120t | AoE `48×(1+0.25×level)`（由该法术自己的公式定义），灼烧；VFX |
| 毒雾术 | Point | Duration `300×(1+0.25×max(0,level-1))` / 25t | Location | 阳光175 / CD180t | 区域中毒 DoT+减速；升阶时长由该法术自己的 `durationFormula` 定义 |
| 冰墙术 | Point | Instant / 永久局内 | Location | 阳光50 / CD80t | 自定义格位物品；占格互斥；挡种植；进入格子的僵尸冰缚并磨损冰墙；可被净化/摧毁 |
| 尖刺陷阱 | Point | Triggered 休眠 / OnFire | Location | 充能1（池2）/ CD40t | 僵尸入格触发 `46×(1+0.25×level)`，触发一次耗尽；新局/新档充能池按定义补满 |
| 陨石术 | PointAndEntity | CastTime 120t | Caster | 阳光250 / CD300t | 吟唱可被打断并退款；完成大 AoE + 2 层灼烧 + 落点坑洞；释放者受伤/死亡打断 |
| 召唤阵 | Point | Repeating 100t×3 | Location | 充能1（池3）/ CD60t | 每次生成 `magic_edition:summoned_zombie`（走 `ModContentRegistry.SpawnZombieAt` 引擎出怪管线） |
| 阳光雨 | None（全局） | Duration 200t / 20t | Board | 免费 / CD360t | 随机格生成自定义阳光投影 `sun_drop`；可收集加阳光 |
| 血祭 | Entity（自身释放者） | 瞬时 | Target | 生命20% / CD60t | 两阶段 HealthCost 不致命抽血；伤害=实际支付生命×2，走最近敌方目标；释放者需存活植物 |
| 诅咒术 | Entity | Duration 250t / 25t | Target | 阳光100 / CD220t | 易伤 +25%；受击记录并按 35% 伤害周期反弹附近另一敌人；到期/驱散/打断退订事件 |
| 闪电链 | Entity（最近目标） | 瞬时 / 链式 | Caster | 阳光200 / CD120t | 最多 4 跳、每跳 34×1.25 伤害 + 麻痹；visited 防环 |
| 法术汲取 | Entity（本行敌方 Projectile） | 瞬时 | Location | 阳光75 / CD90t | Query And(Projectile fromZombie, Row aim)；吸收击杀子弹并生成阳光投影 |
| 点金术 | Entity（Coin 半径） | 瞬时 | Location | 阳光100 / CD45t | 收集范围内原版 Coin（Collect）与自定义 ModCoin（Collect），按定义自动结算 |
| 净化术 | Entity（GridItem 半径） | 瞬时 | Location | 阳光125 / CD90t | 移除范围内自定义/原版格位物品，派发 ObstacleRemoved |
| 法师向日葵 | 自动施法 300t | — | Caster | 免费 | 自定义植物 `ModPlantDefinition`；每300t(±30抖动) 判断阳光<50或本行无敌人→自动施放隐藏法术「阳光爆发」(+50阳光) |
| 传送门墓碑 | 自动施法 400t×3 | — | Location | 无 | 自定义格位物品 `portal_tombstone` + 隐藏法术 `portal_summon`；每400t 自位置出1僵尸，3次后自毁；由「唤灵墓碑」摆放 |

### 3.2 额外内容（覆盖/验收）

- **冰霜新星**：范围冰伤+霜冻，费用由该法术自己的 `sunFormula: "75 * (1 - 0.15 * level)"` 定义（Lv1=63/Lv2=52/Lv3=41）；用于验证本地费用公式与火/冰/雷元素反应。
- **奥术充能**：`Charged` 生命周期；每次耗 30 魔力存 1 层，满 3 层按各自锁定落点/目标自动释放 3 发；验证非阳光通用资源与充能存储持久化。
- **唤灵墓碑**：放置传送门墓碑（额外可施放法术，演示 GridItem 自动施法者）。
- 六种状态：灼烧、中毒、霜冻、诅咒、麻痹、守护；一种仅运行时冰缚状态 `ice_bind`（不持久化）。
- 三种反应：融化（火+冰→32 伤害）、超导（冰+雷→22 连锁）、超载（火+雷→42 爆发）；同实体规则冷却 30~40t、每棋盘每 tick 最多 12 次触发、深度上限 4。

## 4. 设计文档覆盖对照

| 文档章节 | 实现 |
|---|---|
| 1/2 目标、原则、门面 | 公开签名不暴露 internal；`SpellBoard` 门面；`ModNativeWorldApi` 原版桥；所有效果走 `ModZombieDamageApi`/`ModPlantDamageApi`/`ModStatusRegistry`/`ModGridItemApi`/`ModCoinApi`/`ModContentRegistry` |
| 3.1 定义/实例 | `SpellDefinition` + `SpellCast`；同一定义 N 次释放独立实例；运行态字段只在 Cast/运行字典 |
| 3.2 位置与目标解耦 | `SpellAimPoint`（FromHit/FromCell/Normalize）、`SpellTargetingMode` 四模式校验与范围 `CastRangeTiles` |
| 3.3 广义实体联合、选择器、释放者 | `SpellTarget` 支持 Plant/Zombie/Projectile/Coin(原版+自定义)/GridItem(原版+自定义)/LawnMower；`CanDamage/CanStatus/CanKill/CanCollect`；Kill/Collect/Remove 按语义表；`EntityCaster/PredicateCaster/NullCaster`；Single/Predicate/Area/NearestN/RandomN/All/Self/None/Chain 选择器；先快照后处理与异常隔离 |
| 3.4 属性/成长 | **已删除全局 `SpellAttribute`/注册表/层数系统**；各法术自己用代码字段或本地公式（`level`、`DurationFormula`、`SunCost.Formula`）定义成长与效果 |
| 3.5 效果与上下文 | `SpellEffect` 全生命周期钩子；`SpellContext`；`CompositeEffect/ConditionalEffect/DelayedEffect/ModifierEffect` 及全部节点编译为 `GraphEffect` |
| 3.6 消耗 | `SpellCost.CanAfford/TryPay/Refund`；Sun/Energy/Health/Charge/Cooldown/Composite/Discounted/None；组合失败回滚、打断退款 |
| 3.7 主流程与事件 | `SpellSystem.Cast/TryCast`；解锁(上层卡组)/冷却/位置/目标/Validate/两阶段扣费/状态机/冷却；`SpellCastStarted`可取消、`SpellCastCompleted`、`SpellEffectApplied`、`ObstaclePlaced/Removed`、`SpellVfxPlayed`；重入深度保护 |
| 4.1–4.5 四轴谱系 | 时间轴 Instant/CastTime/Channelled/Duration/Permanent(局内)/Triggered/Delayed/Repeating/Charged + Permanent(存档级由进度/资源持久化层)；轨迹 hitscan/Projectile 旅行(可 `SpellSystem.RemoveCast` 拦截)/Chain/区域/AoE/全局；Binding Caster/Location/Target/Board 清理；Refresh/Extend/Stack 由状态与属性；统一 CastState 六态 |
| 5 无对象与场地 | `PlacementEffect`、`ZoneEffect`（毒雾/尖刺等）、`SpawnEffect`；`SpellBoard.CanPlaceObstacleAt/PlaceObstacle/PlaceCustomObstacle/RemoveObstacle/GetObstacleAt`；原版墓碑/梯子/坑洞与自定义物品统一 `ObstacleInfo`；占格互斥；冰墙 `BlocksPlantingAt` + 冰缚+磨损行为 |
| 6.2 查询语言 | `SpellQuery` 抽象；And/Or/Not/Entity/Spatial(Circle/Row/Column/Rect)/Nearest/Random/Self/All/Aim；JSON 无损往返自检；紧凑 `withinRadiusOf` 支持 |
| 6.3 效果图 | `EffectNode` + 21 种节点：Damage/Heal/ApplyStatus/RemoveStatus/Spawn/PlaceObstacle/RemoveObstacle/Delay/Condition/Loop/Random/AttributeRead/EmitEvent/PlayVfx/SetVariable/Zone/AddSun/ChainDamage/AbsorbProjectiles/CollectCoins/PurifyObstacles/SunRain/Curse；JSON 加载与序列化 |
| 6.4 数据驱动 | `spells.json` schemaVersion=1、迁移、错误隔离与报告；18 个法术全部 JSON 定义；JSON 中 amount/duration/radius 支持公式字符串 |
| 6.5 资源 | `ModResourceDefinition`/`ResourceRegistry` 注册/读写/再生/上限/持久化标志；内置 mana（100，每5t+1，跨关）；阳光由 SunCost 对接门面 |
| 6.6 属性/公式 | `StatSystem` Add/Multiply/Override、来源清理、Priority；`SpellFormula` 白名单递归下降（+ - * / % ^、一元、括号、min/max/abs/floor/ceil/round/clamp/sqrt/lerp、stat/var/query/random、`level`、pi/e），长度/深度限制，无 eval/反射；`attr()/stacks()` 已移除 |
| 6.7 拦截器 | `SpellInterceptorStage` 六阶段；Priority 后注册序；异常隔离；防同 Cast 同阶段递归；Pay 可宣布免费；PreCast 取消；Dispose/RemoveByOwner |
| 6.8 反应 | `ReactionRegistry`/`ReactionOutcome`/`ReactionRule`；标签驻留与消费；同实体规则冷却；每棋盘每 tick 预算；递归深度限制；反应复用 `SpellSystem.Cast`；事件参数回调 |
| 6.9.1 自动施法 | `SpellAutoCastApi.Register/Unregister/UnregisterByOwner/RestoreSnapshot/GetAll/ExportSnapshots`；`AutoCastOptions` 全字段；确定性抖动种子；每 tick 全局节流+顺延；四路注销（死亡/关卡/OWNER/实体失效）；走完整 Cast 管线；可持久化工厂重建 |
| 6.9.2 AI/策略 | `ISpellCastingPolicy`、`SpellDecisionContext`、`SpellCastPlan`、`SpellPolicyRuntime.Attach`、`SpellDirector` 动态调频；关卡脚本/决策策略通过同一策略接口与 `SpellSystem.Cast` 输出 |
| 6.10 卡组/解锁/升阶/进度（新版重做） | `MagicProfile`：`BattleLoadout`（选择模式最多 6 个带入关卡）、击杀/最高通关/通关次数/施法次数统计、持久资源；解锁由每张法术自己的 `SpellUnlockCondition` 决定；无领悟货币/参悟与升阶 UI；`MagicProfileStore` 原子写/坏档降级/未知 id 清理；新图鉴 UI 见 §8 |
| 6.11 脚本层级 | 公式(数据) / 效果图 JSON(低代码) / C# 插件程序集（全部 API public）；不嵌入脚本引擎 |
| 6.12 本地化与图鉴 | `loc.json` 中文键值；`MagicLoc`；数据/状态/资源/反应/法术/学派名称描述本地化；法术图鉴即浏览界面（泥板背景、锁定占位、任务进度、详情）；`ModAlmanacRegistry` 注册法师向日葵条目 |
| 7 P0/P1/P2 | P0/P1 全量；P2 的进度存档、自动施法/AI策略、图鉴/三模式界面与学派/图片自定义均实现；解锁与选择配置取代旧卡组/参悟；未做图形化节点编辑器（效果图以 JSON 手写/程序生成/往返无损） |
| 8 坑清单 | 逐项防护：定义只读、目标重验、遍历前快照、两阶段+Refund、属性纯数据、不暴露 internal、递归深度、逻辑 tick、注销清理、占格检查、gravestone 开关遵循 `CanAddGraveStoneAt`/原版 `AddAGraveStone`、渲染用分层权重/覆盖层、存档双轨与显式持久字段、陷阱间隔≤25t、重复摆放拒绝、打断语义/退款、反应/自动施法风暴限制、旧版段兼容、随机种子确定性 |

未内置某类示例并不代表 API 缺失：**Channelled/Projectile** 类型有完整状态机与效果接入，但示例法术集未单独配置；**PredicateCaster** 与**法术 AI 策略**有完整 API/自检桩，未做成完整游戏 AI 行为树；**图形化效果图编辑器**未实现（文档将其列为 P2 生态，非核心运行时）。这些在 §7 明确说明。

## 5. 存档设计（本轮重点）

### 5.1 ModStatus 持久化（引擎级，默认开启）

- `ModStatusDefinition.PersistAcrossSave` 默认 **true**：MOD 通过 `ModStatusRegistry.RegisterStatus` 注册的自定义状态自动进入存档；引擎内置黄油/冰冻 `pvz:core.*` 同样默认持久化——局中退出续玩时实体按存档还原，状态剩余时间随之还原（2026-12-24 起，此前显式 `false`；读档会按 Id 自动重建动态减速变体定义）。纯对局内临时效果可对特定状态显式设 `false`。
- MOD 段 **v4** 新增 `statusCount` 块：每条记录 `EntityId(ModSaveId), StatusId, RemainingTicks, Stacks, NextTickIn`。不保存 Definition 引用、耗时、事件委托；读档后按当前注册表重绑定并重填运行时（不重复施加/消耗/发事件）。
- 植物/僵尸都支持；只在实体存活且状态活跃、`RemainingTicks>0` 时写。读档未知/已停用状态、实体缺失、目标种类不符的记录逐条跳过并写日志，不污染其它记录。
- 读档时重新设置着色与速度累积；DoT 周期 `NextTickIn` 保持读档前进度。
- 自检：引擎 `R05~R07`；魔法版自检中状态结算、移除、事件、恢复链路及运行时快照/跨 MOD 暂停均覆盖。

### 5.2 其他进入存档的数据（判断结果）

| 数据 | 是否入档 | 保存内容/理由 |
|---|---|---|
| `ModStatus` 活跃实例 | **是**（引擎 v4） | 剩余tick/层数/下次周期计数/着色；核心对局临时效果跨存读档不能凭空消失 |
| 自定义 `ModGridItem` | **是**（引擎 v4 + 实体 KV） | 定义命名空间Id、格位XY、像素XY、宽高、层序、Age/Timer/Timer2/CustomFloat；`Data`(任意对象)不序列化，改由 `mModData` 实体KV（单值≤64KB）保存；读档按当前定义重新 Spawn 再覆盖业务字段 |
| 自定义 `ModCoin` | **是**（引擎 v4 + 实体 KV） | 定义Id、坐标、速度、宽高/层序、Age/Timer/Timer2/CustomFloat、UseDefaultMotion；`mModData`实体KV；已收集/死亡金币不写入 |
| 自定义格位属性 `ModGridAttribute` | **是**（引擎 v4） | 仅活跃定义的命名空间Id；有值的单格与非默认行值；按稳定Id恢复数组。属性定义注册本身是代码/内容，不写入棋盘 |
| 生效自定义地图 | **是**（引擎 v4） | 保存生效地图命名空间Id；读档只重挂接地图规则元数据（行列/屋顶/水域/背景绘制判定），不重写原版已存的地形/背景/作物；未知/停用地图跳过并日志 |
| 法术运行态 | **是**（`ModSaveApi` Board KV `magic.runtime.v1`，保存前由 Harmony 前缀刷新） | 冷却剩余、充能池、活跃/吟唱中/休眠 Cast、施法等级、位置/目标/施法者（按 ModSaveId 或自定义物品定义+坐标重定位）、原语变量、延迟到期/下次周期相对tick、资源、自动施法代理、对象绑定、自动施法代理（PersistId/剩余间隔/已施放次数/抖动种子）与 Zap 蓄能池；读档重建不重复扣费，诅咒恢复重订阅 |
| 进度/战斗配置/解锁统计 | **是**（Profile 级独立存档 `Documents/userdata/magic_edition_profile.json`） | `BattleLoadout`（最多6个带入关卡法术）、`HighestClearedLevel`、`ZombiesKilled`、`Wins`、`TotalCasts`、`PersistentResources`；解锁状态由统计+法术自己的条件实时计算，无需单独存 bool；无 Insight/点数卡组；原子写/坏档回退默认/未知定义清理；不污染原版存档 |
| 原版格位物品/金币/作物/棋盘 | 原版负责 | 不重复写，v4 只追加 |
| 其他 MOD 的 `mModData`/护甲/内容命名空间表 | 保持兼容 | v4 保留 v3 全部块；v1/v2/v3 旧段可读 |
| 临时 VFX/Toast/瞄准状态/待执行效果队列 | **否** | 视觉/UI瞬时状态；`SpellSystem.Pending` 中嵌套 `DelayedEffect` 若恰在存盘时未执行不入档（示例延迟均由 Cast 生命周期承载，可持久化） |
| `ModGridItem.Data`/`ModCoin.Data` 任意对象 | **否** | 明确要求改用实体 KV；`SpellCast.Variables` 仅原语入档 |

存档容量纪律：`ModSavePersistence` 保留 64KB/256KB/1MB 上限。v4 运行时块都计入同一棋盘 MOD 段；超限时按「金币→自定义物品→地图Id→格位属性→状态→旧内容表→防具」裁剪并日志，棋盘/实体 KV 与实体系统字段优先保留。魔法的运行态 JSON 远低于 64KB（自检断言）。

### 5.3 读档顺序（为什么能工作）

1. 原版 `Board.LoadFromFile` 恢复原生字段/实体/地形/背景/实体内容 Id 重映射（既有逻辑）。
2. `ModSavePersistence.ReadSection` 解析 v4；`ApplyLoaded` 先还原 `ModStatus`、格位属性、生效地图、自定义 `ModGridItem`/`ModCoin`（Spawning 触发 OnSpawn），再应用普通/实体 KV/系统字段/防具/动画轨道。
3. `ModEvents.LevelLoaded` 触发 → `MagicGameplay.OnLevelLoaded` 读取 Board KV `magic.runtime.v1`，清掉旧法术运行态后重建 Cast/冷却/充能/资源/自动施法（按实体 SaveId/自定义物品坐标绑定）；若读到旧档或损坏则安全退回新局并按 Profile 恢复持久资源。
4. `Board.SaveToFile` Harmony 前缀在 v3/v4 段写入前同步魔法运行态；任何异常只日志、不阻塞原版保存。

## 6. 第三方扩展入口

- **C# 全代码**：推荐继承 `Spell`（实现 `Render`、`SideEffect`，可选重写 `RenderCast`）与 `SpellSchool`（实现 `RenderButton`、`RenderDefaultSpellImage`）；低层仍可实现 `SpellEffect`/`SpellCost`/`SpellCaster`/`SpellTargetSelector`/`SpellQuery`/`ISpellCastingPolicy`。自定义学派 `new MySchool(new SpellSchoolDefinition{...}).Register()`。法术图可由 `Render` 自绘/`DrawDefaultImage`/`DrawArt`/`DrawAtlasImage`；`SpellDefinition.Image` 仍可手动指定。解锁用 `UnlockCondition = MagicUnlockConditions...`。自定义状态走 `ModStatusRegistry`，自定义物品/金币走 `ModGridItemApi`/`ModCoinApi`，反应 `ReactionRegistry.RegisterReaction`，拦截器 `SpellInterceptorPipeline.Register`，绑定 `SpellBindings`。
- **JSON 低代码**：`spells.json` 新增资源/状态/反应/法术；公式用于数值/时长/半径；效果图节点列表见源码 `EffectGraph.cs` 各 `ToJson/FromJson`。法术可用 `unlock: {type:"kill_zombies", count:30, description:"..."}` / `{type:"clear_level", level:3}` / `{type:"wins",count:n}` / `{type:"cast_count",count:n}` / `always`；图片可用 `imageArt`/`detailImageArt`（已注册美术）或 `vanillaImage`/`vanillaDetailImage`（原版图集），或 `image: {artId, frame}`；不写图片则走所属学派默认图。把文件放自己的 MOD 目录并调用 `MagicContentLoader.LoadJson` 即可（需依赖或引用 MagicEdition 程序集；本 MOD 非 `shared` 内容 Mod，若做公共 API 发布可复制 `Spells/` 或改为共享程序集）。
- **数据无代码**：新增法术优先只加 JSON（见 `frozen_nova`/`arcane_charge` 示例）；未提供图形编辑器。
- 卸载/热重载：`MagicMod.OnModUnloading` 清空运行时/UI/自动施法/拦截器/反应/注册表/资源；`ModEvents.ModUnloading` 监听按 Owner 清理其他 MOD 的拦截器、反应规则、法术定义、自动施法与事件订阅。

## 7. 验证与已知边界

- `--mod-verify`: **MOD 8/8 加载成功，结果 PASS**；魔法版自检 **202 passed / 0 failed**（R01–R11 审查报告修复回归 + C01–C08 + B01–B07 + P01–P14 + U01–U15；引擎 v4 持久化自检 **15/15**；原引擎所有既有自检全部通过）。
- 自检为无头反射夹具，覆盖真实 Cast/tick/状态/反应/伤害/存档段读写/运行态 JSON 往返；实机图形渲染路径无法在 `--mod-verify` 中截图验证。
- 实机窗口已截图确认新版图鉴（1604×1007）：整面板完整落在屏幕内、无竖向色带、右侧厚框正常、锁定页文字自动换行不越框、法术学院名称完整显示、左下角五个筛选齐全；普通僵尸覆盖的原问题已通过实机截图复现（只有影子、无僵尸）并定位为图集图片解析时机，修复采用首次采样延迟解析。无头自检全部通过；实机界面微调后的最终观感与铁门僵尸泳池游泳动画仍建议在真实关卡再人工确认一次（选卡入口在模仿者正下方的精确像素位置、手动选点/拖动正文的实际手感也建议实机复核）。
- 未实现图形化效果图编辑器（文档 P2 生态规划项）；其余 API/数据/状态机见上表。

## 8. 图鉴界面重做说明（当前版本）

### 8.1 布局与交互

- 面板宽 780、高度自适应逻辑屏幕（`min(520, ScreenHeight-8)`，最小 430），不超出窗口；标题条下移留足顶部内边距；右侧详情叠原版羊皮纸图 + 明显厚度框（外阴影、暗木底、金棕粗边、内斜面高光）。
- 顶部学派行：每学派一个卡槽按钮（当前 8 个：奥术/火焰/冰霜/自然/光辉/通灵/咒术/雷霆），按钮高度 60、图标与名称分行留足行高不截断；可拖动横滑条或滚轮横向滚动；点击后只显示该学派的法术。按钮由抽象类 `SpellSchool.RenderButton` 完全接管，内置学派由 `BuiltinSpellSchool : SpellSchool` 实现并注册。
- 法术按钮：`3列`（浏览/选择分栏左侧）或 `6列`（释放全宽）连续网格，上框图片、下条名称；**没有翻页**，用滚轮、右侧竖向滚动条或直接在列表空白/内容区域按住纵向拖动来连续滑动，裁切在内容视口内。按钮是否已解锁决定显示具体内容还是 `?` 占位。
- 右侧详情（仅浏览/选择）：内框大图、名称，下方文本区域（学派/生命周期、自动换行介绍、消耗、冷却、目标类型、解锁条件与进度、选择模式带入状态）支持滚轮、竖向滚动条、**直接在右侧文字区域按住拖动滚动**；每行 22px，并在末尾保留 8px 底部留白，最后一行不会被裁剪；未解锁页只显示 `?` 占位、解锁条件与当前进度，已去除底部额外提示文字。
- 所有滚动条模仿原版图鉴：白色半透明圆角滑块、无时显底轨，**不滑动/未拖动时不显示**，仅滚动或拖动后短暂显示约 0.9 秒并自动隐藏；学派横滑、法术竖向滚动、详情文本竖向滚动均如此。除拖动滚动条外，学派行/法术列表/右方正文的拖动区域内按住拖动也可滑动（移动超过 4px 才视为拖动，不影响单击按钮）。
- 释放模式全宽无右栏。点击已带入且已解锁的法术不打开详情：`SpellTargetingMode.None` 的全局法术（如阳光雨）直接 `MagicSpellInput.CastForRelease`；其它法术进入手动选点/选目标叠层。叠层实时读取鼠标/触摸位置，位置法术吸附棋盘格，实体法术吸附最近的植物/僵尸/格位物品/金币/子弹（并在预览中高亮 Query 将命中的所有目标与范围圈）；点击位置/目标通过 `MagicSpellInput.CastAtHit(defId, hit, true)` 校验位置/目标/费用/冷却后释放。右上角常驻大号「✕ 取消选择」按钮（触摸/点击矩形，Android 可用）；桌面另支持右键/B/Esc 取消。面板在释放模式 `PauseGame=false`，浏览/选择模式 `PauseGame=true`。
- 入口：
  - 局外：`B` / 菜单打开浏览；标题栏仅关闭按钮。
  - 局内：右下角「释放法术」按钮或 `B` 打开释放；标题栏有「浏览 / 释放」两个切换页签，浏览时暂停。
  - 选卡界面：在模仿者按钮正下方显示「法术选择」按钮，点击进入选择模式；位置运行时读取原版 `SeedChooserScreen.mImitaterButton` 的实际布局，不写死分辨率坐标。

### 8.2 选择模式与解锁

- 每关最多带 6 个法术；未解锁法术不可选；已满时选第 7 个会提示上限并拒绝；移出一个后可换入另一个；所选写入 Profile 并在重启、重新选卡后保留。
- 内置解锁条件：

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

- 击杀数由 `ModEvents.ZombieDied` 累计；通关由 `LevelWon` 记录 `Wins` 与 `HighestClearedLevel`；`TotalCasts` 由非隐藏/非反应法术的 `SpellCastCompleted` 累计。每关在同一进度文件中，无存档槽位区分。

### 8.3 后续替换选卡入口背景图

把图片放到 **`<运行目录>/Mods/魔法版/art/images/choose_button_bg.png`**（源目录部署后在 `Mods/魔法版/art/images/` 下，可连同源码目录一起放），重启游戏或在 MOD 热重载后生效：`MagicUI.Initialize` 检测到文件后调用 `ModArtRegistry.RegisterArt`，选卡入口按钮会整张绘制该图；未提供时使用紫色金边的「✦ 法术选择」占位按钮。建议尺寸 160×52 左右、PNG（RGBA），会被拉伸到模仿者按钮下方的入口矩形。

### 8.4 五个使用归属筛选（内核 + 界面）

- 内核新增 `[Flags] SpellUsageFlags { Plant, Zombie, Player, Special }` 与 `SpellExclusivity { PlantExclusive, ZombieExclusive, PlayerExclusive, SpecialExclusive, NonExclusive }`；`SpellDefinition.UsableBy` 默认 `Player`，`IsUsableBy(flags)` / `Exclusivity` 由位组合实时推导：**单一归属为对应专属（仅供该类使用），两个及以上归属为「非专有」**。JSON 用 `"usableBy": ["plant","player"]` 等配置。
- 界面左下角五个复选框：`植物专属 / 僵尸专属 / 玩家专属 / 特殊专属（如子弹）/ 非专有`；可多选（按 OR 组合），全部不勾选表示不筛选。筛选与当前学派、释放模式的战斗配置同时生效。
- **选卡与释放的玩家权限**：选择模式只允许选入 `UsableBy` 含 `Player` 的法术；`TryToggleLoadout` 对非玩家法术返回原因并拒绝，`MagicInput.BlockReason` 也拒绝其释放。旧档/旧配置里的非玩家法术会在规范化时移除；详情会显示使用归属与“非玩家可用”提示。
- **解锁规则**：只有玩家可用的法术读取并允许配置 `unlock`（如击杀数/通关/施法数/自定义）。非玩家可用法术（植物专属/僵尸专属/特殊专属，以及不含 Player 的多归属法术）禁止配置解锁：加载器与 `MagicSpellCatalog.Register` 都会丢弃其 `UnlockCondition`，改为“在游戏内遇到并使用该法术后自动解锁”，记录在 Profile 的 `EncounteredSpells` 并持久化；它们不能被玩家选入战斗配置，也不能通过玩家界面主动释放。
- **主动/被动（`SpellActivationMode`）**：`SpellDefinition.Activation` 可设 `active`/`passive`，`EffectiveActivation` 读取有效模式。植物绑定（含 Plant 归属）可为主动或被动；主动法术由玩家点击释放，`SpellAutoCastApi.Register/RestoreSnapshot` 会拒绝主动法术，只有被动法术能注册自动施法。僵尸绑定（`UsableBy` 含 Zombie）无论配置为何，`Activation`/`EffectiveActivation` 一律强制为 Passive。玩家主动点击释放始终走图鉴/释放界面，不受非玩家激活模式影响。

## 9. 统一对象绑定法术：SpellBindings

`Spells/SpellBindings.cs` 提供通用绑定服务：任意 `SpellTarget`（植物、僵尸、子弹/投射物、自定义格位物品、金币、小推车）都可绑定法术；被动绑定由引擎事件/Tick 触发，主动绑定由点击/脚本显式调用。

```csharp
using MagicEdition.Spells;

// 1) 亡语：僵尸死亡时释放一次（自动消耗绑定）。施法者/落点用工厂自定义。
SpellBindings.BindOnDeath(board, zombieTarget, deathrattleSpell, new SpellBindingOptions {
    PersistId = "my_mod:deathrattle_spore",
    AimFactory = ctx => new SpellAimPoint { Valid = true, Row = ctx.Bound.Row, Col = ctx.Bound.Col, X = ctx.Bound.X, Y = ctx.Bound.Y },
    CasterFactory = ctx => new NullCaster(),
});

// 2) 隔一段时间自动释放（初始延迟、抖动、冷却、最大次数）。
SpellBindings.BindInterval(board, plantTarget, passiveSpell, 300, new SpellBindingOptions {
    IntervalTicks = 300, InitialDelayTicks = 60, JitterTicks = 30, MaxCasts = 3, CooldownTicks = 20,
    PersistId = "my_mod:sunflower_aura",
});

// 3) 第三方注册“是否释放”的判断函数：命名条件 + 轮询触发 + 运行时谓词。
SpellBindingConditionRegistry.Register("my_mod:low_hp", ctx => ctx.Bound.IsValid && ctx.Bound.Kind == SpellEntityKind.Zombie && ctx.Bound.Health < 100);
SpellBindings.BindWhen(board, zombieTarget, enrageSpell, ctx => ctx.Board.Sun >= 50, 20, new SpellBindingOptions {
    ConditionIds = new List<string> { "my_mod:low_hp" },
    BeforeCast = ctx => { if (someBlock) ctx.Cancel("blocked by mod"); },
});

// 4) 子弹命中/受伤/生产阳光/自定义事件。
SpellBindings.BindOnEvent(board, projectileTarget, onHitSpell, SpellBindingTriggers.ProjectileHit);
SpellBindings.BindOnEvent(board, plantTarget, harvestSpell, SpellBindingTriggers.PlantProducedSun);
SpellBindings.BindOnEvent(board, zombieTarget, roarSpell, SpellBindingTriggers.CustomEvent, new SpellBindingOptions { CustomEventName = "my_mod:roar" });
SpellBindings.NotifyCustomEvent(board, "my_mod:roar", zombieTarget, payload);

// 5) 主动绑定（点击/脚本释放；主动法术不能注册被动触发）。
SpellBindings.BindActive(board, plantTarget, activeSpell);
SpellBindings.CastActive(board, plantTarget, activeSpell, aim);
```

- **触发源**：`Interval`、`ConditionPoll`、`Death`（亡语，plant_died/zombie_died）、`Spawn`、`Damaged`、`ProjectileHit`、`PlantProducedSun`、`CustomEvent`；可组合使用，全部受 `CooldownTicks`、`MaxCasts`、条件、`BeforeCast` 取消与 `AfterCast` 回调约束。
- **条件 API**：`ISpellBindingCondition` / `DelegateSpellBindingCondition`、`SpellBindingConditionRegistry.Register(id, predicate)`、`Unregister`/`RemoveByOwner`；绑定的 `ConditionIds` 与 `Conditions` 全部为 AND；异常隔离并记录日志。`BeforeCast` 可 `ctx.Cancel(reason)`。
- **触发安全**：每 tick 全局 `MaxCastsPerTick=16` 预算、嵌套派发深度上限 `MaxDepth=8`；触发先快照再释放，异常不影响游戏主循环。
- **事件接线**：`ModEvents.PlantDied/ZombieDied/PlantAdded/ZombieAdded/ProjectileHit/PlantProducedSun`、`ModZombieDamageApi.ZombieTakingDamage`、`ModPlantDamageApi.PlantTakingDamage` 已接入；每个逻辑帧 `SpellBindings.Tick` 驱动周期/条件轮询。
- **存档**：带 `PersistId` 的绑定进入 `magic.runtime.v1` 的 `bindings` 段（植物/僵尸按 ModSaveId、格位物品按定义+格坐标重定位；保留相对 NextTick/Condition/Ready、CastsDone、抖动种子）。第三方可用 `SpellBindings.RegisterPersistFactory(persistId, ctx => options)` 重建委托/工厂/选择器；未注册工厂时自动用快照字段重建普通配置与 `ConditionIds`。卸载/热重载按 Owner 清理绑定、条件与工厂。
- **当前内置样例**：法师向日葵→阳光爆发（旧 `SpellAutoCastApi` 被动）、传送门墓碑→传送门召唤（旧 `SpellAutoCastApi` 特殊物品被动）；新 `SpellBindings` 已通过 B01–B07 自测覆盖植物周期、亡语、子弹命中、自定义事件、条件与存档续跑。尚未内置具体的僵尸/子弹绑定法术内容（属于内容配置，API 已完整可用）。

## 10. 代码法术抽象类：Spell（两个抽象函数：Render / SideEffect）

`Spells/SpellAbstraction.cs` 新增 `abstract class Spell`：

- `public abstract void Render(SpellRenderContext context)`：**渲染**。图鉴卡框图片、详情大图调用法术自己的画法；可通过 `context.DrawDefaultImage()` 使用学派默认图，或 `context.DrawArt(...)` / `context.DrawAtlasImage(...)` 或直接用 `ModUIPaint`/`ModDrawApi` 自绘。`context.IsDetail` 区分按钮图与详情大图，`context.Rect` 为目标矩形。
- `public abstract void SideEffect(SpellSideEffectContext context)`：**副作用**。实际效果与**费用**都在其中处理。基类构造时自动把 `Definition.CostManagedBySideEffect=true`，`SpellSystem` 不再在副作用外调用 `Cost.TryPay`；副作用首行通常调用 `ctx.PayCost()`（或 `ctx.NoCost()` / `ctx.PayCost(explicitCost)`）。`PayCost` 会校验并扣除 `Definition.Cost`（或显式费用），写回 `Cast.Paid`；失败调用 `ctx.Fail("cannot-afford")`，框架以失败结束施法、不发“效果已生效”、不进冷却。仍保留 `Pay` 拦截器的 `CostWaived` 豁免标记。
- 其他可选能力：`ValidateSideEffect` 可在真正执行前无副作用校验；`context.Board.AddSun(...)`、`Targets/Casters/Aim/BoardObject/CurrentTick`、`context.RefundCost()`（打断/移除时框架也会自动对已付的 `Definition.Cost` 退款）。支持所有现有生命周期、绑定触发、自动施法、条件与存档管线。
- `Spell.Register()` 自动按调用程序集归属注册到 `MagicSpellCatalog`；`Unregister()` 注销。法术图标/名称/学派/费用/目标方式/生命周期/解锁仍放在构造时传入的 `SpellDefinition` 中，其 `Effect` 与 `Image` 由基类自动接上两个抽象函数。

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

    // 抽象函数 1：渲染（这里使用所属学派默认图；也可以完全自绘）
    public override void Render(SpellRenderContext ctx)
    {
        ctx.DrawDefaultImage();
    }

    // 可选：世界内释放渲染（法阵/范围/进度等；默认空实现）
    public override void RenderCast(SpellCastRenderContext ctx)
    {
        ctx.DrawDefaultMagicCircle(42, ctx.Progress * 6.28f);
    }

    // 抽象函数 2：副作用 + 费用
    public override void SideEffect(SpellSideEffectContext ctx)
    {
        if (!ctx.PayCost()) return;      // 费用放在副作用中
        ctx.Board.AddSun(10);            // 实际效果
    }
}

// 注册后即可被图鉴显示、玩家释放、SpellBindings 绑定
var spell = new EmberSpell();
spell.Register();
```

JSON 数据法术（`GraphEffect` + `SpellCost` 外部扣费）保持兼容；`CostManagedBySideEffect` 默认 false。C01–C08 自测验证：构造后 `Effect/Image` 接线、费用内聚与失败回滚、Pay 豁免、等级自定成长、RenderCast 活跃/余辉/到点结束渲染，以及抽象 SpellSchool 渲染。
- 内置示例分类（按实际可用对象）：非专有=火球术、毒雾术、冰墙术、尖刺陷阱、陨石术、召唤阵（植物+僵尸+玩家）、闪电链、净化术、冰霜新星（植物+玩家）；玩家专属=阳光雨、血祭、诅咒术、法术汲取、点金术、唤灵墓碑、奥术充能。隐藏自动施法载体：阳光爆发=植物专属（法师向日葵），传送门召唤=特殊专属（传送门墓碑物品）。当前内置可见法术中没有仅僵尸/仅植物/仅特殊可用的卡，故对应筛选为空是正常语义；内核与 JSON 支持第三方添加这类法术，它们会出现在专属筛选中但不能被玩家选卡/释放。

## 11. 抽象学派类 SpellSchool 与法术释放世界渲染 RenderCast

### SpellSchool（抽象类）

`SpellPresentation.cs` 新增 `public abstract class SpellSchool`，与 `Spell` 对齐：

```csharp
public abstract class SpellSchool
{
    protected SpellSchool(SpellSchoolDefinition definition);
    public SpellSchoolDefinition Definition { get; } // Id/Name/Glyph/Accent/AccentDark/Panel/Description 的数据载体
    public abstract void RenderButton(SpellSchoolButtonContext context);       // 学派卡槽按钮如何绘制
    public abstract void RenderDefaultSpellImage(SpellImageContext context);   // 学派默认法术图/未提供图片的法术兜底
    public virtual void RenderDefaultSpellDetailImage(SpellImageContext context); // 详情大图；默认转发上一方法
    public SpellSchool Register();   // 按调用程序集 Owner 自动归属注册
    public bool Unregister();
}
```

- 注册表 `SpellSchoolRegistry` 现在存 `SpellSchool` 实例（`Get/All/Register/Unregister/RemoveByOwner`）；内置 8 学派改为 `BuiltinSpellSchool : SpellSchool` 并 `.Register()`。
- 原 `SpellSchoolDefinition` 仅保留数据（Id/Name/Description/Glyph/Accent/AccentDark/Panel/OwnerId），不再承载绘制委托；界面、`MagicSpellArtResolver`、`SpellImageContext`/`SpellRenderContext` 全部面向 `SpellSchool`。
- 第三方：
  ```csharp
  using MagicEdition.Spells;
  public sealed class RuneSchool : SpellSchool
  {
      public RuneSchool() : base(new SpellSchoolDefinition { Id = "my_mod:rune", Name = "符文", Glyph = "符", Accent = new SexyColor(120, 220, 200) }) { }
      public override void RenderButton(SpellSchoolButtonContext ctx) { /* 自绘或转用工具 */ }
      public override void RenderDefaultSpellImage(SpellImageContext ctx) { /* 自绘默认法术图 */ }
  }
  new RuneSchool().Register();
  ```
- 旧的枚举 `SpellSchool` 重命名为 `SpellSchoolKind`（Arcane/Fire/Ice/Spirit/Curse/Light/Nature/Storm），避免与抽象类同名；`SpellDefinition.School`、JSON `"school"` 仍兼容。

### RenderCast（世界内释放渲染）

`Spell` 增加可选虚方法（不强制实现，保持两个抽象函数约定）：

```csharp
public virtual void RenderCast(SpellCastRenderContext context) { }
```

- 每帧由 `MagicUI.DrawWorldFx` 调用 `SpellSystem.RenderCodeSpells(raw, draw)`；只对 `Definition.CodeSpell != null` 的代码法术调用，内置 JSON 法术仍走原有专属程序特效。
- **活跃施法**（吟唱/蓄能/延迟等待/持续/周期/触发/弹道等）每帧调用 `RenderCast`：`IsActive=true`、`IsAfterglow=false`；上下文含 `Aim/X/Y/Board/Cast/Level/CurrentTick/StartedTick/AgeTicks/RemainingTicks/TriggerCount/Progress` 以及 `IsCharging/IsDelayed/IsProjectile`。
- **余辉**：施法成功结束（瞬间或到期）后，按 `Definition.CastRenderDurationTicks`（默认 24 tick）继续调用 `RenderCast`，`IsAfterglow=true`、`Progress=1`，用于法阵消散/余烬；0 关闭。余辉不重复绘制活跃阶段，失败/打断的成功标志为 false 不产生余辉。
- 内置绘制辅助：`DrawMagicCircle(radius, color, spin)`（双层法阵+旋转符文字段+六芒星阵+光晕）、`DrawDefaultMagicCircle(radius, spin)`（用所属学派 `Accent`）、`DrawRing`、`DrawGlow`、`DrawLine`；坐标取自施法落点/目标/施法者/弹道位置，由 `SpellSystem.ResolveCastFocus` 解析。
- 读取上下文 `Accent` 为学派主色；`Draw` 为当前 `ModDrawContext`，可继续用 `ModUIPaint`/`ModDrawApi` 自绘。
- C06 自测验证持续 50t 法术在活跃帧 200/225 渲染、251 到期后余辉继续渲染并最终清理；C05 验证瞬间法术的余辉生命周期。

## 12. 删除 SpellAttribute：成长与公式改由法术自己定义

### 它原来做什么

`SpellAttribute`（及 `NumericSpellAttribute`/`ElementSpellAttribute`/`SpellAttributeRegistry`）原本是**全局命名属性模板 + 法术层数框架**：

- 9 个内置属性（`damage_bonus/radius_bonus/duration_extend/pierce/element/cost_discount/cooldown_reduction/charge_count/spell_power`）由全局注册表提供统一 Magnitude/MaxStacks。
- 法术 JSON 用 `attributes`/`upgradeAttributes` 引用；施法时 `InitializeAttributes` 写入 `Cast.AttrStacks`；公式用 `attr('id')/stacks('id')` 读取；核心在伤害、治疗、区域、费用、冷却、时长、充能等处硬编码这些 ID。
- `SpellAttribute` 本身只是数据，但**全局 ID + 统一数值/层数 + 核心硬编码**会让不同法术都被迫套用同一套成长语义，限制创造力，因此已按要求**删除**。

### 删除内容

- 删除 `SpellAttribute`、`NumericSpellAttribute`、`ElementSpellAttribute`、`SpellAttributeRegistry`。
- 删除 `SpellDefinition.Attributes`、`SpellDefinition.UpgradeAttributeIds`、`SpellCast.AttrStacks`、`SpellContext.GetStacks/GetMagnitude/MagnitudeTotal`。
- 删除 `SpellSystem.InitializeAttributes` 及施法/效果中的硬编码 `damage_bonus/radius_bonus/duration_extend/pierce/cost_discount/cooldown_reduction/charge_count/spell_power` 自动缩放；`EffectGraph.AttributeReadNode` 与 `attr()/stacks()` 公式函数一并删除。
- 存档不再写入 `attrStacks`（旧档字段被忽略，兼容读取）。

### 替代：由法术自己定义

1. **代码法术（`Spell` 子类）**：直接在子类里定义任意字段/枚举/公式/升阶规则；`SpellSideEffectContext.Level`（或 `ctx.Cast.Level`）提供本次施法等级，做什么、怎么成长完全由 `SideEffect` 决定。`SpellCastRenderContext.Level` 也可用于按等级改变法阵。
2. **`SpellCast.Level`**：`TryCast` 的等级参数被裁剪到 `1..MaxLevel` 并保存在 Cast 上（运行态存档 `level` 持久化），不再转换成全局层数。
3. **公式 `level` 变量**：`SpellFormula` 支持 `level`，每个 JSON 法术可直接写自己的数值公式。内置迁移：
   - 伤害类：`48 * (1 + 0.25 * level)`（火球）/`46 * ...`（尖刺）/`190 * ...`（陨石）/`26 * ...`（冰霜）/`70 * ...`（闪电链直接伤害）/闪电链节点 `34 * (1 + 0.25 * level)`。
   - 毒雾半径不再乘全局 `radius_bonus`；`add_sun` 不再乘全局 `spell_power`。
4. **法术自己的费用公式**：`cost.sunFormula`（`SunCost.Formula`）用同一公式求值并向下取整；冰霜新星 `75 * (1 - 0.15 * level)`，Lv1=63/Lv2=52/Lv3=41。全局 `CostMath.Discount` 已退化为恒 0（保留空壳兼容），`DiscountedCost` 不再有隐藏折扣。
5. **法术自己的持续时长公式**：`lifecycle.durationFormula`（`SpellLifecycle.DurationFormula`）优先于固定 `durationTicks`；毒雾 `300 * (1 + 0.25 * max(0, level - 1))`（Lv2=375）、阳光雨 `200 * ...`、诅咒 `250 * ...`。
6. **冷却/充能等**：恢复为各法术显式配置的固定值，不再被未声明的全局属性悄悄修改；需要成长时由代码子类或对应公式自行实现。

`StatSystem`/`stat('spell_power')` 是独立通用数值系统，与已删除的 `SpellAttribute` 无关，保留供第三方按需使用；但核心效果不再自动读取任何属性 ID。

- C07 自测验证抽象 `SpellSchool` 注册、按钮与学派默认图/详情图由子类接管；C08 验证 `Spell` 按自定 `Level` 公式成长；A07/B04 验证旧属性系统与 `attr()` 已移除。

## 13. 审查报告修复与回归（2026-12-24）

依据 `localDocs/法术系统实现审查报告.md` 修复；回归项 R01–R11 已加入自检。

### 13.1 P1 缺陷

1. **① Coin.Row/Col 错用 Timer2**：`SpellTarget.Row/Col` 自定义与原生金币统一 `PixelToGridX/Y`；P2⑤b 僵尸/子弹 Col 同步走像素换算；无头/无 LawnApp 棋盘在 `ModNativeWorldApi.PixelToGridX/Y` 安全回退（版本常量几何）。
2. **② Query 往返有损**：`EntityQuery` 读写 `friendly`；无 Kind 写 `type:"entity"` 且 `{"statusId":...}` 仍解析为 EntityQuery；`GridItemType` 在 `Matches` 生效；`SpatialQuery` 新增 `X/Y`，fixed/point 读取自身坐标并往返。
3. **③ Triggered 双跑/丢状态**：`GraphEffect.OnChargeStart` 触发模式不再执行节点；`OnFire` 才运行一次并合并保存 Stateful，`OnExpire/OnRemove/OnInterrupt` 正常 tick/清理。
4. **④ TryCast 异常路径泄漏**：catch 中补 `Effect.OnInterrupt` + `Effect.OnRemove`，随后退款/置中断/移出活跃表。
5. **⑤ nearest_hostile/未知 target**：按施法者 Faction 选敌对（僵尸侧找植物、植物/玩家侧找僵尸）；未知 target 不退回僵尸，返回空并日志，加载期 `EffectGraph.UnknownTargets()` 进 `MagicLoadReport.Errors`。
6. **⑥ 伤害事件递归伤害归零**：引擎新增 `ModZombieDamageApi.IsInEvent` / `ModPlantDamageApi.IsInEvent`（Plant 派发期间显式线程标记）；`SpellTarget.Damage/Heal/ApplyStatus` 在事件窗口自动入 `SpellSystem.EnqueueDeferred`，Tick/`MagicGameplay.OnUpdateFrame`/`FlushDeferred` 在窗口外结算（每帧最多 64 项，异常隔离）；异常不再静默吞掉而记录日志。
7. **⑦ 拦截器顺序**：`TryCast` 对齐枚举/文档为 PreCast → Pay → ResolveTarget → ValidateEffect → Apply → PostCast；`SpellCastStarted` 在 Pay 后派发；后续任一阶段失败统一 `RefundPaidCost` 回滚已付费用；代码法术 Instant 副作用失败也退款。
8. **⑧ 双源 Binding**：删除 `SpellDefinition.Binding` 死字段；唯一来源 `Lifecycle.Binding`，加载器同步/读档兜底/示例全部更新。
9. **⑨ Spell 生命周期钩子**：抽象类新增虚拟 `OnChargeStart/OnChannelTick/CanInterrupt/OnTick/OnFire/OnExpire/OnInterrupt/OnRemove`，`SpellSideEffectAdapter` 全部转发并异常隔离。

### 13.2 P2 清理

- 自动施法 `CancelOnCasterDeath` 自相矛盾双条件改为显式“绑定实体失效即注销”，字段保留兼容旧存档；JitterSeed 改确定性 FNV 风格（稳定 Id + tick + 自增 Id，去除随机化字符串哈希）。
- Chain 身份键统一 `Targets.Key`（RuntimeHelpers 身份）；`Targets.DescribeTags` 提供派生标签。
- 阳光投影加成改存实体 KV `sun_value`（v4 持久化），不再复用 `ModCoin.Timer2`；普通投影仍按定义 15 结算、吸收子弹奖励 15+15。
- 删除 `DamageEffect.UseAttributeBonus` 死旗标及 EffectJson 的 `attrBonus` 序列化字段。
- `SpellPolicyRuntime.Tick` 增加 `MaxCastsPerTick=8`，同 tick 超限策略顺延到下一 tick。
- `SpellBindings` 删除死字段 `CancelWhenBoundGone`、未用 `RawOfKind` 与空 if；每 tick 预算只统计成功释放，失败不再挤占他人配额。
- `SpellSystem.ClearBoard` 注释明确“仅清法术主运行时”，完整棋盘清理用 `MagicGameplay.ClearBoardRuntime`；Triggered 轮询冗余分支合并。

### 13.3 创作自由度补齐（已落地部分）

- **资源闭环**：EffectGraph 新增 `add_resource` / `spend_resource`（别名 gain/consume/add_mana/spend_mana）；公式新增 `resource('id')` / `resourceMax('id')` / `res('id')`；`EnergyCost` 支持 `Formula`（JSON `resources[].amountFormula`），`SunCost/EnergyCost` 公式上下文改为完整 `SpellFormula.ContextFor(Cast)`（含棋盘、等级、Cast.Variables）；`spend_resource` 写 `resource_spent=1/0`。
- **逐目标公式**：`DamageNode/HealNode` 默认逐目标求值（`perTarget:false` 可恢复共享值）；新增 `for_each_target` 节点；公式变量 `target.health/target.maxHealth/target.healthPercent/target.hpPct/target.friendly/target.hostile/target.faction/target.x/y/row/col/target.sunValue/target.tagCount/target.tag.<tag>`；内嵌条件分支保持同一上下文。
- **内嵌查询 target**：Damage/Heal/ApplyStatus/ForEachTarget 的 `target` 可直接写 SpellQuery JSON 对象（或 `query` 字段），不再只认字符串名。
- **标签查询**：`EntityQuery.Tags`（全部匹配）往返兼容；派生标签含 kind、friendly/hostile、faction、来源（zombie_projectile/plant_projectile）、当前状态 Id、内容定义完整/短 Id；反应标签派发补点目标 Query 兜底及 Zone 每 tick 命中派发。
- **引擎事件触发白名单**：`trigger.when` / `trigger.event` 支持 `plant_died/plant_eaten/plant_planted/plant_removed/zombie_spawned/zombie_died/projectile_hit/plant_produced_sun/obstacle_placed/obstacle_removed/spell_completed` 与自定义事件名；`MagicGameplay` 已接入对应事件 → `SpellSystem.NotifyTrigger`；`zombie_in_cell` 仍为轮询条件。
- **公式表达力**：新增比较 `< <= > >= == !=`、逻辑 `&& || !`（返回 0/1）、`if(cond,a,b)`、`sign(x)`。
- **JSON 内容注册**：`spells.json` 根可新增 `coins / gridItems / zombieArchetypes / vfx / reactionSettings` 纯数据段；`vfx` 支持 color/radius/durationTicks/shape(ring|glow) 描述符并接入世界绘制；`spawn_plant` 节点按植物 Id 在目标格种植；`SpellVfxStyleRegistry` 支持按 Owner 清理。
- **Owner 透传**：`MagicContentLoader.LoadFile/LoadJson` 新增可选 `ownerId`（或 JSON 根 `"owner"`），短 Id 自动按该 Owner 命名空间注册；引擎 `RegisterGridItem/RegisterCoin/RegisterZombieArchetype` 新增 ownerOverride 重载并保留旧单参重载二进制兼容；MOD 卸载清理对应内容。
- **Autocast 数据模板**：`SpellDefinition` 支持 `autocast.intervalTicks/initialDelayTicks/jitterTicks/maxCasts/level/when/persistId`；新增 `SpellAutoCastApi.RegisterDefinition(board, entity, def)` 一键读取模板（条件为完整公式上下文）注册；内置法师向日葵/传送门墓碑的选项工厂读取其 JSON autocast 参数。真正绑定到第三方植物/物品仍需在内容生成回调中调用一行 RegisterDefinition（JSON 无植物行为回调段）。
- **加载诊断**：未知 effect target 进入 `MagicLoadReport.Errors`；无效公式在副作用/费用/持续时长路径带法术 Id 日志。

### 13.4 尚未完全消除的审查项（如实说明）

- 状态定义数值公式化与状态 `on_expire/on_apply` 效果钩子仍需引擎 `ModStatusRegistry` 扩展；当前状态行为仍以 C# `ModStatusBehavior`/定义数值为主。
- `zone` 仅圆形半径，尚未 JSON 化 row/column/rect 区域；可先用引擎事件/查询 + 逐目标节点组合。
- 纯 JSON 的自定义植物/僵尸/子弹行为回调仍须 C# 挂接；本轮已覆盖金币/格位物品/僵尸原型数据注册、VFX 外观描述符与自动施法模板。
- 全局 `loc.json` 单表、严格未知字段/未知 op 报错面板、多文件 locale 隔离仍待后续；未知 target 与多数加载错误已可进报告。
- 自定义状态标签与实体原生 tags 字段需引擎内容层增加；当前 Query.Tags 使用派生标签（kind/阵营/状态 Id/内容 Id）。

### 13.5 关卡内右下角「释放法术」按钮

根因：`TryGetSeedChooserButtonRect` 仅检查 `mSeedChooserScreen.mImitaterButton` 坐标；`mSeedChooserScreen` 对局中仍保留，导致可能误判为选卡界面并隐藏 `sReleaseButton`。现改为必须 `mSeedChooserScreen.mMouseVisible == true` 才视为选卡界面；关卡内右下角按钮（118×46，触摸可用）稳定显示，点击打开释放模式；目标选择时由右上角取消按钮接管。U07/U11 已断言关卡内可见/关闭图鉴恢复可见。

补充：已移除旧版进入关卡后的金色箭头引导气泡与「点右下角「释放法术」挑选法术」提示文字（MagicUI 中相关绘制与定时已删除）；右下角按钮本身带图标与文字，不再需要引导提示，也不会在通关奖励界面上出现。

### 13.6 冰墙视觉与本地化 MOD 目录美术解析

- 冰墙不再画成蓝底斜线占位框：新增 `art/images/ice_wall.png`（160×168，三柱冰晶/雪帽/裂纹/高光/星屑的透明贴图）；`IceWallBehaviour.OnDraw` 绘制冰晶贴图并在地面下方保留 6px 耐久条（>35% 青绿、否则红），贴图不可用时降级为半透明冰青晶体块而非蓝条纹占位框。
- 引擎 `ModResourceGuard.ResolveModDirectory` 现在按 `mod.json` 的 `id` 解析实际 MOD 目录（兼容 `Mods/魔法版` 这类本地化目录名映射 `magic_edition`）；`ModArtRegistry` 的注册校验与懒加载共用该解析。这样 `Mods/魔法版/art/images/` 下的冰墙贴图与可选 `choose_button_bg.png` 都能真正被找到（此前仅按 owner 目录名查找会报 Art file not found）。

### 13.7 法术书改版、释放规则与内容扩展（本轮 12 项）

1. **形态绑定**：`Spells/SpellAttachments.cs` 提供 `SpellAttachments` 形态级绑定表。植物形态键 `PlantKey(seedType 或 contentId, formIndex)` 覆盖原版/多形态/自定义植物与自定义多形态，每形态最多 1 个 Active + 任意多个 Passive；僵尸、子弹、格位物品、金币等其他对象仅允许 Passive，Active 一律拒绝并给出原因。JSON 根 `attachments` 支持 `target`（或 `kind/seedType/formIndex/contentId`）及 `active`/`passive`；违规写入加载 `Errors`。`TryBind/GetActive/GetPassives/Unbind/RemoveByOwner` 为第三方查询接口。
2. **法术书左下角**：原五个复选框全部移除，改为「专属」「排序」两个入口，点击打开官方 UI API 新增的右键菜单式弹出列表 `ModUIApi.OpenPopupMenu(ModPopupMenuSpec)`（`DotNETPvZ_Shared/Modding/ModUIPopupMenu.cs`）。专属列表五项可勾选、多选 OR、保持打开；排序列表默认 `解锁在前 / 字母正序 / 专属排序`，点击仅切换状态（解锁在前↔在后、字母正序↔倒序、专属排序↔正常排序），专属排序优先按专属分组再按字母；默认排序按解锁→专属→字母；点击外部或 Esc 关闭，非全屏、不占面板。
3. **无法支付不进选点**：`MagicSpellInput.PrecheckRelease` 在进入手动释放前校验解锁/带入/冷却/充能/公式化阳光与资源/血魔法释放者；`BeginTargeting` 防御性再次校验；失败只提示并保留法术书，不创建选点叠层。
4. **选择框贴合**：引擎 `ModNativeWorldApi.GetCellBounds/GetFieldBounds/GetCellTerrain` 统一格位矩形；默认格子选择框按完整细胞矩形绘制，不再有 +2/+6 偏移或 76×88 缩放。**坡度适配**：魔法版选格统一走 `ModNativeWorldApi.TryPickCell`（以坡度感知的 `GetCellBounds` 可见格框拾取，屋顶旧式 `PixelToGridY` 偏差不再选偏），格框/落点中心/冰墙、尖刺、召唤阵等格子法术自动贴合坡度；任意位置模式的“场地内”判定也改为指针落在实际格子矩形内，坡度地图上不会把坡外角落算作场地。
5. **冰墙入格**：`IceWallBehaviour.OnDraw` 用 `GetCellBounds` 的完整格子矩形绘制 `ice_wall.png` 与底部耐久条，降级晶体块也限制在格内。
6. **通关解锁提示**：`MagicProfileStore.RecordWinWithUnlocks` 收集本次通关新解锁的玩家可见法术；`MagicGameplay.OnLevelWon` 入队；`MagicUI.DrawWinUnlockNotices` 使用 `GetLevelMenuBounds` 在关卡菜单按钮下缘以带边框「已解锁：…」逐条向下排列，仅在已通关且 `IsAwardScreenShowing == false` 时显示，进入奖品/贵宾界面隐藏，切关清空。
7. **法术自定释放**：`SpellReleaseMode {Default,Object,Cell,Anywhere}`、`SpellReleaseRule {Mode,Predicate,RejectReason,Renderer}`、`SpellReleaseContext` 与 `SpellReleaseRenderContext`。JSON `"release": {mode, predicate, rejectReason, render:{shape,radius,thickness,color,fill}}`；`predicate` 可用 `pointer.* / field.in / cell.in,row,col,pool,roof,grass,dirt,land,plantable,hasPlant… / target.* / target.kind.*`。抽象 `Spell` 可重写 `ReleaseMode / CanReleaseAt / RenderRelease` 完全自定对象/格子/任意位置判定及选择渲染；未设置时按 Targeting 推导（Entity→对象、Point→格子、PointAndEntity/None→场地任意位置；全局 None 直接释放）并使用默认渲染。内置法术已显式配置（火球/毒雾/陨石/冰霜新星/奥术充能为场地任意；冰墙/尖刺/召唤阵/唤灵墓碑为格子；血祭/诅咒/闪电链/法术汲取/点金/净化为对应 predicate 对象）。`CastAtHit` 同样强制校验 release 规则。
8. **释放后回游戏**：全局无目标法术成功释放后关闭法术书回到游戏；非全局法术成功进入选点/取消/完成均正确关闭法术书与叠层。
9. **暂停**：所有法术书模式（Browse/Select/Release）`PauseGame=true`；进入法术界面即暂停。
10. **释放页不再按学院分类**：Release 模式隐藏学院栏，同一页列出本关全部已带入且符合筛选的可见法术，仍支持滚动/筛选/排序；Browse/Select 保留学院栏。
11. **空学院隐藏**：`GetVisibleSchools` 只返回至少注册了一个可见法术的学院；学院栏、点击命中、滚动与选中回退均基于此列表。
12. **引擎/内容扩展**：
   - 状态：`ModStatusDefinition` 新增 `DamagePerTickResolver / HealPerTickResolver / SpeedMultiplierResolver`（公式返回每层值，引擎再乘层数）与 `OnApplyHook / OnExpireHook / OnRemoveHook`；JSON 状态支持 `damagePerTickFormula / healPerTickFormula / speedMultiplierFormula / onApply|on_apply / onExpire|on_expire / onRemove|on_remove`，公式变量含 `stacks/remainingTicks/durationTicks/maxStacks/target.*`；到期/驱散/清空均触发生命周期钩子。
   - 区域：`ZoneNode/ZoneEffect` 新增 `shape: circle|row|column|rect` 及 `row/col/minRow/maxRow/minCol/maxCol`，JSON 可直接驱动；`SpellTarget` 僵尸列改用实体所属棋盘，离线/测试棋盘也正确。
   - 纯数据内容：JSON 根新增 `plants` 与 `projectiles` 段，配合 `ModContentRegistry.RegisterPlant/RegisterProjectile` 的 owner 透传重载可纯 JSON 注册数据定义。
   - 严格诊断：`EffectGraph.UnknownOps` 收集未知 op 并由加载器写入 `Errors`；未知根/法术字段写 `Warnings`；`MagicLoadReport.ToDisplayText()` 生成供面板展示的 ERROR/WARN 文本。未知 effect op 拒绝执行其语义（原样跳过并报错）。

### 13.8 第二轮补全：行为脚本、自动施法、命名空间 locale、两遍校验与诊断面板

- **纯 JSON 行为脚本**（`Spells/JsonBehaviour.cs`）：`plants[]` / `zombieArchetypes[]` / `projectiles[]` 的定义可带 `"behavior"`：
  - 植物事件：`onInitialize / onTick(可带 interval) / onFire / onFormEnter / onFormExit / onClick / onDie`；
  - 僵尸事件：`onSpawn / onUpdate(可带 interval) / onTakeDamage / onDeath`；
  - 子弹事件：`onInitialize / onUpdate(可带 interval) / onImpact / onPlantHit / onDie`。
  每种事件值可为 EffectGraph 数组，或 `{"interval":N,"effects":[...]}`；`onTick/onUpdate` 按实体累计调用计数与 interval 节流。事件图以触发实体为 `query_result` 目标执行（如 `add_sun`、`damage`、`heal`、`apply_status`、`play_vfx` 等全部现有节点）；加载器自动挂 `JsonPlantBehaviour / JsonZombieBehaviour / JsonProjectileBehaviour`，无需第三方 C# 回调。复杂任意命令式逻辑仍建议使用 C# Behaviour 子类。
- **第三方自动施法无需手写 RegisterDefinition**：`SpellDefinition` 新增 `AutoCastTargetKind / AutoCastTargetId / AutoCastTargetForm`；JSON `autocast.target` 支持 `"plant:owner:content"`、`griditem:...`、`coin:...`、`zombie:...`、`projectile:...` 或 `{"kind":"plant","id":"owner:content","formIndex":0}`。`MagicGameplay.SyncDeclarativeAutoCasts` 每帧扫描匹配实体并幂等注册（同实体同法术只注册一次），`AutoCastPersistId` 支持 `{row}/{col}/{saveId}/{spell}/{kind}` 占位；读档时 `RestoreAutoCast` 通过实体存档 Id/位置重建模板代理。`SpellAutoCastApi.BuildDefinitionOptions` 公开供第三方/宿主复用。
- **全局 loc / 按归属命名空间**：`MagicLoc` 新增 `LoadForOwner(path, ownerId)`、`LoadTableForOwner(table, ownerId)`、`ownerId` 重载 `Get`、`RemoveOwner`、`OwnerCount`。JSON 根 `"locale": {...}` 在 `MagicContentLoader.LoadJson` 中自动进入当前 `owner` 的独立表（支持 flat key 或 `zh_cn` 语言分组），`Loc` 按内容归属查找后回退内置全局表；不同 MOD 同名键互不覆盖，卸载时 `OnAnyModUnloading` 调 `RemoveOwner`。
- **资源/状态 Id 两遍全量交叉校验**：定义全部加载完毕后执行 `MagicContentLoader.ValidateCrossReferences`：检查文件内重复资源/状态 Id；递归遍历根 JSON 所有对象（法术、反应、状态钩子、嵌套效果）校验每个非空 `statusId`、`resourceId`、资源 op 的 `resource/id` 以及 `resource('id') / resourceMax('id') / res('id')` 公式引用；缺失引用写 `Errors`，有效引用（含带前缀/短名兼容）通过。内置内容与 G11 有效案例均零错误。
- **严格诊断报告面板**（`Gameplay/MagicDiagnosticsUi.cs`）：`F8` 开关；启动时若 `LoadReport.Errors.Count > 0` 自动弹出；`Open(report)` 可展示任意报告；面板标题「法术内容加载诊断报告」，逐行显示 `ERROR:`（红）/`WARN:`（黄）及统计头，超出高度提示查看日志；`Esc`/`F8` 关闭，Session 生命周期，MOD 卸载时关闭并注销热键。`MagicLoadReport.ToDisplayText()` 为面板同源文本。
- 自测新增 G11（两遍引用校验有效/缺失 + 面板开合绘制）与 G12（声明式 autocast 自动挂接幂等/真实施放、JSON 植物/子弹行为脚本解析与 EffectGraph 执行、owner locale 隔离），并扩展 G10 严格 op/字段报告。

自测增加 G01–G12（绑定/释放规则/代价预检/状态公式钩子/zone 形状/空学院与排序/代码法术渲染覆盖/JSON 内容与附件/通关解锁提示/严格报告/两遍交叉引用与诊断面板/行为脚本与声明式自动施法/locale 隔离）与 U08b/U15b（代价不足不进选点、排序弹层切换），并更新 U07/U08/U14/U15 适配暂停、统一释放页与弹出列表。

### 13.9 第六轮：通关奖励卡片、关卡法术配置 API、视觉边界选择与关卡内渲染顺序

1. **移除右下角引导提示**：删除进入关卡后前 9 秒的「点右下角「释放法术」挑选法术」提示文字/引导气泡，只保留右下角按钮本体。
2. **通关奖励界面让位原生卡片**：`MagicUI.UpdateGameChrome` 每帧检测 `ModNativeWorldApi.IsAwardScreenShowing(board)` 与 `IsLevelComplete(board)`：奖励界面/通关状态下隐藏 `sReleaseButton / sChooserButton / sFx / sToast / sTargetOverlay` 并取消选点，通关解锁提示仅在「已通关但尚未进入奖励界面」时显示；MOD 世界特效不再从 `UIDraw` 覆盖层绘制（已移入棋盘内渲染顺序，见第 5 条），因此不会再出现「奖励界面不画种子包卡片、反而盖上 MOD 文字」的问题。U17 断言奖励界面显示时所有 MOD 覆盖控件均不可见、离开奖励界面后恢复。
3. **关卡法术配置 API（传送带等无选卡界面关卡）**：`Gameplay/MagicLevelLoadout.cs`：
   - 按关卡号：`MagicLevelLoadout.SetLevelSpells(level, ids[, allowLocked])` / `SetLevelLoadout`、`ClearLevelSpells(level)`、`TryGetLevelSpells`、`HasLevelRule`；
   - 按棋盘实例（只影响当前这一局）：`SetBoardSpells(board, ids[, allowLocked])` / `SetBoardLoadout`、`ClearBoardSpells(board)`、`TryGetBoardSpells`；
   - 查询：`ResolveRule(board)`、`HasRule`、`GetAvailableSpellIds(board)`、`IsAvailable(board, spellDef|id)`、`IsUnlockedFor(board, spellDef)`、`ClearAll()`。
   优先级：棋盘实例规则 > 关卡号规则 > 玩家存档 `BattleLoadout`；规则存在时完全替代玩家带入法术（空集合表示本关禁用全部法术）；`allowLocked` 默认 `true` 可强制配发未解锁法术，`false` 时按玩家进度判断解锁；未知/重复 Id 自动忽略/去重。规则只在运行时存在、不写入玩家存档，MOD 卸载时由 `MagicGameplay` 清理。其他 MOD 可在自身 `LevelStarted` 事件中调用，例如 `MagicLevelLoadout.SetLevelSpells(level, "magic_edition:fireball", "magic_edition:ice_wall")`。S01–S02 覆盖优先级、空规则、强制解锁与回退。
4. **按图像/视觉边界选择对象**：引擎新增 `Modding/ModVisualBoundsApi.cs`：
   - `ModVisualBounds { X, Y, Width, Height, IsValid, Right, Bottom, CenterX, CenterY, Radius(外接圆半对角线), Contains(x,y), DistanceTo(x,y), Inflate(pad), FromLTRB(l,t,r,b) }`（坐标系为 800×480 逻辑虚拟屏，与指针/`ModDrawApi`/`GetCellBounds` 一致）；
   - `ModVisualBoundsApi.GetPlantBounds(ModPlantView) / GetZombieBounds / GetProjectileBounds / GetCoinBounds(ModCoin) / GetGridItemBounds(ModGridItem) / GetNativeCoinBounds / GetNativeGridItemBounds / GetNativeMowerBounds / GetEntityBounds(board, entity)` 与对应 `TryGet*Bounds` out 重载。植物/僵尸按实际重动画可见轨道贴图（矩阵变换后包围盒，过滤不可见图层/零尺寸帧/空轨道）计算，无重动画时回退回退贴图或格位/锚点近似，保证始终有效。
   魔法版所有「对象」目标（选择圈、命中判定、最近目标吸附、目标预览、受影响范围圈、`CastAtHit`/`TargetAim` 落点）：`SpellTarget.TryGetVisualBounds/VisualBounds/VisualCenterX/Y/VisualRadius` 取视觉包围盒；`SpellReleaseRules.Evaluate` 用包围盒距离（图像内为 0）替代到锚点的距离；冰墙因其贴图拉伸到整格，视觉边界取整格绘制矩形。S03 覆盖包围盒数学、金币/冰墙视觉边界与回退。
5. **关卡内渲染顺序 API**：引擎新增 `Modding/ModWorldRenderOrderApi.cs`：
   - `ModWorldRenderLayer` 常量：`Backdrop 100000`、`Ground 200000`、`BeforeGraveStones 300999`、`GraveStones 301000`、`BeforePlants 301999`（植物/僵尸/子弹/小推车/粒子等全部场上对象之前，**法术特效推荐层**）、`Plants 302000`、`Zombies 303000`、`Boss 304000`、`Projectiles 305000`、`LawnMowers 306000`、`Particles 307000`、`Top 400000`、`Fog 500000`、`CoinBank 600000`、`TopUI 700000`、`AboveUI 800000`、`ScreenFade 900000`，`RowOffset 10000` 与 `ForRow(layer, row, offset)`；
   - `ModWorldRenderOrderApi.Register(id, zOrder, Action<ModDrawContext> draw)`（返回 `owner:local` 命名空间 Id，同 Id 重复注册即更新）、`Unregister(id)`、`SetZOrder(id, z)`、`TryGetZOrder(id, out z)`、`GetRegisteredIds()`、`ClearByOwner(owner)`（MOD 卸载时自动清理）；
   - `ModGridItemDefinition / ModCoinDefinition` 新增 `WorldZOrder`（默认 `ModWorldRenderLayer.Top`），生成的 `ModGridItem / ModCoin` 实例继承同名字段并可在运行时修改；JSON `coins / gridItems` 支持 `worldZOrder` 字段；
   - 实现：`Board.DrawGameObjects` 在收集 `aRenderList` 时调用 `ModWorldRuntime.CollectRenderItems`，把自定义格位物品（`RENDER_ITEM_MOD_GRID_ITEM`）、自定义金币（`RENDER_ITEM_MOD_COIN`）、注册绘制回调（`RENDER_ITEM_MOD_WORLD_DRAW`）作为普通 `RenderItem` 与植物/僵尸等按 `(mZPos, id)` 统一排序绘制；同 z 时按物品 `LayerOrder`、再按注册/生成顺序排序。回调内使用 `ModRendering.BeginOperation/EndOperation` + `FlushPending()` 提交并恢复外层批次，可调用 `ModDrawApi / ModUIPaint` 或 `ModDrawContext.DrawArt`。`ModWorldRuntime.Draw(g, board)` 仍保留为独立一次性入口。
   魔法版：`MagicUI.Initialize` 注册 `spell_world_fx` 于 `BeforePlants`，把毒雾/荆棘陷阱/召唤阵/吟唱条/延迟火球/弹体/VFX 与代码法术渲染（含 `SpellSystem.RenderCodeSpells`）从 UI 覆盖层迁入 `DrawWorldSpellFx(ModDrawContext)`，使其在植物、僵尸等所有对象之前绘制；冰墙与传送门墓碑定义 `WorldZOrder = BeforePlants`；UI 层 `sFx` 只保留通关解锁提示。S04–S07 覆盖注册/更新/注销/所有权、层常量、默认层、排序与运行时修改 `WorldZOrder`；自检共 228 项通过（`--mod-verify` PASS）。

### 13.10 第七轮：法术范围施加统一按图像/原版碰撞箱判定

1. `SpellTarget` 新增 `DistanceToPoint / IntersectsCircle / DistanceTo(SpellTarget)`，全部基于 `VisualBounds`（`ModVisualBoundsApi` 按实际重动画可见轨道贴图计算、回退原版 `mZombieRect` 等碰撞箱）。
2. 所有范围施加/选取判定由锚点 `X/Y` 改为视觉包围盒：`SpatialQuery` 圆形（`withinRadiusOf`）、`AreaSelector` 圆形（毒雾 `zone` 等）、`ChainSelector` 跳跃、`NearestQuery` / `NearestNSelector`、`SpellCurseEffect` 反射、`SpellSystem` 追踪弹体命中、`MagicContentLoader` 的 `zombie_in_cell` 触发。`SpellQuery` / `NearestQuery` 的 `self` 参照改取视觉中心。
3. `MagicUI.PreviewRadius` 改为使用 `spells.json` 同源的设计像素半径（含此前缺失的 `arcane_charge`），绘制时经 `DesignToScreenLength` 换算，使预览范围圈与实际施加范围完全一致。
4. 自检新增 C12：断言「锚点在圆外但碰撞箱已入圈 → 命中；锚点在圆内但碰撞箱完全在圈外 → 不命中」，并同步校准既有范围用例坐标；`--magic-selftest` 229 passed / 0 failed。

### 13.11 第八轮：释放预览范围圈 / 受影响圈支持自定义绘制

1. `Spells/SpellPreview.cs` 新增 `SpellPreview`、`SpellPreviewStyle`、`SpellPreviewRenderContext`、`SpellPreviewPainter`，把青色范围圈与黄色受影响圈统一为可定制入口；未配置时完全沿用原配色、半径换算、双环与填充，默认外观不变。
2. JSON：法术可加 `"preview": { "range": {...}, "affected": {...} }`，字段 `visible`、`shape`（`default`/`ring`/`disc`/`crosshair`/`none`）、`color`、`secondaryColor`、`thickness`、`fillAlpha`、`radius`（range 为设计像素、affected 为屏幕像素最小半径）、`extraRing`；`preview` 已加入严格字段白名单。
3. 代码：可重写 `Spell.RenderPreviewRange / RenderPreviewAffected(SpellPreviewRenderContext)`，或设置 `SpellDefinition.Preview.RangeRenderer / AffectedRenderer` 返回 `true` 单独接管某一圈；`SpellPreviewRenderContext.DrawDefault()` 可在自定义效果前复用默认圈。`SpellReleaseRenderContext` 同时提供 `DrawRangePreview / DrawAffectedPreview`，供 `RenderRelease` 整层接管时复用默认圈样式。
4. 自检新增 G13（JSON 样式解析、设计像素半径换算、代码渲染器接管与单独隐藏）；`--magic-selftest` 230 passed / 0 failed。
