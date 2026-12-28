using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Lawn.Modding;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>内置派系枚举（兼容旧 JSON/API 的 School 字段）；新代码推荐继承抽象类 SpellSchool 并注册。</summary>
	public enum SpellSchoolKind { Arcane, Fire, Ice, Spirit, Curse, Light, Nature, Storm }
	public enum SpellTargetingMode { None, Point, Entity, PointAndEntity }
	public enum SpellEntityKind { Plant, Zombie, Projectile, Coin, GridItem, LawnMower }
	public enum SpellFaction { Plant, Zombie, Environmental }
	public enum SpellBinding { Caster, Location, Target, Board }
	public enum SpellCastState { Charging, Active, Dormant, Expired, Removed, Interrupted }
	public enum SpellLifecycleMode { Instant, CastTime, Channelled, Duration, Permanent, Triggered, Delayed, Repeating, Charged, Projectile }
	public enum ProjectileLostTargetBehavior { Fizzle, ContinueToPoint }
	public enum ObstacleKind { GraveStone, Ladder, Crater }
	/// <summary>法术可被哪些对象使用（内核归属分类；可组合）。Player=玩家主动施放，Plant=植物，Zombie=僵尸，Special=特殊对象（如子弹/投射物）。</summary>
	[Flags]
	public enum SpellUsageFlags { None = 0, Plant = 1, Zombie = 2, Player = 4, Special = 8 }
	/// <summary>由 UsableBy 推导的五个筛选类别：单一归属为专属，两个及以上归属为“非专有”。</summary>
	public enum SpellExclusivity { PlantExclusive, ZombieExclusive, PlayerExclusive, SpecialExclusive, NonExclusive }
	/// <summary>非玩家绑定对象的释放方式：Active=主动（点击释放），Passive=被动（自动/条件触发）。僵尸绑定的法术始终为 Passive。</summary>
	public enum SpellActivationMode { Active, Passive }

	/// <summary>一次施法的位置，独立于任何实体目标。可由 UI 拖拽命中点、格位或脚本构造。</summary>
	public struct SpellAimPoint
	{
		public bool Valid;
		public int Row;
		public int Col;
		public float X;
		public float Y;

		public static SpellAimPoint None { get { return default(SpellAimPoint); } }

		public static SpellAimPoint FromHit(ModUIWorldPoint theHit)
		{
			if (theHit == null || !theHit.Valid) return default(SpellAimPoint);
			return new SpellAimPoint { Valid = true, Row = theHit.Row, Col = theHit.Col, X = theHit.X, Y = theHit.Y };
		}

		public static SpellAimPoint FromCell(int theRow, int theCol, float theX, float theY)
		{
			return new SpellAimPoint { Valid = theRow >= 0 && theCol >= 0, Row = theRow, Col = theCol, X = theX, Y = theY };
		}
	}

	/// <summary>施法/持续/触发/弹体的跨阶段参数。默认值对应瞬发。</summary>
	public sealed class SpellLifecycle
	{
		public SpellLifecycleMode Mode = SpellLifecycleMode.Instant;
		public int DurationTicks;
		/// <summary>可选法术自定义持续时长公式（可使用 var/stat、cast.Variables 数值/布尔变量及绑定注入的 bindingCasts 等）；非空时优先于 DurationTicks。</summary>
		public string DurationFormula = string.Empty;
		public int TickIntervalTicks;
		public int Repeats;
		public int DelayedTicks;
		public int ChannelIntervalTicks = 20;
		public SpellBinding Binding = SpellBinding.Location;
		/// <summary>触发式：每 tick 的休眠条件（可空）；返回 true 则触发。</summary>
		public Func<SpellContext, bool> TriggerWhen;
		/// <summary>触发式：仅响应此事件名（空=也接受轮询）；由 SpellSystem.NotifyTrigger 投递。</summary>
		public string TriggerEvent = string.Empty;
		/// <summary>周期/引导的每次 tick 维护资源消耗（资源 Id + 次数）；null/空表示无。</summary>
		public string UpkeepResourceId = string.Empty;
		public int UpkeepAmount;
		/// <summary>Charged：蓄能上限（满溢自动释放）；默认 3。</summary>
		public int MaxCharges = 3;
		/// <summary>Projectile：每 tick 移动像素、命中半径、目标丢失策略。DurationTicks 指定最长飞行时间，省略时为 3600 帧。</summary>
		public float ProjectileSpeed = 14f;
		public float ProjectileHitRadius = 28f;
		public ProjectileLostTargetBehavior ProjectileLostTarget = ProjectileLostTargetBehavior.Fizzle;
		/// <summary>是否允许该施法实例写入棋盘存档。</summary>
		public bool PersistAcrossSave = true;
		public bool IsTimed { get { return this.DurationTicks > 0 || this.Repeats > 0 || this.Mode == SpellLifecycleMode.Delayed; } }
	}

	/// <summary>静态法术模板；运行期只读，同一法术释放 N 次只对应一个 Definition。</summary>
	public sealed class SpellDefinition
	{
		public string OwnerId = string.Empty;
		public string Id = string.Empty;
		public string Name = string.Empty;
		public string Description = string.Empty;
		public SpellSchoolKind School = SpellSchoolKind.Arcane;
		/// <summary>派系注册 Id（默认与 School 枚举小写一致；第三方可注册自定义派系 Id）。</summary>
		public string SchoolId = "arcane";
		private float mPower = 1f;
		/// <summary>法术强度（浮点，默认 1.0）：用于僵尸/精英抽法术容量与点数消耗（累计费用 = ceil(基础点数 × ΣPower × 总数量倍率)）、击杀能量（能量 += Power）与星星颜色；JSON 字段 "power"。合成产物未显式设定时由 SpellFusion 复用该累计公式但去掉基础点数：ceil(Σ原料Power × 原料数量倍率)（1..5 个原料 ×1、1、1.5、2、2.5）自动推断并写入。</summary>
		public float Power
		{
			get { return mPower; }
			set { mPower = value; HasExplicitPower = true; }
		}
		/// <summary>是否显式设定过法强（代码给 Power 赋值，或 JSON 含 "power" 字段）。false 时合成产物可自动推断法强。</summary>
		public bool HasExplicitPower { get; internal set; }
		/// <summary>写入系统推断/默认的法强值，不将其标记为“显式设定”。</summary>
		public void SetInferredPower(float value) { mPower = value; }
		/// <summary>法术默认权重（浮点，默认 1.0）：供僵尸/精英抽法术等按权重抽取使用。与法术表条目的 Weight 相乘得到有效权重（两者默认均为 1）；任一项为 0 时该法术不参与当次权重随机。JSON 字段 "weight"。</summary>
		public float Weight = 1f;
		/// <summary>true 表示仅能通过特殊机制（如法术合成）获得：自动解锁后也不会在选卡页候选中直接出现，且 TryToggleLoadout 拒绝直接选入。</summary>
		public bool FusionOnly;
		public string[] Tags = new string[0];
		public SpellTargetingMode Targeting = SpellTargetingMode.Entity;
		/// <summary>可使用该法术的对象集合；默认 Player。多选（如 Plant|Player）时 Exclusivity=NonExclusive。</summary>
		public SpellUsageFlags UsableBy = SpellUsageFlags.Player;
		/// <summary>植物/特殊等绑定对象的主动或被动模式；僵尸绑定会强制视为 Passive（见 EffectiveActivation）。玩家主动点击释放不受此限制。</summary>
		public SpellActivationMode Activation = SpellActivationMode.Active;
		public bool IsPlantBound { get { return (this.UsableBy & SpellUsageFlags.Plant) != 0; } }
		public bool IsZombieBound { get { return (this.UsableBy & SpellUsageFlags.Zombie) != 0; } }
		public SpellActivationMode EffectiveActivation { get { return this.IsZombieBound ? SpellActivationMode.Passive : this.Activation; } }
		public SpellExclusivity Exclusivity
		{
			get
			{
				SpellUsageFlags u = this.UsableBy & (SpellUsageFlags.Plant | SpellUsageFlags.Zombie | SpellUsageFlags.Player | SpellUsageFlags.Special);
				int count = ((u & SpellUsageFlags.Plant) != 0 ? 1 : 0) + ((u & SpellUsageFlags.Zombie) != 0 ? 1 : 0) + ((u & SpellUsageFlags.Player) != 0 ? 1 : 0) + ((u & SpellUsageFlags.Special) != 0 ? 1 : 0);
				if (count >= 2) return SpellExclusivity.NonExclusive;
				if (count == 1)
				{
					if ((u & SpellUsageFlags.Plant) != 0) return SpellExclusivity.PlantExclusive;
					if ((u & SpellUsageFlags.Zombie) != 0) return SpellExclusivity.ZombieExclusive;
					if ((u & SpellUsageFlags.Special) != 0) return SpellExclusivity.SpecialExclusive;
					return SpellExclusivity.PlayerExclusive;
				}
				return SpellExclusivity.PlayerExclusive;
			}
		}
		public bool IsUsableBy(SpellUsageFlags user) { return user != SpellUsageFlags.None && (this.UsableBy & user) != 0; }
		public SpellQuery Query;
		public SpellEffect Effect;
		public SpellCost Cost;
		/// <summary>true 时代码法术在 SideEffect 内通过 SpellSideEffectContext.PayCost 支付费用；SpellSystem 不再在副作用之外扣费。</summary>
		public bool CostManagedBySideEffect;
		/// <summary>代码法术实例（抽象 Spell 子类构造时自动挂接）；世界内释放渲染由 Spell.RenderCast 驱动。</summary>
		public Spell CodeSpell;
		/// <summary>代码法术用完/结束后保留“余辉”世界渲染的 tick 数；0 表示不做余辉。默认 24（约 0.4 秒以 60fps 计）。</summary>
		public int CastRenderDurationTicks = 24;
		// ---- JSON 可配置的自动施法模板（由宿主/SpellAutoCastApi.RegisterDefinition 挂到实际对象；间隔/延迟/抖动/上限/条件公式均可数据化）----
		public bool HasAutoCast;
		public int AutoCastIntervalTicks = 300;
		public int AutoCastInitialDelayTicks = 300;
		public int AutoCastJitterTicks = 30;
		public int AutoCastMaxCasts = 0;
		/// <summary>自动施法前判断公式（数学真值/比较/逻辑，可使用 resource()/stat()/var()；空或 1=恒通过）。</summary>
		public string AutoCastCondition = string.Empty;
		public string AutoCastPersistId = string.Empty;
		/// <summary>声明式自动施法宿主：目标实体种类（plant/griditem/coin/zombie/projectile）与内容 Id；非空时 MagicGameplay 自动为匹配实体注册，无需第三方生成回调手写 RegisterDefinition。</summary>
		public string AutoCastTargetKind = string.Empty;
		public string AutoCastTargetId = string.Empty;
		/// <summary>可选限定：仅匹配指定形态索引/变体（植物 formIndex，-1=全部形态）；默认 -1。</summary>
		public int AutoCastTargetForm = -1;
		public bool HasDeclarativeAutoCast { get { return this.HasAutoCast && !string.IsNullOrEmpty(this.AutoCastTargetKind) && !string.IsNullOrEmpty(this.AutoCastTargetId); } }
		public SpellLifecycle Lifecycle = new SpellLifecycle();
		/// <summary>释放方式规则：对象/格子/任意位置 + predicate + 自定义选择渲染；未设置时按 Targeting 默认推导与默认渲染。</summary>
		public SpellReleaseRule ReleaseRule;
		/// <summary>释放预览的范围圈/受影响圈样式与自定义绘制器；未设置时沿用框架默认。</summary>
		public SpellPreview Preview;
		public int CooldownTicks;
		public int CastRangeTiles = -1;
		public int CastTimeTicks;
		public string VfxId = string.Empty;
		public string CastVfxId = string.Empty;
		// ---- 卡组/图鉴/进度元数据 ----
		public int DeckCost = 1;
		public int UnlockCost;
		public bool StartsUnlocked;
		public string UnlockHint = string.Empty;
		public string IconGlyph = "*";
		/// <summary>充能池上限（>0 时首次施法/新关卡自动初始化充能池，配合 ChargeCost）。</summary>
		public int ChargeBankMax;
		/// <summary>充能池初始值（-1=与上限相同）。</summary>
		public int ChargeInitial = -1;
		public string SourceJson = string.Empty;
		public bool IsActive = true;
		public bool IsDataDriven;
		/// <summary>仅作为自动施法/内部效果载体，不在法术书/卡组中展示。</summary>
		public bool HiddenFromBook;
		/// <summary>法术按钮框内图片；为空时使用所属派系的默认法术图像。</summary>
		public SpellImageDefinition Image;
		/// <summary>右侧图鉴详情大图；为空时继承 Image，再为空则用派系默认图像/默认绘制。</summary>
		public SpellImageDefinition DetailImage;
		/// <summary>法术自定解锁条件（通过某关、击杀数、施法次数或自定义谓词）。</summary>
		public SpellUnlockCondition UnlockCondition;
	}

	/// <summary>一次释放的运行时实例；附加状态、计时归零等运行时数据只写在 Cast 上。</summary>
	public sealed class SpellCast
	{
		public long RuntimeId;
		public SpellDefinition Definition;
		public SpellCastState State = SpellCastState.Charging;
		public SpellAimPoint Aim;
		public List<SpellCaster> Casters = new List<SpellCaster>();
		public List<SpellTarget> Targets = new List<SpellTarget>();
		public SpellBinding Binding = SpellBinding.Location;
		public int RemainingTicks;
		public int TriggerCount;
		public Dictionary<string, object> Variables = new Dictionary<string, object>(StringComparer.Ordinal);
		// ---- 运行时（public 只读语义由 SpellSystem 维护；供效果子类/UI 查询）----
		public object BoardObject;
		public int StartedTick;
		public int ExpiresAtTick;
		public int NextTickAtTick = -1;
		public int NextChannelAtTick = -1;
		public int PendingApplyAtTick = -1;
		public int ChannelPaidTicks;
		public bool Paid;
		public bool Refunded;
		public bool Completed;
		public bool Interrupted;
		public string InterruptReason = string.Empty;
		public float ProjectileX, ProjectileY, ProjectileVelocityX, ProjectileVelocityY;
		public bool ProjectileStarted;
		internal bool TriggerInProgress;
		// 组合费用当前子项路径。仅结算时使用，退款凭据以可持久化的整数保存在 Variables。
		internal string CostPath = string.Empty;
		internal SpellCost PaidCost;
		internal Dictionary<SpellCost, int> ResolvedCosts;
		internal Random mRng;

		public bool IsLive { get { return this.State == SpellCastState.Charging || this.State == SpellCastState.Active || this.State == SpellCastState.Dormant; } }
		public bool IsDelayedPending { get { return this.State == SpellCastState.Active && this.PendingApplyAtTick >= 0 && !this.Completed; } }

		/// <summary>确定性随机源：首次访问时以 Variables["rngSeed"] 或 RuntimeId 初始化（回放稳定）。</summary>
		public Random Rng
		{
			get
			{
				if (this.mRng == null)
				{
					int seed = 0;
					object v;
					if (this.Variables.TryGetValue("rngSeed", out v) && v != null)
					{
						try { seed = v is int ? (int)v : Convert.ToInt32(v); } catch { seed = unchecked((int)this.RuntimeId); }
					}
					else seed = unchecked((int)(this.RuntimeId * 2654435761L) ^ this.StartedTick);
					this.Variables["rngSeed"] = seed;
					this.mRng = new Random(seed);
				}
				return this.mRng;
			}
		}
	}

	/// <summary>效果执行上下文：以后加参数不破坏 SpellEffect 子类签名。Rng 为确定性随机源。</summary>
	public sealed class SpellContext
	{
		public SpellBoard Board;
		public SpellCast Cast;
		internal SpellSystem.BoardRuntime Runtime;
		public Random Rng { get { return this.Cast != null ? this.Cast.Rng : new Random(); } }
		public object TheBoard { get { return this.Board != null ? this.Board.BoardObject : null; } }

		/// <summary>本次施法等级；各法术自行按需使用。</summary>
	}

	public sealed class SpellLogger
	{
		public static void Info(string theMessage) { try { Console.WriteLine("[magic_edition] " + theMessage); } catch { } }
		public static void Warn(string theMessage)
		{
			try { Console.WriteLine("[magic_edition][warn] " + theMessage); } catch { }
			try
			{
				// WinExe 没有控制台，警告同时落到临时诊断文件，便于排查实机运行期异常（例如 OnUpdateFrame 被隔离的异常）。
				File.AppendAllText(Path.Combine(Path.GetTempPath(), "magic_runtime_diag.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + theMessage + Environment.NewLine);
			}
			catch { }
		}
	}
}
