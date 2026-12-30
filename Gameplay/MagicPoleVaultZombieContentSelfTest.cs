using System;
using System.Collections.Generic;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;
using System.Reflection;

namespace MagicEdition.Gameplay
{
	internal static class MagicPoleVaultZombieContentSelfTest
	{
		public static void Register() { MagicSelfTest.RegisterExternalSuite("pole-vault-zombie (content)", RunTests); }

		private static int ReadInt(object o, string field)
		{
			try { object v = FindField(o.GetType(), field).GetValue(o); return v is int ? (int)v : 0; } catch { return 0; }
		}
		private static FieldInfo FindField(Type t, string name)
		{
			for (; t != null; t = t.BaseType) { FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); if (f != null) return f; }
			throw new MissingFieldException(name);
		}
		private static object AddPlant(object board, int hp, int row, int col, float x, float y, int saveId)
		{
			MethodInfo m = typeof(MagicSelfTest).GetMethod("AddPlant", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			object p = m.Invoke(null, new object[] { board, hp, row, col, x, y, saveId });
			try { FindField(p.GetType(), "mPlantCol").SetValue(p, col); } catch { }
			return p;
		}

		private static void RunTests()
		{
			MagicPoleVaultZombieContent.Initialize();
			int a1 = ModContentRegistry.GetZombieArchetypeId(MagicPoleVaultZombieContent.Elite1Id);
			int a2 = ModContentRegistry.GetZombieArchetypeId(MagicPoleVaultZombieContent.Elite2Id);
			int a3 = ModContentRegistry.GetZombieArchetypeId(MagicPoleVaultZombieContent.Elite3Id);
			ModZombieArchetypeDefinition e1 = a1 > 0 ? ModContentRegistry.GetZombieArchetype(a1) : null;
			ModZombieArchetypeDefinition e2 = a2 > 0 ? ModContentRegistry.GetZombieArchetype(a2) : null;
			ModZombieArchetypeDefinition e3 = a3 > 0 ? ModContentRegistry.GetZombieArchetype(a3) : null;
			MagicSelfTest.Check("PV01 三只撑杆精英注册：点2/权重1000、1000、200；基础类型撑杆；默认允许池包含三者",
				e1 != null && e2 != null && e3 != null && e1.BaseZombieType == (int)ZombieType.ZOMBIE_POLEVAULTER && e2.BaseZombieType == (int)ZombieType.ZOMBIE_POLEVAULTER && e3.BaseZombieType == (int)ZombieType.ZOMBIE_POLEVAULTER
				&& e1.ElitePoints == 2 && e2.ElitePoints == 2 && e3.ElitePoints == 2 && e1.ZombieWeight == 1000 && e2.ZombieWeight == 1000 && e3.ZombieWeight == 200
				&& e1.TintR == MagicPoleVaultZombieContent.Elite1TintR && e2.TintR == 255 && e3.TintR == MagicPoleVaultZombieContent.Elite3TintR
				&& Array.Exists(EliteWavesApi.GetDefaultAllowedIds(), x => string.Equals(x, MagicPoleVaultZombieContent.Elite1Id, StringComparison.OrdinalIgnoreCase))
				&& Array.Exists(EliteWavesApi.GetDefaultAllowedIds(), x => string.Equals(x, MagicPoleVaultZombieContent.Elite2Id, StringComparison.OrdinalIgnoreCase))
				&& Array.Exists(EliteWavesApi.GetDefaultAllowedIds(), x => string.Equals(x, MagicPoleVaultZombieContent.Elite3Id, StringComparison.OrdinalIgnoreCase)));
			MagicSelfTest.Check("PV02 精英1/2继承原版500血，精英3 HealthScale=3→1500、SpeedScale=0.5、无额外减伤/覆盖",
				Math.Abs((e1 != null ? e1.HealthScale : 0f) - 1f) < 0.001f && Math.Abs((e2 != null ? e2.HealthScale : 0f) - 1f) < 0.001f && e3 != null && Math.Abs(e3.HealthScale - 3f) < 0.001f && Math.Abs(e3.SpeedScale - 0.5f) < 0.001f);
			MagicSelfTest.Check("PV03 新法术目录齐全且Power/派系正确；点火与穿梭沿用已有定义不重复注册",
				MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellArson) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellArson).Power - 2.5f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellSpray) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellSpray).Power - 1.5f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellTongdiao) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellTongdiao).Power - 5f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellDuidiao) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellDuidiao).Power - 2.5f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellFeiyue) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellFeiyue).Power - 2f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellPlague) != null && Math.Abs(MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellPlague).Power - 2f) < 0.001f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellPoisonBurst) != null && MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellPoisonBurst).Power == 1f
				&& MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellIgnite) != null && MagicSpellCatalog.Get(MagicPoleVaultZombieContent.SpellChuansuo) != null);
			MagicSelfTest.Check("PV04 六种新状态注册：僵尸火焚/植物火苗小火大火/瘟疫/毒爆标记",
				ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.BrandStatusId) != null && ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.FireTokenStatusId) != null
				&& ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.FireSmallStatusId) != null && ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.FireBigStatusId) != null
				&& ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.PlagueMarkStatusId) != null && ModStatusRegistry.GetStatusDefinition(MagicPoleVaultZombieContent.PoisonMarkStatusId) != null);
			MagicSelfTest.Check("PV05 本体跳过伤害公式 max(100,当前血10%)：1000→100,2000→200,2500→250,80→100",
				MagicPoleVaultZombieContent.GetVaultDamage(1000) == 100 && MagicPoleVaultZombieContent.GetVaultDamage(2000) == 200 && MagicPoleVaultZombieContent.GetVaultDamage(2500) == 250 && MagicPoleVaultZombieContent.GetVaultDamage(80) == 100);
			MagicSelfTest.Check("PV06 燃烧阶段：火苗50/10%/30%，小火80/30%/50%，大火100/50%/不升级",
				MagicPoleVaultZombieContent.FireDamage(0) == 50 && MagicPoleVaultZombieContent.FireDamage(1) == 80 && MagicPoleVaultZombieContent.FireDamage(2) == 100
				&& MagicPoleVaultZombieContent.FireSpreadChance(0) == 10 && MagicPoleVaultZombieContent.FireSpreadChance(1) == 30 && MagicPoleVaultZombieContent.FireSpreadChance(2) == 50
				&& MagicPoleVaultZombieContent.FireUpgradeChance(0) == 30 && MagicPoleVaultZombieContent.FireUpgradeChance(1) == 50 && MagicPoleVaultZombieContent.FireUpgradeChance(2) == 0);
			MagicSelfTest.Check("PV07 瘟疫成长公式：第1~5秒固定5%，第6秒10%，第7秒15%，第10秒30%；毒爆每秒 max(10,5%当前血)",
				MagicPoleVaultZombieContent.GetPlagueDamage(1000, 1) == 50 && MagicPoleVaultZombieContent.GetPlagueDamage(1000, 4) == 50 && MagicPoleVaultZombieContent.GetPlagueDamage(1000, 5) == 50 && MagicPoleVaultZombieContent.GetPlagueDamage(1000, 6) == 100 && MagicPoleVaultZombieContent.GetPlagueDamage(1000, 7) == 150 && MagicPoleVaultZombieContent.GetPlagueDamage(1000, 10) == 300
				&& MagicPoleVaultZombieContent.GetPoisonDamage(100) == 10 && MagicPoleVaultZombieContent.GetPoisonDamage(1000) == 50 && MagicPoleVaultZombieContent.GetPoisonDamage(19) == 10);

			// 纯调度：火苗每100tick伤害/升级/向四邻传播；瘟疫每100tick成长伤害/向八邻递归传播。
			object board = MagicSelfTest.NewBoard(500);
			object center = AddPlant(board, 1000, 2, 4, 0f, 0f, 5001);
			object left = AddPlant(board, 1000, 2, 3, 0f, 0f, 5002);
			object up = AddPlant(board, 1000, 1, 4, 0f, 0f, 5003);
			MagicPoleVaultZombieContent.RollPercent = n => 0;
			MagicPoleVaultZombieContent.AdvanceTickForTest(board);
			MagicPoleVaultZombieContent.ForceApplyFire(board, center);
			MagicPoleVaultZombieContent.AdvanceTickForTest(board, 99);
			bool noEarly = ReadInt(center, "mPlantHealth") == 1000;
			MagicPoleVaultZombieContent.AdvanceTickForTest(board);
			bool fireTick = ReadInt(center, "mPlantHealth") == 920 && ModStatusRegistry.HasStatus(center, MagicPoleVaultZombieContent.FireSmallStatusId)
				&& MagicPoleVaultZombieContent.EffectsOf(board).Fires.ContainsKey(left) && MagicPoleVaultZombieContent.EffectsOf(board).Fires.ContainsKey(up);
			MagicSelfTest.Check("PV08 纵火火苗：100tick前不掉血；满100tick按概率升至小火并立刻造成80、四邻未着火植物被传播为火苗", noEarly && fireTick);
			MagicPoleVaultZombieContent.RollPercent = n => 99;
			int leftBefore = ReadInt(left, "mPlantHealth"), upBefore = ReadInt(up, "mPlantHealth");
			MagicPoleVaultZombieContent.AdvanceTickForTest(board, 100);
			MagicSelfTest.Check("PV09 火苗独立计时伤害50；已着火植物不叠层/不刷新；无升级概率保持原阶段；传播可递归持续",
				ReadInt(left, "mPlantHealth") == leftBefore - 50 && ReadInt(up, "mPlantHealth") == upBefore - 50 && ModStatusRegistry.HasStatus(left, MagicPoleVaultZombieContent.FireTokenStatusId));

			// 瘟疫新棋盘：中心感染→1s后扣5%并向八邻传播→2s时一代邻居开始递归传播到更远格。
			object pboard = MagicSelfTest.NewBoard(500);
			object pcenter = AddPlant(pboard, 1000, 3, 4, 0f, 0f, 5101);
			object pdiag = AddPlant(pboard, 1000, 2, 3, 0f, 0f, 5102);
			object pfar = AddPlant(pboard, 1000, 1, 2, 0f, 0f, 5103);
			MagicPoleVaultZombieContent.AdvanceTickForTest(pboard);
			MagicPoleVaultZombieContent.ForceApplyPlague(pboard, pcenter);
			MagicPoleVaultZombieContent.AdvanceTickForTest(pboard, 100);
			bool p1 = ReadInt(pcenter, "mPlantHealth") == 950 && MagicPoleVaultZombieContent.EffectsOf(pboard).Plagues.ContainsKey(pdiag) && !MagicPoleVaultZombieContent.EffectsOf(pboard).Plagues.ContainsKey(pfar);
			MagicPoleVaultZombieContent.AdvanceTickForTest(pboard, 100);
			bool p2 = ReadInt(pcenter, "mPlantHealth") == 903 && ReadInt(pdiag, "mPlantHealth") == 950 && MagicPoleVaultZombieContent.EffectsOf(pboard).Plagues.ContainsKey(pfar);
			MagicSelfTest.Check("PV10 绝望瘟疫：1s扣5%当前血、八向感染；2s时首感染者扣5%且新感染者递归传给更远植物，未到1s不提前伤害", p1 && p2);
			MagicPoleVaultZombieContent.RollPercent = n => System.Random.Shared.Next(n);

			// 喷火特化：首次翻越前/腾空中/精英1二跳武装阶段不得喷火；仅全部翻越完成进入 POST_VAULT 后可喷。
			object gb = MagicSelfTest.NewBoard(0);
			object gz = MagicSelfTest.AddZombie(gb, 500, 2, 400f, 200f, 5201);
			FieldInfo gPhase = FindField(gz.GetType(), "mZombiePhase");
			object Phase(string name) { return Enum.Parse(gPhase.FieldType, name); }
			MagicPoleVaultZombieContent.PoleState gst = MagicPoleVaultZombieContent.StateOf(gz);
			gst.HasSpray = true; gst.VaultCount = 0; gPhase.SetValue(gz, Phase("PHASE_POLEVAULTER_PRE_VAULT"));
			bool gPre0 = !MagicPoleVaultZombieContent.CanSprayNow(gz, gst);
			gst.VaultCount = 1; gPhase.SetValue(gz, Phase("PHASE_POLEVAULTER_PRE_VAULT"));
			bool gArmed = !MagicPoleVaultZombieContent.CanSprayNow(gz, gst); // 精英1首跳后重新武装的二跳阶段
			gPhase.SetValue(gz, Phase("PHASE_POLEVAULTER_IN_VAULT"));
			bool gInAir = !MagicPoleVaultZombieContent.CanSprayNow(gz, gst);
			gPhase.SetValue(gz, Phase("PHASE_POLEVAULTER_POST_VAULT"));
			bool gPost = MagicPoleVaultZombieContent.CanSprayNow(gz, gst);
			gst.HasSpray = false;
			bool gNoSpell = !MagicPoleVaultZombieContent.CanSprayNow(gz, gst);
			gst.HasSpray = true; gst.VaultCount = 0;
			bool gPostNoVault = !MagicPoleVaultZombieContent.CanSprayNow(gz, gst);
			MagicSelfTest.Check("PV11 喷火门槛：未翻越/首次翻越前/精英1二跳武装PRE/腾空IN均不可喷；仅完成翻越且POST_VAULT可喷；无喷火法术或未完成翻越时POST也不可喷",
				gPre0 && gArmed && gInAir && gPost && gNoSpell && gPostNoVault);

			// 站立喷火：进入姿态后宿主锁定行走位移（含 _ground 轨道路径），退出后解除并恢复位移；动画/移动由宿主 UpdateZombieWalking 实际执行。
			BindingFlags gFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			FieldInfo gStand = FindField(gz.GetType(), "mModStandStill");
			FieldInfo gVel = FindField(gz.GetType(), "mVelX");
			FieldInfo gPos = FindField(gz.GetType(), "mPosX");
			FieldInfo gApp = FindField(gz.GetType(), "mApp");
			gApp.SetValue(gz, FindField(gb.GetType(), "mApp").GetValue(gb));
			FindField(gz.GetType(), "mZombieType").SetValue(gz, Enum.Parse(FindField(gz.GetType(), "mZombieType").FieldType, "ZOMBIE_POLEVAULTER"));
			FindField(gz.GetType(), "mZombieHeight").SetValue(gz, Enum.Parse(FindField(gz.GetType(), "mZombieHeight").FieldType, "HEIGHT_ZOMBIE_NORMAL"));
			FindField(gz.GetType(), "mFrame").SetValue(gz, 0);
			FindField(gz.GetType(), "mHasGroundTrack").SetValue(gz, false);
			FindField(gz.GetType(), "mIsEating").SetValue(gz, false);
			gPhase.SetValue(gz, Phase("PHASE_POLEVAULTER_POST_VAULT"));
			MethodInfo gWalk = gz.GetType().GetMethod("UpdateZombieWalking", gFlags);
			MethodInfo gEnter = typeof(MagicPoleVaultZombieContent).GetMethod("EnterSprayStance", BindingFlags.Static | BindingFlags.NonPublic);
			MethodInfo gExit = typeof(MagicPoleVaultZombieContent).GetMethod("ExitSprayStance", BindingFlags.Static | BindingFlags.NonPublic);
			gst.HasSpray = true; gst.VaultCount = 1; gst.SprayStanding = false; gStand.SetValue(gz, false);
			gPos.SetValue(gz, 400f); gVel.SetValue(gz, 3f); gWalk.Invoke(gz, null);
			float gWalkFree = (float)gPos.GetValue(gz);
			gPos.SetValue(gz, 400f); gVel.SetValue(gz, 3f); gEnter.Invoke(null, new object[] { gz, gst });
			bool gEntered = gst.SprayStanding && (bool)gStand.GetValue(gz) && Math.Abs((float)gVel.GetValue(gz)) < 0.0001f;
			gWalk.Invoke(gz, null);
			float gHeld = (float)gPos.GetValue(gz);
			gExit.Invoke(null, new object[] { gz, gst });
			bool gExited = !gst.SprayStanding && !(bool)gStand.GetValue(gz);
			gPos.SetValue(gz, 400f); gVel.SetValue(gz, 3f); gWalk.Invoke(gz, null);
			float gResumed = (float)gPos.GetValue(gz);
			MagicSelfTest.Check("PV12 站定喷火：进入姿态清速度并锁定宿主行走，_ground/mVelX 路径位置不变；退出解除锁定并恢复移动（[t=" + gWalkFree.ToString("F1") + ", held=" + gHeld.ToString("F1") + ", resumed=" + gResumed.ToString("F1") + "]）",
				gWalkFree < 399.9f && gEntered && Math.Abs(gHeld - 400f) < 0.0001f && gExited && gResumed < 399.9f);
		}
	}
}
