// ============================================================================
// 内容侧自检：路障僵尸本体与三只精英怪（抽取池/数值/原型/透明/J 倍速）、
// 5 个法术（风行/呼风/呼风速行/吹飞/穿梭）及 风行+呼风 合成配方行为。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicRoadblockZombieContentSelfTest
	{
		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("roadblock-zombie (content)", RunTests);
		}

		private static ModZombieBehaviour BehaviourFor(int zombieType)
		{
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

		private static object Attach(object board, object zombie, string spellId)
		{
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			MethodInfo attach = typeof(MagicRoadblockZombieContent).GetMethod("AttachRolledSpell", BindingFlags.Static | BindingFlags.NonPublic);
			return attach != null ? attach.Invoke(null, new object[] { board, zombie, def }) : null;
		}

		private static void TickTo(object board, ref int cursor, int targetTick)
		{
			for (int t = cursor + 1; t <= targetTick; t++)
			{
				SpellSystem.Tick(board, t);
				SpellBindings.Tick(board);
			}
			cursor = Math.Max(cursor, targetTick);
		}

		private static SpellBindings.SpellBindingDetail BindingOf(object board, object raw, string spellId)
		{
			SpellBindings.SpellBindingDetail[] details = SpellBindings.GetBindingDetails(board);
			for (int i = 0; i < details.Length; i++)
			{
				SpellBindings.SpellBindingDetail d = details[i];
				if (d == null || d.Spell == null || d.RawTarget == null) continue;
				if (ReferenceEquals(d.RawTarget, raw) && string.Equals(d.Spell.Id, spellId, StringComparison.OrdinalIgnoreCase)) return d;
			}
			return null;
		}

		private static string PersistIdOf(object board, object raw, string spellId)
		{
			foreach (SpellBindingInfo info in SpellBindings.GetAll(board))
			{
				if (info == null || info.Spell == null) continue;
				if (!string.Equals(info.Spell.Id, spellId, StringComparison.OrdinalIgnoreCase)) continue;
				if (info.Bound.Kind == SpellEntityKind.Zombie && ReferenceEquals(info.Bound.Zombie.Zombie, raw)) return info.PersistId ?? string.Empty;
			}
			return string.Empty;
		}

		private static int CountBindingsFor(object board, object raw, string spellId)
		{
			int n = 0;
			SpellBindings.SpellBindingDetail[] details = SpellBindings.GetBindingDetails(board);
			for (int i = 0; i < details.Length; i++)
			{
				SpellBindings.SpellBindingDetail d = details[i];
				if (d == null || d.Spell == null || d.RawTarget == null) continue;
				if (!ReferenceEquals(d.RawTarget, raw)) continue;
				if (!string.IsNullOrEmpty(spellId) && !string.Equals(d.Spell.Id, spellId, StringComparison.OrdinalIgnoreCase)) continue;
				n++;
			}
			return n;
		}

		private static object MakePostSpawnContext(Type ctxT, object board, object zombie, int archetypeId, int systemKind, int baseZombieType)
		{
			object c = Activator.CreateInstance(ctxT);
			ctxT.GetProperty("Board").SetValue(c, board, null);
			ctxT.GetProperty("Zombie").SetValue(c, zombie, null);
			ctxT.GetProperty("Wave").SetValue(c, 1, null);
			ctxT.GetProperty("SystemKind").SetValue(c, systemKind, null);
			ctxT.GetProperty("BaseZombieType").SetValue(c, baseZombieType, null);
			ctxT.GetProperty("ConvertedToElite").SetValue(c, archetypeId > 0, null);
			ctxT.GetProperty("FinalArchetypeId").SetValue(c, archetypeId, null);
			ctxT.GetProperty("RemainingBudget").SetValue(c, 0, null);
			return c;
		}

		private static Type FindPostSpawnContextType()
		{
			foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
			{
				Type hooksT = null;
				try { hooksT = asm.GetType("EliteWaves.EliteWavesPostSpawnHooks", false); } catch { }
				if (hooksT == null) continue;
				return hooksT.Assembly.GetType("EliteWaves.EliteWavesPostSpawnContext", false);
			}
			return null;
		}

		private static void RunTests()
		{
			MagicRoadblockZombieContent.Initialize();

			// ---- RB01 三只路障精英原型：基础类型/点数/权重/血量/倍速/透明/原生路障帽/默认允许池 ----
			int a1 = ModContentRegistry.GetZombieArchetypeId(MagicRoadblockZombieContent.Elite1Id);
			int a2 = ModContentRegistry.GetZombieArchetypeId(MagicRoadblockZombieContent.Elite2Id);
			int a3 = ModContentRegistry.GetZombieArchetypeId(MagicRoadblockZombieContent.Elite3Id);
			ModZombieArchetypeDefinition e1 = a1 > 0 ? ModContentRegistry.GetZombieArchetype(a1) : null;
			ModZombieArchetypeDefinition e2 = a2 > 0 ? ModContentRegistry.GetZombieArchetype(a2) : null;
			ModZombieArchetypeDefinition e3 = a3 > 0 ? ModContentRegistry.GetZombieArchetype(a3) : null;
			ModZombieBehaviour vanillaBeh = BehaviourFor((int)ZombieType.ZOMBIE_TRAFFIC_CONE);
			string[] defaultAllowed = EliteWavesApi.GetDefaultAllowedIds();
			bool allAllowed = Array.IndexOf(defaultAllowed, MagicRoadblockZombieContent.Elite1Id) >= 0
				&& Array.IndexOf(defaultAllowed, MagicRoadblockZombieContent.Elite2Id) >= 0
				&& Array.IndexOf(defaultAllowed, MagicRoadblockZombieContent.Elite3Id) >= 0;
			bool rb01 = a1 > 0 && a2 > 0 && a3 > 0 && e1 != null && e2 != null && e3 != null && vanillaBeh != null
				&& e1.BaseZombieType == (int)ZombieType.ZOMBIE_TRAFFIC_CONE && e2.BaseZombieType == (int)ZombieType.ZOMBIE_TRAFFIC_CONE && e3.BaseZombieType == (int)ZombieType.ZOMBIE_TRAFFIC_CONE
				&& e1.ElitePoints == 1 && e2.ElitePoints == 2 && e3.ElitePoints == 3
				&& e1.ZombieWeight == 1000 && e2.ZombieWeight == 500 && e3.ZombieWeight == 50
				&& Math.Abs(e1.SpeedScale - 1.5f) < 0.001f && Math.Abs(e2.SpeedScale - 3f) < 0.001f && Math.Abs(e3.SpeedScale - 8f) < 0.001f
				&& Math.Abs(e3.HealthScale - 2f) < 0.001f
				&& e1.EnemyOriginalHelmOk() && e2.EnemyOriginalHelmOk() && e3.OriginalHelmType == HelmType.HELMTYPE_TRAFFIC_CONE && e3.OriginalHelmHealth == 740
				&& e1.TintR == 200 && e1.TintG == 200 && e1.TintB == 200 && e1.TintA == 255
				&& e2.TintR == 255 && e2.TintG == 255 && e2.TintB == 255 && e2.TintA == 255
				&& e3.TintA == 40 && e3.TintA < 255
				&& e1.Behaviour != null && e2.Behaviour != null && e3.Behaviour != null
				&& allAllowed;
			MagicSelfTest.Check("RB01 roadblock elite1/2/3 archetypes: ZOMBIE_TRAFFIC_CONE base, points 1/2/3, weights 1000/500/50, speeds 1.5/3/8, elite3 body540(healthScale2)/cone740, gray/white/transparent tintA40 with native cone helm, global default allowed", rb01);

			// ---- RB02 五个法术注册（派系/权重/强度/被动/消耗无） ----
			SpellDefinition dFx = MagicSpellCatalog.Get(MagicRoadblockZombieContent.SpellFengxing);
			SpellDefinition dHf = MagicSpellCatalog.Get(MagicRoadblockZombieContent.SpellHufeng);
			SpellDefinition dHx = MagicSpellCatalog.Get(MagicRoadblockZombieContent.SpellHufengSuXing);
			SpellDefinition dCf = MagicSpellCatalog.Get(MagicRoadblockZombieContent.SpellChuifei);
			SpellDefinition dCs = MagicSpellCatalog.Get(MagicRoadblockZombieContent.SpellChuansuo);
			Func<SpellDefinition, bool> spellBaseOk = d => d != null && d.UsableBy == SpellUsageFlags.Zombie && d.Activation == SpellActivationMode.Passive
				&& d.Targeting == SpellTargetingMode.None && d.Cost is NoneCost && d.Effect != null && d.OwnerId == MagicRoadblockZombieContent.OwnerId;
			ModStatusDefinition windBuffStatus = ModStatusRegistry.GetStatusDefinition(MagicRoadblockZombieContent.SpeedStatusId);
			ModStatusDefinition windSlowStatus = ModStatusRegistry.GetStatusDefinition(MagicRoadblockZombieContent.ChuifeiSlowStatusId);
			bool rb02 = spellBaseOk(dFx) && spellBaseOk(dHf) && spellBaseOk(dHx) && spellBaseOk(dCf) && spellBaseOk(dCs)
				&& windBuffStatus != null && windBuffStatus.IsBuff && !windBuffStatus.IsDebuff && windSlowStatus != null && windSlowStatus.IsDebuff && !windSlowStatus.IsBuff
				&& dFx.SchoolId == "wind" && dHf.SchoolId == "wind" && dHx.SchoolId == "comprehensive" && dCf.SchoolId == "wind" && dCs.SchoolId == "space"
				&& Math.Abs(dFx.Weight - 0.8f) < 0.001f && Math.Abs(dFx.Power - 1.5f) < 0.001f
				&& Math.Abs(dHf.Weight - 1f) < 0.001f && Math.Abs(dHf.Power - 1f) < 0.001f
				&& Math.Abs(dHx.Weight - 0.5f) < 0.001f && !dHx.HasExplicitPower && Math.Abs(dHx.Power - 2.5f) < 0.01f
				&& Math.Abs(dCf.Weight - 1f) < 0.001f && Math.Abs(dCf.Power - 2f) < 0.001f
				&& Math.Abs(dCs.Weight - 1f) < 0.001f && Math.Abs(dCs.Power - 2f) < 0.001f;
			string rb02Diag = "base=" + spellBaseOk(dFx) + "," + spellBaseOk(dHf) + "," + spellBaseOk(dHx) + "," + spellBaseOk(dCf) + "," + spellBaseOk(dCs)
				+ " fx[" + (dFx != null ? (dFx.SchoolId + "/" + dFx.Weight + "/" + dFx.Power) : "null") + "]"
				+ " hf[" + (dHf != null ? (dHf.SchoolId + "/" + dHf.Weight + "/" + dHf.Power) : "null") + "]"
				+ " hx[" + (dHx != null ? (dHx.SchoolId + "/" + dHx.Weight + "/" + dHx.Power + "/explicit=" + dHx.HasExplicitPower) : "null") + "]"
				+ " cf[" + (dCf != null ? (dCf.SchoolId + "/" + dCf.Weight + "/" + dCf.Power) : "null") + "]"
				+ " cs[" + (dCs != null ? (dCs.SchoolId + "/" + dCs.Weight + "/" + dCs.Power) : "null") + "]"
				+ " fxCost=" + (dFx != null && dFx.Cost != null ? dFx.Cost.GetType().Name : "null") + " fxOwner=" + (dFx != null ? dFx.OwnerId : "null");
			MagicSelfTest.Check("RB02 5 spells registered: fengxing(weight0.8/power1.5/wind), hufeng(1/1/wind), hufeng_suxing(0.5/inferred2.5/comprehensive fusion product), chuifei(1/2/wind), chuansuo(1/2/space); zombie passive no cost [" + rb02Diag + "]", rb02);

			// ---- RB03 抽取池：路障本体保持不抽；精英1=风行+呼风、精英2=穿梭、精英3=吹飞，费用按法强逐次累计 ----
			ZombieSpellRollRule ruleVanilla = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_TRAFFIC_CONE, 0);
			ZombieSpellRollRule rule1 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_TRAFFIC_CONE, a1);
			ZombieSpellRollRule rule2 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_TRAFFIC_CONE, a2);
			ZombieSpellRollRule rule3 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_TRAFFIC_CONE, a3);
			Func<ZombieSpellRollRule, string[], bool> poolOk = (r, ids) => r != null && r.Spells != null && r.Spells.Count == ids.Length
				&& ids.All(id => r.Spells.Any(s => string.Equals(s.SpellId, id, StringComparison.OrdinalIgnoreCase)))
				&& r.Probabilities != null && r.Probabilities.SequenceEqual(ZombieSpellRollRule.DefaultProbabilities)
				&& r.CostMultipliers == null;
			int spent1a, spent1b, spent2a, spent3a;
			List<SpellDefinition> draw1a = ZombieSpellRollModule.RollSpells(rule1, 1, 4, true, () => 0.0, out spent1a);
			List<SpellDefinition> draw1b = ZombieSpellRollModule.RollSpells(rule1, 1, 4, true, () => 0.99, out spent1b);
			List<SpellDefinition> draw2a = ZombieSpellRollModule.RollSpells(rule2, 2, 4, true, () => 0.0, out spent2a);
			List<SpellDefinition> draw3a = ZombieSpellRollModule.RollSpells(rule3, 3, 8, true, () => 0.0, out spent3a);
			bool rb03 = ruleVanilla != null && ruleVanilla.Spells != null && ruleVanilla.Spells.Count == 0
				&& poolOk(rule1, new[] { MagicRoadblockZombieContent.SpellFengxing, MagicRoadblockZombieContent.SpellHufeng })
				&& poolOk(rule2, new[] { MagicRoadblockZombieContent.SpellChuansuo })
				&& poolOk(rule3, new[] { MagicRoadblockZombieContent.SpellChuifei })
				&& draw1a.Count == 2 && spent1a == 3
				&& draw1b.Count == 1 && spent1b == (draw1b[0].Id == MagicRoadblockZombieContent.SpellFengxing ? 2 : 1)
				&& draw2a.Count == 1 && string.Equals(draw2a[0].Id, MagicRoadblockZombieContent.SpellChuansuo, StringComparison.OrdinalIgnoreCase) && spent2a == 4
				&& draw3a.Count == 1 && string.Equals(draw3a[0].Id, MagicRoadblockZombieContent.SpellChuifei, StringComparison.OrdinalIgnoreCase) && spent3a == 6;
			MagicSelfTest.Check("RB03 spell draw pools: vanilla roadblock remains no roll; elite1=[fengxing,hufeng], elite2=[chuansuo], elite3=[chuifei]; power costs: elite1 two spells ceil(1×(1.5+1)×1)=3, elite2 chuansuo power2 base2 cost4, elite3 chuifei power2 base3 cost6", rb03);

			// ---- RB04 路障本体 2 倍速（重复 OnSpawn/读档重建不叠乘） ----
			bool rb04 = false;
			float v1 = 0f, v2 = 0f;
			object b4 = MagicSelfTest.NewBoard(0);
			try
			{
				object z4 = MagicSelfTest.AddZombie(b4, 270, 2, 300f, 200f, 9901);
				Set(z4, "mVelX", 0.30f);
				ModZombieBehaviour bh = BehaviourFor((int)ZombieType.ZOMBIE_TRAFFIC_CONE);
				ModZombieContext ctx4 = Context(z4);
				if (bh != null && ctx4 != null)
				{
					bh.OnSpawn(ctx4);
					v1 = Float(z4, "mVelX");
					bh.OnSpawn(ctx4); // 模拟读档重建：实体 KV 基准 0.3 已存在，不应再次 ×2
					v2 = Float(z4, "mVelX");
				}
				rb04 = bh != null && Math.Abs(v1 - 0.6f) < 0.0001f && Math.Abs(v2 - 0.6f) < 0.0001f;
			}
			finally { SpellBindings.ClearBoard(b4); ZombieSpellRollModule.ClearBoard(b4); }
			MagicSelfTest.Check("RB04 vanilla roadblock behaviour doubles base speed x2 (0.30->0.60) and stays 0.60 on repeated OnSpawn/save-reload [v1=" + v1.ToString("0.###") + " v2=" + v2.ToString("0.###") + "]", rb04);

			// ---- RB05 精英原型应用：精英3 血量 540、速度 ×8、透明 alpha 40 着色 ----
			bool rb05 = false;
			int hp3 = -1; float vel3 = -1f; bool tint3 = false; int alpha3 = -1;
			object b5 = MagicSelfTest.NewBoard(0);
			try
			{
				object z5 = MagicSelfTest.AddZombie(b5, 270, 2, 400f, 200f, 9902);
				Set(z5, "mVelX", 0.3f);
				bool applied = ModContentRegistry.ApplyZombieArchetype(z5, a3);
				hp3 = Int(z5, "mBodyHealth");
				vel3 = Float(z5, "mVelX");
				tint3 = Bool(z5, "mModHasTint");
				alpha3 = Int(z5, "mModTintA");
				// 相对原版基础速度直接 ×8：0.3 -> 2.4；精英不再额外套用普通路障的 ×2。
				rb05 = applied && hp3 == 540 && Math.Abs(vel3 - 2.4f) < 0.001f && tint3 && alpha3 == 40;
			}
			finally { SpellBindings.ClearBoard(b5); ZombieSpellRollModule.ClearBoard(b5); }
			MagicSelfTest.Check("RB05 elite3 applied: bodyHealth 270->540, vanilla base0.3 -> x8 =2.4, alpha tint A=40 [hp=" + hp3 + " vel=" + vel3.ToString("0.###") + " tint=" + tint3 + " A=" + alpha3 + "]", rb05);

			// ---- RB05b 步速重置保留：绑定精英3的僵尸再次 PickRandomSpeed 后仍为基础速度×8；普通僵尸不乘 ----
			bool rb05b = false; string rb05bDiag = "";
			object b5b = MagicSelfTest.NewBoard(0);
			try
			{
				object z5b = MagicSelfTest.AddZombie(b5b, 540, 2, 500f, 200f, 9903);
				Set(z5b, "mModZombieDefId", a3);
				MethodInfo pick = z5b.GetType().GetMethod("PickRandomSpeed", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
				try { pick?.Invoke(z5b, null); } catch (TargetInvocationException) { }
				float afterReset = Float(z5b, "mVelX");
				object plain = MagicSelfTest.AddZombie(b5b, 270, 2, 500f, 200f, 9904);
				try { pick?.Invoke(plain, null); } catch (TargetInvocationException) { }
				float plainReset = Float(plain, "mVelX");
				rb05b = pick != null && afterReset >= 1.83f && afterReset <= 2.97f && plainReset >= 0.229f && plainReset <= 0.371f;
				rb05bDiag = "eliteReset=" + afterReset.ToString("0.###") + " plain=" + plainReset.ToString("0.###");
			}
			finally { SpellBindings.ClearBoard(b5b); ZombieSpellRollModule.ClearBoard(b5b); }
			MagicSelfTest.Check("RB05b elite3 SpeedScale survives native PickRandomSpeed reset [" + rb05bDiag + "]", rb05b);

			// ---- RB06 风行：3x3 圆碰撞箱 + 不含自己 + 多只取最高不叠乘 + 指数衰减 + 到期消失 + 风环状态 ----
			bool rb06a = false, rb06b = false, rb06c = false;
			string rb06Diag = "";
			object b6 = MagicSelfTest.NewBoard(0);
			try
			{
				int row = 2;
				float x4 = ModNativeWorldApi.GridToDesignX(b6, 4, row);
				float y2 = ModNativeWorldApi.GridToDesignY(b6, 0, row);
				object caster = MagicSelfTest.AddZombie(b6, 270, row, x4, y2, 9903);
				object near = MagicSelfTest.AddZombie(b6, 270, row, x4 - 80f, y2, 9904);
				object diag = MagicSelfTest.AddZombie(b6, 270, row + 1, x4 - 80f, ModNativeWorldApi.GridToDesignY(b6, 0, row + 1), 9905);
				object far = MagicSelfTest.AddZombie(b6, 270, row, x4 - 320f, y2, 9906);
				object attached = Attach(b6, caster, MagicRoadblockZombieContent.SpellFengxing);
				SpellBindings.SpellBindingDetail fxBinding = BindingOf(b6, caster, MagicRoadblockZombieContent.SpellFengxing);
				bool bindingOk = attached is bool && (bool)attached && fxBinding != null && fxBinding.Options != null
					&& (fxBinding.Options.Triggers & SpellBindingTriggers.Interval) != 0
					&& fxBinding.Options.IntervalTicks == MagicRoadblockZombieContent.FengxingAuraIntervalTicks
					&& PersistIdOf(b6, caster, MagicRoadblockZombieContent.SpellFengxing) == "magic_edition:roadblock_zombie:" + MagicRoadblockZombieContent.SpellFengxing;
				int t = 0;
				TickTo(b6, ref t, 20);
				bool nearStatus = ModStatusRegistry.HasStatus(near, MagicRoadblockZombieContent.SpeedStatusId);
				float nearMult = MagicRoadblockZombieContent.EvaluateSpeedFactor(b6, near);
				bool diagStatus = ModStatusRegistry.HasStatus(diag, MagicRoadblockZombieContent.SpeedStatusId);
				bool casterNoStatus = !ModStatusRegistry.HasStatus(caster, MagicRoadblockZombieContent.SpeedStatusId);
				bool farNoStatus = !ModStatusRegistry.HasStatus(far, MagicRoadblockZombieContent.SpeedStatusId);
				// 多只风行重叠：只取最高倍率 2.0，不叠乘（若叠乘会 >2）
				MagicRoadblockZombieContent.ApplyWindContribution(b6, near, new object(), 1.4f, 20);
				float mergedMult = MagicRoadblockZombieContent.EvaluateSpeedFactor(b6, near);
				bool fxNear = MagicRoadblockZombieContent.GetWindFxStates(b6).Any(s => ReferenceEquals(s.Zombie, near));
				bool fxCaster = MagicRoadblockZombieContent.GetWindFxStates(b6).Any(s => ReferenceEquals(s.Zombie, caster));
				bool fxFar = MagicRoadblockZombieContent.GetWindFxStates(b6).Any(s => ReferenceEquals(s.Zombie, far));
				rb06a = bindingOk && nearStatus && diagStatus && casterNoStatus && farNoStatus
					&& Math.Abs(nearMult - 2f) < 0.02f && Math.Abs(mergedMult - nearMult) < 0.001f
					&& fxNear && !fxCaster && !fxFar;
				// 公式与随时间衰减：t=0 -> 2；t=1500 -> sqrt(2)；t>=3000 -> <=1
				float f0 = MagicRoadblockZombieContent.ComputeWindMultiplier(0);
				float fHalf = MagicRoadblockZombieContent.ComputeWindMultiplier(1500);
				float fEnd = MagicRoadblockZombieContent.ComputeWindMultiplier(3000);
				float fPast = MagicRoadblockZombieContent.ComputeWindMultiplier(3600);
				TickTo(b6, ref t, 120);
				float decayed = MagicRoadblockZombieContent.EvaluateSpeedFactor(b6, near);
				float expectedDecayed = MagicRoadblockZombieContent.ComputeWindMultiplier(100);
				rb06b = Math.Abs(f0 - 2f) < 0.001f && Math.Abs(fHalf - 1.41421356f) < 0.001f
					&& fEnd <= 1.0001f && fPast < 1f
					&& Math.Abs(decayed - expectedDecayed) < 0.02f && decayed > 1.8f && decayed < 2f;
				// 停止刷新后超过贡献有效期：倍率回到 1，风环消失
				SpellSystem.Tick(b6, 500);
				float expired = MagicRoadblockZombieContent.EvaluateSpeedFactor(b6, near);
				bool expiredFx = MagicRoadblockZombieContent.GetWindFxStates(b6).Count == 0;
				rb06c = Math.Abs(expired - 1f) < 0.0001f && expiredFx;
				rb06Diag = "near=" + nearMult.ToString("0.###") + " merged=" + mergedMult.ToString("0.###") + " decayed=" + decayed.ToString("0.###") + " expired=" + expired.ToString("0.###")
					+ " f0=" + f0.ToString("0.###") + " fHalf=" + fHalf.ToString("0.###") + " nearStatus=" + nearStatus + " diagStatus=" + diagStatus + " farNo=" + farNoStatus
					+ " bindOk=" + bindingOk + " fxNear=" + fxNear + " fxCaster=" + fxCaster + " fxFar=" + fxFar
					+ " fEnd=" + fEnd.ToString("0.###") + " fPast=" + fPast.ToString("0.###") + " expFx=" + expiredFx
					+ " a=" + rb06a + " b=" + rb06b + " c=" + rb06c
					+ " trig=" + (fxBinding != null && fxBinding.Options != null ? fxBinding.Options.Triggers.ToString() : "null")
					+ " iv=" + (fxBinding != null && fxBinding.Options != null ? fxBinding.Options.IntervalTicks : -1)
					+ " pid=" + (fxBinding != null && fxBinding.Options != null ? fxBinding.Options.PersistId : "null");
			}
			finally { SpellBindings.ClearBoard(b6); ZombieSpellRollModule.ClearBoard(b6); }
			MagicSelfTest.Check("RB06 fengxing aura: 3x3 circle collision includes same-row/adjacent diagonal, excludes caster & far zombie, overlapping casters take max not multiply, x=2^(1-t/3000) decays, expires when refresh stops, wind ring fx markers; [" + rb06Diag + "]", rb06a && rb06b && rb06c);

			// ---- RB07 呼风：同行前方 1 格宽区域其他僵尸前进 1 格，区间外/自身不动；每 5s 一次最多 3 次 ----
			bool rb07a = false, rb07b = false;
			string rb07Diag = "";
			object b7 = MagicSelfTest.NewBoard(0);
			try
			{
				float x = 480f;
				int row = 2;
				float y = ModNativeWorldApi.GridToDesignY(b7, 0, row);
				object caster = MagicSelfTest.AddZombie(b7, 270, row, x, y, 9907);
				object frontA = MagicSelfTest.AddZombie(b7, 270, row, x - 30f, y, 9908);
				object frontB = MagicSelfTest.AddZombie(b7, 270, row, x - 80f, y, 9909);
				object outL = MagicSelfTest.AddZombie(b7, 270, row, x - 90f, y, 9910);
				object behind = MagicSelfTest.AddZombie(b7, 270, row, x + 20f, y, 9911);
				object otherRow = MagicSelfTest.AddZombie(b7, 270, row + 1, x - 40f, ModNativeWorldApi.GridToDesignY(b7, 0, row + 1), 9912);
				object attached = Attach(b7, caster, MagicRoadblockZombieContent.SpellHufeng);
				SpellBindings.SpellBindingDetail hfBinding = BindingOf(b7, caster, MagicRoadblockZombieContent.SpellHufeng);
				bool bindingOk = attached is bool && (bool)attached && hfBinding != null && hfBinding.Options != null
					&& (hfBinding.Options.Triggers & SpellBindingTriggers.Interval) != 0
					&& hfBinding.Options.IntervalTicks == 500 && hfBinding.Options.MaxCasts == 3;
				int t = 0;
				TickTo(b7, ref t, 400);
				bool noEarlyMove = Math.Abs(Float(frontA, "mPosX") - (x - 30f)) < 0.01f;
				TickTo(b7, ref t, 500);
				float pA = Float(frontA, "mPosX"), pB = Float(frontB, "mPosX"), pOut = Float(outL, "mPosX"), pBehind = Float(behind, "mPosX"), pOther = Float(otherRow, "mPosX");
				int gust = MagicRoadblockZombieContent.GetGustFxCount(b7);
				rb07a = bindingOk && noEarlyMove
					&& Math.Abs(pA - (x - 30f - 80f)) < 0.01f && Math.Abs(pB - (x - 80f - 80f)) < 0.01f
					&& Math.Abs(pOut - (x - 90f)) < 0.01f && Math.Abs(pBehind - (x + 20f)) < 0.01f && Math.Abs(pOther - (x - 40f)) < 0.01f
					&& gust > 0;
				// 首次吹出后目标已离开前方1格区：没有可吹僵尸时不应再释放、不计次数（绑定与剩余次数保留）。
				TickTo(b7, ref t, 1000);
				bool noTargetHold = CountBindingsFor(b7, caster, MagicRoadblockZombieContent.SpellHufeng) == 1
					&& MagicRoadblockZombieContent.GetGustFxCount(b7) == gust;
				// 重新把两只僵尸放回前方区域，验证后续仍可正常消耗剩余次数直到第3次后失效。
				Set(frontA, "mPosX", x - 30f); Set(frontB, "mPosX", x - 80f);
				TickTo(b7, ref t, 1500);
				Set(frontA, "mPosX", x - 30f); Set(frontB, "mPosX", x - 80f);
				TickTo(b7, ref t, 2000);
				rb07b = noTargetHold && CountBindingsFor(b7, caster, MagicRoadblockZombieContent.SpellHufeng) == 0;
				rb07Diag = "attached=" + attached + " interval=" + (hfBinding != null && hfBinding.Options != null ? hfBinding.Options.IntervalTicks : -1)
					+ " pA=" + pA.ToString("0.#") + " pB=" + pB.ToString("0.#") + " gust=" + gust + " remaining=" + CountBindingsFor(b7, caster, MagicRoadblockZombieContent.SpellHufeng);
			}
			finally { SpellBindings.ClearBoard(b7); ZombieSpellRollModule.ClearBoard(b7); }
			MagicSelfTest.Check("RB07 hufeng: every 500t moves other zombies in same-row front 1-cell zone forward 80 (1 cell), leaves outside/behind/other-row/self untouched, wind gust fx, max 3 casts then binding removed [" + rb07Diag + "]", rb07a && rb07b);

			// ---- RB08 吹飞：被啃植物 + 同列上下各 1 格共最多 3 株被移除且不触发植物死亡事件；之后自身减速 1/4，法术失效 ----
			bool rb08 = false;
			string rb08Diag = "";
			object b8 = MagicSelfTest.NewBoard(0);
			MethodInfo addPlantM = typeof(MagicSelfTest).GetMethod("AddPlant", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			try
			{
				SpellBindings.ClearBoard(b8);
				ZombieSpellRollModule.ClearBoard(b8);
				Func<int, int, object> addPlant = (r, c) =>
				{
					object p = addPlantM != null ? addPlantM.Invoke(null, new object[] { b8, 300, r, c, ModNativeWorldApi.GridToDesignX(b8, c, r), ModNativeWorldApi.GridToDesignY(b8, c, r), 9950 + r * 16 + c }) : null;
					return p;
				};
				object pEaten = addPlant(2, 3);
				object pUp = addPlant(1, 3);
				object pDown = addPlant(3, 3);
				object pOther = addPlant(2, 2);
				object pFar = addPlant(0, 3);
				object caster = MagicSelfTest.AddZombie(b8, 270, 2, ModNativeWorldApi.GridToDesignX(b8, 3, 2), ModNativeWorldApi.GridToDesignY(b8, 0, 2), 9920);
				Set(caster, "mIsEating", true);
				Set(caster, "mTargetPlantID", pEaten);
				int plantDiedEvents = 0;
				EventHandler<ModPlantEventArgs> plantDiedSpy = (s, e) => { if (e != null && (ReferenceEquals(e.Plant, pEaten) || ReferenceEquals(e.Plant, pUp) || ReferenceEquals(e.Plant, pDown))) plantDiedEvents++; };
				object attach = null;
				SpellBindings.SpellBindingDetail cfBinding = null;
				bool eventHooked = false;
				try
				{
					using (ModContext.Activate(new ModOwner(MagicRoadblockZombieContent.OwnerId, "magic_edition", typeof(MagicRoadblockZombieContent).Assembly)))
					{
						ModLevelEventApi.PlantDied += plantDiedSpy;
						eventHooked = true;
					}
				}
				catch { eventHooked = false; }
				try
				{
					attach = Attach(b8, caster, MagicRoadblockZombieContent.SpellChuifei);
					cfBinding = BindingOf(b8, caster, MagicRoadblockZombieContent.SpellChuifei);
					int t = 0;
					TickTo(b8, ref t, 15);
				}
				finally
				{
					if (eventHooked)
					{
						try
						{
							using (ModContext.Activate(new ModOwner(MagicRoadblockZombieContent.OwnerId, "magic_edition", typeof(MagicRoadblockZombieContent).Assembly)))
							{
								ModLevelEventApi.PlantDied -= plantDiedSpy;
							}
						}
						catch { }
					}
				}
				bool bindingOk = attach is bool && (bool)attach && cfBinding != null && cfBinding.Options != null
					&& (cfBinding.Options.Triggers & SpellBindingTriggers.ConditionPoll) != 0 && cfBinding.Options.MaxCasts == 1;
				bool dead3 = Bool(pEaten, "mDead") && Bool(pUp, "mDead") && Bool(pDown, "mDead");
				bool othersAlive = !Bool(pOther, "mDead") && !Bool(pFar, "mDead");
				bool slowOk = ModStatusRegistry.HasStatus(caster, MagicRoadblockZombieContent.ChuifeiSlowStatusId);
				ModStatusDefinition slowDef = ModStatusRegistry.GetStatusDefinition(MagicRoadblockZombieContent.ChuifeiSlowStatusId);
				bool slowDefOk = slowDef != null && Math.Abs(slowDef.SpeedMultiplier - 0.25f) < 0.0001f;
				bool invalidated = CountBindingsFor(b8, caster, MagicRoadblockZombieContent.SpellChuifei) == 0;
				// 验证速度与逻辑更新拆分：吹飞只影响实际移动速度×1/4，不影响Update次数（行走与啃咬均4帧4次）。
				object zSlow = MagicSelfTest.AddZombie(b8, 270, 0, 200f, 80f, 9921);
				bool slowApplied = ModStatusRegistry.ApplyStatus(zSlow, MagicRoadblockZombieContent.ChuifeiSlowStatusId, 1000, 1, zSlow);
				MethodInfo beforeZombieUpdate = typeof(ModStatusRegistry).GetMethod("BeforeZombieUpdate", BindingFlags.Static | BindingFlags.NonPublic);
				MethodInfo moveMultiplier = typeof(ModStatusRegistry).GetMethod("GetZombieMovementSpeedMultiplier", BindingFlags.Static | BindingFlags.NonPublic);
				int updates = 0;
				if (slowApplied && beforeZombieUpdate != null)
					for (int i = 0; i < 4; i++) updates += Convert.ToInt32(beforeZombieUpdate.Invoke(null, new object[] { zSlow }));
				float slowMove = moveMultiplier != null ? Convert.ToSingle(moveMultiplier.Invoke(null, new object[] { zSlow })) : -1f;
				// 吹飞迟缓只减慢行走：进入啃咬状态时不再按1/4跳过Update，啃咬动画与节拍保持原版速度（4帧推进4次）。
				object zEatSlow = MagicSelfTest.AddZombie(b8, 270, 0, 260f, 80f, 9922);
				bool eatSlowApplied = ModStatusRegistry.ApplyStatus(zEatSlow, MagicRoadblockZombieContent.ChuifeiSlowStatusId, 1000, 1, zEatSlow);
				Set(zEatSlow, "mIsEating", true);
				int eatingUpdates = 0;
				if (eatSlowApplied && beforeZombieUpdate != null)
					for (int i = 0; i < 4; i++) eatingUpdates += Convert.ToInt32(beforeZombieUpdate.Invoke(null, new object[] { zEatSlow }));
				rb08 = bindingOk && dead3 && othersAlive && plantDiedEvents == 0 && slowOk && slowDefOk && invalidated && updates == 4 && eatingUpdates == 4
					&& slowDef != null && slowDef.AffectsSpeed && !slowDef.AffectsLogicUpdates && Math.Abs(slowMove - 0.25f) < 0.0001f;
				rb08Diag = "attached=" + attach + " dead3=" + dead3 + " othersAlive=" + othersAlive + " plantDied=" + plantDiedEvents + " slow=" + slowOk + " invalidated=" + invalidated + " updates4=" + updates + " eatingUpdates4=" + eatingUpdates + " move=" + slowMove;
			}
			finally { SpellBindings.ClearBoard(b8); ZombieSpellRollModule.ClearBoard(b8); }
			MagicSelfTest.Check("RB08 chuifei: eating plant + same-col up/down cells blown away (3 plants) without plant_died event, unrelated plants untouched, caster slowed x0.25 status, binding consumed after 1 cast [" + rb08Diag + "]", rb08);

			// ---- RB09 穿梭：碰到植物越过、3s 冷却、速率 ×0.8 且最低不低于 1×（有加速时按 0.8 衰减） ----
			bool rb09 = false;
			string rb09Diag = "";
			object b9 = MagicSelfTest.NewBoard(0);
			try
			{
				SpellBindings.ClearBoard(b9);
				ZombieSpellRollModule.ClearBoard(b9);
				Func<int, int, object> addPlant = (r, c) =>
				{
					object p = addPlantM != null ? addPlantM.Invoke(null, new object[] { b9, 300, r, c, ModNativeWorldApi.GridToDesignX(b9, c, r), ModNativeWorldApi.GridToDesignY(b9, c, r), 9960 + r * 16 + c }) : null;
					return p;
				};
				object p4 = addPlant(2, 4);
				object p3 = addPlant(2, 3);
				float cellL4 = ModNativeWorldApi.GridToDesignX(b9, 4, 2);
				float y2 = ModNativeWorldApi.GridToDesignY(b9, 0, 2);
				object caster = MagicSelfTest.AddZombie(b9, 270, 2, cellL4 + 70f, y2, 9930);
				object attach = Attach(b9, caster, MagicRoadblockZombieContent.SpellChuansuo);
				SpellBindings.SpellBindingDetail csBinding = BindingOf(b9, caster, MagicRoadblockZombieContent.SpellChuansuo);
				bool bindingOk = attach is bool && (bool)attach && csBinding != null && csBinding.Options != null
					&& (csBinding.Options.Triggers & SpellBindingTriggers.ConditionPoll) != 0 && csBinding.Options.MaxCasts == 0;
				int t = 0;
				TickTo(b9, ref t, 12);
				float after1 = Float(caster, "mPosX");
				float shuttle1 = MagicRoadblockZombieContent.GetShuttleFactor(b9, caster);
				float eff1 = MagicRoadblockZombieContent.EvaluateSpeedFactor(b9, caster);
				bool expectedPast4 = Math.Abs(after1 - (cellL4 - 80f * MagicRoadblockZombieContent.ChuansuoLandingMarginCells)) < 0.01f;
				bool stillPlant4 = !Bool(p4, "mDead");
				TickTo(b9, ref t, 100);
				float afterCooldown = Float(caster, "mPosX");
				bool cooldownOk = Math.Abs(afterCooldown - after1) < 0.001f;
				TickTo(b9, ref t, 310);
				float after2 = Float(caster, "mPosX");
				float shuttle2 = MagicRoadblockZombieContent.GetShuttleFactor(b9, caster);
				bool passedAgain = Math.Abs(after2 - (after1 - 80f)) < 0.01f;
				MagicRoadblockZombieContent.ApplySharedBuff(b9, caster, 3f, 320, caster);
				float effBuffed = MagicRoadblockZombieContent.EvaluateSpeedFactor(b9, caster);
				bool floorOk = Math.Abs(eff1 - 1f) < 0.001f && Math.Abs(shuttle1 - 0.8f) < 0.001f && Math.Abs(shuttle2 - 0.64f) < 0.001f;
				bool buffDecayOk = Math.Abs(effBuffed - 1.92f) < 0.01f; // max(1, 3 × 0.64) = 1.92
				rb09 = bindingOk && expectedPast4 && stillPlant4 && cooldownOk && passedAgain && floorOk && buffDecayOk;
				rb09Diag = "attached=" + attach + " after1=" + after1.ToString("0.#") + " afterCooldown=" + afterCooldown.ToString("0.#") + " after2=" + after2.ToString("0.#")
					+ " shuttle=" + shuttle1.ToString("0.##") + "/" + shuttle2.ToString("0.##") + " eff=" + eff1.ToString("0.##") + " buffed=" + effBuffed.ToString("0.##");
			}
			finally { SpellBindings.ClearBoard(b9); ZombieSpellRollModule.ClearBoard(b9); }
			MagicSelfTest.Check("RB09 chuansuo: passes plant on contact (teleport past cell), 3s cooldown blocks chain cast, shuttle factor x0.8 each pass with effective speed floored at 1x, buffed 3x*0.64=1.92 [" + rb09Diag + "]", rb09);

			// ---- RB10 呼风速行合成：风行+呼风 -> 呼啸（每 3s/最多3次）；3×3 含自身前进1格 + 共享 3x/2x/1.5x；第3次后自杀不触发亡语 ----
			bool rb10a = false, rb10b = false, rb10c = false;
			string rb10Diag = "";
			object b10 = MagicSelfTest.NewBoard(0);
			SpellDefinition dummyDeath = null;
			try
			{
				SpellBindings.ClearBoard(b10);
				ZombieSpellRollModule.ClearBoard(b10);
				int row = 2;
				float x4 = ModNativeWorldApi.GridToDesignX(b10, 4, row);
				float y2 = ModNativeWorldApi.GridToDesignY(b10, 0, row);
				object caster = MagicSelfTest.AddZombie(b10, 270, row, x4, y2, 9940);
				Set(caster, "mVelX", 0.3f);
				Set(caster, "mHasHelm", true);
				Set(caster, "mHelmHealth", 740);
				Set(caster, "mHelmMaxHealth", 740);
				object other = MagicSelfTest.AddZombie(b10, 270, row, x4 - 80f, y2, 9941);
				object diag = MagicSelfTest.AddZombie(b10, 270, row + 1, x4 - 80f, ModNativeWorldApi.GridToDesignY(b10, 0, row + 1), 9942);
				object far = MagicSelfTest.AddZombie(b10, 270, row, x4 - 400f, y2, 9943);
				object attFx = Attach(b10, caster, MagicRoadblockZombieContent.SpellFengxing);
				object attHf = Attach(b10, caster, MagicRoadblockZombieContent.SpellHufeng);
				// 合成前给施法者挂一条独立的训练用亡语绑定，用于验证自杀不触发亡语
				bool dummyFired = false;
				dummyDeath = new SpellDefinition
				{
					OwnerId = MagicRoadblockZombieContent.OwnerId, Id = "magic_edition:roadblock_selftest_death", Name = "自检亡语",
					School = SpellSchoolKind.Storm, SchoolId = "wind",
					Weight = 0f, Power = 1f,
					UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
					Targeting = SpellTargetingMode.None, Cost = new NoneCost(),
					Effect = new ActionEffect(c => { dummyFired = true; })
				};
				MagicSpellCatalog.Register(dummyDeath);
				SpellTarget casterTarget = default(SpellTarget);
				foreach (ModZombieView v in ModSceneApi.GetZombies(b10, true))
					if (ReferenceEquals(v.Zombie, caster)) { casterTarget = SpellTarget.FromZombie(v); break; }
				using (ModContext.Activate(new ModOwner(MagicRoadblockZombieContent.OwnerId, "magic_edition", typeof(MagicRoadblockZombieContent).Assembly)))
				{
					SpellBindings.BindOnDeath(b10, casterTarget, dummyDeath, new SpellBindingOptions
					{
						Triggers = SpellBindingTriggers.Death, PersistAcrossSave = false, MaxCasts = 0, AimFactory = MagicRoadblockZombieContent.BuildBindingAim
					});
				}
				int fusions = SpellFusion.ProcessBoardBindings(b10);
				SpellBindings.SpellBindingDetail product = BindingOf(b10, caster, MagicRoadblockZombieContent.SpellHufengSuXing);
				bool productOk = fusions >= 1 && product != null && product.Options != null
					&& product.Options.Triggers == SpellBindingTriggers.Interval
					&& product.Options.IntervalTicks == MagicRoadblockZombieContent.HufengSuXingIntervalTicks
					&& product.Options.MaxCasts == MagicRoadblockZombieContent.HufengSuXingMaxCasts
					&& PersistIdOf(b10, caster, MagicRoadblockZombieContent.SpellHufengSuXing) == "magic_edition:roadblock_zombie:" + MagicRoadblockZombieContent.SpellHufengSuXing
					&& BindingOf(b10, caster, MagicRoadblockZombieContent.SpellFengxing) == null
					&& BindingOf(b10, caster, MagicRoadblockZombieContent.SpellHufeng) == null;
				float casterStart = Float(caster, "mPosX");
				float otherStart = Float(other, "mPosX");
				float diagStart = Float(diag, "mPosX");
				float farStart = Float(far, "mPosX");
				int t = 0;
				TickTo(b10, ref t, 300);
				float m1Other = MagicRoadblockZombieContent.EvaluateSpeedFactor(b10, other);
				float m1Self = MagicRoadblockZombieContent.EvaluateSpeedFactor(b10, caster);
				float m1Far = MagicRoadblockZombieContent.EvaluateSpeedFactor(b10, far);
				bool moved1 = Math.Abs(Float(caster, "mPosX") - (casterStart - 80f)) < 0.01f
					&& Math.Abs(Float(other, "mPosX") - (otherStart - 80f)) < 0.01f
					&& Math.Abs(Float(diag, "mPosX") - (diagStart - 80f)) < 0.01f
					&& Math.Abs(Float(far, "mPosX") - farStart) < 0.01f;
				bool buff1 = Math.Abs(m1Other - 3f) < 0.01f && Math.Abs(m1Self - 3f) < 0.01f && Math.Abs(m1Far - 1f) < 0.01f;
				rb10a = productOk && moved1 && buff1 && !Bool(caster, "mDead");
				TickTo(b10, ref t, 600);
				float m2Other = MagicRoadblockZombieContent.EvaluateSpeedFactor(b10, other);
				bool moved2 = Math.Abs(Float(other, "mPosX") - (otherStart - 160f)) < 0.01f;
				rb10b = moved2 && Math.Abs(m2Other - 2f) < 0.01f;
				TickTo(b10, ref t, 900);
				float m3Other = MagicRoadblockZombieContent.EvaluateSpeedFactor(b10, other);
				bool moved3 = Math.Abs(Float(other, "mPosX") - (otherStart - 240f)) < 0.01f;
				bool deadSelf = Bool(caster, "mDead");
				bool helmUntouched = Int(caster, "mHelmHealth") == 740;
				bool bindingsCleared = CountBindingsFor(b10, caster, null) == 0;
				// 自检亡语尝试：即使再显式广播死亡事件，也因绑定已移除而不会触发
				SpellBindings.NotifyZombieDied(b10, caster);
				bool deathrattleSilent = !dummyFired;
				rb10c = moved3 && Math.Abs(m3Other - 1.5f) < 0.01f && deadSelf && helmUntouched && bindingsCleared && deathrattleSilent;
				rb10Diag = "fusions=" + fusions + " product=" + (product != null) + " m1=" + m1Other.ToString("0.##") + "/" + m1Self.ToString("0.##") + "/" + m1Far.ToString("0.##")
					+ " m2=" + m2Other.ToString("0.##") + " m3=" + m3Other.ToString("0.##") + " dead=" + deadSelf + " helm=" + Int(caster, "mHelmHealth")
					+ " cleared=" + bindingsCleared + " deathrattle=" + dummyFired
					+ " productOk=" + productOk + " moved1=" + moved1 + " buff1=" + buff1 + " moved2=" + moved2 + " moved3=" + moved3
					+ " dSelf=" + (Float(caster, "mPosX") - (casterStart - 240f)).ToString("0.##")
					+ " dOther=" + (Float(other, "mPosX") - (otherStart - 240f)).ToString("0.##")
					+ " dDiag=" + (Float(diag, "mPosX") - (diagStart - 240f)).ToString("0.##")
					+ " prodTrig=" + (product != null && product.Options != null ? product.Options.Triggers.ToString() : "null")
					+ " prodIv=" + (product != null && product.Options != null ? product.Options.IntervalTicks : -1)
					+ " prodMax=" + (product != null && product.Options != null ? product.Options.MaxCasts : -1)
					+ " prodPid=" + (product != null && product.Options != null ? product.Options.PersistId : "null")
					+ " fxLeft=" + (BindingOf(b10, caster, MagicRoadblockZombieContent.SpellFengxing) != null)
					+ " hfLeft=" + (BindingOf(b10, caster, MagicRoadblockZombieContent.SpellHufeng) != null);
			}
			finally
			{
				SpellBindings.ClearBoard(b10);
				ZombieSpellRollModule.ClearBoard(b10);
				if (dummyDeath != null) { try { MagicSpellCatalog.Unregister(dummyDeath.Id); } catch { } }
			}
			MagicSelfTest.Check("RB10 hufeng+suxing fusion product: interval 300t max 3 casts, each cast moves 3x3 circle (incl self) 1 cell and shares buff 3x/2x/1.5x for 3s, self dies after 3rd ignoring armor with no deathrattle fired [" + rb10Diag + "]", rb10a && rb10b && rb10c);

			// ---- RB11 抽取->挂载真实链路：elite_waves PostSpawn 钩子给路障精英随机抽法术并动态绑定（无固定绑定）；普通路障不抽 ----
			bool rb11 = false;
			string rb11Diag = "";
			Type ctxT = FindPostSpawnContextType();
			if (ctxT != null)
			{
				object b11 = MagicSelfTest.NewBoard(0);
				try
				{
					SpellBindings.ClearBoard(b11);
					ZombieSpellRollModule.ClearBoard(b11);
					object van = MagicSelfTest.AddZombie(b11, 270, 2, 300f, 200f, 9970);
					ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, b11, van, 0, 2, (int)ZombieType.ZOMBIE_TRAFFIC_CONE));
					int vanHeld = ZombieSpellRollModule.GetHeldSpells(b11, van).Count;
					ZombieSpellRollModule.ClearBoard(b11);
					SpellBindings.ClearBoard(b11);

					object ez1 = MagicSelfTest.AddZombie(b11, 270, 1, 300f, 100f, 9971);
					Set(ez1, "mModZombieDefId", a1);
					ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, b11, ez1, a1, 2, (int)ZombieType.ZOMBIE_TRAFFIC_CONE));
					List<SpellDefinition> held1 = ZombieSpellRollModule.GetHeldSpells(b11, ez1);
					bool e1Ok = held1.Count >= 1 && held1.Count <= 2
						&& held1.All(d => d.Id == MagicRoadblockZombieContent.SpellFengxing || d.Id == MagicRoadblockZombieContent.SpellHufeng)
						&& held1.All(d => BindingOf(b11, ez1, d.Id) != null);

					object ez2 = MagicSelfTest.AddZombie(b11, 270, 3, 300f, 300f, 9972);
					Set(ez2, "mModZombieDefId", a2);
					ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, b11, ez2, a2, 2, (int)ZombieType.ZOMBIE_TRAFFIC_CONE));
					List<SpellDefinition> held2 = ZombieSpellRollModule.GetHeldSpells(b11, ez2);
					bool e2Ok = held2.Count == 1 && string.Equals(held2[0].Id, MagicRoadblockZombieContent.SpellChuansuo, StringComparison.OrdinalIgnoreCase)
						&& BindingOf(b11, ez2, MagicRoadblockZombieContent.SpellChuansuo) != null;

					object ez3 = MagicSelfTest.AddZombie(b11, 270, 0, 300f, 80f, 9973);
					Set(ez3, "mModZombieDefId", a3);
					ZombieSpellRollModule.OnEliteWavesPostSpawn(MakePostSpawnContext(ctxT, b11, ez3, a3, 2, (int)ZombieType.ZOMBIE_TRAFFIC_CONE));
					List<SpellDefinition> held3 = ZombieSpellRollModule.GetHeldSpells(b11, ez3);
					bool e3Ok = held3.Count == 1 && string.Equals(held3[0].Id, MagicRoadblockZombieContent.SpellChuifei, StringComparison.OrdinalIgnoreCase)
						&& BindingOf(b11, ez3, MagicRoadblockZombieContent.SpellChuifei) != null;

					var stars = ZombieSpellStarRenderer.BuildMarkers(b11);
					rb11 = vanHeld == 0 && e1Ok && e2Ok && e3Ok && stars.Count == (held1.Count + held2.Count + held3.Count);
					rb11Diag = "vanHeld=" + vanHeld + " held1=" + held1.Count + " e1=" + e1Ok + " e2=" + e2Ok + " e3=" + e3Ok + " stars=" + stars.Count;
				}
				finally { SpellBindings.ClearBoard(b11); ZombieSpellRollModule.ClearBoard(b11); }
			}
			MagicSelfTest.Check("RB11 real elite_waves PostSpawn roll->attach for roadblock elites: vanilla roadblock no spells, elite1 draws 1-2 of [fengxing,hufeng], elite2=chuansuo, elite3=chuifei, all dynamically bound with star markers (no fixed pretzel) [" + rb11Diag + "]", rb11);
		}
	}

	internal static class MagicRoadblockArchetypeTestExtensions
	{
		public static bool EnemyOriginalHelmOk(this ModZombieArchetypeDefinition d)
		{
			return d != null && d.OriginalHelmType == HelmType.HELMTYPE_TRAFFIC_CONE && d.OriginalHelmHealth == 370;
		}
	}
}
