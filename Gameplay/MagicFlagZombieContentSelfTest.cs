// ============================================================================
// 内容侧自检：旗帜僵尸组（vanilla 旗帜本体 + 精英1/2）、9 个法术、2 条合成配方、
// 8 个 MOD 状态（含宿主新增 BlocksPlantTargeting/BlocksPlantCasting/BlocksHealing/BlocksBuffs 查询）、
// 驱使行评分与合法目标选择等纯逻辑。真实战斗表现由最终联调回归覆盖。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicFlagZombieContentSelfTest
	{
		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("flag-zombie (content)", RunTests);
		}

		private static object AddPlant(object board, int hp, int row, int col, float x, float y, int saveId)
		{
			MethodInfo m = typeof(MagicSelfTest).GetMethod("AddPlant", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null,
				new Type[] { typeof(object), typeof(int), typeof(int), typeof(int), typeof(float), typeof(float), typeof(int) }, null);
			return m != null ? m.Invoke(null, new object[] { board, hp, row, col, x, y, saveId }) : null;
		}

		private static void SetSeed(object plant, SeedType seed)
		{
			if (plant == null) return;
			FieldInfo f = plant.GetType().GetField("mSeedType", BindingFlags.Public | BindingFlags.Instance);
			if (f != null) f.SetValue(plant, Enum.ToObject(f.FieldType, (int)seed));
		}

		private static void SetZombieHealth(object zombie, int hp)
		{
			if (zombie == null) return;
			FieldInfo f = zombie.GetType().GetField("mBodyHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (f != null) f.SetValue(zombie, hp);
		}

		private static int GetZombieHealth(object zombie)
		{
			if (zombie == null) return 0;
			FieldInfo f = zombie.GetType().GetField("mBodyHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			return f != null && f.GetValue(zombie) is int ? (int)f.GetValue(zombie) : 0;
		}

		/// <summary>用真实施法上下文直接执行一次血雾效果，配合 SpellSystem.Tick 控制每秒节拍。</summary>
		private static void CastBloodMistForTest(object board, object caster, int tick)
		{
			SpellSystem.Tick(board, tick);
			MagicFlagZombieContent.CastBloodMistForTest(board, caster);
		}

		private static ModZombieBehaviour VanillaBehaviourFor(int zombieType)
		{
			try
			{
				// 优先匹配单参数重载。
				foreach (MethodInfo candidate in typeof(ModVanillaObjectApi).GetMethods(BindingFlags.Static | BindingFlags.NonPublic))
				{
					if (candidate.Name != "ZombieFor") continue;
					ParameterInfo[] ps = candidate.GetParameters();
					if (ps.Length == 1 && ps[0].ParameterType == typeof(int)) return candidate.Invoke(null, new object[] { zombieType }) as ModZombieBehaviour;
				}
			}
			catch { }
			return null;
		}

		private static bool Near(float a, float b, float eps = 0.0005f) { return Math.Abs(a - b) <= eps; }

		private static bool SpellBaseOk(SpellDefinition d, float expectedPower, float expectedWeight)
		{
			return d != null && d.OwnerId == MagicFlagZombieContent.OwnerId
				&& d.UsableBy == SpellUsageFlags.Zombie && d.Activation == SpellActivationMode.Passive
				&& d.Targeting == SpellTargetingMode.None && d.Cost is NoneCost && d.Effect != null
				&& Near(d.Power, expectedPower) && Near(d.Weight, expectedWeight);
		}

		private static void RunTests()
		{
			string step = "FZ00-initialize";
			try
			{
			// Initialize 幂等：主程序已初始化时再次调用不得重复订阅事件/重复注册。
			MagicFlagZombieContent.Initialize();
			MagicFlagZombieContent.Initialize();

			// ---- FZ01 vanilla 行为 + 两只精英 archetype ----
			step = "FZ01-archetypes";
			int a1 = ModContentRegistry.GetZombieArchetypeId(MagicFlagZombieContent.Elite1Id);
			int a2 = ModContentRegistry.GetZombieArchetypeId(MagicFlagZombieContent.Elite2Id);
			ModZombieArchetypeDefinition e1 = a1 > 0 ? ModContentRegistry.GetZombieArchetype(a1) : null;
			ModZombieArchetypeDefinition e2 = a2 > 0 ? ModContentRegistry.GetZombieArchetype(a2) : null;
			ModZombieBehaviour flagBeh = VanillaBehaviourFor((int)ZombieType.ZOMBIE_FLAG);
			string[] allowed = EliteWavesApi.GetDefaultAllowedIds();
			bool allowedOk = Array.IndexOf(allowed, MagicFlagZombieContent.Elite1Id) >= 0 && Array.IndexOf(allowed, MagicFlagZombieContent.Elite2Id) >= 0;
			bool fz01 = flagBeh != null && e1 != null && e2 != null
				&& e1.BaseZombieType == (int)ZombieType.ZOMBIE_FLAG && e2.BaseZombieType == (int)ZombieType.ZOMBIE_FLAG
				&& e1.ElitePoints == 2 && e2.ElitePoints == 4
				&& e1.ZombieWeight == 1000 && e2.ZombieWeight == 500
				&& e1.BonusHealth == 2730 && e2.BonusHealth == 730 // 270 + bonus = 3000 / 1000
				&& e1.OriginalHelmType == HelmType.HELMTYPE_NONE && e1.OriginalHelmHealth == 0
				&& e2.OriginalHelmType == HelmType.HELMTYPE_NONE && e2.OriginalHelmHealth == 0
				&& e1.TintR == 48 && e1.TintG == 128 && e1.TintB == 64
				&& e2.TintR == 255 && e2.TintG == 255 && e2.TintB == 255
				&& e1.Behaviour != null && e2.Behaviour != null && allowedOk;
			MagicSelfTest.Check("FZ01 vanilla ZOMBIE_FLAG behaviour registered; elite1/elite2 archetypes: flag base, points 2/4, weights 1000/500, body 3000/1000 via bonus 2730/730, no native helm, elite1 deep green, default allowed", fz01);
			MagicSelfTest.Check("FZ02 flag constants: vanilla body 1000 + standard pail 1100; elite standing speed never scaled by archetype SpeedScale (behaviour clamps mVelX to 0)", MagicFlagZombieContent.VanillaFlagBodyHealth == 1000 && MagicFlagZombieContent.VanillaFlagPailHealth == 1100 && e1 != null && Near(e1.SpeedScale, 1f));

			// ---- FZ03 九个法术元数据/权重/法强/合成推断 ----
			step = "FZ03-spells";
			SpellDefinition c = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellConfusion);
			SpellDefinition dr = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellDrive);
			SpellDefinition du = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellDrum);
			SpellDefinition ac = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellAcidRain);
			SpellDefinition bl = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellBloodMist);
			SpellDefinition sh = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellHolyShield);
			SpellDefinition ju = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellExcommunication);
			SpellDefinition mi = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellMindManipulation);
			SpellDefinition ba = MagicSpellCatalog.Get(MagicFlagZombieContent.SpellBloodAcidRain);
			bool basesOk = SpellBaseOk(c, 1.5f, 1f) && SpellBaseOk(dr, 1.5f, 1f) && SpellBaseOk(du, 1.5f, 1f)
				&& SpellBaseOk(ac, 1.2f, 1f) && SpellBaseOk(bl, 1.5f, 1f) && SpellBaseOk(sh, 2f, 1f) && SpellBaseOk(ju, 4f, 1f);
			bool productsOk = false;
			float mindPower = -1f, bloodAcidPower = -1f;
			string fz03Diag = "mi=" + (mi != null) + " ba=" + (ba != null);
			if (mi != null && ba != null)
			{
				productsOk = mi.OwnerId == MagicFlagZombieContent.OwnerId && ba.OwnerId == MagicFlagZombieContent.OwnerId
					&& mi.UsableBy == SpellUsageFlags.Zombie && ba.UsableBy == SpellUsageFlags.Zombie
					&& mi.Activation == SpellActivationMode.Passive && ba.Activation == SpellActivationMode.Passive
					&& mi.Targeting == SpellTargetingMode.None && ba.Targeting == SpellTargetingMode.None
					&& mi.Cost is NoneCost && ba.Cost is NoneCost && mi.Effect != null && ba.Effect != null
					&& Near(mi.Weight, 1f) && Near(ba.Weight, 1f)
					&& mi.FusionOnly && ba.FusionOnly
					&& string.Equals(mi.SchoolId, SpellFusion.SchoolId, StringComparison.OrdinalIgnoreCase)
					&& string.Equals(ba.SchoolId, SpellFusion.SchoolId, StringComparison.OrdinalIgnoreCase);
				mindPower = SpellFusion.ComputeInferredPower(MagicFlagZombieContent.SpellMindManipulation);
				bloodAcidPower = SpellFusion.ComputeInferredPower(MagicFlagZombieContent.SpellBloodAcidRain);
				fz03Diag += " mind=" + mi.Power.ToString("R") + "/" + mindPower.ToString("R") + " bloodAcid=" + ba.Power.ToString("R") + "/" + bloodAcidPower.ToString("R")
					+ " miSchool=" + mi.SchoolId + " baSchool=" + ba.SchoolId + " miFusionOnly=" + mi.FusionOnly + " baFusionOnly=" + ba.FusionOnly
					+ " miOwner=" + mi.OwnerId + " baOwner=" + ba.OwnerId + " miWeight=" + mi.Weight + " baWeight=" + ba.Weight;
			}
			bool powerOk = mi != null && ba != null && Near(mi.Power, mindPower) && Near(ba.Power, bloodAcidPower) && Near(mindPower, 6.75f) && Near(bloodAcidPower, 2.7f);
			MagicSelfTest.Check("FZ03 nine passive zombie spells registered with design powers/weights (base 1.5/1.5/1.5/1.2/1.5/2/4, weight1); fusion products weight1, comprehensive, Power auto-inferred [" + fz03Diag + "]", basesOk && productsOk && powerOk);
			SpellSchool weatherSchool = SpellSchoolRegistry.Get("weather");
			bool weatherFactionOk = ac != null && string.Equals(ac.SchoolId, "weather", StringComparison.OrdinalIgnoreCase)
				&& weatherSchool != null && weatherSchool.OwnerId == MagicFlagZombieContent.OwnerId && weatherSchool.Name == "天气派系"
				&& weatherSchool.Glyph == "天" && weatherSchool.Group == "天象" && weatherSchool.Accent.mGreen > weatherSchool.AccentDark.mGreen
				&& weatherSchool.Description.IndexOf("酸雨", StringComparison.Ordinal) >= 0;
			MagicSelfTest.Check("FZ03b built-in weather faction registered (id=weather, name=天气派系, glyph=天, group=天象); acid rain uses weather school instead of water", weatherFactionOk);

			// ---- FZ04 两条合成配方 ----
			step = "FZ04-recipes";
			SpellFusionRecipe[] recipes = SpellFusion.GetRecipes();
			SpellFusionRecipe mr = null, br = null;
			for (int i = 0; i < recipes.Length; i++)
			{
				if (recipes[i] == null) continue;
				if (recipes[i].Id == MagicFlagZombieContent.RecipeMindManipulation) mr = recipes[i];
				if (recipes[i].Id == MagicFlagZombieContent.RecipeBloodAcidRain) br = recipes[i];
			}
			bool fz04 = mr != null && br != null
				&& mr.ResultSpellId == MagicFlagZombieContent.SpellMindManipulation && mr.Materials.Count == 3
				&& mr.Materials.Contains(MagicFlagZombieContent.SpellConfusion) && mr.Materials.Contains(MagicFlagZombieContent.SpellDrive) && mr.Materials.Contains(MagicFlagZombieContent.SpellDrum)
				&& mr.EnableOnLoadout && mr.EnableOnBinding && mr.ProductBindingTweaks != null
				&& br.ResultSpellId == MagicFlagZombieContent.SpellBloodAcidRain && br.Materials.Count == 2
				&& br.Materials.Contains(MagicFlagZombieContent.SpellAcidRain) && br.Materials.Contains(MagicFlagZombieContent.SpellBloodMist)
				&& br.EnableOnLoadout && br.EnableOnBinding && br.ProductBindingTweaks != null;
			MagicSelfTest.Check("FZ04 recipes: 混乱+驱使+鼓动 => 心灵操纵 (3 materials); 酸雨+血雾 => 血酸雨 (2 materials); both loadout+binding enabled with product binding tweaks", fz04);

			// ---- FZ05 状态定义与新版宿主特性字段 ----
			step = "FZ05-status-defs";
			ModStatusDefinition sConf = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.ConfusionStatusId);
			ModStatusDefinition sAcid = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.AcidifiedStatusId);
			ModStatusDefinition sHeal = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.BloodMistHealStatusId);
			ModStatusDefinition sShield = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.HolyShieldStatusId);
			ModStatusDefinition sErode = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.StrongLightErosionStatusId);
			ModStatusDefinition sExcomm = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.ExcommunicationStatusId);
			ModStatusDefinition sSpeed = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.DrumSpeedStatusId);
			ModStatusDefinition sSlow = ModStatusRegistry.GetStatusDefinition(MagicFlagZombieContent.DrumSelfSlowStatusId);
			bool fz05a = sConf != null && sConf.TargetEntity == ModStatusTarget.Plant && sConf.IsDebuff && sConf.BlocksPlantTargeting && !sConf.BlocksPlantCasting && !sConf.BlocksBuffs && !sConf.PersistAcrossSave && Near(sConf.SpeedMultiplier, 1f)
				&& sErode != null && sErode.TargetEntity == ModStatusTarget.Zombie && sErode.IsDebuff && sErode.BlocksHealing && sErode.BlocksBuffs && !sErode.BlocksPlantCasting && !sErode.BlocksPlantTargeting
				&& sExcomm != null && sExcomm.TargetEntity == ModStatusTarget.Plant && sExcomm.IsDebuff && sExcomm.BlocksPlantCasting && sExcomm.BlocksHealing && sExcomm.BlocksBuffs && sExcomm.DurationTicks == 3000;
			bool fz05b = sAcid != null && sAcid.TargetEntity == ModStatusTarget.Both && sAcid.IsDebuff && sAcid.DamagePerTickResolver != null && sAcid.TickIntervalTicks == 10 && !sAcid.PersistAcrossSave
				&& sHeal != null && sHeal.TargetEntity == ModStatusTarget.Zombie && sHeal.IsBuff && !sHeal.PersistAcrossSave
				&& sShield != null && sShield.TargetEntity == ModStatusTarget.Zombie && sShield.IsBuff && sShield.DurationTicks == 300 && !sShield.PersistAcrossSave
				&& sSpeed != null && sSpeed.TargetEntity == ModStatusTarget.Zombie && sSpeed.IsBuff && sSpeed.SpeedMultiplierResolver != null && !sSpeed.PersistAcrossSave
				&& sSlow != null && sSlow.TargetEntity == ModStatusTarget.Zombie && sSlow.IsDebuff && Near(sSlow.SpeedMultiplier, 0.5f) && sSlow.PersistAcrossSave;
			bool fz05c = sAcid != null && sAcid.SpeedMultiplierResolver != null && Near(sAcid.SpeedMultiplierResolver(new ModStatusContext { Definition = sAcid, IsPlant = true }), 0.75f) && Near(sAcid.SpeedMultiplierResolver(new ModStatusContext { Definition = sAcid, IsPlant = false }), 0.75f)
				&& sAcid.DamagePerTickResolver != null && Near(sAcid.DamagePerTickResolver(new ModStatusContext { Definition = sAcid }), 1f);
			MagicSelfTest.Check("FZ05 eight MOD statuses: confusion BlocksPlantTargeting only; erosion BlocksHealing/Buffs; excommunication BlocksPlantCasting/Healing/Buffs 3000t; acid 1HP/10t & plant/zombie both 0.75x; shield300, buff slow 0.5x persistent", fz05a && fz05b && fz05c);

			// ---- FZ05b 酸雨目标规则：普通酸雨酸化植物+除自身外僵尸；血酸雨只酸化植物，僵尸不受酸化 ----
			step = "FZ05b-blood-acid-targets";
			object b5 = MagicSelfTest.NewBoard(0);
			object acidPlant = AddPlant(b5, 1000, 1, 1, 200f, 200f, 9591);
			object acidCaster = MagicSelfTest.AddZombie(b5, 5000, 1, 600f, 200f, 9592);
			object acidOther = MagicSelfTest.AddZombie(b5, 5000, 1, 660f, 200f, 9593);
			MagicFlagZombieContent.RefreshAcidRainTargets(b5, acidCaster, false);
			bool bloodPlantAcid = acidPlant != null && ModStatusRegistry.HasStatus(acidPlant, MagicFlagZombieContent.AcidifiedStatusId);
			bool bloodCasterClean = acidCaster != null && !ModStatusRegistry.HasStatus(acidCaster, MagicFlagZombieContent.AcidifiedStatusId);
			bool bloodOtherClean = acidOther != null && !ModStatusRegistry.HasStatus(acidOther, MagicFlagZombieContent.AcidifiedStatusId);
			MagicFlagZombieContent.RefreshAcidRainTargets(b5, acidCaster, true);
			bool rainOtherAcid = acidOther != null && ModStatusRegistry.HasStatus(acidOther, MagicFlagZombieContent.AcidifiedStatusId);
			bool rainCasterClean = acidCaster != null && !ModStatusRegistry.HasStatus(acidCaster, MagicFlagZombieContent.AcidifiedStatusId);
			MagicSelfTest.Check("FZ05b targets: blood acid rain acidifies plants only (zombies unaffected); normal acid rain acidifies plant + other zombies, never caster [bloodPlant=" + bloodPlantAcid + " bloodOther=" + bloodOtherClean + " bloodCaster=" + bloodCasterClean + " rainOther=" + rainOtherAcid + " rainCaster=" + rainCasterClean + "]", bloodPlantAcid && bloodOtherClean && bloodCasterClean && rainOtherAcid && rainCasterClean);

			// ---- FZ06 实际宿主状态 API：混乱阻止植物索敌；增益拒绝/禁疗查询；绝罚禁施法查询 ----
			step = "FZ06-live-status";
			object b6 = MagicSelfTest.NewBoard(0);
			object plant = AddPlant(b6, 300, 1, 1, 200f, 200f, 9601);
			object zombie = MagicSelfTest.AddZombie(b6, 1000, 1, 400f, 200f, 9602);
			bool confApplied = plant != null && ModStatusRegistry.ApplyStatus(plant, MagicFlagZombieContent.ConfusionStatusId, MagicFlagZombieContent.ConfusionDurationTicks, 1, zombie);
			bool confQueried = plant != null && ModStatusRegistry.IsPlantTargetingBlocked(plant) && !ModStatusRegistry.IsPlantCastingBlocked(plant);
			bool confCleared = plant != null && ModStatusRegistry.RemoveStatus(plant, MagicFlagZombieContent.ConfusionStatusId) && !ModStatusRegistry.IsPlantTargetingBlocked(plant);
			bool eroApplied = zombie != null && ModStatusRegistry.ApplyStatus(zombie, MagicFlagZombieContent.StrongLightErosionStatusId, 1000, 1, zombie);
			bool eroFlags = zombie != null && ModStatusRegistry.IsHealingBlocked(zombie) && ModStatusRegistry.IsBuffBlocked(zombie) && !ModStatusRegistry.IsPlantTargetingBlocked(zombie);
			bool shieldRejected = zombie != null && !ModStatusRegistry.ApplyStatus(zombie, MagicFlagZombieContent.HolyShieldStatusId, 300, 1, zombie) && !ModStatusRegistry.HasStatus(zombie, MagicFlagZombieContent.HolyShieldStatusId);
			bool healBuffRejected = zombie != null && !ModStatusRegistry.ApplyStatus(zombie, MagicFlagZombieContent.BloodMistHealStatusId, 300, 1, zombie);
			bool acidStillAllowed = zombie != null && ModStatusRegistry.ApplyStatus(zombie, MagicFlagZombieContent.AcidifiedStatusId, 120, 1, zombie);
			bool eroRemoved = zombie != null && ModStatusRegistry.RemoveStatus(zombie, MagicFlagZombieContent.StrongLightErosionStatusId);
			bool shieldAcceptedAfter = zombie != null && ModStatusRegistry.ApplyStatus(zombie, MagicFlagZombieContent.HolyShieldStatusId, 300, 1, zombie) && ModStatusRegistry.HasStatus(zombie, MagicFlagZombieContent.HolyShieldStatusId);
			ModStatusRegistry.RemoveStatus(zombie, MagicFlagZombieContent.HolyShieldStatusId);
			ModStatusRegistry.RemoveStatus(zombie, MagicFlagZombieContent.AcidifiedStatusId);
			bool exApplied = plant != null && ModStatusRegistry.ApplyStatus(plant, MagicFlagZombieContent.ExcommunicationStatusId, 3000, 1, zombie);
			bool exFlags = plant != null && ModStatusRegistry.IsPlantCastingBlocked(plant) && ModStatusRegistry.IsHealingBlocked(plant) && ModStatusRegistry.IsBuffBlocked(plant);
			ModStatusRegistry.RemoveStatus(plant, MagicFlagZombieContent.ExcommunicationStatusId);
			string fz06Diag = "conf=" + confApplied + "/" + confQueried + "/" + confCleared + " ero=" + eroApplied + "/" + eroFlags + " rejectShield=" + shieldRejected + "/" + healBuffRejected + " acid=" + acidStillAllowed + " acceptAfter=" + shieldAcceptedAfter + " ex=" + exApplied + "/" + exFlags;
			MagicSelfTest.Check("FZ06 live ModStatusRegistry integration: confusion blocks plant targeting then clears; erosion -> IsHealingBlocked+IsBuffBlocked, rejects Buff shield/heal but accepts debuff acid; after erosion removal shield accepted; excommunication -> IsPlantCastingBlocked [" + fz06Diag + "]", confApplied && confQueried && confCleared && eroApplied && eroFlags && shieldRejected && healBuffRejected && acidStillAllowed && eroRemoved && shieldAcceptedAfter && exApplied && exFlags);

			// ---- FZ07 驱使行评分：小推车不存在的测试棋盘上 = 正常植物阳光消耗之和 + 坚果类加分；已魅惑植物不计 ----
			step = "FZ07-row-score";
			object b7 = MagicSelfTest.NewBoard(0);
			object sun = AddPlant(b7, 300, 1, 0, 120f, 200f, 9610); SetSeed(sun, SeedType.SEED_SUNFLOWER); // 50
			object wall = AddPlant(b7, 4000, 1, 1, 200f, 200f, 9611); SetSeed(wall, SeedType.SEED_WALLNUT); // 50 + 200
			object tall = AddPlant(b7, 8000, 1, 2, 280f, 200f, 9612); SetSeed(tall, SeedType.SEED_TALLNUT); // 125 + 400
			object pumpkin = AddPlant(b7, 4000, 1, 3, 360f, 200f, 9613); SetSeed(pumpkin, SeedType.SEED_PUMPKINSHELL); // 125 + 300
			object melon = AddPlant(b7, 300, 1, 4, 440f, 200f, 9614); SetSeed(melon, SeedType.SEED_MELONPULT); // 300
			object otherRow = AddPlant(b7, 300, 2, 1, 200f, 300f, 9615); SetSeed(otherRow, SeedType.SEED_CATTAIL); // different row ignored
			ModPlantCharmApi.Charm(melon); // 被魅惑：不计分
			long score1 = MagicFlagZombieContent.GetRowDriveScore(b7, 1, null);
			// 50 + (50+200) + (125+400) + (125+300) = 1250；不存在的行 0 分
			bool fz07 = sun != null && wall != null && tall != null && pumpkin != null && melon != null && score1 == 1250 && MagicFlagZombieContent.GetRowDriveScore(b7, 3, null) == 0;
			string fz07Diag = "score=" + score1 + " costs=" + MagicFlagZombieContent.GetPlantSunCost(sun) + "/" + MagicFlagZombieContent.GetPlantSunCost(wall) + "/" + MagicFlagZombieContent.GetPlantSunCost(tall) + "/" + MagicFlagZombieContent.GetPlantSunCost(pumpkin) + "/" + MagicFlagZombieContent.GetPlantSunCost(melon);
			MagicSelfTest.Check("FZ07 drive row score: sunflower50 + wallnut(50+200) + tallnut(125+400) + pumpkin(125+300) = 1250, charmed melonpult excluded, other rows excluded [" + fz07Diag + "]", fz07);

			// ---- FZ08 心灵操纵魅惑优先级：先坚果，其次阳光消耗最高；已魅惑植物不可重复选 ----
			step = "FZ08-charm-priority";
			object b8 = MagicSelfTest.NewBoard(0);
			object s1 = AddPlant(b8, 300, 0, 0, 100f, 100f, 9620); SetSeed(s1, SeedType.SEED_SUNFLOWER);
			object m1 = AddPlant(b8, 300, 0, 1, 180f, 100f, 9621); SetSeed(m1, SeedType.SEED_MELONPULT); // 300
			object w1 = AddPlant(b8, 4000, 0, 2, 260f, 100f, 9622); SetSeed(w1, SeedType.SEED_WALLNUT); // 50, nut
			object t1 = AddPlant(b8, 8000, 0, 3, 340f, 100f, 9623); SetSeed(t1, SeedType.SEED_TALLNUT); // 125, nut
			object charm1 = MagicFlagZombieContent.PickMindCharmTarget(b8);
			bool firstPickOk = ReferenceEquals(charm1, t1);
			bool charmWorked = ModPlantCharmApi.Charm(t1);
			object charm2 = MagicFlagZombieContent.PickMindCharmTarget(b8);
			bool secondPickOk = ReferenceEquals(charm2, w1); // 已魅惑高坚果被排除，选下一个坚果
			MagicFlagZombieContent.Initialize();
			MagicSelfTest.Check("FZ08 mind control charm priority: first pick = highest-cost nut (Tallnut125) over higher-cost non-nut melonpult, after Tallnut charmed next pick = Wallnut (already charmed not repeatable) [work=" + charmWorked + " firstTall=" + ReferenceEquals(charm1, t1) + " firstWall=" + ReferenceEquals(charm1, w1) + " firstSun=" + ReferenceEquals(charm1, s1) + " firstMelon=" + ReferenceEquals(charm1, m1) + " firstNull=" + (charm1 == null) + " secondWall=" + ReferenceEquals(charm2, w1) + "]", s1 != null && m1 != null && w1 != null && t1 != null && firstPickOk && charmWorked && secondPickOk);

			// ---- FZ09 绝罚目标：同一行按列最小、跳过已魅惑与已带绝罚状态的植物 ----
			step = "FZ09-excomm-target";
			object b9 = MagicSelfTest.NewBoard(0);
			object skipCharm = AddPlant(b9, 300, 1, 0, 100f, 200f, 9630); SetSeed(skipCharm, SeedType.SEED_SUNFLOWER);
			object skipEx = AddPlant(b9, 300, 1, 1, 180f, 200f, 9631); SetSeed(skipEx, SeedType.SEED_PEASHOOTER);
			object expectFirst = AddPlant(b9, 300, 1, 2, 260f, 200f, 9632); SetSeed(expectFirst, SeedType.SEED_REPEATER);
			object later = AddPlant(b9, 300, 1, 3, 340f, 200f, 9633); SetSeed(later, SeedType.SEED_SNOWPEA);
			object otherRow9 = AddPlant(b9, 300, 0, 0, 100f, 100f, 9634); SetSeed(otherRow9, SeedType.SEED_SUNFLOWER);
			bool charmSkip = ModPlantCharmApi.Charm(skipCharm);
			bool exMark = skipEx != null && ModStatusRegistry.ApplyStatus(skipEx, MagicFlagZombieContent.ExcommunicationStatusId, 3000, 1, null);
			object exFirst = MagicFlagZombieContent.FindExcommunicationTarget(b9, 1);
			bool fz09 = skipCharm != null && skipEx != null && expectFirst != null && later != null && otherRow9 != null && charmSkip && exMark && ReferenceEquals(exFirst, expectFirst);
			MagicSelfTest.Check("FZ09 excommunication target = first by column ascending among normal (not charmed, not already excommunicated) plants of that row; other rows ignored", fz09);

			// ---- FZ10 火焰辣椒威胁查询在无卡槽的无头夹具上安全降级；默认允许池/规则不崩溃 ----
			step = "FZ10-rule-jalapeno";
			bool noSeedBankSafe = !MagicFlagZombieContent.IsJalapenoThreatActive(null) && !MagicFlagZombieContent.IsJalapenoThreatActive(b6);
			ZombieSpellRollRule vanillaRule = ZombieSpellRollModule.ResolveEffectiveRule(null, (int)ZombieType.ZOMBIE_FLAG, 0, 0);
			bool ruleOk = vanillaRule != null && vanillaRule.Spells != null && vanillaRule.Spells.Count == 3;
			bool fz10 = noSeedBankSafe && ruleOk;
			MagicSelfTest.Check("FZ10 jalapeno cooldown query degrades safely without seed bank; vanilla flag effective roll rule resolves to exactly 3 candidate entries (混乱/驱使/鼓动)", fz10);

			// ---- FZ11 血雾计费公式：通常0.5%/s；15%当前血超过损失血时按实际可恢复比例缩放；满血0 ----
			step = "FZ11-blood-cost-formula";
			double cost800 = MagicFlagZombieContent.GetBloodMistHealCostPercent(800, 1000);
			double cost950 = MagicFlagZombieContent.GetBloodMistHealCostPercent(950, 1000);
			double cost990 = MagicFlagZombieContent.GetBloodMistHealCostPercent(990, 1000);
			double costFull = MagicFlagZombieContent.GetBloodMistHealCostPercent(1000, 1000);
			bool fz11 = Math.Abs(cost800 - 0.5) < 1e-6
				&& Math.Abs(cost950 - (0.5 * 50.0 / (950.0 * 0.15))) < 1e-6
				&& Math.Abs(cost990 - (0.5 * 10.0 / (990.0 * 0.15))) < 1e-6
				&& Math.Abs(costFull) < 1e-12;
			MagicSelfTest.Check("FZ11 blood mist per-zombie cost percent: 800/1000 -> 0.5%; overheal 950/1000 -> 0.5*(50)/(950*15%)=0.17544%, 990/1000 -> 0.03367%; full health -> 0 [800=" + cost800.ToString("F6") + " 950=" + cost950.ToString("F6") + " 990=" + cost990.ToString("F6") + " full=" + costFull.ToString("F6") + "]", fz11);

			// ---- FZ12 血雾实际结算：首秒治疗并扣0.5%/只；次秒续扣；再次治疗遇过量恢复按比例折扣；满血与别行不扣 ----
			step = "FZ12-blood-cost-live";
			object b11 = MagicSelfTest.NewBoard(0);
			object bloodCaster = MagicSelfTest.AddZombie(b11, 3000, 1, 600f, 200f, 9701);
			object healTarget = MagicSelfTest.AddZombie(b11, 1000, 1, 660f, 200f, 9702);
			object fullTarget = MagicSelfTest.AddZombie(b11, 1000, 1, 700f, 200f, 9703);
			object otherRow11 = MagicSelfTest.AddZombie(b11, 1000, 2, 660f, 300f, 9704);
			SetZombieHealth(healTarget, 800);
			SetZombieHealth(otherRow11, 500);
			CastBloodMistForTest(b11, bloodCaster, 0);
			int c0 = GetZombieHealth(bloodCaster), t0 = GetZombieHealth(healTarget);
			bool fz12a = c0 == 2985 && t0 == 920 && GetZombieHealth(fullTarget) == 1000 && GetZombieHealth(otherRow11) == 500;
			CastBloodMistForTest(b11, bloodCaster, 100);
			int c1 = GetZombieHealth(bloodCaster), h1 = GetZombieHealth(healTarget);
			bool fz12b = c1 == 2971 && h1 == 920;
			CastBloodMistForTest(b11, bloodCaster, 200);
			int c2 = GetZombieHealth(bloodCaster), t2 = GetZombieHealth(healTarget);
			bool fz12c = c2 == 2963 && t2 == 1000;
			CastBloodMistForTest(b11, bloodCaster, 300);
			int c3 = GetZombieHealth(bloodCaster);
			bool fz12d = c3 == 2963; // 目标已满血：续扣秒不收费
			MagicSelfTest.Check("FZ12 blood mist live cost: t0 heal 800->920, caster 3000->2985 (one healed target, full/other row excluded); t100 carry cost 2985->2971; t200 over-heal 920->1000 cost=floor(2971*0.5*80/(920*15%)/100)=8 ->2963; t300 full target no cost [c=" + c0 + "/" + c1 + "/" + c2 + "/" + c3 + " target=" + t0 + "/" + h1 + "/" + t2 + "]", fz12a && fz12b && fz12c && fz12d);

			// ---- FZ13 多只被治疗：费用累加；无实际治疗（全员满血）不产生消耗 ----
			step = "FZ13-blood-cost-multi";
			object b12 = MagicSelfTest.NewBoard(0);
			object multiCaster = MagicSelfTest.AddZombie(b12, 3000, 1, 600f, 200f, 9711);
			object lowTarget = MagicSelfTest.AddZombie(b12, 1000, 1, 660f, 200f, 9712);
			object highTarget = MagicSelfTest.AddZombie(b12, 1000, 1, 700f, 200f, 9713);
			SetZombieHealth(lowTarget, 500);
			SetZombieHealth(highTarget, 900);
			CastBloodMistForTest(b12, multiCaster, 0);
			int multiCasterHp = GetZombieHealth(multiCaster);
			bool fz13a = multiCasterHp == 2974 && GetZombieHealth(lowTarget) == 575 && GetZombieHealth(highTarget) == 1000;
			object b13 = MagicSelfTest.NewBoard(0);
			object fullCaster = MagicSelfTest.AddZombie(b13, 3000, 1, 600f, 200f, 9721);
			object onlyFull = MagicSelfTest.AddZombie(b13, 1000, 1, 660f, 200f, 9722);
			CastBloodMistForTest(b13, fullCaster, 0);
			CastBloodMistForTest(b13, fullCaster, 100);
			bool fz13b = GetZombieHealth(fullCaster) == 3000 && GetZombieHealth(onlyFull) == 1000;
			MagicSelfTest.Check("FZ13 blood mist multi-target: heal 500->575 (0.5%) + 900->1000 (overheal rate 0.37037%) => caster 3000->2974; full-health-only row heals nobody and costs nothing [multiCaster=" + multiCasterHp + " low=" + GetZombieHealth(lowTarget) + " high=" + GetZombieHealth(highTarget) + " fullCaster=" + GetZombieHealth(fullCaster) + "]", fz13a && fz13b);
			}
			catch (Exception ex)
			{
				MagicSelfTest.Check("flag-zombie selftest exception at " + step + ": " + ex.GetType().Name + " " + ex.Message + " || " + ex.StackTrace, false);
			}
		}
	}
}
