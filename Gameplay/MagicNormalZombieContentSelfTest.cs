// ============================================================================
// 内容侧自检：普通僵尸本体与精英怪的 1/3 临界锁血 / idle 3s / 实体 KV 存档恢复 /
// 原版死亡动画交接，以及精英怪原型、法术、合成配方、植物着火状态注册。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicNormalZombieContentSelfTest
	{
		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("normal-zombie (content)", RunTests);
		}

		private static ModZombieBehaviour Behaviour()
		{
			return BehaviourFor((int)ZombieType.ZOMBIE_NORMAL);
		}

		private static ModZombieBehaviour BehaviourFor(int zombieType)
		{
			// ZombieFor 存在 (int) 与 (int, out long) 两个重载，必须指定参数类型避免 AmbiguousMatchException
			MethodInfo m = typeof(ModVanillaObjectApi).GetMethod("ZombieFor", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(int) }, null);
			return m != null ? m.Invoke(null, new object[] { zombieType }) as ModZombieBehaviour : null;
		}

		private static ModZombieContext Context(object zombie)
		{
			MethodInfo m = typeof(ModContentRegistry).GetMethod("GetZombieContext", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			return m != null ? m.Invoke(null, new object[] { zombie }) as ModZombieContext : null;
		}

		private static int Int(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null ? Convert.ToInt32(f.GetValue(obj)) : -1;
		}

		private static float Float(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null ? Convert.ToSingle(f.GetValue(obj)) : -1f;
		}

		private static bool Bool(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null && f.GetValue(obj) is bool && (bool)f.GetValue(obj);
		}

		private static void Set(object obj, string field, object value)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			if (f != null) f.SetValue(obj, value);
		}

		private static bool ExpectedTriggerOk(SpellBindings.SpellBindingDetail d)
		{
			if (d == null || d.Spell == null || d.Options == null) return false;
			if (string.Equals(d.Spell.Id, MagicNormalZombieContent.SpellSummonNormal, StringComparison.OrdinalIgnoreCase))
				return (d.Options.Triggers & SpellBindingTriggers.Death) != 0;
			if (string.Equals(d.Spell.Id, MagicNormalZombieContent.SpellImpMarket, StringComparison.OrdinalIgnoreCase))
				return (d.Options.Triggers & SpellBindingTriggers.Interval) != 0 && d.Options.IntervalTicks == MagicNormalZombieContent.ImpSummonIntervalTicks;
			if (string.Equals(d.Spell.Id, MagicNormalZombieContent.SpellIgnite, StringComparison.OrdinalIgnoreCase))
				return (d.Options.Triggers & SpellBindingTriggers.ConditionPoll) != 0 && d.Options.MaxCasts == MagicNormalZombieContent.IgniteMaxCasts;
			return false;
		}

		private static bool RolledSpellsAndStarsOk(object board, object zombie, int minCount, int maxCount, out int markerCount, out int heldCount)
		{
			List<SpellDefinition> held = ZombieSpellRollModule.GetHeldSpells(board, zombie);
			heldCount = held.Count;
			var markers = ZombieSpellStarRenderer.BuildMarkers(board);
			markerCount = markers.Count;
			if (heldCount < minCount || heldCount > maxCount || markers.Count != heldCount) return false;
			if (held.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != heldCount) return false;
			if (held.Any(d => string.Equals(d.Id, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase))) return false;
			if (markers.Any(m => string.IsNullOrEmpty(m.SpellId) || !held.Any(d => string.Equals(d.Id, m.SpellId, StringComparison.OrdinalIgnoreCase)))) return false;
			SpellBindings.SpellBindingDetail[] details = SpellBindings.GetBindingDetails(board);
			if (details.Any(d => d != null && d.RawTarget != null && ReferenceEquals(d.RawTarget, zombie)
				&& d.Spell != null && string.Equals(d.Spell.Id, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase))) return false;
			foreach (SpellDefinition def in held)
			{
				SpellBindings.SpellBindingDetail match = details.FirstOrDefault(d => d != null && d.RawTarget != null
					&& ReferenceEquals(d.RawTarget, zombie) && d.Spell != null
					&& string.Equals(d.Spell.Id, def.Id, StringComparison.OrdinalIgnoreCase));
				if (match == null || !ExpectedTriggerOk(match)) return false;
			}
			return true;
		}

		private static object MakePostSpawnContext(Type ctxT, object board, object zombie, int archetypeId, int systemKind)
		{
			object c = Activator.CreateInstance(ctxT);
			ctxT.GetProperty("Board").SetValue(c, board, null);
			ctxT.GetProperty("Zombie").SetValue(c, zombie, null);
			ctxT.GetProperty("Wave").SetValue(c, 1, null);
			ctxT.GetProperty("SystemKind").SetValue(c, systemKind, null);
			ctxT.GetProperty("BaseZombieType").SetValue(c, (int)ZombieType.ZOMBIE_NORMAL, null);
			ctxT.GetProperty("ConvertedToElite").SetValue(c, archetypeId > 0, null);
			ctxT.GetProperty("FinalArchetypeId").SetValue(c, archetypeId, null);
			ctxT.GetProperty("RemainingBudget").SetValue(c, 0, null);
			return c;
		}

		private static void RunTests()
		{
			// 主用例 A11/A12 会按 owner 清理法术目录，重入内容侧注册后验证（同 owner 覆盖幂等）
			MagicNormalZombieContent.Initialize();
			object board = MagicSelfTest.NewBoard(0);
			ModZombieBehaviour beh = Behaviour();
			object z = MagicSelfTest.AddZombie(board, 270, 1, 300f, 200f, 9801);
			Set(z, "mHasHead", true);
			Set(z, "mHasArm", true);
			ModZombieContext ctx = Context(z);
			if (ctx != null) beh.OnSpawn(ctx);
			int damage = 20;
			uint flags = 0U;

			// ---- NZ01 非临界伤害不触发临界，返回 false 让原版正常结算 ----
			bool cancelNormal = beh.OnTakeDamage(ctx, ref damage, ref flags);
			MagicSelfTest.Check("NZ01 non-critical damage passes through (hp=270, -20 -> threshold=90)",
				ctx != null && !cancelNormal && damage == 20 && MagicNormalZombieContent.CriticalThreshold(270) == 90 && !MagicNormalZombieContent.IsAtCritical(z));

			// ---- NZ02 到达 1/3 临界点：取消本次伤害、锁血为 90、不进入原版死亡动画 ----
			int hpBefore = MagicNormalZombieContent.GetHealth(z);
			Set(z, "mBodyHealth", 100);
			damage = 20;
			bool cancelCritical = beh.OnTakeDamage(ctx, ref damage, ref flags);
			bool nz02 = cancelCritical && MagicNormalZombieContent.GetHealth(z) == 90
				&& !MagicNormalZombieContent.IsDeadOrDying(z) && Bool(z, "mHasHead") && !MagicNormalZombieContent.IsAtCritical(z);
			MagicSelfTest.Check("NZ02 reaching 1/3 locks hp=90, cancels damage, keeps head and skips vanilla death anim [before=" + hpBefore + "]", nz02);

			// ---- NZ03 发呆期间大伤害同样被取消，血量恒为 90、不前进不啃食 ----
			int big = 1800;
			bool cancelDuringStun = beh.OnTakeDamage(ctx, ref big, ref flags);
			beh.OnUpdate(ctx);
			bool nz03 = cancelDuringStun && MagicNormalZombieContent.GetHealth(z) == 90
				&& Math.Abs(Float(z, "mVelX")) < 0.0001f && !Bool(z, "mIsEating");
			MagicSelfTest.Check("NZ03 stun locks hp to 1/3, ignores 1800 damage, no movement/eating", nz03);

			// ---- NZ04 临界发呆状态经实体 KV 随存档保存，读档 OnSpawn 重建后恢复剩余 ticks 与定身 X ----
			string saved = ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1");
			string[] kvParts = saved != null ? saved.Split(';') : new string[0];
			float savedX;
			ctx.Data = null;
			beh.OnSpawn(ctx); // 模拟读档重建实例
			bool restored = kvParts.Length == 2 && kvParts[0] == "299"
				&& float.TryParse(kvParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out savedX)
				&& Math.Abs(savedX - 300f) < 0.0001f
				&& ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1") == saved
				&& ctx.Data != null;
			MagicSelfTest.Check("NZ04 critical stun persisted via entity KV and restored on reload [kv=" + saved + "]", restored);

			// ---- NZ05 发呆 3s（300 ticks，含上面 1 tick）= 299 次仍存活，第 300 次交回原版死亡动画 ----
			for (int i = 0; i < MagicNormalZombieContent.CriticalStunTicks - 2; i++) beh.OnUpdate(ctx);
			bool beforeExpiry = !MagicNormalZombieContent.IsDeadOrDying(z)
				&& MagicNormalZombieContent.GetHealth(z) == 90
				&& Math.Abs(ctx.X - 300f) < 0.0001f;
			beh.OnUpdate(ctx);
			bool afterExpiry = MagicNormalZombieContent.IsDeadOrDying(z) && MagicNormalZombieContent.GetHealth(z) == 0
				&& ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1") == null;
			MagicSelfTest.Check("NZ05 idle 3s then hands off to vanilla death animation at 300 ticks and clears KV", beforeExpiry && afterExpiry);

			// ---- NZ06 内容侧注册完整：4 法术、合成配方、植物着火状态、本体/精英原型 ----
			bool spells = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellSummonNormal) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellImpMarket) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellZombieMarket) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellIgnite) != null;
			bool recipe = Array.Exists(SpellFusion.GetRecipes(), r => r != null && r.Id == MagicNormalZombieContent.RecipeZombieMarket);
			bool status = ModStatusRegistry.GetStatusDefinition(MagicNormalZombieContent.BurnStatusId) != null;
			bool archetypes = ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedNormalId) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedEliteId) > 0
				&& ModContentRegistry.GetZombieArchetypeId("magic_edition:normal_zombie_imp_summoned") <= 0;
			SpellDefinition impMarketDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellImpMarket);
			SpellDefinition zombieMarketDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellZombieMarket);
			bool powersOk = impMarketDef != null && Math.Abs(impMarketDef.Power - 1.5f) < 1e-5f
				&& zombieMarketDef != null && !zombieMarketDef.HasExplicitPower && Math.Abs(zombieMarketDef.Power - 2.25f) < 1e-4f;
			MagicSelfTest.Check("NZ06 content registration (4 spells/fusion recipe/plant burn status/4 archetypes; imp uses vanilla directly) + xiaogui_naoshi Power=1.5, jiangshi_naoshi has no explicit Power and inferred 1.0×1.5×1.5=2.25", spells && recipe && status && archetypes && powersOk);

			// ---- NZ06b 小鬼直接召唤原版，不继承普通僵尸行为（没有 1/3 临界呆立锁血特性），且必为非精英 ----
			ModZombieArchetypeDefinition normalDef = ModContentRegistry.GetZombieArchetype(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedNormalId));
			ModZombieArchetypeDefinition elite1Check = ModContentRegistry.GetZombieArchetype(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id));
			ModZombieArchetypeDefinition elite2Check = ModContentRegistry.GetZombieArchetype(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id));
			bool impNoTrait = BehaviourFor((int)ZombieType.ZOMBIE_IMP) == null
				&& ModContentRegistry.GetZombieArchetypeId("magic_edition:normal_zombie_imp_summoned") <= 0;
			bool normalKeepsTrait = normalDef != null && normalDef.Behaviour != null && elite1Check != null && elite1Check.Behaviour != null
				&& elite2Check != null && elite2Check.Behaviour != null;
			// 无头环境不能构造真实 Zombie（GameObject.Reset 依赖真实 LawnApp），这里校验原版生成入口的参数约束与策略枚举；
			// 实际原版小鬼生成 + 非精英策略在真实 DX 运行与 host selftest 中验证。
			object impBoard = MagicSelfTest.NewBoard(0);
			bool vanillaApiOk = ModContentRegistry.SpawnVanillaZombieAt(null, 2, 360, (int)ZombieType.ZOMBIE_IMP, ModZombieElitePolicy.MustNotBeElite) == null
				&& ModContentRegistry.SpawnVanillaZombieAt(impBoard, 2, 360, -1, ModZombieElitePolicy.MustNotBeElite) == null
				&& ModContentRegistry.SpawnVanillaZombieAt(impBoard, 2, 360, (int)ZombieType.NUM_ZOMBIE_TYPES, ModZombieElitePolicy.MustNotBeElite) == null
				&& (int)ModZombieElitePolicy.MustNotBeElite == 2;
			try { SpellBindings.ClearBoard(impBoard); } catch { }
			try { ZombieSpellRollModule.ClearBoard(impBoard); } catch { }
			MagicSelfTest.Check("NZ06b summoned imp is vanilla ZOMBIE_IMP (no custom archetype/behaviour/critical-stun trait) with MustNotBeElite path; normal/elites keep trait", impNoTrait && normalKeepsTrait && vanillaApiOk);

			// ---- NZ07 两种精英怪已注册为全局兜底允许精英，所有未单独设白名单的关卡均可出 ----
			string[] defaultAllowed = EliteWavesApi.GetDefaultAllowedIds();
			bool eliteSpawn = Array.IndexOf(defaultAllowed, MagicNormalZombieContent.Elite1Id) >= 0
				&& Array.IndexOf(defaultAllowed, MagicNormalZombieContent.Elite2Id) >= 0
				&& ModContentRegistry.GetElitePoints(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id)) == 1
				&& ModContentRegistry.GetElitePoints(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id)) == 2;
			MagicSelfTest.Check("NZ07 elite1/elite2 registered in global default allowed pool for all levels", eliteSpawn);

			object board2 = MagicSelfTest.NewBoard(0);
			try
			{
				// ---- NZ08 精英法术改为随机抽取：精英1 池=尸界唤生+小鬼闹市、精英2 池=点火（两池不共用，均排除僵尸闹市）；OnSpawn 不再固定绑定；定时召唤 600t ----
				ModZombieArchetypeDefinition elite1Def = ModContentRegistry.GetZombieArchetype(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id));
				ModZombieArchetypeDefinition elite2Def = ModContentRegistry.GetZombieArchetype(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id));
				int elite1Arch = ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id);
				int elite2Arch = ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id);
				ZombieSpellRollRule rule1 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_NORMAL, elite1Arch);
				ZombieSpellRollRule rule2 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_NORMAL, elite2Arch);
				Func<ZombieSpellRollRule, string[], bool> poolOk = (r, ids) => r != null && r.Spells != null && r.Spells.Count == ids.Length
					&& ids.All(id => r.Spells.Any(s => string.Equals(s.SpellId, id, StringComparison.OrdinalIgnoreCase)))
					&& !r.Spells.Any(s => string.Equals(s.SpellId, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase));
				// 两种精英的抽取池不共用：精英1 = 尸界唤生 + 小鬼闹市，精英2 = 点火；两池均排除僵尸闹市；
				// 抽取行为（链式概率/权重/不重复/费用）完全走 lib 默认规则，内容侧不自定义任何抽取参数（费用倍率不覆盖）
				bool rulesOk = poolOk(rule1, new[] { MagicNormalZombieContent.SpellSummonNormal, MagicNormalZombieContent.SpellImpMarket })
					&& poolOk(rule2, new[] { MagicNormalZombieContent.SpellIgnite })
					&& rule1.Probabilities != null && rule1.Probabilities.SequenceEqual(ZombieSpellRollRule.DefaultProbabilities)
					&& rule2.Probabilities != null && rule2.Probabilities.SequenceEqual(ZombieSpellRollRule.DefaultProbabilities)
					&& rule1.CostMultipliers == null && rule2.CostMultipliers == null;
				int spent1a, spent1b, spent2a, spent2b;
				List<SpellDefinition> draw1a = ZombieSpellRollModule.RollSpells(rule1, 1, 4, true, () => 0.0, out spent1a);
				List<SpellDefinition> draw1b = ZombieSpellRollModule.RollSpells(rule1, 1, 4, true, () => 0.99, out spent1b);
				List<SpellDefinition> draw2a = ZombieSpellRollModule.RollSpells(rule2, 2, 4, true, () => 0.0, out spent2a);
				List<SpellDefinition> draw2b = ZombieSpellRollModule.RollSpells(rule2, 2, 4, true, () => 0.99, out spent2b);
				// 计费口径：每次抽取 = ceil(基础点数 × 该法术法强 × 当次倍率)，逐次累计。
				// 精英1基础1：尸界唤生1.0、小鬼闹市1.5；抽1个时费用按实际抽中为1或2；抽2个时累计 ceil(1×1)+ceil(1×1.5×1.5) 或 ceil(1×1.5)+ceil(1×1×1.5) = 1+3=4 或 2+2=4。
				// 精英2基础2：点火1.2，单抽 ceil(2×1.2)=3。
				bool draw1Ok = draw1a.Count == 2 && draw1a.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2
					&& draw1a.All(d => d.Id == MagicNormalZombieContent.SpellSummonNormal || d.Id == MagicNormalZombieContent.SpellImpMarket)
					&& spent1a == 4
					&& draw1b.Count == 1
					&& (draw1b[0].Id == MagicNormalZombieContent.SpellSummonNormal || draw1b[0].Id == MagicNormalZombieContent.SpellImpMarket)
					&& spent1b == (draw1b[0].Id == MagicNormalZombieContent.SpellSummonNormal ? 1 : 2);
				bool draw2Ok = draw2a.Count == 1 && string.Equals(draw2a[0].Id, MagicNormalZombieContent.SpellIgnite, StringComparison.OrdinalIgnoreCase) && spent2a == 3
					&& draw2b.Count == 1 && string.Equals(draw2b[0].Id, MagicNormalZombieContent.SpellIgnite, StringComparison.OrdinalIgnoreCase) && spent2b == 3;
				// 系统1：容量 = 原消耗 + 本波剩余预算。剩余预算为0时：精英1上限1，只买得起法强1.0的尸界唤生，消费1；精英2上限2，点火需3超限 → 抽不到法术。
				// 精英1剩余预算3（上限4）时两法术均买得起，必抽2个，累计4。
				int spent1z, spent2z, spent1x;
				List<SpellDefinition> draw1z = ZombieSpellRollModule.RollSpells(rule1, 1, 1, true, () => 0.0, out spent1z);
				List<SpellDefinition> draw2z = ZombieSpellRollModule.RollSpells(rule2, 2, 2, true, () => 0.0, out spent2z);
				List<SpellDefinition> draw1x = ZombieSpellRollModule.RollSpells(rule1, 1, 4, true, () => 0.0, out spent1x);
				bool minBudgetOk = draw1z.Count == 1 && spent1z == 1
					&& draw1z[0].Id == MagicNormalZombieContent.SpellSummonNormal
					&& draw2z.Count == 0 && spent2z == 0
					&& draw1x.Count == 2 && spent1x == 4;
				float ex = ModNativeWorldApi.GridToDesignX(board2, 4, 2);
				object ez = MagicSelfTest.AddZombie(board2, 370, 2, ex, 200f, 9811);
				ModZombieContext ectx = Context(ez);
				if (elite1Def != null && elite1Def.Behaviour != null && ectx != null) elite1Def.Behaviour.OnSpawn(ectx);
				object ez2 = MagicSelfTest.AddZombie(board2, 270, 3, ex, 200f, 9819);
				ModZombieContext ectx2 = Context(ez2);
				if (elite2Def != null && elite2Def.Behaviour != null && ectx2 != null) elite2Def.Behaviour.OnSpawn(ectx2);
				bool noFixedBindings = SpellBindings.GetAll(board2).Length == 0;
				bool nz08 = MagicNormalZombieContent.ImpSummonIntervalTicks == 600
					&& rulesOk && draw1Ok && draw2Ok && minBudgetOk && noFixedBindings;
				MagicSelfTest.Check("NZ08 elite spell pools random-drawn via roll module default rules (elite1 pool=shijie_huansheng+xiaogui_naoshi / elite2 pool=dianhuo, jiangshi_naoshi excluded), cost = ceil(original cost × total multiplier by spell count) with no separate spell fee: 1 spell ×1 keeps original cost, 2 spells total ×1.5, OnSpawn no fixed bindings, summon interval 600t [draw1a=" + draw1a.Count + "/" + spent1a + " draw1b=" + draw1b.Count + "/" + spent1b + " draw2=" + draw2a.Count + "/" + spent2a + " paidOnly=" + draw1z.Count + "/" + spent1z + "," + draw2z.Count + "/" + spent2z + " extra=" + draw1x.Count + "/" + spent1x + " fixedBindings=" + SpellBindings.GetAll(board2).Length + "]", nz08);
				SpellBindings.ClearBoard(board2);

				// ---- NZ09 亡语死亡僵尸瞄点解析到原行列（不退回第 0 列），并进入原版墓碑出土阶段 ----
				int wantCol = 4;
				float wantX = ModNativeWorldApi.GridToDesignX(board2, wantCol, 3) + 8f;
				object dz = MagicSelfTest.AddZombie(board2, 0, 3, wantX, 260f, 9812);
				Set(dz, "mBodyHealth", 0);
				Set(dz, "mDead", true);
				SpellTarget deadTarget = default(SpellTarget);
				foreach (ModZombieView view in ModSceneApi.GetZombies(board2, true))
					if (ReferenceEquals(view.Zombie, dz)) deadTarget = SpellTarget.FromZombie(view);
				SpellAimPoint aim = MagicNormalZombieContent.BuildBindingAim(new SpellBindingContext { BoardObject = board2, Bound = deadTarget, Trigger = SpellBindingTriggers.Death });
				SpellCast fakeCast = new SpellCast { BoardObject = board2, Aim = aim, Definition = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellSummonNormal) };
				SpellContext fakeCtx = new SpellContext { Board = new SpellBoard(board2), Cast = fakeCast };
				MagicNormalZombieContent.ZombieOrigin origin = MagicNormalZombieContent.OriginOf(fakeCtx);
				bool nz09Origin = !deadTarget.IsValid && aim.Valid && aim.Row == 3 && aim.Col == wantCol
					&& origin.Row == 3 && origin.Col == wantCol;
				MagicSelfTest.Check("NZ09 dead caster aim/origin resolves real row/col (3," + wantCol + ") not col 0 [aim=" + aim.Row + "," + aim.Col + " origin=" + origin.Row + "," + origin.Col + "]", nz09Origin);

				object rz = MagicSelfTest.AddZombie(board2, 270, 3, wantX, 260f, 9813);
				bool rose = MagicNormalZombieContent.TryRiseFromGrave(rz, wantCol, 3);
				MagicSelfTest.Check("NZ09b summoned zombie enters vanilla PHASE_RISING_FROM_GRAVE (150t)", rose
					&& MagicNormalZombieContent.IsRisingFromGrave(rz) && MagicNormalZombieContent.GetRiseRemainingTicks(rz) == 150);

				// ---- NZ10 着火状态动态火焰特效：燃烧植物进入特效列表、火苗多边形有效，状态移除后消失 ----
				MethodInfo addPlantM = typeof(MagicSelfTest).GetMethod("AddPlant", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				object plant = addPlantM != null ? addPlantM.Invoke(null, new object[] { board2, 300, 2, 2, 220f, 220f, 9814 }) : null;
				bool applied = plant != null && ModStatusRegistry.ApplyStatus(plant, MagicNormalZombieContent.BurnStatusId, MagicNormalZombieContent.BurnDurationTicks, 1, null);
				var fx = MagicNormalZombieContent.GetBurningPlantFx(board2);
				int[] poly = fx.Count > 0 ? MagicNormalZombieContent.BuildFlameTonguePolygon((int)fx[0].CenterX, (int)fx[0].BaseY, fx[0].FlameWidth, fx[0].FlameHeight, 3f) : null;
				int minPolyY = int.MaxValue;
				if (poly != null) for (int i = 1; i < poly.Length; i += 2) if (poly[i] < minPolyY) minPolyY = poly[i];
				bool fxOk = applied && fx.Count == 1 && fx[0].FlameWidth > 0f && fx[0].FlameHeight > 0f
					&& poly != null && poly.Length == 14 && minPolyY < (int)fx[0].BaseY;
				ModStatusRegistry.RemoveStatus(plant, MagicNormalZombieContent.BurnStatusId);
				bool removed = MagicNormalZombieContent.GetBurningPlantFx(board2).Count == 0;
				MagicSelfTest.Check("NZ10 burn status flame FX markers/polygon and cleanup on status removal", fxOk && removed);

				// ---- NZ10b 点火真实绑定触发：啃咬中僵尸条件轮询施法 -> 给被啃植物挂上着火状态 ----
				bool igniteOk = false;
				string igniteDiag = "";
				object boardIgnite = MagicSelfTest.NewBoard(0);
				try
				{
					SpellBindings.ClearBoard(boardIgnite);
					ZombieSpellRollModule.ClearBoard(boardIgnite);
					object targetPlant = addPlantM != null ? addPlantM.Invoke(null, new object[] { boardIgnite, 300, 2, 3, 280f, 220f, 9831 }) : null;
					object eater = MagicSelfTest.AddZombie(boardIgnite, 270, 2, 300f, 220f, 9832);
					Set(eater, "mIsEating", true);
					Set(eater, "mTargetPlantID", targetPlant);
					SpellDefinition igniteDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellIgnite);
					MethodInfo attachMethod2 = typeof(MagicNormalZombieContent).GetMethod("AttachRolledSpell", BindingFlags.Static | BindingFlags.NonPublic);
					object attached2 = attachMethod2 != null ? attachMethod2.Invoke(null, new object[] { boardIgnite, eater, igniteDef }) : null;
					bool conditionEval = targetPlant != null && MagicNormalZombieContent.IsEating(eater) && ReferenceEquals(MagicNormalZombieContent.GetEatingPlant(eater), targetPlant);
					int castSeen = 0;
					EventHandler<SpellCastEventArgs> igniteSpy = (s, e) => { if (e != null && e.Cast != null && ReferenceEquals(e.Cast.Definition, igniteDef) && e.Success) castSeen++; };
					SpellSystem.SpellCastCompleted += igniteSpy;
					try
					{
						for (int t = 1; t <= 40; t++) { SpellSystem.Tick(boardIgnite, t); SpellBindings.Tick(boardIgnite); }
					}
					finally { SpellSystem.SpellCastCompleted -= igniteSpy; }
					bool hasBurn = targetPlant != null && ModStatusRegistry.HasStatus(targetPlant, MagicNormalZombieContent.BurnStatusId);
					int burnHpBefore = MagicNormalZombieContent.GetPlantHealth(targetPlant);
					int burnHpAfter = burnHpBefore;
					MethodInfo beforePlantTick = typeof(ModStatusRegistry).GetMethod("BeforePlantUpdate", BindingFlags.Static | BindingFlags.NonPublic);
					if (hasBurn && beforePlantTick != null)
					{
						for (int i = 0; i < MagicNormalZombieContent.BurnTickIntervalTicks; i++) beforePlantTick.Invoke(null, new object[] { targetPlant });
						burnHpAfter = MagicNormalZombieContent.GetPlantHealth(targetPlant);
					}
					bool burnDotOk = hasBurn && burnHpAfter < burnHpBefore;
					igniteOk = attached2 is bool && (bool)attached2 && conditionEval && castSeen >= 1 && hasBurn && burnDotOk;
					igniteDiag = "attached=" + attached2 + " cond=" + conditionEval + " casts=" + castSeen + " burn=" + hasBurn + " hp=" + burnHpBefore + "->" + burnHpAfter;
				}
				finally
				{
					SpellBindings.ClearBoard(boardIgnite);
					ZombieSpellRollModule.ClearBoard(boardIgnite);
				}
				MagicSelfTest.Check("NZ10b ignite condition-poll binding fires while eating and applies burn status to eaten plant [" + igniteDiag + "]", igniteOk);

				// ---- NZ11 关卡预览（mFromWave=-2）/UI（mFromWave=-3）僵尸不绑法术、不抽法术、死亡清理不触发亡语召唤 ----
				int bindingsBeforePreview = SpellBindings.GetAll(board2).Length;
				int zombiesBeforePreview = ModSceneApi.GetZombies(board2, true).Length;
				object pz = MagicSelfTest.AddZombie(board2, 370, 0, 940f, 100f, 9815);
				Set(pz, "mFromWave", ModWaveApi.FromWaveCutscenePreview);
				object uz = MagicSelfTest.AddZombie(board2, 270, 1, 500f, 120f, 9816);
				Set(uz, "mFromWave", ModWaveApi.FromWaveUi);
				if (elite1Def != null && elite1Def.Behaviour != null) elite1Def.Behaviour.OnSpawn(Context(pz));
				SpellTarget pTarget = default(SpellTarget);
				bool pViewNonGameplay = false;
				foreach (ModZombieView view in ModSceneApi.GetZombies(board2, true))
					if (ReferenceEquals(view.Zombie, pz)) { pTarget = SpellTarget.FromZombie(view); pViewNonGameplay = view.IsNonGameplayZombie; break; }
				SpellDefinition summonDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellSummonNormal);
				SpellBindingHandle directHandle = SpellBindings.BindOnDeath(board2, pTarget, summonDef);
				ZombieSpellRollModule.AttachSpellsToZombie(board2, pz, new System.Collections.Generic.List<SpellDefinition> { summonDef }, 30);
				int bindingsAfterSpawn = SpellBindings.GetAll(board2).Length;
				int heldOnPreview = ZombieSpellRollModule.GetHeldSpells(board2, pz).Count;
				// 模拟预览结束 RemoveCutsceneZombies 的统一死亡清理：不应触发任何亡语召唤或派系能量
				Set(pz, "mBodyHealth", 0);
				Set(pz, "mDead", true);
				SpellBindings.NotifyZombieDied(board2, pz);
				MagicFactionEnergy.NotifyZombieDied(board2, pz);
				int zombiesAfterPreviewDeath = ModSceneApi.GetZombies(board2, true).Length;
				MagicSelfTest.Check("NZ11 preview/UI zombies isolated from spell binding/roll/deathrattle",
					ModWaveApi.IsNonGameplayZombie(pz) && ModWaveApi.IsNonGameplayZombie(uz) && !ModWaveApi.IsNonGameplayZombie(ez)
					&& pViewNonGameplay && ModWaveApi.GetZombieFromWave(pz) == ModWaveApi.FromWaveCutscenePreview
					&& bindingsAfterSpawn == bindingsBeforePreview && directHandle == null && heldOnPreview == 0
					&& zombiesAfterPreviewDeath == zombiesBeforePreview + 2);

				// ---- NZ12 无有效 caster 且瞄点无效（Aim.None）时 Origin 判定无效，绝不兜底在 1行1列(0,0) 召唤（走亡语同款 SummonVanillaAt 路径） ----
				SpellCast emptyAimCast = new SpellCast { BoardObject = board2, Aim = SpellAimPoint.None, Definition = summonDef };
				SpellContext noOriginCtx = new SpellContext { Board = new SpellBoard(board2), Cast = emptyAimCast };
				MagicNormalZombieContent.ZombieOrigin invalidOrigin = MagicNormalZombieContent.OriginOf(noOriginCtx);
				object invalidSummoned = MagicNormalZombieContent.SummonVanillaAt(noOriginCtx, (int)ZombieType.ZOMBIE_NORMAL, invalidOrigin, false, 0f);
				MagicSelfTest.Check("NZ12 unresolved origin (Aim.None, no caster) is invalid and never falls back to (0,0) spawn",
					!invalidOrigin.Valid && invalidSummoned == null && ModSceneApi.GetZombies(board2, true).Length == zombiesAfterPreviewDeath);

				// ---- NZ12b 亡语走真实绑定施法链路：死亡目标失效 + Targeting=None 清空瞄点后，仍能由绑定施法者取回死亡僵尸行列并触发效果 ----
				SpellEffect originalSummonEffect = summonDef.Effect;
				bool deathAttached = false, deathFired = false, deathOriginOk = false, deathTriggerOk = false, deathCastOk = false;
				int deathRow = -1, deathCol = -1;
				object boardDeath = MagicSelfTest.NewBoard(0);
				FieldInfo lastTriggerField = typeof(MagicNormalZombieContent).GetField("sLastBindingTrigger", BindingFlags.Static | BindingFlags.NonPublic);
				EventHandler<SpellCastEventArgs> deathCastSpy = (s, e) => { if (e != null && e.Cast != null && ReferenceEquals(e.Cast.Definition, summonDef)) deathCastOk = e.Success; };
				try
				{
					SpellBindings.ClearBoard(boardDeath);
					ZombieSpellRollModule.ClearBoard(boardDeath);
					int deathRowWant = 3, deathColWant = 4;
					float deathX = ModNativeWorldApi.GridToDesignX(boardDeath, deathColWant, deathRowWant) + 8f;
					object deadZ = MagicSelfTest.AddZombie(boardDeath, 270, deathRowWant, deathX, 260f, 9830);
					summonDef.Effect = new ActionEffect(ctx =>
					{
						deathFired = true;
						object trig = lastTriggerField != null ? lastTriggerField.GetValue(null) : null;
						deathTriggerOk = trig is SpellBindingTriggers && (SpellBindingTriggers)trig == SpellBindingTriggers.Death;
						MagicNormalZombieContent.ZombieOrigin origin = MagicNormalZombieContent.OriginOf(ctx);
						deathOriginOk = origin.Valid; deathRow = origin.Row; deathCol = origin.Col;
					});
					MethodInfo attachMethod = typeof(MagicNormalZombieContent).GetMethod("AttachRolledSpell", BindingFlags.Static | BindingFlags.NonPublic);
					object attachRet = attachMethod != null ? attachMethod.Invoke(null, new object[] { boardDeath, deadZ, summonDef }) : null;
					deathAttached = attachRet is bool && (bool)attachRet;
					Set(deadZ, "mBodyHealth", 0);
					Set(deadZ, "mDead", true);
					SpellSystem.SpellCastCompleted += deathCastSpy;
					try { SpellBindings.NotifyZombieDied(boardDeath, deadZ); }
					finally { SpellSystem.SpellCastCompleted -= deathCastSpy; }
				}
				finally
				{
					SpellBindings.ClearBoard(boardDeath);
					ZombieSpellRollModule.ClearBoard(boardDeath);
					summonDef.Effect = originalSummonEffect;
				}
				MagicSelfTest.Check("NZ12b deathrattle real binding cast resolves dead zombie origin via bound raw caster even after Targeting=None clears aim [attached=" + deathAttached + " fired=" + deathFired + " ok=" + deathCastOk + " trigger=" + deathTriggerOk + " origin=" + deathRow + "," + deathCol + "]",
					deathAttached && deathCastOk && deathFired && deathTriggerOk && deathOriginOk && deathRow == 3 && deathCol == 4);

				// ---- NZ13 非精英普通/小鬼也可经真实 elite_waves PostSpawn 钩子抽取法术；精英池保持专属配置，动态绑定并生成星星 ----
				string[] normalIds = new[] { MagicNormalZombieContent.SpellSummonNormal, MagicNormalZombieContent.SpellImpMarket, MagicNormalZombieContent.SpellIgnite };
				Func<ZombieSpellRollRule, bool> normalPoolOk = r => r != null && r.Spells != null && r.Spells.Count == normalIds.Length
					&& normalIds.All(id => r.Spells.Any(s => string.Equals(s.SpellId, id, StringComparison.OrdinalIgnoreCase)));
				bool normalPoolReady = normalPoolOk(ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_NORMAL, 0))
					&& normalPoolOk(ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_IMP, 0))
					&& normalPoolOk(ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_IMP, ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedNormalId)))
					&& ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_NORMAL, ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedEliteId)).Spells.Count == 0;
				Type hooksT = null;
				foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
				{
					try { hooksT = asm.GetType("EliteWaves.EliteWavesPostSpawnHooks", false); } catch { }
					if (hooksT != null) break;
				}
				Type ctxT = hooksT != null ? hooksT.Assembly.GetType("EliteWaves.EliteWavesPostSpawnContext", false) : null;
				bool normalRolled = false;
				bool elite1Ok = false, elite2Ok = false;
				int markerCount = 0, markerCount2 = 0;
				int normalHeld = -1, eliteHeld = -1, elite2Held = -1;
				if (ctxT != null)
				{
					object board3 = MagicSelfTest.NewBoard(0);
					try
					{
						ZombieSpellRollModule.ClearBoard(board3);
						object lz = MagicSelfTest.AddZombie(board3, 270, 2, 320f, 200f, 9817);
						int ret = ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, board3, lz, 0, 2));
						normalHeld = ZombieSpellRollModule.GetHeldSpells(board3, lz).Count;
						var normalMarkers = ZombieSpellStarRenderer.BuildMarkers(board3);
						normalRolled = ret == 0 && normalHeld >= 1 && normalHeld <= 3 && normalMarkers.Count == normalHeld
							&& normalMarkers.All(m => normalIds.Any(id => string.Equals(id, m.SpellId, StringComparison.OrdinalIgnoreCase)));
						ZombieSpellRollModule.ClearBoard(board3);
					}
					finally { SpellBindings.ClearBoard(board3); }
				}
				object boardElite = MagicSelfTest.NewBoard(0);
				try
				{
					ZombieSpellRollModule.ClearBoard(boardElite);
					float eliteX = ModNativeWorldApi.GridToDesignX(boardElite, 4, 2);
					object eliteStarZombie = MagicSelfTest.AddZombie(boardElite, 370, 2, eliteX, 200f, 9818);
					ModZombieContext eliteStarCtx = Context(eliteStarZombie);
					if (elite1Def != null && elite1Def.Behaviour != null && eliteStarCtx != null) elite1Def.Behaviour.OnSpawn(eliteStarCtx);
					if (ctxT != null) ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, boardElite, eliteStarZombie, elite1Arch, 2));
					bool elite1Pre = RolledSpellsAndStarsOk(boardElite, eliteStarZombie, 1, 2, out markerCount, out eliteHeld);
					// 运行真实绑定合成流程：精英1 同时持有尸界唤生+小鬼闹市(2个)时自动合成为僵尸闹市（Death|Interval 600t），只剩1个产物与1颗星；只抽中1个时保持原料。
					int heldBeforeFuse = eliteHeld;
					int eliteFused = SpellFusion.ProcessBoardBindings(boardElite);
					bool elite1After;
					if (heldBeforeFuse == 2)
					{
						List<SpellDefinition> heldAfterFuse = ZombieSpellRollModule.GetHeldSpells(boardElite, eliteStarZombie);
						var markersAfterFuse = ZombieSpellStarRenderer.BuildMarkers(boardElite);
						SpellBindings.SpellBindingDetail[] detailsAfterFuse = SpellBindings.GetBindingDetails(boardElite)
							.Where(d => d != null && d.RawTarget != null && ReferenceEquals(d.RawTarget, eliteStarZombie)).ToArray();
						elite1After = eliteFused == 1 && heldAfterFuse.Count == 1
							&& string.Equals(heldAfterFuse[0].Id, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase)
							&& markersAfterFuse.Count == 1 && string.Equals(markersAfterFuse[0].SpellId, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase)
							&& detailsAfterFuse.Length == 1
							&& (detailsAfterFuse[0].Options.Triggers & (SpellBindingTriggers.Death | SpellBindingTriggers.Interval)) == (SpellBindingTriggers.Death | SpellBindingTriggers.Interval)
							&& detailsAfterFuse[0].Options.IntervalTicks == MagicNormalZombieContent.ImpSummonIntervalTicks;
						eliteHeld = heldAfterFuse.Count; markerCount = markersAfterFuse.Count;
					}
					else elite1After = eliteFused == 0 && RolledSpellsAndStarsOk(boardElite, eliteStarZombie, 1, 1, out markerCount, out eliteHeld);
					elite1Ok = elite1Pre && elite1After;
				}
				finally
				{
					SpellBindings.ClearBoard(boardElite);
					ZombieSpellRollModule.ClearBoard(boardElite);
				}
				object boardElite2 = MagicSelfTest.NewBoard(0);
				try
				{
					ZombieSpellRollModule.ClearBoard(boardElite2);
					float eliteX2 = ModNativeWorldApi.GridToDesignX(boardElite2, 4, 3);
					object elite2Zombie = MagicSelfTest.AddZombie(boardElite2, 270, 3, eliteX2, 200f, 9820);
					ModZombieContext elite2Ctx = Context(elite2Zombie);
					if (elite2Def != null && elite2Def.Behaviour != null && elite2Ctx != null) elite2Def.Behaviour.OnSpawn(elite2Ctx);
					if (ctxT != null) ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, boardElite2, elite2Zombie, elite2Arch, 2));
					elite2Ok = RolledSpellsAndStarsOk(boardElite2, elite2Zombie, 1, 1, out markerCount2, out elite2Held)
						&& SpellFusion.ProcessBoardBindings(boardElite2) == 0
						&& RolledSpellsAndStarsOk(boardElite2, elite2Zombie, 1, 1, out markerCount2, out elite2Held);
				}
				finally
				{
					SpellBindings.ClearBoard(boardElite2);
					ZombieSpellRollModule.ClearBoard(boardElite2);
				}
				// 系统1 真实场景：精英转化已把本波预算扣到 RemainingBudget=0。精英1原消耗1，上限1只够法强1.0的尸界唤生；精英2原消耗2但点火法强1.2需ceil(2×1.2)=3点，超预算不抽取。
				bool sys1Elite1Ok = false, sys1Elite2Ok = false;
				int sys1Elite1Held = -1, sys1Elite2Held = -1, sys1Elite1Spent = -1, sys1Elite2Spent = -1;
				object boardSys1E1 = MagicSelfTest.NewBoard(0);
				try
				{
					ZombieSpellRollModule.ClearBoard(boardSys1E1);
					float s1x = ModNativeWorldApi.GridToDesignX(boardSys1E1, 4, 1);
					object s1z = MagicSelfTest.AddZombie(boardSys1E1, 370, 1, s1x, 200f, 9821);
					ModZombieContext s1ctx = Context(s1z);
					if (elite1Def != null && elite1Def.Behaviour != null && s1ctx != null) elite1Def.Behaviour.OnSpawn(s1ctx);
					object sys1Ctx1 = ctxT != null ? MakePostSpawnContext(ctxT, boardSys1E1, s1z, elite1Arch, 1) : null;
					sys1Elite1Held = 0;
					if (ctxT != null)
					{
						ctxT.GetProperty("RemainingBudget").SetValue(sys1Ctx1, 0, null);
						sys1Elite1Spent = ZombieSpellRollModule.OnEliteWavesPostSpawn(sys1Ctx1);
					}
					int mc = 0;
					sys1Elite1Ok = RolledSpellsAndStarsOk(boardSys1E1, s1z, 1, 1, out mc, out sys1Elite1Held) && mc == 1 && sys1Elite1Spent == 0;
				}
				finally
				{
					SpellBindings.ClearBoard(boardSys1E1);
					ZombieSpellRollModule.ClearBoard(boardSys1E1);
				}
				object boardSys1E2 = MagicSelfTest.NewBoard(0);
				try
				{
					ZombieSpellRollModule.ClearBoard(boardSys1E2);
					float s2x = ModNativeWorldApi.GridToDesignX(boardSys1E2, 4, 2);
					object s2z = MagicSelfTest.AddZombie(boardSys1E2, 270, 2, s2x, 200f, 9822);
					ModZombieContext s2ctx = Context(s2z);
					if (elite2Def != null && elite2Def.Behaviour != null && s2ctx != null) elite2Def.Behaviour.OnSpawn(s2ctx);
					object sys1Ctx2 = ctxT != null ? MakePostSpawnContext(ctxT, boardSys1E2, s2z, elite2Arch, 1) : null;
					sys1Elite2Held = 0;
					if (ctxT != null)
					{
						ctxT.GetProperty("RemainingBudget").SetValue(sys1Ctx2, 0, null);
						sys1Elite2Spent = ZombieSpellRollModule.OnEliteWavesPostSpawn(sys1Ctx2);
					}
					sys1Elite2Held = ZombieSpellRollModule.GetHeldSpells(boardSys1E2, s2z).Count;
					sys1Elite2Ok = sys1Elite2Held == 0 && ZombieSpellStarRenderer.BuildMarkers(boardSys1E2).Count == 0 && sys1Elite2Spent == 0;
				}
				finally
				{
					SpellBindings.ClearBoard(boardSys1E2);
					ZombieSpellRollModule.ClearBoard(boardSys1E2);
				}
				// 系统1 法强累计计费校验：临时把精英1 两条概率都设为 1（必抽2个），原消耗1、剩余预算3→最终消耗上限4。
				// 两法术累计均为4（1+ceil(1×1.5×1.5)=4 或 ceil(1×1.5)+ceil(1×1×1.5)=4）；原消耗1已在转化时扣过，钩子返回差额3。
				bool sys1ScaleOk = false;
				bool sys1FuseOk = false;
				ZombieSpellRollRule origElite1Rule = rule1.Clone();
				object boardScale = MagicSelfTest.NewBoard(0);
				try
				{
					ZombieSpellRollRule twoDrawRule = origElite1Rule.Clone();
					twoDrawRule.Probabilities = new float[] { 1f, 1f }; twoDrawRule.MaxDraws = 2;
					ZombieSpellRollModule.SetArchetypeRule(elite1Arch, twoDrawRule);
					ZombieSpellRollModule.ClearBoard(boardScale);
					float scx = ModNativeWorldApi.GridToDesignX(boardScale, 4, 3);
					object scz = MagicSelfTest.AddZombie(boardScale, 370, 3, scx, 200f, 9823);
					ModZombieContext scctx = Context(scz);
					if (elite1Def != null && elite1Def.Behaviour != null && scctx != null) elite1Def.Behaviour.OnSpawn(scctx);
					object scCtx = ctxT != null ? MakePostSpawnContext(ctxT, boardScale, scz, elite1Arch, 1) : null;
					int scRet = -1;
					if (scCtx != null) { ctxT.GetProperty("RemainingBudget").SetValue(scCtx, 3, null); scRet = ZombieSpellRollModule.OnEliteWavesPostSpawn(scCtx); }
					int scMarkers = 0, scHeld = 0;
					sys1ScaleOk = scCtx != null && scRet == 3 && RolledSpellsAndStarsOk(boardScale, scz, 2, 2, out scMarkers, out scHeld) && scHeld == 2 && scMarkers == 2;
					// 必抽2个 → 真实绑定合成后只剩僵尸闹市产物，触发器合并 Death|Interval600，星星1颗
					int scFused = SpellFusion.ProcessBoardBindings(boardScale);
					List<SpellDefinition> scHeldAfter = ZombieSpellRollModule.GetHeldSpells(boardScale, scz);
					var scMarkersAfter = ZombieSpellStarRenderer.BuildMarkers(boardScale);
					SpellBindings.SpellBindingDetail[] scDetailsAfter = SpellBindings.GetBindingDetails(boardScale)
						.Where(d => d != null && d.RawTarget != null && ReferenceEquals(d.RawTarget, scz)).ToArray();
					sys1FuseOk = scFused == 1 && scHeldAfter.Count == 1
						&& string.Equals(scHeldAfter[0].Id, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase)
						&& scMarkersAfter.Count == 1 && string.Equals(scMarkersAfter[0].SpellId, MagicNormalZombieContent.SpellZombieMarket, StringComparison.OrdinalIgnoreCase)
						&& scDetailsAfter.Length == 1
						&& (scDetailsAfter[0].Options.Triggers & (SpellBindingTriggers.Death | SpellBindingTriggers.Interval)) == (SpellBindingTriggers.Death | SpellBindingTriggers.Interval)
						&& scDetailsAfter[0].Options.IntervalTicks == MagicNormalZombieContent.ImpSummonIntervalTicks;
				}
				finally
				{
					ZombieSpellRollModule.SetArchetypeRule(elite1Arch, origElite1Rule);
					SpellBindings.ClearBoard(boardScale);
					ZombieSpellRollModule.ClearBoard(boardScale);
				}
				MagicSelfTest.Check("NZ13b system1 power cost: elite1 with 2 spells accumulates first cost + second cost ×1.5 by each spell's Power = total4, hook returns only delta3 on top of original ElitePoints1 already paid", sys1ScaleOk);
				MagicSelfTest.Check("NZ13c binding fusion works: elite1 holding shijie_huansheng + xiaogui_naoshi fuses into one jiangshi_naoshi binding with merged Death|Interval(600t), materials removed, 1 star marker", sys1FuseOk);
				MagicSelfTest.Check("NZ13 non-elite normal/imp also roll spells via real elite_waves PostSpawn; elite pools unchanged, dynamic triggers/star markers intact; system1 charges Power: elite1 at budget0 only afford summon1, elite2 ignite costs3>budget2 draws none [normalHeld=" + normalHeld + " elite1Held=" + eliteHeld + "/markers=" + markerCount + " elite2Held=" + elite2Held + "/markers=" + markerCount2 + " sys1E1=" + sys1Elite1Held + "/extraReturn=" + sys1Elite1Spent + " sys1E2=" + sys1Elite2Held + "/extraReturn=" + sys1Elite2Spent + "]",
					normalPoolReady && normalRolled && ctxT != null && elite1Ok && elite2Ok && sys1Elite1Ok && sys1Elite2Ok);

				// ---- NZ15 原版召唤扩展 API：精英怪库/权重/精英概率（纯选择）+ 僵尸闹市选项强制精英2 ----
				bool summonApiOk = false;
				string summonApiDiag = "";
				try
				{
					int pickApi;
					ModVanillaZombieSpawnOptions apiOpts = new ModVanillaZombieSpawnOptions { EliteChance = 1f };
					apiOpts.AddElite(MagicNormalZombieContent.Elite1Id, 1f).AddElite(MagicNormalZombieContent.Elite2Id, 3f);
					apiOpts.NextUnit = () => 0.0;
					bool pickLow = ModVanillaZombieSummonApi.TryPickEliteArchetype(apiOpts, (int)ZombieType.ZOMBIE_NORMAL, out pickApi) && pickApi == elite1Arch;
					apiOpts.NextUnit = () => 0.5;
					bool pickHigh = ModVanillaZombieSummonApi.TryPickEliteArchetype(apiOpts, (int)ZombieType.ZOMBIE_NORMAL, out pickApi) && pickApi == elite2Arch;
					apiOpts.AddElite("magic_edition:normal_zombie_elite2", 0f); // 权重0应被忽略
					apiOpts.EliteChance = 0.25f;
					apiOpts.NextUnit = () => 0.3;
					bool chanceMiss = !ModVanillaZombieSummonApi.TryPickEliteArchetype(apiOpts, (int)ZombieType.ZOMBIE_NORMAL, out pickApi);
					Queue<double> apiSeq = new Queue<double>(new double[] { 0.1, 0.5 });
					apiOpts.NextUnit = () => apiSeq.Count > 0 ? apiSeq.Dequeue() : 0.0;
					bool chanceHit = ModVanillaZombieSummonApi.TryPickEliteArchetype(apiOpts, (int)ZombieType.ZOMBIE_NORMAL, out pickApi) && pickApi == elite2Arch;
					bool wrongBase = !ModVanillaZombieSummonApi.TryPickEliteArchetype(apiOpts, (int)ZombieType.ZOMBIE_IMP, out pickApi);
					FieldInfo zOptsField = typeof(MagicNormalZombieContent).GetField("ZombieMarketEliteOptions", BindingFlags.Static | BindingFlags.NonPublic);
					ModVanillaZombieSpawnOptions zOpts = zOptsField != null ? zOptsField.GetValue(null) as ModVanillaZombieSpawnOptions : null;
					bool zMarketForcesElite2 = zOpts != null && zOpts.EliteChance >= 1f && zOpts.ElitePool != null && zOpts.ElitePool.Count == 1
						&& zOpts.ElitePool[0].Weight > 0f
						&& ModVanillaZombieSummonApi.TryPickEliteArchetype(zOpts, (int)ZombieType.ZOMBIE_NORMAL, out pickApi) && pickApi == elite2Arch;
					summonApiOk = pickLow && pickHigh && chanceMiss && chanceHit && wrongBase && zMarketForcesElite2;
					summonApiDiag = "low=" + pickLow + " high=" + pickHigh + " miss=" + chanceMiss + " hit=" + chanceHit + " wrongBase=" + wrongBase + " zombieMarket=" + zMarketForcesElite2;
				}
				catch (Exception apiEx) { summonApiDiag = apiEx.GetType().Name + ": " + apiEx.Message; }
				MagicSelfTest.Check("NZ15 vanilla zombie summon API: custom elite pool + per-entry weights + elite chance (0.25 hit/miss), wrong base type rejected, jiangshi_naoshi options always pick elite2 [" + summonApiDiag + "]", summonApiOk);

				// ---- NZ16 读档恢复点火绑定（新进程无新 attach）：Init 预注册持久化工厂必须恢复 Condition/MaxCasts/CasterFactory/AimFactory；
				//      未啃咬时轮询不得消耗施法次数；真正啃咬时才施法并挂上着火状态 ----
				bool restoreIgniteOk = false;
				string restoreIgniteDiag = "";
				object boardRestoreIgnite = MagicSelfTest.NewBoard(0);
				try
				{
					SpellBindings.ClearBoard(boardRestoreIgnite);
					ZombieSpellRollModule.ClearBoard(boardRestoreIgnite);
					object restorePlant = addPlantM != null ? addPlantM.Invoke(null, new object[] { boardRestoreIgnite, 300, 2, 3, 280f, 220f, 9834 }) : null;
					object restoreZombie = MagicSelfTest.AddZombie(boardRestoreIgnite, 270, 2, 300f, 220f, 9835);
					SpellBindingSnapshot restSnap = new SpellBindingSnapshot
					{
						PersistId = "magic_edition:normal_zombie:" + MagicNormalZombieContent.SpellIgnite,
						SpellId = MagicNormalZombieContent.SpellIgnite,
						OwnerId = MagicNormalZombieContent.OwnerId,
						EntityKind = (int)SpellEntityKind.Zombie, EntitySaveId = 9835,
						Triggers = (int)SpellBindingTriggers.ConditionPoll, ConditionIntervalTicks = 10, MaxCasts = MagicNormalZombieContent.IgniteMaxCasts,
						PersistAcrossSave = true, CastsDone = 0, NextConditionIn = 10
					};
					int restoredCount = SpellBindings.RestoreSnapshots(boardRestoreIgnite, new List<SpellBindingSnapshot> { restSnap });
					SpellBindings.SpellBindingDetail[] restDetails = SpellBindings.GetAll(boardRestoreIgnite).Length == 1 ? SpellBindings.GetBindingDetails(boardRestoreIgnite) : new SpellBindings.SpellBindingDetail[0];
					bool restoredOptionsOk = restoredCount == 1 && restDetails.Length == 1 && restDetails[0].Options != null
						&& (restDetails[0].Options.Triggers & SpellBindingTriggers.ConditionPoll) != 0
						&& restDetails[0].Options.MaxCasts == MagicNormalZombieContent.IgniteMaxCasts
						&& restDetails[0].Options.Conditions != null && restDetails[0].Options.Conditions.Count == 1
						&& restDetails[0].Options.CasterFactory != null && restDetails[0].Options.AimFactory != null && restDetails[0].Options.BeforeCast != null;
					// 未啃咬：轮询不得施法、不消耗 MaxCasts
					SpellSystem.Tick(boardRestoreIgnite, 10); SpellBindings.Tick(boardRestoreIgnite);
					SpellBindingInfo[] restAfterIdle = SpellBindings.GetAll(boardRestoreIgnite);
					bool idleNoCast = restAfterIdle.Length == 1 && restAfterIdle[0].CastsDone == 0 && (restorePlant == null || !ModStatusRegistry.HasStatus(restorePlant, MagicNormalZombieContent.BurnStatusId));
					// 开始啃咬：下一个轮询点(20)条件满足才施法并挂状态
					Set(restoreZombie, "mIsEating", true); Set(restoreZombie, "mTargetPlantID", restorePlant);
					SpellSystem.Tick(boardRestoreIgnite, 20); SpellBindings.Tick(boardRestoreIgnite);
					SpellBindingInfo[] restAfterEat = SpellBindings.GetAll(boardRestoreIgnite);
					bool eatCast = restAfterEat.Length == 1 && restAfterEat[0].CastsDone == 1 && restorePlant != null && ModStatusRegistry.HasStatus(restorePlant, MagicNormalZombieContent.BurnStatusId);
					restoreIgniteOk = restoredOptionsOk && idleNoCast && eatCast;
					restoreIgniteDiag = "restored=" + restoredCount + " options=" + restoredOptionsOk + " idleNoCast=" + idleNoCast + " eatCast=" + eatCast + " casts=" + (restAfterEat.Length > 0 ? restAfterEat[0].CastsDone : -1);
				}
				catch (Exception restoreEx) { restoreIgniteDiag = restoreEx.GetType().Name + ": " + restoreEx.Message; }
				finally
				{
					SpellBindings.ClearBoard(boardRestoreIgnite);
					ZombieSpellRollModule.ClearBoard(boardRestoreIgnite);
				}
				MagicSelfTest.Check("NZ16 restored ignite binding keeps persisted Condition/MaxCasts/caster+aim factories (no unconditional firing/cast burn): idle poll consumes no cast, eating poll applies burn [" + restoreIgniteDiag + "]", restoreIgniteOk);

				// ---- NZ17 库侧修复：PersistFactory 缺失时 RestoreSnapshots 绝不降级为无条件绑定，而是延迟排队；工厂注册后自动补建并保留条件/标量参数 ----
				bool deferredRestoreOk = false;
				string deferredDiag = "";
				string deferredPersistId = "magic_edition:selftest:deferred_ignite_binding";
				object boardDeferred = MagicSelfTest.NewBoard(0);
				int allowDeferredCast = 0, deferredPredicateCalls = 0;
				try
				{
					SpellBindings.UnregisterPersistFactory(deferredPersistId);
					SpellBindings.ClearBoard(boardDeferred);
					ZombieSpellRollModule.ClearBoard(boardDeferred);
					object defPlant = addPlantM != null ? addPlantM.Invoke(null, new object[] { boardDeferred, 300, 2, 3, 280f, 220f, 9836 }) : null;
					object defZombie = MagicSelfTest.AddZombie(boardDeferred, 270, 2, 300f, 220f, 9837);
					Set(defZombie, "mIsEating", true); Set(defZombie, "mTargetPlantID", defPlant);
					SpellBindingSnapshot defSnap = new SpellBindingSnapshot
					{
						PersistId = deferredPersistId, SpellId = MagicNormalZombieContent.SpellIgnite, OwnerId = MagicNormalZombieContent.OwnerId,
						EntityKind = (int)SpellEntityKind.Zombie, EntitySaveId = 9837,
						Triggers = (int)SpellBindingTriggers.ConditionPoll, ConditionIntervalTicks = 10, MaxCasts = 2,
						PersistAcrossSave = true, CastsDone = 0, NextConditionIn = 10
					};
					int pendingBefore = SpellBindings.PendingRestoreCount;
					int restoredWithoutFactory = SpellBindings.RestoreSnapshots(boardDeferred, new List<SpellBindingSnapshot> { defSnap });
					int pendingAfter = SpellBindings.PendingRestoreCount;
					bool noLossyBinding = restoredWithoutFactory == 0 && SpellBindings.GetAll(boardDeferred).Length == 0 && pendingAfter == pendingBefore + 1;
					// 没有工厂时轮询不得产生任何无条件施法/状态
					SpellSystem.Tick(boardDeferred, 10); SpellBindings.Tick(boardDeferred);
					SpellSystem.Tick(boardDeferred, 20); SpellBindings.Tick(boardDeferred);
					bool noUnconditionalAction = SpellBindings.GetAll(boardDeferred).Length == 0 && (defPlant == null || !ModStatusRegistry.HasStatus(defPlant, MagicNormalZombieContent.BurnStatusId));
					// 后注册工厂：库自动补建；工厂只提供不可序列化的谓词委托与 PersistId，标量参数从快照覆盖（Triggers/ConditionInterval/MaxCasts）
					bool factoryRegistered = SpellBindings.RegisterPersistFactory(deferredPersistId, rc => new SpellBindingOptions
					{
						PersistId = deferredPersistId,
						Conditions = new List<Func<SpellBindingContext, bool>> { c => { deferredPredicateCalls++; return allowDeferredCast != 0; } },
						CasterFactory = c => new EntityCaster { Target = c.Bound }
					});
					SpellBindings.SpellBindingDetail[] defDetails = SpellBindings.GetBindingDetails(boardDeferred);
					SpellBindingInfo[] defInfos = SpellBindings.GetAll(boardDeferred);
					bool autoRestored = factoryRegistered && SpellBindings.PendingRestoreCount == pendingBefore && defDetails.Length == 1 && defDetails[0].Options != null
						&& defDetails[0].Options.Triggers == SpellBindingTriggers.ConditionPoll && defDetails[0].Options.ConditionIntervalTicks == 10
						&& defDetails[0].Options.MaxCasts == 2 && defDetails[0].Options.Conditions != null && defDetails[0].Options.Conditions.Count == 1
						&& defDetails[0].Options.CasterFactory != null && defInfos.Length == 1 && defInfos[0].PersistId == deferredPersistId;
					// 工厂谓词拒绝：轮询执行但不施法不耗次数
					allowDeferredCast = 0; SpellSystem.Tick(boardDeferred, 30); SpellBindings.Tick(boardDeferred);
					SpellBindingInfo[] defAfterDeny = SpellBindings.GetAll(boardDeferred);
					bool deniedOk = defAfterDeny.Length == 1 && defAfterDeny[0].CastsDone == 0 && deferredPredicateCalls >= 1 && (defPlant == null || !ModStatusRegistry.HasStatus(defPlant, MagicNormalZombieContent.BurnStatusId));
					// 工厂谓词允许：真正施放一次并挂燃烧，CastsDone 递增
					allowDeferredCast = 1; SpellSystem.Tick(boardDeferred, 40); SpellBindings.Tick(boardDeferred);
					SpellBindingInfo[] defAfterAllow = SpellBindings.GetAll(boardDeferred);
					bool allowedOk = defAfterAllow.Length == 1 && defAfterAllow[0].CastsDone == 1 && defPlant != null && ModStatusRegistry.HasStatus(defPlant, MagicNormalZombieContent.BurnStatusId);
					deferredRestoreOk = noLossyBinding && noUnconditionalAction && autoRestored && deniedOk && allowedOk;
					deferredDiag = "deferred=" + noLossyBinding + "(pending " + pendingBefore + "->" + pendingAfter + ") noUnconditional=" + noUnconditionalAction + " autoRestored=" + autoRestored + " denied=" + deniedOk + " allowed=" + allowedOk + " predicateCalls=" + deferredPredicateCalls;
				}
				catch (Exception deferredEx) { deferredDiag = deferredEx.GetType().Name + ": " + deferredEx.Message; }
				finally
				{
					SpellBindings.UnregisterPersistFactory(deferredPersistId);
					SpellBindings.ClearBoard(boardDeferred);
					ZombieSpellRollModule.ClearBoard(boardDeferred);
				}
				MagicSelfTest.Check("NZ17 library deferred restore: missing PersistFactory queues snapshot instead of lossy unconditional binding; RegisterPersistFactory later auto-restores with delegate conditions + snapshot scalar options, denied poll consumes no cast, allowed poll casts [" + deferredDiag + "]", deferredRestoreOk);

				// ---- NZ14 生成僵尸精英化三态策略：可能为精英 / 必为精英 / 必为非精英（事件默认值/可写与订阅生命周期） ----
				ModZombieSpawningEventArgs spawnArgs = new ModZombieSpawningEventArgs();
				ModZombieEventArgs zombieArgs = new ModZombieEventArgs();
				bool defaultsOk = spawnArgs.ElitePolicy == ModZombieElitePolicy.MayBeElite
					&& zombieArgs.ElitePolicy == ModZombieElitePolicy.MayBeElite;
				spawnArgs.ElitePolicy = ModZombieElitePolicy.MustBeElite;
				zombieArgs.ElitePolicy = ModZombieElitePolicy.MustNotBeElite;
				ModZombieElitePolicy seenPolicy = ModZombieElitePolicy.MayBeElite;
				IDisposable spawnSub = ModSpawnApi.OnSpawning(e => { seenPolicy = e.ElitePolicy; });
				if (spawnSub != null) spawnSub.Dispose();
				bool policyOk = (int)ModZombieElitePolicy.MayBeElite == 0
					&& (int)ModZombieElitePolicy.MustBeElite == 1
					&& (int)ModZombieElitePolicy.MustNotBeElite == 2
					&& defaultsOk && spawnArgs.ElitePolicy == ModZombieElitePolicy.MustBeElite
					&& zombieArgs.ElitePolicy == ModZombieElitePolicy.MustNotBeElite
					&& spawnSub != null && seenPolicy == ModZombieElitePolicy.MayBeElite;
				MagicSelfTest.Check("NZ14 spawn elite policy tri-state (MayBeElite=0/MustBeElite=1/MustNotBeElite=2) event args defaults/write and OnSpawning subscribe/dispose", policyOk);

				// ---- NZ18 僵尸闹市（Death|Interval600）死亡帧不得同时触发定时：
				//      无头棋盘无法构造真实 Zombie（AddZombieInRow 依赖真实 LawnApp），因此用 SpellCastStarted 严密记录真实绑定链路触发的施法及触发来源，
				//      并校验触发判定函数：死亡动画（血量0/PHASE_ZOMBIE_DYING）期间 600t 的 Interval 必须暂停；随后死亡事件只触发 1 次 Death；重复死亡事件不重复触发。
				//      另用存活棋盘验证 600t/1200t 定时仍按 Interval 正常触发（Effect 内部据此走非精英普通僵尸分支），之后死亡事件再触发 1 次 Death。
				bool marketDeathOnceOk = false;
				string marketDeathDiag = "";
				object boardMarket = MagicSelfTest.NewBoard(0);
				object boardMarketAlive = MagicSelfTest.NewBoard(0);
				SpellDefinition marketDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellZombieMarket);
				FieldInfo marketTriggerField = typeof(MagicNormalZombieContent).GetField("sLastBindingTrigger", BindingFlags.Static | BindingFlags.NonPublic);
				List<SpellBindingTriggers> marketCasts = new List<SpellBindingTriggers>();
				EventHandler<SpellCastEventArgs> marketCastSpy = (s, e) =>
				{
					if (e == null || e.Cast == null || marketDef == null || !ReferenceEquals(e.Cast.Definition, marketDef)) return;
					object tv = marketTriggerField != null ? marketTriggerField.GetValue(null) : null;
					marketCasts.Add(tv is SpellBindingTriggers ? (SpellBindingTriggers)tv : SpellBindingTriggers.None);
				};
				try
				{
					SpellDefinition shijieDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellSummonNormal);
					SpellDefinition xiaoguiDef = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellImpMarket);
					List<SpellDefinition> marketMats = new List<SpellDefinition>();
					if (shijieDef != null) marketMats.Add(shijieDef);
					if (xiaoguiDef != null) marketMats.Add(xiaoguiDef);

					SpellBindings.ClearBoard(boardMarket);
					ZombieSpellRollModule.ClearBoard(boardMarket);
					float marketX = ModNativeWorldApi.GridToDesignX(boardMarket, 4, 2);
					object marketZombie = MagicSelfTest.AddZombie(boardMarket, 270, 2, marketX, 220f, 9850);
					Set(marketZombie, "mModZombieDefId", elite1Arch);
					ZombieSpellRollModule.AttachSpellsToZombie(boardMarket, marketZombie, marketMats, MagicNormalZombieContent.ImpSummonIntervalTicks);
					int marketFused = SpellFusion.ProcessBoardBindings(boardMarket);
					int bindingsBeforeDeath = SpellBindings.GetAll(boardMarket).Length;
					marketCasts.Clear();
					SpellSystem.SpellCastStarted += marketCastSpy;
					for (int t = 1; t <= MagicNormalZombieContent.ImpSummonIntervalTicks - 1; t++)
					{
						SpellSystem.Tick(boardMarket, t);
						SpellBindings.Tick(boardMarket);
					}
					int idleCasts = marketCasts.Count;
					// 进入原版死亡动画：mBodyHealth=0、PHASE_ZOMBIE_DYING，但 mDead 仍为 false（DieNoLoot/亡语事件尚未触发）
					Set(marketZombie, "mBodyHealth", 0);
					FieldInfo phaseField = marketZombie.GetType().GetField("mZombiePhase", BindingFlags.Public | BindingFlags.Instance);
					object dyingPhase = phaseField != null ? Enum.Parse(phaseField.FieldType, "PHASE_ZOMBIE_DYING") : null;
					if (phaseField != null && dyingPhase != null) phaseField.SetValue(marketZombie, dyingPhase);
					// 恰好在 600t 触发 Interval 点：死亡动画期间应暂停，不能提前施法
					SpellSystem.Tick(boardMarket, MagicNormalZombieContent.ImpSummonIntervalTicks);
					SpellBindings.Tick(boardMarket);
					int dyingTickCasts = marketCasts.Count;
					int bindingsDuringDying = SpellBindings.GetAll(boardMarket).Length;
					bool triggerSemanticsOk = !MagicNormalZombieContent.IsZombieMarketDeathTrigger(SpellBindingTriggers.Interval, marketZombie)
						&& MagicNormalZombieContent.IsZombieMarketDeathTrigger(SpellBindingTriggers.Death, marketZombie);
					// 死亡事件到达：触发唯一一次 Death 施法并移除绑定
					SpellBindings.NotifyZombieDied(boardMarket, marketZombie);
					int deathCasts = marketCasts.Count;
					bool marketDeathTriggerOk = deathCasts == 1 && marketCasts[0] == SpellBindingTriggers.Death;
					int bindingsAfterDeath = SpellBindings.GetAll(boardMarket).Length;
					// 重复死亡事件不得再次施法
					SpellBindings.NotifyZombieDied(boardMarket, marketZombie);
					int duplicateDeathCasts = marketCasts.Count;

					// 存活棋盘：定时 600t/1200t 必须照常触发 Interval（非精英普通僵尸分支），死亡只追加一次 Death
					SpellBindings.ClearBoard(boardMarketAlive);
					ZombieSpellRollModule.ClearBoard(boardMarketAlive);
					float aliveX = ModNativeWorldApi.GridToDesignX(boardMarketAlive, 4, 2);
					object aliveZombie = MagicSelfTest.AddZombie(boardMarketAlive, 270, 2, aliveX, 220f, 9851);
					Set(aliveZombie, "mModZombieDefId", elite1Arch);
					ZombieSpellRollModule.AttachSpellsToZombie(boardMarketAlive, aliveZombie, marketMats, MagicNormalZombieContent.ImpSummonIntervalTicks);
					int aliveFused = SpellFusion.ProcessBoardBindings(boardMarketAlive);
					marketCasts.Clear();
					for (int t = 1; t <= MagicNormalZombieContent.ImpSummonIntervalTicks - 1; t++)
					{
						SpellSystem.Tick(boardMarketAlive, t);
						SpellBindings.Tick(boardMarketAlive);
					}
					int aliveBeforeDue = marketCasts.Count;
					SpellSystem.Tick(boardMarketAlive, MagicNormalZombieContent.ImpSummonIntervalTicks);
					SpellBindings.Tick(boardMarketAlive);
					int aliveFirstDue = marketCasts.Count;
					int aliveBindings = SpellBindings.GetAll(boardMarketAlive).Length;
					for (int t = MagicNormalZombieContent.ImpSummonIntervalTicks + 1; t <= MagicNormalZombieContent.ImpSummonIntervalTicks * 2; t++)
					{
						SpellSystem.Tick(boardMarketAlive, t);
						SpellBindings.Tick(boardMarketAlive);
					}
					int aliveSecondDue = marketCasts.Count;
					SpellSystem.Tick(boardMarketAlive, MagicNormalZombieContent.ImpSummonIntervalTicks * 2 + 1);
					SpellBindings.Tick(boardMarketAlive);
					SpellBindings.NotifyZombieDied(boardMarketAlive, aliveZombie);
					int aliveAfterDeath = marketCasts.Count;
					bool marketAliveIntervalOk = aliveFused == 1 && aliveBeforeDue == 0 && aliveFirstDue == 1 && aliveBindings == 1
						&& aliveSecondDue == 2 && aliveAfterDeath == 3
						&& marketCasts[0] == SpellBindingTriggers.Interval && marketCasts[1] == SpellBindingTriggers.Interval
						&& marketCasts[2] == SpellBindingTriggers.Death;

					marketDeathOnceOk = marketFused == 1 && bindingsBeforeDeath == 1
						&& idleCasts == 0 && dyingTickCasts == 0 && bindingsDuringDying == 1 && triggerSemanticsOk
						&& marketDeathTriggerOk && bindingsAfterDeath == 0 && duplicateDeathCasts == 1
						&& marketAliveIntervalOk;
					marketDeathDiag = "fused=" + marketFused + "/" + aliveFused
						+ " bindings=" + bindingsBeforeDeath + "/" + bindingsDuringDying + "/" + bindingsAfterDeath
						+ " idle/dyingTick/death/dup=" + idleCasts + "/" + dyingTickCasts + "/" + deathCasts + "/" + duplicateDeathCasts
						+ " trigger=" + triggerSemanticsOk + " first0=" + (marketCasts.Count > 0 ? marketCasts[0].ToString() : "none")
						+ " alive=" + aliveFirstDue + "/" + aliveSecondDue + "/" + aliveAfterDeath;
				}
				catch (Exception marketEx) { marketDeathDiag = marketEx.GetType().Name + ": " + marketEx.Message; }
				finally
				{
					SpellSystem.SpellCastStarted -= marketCastSpy;
					ZombieSpellRollModule.ClearBoard(boardMarket);
					SpellBindings.ClearBoard(boardMarket);
					ZombieSpellRollModule.ClearBoard(boardMarketAlive);
					SpellBindings.ClearBoard(boardMarketAlive);
				}
				MagicSelfTest.Check("NZ18 jiangshi_naoshi (Death|Interval600) pauses timed summon while dying, fires Death once, and keeps alive Interval summons non-elite [" + marketDeathDiag + "]", marketDeathOnceOk);
			}
			finally
			{
				try { SpellBindings.ClearBoard(board2); } catch { }
			}
		}
	}
}
