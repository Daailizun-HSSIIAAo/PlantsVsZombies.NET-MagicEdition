using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Gameplay
{
	/// <summary>僵尸/精英法术表的一项：法术 Id 与法术表权重（Weight &lt;= 0 表示不参与抽取）。最终有效权重 = 法术定义默认权重 SpellDefinition.Weight × 本条目 Weight。</summary>
	public sealed class ZombieSpellPoolEntry
	{
		public string SpellId = string.Empty;
		public float Weight = 1f;

		public ZombieSpellPoolEntry() { }
		public ZombieSpellPoolEntry(string theSpellId, float theWeight = 1f) { this.SpellId = theSpellId ?? string.Empty; this.Weight = theWeight; }
		public ZombieSpellPoolEntry Clone() { return new ZombieSpellPoolEntry(this.SpellId, this.Weight); }
	}

	/// <summary>
	/// 僵尸/精英抽法术规则（支持部分字段覆盖，用于 全局默认 &lt; 原型/精英 &lt; 关卡 三档逐字段合并）：
	/// 字段为 null 表示本层未显式设置，回退低优先级层；Spells 显式设为空列表表示本层禁止抽法术。
	/// </summary>
	public sealed class ZombieSpellRollRule
	{
		public const int DefaultMaxDraws = 5;
		public static readonly float[] DefaultProbabilities = new float[] { 1f, 0.5f, 0.2f, 0.1f, 0.1f };
		/// <summary>系统1默认总抽取次数倍率（1~5 个法术）：1、1、1.5、2、2.5；超过 5 个时继续每次线性 +0.5。</summary>
		public static readonly float[] DefaultCostMultipliers = new float[] { 1f, 1f, 1.5f, 2f, 2.5f };
		/// <summary>系统1从第 2 个法术开始的总倍率线性增量：总倍率 = 1 + max(0, 总抽取次数 - 2) × 0.5。</summary>
		public const float DefaultCostStepMultiplier = 0.5f;

		/// <summary>第 1~5 次抽取的独立概率（默认 1, 0.5, 0.2, 0.1, 0.1，可任意单独调整每一项）。链式判定：上一次抽中才抽下一次。</summary>
		public float[] Probabilities;
		/// <summary>最多抽取个数（默认 5，且不超过 Probabilities 数组长度）。</summary>
		public int? MaxDraws;
		/// <summary>候选法术表（带权重，同一只怪不允许重复抽中同一个法术）。</summary>
		public List<ZombieSpellPoolEntry> Spells;
		/// <summary>是否启用抽取（默认 true）。</summary>
		public bool? Enabled;
		/// <summary>抽中法术挂在僵尸身上的自动施法间隔（tick，默认 180）。</summary>
		public int? CastIntervalTicks = null;
		/// <summary>系统1总抽取次数倍率的线性增量（默认 0.5：1~5 个法术对应 1、1、1.5、2、2.5；不是累乘）。保留旧属性名以兼容既有规则对象。null 向低优先级层回退。</summary>
		public float? CostStepMultiplier = null;
		/// <summary>可选：按总抽取次数（第1个、第2个……，从索引 0 起）逐项覆盖系统1的总倍率（作用于该次数下累计法强费用之和，0 表示本次总费用免费）。数组未覆盖到的次数回退为 1 + max(0, drawIndex - 1) × CostStepMultiplier 的线性值。仅影响系统1预算，系统2始终忽略。</summary>
		public float[] CostMultipliers;
		/// <summary>是否启用抽取的合成冲突过滤（默认 true）：①某配方的产物 F 已被本次抽取抽中，则不再抽该配方的任何材料法术；②候选法术 C 是某配方产物且该配方材料已全部包含在本次已抽中的法术里，则不直接抽 C。</summary>
		public bool? AvoidFusionDrawConflicts;

		public static ZombieSpellRollRule CreateDefault()
		{
			return new ZombieSpellRollRule { Probabilities = (float[])DefaultProbabilities.Clone(), MaxDraws = DefaultMaxDraws, Spells = null, Enabled = true, CastIntervalTicks = 180, CostStepMultiplier = DefaultCostStepMultiplier, CostMultipliers = null, AvoidFusionDrawConflicts = true };
		}

		public ZombieSpellRollRule Clone()
		{
			return new ZombieSpellRollRule
			{
				Probabilities = this.Probabilities != null ? (float[])this.Probabilities.Clone() : null,
				MaxDraws = this.MaxDraws,
				Spells = this.Spells != null ? this.Spells.Select(s => s.Clone()).ToList() : null,
				Enabled = this.Enabled,
				CastIntervalTicks = this.CastIntervalTicks,
				CostStepMultiplier = this.CostStepMultiplier,
				CostMultipliers = this.CostMultipliers != null ? (float[])this.CostMultipliers.Clone() : null,
				AvoidFusionDrawConflicts = this.AvoidFusionDrawConflicts
			};
		}

		public static ZombieSpellRollRule Merge(ZombieSpellRollRule global, ZombieSpellRollRule archetype, ZombieSpellRollRule level)
		{
			ZombieSpellRollRule result = CreateDefault();
			ZombieSpellRollRule[] layers = new ZombieSpellRollRule[] { global, archetype, level }; // 低到高
			foreach (ZombieSpellRollRule l in layers)
			{
				if (l == null) continue;
				if (l.Probabilities != null && l.Probabilities.Length > 0) result.Probabilities = (float[])l.Probabilities.Clone();
				if (l.MaxDraws.HasValue) result.MaxDraws = l.MaxDraws.Value;
				if (l.Spells != null) result.Spells = l.Spells.Select(s => s.Clone()).ToList();
				if (l.Enabled.HasValue) result.Enabled = l.Enabled.Value;
				if (l.CastIntervalTicks.HasValue) result.CastIntervalTicks = l.CastIntervalTicks.Value;
				if (l.CostStepMultiplier.HasValue) result.CostStepMultiplier = l.CostStepMultiplier.Value;
				if (l.CostMultipliers != null && l.CostMultipliers.Length > 0) result.CostMultipliers = (float[])l.CostMultipliers.Clone();
				if (l.AvoidFusionDrawConflicts.HasValue) result.AvoidFusionDrawConflicts = l.AvoidFusionDrawConflicts.Value;
			}
			if (result.MaxDraws < 1) result.MaxDraws = DefaultMaxDraws;
			if (result.Probabilities == null || result.Probabilities.Length == 0) result.Probabilities = (float[])DefaultProbabilities.Clone();
			if (result.Spells == null) result.Spells = new List<ZombieSpellPoolEntry>();
			if (result.CastIntervalTicks <= 0) result.CastIntervalTicks = 180;
			float step = result.CostStepMultiplier ?? DefaultCostStepMultiplier;
			result.CostStepMultiplier = (step <= 0f || float.IsNaN(step) || float.IsInfinity(step)) ? DefaultCostStepMultiplier : step;
			return result;
		}
	}

	/// <summary>
	/// 精英/僵尸抽法术子模块（位于 MagicLib，不修改全局僵尸原型定义，只作用于 elite_waves 出怪时抽中的这一只僵尸实例）：
	/// 通过反射挂接 EliteWaves.EliteWavesPostSpawnHooks：
	/// - 系统 1（SystemKind=1）：按 链式概率 + 权重 + 不重复 抽取；每次抽中原始费用 = 基础点数 × 该法术 Power，累计原始费用之和后乘以按总抽取数量取得的倍率，最后仅对总结果向上取整：
	///   累计费用 totalSpent = ceil(basePoints × ΣPower × Mul(总抽取数量))，与抽取顺序无关；Mul(1..5) 默认 1、1、1.5、2、2.5（CostMultipliers 可按总数量覆盖）。
	///   基础点数：已转化精英取 ElitePoints（转化时已扣原消耗）；显式配置规则的非精英取该原型的 ZombiePoints 或原版动态点数。已有普通/小鬼/路障默认不抽取，只有外部规则启用才走此路径。
	///   已转化精英的容量 = 已扣精英原消耗 + RemainingBudget（精英点数），钩子返回 totalSpent - 已扣原消耗，由宿主继续扣精英点数。
	///   非精英的容量 = RemainingZombieBudget（僵尸点数），其累计 totalSpent 写入 ZombiePointsSpent，由宿主从僵尸点数扣除，钩子返回值0、不占精英点数。
	///   候选会使加入后的最终累计费用超过容量的被过滤；因此法强>1会提高对应点数的法术消耗，同组法术不同抽取顺序费用相同。已转化精英即便法强<1也不会退回转化时已扣的原消耗。
	/// - 系统 2（SystemKind=2，含系统1下非预定动态怪）：直接临时抽取（链式概率 + 权重 + 不重复），不考虑精英点数/僵尸点数、不校验也不扣除两类预算；
	/// 抽中的法术绑定到这只僵尸实例身上定时自动施放（阵营 Zombie）；费用消耗与能否支付完全按法术自身 Cost 设计处理，本模块不做任何豁免。
	/// </summary>
	public static class ZombieSpellRollModule
	{
		private sealed class ReferenceComparer : IEqualityComparer<object>
		{
			public static readonly ReferenceComparer Instance = new ReferenceComparer();
			public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
			public int GetHashCode(object obj) { return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj); }
		}

		private sealed class CastSlot
		{
			public SpellDefinition Spell;
			public int IntervalTicks;
			public int NextTick;
		}

		private sealed class ZombieCastState
		{
			public WeakReference ZombieRef;
			public List<CastSlot> Slots = new List<CastSlot>();
		}

		private sealed class BoardCastBook
		{
			public readonly object Gate = new object();
			public readonly Dictionary<object, ZombieCastState> States = new Dictionary<object, ZombieCastState>(ReferenceComparer.Instance);
		}

		/// <summary>抽取到法术后的自定义挂接回调：返回 true 表示已由内容侧完成挂接（如按法术语义建立触发绑定），模块不再添加默认定时施法槽位。</summary>
		public delegate bool SpellRolledAttachment(object board, object zombie, SpellDefinition spell);

		private static readonly object sGate = new object();
		private static readonly ConditionalWeakTable<object, BoardCastBook> sBoards = new ConditionalWeakTable<object, BoardCastBook>();
		private static readonly Dictionary<string, SpellRolledAttachment> sAttachHandlers = new Dictionary<string, SpellRolledAttachment>(StringComparer.OrdinalIgnoreCase);
		private static ZombieSpellRollRule sGlobalRule = ZombieSpellRollRule.CreateDefault();
		private static readonly Dictionary<int, ZombieSpellRollRule> sByArchetypeId = new Dictionary<int, ZombieSpellRollRule>();
		private static readonly Dictionary<int, ZombieSpellRollRule> sByVanillaType = new Dictionary<int, ZombieSpellRollRule>();
		private static readonly Dictionary<string, ZombieSpellRollRule> sByCustomLevelId = new Dictionary<string, ZombieSpellRollRule>(StringComparer.OrdinalIgnoreCase);
		private static readonly Dictionary<int, ZombieSpellRollRule> sByAdventureLevel = new Dictionary<int, ZombieSpellRollRule>();
		private static readonly Dictionary<int, ZombieSpellRollRule> sByGameMode = new Dictionary<int, ZombieSpellRollRule>();

		private static readonly Random sRandom = new Random();
		private static IDisposable sHookHandle;
		private static Type sContextType;
		private static PropertyInfo sPropBoard, sPropZombie, sPropWave, sPropSystemKind, sPropConverted, sPropBaseType, sPropInitialArchetype, sPropFinalArchetype, sPropRemaining, sPropRemainingZombie, sPropZombieSpent;
		private static Func<object, int> sHookCallback;

		public static bool IsHookRegistered { get { return sHookHandle != null; } }

		public static void Initialize()
		{
			EnsureHookRegistered();
		}

		public static void Shutdown()
		{
			lock (sGate)
			{
				DetachEliteWaves();
				sBoards.Clear();
				sGlobalRule = ZombieSpellRollRule.CreateDefault();
				sByArchetypeId.Clear(); sByVanillaType.Clear(); sByCustomLevelId.Clear(); sByAdventureLevel.Clear(); sByGameMode.Clear();
				sAttachHandlers.Clear();
			}
		}

		/// <summary>注册指定法术被抽中后的自定义挂接处理器（按 SpellId 覆盖）；内容侧可借此为抽中的法术建立符合其语义的触发绑定。</summary>
		public static void RegisterSpellAttachment(string spellId, SpellRolledAttachment handler)
		{
			if (string.IsNullOrWhiteSpace(spellId) || handler == null) return;
			lock (sGate) sAttachHandlers[spellId.Trim()] = handler;
		}

		public static bool UnregisterSpellAttachment(string spellId)
		{
			if (string.IsNullOrWhiteSpace(spellId)) return false;
			lock (sGate) return sAttachHandlers.Remove(spellId.Trim());
		}

		public static void ClearSpellAttachments()
		{
			lock (sGate) sAttachHandlers.Clear();
		}

		// ================= 规则配置 API =================
		public static void SetGlobalRule(ZombieSpellRollRule rule) { lock (sGate) sGlobalRule = rule; }
		public static ZombieSpellRollRule GetGlobalRule() { lock (sGate) return sGlobalRule != null ? sGlobalRule.Clone() : null; }

		public static void SetArchetypeRule(int archetypeId, ZombieSpellRollRule rule)
		{
			lock (sGate) { if (rule == null) sByArchetypeId.Remove(archetypeId); else sByArchetypeId[archetypeId] = rule.Clone(); }
		}
		public static void SetArchetypeRule(string archetypeKey, ZombieSpellRollRule rule)
		{
			if (string.IsNullOrWhiteSpace(archetypeKey)) return;
			int id = ModContentRegistry.GetZombieArchetypeId(archetypeKey.Trim());
			if (id > 0) SetArchetypeRule(id, rule);
			else SpellLogger.Warn("ZombieSpellRollModule: unknown archetype key ignored: " + archetypeKey);
		}
		public static void ClearArchetypeRule(int archetypeId) { lock (sGate) sByArchetypeId.Remove(archetypeId); }

		public static void SetVanillaZombieRule(ZombieType type, ZombieSpellRollRule rule) { SetVanillaZombieRule((int)type, rule); }
		public static void SetVanillaZombieRule(int baseZombieType, ZombieSpellRollRule rule)
		{
			lock (sGate) { if (rule == null) sByVanillaType.Remove(baseZombieType); else sByVanillaType[baseZombieType] = rule.Clone(); }
		}
		public static void ClearVanillaZombieRule(ZombieType type) { SetVanillaZombieRule(type, null); }

		/// <summary>自定义关卡单独配置（优先级最高的关卡层；key 与 ModLevelRegistry.CurrentLevelId 对应）。</summary>
		public static void SetCustomLevelRule(string customLevelId, ZombieSpellRollRule rule)
		{
			if (string.IsNullOrWhiteSpace(customLevelId)) return;
			string key = customLevelId.Trim();
			lock (sGate) { if (rule == null) sByCustomLevelId.Remove(key); else sByCustomLevelId[key] = rule.Clone(); }
		}
		/// <summary>冒险关卡号配置（1~50）。</summary>
		public static void SetLevelRule(int adventureLevel, ZombieSpellRollRule rule)
		{
			lock (sGate) { if (rule == null) sByAdventureLevel.Remove(adventureLevel); else sByAdventureLevel[adventureLevel] = rule.Clone(); }
		}
		/// <summary>按游戏模式（GameMode 或 (int)GameMode）配置。</summary>
		public static void SetGameModeRule(GameMode gameMode, ZombieSpellRollRule rule) { SetGameModeRule((int)gameMode, rule); }
		public static void SetGameModeRule(int gameMode, ZombieSpellRollRule rule)
		{
			lock (sGate) { if (rule == null) sByGameMode.Remove(gameMode); else sByGameMode[gameMode] = rule.Clone(); }
		}
		public static void ClearAllRules()
		{
			lock (sGate)
			{
				sGlobalRule = ZombieSpellRollRule.CreateDefault();
				sByArchetypeId.Clear(); sByVanillaType.Clear(); sByCustomLevelId.Clear(); sByAdventureLevel.Clear(); sByGameMode.Clear();
			}
		}

		/// <summary>按 关卡（自定义关卡Id &gt; 冒险关号 &gt; 模式）&gt; 原型/精英（当前转化原型 &gt; 初始原型 &gt; 原版基础类型）&gt; 全局 逐字段合并出当前生效规则。</summary>
		public static ZombieSpellRollRule ResolveEffectiveRule(object board, int baseZombieType, int currentArchetypeId, int initialArchetypeId = 0)
		{
			int gameMode = -1, level = -1; string customLevelId = null;
			if (board != null)
			{
				try { gameMode = ModSceneQuery.GameMode(board); } catch { }
				try { level = ModSceneQuery.Level(board); } catch { }
				try { customLevelId = ModLevelRegistry.CurrentLevelId; } catch { }
			}
			ZombieSpellRollRule levelRule = null;
			lock (sGate)
			{
				if (!string.IsNullOrEmpty(customLevelId)) sByCustomLevelId.TryGetValue(customLevelId, out levelRule);
				if (levelRule == null && level >= 1 && level <= 50) sByAdventureLevel.TryGetValue(level, out levelRule);
				if (levelRule == null && gameMode >= 0) sByGameMode.TryGetValue(gameMode, out levelRule);

				ZombieSpellRollRule archRule = null;
				if (currentArchetypeId > 0) sByArchetypeId.TryGetValue(currentArchetypeId, out archRule);
				if (archRule == null && initialArchetypeId > 0 && initialArchetypeId != currentArchetypeId) sByArchetypeId.TryGetValue(initialArchetypeId, out archRule);
				if (archRule == null) sByVanillaType.TryGetValue(baseZombieType, out archRule);
				return ZombieSpellRollRule.Merge(sGlobalRule, archRule, levelRule);
			}
		}

		// ================= 抽取核心 =================
		/// <summary>法术费用 = 基础点数 × 法术强度 Power（向上取整为非负整数点数；Power 非法或负数按 0 处理）。</summary>
		public static int ComputeSpellCost(int basePoints, float power)
		{
			return ComputeSpellCost(basePoints, power, 1f);
		}

		/// <summary>带抽取序号倍率的法术费用 = 基础点数 × Power × 抽取倍率（向上取整为非负整数点数；倍率非法或为负按 0 处理）。</summary>
		public static int ComputeSpellCost(int basePoints, float power, float drawMultiplier)
		{
			if (basePoints <= 0) return 0;
			if (float.IsNaN(power) || float.IsInfinity(power) || power < 0f) power = 0f;
			if (float.IsNaN(drawMultiplier) || float.IsInfinity(drawMultiplier) || drawMultiplier < 0f) drawMultiplier = 0f;
			double cost = Math.Ceiling(basePoints * (double)power * (double)drawMultiplier - 1e-6);
			if (cost >= int.MaxValue) return int.MaxValue;
			return Math.Max(0, (int)cost);
		}

		private static double EffectivePower(float power)
		{
			return float.IsNaN(power) || float.IsInfinity(power) || power < 0f ? 0d : power;
		}

		private static int ComputeCumulativeCost(int basePoints, double powerSum, float totalMultiplier)
		{
			if (basePoints <= 0 || powerSum <= 0d) return 0;
			if (float.IsNaN(totalMultiplier) || float.IsInfinity(totalMultiplier) || totalMultiplier < 0f) totalMultiplier = 0f;
			double raw = basePoints * powerSum;
			double cost = Math.Ceiling(raw * (double)totalMultiplier - 1e-6);
			if (double.IsNaN(cost) || cost <= 0d) return 0;
			return cost >= int.MaxValue ? int.MaxValue : (int)cost;
		}

		/// <summary>
		/// 多次抽取的累计法术点数费用：每次原始费用 = 基础点数 × 该法术 Power，累计后统一乘「总抽取次数对应的倍率」再向上取整：
		/// ceil(basePoints × ΣPower × totalMultiplier)。结果只取决于最终抽中的法术集合与数量，不取决于抽取顺序。
		/// 非法/负数/非有限 Power 按 0；总倍率非法/负数按 0。
		/// </summary>
		public static int ComputeCumulativeSpellCost(int basePoints, IList<float> spellPowers, float totalMultiplier)
		{
			if (spellPowers == null || spellPowers.Count == 0) return 0;
			double sum = 0d;
			for (int i = 0; i < spellPowers.Count; i++) sum += EffectivePower(spellPowers[i]);
			return ComputeCumulativeCost(basePoints, sum, totalMultiplier);
		}

		/// <summary>
		/// 获取总共抽到第 drawIndex+1 个法术（drawIndex 从 0 起）时的累计法强费用总倍率。
		/// 优先取 rule.CostMultipliers[drawIndex]（有效且 &gt;=0 时），否则回退线性值 1 + max(0, drawIndex - 1) × CostStepMultiplier，默认 1、1、1.5、2、2.5……
		/// </summary>
		public static float GetCostMultiplier(ZombieSpellRollRule rule, int drawIndex)
		{
			if (drawIndex < 0) return 1f;
			if (rule != null && rule.CostMultipliers != null && drawIndex < rule.CostMultipliers.Length)
			{
				float m = rule.CostMultipliers[drawIndex];
				if (!float.IsNaN(m) && !float.IsInfinity(m) && m >= 0f) return m;
			}
			if (drawIndex == 0) return 1f;
			float step = (rule != null && rule.CostStepMultiplier.HasValue) ? rule.CostStepMultiplier.Value : ZombieSpellRollRule.DefaultCostStepMultiplier;
			if (step <= 0f || float.IsNaN(step) || float.IsInfinity(step)) step = ZombieSpellRollRule.DefaultCostStepMultiplier;
			double val = drawIndex == 1 ? 1d : 1d + (double)step * (drawIndex - 1);
			if (double.IsNaN(val) || val >= float.MaxValue) return float.MaxValue;
			return (float)val;
		}

		/// <summary>
		/// 纯抽取算法（无副作用、不写存档、不依赖棋盘，便于自检与复用）：
		/// - 第 i 次抽取独立概率 probs[i-1]：若概率 &lt;= 0 或随机判定未中，立即停止后续所有抽取（必须上一次抽中才抽下一次）；
		/// - useBudget=true 时：每个抽中法术先记原始费用 = basePoints × Power（不取整、不乘倍率）；累计原始费用之和后，乘以按最终总抽取次数 n 取得的倍率 GetCostMultiplier(rule, n-1)，最后一次向上取整：totalSpent = ceil(basePoints × ΣPower × Mul(n))。默认 n=1..5 倍率 1、1、1.5、2、2.5。Power为NaN/Inf/负数按0，倍率非法/负数按0。
		///   basePoints 是僵尸点数或精英点数；费用只取决于最终抽中的法术集合与数量，与抽取顺序无关。中间累计不分别取整，只在最终计费时取整。
		/// - remainingCapacity 是该怪可用的总点数上限：试探候选时计算「若抽中它后最终总数 n+1 的累计费用 ceil(basePoints × (Σ已有Power + 候选Power) × Mul(n+1))」是否 ≤ remainingCapacity；买不起的候选被跳过，候选为空才停止并保留已抽结果；
		/// - 候选 = 法术表中「未在本只怪抽中过 + 权重 &gt; 0 + 法术存在 + 未触发合成冲突过滤(AvoidFusionDrawConflicts) +（启用预算时）加入后累计费用不超过容量」；候选为空立即停止并保留当前配置，否则按权重随机抽 1 个；
		/// - totalSpent 返回 useBudget=true 时最终累计点数消耗（封顶 int.MaxValue）；useBudget=false 时忽略点数、法强、倍率与容量，返回 0。
		/// </summary>
		public static List<SpellDefinition> RollSpells(ZombieSpellRollRule rule, int basePoints, int remainingCapacity, bool useBudget, Func<double> nextUnit, out int totalSpent)
		{
			totalSpent = 0;
			List<SpellDefinition> results = new List<SpellDefinition>();
			if (rule == null || rule.Enabled == false || rule.Spells == null || rule.Spells.Count == 0) return results;

			float[] probs = rule.Probabilities != null && rule.Probabilities.Length > 0 ? rule.Probabilities : ZombieSpellRollRule.DefaultProbabilities;
			int maxDraws = rule.MaxDraws ?? ZombieSpellRollRule.DefaultMaxDraws;
			if (maxDraws <= 0) maxDraws = ZombieSpellRollRule.DefaultMaxDraws;
			maxDraws = Math.Min(maxDraws, probs.Length);

			// 预解析合法法术池（同一 SpellId 多条时合并权重）
			Dictionary<string, ZombieSpellPoolEntry> merged = new Dictionary<string, ZombieSpellPoolEntry>(StringComparer.OrdinalIgnoreCase);
			foreach (ZombieSpellPoolEntry e in rule.Spells)
			{
				if (e == null || string.IsNullOrWhiteSpace(e.SpellId) || e.Weight <= 0f || float.IsNaN(e.Weight)) continue;
				SpellDefinition def = MagicSpellCatalog.Get(e.SpellId);
				if (def == null || !def.IsActive) continue;
				ZombieSpellPoolEntry existing;
				if (merged.TryGetValue(def.Id, out existing)) existing.Weight += e.Weight;
				else merged[def.Id] = new ZombieSpellPoolEntry(def.Id, e.Weight) { SpellId = def.Id };
			}
			if (merged.Count == 0) return results;
			// 固定遍历顺序，保证自检中给定 nextUnit 序列时结果可复现。
			List<ZombieSpellPoolEntry> pool = merged.Values.OrderBy(x => x.SpellId, StringComparer.OrdinalIgnoreCase).ToList();
			Func<double> rand = nextUnit ?? DefaultNextUnit;
			HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			int spent = 0;
			double powerSum = 0d;
			int capStart = Math.Max(0, remainingCapacity);
			bool fusionFilter = rule.AvoidFusionDrawConflicts ?? true;
			SpellFusionRecipe[] fusionRecipes = fusionFilter ? SpellFusion.GetRecipes() : null;

			for (int i = 0; i < maxDraws; i++)
			{
				double p = probs[i];
				if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0d) break;
				if (p < 1d)
				{
					double u = rand();
					if (u >= p) break; // 本次未中 -> 链式终止，后面不再抽
				}

				// 新公式：先累加各法术的原始费用（基础点数 × Power），再按抽中后的总数量取总倍率，最后只在累计结果上向上取整。
				// 试探候选时按「加入该候选后的最终累计费用」比较容量；不计入抽取顺序，也不对单次或中间结果取整。
				int nextCount = results.Count + 1;
				float totalMultiplier = useBudget ? GetCostMultiplier(rule, nextCount - 1) : 1f;
				List<ZombieSpellPoolEntry> candidates = new List<ZombieSpellPoolEntry>();
				foreach (ZombieSpellPoolEntry e in pool)
				{
					if (used.Contains(e.SpellId)) continue;
					SpellDefinition def = MagicSpellCatalog.Get(e.SpellId);
					if (useBudget && ComputeCumulativeCost(basePoints, powerSum + EffectivePower(def.Power), totalMultiplier) > capStart) continue;
					if (GetEffectiveWeight(e) <= 0d) continue; // 法术表权重或法术默认权重为 0：本轮不参与权重随机
					if (fusionFilter && IsFusionDrawBlocked(def, results, fusionRecipes)) continue; // 合成冲突过滤
					candidates.Add(e);
				}
				if (candidates.Count == 0) break; // 所有法术都不满足/已抽完/权重全 0 -> 保留当前配置

				double totalWeight = 0d;
				foreach (ZombieSpellPoolEntry c in candidates) totalWeight += GetEffectiveWeight(c);
				ZombieSpellPoolEntry chosen = candidates[candidates.Count - 1];
				if (totalWeight > 0d)
				{
					double r = rand() * totalWeight;
					foreach (ZombieSpellPoolEntry c in candidates)
					{
						r -= GetEffectiveWeight(c);
						if (r < 0d) { chosen = c; break; }
					}
				}

				SpellDefinition picked = MagicSpellCatalog.Get(chosen.SpellId);
				results.Add(picked);
				used.Add(picked.Id);
				powerSum += EffectivePower(picked.Power);
				if (useBudget) spent = ComputeCumulativeCost(basePoints, powerSum, GetCostMultiplier(rule, results.Count - 1));
			}
			totalSpent = useBudget ? spent : 0;
			return results;
		}

		/// <summary>
		/// 判断候选法术是否因合成冲突而不应在本次抽取中直接抽出（drawnSoFar 为同一只怪本次抽取链已抽到的法术）：
		/// 规则1：某配方的产物 ResultSpellId 已在 drawnSoFar 中，且 candidate 是该配方的材料之一 -> 跳过；
		/// 规则2：candidate 是某配方的产物，且该配方全部材料（多重集）已包含在 drawnSoFar 中 -> 不直接抽该产物。
		/// </summary>
		public static bool IsFusionDrawBlocked(SpellDefinition candidate, IList<SpellDefinition> drawnSoFar, SpellFusionRecipe[] recipes = null)
		{
			if (candidate == null || string.IsNullOrEmpty(candidate.Id)) return false;
			SpellFusionRecipe[] list = recipes ?? SpellFusion.GetRecipes();
			if (list == null || list.Length == 0) return false;
			List<SpellDefinition> drawn = drawnSoFar != null ? drawnSoFar.Where(d => d != null && !string.IsNullOrEmpty(d.Id)).ToList() : new List<SpellDefinition>();

			for (int i = 0; i < list.Length; i++)
			{
				SpellFusionRecipe r = list[i];
				if (r == null || string.IsNullOrEmpty(r.ResultSpellId) || r.Materials == null || r.Materials.Count == 0) continue;
				// 规则1：产物已抽中，且候选是该产物的材料
				if (r.Materials.Any(m => SameSpellIdForFilter(m, candidate.Id)) && drawn.Any(d => SameSpellIdForFilter(r.ResultSpellId, d.Id)))
					return true;
				// 规则2：候选本身是产物，且配方材料已全部在本次已抽法术中
				if (SameSpellIdForFilter(r.ResultSpellId, candidate.Id))
				{
					bool materialsReady = r.Materials
						.GroupBy(m => m, StringComparer.OrdinalIgnoreCase)
						.All(g => drawn.Count(d => SameSpellIdForFilter(g.Key, d.Id)) >= g.Count());
					if (materialsReady) return true;
				}
			}
			return false;
		}

		private static bool SameSpellIdForFilter(string recipeSpellId, string defId)
		{
			if (string.IsNullOrEmpty(recipeSpellId) || string.IsNullOrEmpty(defId)) return false;
			if (string.Equals(recipeSpellId, defId, StringComparison.OrdinalIgnoreCase)) return true;
			SpellDefinition rd = MagicSpellCatalog.Get(recipeSpellId.Trim());
			return rd != null && string.Equals(rd.Id, defId, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>计算法术表某条目的有效抽取权重：法术默认权重 SpellDefinition.Weight × 条目 Weight；任一小于等于 0 或非法则返回 0。</summary>
		public static double GetEffectiveWeight(ZombieSpellPoolEntry entry)
		{
			if (entry == null || entry.Weight <= 0f || float.IsNaN(entry.Weight) || float.IsInfinity(entry.Weight)) return 0d;
			SpellDefinition def = MagicSpellCatalog.Get(entry.SpellId);
			if (def == null) return 0d;
			float sw = def.Weight;
			if (sw <= 0f || float.IsNaN(sw) || float.IsInfinity(sw)) return 0d;
			return (double)sw * (double)entry.Weight;
		}

		private static double DefaultNextUnit() { lock (sRandom) return sRandom.NextDouble(); }

		// ================= 运行时挂钩 elite_waves =================
		internal static void DetachEliteWaves()
		{
			lock (sGate)
			{
				IDisposable old = sHookHandle;
				sHookHandle = null;
				sContextType = null;
				sPropBoard = sPropZombie = sPropWave = sPropSystemKind = sPropBaseType = null;
				sPropConverted = sPropInitialArchetype = sPropFinalArchetype = sPropRemaining = null;
				try { old?.Dispose(); } catch (Exception ex) { SpellLogger.Warn("elite_waves detach: " + ex.Message); }
			}
		}
		private static void EnsureHookRegistered()
		{
			try
			{
				// 热更新时旧程序集可能仍在 AppDomain 中，只使用宿主当前发布的提供方。
				if (!ModLoader.TryGetLoadedModAssembly("elite_waves", out Assembly asm)) return;
				Type hooksType = asm.GetType("EliteWaves.EliteWavesPostSpawnHooks", false);
				MethodInfo reg = hooksType?.GetMethod("Register", BindingFlags.Public | BindingFlags.Static);
				if (reg == null) return;
				lock (sGate)
				{
					if (sHookHandle != null) return;
					if (sHookCallback == null) sHookCallback = OnEliteWavesPostSpawn;
					sHookHandle = reg.Invoke(null, new object[] { sHookCallback }) as IDisposable;
					if (sHookHandle != null) SpellLogger.Info("ZombieSpellRollModule attached to elite_waves PostSpawnHooks.");
				}
			}
			catch (Exception ex) { SpellLogger.Warn("ZombieSpellRollModule EnsureHookRegistered failed: " + ex.Message); }
		}

		private static void BindContextProperties(object ctxObj)
		{
			if (sContextType == ctxObj.GetType()) return;
			Type t = ctxObj.GetType();
			sPropBoard = t.GetProperty("Board"); sPropZombie = t.GetProperty("Zombie");
			sPropWave = t.GetProperty("Wave"); sPropSystemKind = t.GetProperty("SystemKind");
			sPropBaseType = t.GetProperty("BaseZombieType");
			sPropConverted = t.GetProperty("ConvertedToElite");
			sPropInitialArchetype = t.GetProperty("InitialArchetypeId");
			sPropFinalArchetype = t.GetProperty("FinalArchetypeId"); sPropRemaining = t.GetProperty("RemainingBudget");
			sPropRemainingZombie = t.GetProperty("RemainingZombieBudget"); sPropZombieSpent = t.GetProperty("ZombiePointsSpent");
			sContextType = t;
		}

		public static int OnEliteWavesPostSpawn(object ctxObj)
		{
			if (ctxObj == null) return 0;
			try
			{
				BindContextProperties(ctxObj);
				object board = sPropBoard != null ? sPropBoard.GetValue(ctxObj, null) : null;
				object zombie = sPropZombie != null ? sPropZombie.GetValue(ctxObj, null) : null;
				if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return 0;
				int wave = sPropWave != null ? Convert.ToInt32(sPropWave.GetValue(ctxObj, null)) : -1;
				int systemKind = sPropSystemKind != null ? Convert.ToInt32(sPropSystemKind.GetValue(ctxObj, null)) : 2;
				int baseType = sPropBaseType != null ? Convert.ToInt32(sPropBaseType.GetValue(ctxObj, null)) : 0;
				int initialArch = sPropInitialArchetype != null ? Convert.ToInt32(sPropInitialArchetype.GetValue(ctxObj, null)) : 0;
				int finalArch = sPropFinalArchetype != null ? Convert.ToInt32(sPropFinalArchetype.GetValue(ctxObj, null)) : 0;
				int remaining = sPropRemaining != null ? Convert.ToInt32(sPropRemaining.GetValue(ctxObj, null)) : 0;
				bool converted = sPropConverted != null && Convert.ToBoolean(sPropConverted.GetValue(ctxObj, null));

				int zombieArch = 0;
				try { zombieArch = ModContentRegistry.GetArchetypeIdOfZombie(zombie); } catch { }
				int currentArch = zombieArch > 0 ? zombieArch : finalArch > 0 ? finalArch : initialArch;

				ZombieSpellRollRule rule = ResolveEffectiveRule(board, baseType, currentArch, initialArch);
				bool useBudget = systemKind == 1;
				if (rule == null || rule.Enabled == false || rule.Spells == null || rule.Spells.Count == 0) return 0;

				int basePoints = ResolveBasePoints(board, wave, baseType, currentArch);
				// elite_waves 系统1 在 RunPostSpawnHooks 之前已按精英 ElitePoints 扣过「原消耗」。本模块以该原消耗作为已转化精英的基础点数；
				// 未转化的普通/非精英僵尸没有已扣原消耗，则以 ZombiePoints（或原版点数）为基础，从独立的僵尸点数预算扣除，不占精英点数。
				// 累计费用 = ceil(基础点数 × Σ各法术Power × 总数量对应倍率)，仅最终结果取整；抽取顺序不影响最终消耗。
				int originalPaid = 0;
				if (useBudget && converted && finalArch > 0)
				{
					try { originalPaid = Math.Max(0, ModContentRegistry.GetElitePoints(finalArch, board, wave)); } catch { originalPaid = 0; }
				}
				int costBase = originalPaid > 0 ? originalPaid : basePoints;
				bool chargeElitePoints = useBudget && originalPaid > 0;
				bool chargeZombiePoints = useBudget && !chargeElitePoints;
				int remainingZombie = chargeZombiePoints && sPropRemainingZombie != null ? Math.Max(0, Convert.ToInt32(sPropRemainingZombie.GetValue(ctxObj, null))) : 0;
				int totalAllowance = chargeElitePoints
					? (int)Math.Min(int.MaxValue, (long)Math.Max(0, remaining) + originalPaid)
					: remainingZombie;
				int totalSpent;
				List<SpellDefinition> rolled = RollSpells(rule, costBase, totalAllowance, useBudget, DefaultNextUnit, out totalSpent);
				if (rolled.Count > 0) AttachSpellsToZombie(board, zombie, rolled, rule.CastIntervalTicks ?? 180);

				if (!useBudget) return 0; // 系统2不考虑点数、不扣预算
				if (chargeZombiePoints)
				{
					// 非精英：从僵尸点数侧扣除本次累计法术消耗，返回0表示不占精英点数预算。
					if (sPropZombieSpent != null && totalSpent > 0) sPropZombieSpent.SetValue(ctxObj, totalSpent, null);
					return 0;
				}
				// 已转化精英只返回超出已扣 ElitePoints 的差额，不重复扣原消耗、也不为低于原消耗的情况退款。
				return Math.Max(0, totalSpent - originalPaid);
			}
			catch (Exception ex)
			{
				SpellLogger.Warn("ZombieSpellRollModule OnEliteWavesPostSpawn exception isolated: " + ex.Message);
				return 0;
			}
		}

		private static int ResolveBasePoints(object board, int wave, int baseType, int currentArch)
		{
			try
			{
				if (currentArch > 0)
				{
					int zp = ModContentRegistry.GetZombiePoints(currentArch, board, wave);
					if (zp > 0) return zp;
					int ep = ModContentRegistry.GetElitePoints(currentArch, board, wave);
					if (ep > 0) return ep;
				}
				int vp = ModContentRegistry.GetVanillaZombiePoints((ZombieType)baseType, board, wave);
				return Math.Max(0, vp);
			}
			catch { return 1; }
		}

		public static void AttachSpellsToZombie(object board, object zombie, List<SpellDefinition> spells, int intervalTicks = 180)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie) || spells == null || spells.Count == 0) return;
			BoardCastBook book = sBoards.GetValue(board, _ => new BoardCastBook());
			int now = SpellSystem.GetCurrentTick(board);
			int offset;
			lock (book.Gate)
			{
				ZombieCastState existing;
				offset = book.States.TryGetValue(zombie, out existing) && existing != null ? existing.Slots.Count * 25 : 0;
			}
			foreach (SpellDefinition def in spells)
			{
				if (def == null || string.IsNullOrEmpty(def.Id)) continue;
				// 已持有（抽取槽位或触发绑定）则不重复挂接。
				if (GetHeldSpells(board, zombie).Any(x => x != null && string.Equals(x.Id, def.Id, StringComparison.OrdinalIgnoreCase))) continue;

				SpellRolledAttachment handler = null;
				lock (sGate) sAttachHandlers.TryGetValue(def.Id, out handler);
				if (handler != null)
				{
					bool attached = false;
					try { attached = handler(board, zombie, def); }
					catch (Exception ex) { SpellLogger.Warn("ZombieSpellRollModule attach handler exception isolated (" + def.Id + "): " + ex.Message); }
					if (attached) continue;
				}

				lock (book.Gate)
				{
					ZombieCastState st;
					if (!book.States.TryGetValue(zombie, out st) || st == null)
					{
						st = new ZombieCastState { ZombieRef = new WeakReference(zombie), Slots = new List<CastSlot>() };
						book.States[zombie] = st;
					}
					if (st.Slots.Any(s => s.Spell != null && string.Equals(s.Spell.Id, def.Id, StringComparison.OrdinalIgnoreCase))) continue;
					st.Slots.Add(new CastSlot { Spell = def, IntervalTicks = Math.Max(30, intervalTicks), NextTick = now + 60 + offset });
					offset += 25;
				}
			}
		}

		/// <summary>
		/// 查询一只僵尸当前持有的法术（含抽取模块挂载的法术槽位，以及通过 SpellBindings 绑定到该僵尸身上的有效法术；按 Spell.Id 去重，保持先槽位后绑定的顺序）。
		/// 对已死亡但尚未被 Tick 清理的僵尸仍可读取槽位快照，供死亡事件结算使用。
		/// </summary>
		public static List<SpellDefinition> GetHeldSpells(object board, object zombie)
		{
			var result = new List<SpellDefinition>();
			if (board != null && zombie != null) CollectHeldSpells(board, zombie, result, null);
			return result;
		}

		internal static bool HasRollStates(object board)
		{
			if (!sBoards.TryGetValue(board, out var book)) return false;
			lock (book.Gate) return book.States.Count > 0;
		}

		// The render pass already has one grouped snapshot. Public queries still return
		// independent lists, including the death-event snapshot until Tick cleans it up.
		internal static void CollectHeldSpells(object board, object zombie, List<SpellDefinition> result,
			IReadOnlyList<SpellDefinition> bindings)
		{
			result.Clear();
			if (sBoards.TryGetValue(board, out var book))
			{
				lock (book.Gate)
				{
					if (book.States.TryGetValue(zombie, out var state) && state != null)
						foreach (CastSlot slot in state.Slots) AddUniqueHeld(result, slot?.Spell);
				}
			}
			try
			{
				if (bindings == null)
				{
					var single = new List<SpellDefinition>();
					SpellBindings.AppendZombieSpells(board, zombie, single);
					bindings = single;
				}
				for (int i = 0; i < bindings.Count; i++) AddUniqueHeld(result, bindings[i]);
			}
			catch (Exception ex) { SpellLogger.Warn("GetHeldSpells binding query exception isolated: " + ex.Message); }
		}

		private static void AddUniqueHeld(List<SpellDefinition> held, SpellDefinition spell)
		{
			if (spell == null || !spell.IsActive) return;
			for (int i = 0; i < held.Count; i++)
				if (string.Equals(held[i].Id, spell.Id, StringComparison.OrdinalIgnoreCase)) return;
			held.Add(spell);
		}

		/// <summary>移除指定僵尸由抽取模块挂载的全部法术（不影响 SpellBindings 绑定）；僵尸无记录时无副作用。</summary>
		public static bool ClearSpellsForZombie(object board, object zombie)
		{
			if (board == null || zombie == null) return false;
			BoardCastBook book = sBoards.GetValue(board, _ => new BoardCastBook());
			lock (book.Gate) return book.States.Remove(zombie);
		}

		public static void ClearBoard(object board)
		{
			if (board == null) return;
			sBoards.Remove(board);
		}

		/// <summary>清除已卸载内容提供的施法槽，避免旧法术的委托继续运行。</summary>
		public static void RemoveByOwner(string ownerId)
		{
			if (string.IsNullOrEmpty(ownerId)) return;
			foreach (KeyValuePair<object, BoardCastBook> entry in sBoards)
			{
				BoardCastBook book = entry.Value;
				lock (book.Gate)
				{
					foreach (object zombie in book.States.Keys.ToArray())
					{
						List<CastSlot> slots = book.States[zombie].Slots;
						slots.RemoveAll(s => string.Equals(s.Spell.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));
						if (slots.Count == 0) book.States.Remove(zombie);
					}
				}
			}
		}

		/// <summary>仅导出抽取槽位。数组保留槽序，等待时间相对当前棋盘的法术时钟。</summary>
		public static JArray ExportSnapshots(object board)
		{
			JArray result = new JArray();
			if (board == null || !sBoards.TryGetValue(board, out BoardCastBook book)) return result;
			int now = SpellSystem.GetCurrentTick(board);
			lock (book.Gate)
			{
				if (book.States.Count == 0) return result;
				foreach (ModZombieView z in ModSceneApi.GetZombies(board, false))
				{
					if (ModWaveApi.IsNonGameplayZombie(z.Zombie)) continue;
					if (!book.States.TryGetValue(z.Zombie, out ZombieCastState state)) continue;
					int saveId = ModSaveApi.GetEntitySaveId(z.Zombie);
					if (saveId < 0) continue;
					JArray slots = new JArray();
					foreach (CastSlot slot in state.Slots)
					{
						if (slot.Spell == null || !slot.Spell.IsActive || string.IsNullOrEmpty(slot.Spell.Id)) continue;
						slots.Add(new JObject
						{
							["spellId"] = slot.Spell.Id,
							["intervalTicks"] = slot.IntervalTicks,
							["nextTickIn"] = Math.Max(0, slot.NextTick - now)
						});
					}
					if (slots.Count != 0) result.Add(new JObject { ["entitySaveId"] = saveId, ["slots"] = slots });
				}
			}
			return result;
		}

		/// <summary>读档不经过出怪钩子，不重抽或扣预算。旧档无槽位数据时清空当前调度。</summary>
		public static int RestoreSnapshots(object board, JArray snapshots)
		{
			if (board == null) return 0;
			ClearBoard(board);
			if (snapshots == null || snapshots.Count == 0) return 0;
			Dictionary<int, object> byId = new Dictionary<int, object>();
			foreach (ModZombieView z in ModSceneApi.GetZombies(board, false))
			{
				if (ModWaveApi.IsNonGameplayZombie(z.Zombie)) continue;
				int id = ModSaveApi.GetEntitySaveId(z.Zombie);
				if (id >= 0) byId[id] = z.Zombie;
			}
			int now = SpellSystem.GetCurrentTick(board), count = 0;
			BoardCastBook book = new BoardCastBook();
			foreach (JObject record in snapshots.OfType<JObject>())
			{
				if (!(record["slots"] is JArray slots) || !byId.TryGetValue((int?)record["entitySaveId"] ?? -1, out object zombie)) continue;
				if (book.States.ContainsKey(zombie)) continue;
				ZombieCastState state = new ZombieCastState { ZombieRef = new WeakReference(zombie) };
				HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (JObject item in slots.OfType<JObject>())
				{
					SpellDefinition def = MagicSpellCatalog.Get((string)item["spellId"]);
					if (def == null || !seen.Add(def.Id)) continue;
					int remaining = Math.Max(0, (int?)item["nextTickIn"] ?? 0);
					state.Slots.Add(new CastSlot
					{
						Spell = def,
						IntervalTicks = Math.Max(30, (int?)item["intervalTicks"] ?? 180),
						NextTick = (int)Math.Min(int.MaxValue, (long)now + remaining)
					});
				}
				if (state.Slots.Count == 0) continue;
				book.States.Add(zombie, state);
				count += state.Slots.Count;
			}
			if (count > 0) sBoards.Add(board, book);
			return count;
		}

		/// <summary>由 MagicGameplay.OnBoardStep 调用，清理失效僵尸并驱动抽中法术的定时自动释放。</summary>
		public static void Tick(object board)
		{
			if (board == null) return;
			Initialize();
			BoardCastBook book = sBoards.GetValue(board, _ => new BoardCastBook());
			List<KeyValuePair<object, ZombieCastState>> snap;
			lock (book.Gate)
			{
				if (book.States.Count == 0) return;
				snap = book.States.ToList();
			}

			int now = SpellSystem.GetCurrentTick(board);
			List<object> dead = null;
			foreach (KeyValuePair<object, ZombieCastState> kv in snap)
			{
				object zombie = kv.Value.ZombieRef != null ? kv.Value.ZombieRef.Target : null;
				SpellTarget target = zombie != null ? SpellBindings.FindRawTarget(board, SpellEntityKind.Zombie, zombie) : default(SpellTarget);
				if (zombie == null || !target.IsValid || ModWaveApi.IsNonGameplayZombie(zombie))
				{
					if (dead == null) dead = new List<object>();
					dead.Add(kv.Key);
					continue;
				}
				foreach (CastSlot slot in kv.Value.Slots)
				{
					if (slot.Spell == null || now < slot.NextTick) continue;
					slot.NextTick = now + Math.Max(30, slot.IntervalTicks);
					TryCastFromZombie(board, target, slot.Spell);
				}
			}
			if (dead != null)
			{
				lock (book.Gate) foreach (object z in dead) book.States.Remove(z);
			}
		}

		private static void TryCastFromZombie(object board, SpellTarget target, SpellDefinition def)
		{
			try
			{
				if (!target.IsValid) return;
				SpellAimPoint aim = new SpellAimPoint { Valid = true, Row = target.Row, Col = target.Col, X = target.X, Y = target.Y };
				EntityCaster caster = new EntityCaster { Target = target, ExplicitFaction = SpellFaction.Zombie };
				SpellSystem.TryCast(board, def, caster, aim, null, out SpellCast cast);
			}
			catch (Exception ex) { SpellLogger.Warn("ZombieSpellRollModule cast exception isolated: " + ex.Message); }
		}
	}
}
