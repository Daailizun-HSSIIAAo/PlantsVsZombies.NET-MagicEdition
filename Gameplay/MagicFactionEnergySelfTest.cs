using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	/// <summary>内容侧派系能量自检：自动注册、击杀结算、综合递归（含推断法强）、关卡内 Board KV/关卡存档段持久化与档案隔离。</summary>
	internal static class MagicFactionEnergySelfTest
	{
		private const string TestOwner = "magic_faction_energy_selftest";

		private sealed class DummySchool : SpellSchool
		{
			public DummySchool(string id) : base(new SpellSchoolDefinition { Id = id, Name = "能量自检派系", OwnerId = TestOwner }) { }
			public override void RenderButton(SpellSchoolButtonContext ctx) { }
			public override void RenderDefaultSpellImage(SpellImageContext ctx) { }
		}

		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("faction-energy (content)", RunTests);
		}

		private static SpellDefinition MakeSpell(string localId, string schoolId, float power, bool explicitPower = true)
		{
			SpellDefinition def = new SpellDefinition
			{
				Id = TestOwner + ":" + localId,
				OwnerId = TestOwner,
				Name = "能量自检_" + localId,
				SchoolId = schoolId,
				UsableBy = SpellUsageFlags.Zombie,
				Activation = SpellActivationMode.Active,
				Targeting = SpellTargetingMode.Point,
				Cost = new NoneCost(),
				Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant },
				Effect = new ActionEffect(ctx => { })
			};
			if (explicitPower) def.Power = power; // 显式设定法强
			return MagicSpellCatalog.Register(def);
		}

		private static bool Near(float a, float b) { return Math.Abs(a - b) < 0.0005f; }

		private static void RunTests()
		{
			object board = MagicSelfTest.NewBoard(0);
			object boardIso = MagicSelfTest.NewBoard(0);
			object dstBoard = MagicSelfTest.NewBoard(0);
			DummySchool extraSchool = new DummySchool("energy_test_extra_school");
			string profileDir0 = Path.GetDirectoryName(MagicProfileStore.PathInUse);
			string legacyPath0 = Path.Combine(profileDir0 ?? string.Empty, "magic_faction_energy.json");
			bool hadLegacyFile = File.Exists(legacyPath0);
			byte[] legacyBytesBefore = hadLegacyFile ? File.ReadAllBytes(legacyPath0) : null;
			try
			{
				// ---- FE01 每个派系自动注册（已有派系 + 新注册派系，均初始 0；综合派系本身不建池） ----
				extraSchool.Register();
				MagicFactionEnergy.SetActiveBoard(board);
				MagicFactionEnergy.ResetEnergy(board);
				Dictionary<string, float> all = MagicFactionEnergy.GetAllEnergies(board);
				string[] mustHave = { "earth", "water", "fire", "wind", "time", "space", "flesh", "plague", "undead", "holy_light", "arcane", "curse", "mind", "thunder", "physical", "weather" };
				bool autoRegOk = mustHave.All(s => all.ContainsKey(s) && all[s] == 0f) && all.ContainsKey("energy_test_extra_school") && all["energy_test_extra_school"] == 0f
					&& !all.ContainsKey(SpellFusion.SchoolId) && Near(MagicFactionEnergy.GetEnergy(board, "never_seen_faction"), 0f) && MagicFactionEnergy.GetAllEnergies(board).ContainsKey("never_seen_faction");
				MagicSelfTest.Check("FE01 faction energy auto-registers all schools (including newly registered custom school) at 0f, excludes comprehensive pool", autoRegOk);

				// ---- FE02 击杀持有普通派系法术的僵尸：按法强（float）累加，走真实 ZombieDied 事件，且不同关卡互相隔离 ----
				SpellDefinition fireA = MakeSpell("fire_a", "fire", 1.2f), fireB = MakeSpell("fire_b", "fire", 0.8f), waterA = MakeSpell("water_a", "water", 2.5f);
				object z1 = MagicSelfTest.AddZombie(board, 300, 1, 300f, 150f, 9601);
				ZombieSpellRollModule.AttachSpellsToZombie(board, z1, new List<SpellDefinition> { fireA, fireB, waterA });
				MethodInfo raiseZombie = typeof(ModLevelEventApi).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "RaiseZombie" && m.GetParameters().Length == 3);
				bool realEventDispatched = false;
				if (raiseZombie != null)
				{
					raiseZombie.Invoke(null, new object[] { board, z1, Enum.Parse(typeof(ModLevelEventKind), "ZombieDied") });
					realEventDispatched = true;
				}
				float fireAfter = MagicFactionEnergy.GetEnergy(board, "fire"), waterAfter = MagicFactionEnergy.GetEnergy(board, "water");
				float otherLevelFire = MagicFactionEnergy.GetEnergy(boardIso, "fire"); // 另一关不受影响
				float activeBoardFire = MagicFactionEnergy.GetEnergy("fire"); // 无参重载默认读当前活动棋盘
				object zEmpty = MagicSelfTest.AddZombie(board, 100, 2, 340f, 200f, 9602);
				Dictionary<string, float> emptyGain = MagicFactionEnergy.NotifyZombieDied(board, zEmpty);
				MagicSelfTest.Check("FE02 killing zombie grants school float energy via real ZombieDied event; per-level isolation [fire=" + fireAfter + " otherLevel=" + otherLevelFire + " active=" + activeBoardFire + "]",
					realEventDispatched && Near(fireAfter, 2.0f) && Near(waterAfter, 2.5f) && Near(otherLevelFire, 0f) && Near(activeBoardFire, 2.0f) && emptyGain.Count == 0);

				// ---- FE03 综合法术递归追溯合成原料派系（多级递归 + 同派系去重），且能量数量取推断法强 ----
				SpellDefinition mFire = MakeSpell("m_fire", "fire", 1f), mFire2 = MakeSpell("m_fire2", "fire", 1f), mWater = MakeSpell("m_water", "water", 1f), mEarth = MakeSpell("m_earth", "earth", 1f);
				SpellDefinition midF = MakeSpell("mid_comp", SpellFusion.SchoolId, 1f);
				SpellDefinition topF = MakeSpell("top_comp", SpellFusion.SchoolId, 2.4f);
				SpellDefinition dupF = MakeSpell("dup_comp", SpellFusion.SchoolId, 1.5f);
				SpellDefinition infComp = MakeSpell("inf_comp", SpellFusion.SchoolId, 1f, false); // 未显式设法强：由 mFire(1) + mWater(1) 推断为 (1+1)×2原料总倍率1=2（不取整）
				SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":r_mid", OwnerId = TestOwner, Materials = new List<string> { mFire.Id, mWater.Id }, ResultSpellId = midF.Id });
				SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":r_top", OwnerId = TestOwner, Materials = new List<string> { midF.Id, mEarth.Id }, ResultSpellId = topF.Id });
				SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":r_dup", OwnerId = TestOwner, Materials = new List<string> { mFire.Id, mFire2.Id }, ResultSpellId = dupF.Id });
				SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":r_inf", OwnerId = TestOwner, Materials = new List<string> { mFire.Id, mWater.Id }, ResultSpellId = infComp.Id });

				string[] topFactions = MagicFactionEnergy.ResolveEnergyFactions(topF);
				bool resolveOk = topFactions.Length == 3 && topFactions.Contains("fire") && topFactions.Contains("water") && topFactions.Contains("earth");
				Dictionary<string, float> topGain = MagicFactionEnergy.ComputeKillRewards(new List<SpellDefinition> { topF });
				Dictionary<string, float> dupGain = MagicFactionEnergy.ComputeKillRewards(new List<SpellDefinition> { dupF });
				Dictionary<string, float> infGain = MagicFactionEnergy.ComputeKillRewards(new List<SpellDefinition> { infComp });
				object zFusion = MagicSelfTest.AddZombie(board, 500, 3, 420f, 240f, 9603);
				ZombieSpellRollModule.AttachSpellsToZombie(board, zFusion, new List<SpellDefinition> { topF });
				float fBefore = MagicFactionEnergy.GetEnergy(board, "fire"), wBefore = MagicFactionEnergy.GetEnergy(board, "water"), eBefore = MagicFactionEnergy.GetEnergy(board, "earth");
				Dictionary<string, float> actualGain = MagicFactionEnergy.NotifyZombieDied(board, zFusion);
				MagicSelfTest.Check("FE03 comprehensive energy recurses leaf factions, uses inferred Power for unset result ((1+1)×1=2, no ceil -> fire/water 2) and explicit Power otherwise",
					resolveOk && topGain.Count == 3 && Near(topGain["fire"], 2.4f) && Near(topGain["water"], 2.4f) && Near(topGain["earth"], 2.4f)
					&& dupGain.Count == 1 && Near(dupGain["fire"], 1.5f)
					&& infGain.Count == 2 && Near(infGain["fire"], 2f) && Near(infGain["water"], 2f)
					&& actualGain.Count == 3 && Near(MagicFactionEnergy.GetEnergy(board, "fire"), fBefore + 2.4f) && Near(MagicFactionEnergy.GetEnergy(board, "water"), wBefore + 2.4f) && Near(MagicFactionEnergy.GetEnergy(board, "earth"), eBefore + 2.4f));

				// ---- FE04 关卡内保存（Board KV 随关卡存档 MOD 段二进制落盘/恢复、LevelStarted 清零、LevelLoaded 恢复），绝不写 Profile 档案 ----
				MagicFactionEnergy.AddEnergy(board, "thunder", 3.75f);
				float thunderExpected = MagicFactionEnergy.AddEnergy(board, "thunder", 1.0f); // 4.75
				float waterBeforeSpend = MagicFactionEnergy.GetEnergy(board, "water");
				bool spendOk = MagicFactionEnergy.TrySpendEnergy(board, "water", 0.5f) && Near(MagicFactionEnergy.GetEnergy(board, "water"), waterBeforeSpend - 0.5f)
					&& !MagicFactionEnergy.TrySpendEnergy(board, "water", 999999f) && Near(MagicFactionEnergy.GetEnergy(board, "water"), waterBeforeSpend - 0.5f);
				float waterExpected = MagicFactionEnergy.GetEnergy(board, "water");
				string kvJson = ModSaveApi.GetBoardData(board, "magic_edition", MagicFactionEnergy.BoardSaveKey);

				// 真实二进制 MOD 存档段 WriteSection -> ReadSection -> ApplyLoaded 到新棋盘，再触发 LevelLoaded 自动恢复
				object srcLawn = board, dstLawn = dstBoard; // Board 为宿主 internal 类型，全程用 object 反射调用
				MethodInfo raiseLoaded = typeof(ModLevelEventApi).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "RaiseLevelLoaded" && m.GetParameters().Length == 1);
				MethodInfo raiseStarted = typeof(ModLevelEventApi).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "RaiseLevelStarted" && m.GetParameters().Length == 1);
				Type tPersist = typeof(ModSaveApi).Assembly.GetType("Lawn.Modding.ModSavePersistence", true);
				MethodInfo mWrite = tPersist.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "WriteSection" && m.GetParameters().Length == 2);
				MethodInfo mRead = tPersist.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "ReadSection" && m.GetParameters().Length == 1);
				MethodInfo mApply = tPersist.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == "ApplyLoaded" && m.GetParameters().Length == 2);
				bool sectionOk = mWrite != null && mRead != null && mApply != null && raiseLoaded != null && raiseStarted != null;
				float restoredThunder = -1f, restoredWater = -1f, afterRestartThunder = -1f, srcStillThunder = -1f;
				if (sectionOk)
				{
					Sexy.Buffer saveBuf = new Sexy.Buffer();
					saveBuf.WriteLong(0x309);
					mWrite.Invoke(null, new object[] { saveBuf, srcLawn });
					saveBuf.SeekFront();
					saveBuf.ReadLong(); // 跳过前缀 0x309
					object loadedData = mRead.Invoke(null, new object[] { saveBuf });
					mApply.Invoke(null, new object[] { dstLawn, loadedData });
					raiseLoaded.Invoke(null, new object[] { dstLawn }); // 走真实 LevelLoaded 事件恢复本关能量
					restoredThunder = MagicFactionEnergy.GetEnergy(dstBoard, "thunder");
					restoredWater = MagicFactionEnergy.GetEnergy(dstBoard, "water");
					raiseStarted.Invoke(null, new object[] { dstLawn }); // 新开一关清零，不影响原棋盘
					afterRestartThunder = MagicFactionEnergy.GetEnergy(dstBoard, "thunder");
					srcStillThunder = MagicFactionEnergy.GetEnergy(board, "thunder");
				}

				// 确认玩家档案目录不产生能量文件，Profile 存档内容也不包含能量字段
				MagicProfileStore.Save();
				string profilePath = MagicProfileStore.PathInUse;
				string profileDir = Path.GetDirectoryName(profilePath);
				string legacyFile = Path.Combine(profileDir ?? string.Empty, "magic_faction_energy.json");
				string profileText = File.Exists(profilePath) ? File.ReadAllText(profilePath) : string.Empty;
				bool legacyUnchanged = hadLegacyFile ? (File.Exists(legacyFile) && File.ReadAllBytes(legacyFile).SequenceEqual(legacyBytesBefore)) : !File.Exists(legacyFile);
				bool archiveClean = legacyUnchanged && profileText.IndexOf("energies", StringComparison.OrdinalIgnoreCase) < 0 && profileText.IndexOf("faction_energy", StringComparison.OrdinalIgnoreCase) < 0;

				MagicSelfTest.Check("FE04 energy saves inside level (Board KV binary section roundtrip + LevelLoaded restore, LevelStarted resets), never into profile archive [kv=" + (!string.IsNullOrEmpty(kvJson)) + " restored=" + restoredThunder + " afterRestart=" + afterRestartThunder + " archiveClean=" + archiveClean + "]",
					spendOk && !string.IsNullOrEmpty(kvJson) && sectionOk
					&& Near(restoredThunder, thunderExpected) && Near(restoredWater, waterExpected)
					&& Near(afterRestartThunder, 0f) && Near(srcStillThunder, thunderExpected)
					&& archiveClean);
			}
			finally
			{
				try { SpellSchoolRegistry.Unregister("energy_test_extra_school"); } catch { }
				try { SpellFusion.RemoveRecipesByOwner(TestOwner); } catch { }
				try { MagicSpellCatalog.RemoveByOwner(TestOwner); } catch { }
				try { ZombieSpellRollModule.ClearBoard(board); } catch { }
				try { MagicFactionEnergy.ResetEnergy(board); MagicFactionEnergy.ResetEnergy(dstBoard); MagicFactionEnergy.SetActiveBoard(null); } catch { }
			}
		}
	}
}
