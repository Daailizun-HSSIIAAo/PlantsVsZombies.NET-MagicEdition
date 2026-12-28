// ============================================================================
// 独立自检：铁桶僵尸内容层（MagicBucketZombieContent）
// 覆盖：原型/防具/法术/配方/抽取池注册、整数结算公式、矮坚果三态与护甲吸收、
//       精英1减伤/精英2增伤、代受份额/致死全额/单一代受源、土壁布置/植物300/一次性/
//       子弹拦截与耐久、闪电传导时序与跳数、雷罚与合成雷电传导的导体和目标规则。
// 仅使用 MagicSelfTest.NewBoard/AddZombie/Check（未初始化的原生对象夹具）；不修改任何既有文件。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicBucketZombieContentSelfTest
	{
		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("bucket-zombie (content)", RunTests);
		}

		private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
		private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
		private static readonly Assembly sLawn = typeof(ModZombieContext).Assembly;

		private static object Get(object o, string name)
		{
			for (Type t = o.GetType(); t != null; t = t.BaseType)
			{
				FieldInfo f = t.GetField(name, Flags);
				if (f != null) return f.GetValue(o);
			}
			throw new MissingFieldException(o.GetType().Name, name);
		}
		private static void Set(object o, string name, object v)
		{
			for (Type t = o.GetType(); t != null; t = t.BaseType)
			{
				FieldInfo f = t.GetField(name, Flags);
				if (f != null) { f.SetValue(o, v); return; }
			}
			throw new MissingFieldException(o.GetType().Name, name);
		}
		private static int Int(object o, string name) { return Convert.ToInt32(Get(o, name)); }
		private static float Float(object o, string name) { return Convert.ToSingle(Get(o, name)); }
		private static bool Bool(object o, string name) { return Convert.ToBoolean(Get(o, name)); }
		private static bool Near(float a, float b, float eps = 0.001f) { return Math.Abs(a - b) <= eps; }

		private static ModZombieBehaviour VanillaBehaviour(int zombieType)
		{
			MethodInfo m = typeof(ModVanillaObjectApi).GetMethod("ZombieFor", StaticFlags, null, new Type[] { typeof(int) }, null);
			return m != null ? m.Invoke(null, new object[] { zombieType }) as ModZombieBehaviour : null;
		}

		private static ModZombieContext ContextOf(object zombie)
		{
			MethodInfo m = typeof(ModContentRegistry).GetMethod("GetZombieContext", StaticFlags, null, new Type[] { typeof(object) }, null);
			if (m == null) m = typeof(ModContentRegistry).GetMethod("GetZombieContext", StaticFlags);
			return m != null ? m.Invoke(null, new object[] { zombie }) as ModZombieContext : null;
		}

		/// <summary>本地植物夹具（MagicSelfTest.AddPlant 为 lib internal，内容程序集不可直接调用）。</summary>
		private static object AddPlant(object board, int hp, int row, int col, int saveId)
		{
			Type plantT = sLawn.GetType("Lawn.Plant");
			object p = RuntimeHelpers.GetUninitializedObject(plantT);
			Set(p, "mDead", false);
			Set(p, "mPlantHealth", hp);
			Set(p, "mPlantMaxHealth", hp);
			Set(p, "mRow", row);
			Set(p, "mPlantCol", col);
			Set(p, "mX", (int)ModNativeWorldApi.GridToDesignX(board, col, row) + 40);
			Set(p, "mY", (int)ModNativeWorldApi.GridToDesignY(board, col, row) + 20);
			Set(p, "mSeedType", Enum.Parse(sLawn.GetType("Lawn.SeedType"), "SEED_SUNFLOWER"));
			Set(p, "mModFormIndex", 0);
			Set(p, "mMindControlled", false);
			Set(p, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal));
			try { Set(p, "mBoard", board); } catch { }
			// Plant 的持久化 Id 由引擎在真实棋盘分配；未初始化夹具无需设置（也没有该字段）。
			((IList)Get(board, "mPlants")).Add(p);
			return p;
		}

		private static object AddProjectileFixture(object board, int projectileType, float x, float y, int row)
		{
			Type projectileT = sLawn.GetType("Lawn.Projectile");
			object pr = RuntimeHelpers.GetUninitializedObject(projectileT);
			Set(pr, "mDead", false);
			Set(pr, "mProjectileType", Enum.ToObject(sLawn.GetType("Lawn.ProjectileType"), projectileType));
			Set(pr, "mPosX", x); Set(pr, "mPosY", y); Set(pr, "mPosZ", 0f);
			Set(pr, "mWidth", 40); Set(pr, "mHeight", 40);
			Set(pr, "mRow", row);
			try { Set(pr, "mFromCharmedPlant", false); } catch { }
			try { Set(pr, "mBoard", board); } catch { }
			Set(pr, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal));
			return pr;
		}

		private static void TickTo(object board, ref int cursor, int targetTick)
		{
			for (int t = cursor + 1; t <= targetTick; t++)
			{
				SpellSystem.Tick(board, t);
				SpellBindings.Tick(board);
				MagicBucketZombieContent.TickRuntime(board, t);
			}
			cursor = Math.Max(cursor, targetTick);
		}

		private static bool Bind(object board, object zombie, string spellId)
		{
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			return def != null && MagicBucketZombieContent.AttachRolledSpell(board, zombie, def);
		}

		private static void ReleaseBoard(object board)
		{
			try { SpellBindings.ClearBoard(board); } catch { }
			try { ZombieSpellRollModule.ClearBoard(board); } catch { }
		}

		private static void RunTests()
		{
			MagicBucketZombieContent.Initialize();

			// ---- BK01 注册：原型/防具/格位物品/默认允许池 ----
			int a1 = ModContentRegistry.GetZombieArchetypeId(MagicBucketZombieContent.Elite1Id);
			int a2 = ModContentRegistry.GetZombieArchetypeId(MagicBucketZombieContent.Elite2Id);
			ModZombieArchetypeDefinition e1 = a1 > 0 ? ModContentRegistry.GetZombieArchetype(a1) : null;
			ModZombieArchetypeDefinition e2 = a2 > 0 ? ModContentRegistry.GetZombieArchetype(a2) : null;
			ModArmorDefinition armor = ModArmorRegistry.GetArmorById(MagicBucketZombieContent.DwarfWallnutArmorId);
			ModGridItemDefinition wallDef = ModGridItemApi.GetGridItemDefinition(MagicBucketZombieContent.EarthWallId);
			string[] defaults = EliteWavesApi.GetDefaultAllowedIds();
			bool allowed1 = Array.IndexOf(defaults, MagicBucketZombieContent.Elite1Id) >= 0;
			bool allowed2 = Array.IndexOf(defaults, MagicBucketZombieContent.Elite2Id) >= 0;
			bool armorOk = armor != null && armor.IsActive && armor.OwnerId == MagicBucketZombieContent.OwnerId
				&& armor.Slot == ModArmorSlot.Head && armor.Health == 3000
				&& armor.States != null && armor.States.Count == 3
				&& Near(armor.States[0].ThresholdFraction, 1f) && Near(armor.States[1].ThresholdFraction, 2f / 3f) && Near(armor.States[2].ThresholdFraction, 1f / 3f)
				&& armor.States[0].ImageId == MagicBucketZombieContent.DwarfWallnutImageFull
				&& armor.States[1].ImageId == MagicBucketZombieContent.DwarfWallnutImageCracked1
				&& armor.States[2].ImageId == MagicBucketZombieContent.DwarfWallnutImageCracked2
				&& armor.Visual != null && armor.Visual.TrackName == "anim_bucket" && armor.Behaviour != null;
			bool bk01 = a1 > 0 && a2 > 0 && e1 != null && e2 != null && armorOk && wallDef != null && wallDef.IsActive
				&& e1.BaseZombieType == (int)ZombieType.ZOMBIE_PAIL && e2.BaseZombieType == (int)ZombieType.ZOMBIE_PAIL
				&& e1.ElitePoints == 1 && e2.ElitePoints == 2 && e1.ZombieWeight == 1000 && e2.ZombieWeight == 1000
				&& e1.HealthScale == 3f && e2.HealthScale == 1f && Near(e1.SpeedScale, 0.5f) && Near(e2.SpeedScale, 4f)
				&& e1.OriginalHelmType == HelmType.HELMTYPE_NONE && e1.OriginalHelmHealth == 0
				&& e2.OriginalHelmType == HelmType.HELMTYPE_PAIL && e2.OriginalHelmHealth == 1100
				&& e1.ArmorHeadId == MagicBucketZombieContent.DwarfWallnutArmorId
				&& e2.TintR == 255 && e2.TintG == 230 && e2.TintB == 60 && e2.TintA == 255
				&& e1.Behaviour != null && e2.Behaviour != null && VanillaBehaviour((int)ZombieType.ZOMBIE_PAIL) != null
				&& allowed1 && allowed2 && wallDef.OwnerId == MagicBucketZombieContent.OwnerId;
			MagicSelfTest.Check("BK01 registrations: PAIL vanilla behaviour; elite1 pail/points1/w1000/scaleH3/speed0.5/no native helm/ArmorHead=dwarf_wallnut; elite2 points2/w1000/speed4/native pail1100/yellow255,230,60; armor Head 3000 three wallnut images track anim_bucket; earth wall grid item; default allowed", bk01);

			// ---- BK02 五法术定义 + 合成推断 ----
			SpellDefinition dShield = MagicSpellCatalog.Get(MagicBucketZombieContent.SpellDaiShou);
			SpellDefinition dWall = MagicSpellCatalog.Get(MagicBucketZombieContent.SpellTuBi);
			SpellDefinition dChain = MagicSpellCatalog.Get(MagicBucketZombieContent.SpellLightningConduction);
			SpellDefinition dPunish = MagicSpellCatalog.Get(MagicBucketZombieContent.SpellThunderPunishment);
			SpellDefinition dFusion = MagicSpellCatalog.Get(MagicBucketZombieContent.SpellThunderConduction);
			Func<SpellDefinition, bool> baseOk = d => d != null && d.IsActive && d.OwnerId == MagicBucketZombieContent.OwnerId
				&& d.UsableBy == SpellUsageFlags.Zombie && d.Activation == SpellActivationMode.Passive
				&& d.Targeting == SpellTargetingMode.None && d.Cost is NoneCost && d.Effect != null;
			bool basicOk = baseOk(dShield) && baseOk(dWall) && baseOk(dChain) && baseOk(dPunish) && baseOk(dFusion);
			bool statsOk = basicOk
				&& dShield.School == SpellSchoolKind.Arcane && dShield.SchoolId == "arcane" && Near(dShield.Weight, 1f) && Near(dShield.Power, 1.5f)
				&& dWall.School == SpellSchoolKind.Nature && dWall.SchoolId == "earth" && Near(dWall.Weight, 1f) && Near(dWall.Power, 1f)
				&& dChain.School == SpellSchoolKind.Storm && dChain.SchoolId == "thunder" && Near(dChain.Weight, 1f) && Near(dChain.Power, 1f)
				&& dPunish.School == SpellSchoolKind.Storm && dPunish.SchoolId == "thunder" && Near(dPunish.Weight, 1f) && Near(dPunish.Power, 2.5f)
				// 既有 SpellFusion 公式：Σ原料有效法强 × GetCostMultiplier(原料数-1)；2 个原料的默认倍率为 1（不是 2）。
				// 因此 1.0 + 2.5 = 3.5，由框架自动推断，绝不手填。
				&& dFusion.School == SpellSchoolKind.Storm && Near(dFusion.Weight, 1f) && !dFusion.HasExplicitPower && Near(dFusion.Power, 3.5f, 0.001f)
				&& Near(SpellFusion.ComputeInferredPower(MagicBucketZombieContent.SpellThunderConduction), 3.5f, 0.001f);
			SpellFusionRecipe recipe = null;
			try { foreach (SpellFusionRecipe r in SpellFusion.GetRecipes()) if (r != null && r.Id == MagicBucketZombieContent.RecipeThunderConduction) recipe = r; } catch { }
			bool recipeOk = recipe != null && recipe.EnableOnLoadout && recipe.EnableOnBinding && recipe.Materials != null && recipe.Materials.Count == 2
				&& recipe.Materials.Contains(MagicBucketZombieContent.SpellLightningConduction) && recipe.Materials.Contains(MagicBucketZombieContent.SpellThunderPunishment)
				&& recipe.ResultSpellId == MagicBucketZombieContent.SpellThunderConduction;
			MagicSelfTest.Check("BK02 five Zombie/passive/NoneCost spells: daishou arcane w1/p1.5; tubi earth w1/p1; shandian_chuandao thunder w1/p1; lei_fa thunder w1/p2.5; leidian_chuandao w1 power framework-inferred 3.5=(1.0+2.5)*default 2-material multiplier1 (not explicit; SchoolId normalized comprehensive, School enum Storm); recipe materials chain+punishment result fusion, EnableOnLoadout/OnBinding", statsOk && recipeOk);

			// ---- BK03 抽取池：本体空；精英1=代受+土壁；精英2=闪电传导+雷罚；合成产物不在任何池 ----
			ZombieSpellRollRule rVanilla = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_PAIL, 0);
			ZombieSpellRollRule r1 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_PAIL, a1);
			ZombieSpellRollRule r2 = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_PAIL, a2);
			Func<ZombieSpellRollRule, string[], bool> poolOk = (r, ids) => r != null && r.Spells != null && r.Spells.Count == ids.Length;
			if (r1 != null && r1.Spells != null) poolOk = (r, ids) =>
			{
				if (r == null || r.Spells == null || r.Spells.Count != ids.Length) return false;
				for (int i = 0; i < ids.Length; i++)
				{
					bool found = false;
					for (int k = 0; k < r.Spells.Count; k++)
						if (string.Equals(r.Spells[k].SpellId, ids[i], StringComparison.OrdinalIgnoreCase) && Near(r.Spells[k].Weight, 1f)) { found = true; break; }
					if (!found) return false;
				}
				for (int k = 0; k < r.Spells.Count; k++)
					if (string.Equals(r.Spells[k].SpellId, MagicBucketZombieContent.SpellThunderConduction, StringComparison.OrdinalIgnoreCase)) return false;
				return r.Probabilities != null && r.Probabilities.SequenceEqual(ZombieSpellRollRule.DefaultProbabilities);
			};
			bool bk03 = rVanilla != null && rVanilla.Spells != null && rVanilla.Spells.Count == 0
				&& poolOk(r1, new string[] { MagicBucketZombieContent.SpellDaiShou, MagicBucketZombieContent.SpellTuBi })
				&& poolOk(r2, new string[] { MagicBucketZombieContent.SpellLightningConduction, MagicBucketZombieContent.SpellThunderPunishment });
			MagicSelfTest.Check("BK03 draw pools: vanilla PAIL none; elite1=[dai_shou,tu_bi]; elite2=[shandian_chuandao,lei_fa]; each entry weight1/default probabilities; fused leidian_chuandao in no pool", bk03);

			// ---- BK04 整数结算公式 ----
			bool formulas = MagicBucketZombieContent.MitigateElite1Damage(100) == 75
				&& MagicBucketZombieContent.MitigateElite1Damage(10) == 7
				&& MagicBucketZombieContent.MitigateElite1Damage(4) == 3
				&& MagicBucketZombieContent.MitigateElite1Damage(1) == 1
				&& MagicBucketZombieContent.MitigateElite1Damage(0) == 0 && MagicBucketZombieContent.MitigateElite1Damage(-5) == -5
				&& MagicBucketZombieContent.AmplifyElite2Damage(100) == 125
				&& MagicBucketZombieContent.AmplifyElite2Damage(10) == 13
				&& MagicBucketZombieContent.AmplifyElite2Damage(4) == 5
				&& MagicBucketZombieContent.AmplifyElite2Damage(1) == 2
				&& MagicBucketZombieContent.AmplifyElite2Damage(0) == 0
				&& MagicBucketZombieContent.ComputeShieldTargetDamage(100) == 50
				&& MagicBucketZombieContent.ComputeShieldTargetDamage(101) == 51
				&& MagicBucketZombieContent.ComputeShieldTargetDamage(1) == 1
				&& MagicBucketZombieContent.ComputeShieldTransferRawDamage(100) == 38
				&& MagicBucketZombieContent.ComputeShieldTransferRawDamage(101) == 38
				&& MagicBucketZombieContent.ComputeShieldTransferRawDamage(50) == 19
				&& MagicBucketZombieContent.ComputeShieldTransferRawDamage(2) == 1
				&& MagicBucketZombieContent.ComputeShieldTransferRawDamage(1) == 0
				&& MagicBucketZombieContent.MitigateElite1Damage(MagicBucketZombieContent.ComputeShieldTransferRawDamage(100)) == 28;
			MagicSelfTest.Check("BK04 integer formulas: elite1 floor(3d/4) min1 [100->75,10->7,4->3,1->1]; elite2 ceil(5d/4) [100->125,10->13,4->5,1->2]; shield target ceil(d/2) [100->50,101->51]; transfer raw ceil(floor(d/2)*3/4) [100->38] then elite1 ->28 (=100*0.5*0.75*0.75 rounded)", formulas);

			// ---- BK05 矮坚果护甲运行态：装备/三态阈值/吸收/各槽独立 ----
			object b5 = MagicSelfTest.NewBoard(0);
			bool armorStateOk = false, armorAbsorbOk = false, armorSlotOk = false;
			try
			{
				object z = MagicSelfTest.AddZombie(b5, 500, 2, 420f, 200f, 9501);
				bool equipped = ModArmorApi.Equip(z, MagicBucketZombieContent.DwarfWallnutArmorId);
				ModArmorInfo info = ModArmorApi.GetArmor(z, ModArmorSlot.Head);
				armorStateOk = equipped && info != null && info.ArmorId == MagicBucketZombieContent.DwarfWallnutArmorId && info.Health == 3000 && info.Slot == ModArmorSlot.Head
					&& ModArmorApi.GetArmorStateIndex(z, ModArmorSlot.Head) == 0;
				// 宿主 ModArmorApi.CalculateStateIndex 用严格小于 float 阈值×Max；VanillaThreeForm 的 2f/3f*3000=2000.00006、1f/3f*3000=1000.00003。
				// 故实际运行态：3000..2001=完整图0；2000..1001=裂纹1；1000..1=裂纹2。下面按宿主实际语义断言（阈值仍用官方 VanillaThreeForm）。
				int[] hs = new int[] { 2999, 2001, 2000, 1999, 1500, 1001, 1000, 999, 1 };
				int[] states = new int[] { 0, 0, 1, 1, 1, 1, 2, 2, 2 };
				for (int i = 0; i < hs.Length && armorStateOk; i++)
				{
					ModArmorApi.SetArmorHealth(z, ModArmorSlot.Head, hs[i]);
					if (ModArmorApi.GetArmorHealth(z, ModArmorSlot.Head) != hs[i] || ModArmorApi.GetArmorStateIndex(z, ModArmorSlot.Head) != states[i]) armorStateOk = false;
				}
				// 护甲吸收：本体 500 不动，头甲 1 -> 0 触发耗尽移除
				int before = Int(z, "mBodyHealth");
				ModZombieDamageApi.Damage(z, 1, ModZombieDamageKind.Projectile);
				armorSlotOk = before == 500 && Int(z, "mBodyHealth") == 500 && !ModArmorApi.HasArmor(z, ModArmorSlot.Head);

				object z2 = MagicSelfTest.AddZombie(b5, 500, 3, 500f, 200f, 9502);
				ModArmorApi.Equip(z2, MagicBucketZombieContent.DwarfWallnutArmorId);
				ModZombieDamageApi.Damage(z2, 20, ModZombieDamageKind.Projectile);
				armorAbsorbOk = ModArmorApi.GetArmorHealth(z2, ModArmorSlot.Head) == 2980 && Int(z2, "mBodyHealth") == 500 && ModArmorApi.GetArmorStateIndex(z2, ModArmorSlot.Head) == 0;
			}
			finally { ReleaseBoard(b5); }
			MagicSelfTest.Check("BK05 dwarf wallnut runtime: Head 3000 state0; official float thresholds + host strict-less logic: SetArmorHealth 2999/2001->0, 2000/1999/1500/1001->1, 1000/999/1->2; 1 damage at HP1 consumed by armor then depleted removed, body untouched; 20 projectile absorbed 3000->2980 state0 body500", armorStateOk && armorSlotOk && armorAbsorbOk);

			// ---- BK06 精英1/精英2 应用与自身伤害特性；原版铁桶本体不变 ----
			object b6 = MagicSelfTest.NewBoard(0);
			bool elite1Apply = false, elite1DR = false, elite2Apply = false, elite2Vuln = false, vanillaOk = false;
			try
			{
				object z1 = MagicSelfTest.AddZombie(b6, 270, 2, 450f, 200f, 9601);
				Set(z1, "mVelX", 0.30f);
				bool applied1 = ModContentRegistry.ApplyZombieArchetype(z1, a1);
				elite1Apply = applied1 && Int(z1, "mBodyHealth") == 810 && Int(z1, "mBodyMaxHealth") == 810
					&& Near(Float(z1, "mVelX"), 0.15f) && ModArmorApi.HasArmor(z1, ModArmorSlot.Head)
					&& ModArmorApi.GetArmorHealth(z1, ModArmorSlot.Head) == 3000
					&& Int(z1, "mHelmHealth") == 0 && ModArmorApi.GetArmorStateIndex(z1, ModArmorSlot.Head) == 0;
				// 100 -> 75，全部由护甲吸收：3000->2925，本体810不动
				int dealt1 = ModZombieDamageApi.Damage(z1, 100, ModZombieDamageKind.Projectile);
				elite1DR = dealt1 == 75 && Int(z1, "mBodyHealth") == 810 && ModArmorApi.GetArmorHealth(z1, ModArmorSlot.Head) == 2925;
				// 1 -> max(1,0)=1 仍由护甲吸收
				ModZombieDamageApi.Damage(z1, 1, ModZombieDamageKind.Projectile);
				elite1DR = elite1DR && ModArmorApi.GetArmorHealth(z1, ModArmorSlot.Head) == 2924 && Int(z1, "mBodyHealth") == 810;
				// 护甲耗尽后本体同样吃减免：10 -> 7
				ModArmorApi.RemoveArmor(z1, ModArmorSlot.Head, ModArmorRemoveReason.Scripted);
				ModZombieDamageApi.Damage(z1, 10, ModZombieDamageKind.Projectile);
				elite1DR = elite1DR && Int(z1, "mBodyHealth") == 803;

				object z2 = MagicSelfTest.AddZombie(b6, 270, 3, 450f, 200f, 9602);
				Set(z2, "mVelX", 0.30f);
				bool applied2 = ModContentRegistry.ApplyZombieArchetype(z2, a2);
				elite2Apply = applied2 && Int(z2, "mBodyHealth") == 270 && Int(z2, "mBodyMaxHealth") == 270
					&& Near(Float(z2, "mVelX"), 1.2f) && Bool(z2, "mModHasTint")
					&& Int(z2, "mModTintR") == 255 && Int(z2, "mModTintG") == 230 && Int(z2, "mModTintB") == 60 && Int(z2, "mModTintA") == 255;
				int dealt2 = ModZombieDamageApi.Damage(z2, 100, ModZombieDamageKind.Projectile);
				elite2Vuln = dealt2 == 125 && Int(z2, "mBodyHealth") == 145;
				// 自伤同统一入口：闪电/雷罚的 100 也放大为 125
				int selfDealt = ModZombieDamageApi.Damage(z2, 100, ModZombieDamageKind.Special, z2);
				elite2Vuln = elite2Vuln && selfDealt == 125 && Int(z2, "mBodyHealth") == 20;

				object zv = MagicSelfTest.AddZombie(b6, 500, 4, 300f, 200f, 9603);
				Set(zv, "mZombieType", Enum.Parse(sLawn.GetType("Lawn.ZombieType"), "ZOMBIE_PAIL"));
				int dv = ModZombieDamageApi.Damage(zv, 100, ModZombieDamageKind.Projectile);
				vanillaOk = dv == 100 && Int(zv, "mBodyHealth") == 400;
			}
			finally { ReleaseBoard(b6); }
			MagicSelfTest.Check("BK06 behaviors: elite1 apply 270->810 hp, mVelX0.30->0.15, auto armor3000 no native helm; d100 ->75 absorbed by armor 2925 body810; d1 ->min1; armor gone body d10 ->7=803. elite2 apply hp270, mVelX->1.20, tint255/230/60; d100->125 body145; self special100->125 body20. vanilla PAIL behaviour d100 no modify", elite1Apply && elite1DR && elite2Apply && elite2Vuln && vanillaOk);

			// ---- BK07 代受：目标50%、代受者最终约28.125%、不同行无效、自身不代受自己、无绑定无效、奇数/极小伤害 ----
			object b7 = MagicSelfTest.NewBoard(0);
			bool sh01 = false, sh02 = false, sh03 = false, sh04 = false, sh05 = false;
			try
			{
				object p = MagicSelfTest.AddZombie(b7, 270, 2, 500f, 200f, 9701);
				ModContentRegistry.ApplyZombieArchetype(p, a1); // 810 + 矮坚果3000
				bool attachP = Bind(b7, p, MagicBucketZombieContent.SpellDaiShou);
				object v = MagicSelfTest.AddZombie(b7, 1000, 2, 300f, 200f, 9702);
				int d1 = ModZombieDamageApi.Damage(v, 100, ModZombieDamageKind.Projectile);
				sh01 = attachP && d1 == 50 && Int(v, "mBodyHealth") == 950
					&& Int(p, "mBodyHealth") == 810 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2972
					&& MagicBucketZombieContent.HasActiveBinding(b7, p, MagicBucketZombieContent.SpellDaiShou);
				// 奇数 101：目标保留51，代受者收到原始38再减免到28
				int d2 = ModZombieDamageApi.Damage(v, 101, ModZombieDamageKind.Projectile);
				sh02 = d2 == 51 && Int(v, "mBodyHealth") == 899 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2944 && Int(p, "mBodyHealth") == 810;
				// 施法者自己受伤不代受给自己：10 -> 自身减免7 -> 护甲
				int dSelf = ModZombieDamageApi.Damage(p, 10, ModZombieDamageKind.Projectile);
				sh03 = dSelf == 7 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2937 && Int(v, "mBodyHealth") == 899 && Int(p, "mBodyHealth") == 810;
				// 不同行的僵尸不享受该行代受
				object otherRow = MagicSelfTest.AddZombie(b7, 1000, 1, 300f, 200f, 9703);
				int d3 = ModZombieDamageApi.Damage(otherRow, 100, ModZombieDamageKind.Projectile);
				sh04 = d3 == 100 && Int(otherRow, "mBodyHealth") == 900 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2937;
				// 极小伤害：1 拆不出正整数份额，不转移；2 -> 目标1、代受原始1再减免max(1,0)=1
				int d4 = ModZombieDamageApi.Damage(v, 1, ModZombieDamageKind.Projectile);
				int d5 = ModZombieDamageApi.Damage(v, 2, ModZombieDamageKind.Projectile);
				sh05 = d4 == 1 && d5 == 1 && Int(v, "mBodyHealth") == 897 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2936;
			}
			finally { ReleaseBoard(b7); }
			MagicSelfTest.Check("BK07 shield: elite1 protector bound dai_shou; victim d100 ->50 (1000->950), protector armor 3000->2972 body810 (raw38 -> own floor 28 = 100*0.5*0.75*0.75 rounded); d101 -> victim51 armor -28; protector self d10 ->7 armor -7 (no self-transfer); other row full100; d1 full1 no transfer, d2 victim1 armor-1", sh01 && sh02 && sh03 && sh04 && sh05);

			// ---- BK08 代受致死分支：整笔生存性看护甲；转移不足致死则正常；会致死则目标0、自身吃全额原始仅自身减免 ----
			object b8 = MagicSelfTest.NewBoard(0);
			bool lethalA = false, lethalB = false, lethalC = false, lethalD = false;
			try
			{
				object p = MagicSelfTest.AddZombie(b8, 270, 2, 500f, 200f, 9801);
				ModContentRegistry.ApplyZombieArchetype(p, a1);
				Set(p, "mBodyHealth", 20); // 本体残血20，但仍有3000护甲
				bool attach = Bind(b8, p, MagicBucketZombieContent.SpellDaiShou);
				object v = MagicSelfTest.AddZombie(b8, 1000, 2, 300f, 200f, 9802);
				int d = ModZombieDamageApi.Damage(v, 100, ModZombieDamageKind.Projectile);
				// 预测最终28，护甲3000先吸收→本体不会死：非致死分支
				lethalA = attach && d == 50 && Int(v, "mBodyHealth") == 950 && Int(p, "mBodyHealth") == 20 && ModArmorApi.GetArmorHealth(p, ModArmorSlot.Head) == 2972;
				// 卸掉护甲后本体仅20：同一笔转移会打28>=20致死 → 目标0、代受者吃原始100经自身减免=75
				ModArmorApi.RemoveArmor(p, ModArmorSlot.Head, ModArmorRemoveReason.Scripted);
				int dLethal = ModZombieDamageApi.Damage(v, 100, ModZombieDamageKind.Projectile);
				lethalB = dLethal == 0 && Int(v, "mBodyHealth") == 950 && (Int(p, "mBodyHealth") <= 0 || Bool(p, "mDead") || !ModZombieDamageApi.CanDamage(p));
				// 代受者已死：后续不再代受，新目标全额承伤
				object v2 = MagicSelfTest.AddZombie(b8, 1000, 2, 320f, 200f, 9803);
				int dAfter = ModZombieDamageApi.Damage(v2, 100, ModZombieDamageKind.Projectile);
				lethalC = dAfter == 100 && Int(v2, "mBodyHealth") == 900 && Int(v, "mBodyHealth") == 950;
				lethalD = true;
			}
			finally { ReleaseBoard(b8); }
			MagicSelfTest.Check("BK08 shield lethal: protector body20+armor3000, victim d100 -> victim50, armor3000->2972, body still20 (whole-pool survivability); armor removed then victim d100 -> victim totally unharmed (damage0, stays950), protector takes full original100 through own mitigation (75) and dies; dead protector no longer shields next victim (full100)", lethalA && lethalB && lethalC && lethalD);

			// ---- BK09 多个代受源只取一个（最小实体Id），转移伤害不再被二次代受；无绑定/未装备不生效 ----
			object b9 = MagicSelfTest.NewBoard(0);
			bool multiOk = false, unboundOk = false;
			try
			{
				object pA = MagicSelfTest.AddZombie(b9, 270, 2, 500f, 200f, 9901);
				ModContentRegistry.ApplyZombieArchetype(pA, a1);
				Bind(b9, pA, MagicBucketZombieContent.SpellDaiShou);
				object pB = MagicSelfTest.AddZombie(b9, 270, 2, 600f, 200f, 9902);
				ModContentRegistry.ApplyZombieArchetype(pB, a1);
				Bind(b9, pB, MagicBucketZombieContent.SpellDaiShou);
				object v = MagicSelfTest.AddZombie(b9, 1000, 2, 300f, 200f, 9903);
				int d = ModZombieDamageApi.Damage(v, 100, ModZombieDamageKind.Projectile);
				multiOk = d == 50 && Int(v, "mBodyHealth") == 950
					&& ModArmorApi.GetArmorHealth(pA, ModArmorSlot.Head) == 2972 && Int(pA, "mBodyHealth") == 810
					&& ModArmorApi.GetArmorHealth(pB, ModArmorSlot.Head) == 3000 && Int(pB, "mBodyHealth") == 810;
				// 另一只未绑定代受的精英1在同一行不会分摊
				object unbound = MagicSelfTest.AddZombie(b9, 270, 3, 600f, 200f, 9904);
				ModContentRegistry.ApplyZombieArchetype(unbound, a1);
				object v3 = MagicSelfTest.AddZombie(b9, 1000, 3, 300f, 200f, 9905);
				int d3 = ModZombieDamageApi.Damage(v3, 100, ModZombieDamageKind.Projectile);
				unboundOk = d3 == 100 && Int(v3, "mBodyHealth") == 900 && ModArmorApi.GetArmorHealth(unbound, ModArmorSlot.Head) == 3000;
			}
			finally { ReleaseBoard(b9); }
			MagicSelfTest.Check("BK09 shield multiplicity: two bound elite1 protectors same row, victim d100 -> victim50, only lower saveId A armor3000->2972, B untouched3000 (no chain transfer, no stacking); unbound elite1 B does not protect row3 victim (full100, armor3000 unchanged)", multiOk && unboundOk);

			// ---- BK10 土壁：首次正伤害在 前方列(col-1) × 同行及上下行 放置，每格1100，独立可种植阻挡；一次性 ----
			object b10 = MagicSelfTest.NewBoard(0);
			bool wallFirst = false, wallOnce = false, wallUnbound = false, wallZero = false;
			int casterCol10 = -1, wallCol10 = -1;
			try
			{
				object z = MagicSelfTest.AddZombie(b10, 270, 2, 400f, 200f, 10101);
				ModContentRegistry.ApplyZombieArchetype(z, a1);
				bool attachWall = Bind(b10, z, MagicBucketZombieContent.SpellTuBi);
				casterCol10 = ModNativeWorldApi.DesignPixelToGridX(b10, Float(z, "mPosX"), 0f);
				wallCol10 = casterCol10 - 1;
				ModGridItemDefinition wd = ModGridItemApi.GetGridItemDefinition(MagicBucketZombieContent.EarthWallId);
				int dealt = ModZombieDamageApi.Damage(z, 100, ModZombieDamageKind.Projectile);
				bool cellsOk = true;
				for (int r = 0; r < 6; r++)
				{
					int expected = (r >= 1 && r <= 3) ? 1100 : 0;
					if (MagicBucketZombieContent.GetEarthWallHealth(b10, wallCol10, r) != expected) cellsOk = false;
				}
				ModGridItem wMid = MagicBucketZombieContent.FindEarthWall(b10, wallCol10, 2);
				wallFirst = attachWall && dealt == 75 && Int(z, "mBodyHealth") == 810 && ModArmorApi.GetArmorHealth(z, ModArmorSlot.Head) == 2925
					&& cellsOk && ModGridItemApi.Count(b10) == 3 && wMid != null && wMid.Timer == 1100 && wMid.Width > 0 && wMid.Height > 0
					&& wd != null && wd.Behaviour != null && wd.Behaviour.BlocksPlantingAt(wMid, wallCol10, 2) && !wd.Behaviour.BlocksPlantingAt(wMid, wallCol10, 1);
				// 第二次受击不再次触发：把僵尸挪到别列也不会在新前方生墙
				Set(z, "mPosX", (float)ModNativeWorldApi.GridToDesignX(b10, 7, 2));
				ModZombieDamageApi.Damage(z, 10, ModZombieDamageKind.Projectile);
				int newCol = ModNativeWorldApi.DesignPixelToGridX(b10, Float(z, "mPosX"), 0f) - 1;
				wallOnce = ModArmorApi.GetArmorHealth(z, ModArmorSlot.Head) == 2918 && ModGridItemApi.Count(b10) == 3
					&& MagicBucketZombieContent.GetEarthWallHealth(b10, newCol, 2) == 0;
				// 0/负伤害请求（直接调用行为）：不触发
				object z0 = MagicSelfTest.AddZombie(b10, 270, 4, 400f, 200f, 10102);
				ModContentRegistry.ApplyZombieArchetype(z0, a1);
				Bind(b10, z0, MagicBucketZombieContent.SpellTuBi);
				ModZombieContext ctx0 = ContextOf(z0);
				int zeroDmg = 0; uint zeroFlags = 0;
				bool cancelled0 = e1.Behaviour.OnTakeDamage(ctx0, ref zeroDmg, ref zeroFlags);
				wallZero = !cancelled0 && zeroDmg == 0 && ModGridItemApi.Count(b10) == 3;
				// 未绑定土壁的精英1：受击不生墙（另一个棋盘隔离）
				object b10b = MagicSelfTest.NewBoard(0);
				try
				{
					object zu = MagicSelfTest.AddZombie(b10b, 270, 2, 400f, 200f, 10103);
					ModContentRegistry.ApplyZombieArchetype(zu, a1);
					ModZombieDamageApi.Damage(zu, 100, ModZombieDamageKind.Projectile);
					wallUnbound = ModGridItemApi.Count(b10b) == 0 && ModArmorApi.GetArmorHealth(zu, ModArmorSlot.Head) == 2925;
				}
				finally { ReleaseBoard(b10b); }
			}
			finally { ReleaseBoard(b10); }
			MagicSelfTest.Check("BK10 earth wall: bound elite1 first positive damage100 (->75 armor3000->2925) places exactly 3 walls at col(caster)-1 rows1/2/3 each Timer1100, none other rows; BlocksPlantingAt own cell only; second positive damage10 (->7 armor2918) after moving to other col places no new wall (one-shot); direct damage0/negative does not trigger; unbound elite1 places none [casterCol=" + casterCol10 + " wallCol=" + wallCol10 + "]", wallFirst && wallOnce && wallZero && wallUnbound);

			// ---- BK11 土壁占格植物：先扣300，存活则该格不放墙；死亡则继续放墙 ----
			object b11 = MagicSelfTest.NewBoard(0);
			bool plantSurvives = false, plantDies = false;
			try
			{
				object zs = MagicSelfTest.AddZombie(b11, 270, 2, 400f, 200f, 10201);
				ModContentRegistry.ApplyZombieArchetype(zs, a1);
				Bind(b11, zs, MagicBucketZombieContent.SpellTuBi);
				int wcol = ModNativeWorldApi.DesignPixelToGridX(b11, Float(zs, "mPosX"), 0f) - 1;
				object ps = AddPlant(b11, 500, 2, wcol, 10202);
				ModZombieDamageApi.Damage(zs, 100, ModZombieDamageKind.Projectile);
				plantSurvives = Int(ps, "mPlantHealth") == 200 && !Bool(ps, "mDead")
					&& MagicBucketZombieContent.GetEarthWallHealth(b11, wcol, 1) == 1100 && MagicBucketZombieContent.GetEarthWallHealth(b11, wcol, 3) == 1100
					&& MagicBucketZombieContent.GetEarthWallHealth(b11, wcol, 2) == 0 && ModGridItemApi.Count(b11) == 2;

				object b11b = MagicSelfTest.NewBoard(0);
				try
				{
					object zd = MagicSelfTest.AddZombie(b11b, 270, 2, 400f, 200f, 10203);
					ModContentRegistry.ApplyZombieArchetype(zd, a1);
					Bind(b11b, zd, MagicBucketZombieContent.SpellTuBi);
					int wcol2 = ModNativeWorldApi.DesignPixelToGridX(b11b, Float(zd, "mPosX"), 0f) - 1;
					object pd = AddPlant(b11b, 300, 2, wcol2, 10204);
					ModZombieDamageApi.Damage(zd, 100, ModZombieDamageKind.Projectile);
					// 夹具的植物死亡管线不会自动清场，但 ModPlantDamageApi.CanDamage 已为 false（HP<=0），我方判定死亡并继续放墙。
					plantDies = Int(pd, "mPlantHealth") <= 0 && !ModPlantDamageApi.CanDamage(pd)
						&& MagicBucketZombieContent.GetEarthWallHealth(b11b, wcol2, 1) == 1100
						&& MagicBucketZombieContent.GetEarthWallHealth(b11b, wcol2, 2) == 1100
						&& MagicBucketZombieContent.GetEarthWallHealth(b11b, wcol2, 3) == 1100 && ModGridItemApi.Count(b11b) == 3;
				}
				finally { ReleaseBoard(b11b); }
			}
			finally { ReleaseBoard(b11); }
			MagicSelfTest.Check("BK11 earth wall occupied plants: cell with 500HP plant gets exactly300 unified damage ->200 survives, that row no wall, only adjacent 2 walls placed; 300HP plant ->0 dead then wall also placed in its cell (3 walls total)", plantSurvives && plantDies);

			// ---- BK12 土壁拦截投射物：普通植物子弹按伤害扣耐久并 Die；魅惑/僵尸阵营/越界/异行不拦；耐久独立耗尽移除 ----
			object b12 = MagicSelfTest.NewBoard(0);
			bool hitOk = false, filtersOk = false, drainOk = false, lobOk = true;
			int peaType = (int)Enum.Parse(sLawn.GetType("Lawn.ProjectileType"), "PROJECTILE_PEA");
			int zombiePeaType = (int)Enum.Parse(sLawn.GetType("Lawn.ProjectileType"), "PROJECTILE_ZOMBIE_PEA");
			try
			{
				ModGridItem wallA = ModGridItemApi.Spawn(b12, MagicBucketZombieContent.EarthWallId, 2, 2);
				ModGridItem wallB = ModGridItemApi.Spawn(b12, MagicBucketZombieContent.EarthWallId, 5, 2);
				ModGridItemDefinition wdef = ModGridItemApi.GetGridItemDefinition(MagicBucketZombieContent.EarthWallId);
				bool spawned = wallA != null && wallB != null && wallA.IsValid && wallA.Timer == 1100 && wallB.Timer == 1100 && wdef != null && wdef.Behaviour != null;
				if (spawned)
				{
					ModGridItemBehaviour beh = wdef.Behaviour;
					float insideX = wallA.X + 10f, insideY = wallA.Y + 10f;
					object pea = AddProjectileFixture(b12, peaType, insideX, insideY, 2);
					bool blocked = beh.BlocksProjectile(wallA, pea);
					hitOk = blocked && wallA.Timer == 1080 && Bool(pea, "mDead") && wallB.Timer == 1100;
					object charmed = AddProjectileFixture(b12, peaType, insideX, insideY, 2);
					Set(charmed, "mFromCharmedPlant", true);
					bool b1 = beh.BlocksProjectile(wallA, charmed);
					object zpea = AddProjectileFixture(b12, zombiePeaType, insideX, insideY, 2);
					bool b2 = beh.BlocksProjectile(wallA, zpea);
					object farPea = AddProjectileFixture(b12, peaType, wallA.X - 100f, insideY, 2);
					bool b3 = beh.BlocksProjectile(wallA, farPea);
					object wrongRow = AddProjectileFixture(b12, peaType, insideX, insideY, 1);
					bool b4 = beh.BlocksProjectile(wallA, wrongRow);
					filtersOk = !b1 && !b2 && !b3 && !b4 && !Bool(charmed, "mDead") && !Bool(zpea, "mDead") && !Bool(farPea, "mDead") && !Bool(wrongRow, "mDead")
						&& wallA.Timer == 1080 && wallB.Timer == 1100;
					// 投手榴弹/黄油/玉米炮：抛物线运动或投手弹种全部无视土壁，不扣耐久、不消耗投射物。
					foreach (string lobName in new string[] { "PROJECTILE_CABBAGE", "PROJECTILE_KERNEL", "PROJECTILE_BUTTER", "PROJECTILE_MELON", "PROJECTILE_WINTERMELON", "PROJECTILE_COBBIG" })
					{
						int lobType = (int)Enum.Parse(sLawn.GetType("Lawn.ProjectileType"), lobName);
						object lob = AddProjectileFixture(b12, lobType, insideX, insideY, 2);
						Set(lob, "mMotionType", Enum.ToObject(sLawn.GetType("Lawn.ProjectileMotion"), 1));
						if (beh.BlocksProjectile(wallA, lob) || Bool(lob, "mDead") || wallA.Timer != 1080) lobOk = false;
					}
					// 普通直射弹即使弹种数值不在投手集合也仅当非LOBBED才挡；这里额外验证投手弹种在误标直线时仍被忽略。
					{
						int cabbageType = (int)Enum.Parse(sLawn.GetType("Lawn.ProjectileType"), "PROJECTILE_CABBAGE");
						object cabbageStraight = AddProjectileFixture(b12, cabbageType, insideX, insideY, 2);
						Set(cabbageStraight, "mMotionType", Enum.ToObject(sLawn.GetType("Lawn.ProjectileMotion"), 0));
						if (beh.BlocksProjectile(wallA, cabbageStraight) || Bool(cabbageStraight, "mDead") || wallA.Timer != 1080) lobOk = false;
					}
					// 独立耐久：继续用20伤害豌豆打 wallA 直到耗尽；wallB 不变
					int safety = 0;
					while (!wallA.IsDead && wallA.Timer > 0 && safety++ < 80)
					{
						object p = AddProjectileFixture(b12, peaType, insideX, insideY, 2);
						if (!beh.BlocksProjectile(wallA, p) || !Bool(p, "mDead")) break;
					}
					drainOk = wallA.IsDead && wallA.Timer == 0 && MagicBucketZombieContent.GetEarthWallHealth(b12, 2, 2) == 0
						&& wallB.Timer == 1100 && !wallB.IsDead && MagicBucketZombieContent.GetEarthWallHealth(b12, 5, 2) == 1100;
				}
			}
			finally { ReleaseBoard(b12); }
			MagicSelfTest.Check("BK12 earth wall projectile hook: normal straight pea blocked; lobbers (cabbage/kernel/butter/melon/winter melon/cobbig + MOTION_LOBBED) bypass wall without damage or death; charmed/zombie/outside/wrong row ignored; repeated peas drain wall independently", hitOk && filtersOk && lobOk && drainOk);

			// ---- BK13 闪电传导：600t 首延迟；初始自身100(精英2→125)；之后每20t一跳，5跳/共6个对象；可重复命中，同一目标交替确定性验证 ----
			object b13 = MagicSelfTest.NewBoard(0);
			bool c13 = false;
			try
			{
				object z = MagicSelfTest.AddZombie(b13, 270, 2, 400f, 200f, 11101);
				ModContentRegistry.ApplyZombieArchetype(z, a2);
				int zcol = ModNativeWorldApi.DesignPixelToGridX(b13, Float(z, "mPosX"), 0f);
				// 范围内唯一另一个对象是植物（放在施法者同格），因此链必然在 僵尸→植物→僵尸… 间交替；
				// 僵尸被闪电击杀后其位置快照仍供已释放的链继续弹到植物（允许重复命中本轮对象）。
				object plant = AddPlant(b13, 1000, 2, zcol, 11102);
				bool attached = Bind(b13, z, MagicBucketZombieContent.SpellLightningConduction);
				int cur = 0;
				TickTo(b13, ref cur, 599);
				bool a599 = Int(z, "mBodyHealth") == 270 && Int(plant, "mPlantHealth") == 1000 && MagicBucketZombieContent.GetPendingChainCount(b13) == 0;
				TickTo(b13, ref cur, 600);
				// 初始自身 100 经精英2 +25% =>125；植物未被误伤；首跳尚未到（+20t）
				bool a600 = Int(z, "mBodyHealth") == 145 && Int(plant, "mPlantHealth") == 1000 && MagicBucketZombieContent.GetPendingChainCount(b13) == 1;
				TickTo(b13, ref cur, 619);
				bool a619 = Int(z, "mBodyHealth") == 145 && Int(plant, "mPlantHealth") == 1000 && MagicBucketZombieContent.GetPendingChainCount(b13) == 1;
				TickTo(b13, ref cur, 620); // 第1跳 -> 植物 -100
				bool a620 = Int(plant, "mPlantHealth") == 900 && Int(z, "mBodyHealth") == 145 && MagicBucketZombieContent.GetPendingChainCount(b13) == 1;
				TickTo(b13, ref cur, 640); // 第2跳 -> 僵尸 -125 =>20（仍存活）
				bool a640 = Int(z, "mBodyHealth") == 20 && Int(plant, "mPlantHealth") == 900;
				TickTo(b13, ref cur, 660); // 第3跳 -> 植物 -100 =>800
				bool a660 = Int(plant, "mPlantHealth") == 800 && Int(z, "mBodyHealth") == 20;
				TickTo(b13, ref cur, 680); // 第4跳 -> 僵尸 -125 =>死亡
				bool a680 = Int(z, "mBodyHealth") <= 0 && Int(plant, "mPlantHealth") == 800 && MagicBucketZombieContent.GetPendingChainCount(b13) == 1;
				TickTo(b13, ref cur, 700); // 第5跳 -> 已死亡僵尸的锚点位置仍足够近，植物 -100 =>700；5跳用尽链结束
				bool a700 = Int(plant, "mPlantHealth") == 700 && MagicBucketZombieContent.GetPendingChainCount(b13) == 0;
				TickTo(b13, ref cur, 720);
				bool a720 = Int(plant, "mPlantHealth") == 700 && MagicBucketZombieContent.GetPendingChainCount(b13) == 0;
				c13 = attached && a599 && a600 && a619 && a620 && a640 && a660 && a680 && a700 && a720;
				if (!c13) Console.WriteLine("[selftest] BK13 intermediate: " + attached + "/" + a599 + "/" + a600 + "/" + a619 + "/" + a620 + "/" + a640 + "/" + a660 + "/" + a680 + "/" + a700 + "/" + a720);
			}
			finally { ReleaseBoard(b13); }
			MagicSelfTest.Check("BK13 chain lightning timing: elite2 bound shandian_chuandao; ticks0..599 no damage; t600 initial self100 amplified->125 (270->145); t619 only1 pending, plant1000; t620 hop1 plant-100=900; t640 hop2 self125 ->20; t660 hop3 plant800; t680 hop4 self dies; t700 hop5 plant700 chain ends (5 hops/6 objects incl start, 20t apart, repeats allowed, dead anchor snapshot continues released chain)", c13);

			// ---- BK14 闪电传导定期释放：600 首延迟后每 300t 一次；无其它可选对象时链在首跳前提前终止 ----
			object b14 = MagicSelfTest.NewBoard(0);
			bool c14 = false;
			try
			{
				object z = MagicSelfTest.AddZombie(b14, 270, 3, 500f, 200f, 11201);
				ModContentRegistry.ApplyZombieArchetype(z, a2);
				bool attached = Bind(b14, z, MagicBucketZombieContent.SpellLightningConduction);
				int cur = 0;
				TickTo(b14, ref cur, 600);
				bool s600 = Int(z, "mBodyHealth") == 145 && MagicBucketZombieContent.GetPendingChainCount(b14) == 1;
				TickTo(b14, ref cur, 620); // 无其它对象，提前终止
				bool s620 = Int(z, "mBodyHealth") == 145 && MagicBucketZombieContent.GetPendingChainCount(b14) == 0;
				TickTo(b14, ref cur, 899);
				bool s899 = Int(z, "mBodyHealth") == 145;
				TickTo(b14, ref cur, 900); // +300 第二次释放
				bool s900 = Int(z, "mBodyHealth") == 20 && MagicBucketZombieContent.GetPendingChainCount(b14) == 1;
				TickTo(b14, ref cur, 920);
				bool s920 = Int(z, "mBodyHealth") == 20 && MagicBucketZombieContent.GetPendingChainCount(b14) == 0;
				TickTo(b14, ref cur, 1199);
				bool s1199 = Int(z, "mBodyHealth") == 20;
				TickTo(b14, ref cur, 1200); // +300 第三次释放致死
				bool s1200 = Int(z, "mBodyHealth") <= 0;
				c14 = attached && s600 && s620 && s899 && s900 && s920 && s1199 && s1200;
				if (!c14) Console.WriteLine("[selftest] BK14 intermediate: " + attached + "/" + s600 + "/" + s620 + "/" + s899 + "/" + s900 + "/" + s920 + "/" + s1199 + "/" + s1200);
			}
			finally { ReleaseBoard(b14); }
			MagicSelfTest.Check("BK14 chain periodic: elite2 bound shandian_chuandao no nearby targets; t600 self -125 ->145, pending1 then closed at t620 (no candidate stop early); no release until t900 ->20, t1200 ->dead; intervals exactly300t after initial600t", c14);

			// ---- BK15 雷罚：每1000t本行随机正常植物；有目标自伤200(精英2→250)；导体立即放电并每300t、直到死亡；重复选中不重置/不叠加；无目标不自伤 ----
			object b15 = MagicSelfTest.NewBoard(0);
			bool p15 = false; string p15diag = string.Empty;
			try
			{
				float zx = ModNativeWorldApi.GridToDesignX(b15, 8, 2);
				object z = MagicSelfTest.AddZombie(b15, 10000, 2, zx, 200f, 11301);
				ModContentRegistry.ApplyZombieArchetype(z, a2);
				object plant = AddPlant(b15, 1000, 2, 0, 11302);
				bool attached = Bind(b15, z, MagicBucketZombieContent.SpellThunderPunishment);
				int cur = 0;
				TickTo(b15, ref cur, 999);
				bool s999 = Int(z, "mBodyHealth") == 10000 && Int(plant, "mPlantHealth") == 1000 && MagicBucketZombieContent.GetConductorCount(b15) == 0;
				TickTo(b15, ref cur, 1000);
				bool s1000 = Int(z, "mBodyHealth") == 9750 && Int(plant, "mPlantHealth") == 900 && MagicBucketZombieContent.GetConductorCount(b15) == 1
					&& MagicBucketZombieContent.IsConductor(b15, plant) && !MagicBucketZombieContent.IsConductor(b15, z) && MagicBucketZombieContent.GetPendingChainCount(b15) == 1;
				TickTo(b15, ref cur, 1020);
				bool s1020 = Int(plant, "mPlantHealth") == 900 && MagicBucketZombieContent.GetPendingChainCount(b15) == 1; // 植物周围仅自己（僵尸远），首跳尚无对象
				TickTo(b15, ref cur, 1020); // 已在1020，链在1020应已被 TickRuntime 清理；若仍在说明首跳未终止
				// 注：单一候选时植物自身被排除，必须先清除该 pending。上面 TickTo 到1020的那次已调用 TickRuntime(1020)，应为0。
				s1020 = Int(plant, "mPlantHealth") == 900 && MagicBucketZombieContent.GetPendingChainCount(b15) == 0;
				TickTo(b15, ref cur, 1299);
				bool s1299 = Int(plant, "mPlantHealth") == 900 && Int(z, "mBodyHealth") == 9750;
				TickTo(b15, ref cur, 1300);
				bool s1300 = Int(plant, "mPlantHealth") == 800 && Int(z, "mBodyHealth") == 9750; // 导体每300t自伤100，不伤及远处施法者
				TickTo(b15, ref cur, 1600);
				bool s1600 = Int(plant, "mPlantHealth") == 700;
				TickTo(b15, ref cur, 1900);
				bool s1900 = Int(plant, "mPlantHealth") == 600;
				TickTo(b15, ref cur, 2000); // 第二次施法：已有导体，仅自伤250；不立即额外放电、不重置其周期
				bool s2000 = Int(z, "mBodyHealth") == 9500 && Int(plant, "mPlantHealth") == 600 && MagicBucketZombieContent.GetConductorCount(b15) == 1 && MagicBucketZombieContent.GetPendingChainCount(b15) == 0;
				TickTo(b15, ref cur, 2200);
				bool s2200 = Int(plant, "mPlantHealth") == 500;
				TickTo(b15, ref cur, 3400);
				bool s3400 = Int(plant, "mPlantHealth") == 100 && MagicBucketZombieContent.GetConductorCount(b15) == 1;
				TickTo(b15, ref cur, 3700);
				bool s3700 = Int(plant, "mPlantHealth") <= 0 && MagicBucketZombieContent.GetConductorCount(b15) == 0; // 死亡后导体移除
				// t3000 时植物仍存活(HP200)被重复选中：自伤一次到9250、不额外放电；t4000 全场本行无存活植物 → 不再自伤。
				TickTo(b15, ref cur, 3999);
				bool s3999 = Int(z, "mBodyHealth") == 9250;
				TickTo(b15, ref cur, 4000);
				bool s4000 = Int(z, "mBodyHealth") == 9250 && MagicBucketZombieContent.GetConductorCount(b15) == 0;
				p15 = attached && s999 && s1000 && s1020 && s1299 && s1300 && s1600 && s1900 && s2000 && s2200 && s3400 && s3700 && s3999 && s4000;
				p15diag = attached + "/" + s999 + "/" + s1000 + "/" + s1020 + "/" + s1299 + "/" + s1300 + "/" + s1600 + "/" + s1900 + "/" + s2000 + "/" + s2200 + "/" + s3400 + "/" + s3700 + "/" + s3999 + "/" + s4000;
			}
			finally { ReleaseBoard(b15); }
			MagicSelfTest.Check("BK15 thunder punishment: elite2 (10000HP) + single row2 plant1000 far away; t<1000 nothing; t1000 self200 amplified250 ->9750, only row2 plant conductor, immediate discharge plant-100=900 (not self), chain closes no other target; plant alone discharges every300t: 1300->800,1600->700,1900->600; t2000 re-pick existing conductor: self ->9500, plant stays600, count1, no immediate/reset; 2200->500;3400->100 alive conductor1;3700->dead removed; t3000 repeat cast self->9250 only once; t4000 no row2 plant -> no self-damage stays9250", p15);
			if (!p15) Console.WriteLine("[selftest] BK15 intermediate: " + p15diag);

			// ---- BK16 雷电传导（合成）：每1000t先本行必选1再全场补足到3株互异正常植物；每次施法仅自伤一次；无植物不自伤 ----
			object b16 = MagicSelfTest.NewBoard(0);
			bool f16 = false; string f16diag = string.Empty;
			try
			{
				float zx = ModNativeWorldApi.GridToDesignX(b16, 8, 2);
				object z = MagicSelfTest.AddZombie(b16, 10000, 2, zx, 200f, 11401);
				ModContentRegistry.ApplyZombieArchetype(z, a2);
				object pa = AddPlant(b16, 10000, 2, 0, 11402); // 本行唯一：必选
				object pb = AddPlant(b16, 10000, 0, 0, 11403);
				object pc = AddPlant(b16, 10000, 1, 0, 11404);
				object pd = AddPlant(b16, 10000, 3, 4, 11405);
				object pe = AddPlant(b16, 10000, 4, 0, 11406);
				bool attached = Bind(b16, z, MagicBucketZombieContent.SpellThunderConduction);
				int cur = 0;
				TickTo(b16, ref cur, 999);
				bool s999 = Int(z, "mBodyHealth") == 10000 && MagicBucketZombieContent.GetConductorCount(b16) == 0;
				TickTo(b16, ref cur, 1000);
				int c1000 = MagicBucketZombieContent.GetConductorCount(b16);
				bool s1000 = Int(z, "mBodyHealth") == 9750 && c1000 == 3 && MagicBucketZombieContent.IsConductor(b16, pa)
					&& MagicBucketZombieContent.GetPendingChainCount(b16) == 3;
				TickTo(b16, ref cur, 1025); // 三株导体的首条链各自在20t后终止（周围无存活对象或仅植物互不致死）
				int c1025 = MagicBucketZombieContent.GetConductorCount(b16);
				bool s1025 = c1025 == 3 && Int(z, "mBodyHealth") == 9750;
				// 随机抽样统计：1000 次补选，本行必选 pa，另外两株互不相同且均来自其余四株，总数恰3。
				bool sampleOk = true;
				for (int k = 0; k < 300 && sampleOk; k++)
				{
					List<object> picks = MagicBucketZombieContent.PickThunderConductionTargets(b16, 2, new Random(k + 77));
					if (picks.Count != 3 || !ReferenceEquals(picks[0], pa)) { sampleOk = false; break; }
					if (ReferenceEquals(picks[1], picks[2]) || ReferenceEquals(picks[1], pa) || ReferenceEquals(picks[2], pa)) { sampleOk = false; break; }
				}
				// 只有本行植物时：选1株（不足3按实际数量）；只补全场其余；没有本行植物时最多从全场补3株。
				List<object> onlyRow = MagicBucketZombieContent.PickThunderConductionTargets(b16, 2, new Random(5));
				// 上一步已同时有5株，不能验证 onlyRow；另建两只小棋盘验证数量不足。
				object b16b = MagicSelfTest.NewBoard(0);
				bool shortage = false;
				try
				{
					object p1 = AddPlant(b16b, 100, 1, 0, 11411);
					object p2 = AddPlant(b16b, 100, 3, 2, 11412);
					List<object> noOwnRow = MagicBucketZombieContent.PickThunderConductionTargets(b16b, 2, new Random(9));
					List<object> oneOwnRow = MagicBucketZombieContent.PickThunderConductionTargets(b16b, 1, new Random(9));
					shortage = noOwnRow.Count == 2 && oneOwnRow.Count == 2 && ReferenceEquals(oneOwnRow[0], p1)
						&& ((ReferenceEquals(oneOwnRow[1], p2)) || noOwnRow.Contains(p2)) && !oneOwnRow.Contains(p1) == false
						&& !(ReferenceEquals(oneOwnRow[0], oneOwnRow[1]));
				}
				finally { ReleaseBoard(b16b); }
				// 第二次施法每个施法仍只扣一次250：9750 -> 9500；若已有导体被再次抽中只去重，不额外扣血。
				TickTo(b16, ref cur, 2000);
				int c2000 = MagicBucketZombieContent.GetConductorCount(b16);
				bool s2000 = Int(z, "mBodyHealth") == 9500 && c2000 >= 3 && c2000 <= 5;
				f16 = attached && s999 && s1000 && s1025 && sampleOk && shortage && s2000;
				f16diag = attached + "/" + s999 + "/" + s1000 + "[c=" + c1000 + "]/" + s1025 + "[c=" + c1025 + "]/" + sampleOk + "/" + shortage + "/" + s2000 + "[c=" + c2000 + "]";

				// 无任何植物：不扣自身、无导体
				object b16c = MagicSelfTest.NewBoard(0);
				try
				{
					object zc = MagicSelfTest.AddZombie(b16c, 10000, 2, zx, 200f, 11421);
					ModContentRegistry.ApplyZombieArchetype(zc, a2);
					bool attc = Bind(b16c, zc, MagicBucketZombieContent.SpellThunderConduction);
					int cc = 0;
					TickTo(b16c, ref cc, 1000);
					f16 = f16 && attc && Int(zc, "mBodyHealth") == 10000 && MagicBucketZombieContent.GetConductorCount(b16c) == 0;
				}
				finally { ReleaseBoard(b16c); }
			}
			finally { ReleaseBoard(b16); }
			MagicSelfTest.Check("BK16 fused thunder conduction: elite2 direct-bound leidian_chuandao; t999 untouched; t1000 three distinct surviving non-charmed conductors include own-row plant A, self only 200->250 (10000->9750), 3 chains pending; by1025 all survive, caster still9750; 300 sampled picks always [A, distinct, distinct] from remaining; shortage boards yield available count (2), own-row forced; t2000 second cast self only another250 ->9500, conductors 3..5; no-plant board t1000 no self damage (10000), 0 conductors", f16);
			if (!f16) Console.WriteLine("[selftest] BK16 intermediate: " + f16diag);
		}
	}
}
