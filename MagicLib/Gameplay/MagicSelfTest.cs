using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Lawn.Modding;
using MagicEdition.Spells;
using MagicEdition.Tests;
using Newtonsoft.Json.Linq;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>魔法版无头自检：数据/公式/查询/拦截器/四轴生命周期/反应/自动施法/存档快照/进度存档。</summary>
	public static class MagicSelfTest
	{
		private static int sPass, sFail, sSkipped;
		private static readonly List<string> sFailures = new List<string>();
		private static readonly StringBuilder sLog = new StringBuilder();
		private static Type sBoardT, sZombieT, sPlantT, sProjectileT, sAppT;
		private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		private static readonly List<KeyValuePair<string, Action>> sExternalSuites = new List<KeyValuePair<string, Action>>();

		/// <summary>允许改版核心（内容侧）把自检用例并入统一报告：在 RunAndWrite 之前调用，RunAndWrite 会在主用例之后执行并清空。</summary>
		public static void RegisterExternalSuite(string sectionName, Action body)
		{
			if (string.IsNullOrEmpty(sectionName) || body == null) return;
			sExternalSuites.Add(new KeyValuePair<string, Action>(sectionName, body));
		}

		public static void Check(string name, bool ok)
		{
			if (ok) sPass++;
			else { sFail++; sFailures.Add(name); sLog.AppendLine("FAIL " + name); }
		}
		internal static void Skip(string name)
		{
			sSkipped++;
			sLog.AppendLine("SKIP " + name);
		}
		public static void Section(string name, Action body)
		{
			sLog.AppendLine("== " + name + " ==");
			try { body(); }
			catch (Exception ex) { sFail++; sFailures.Add(name + " threw " + ex.GetType().Name + ": " + ex.Message); sLog.AppendLine("FAIL " + name + " EXCEPTION " + ex); }
		}

		private static Type Resolve(string name)
		{
			Type t = Type.GetType(name + ", LAWN", false);
			if (t == null) foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { t = a.GetType(name, false); if (t != null) break; }
			return t ?? throw new TypeLoadException(name);
		}
		private static FieldInfo FindField(Type t, string name)
		{
			for (Type c = t; c != null; c = c.BaseType) { FieldInfo f = c.GetField(name, Flags); if (f != null) return f; }
			return null;
		}
		internal static void Set(object o, string name, object v)
		{
			FieldInfo f = FindField(o.GetType(), name);
			if (f != null) { f.SetValue(o, v); return; }
			PropertyInfo p = o.GetType().GetProperty(name, Flags);
			if (p != null && p.CanWrite) { p.SetValue(o, v); return; }
			throw new MissingMemberException(o.GetType().Name, name);
		}
		internal static object Get(object o, string name)
		{
			FieldInfo f = FindField(o.GetType(), name);
			if (f != null) return f.GetValue(o);
			PropertyInfo p = o.GetType().GetProperty(name, Flags);
			if (p != null) return p.GetValue(o);
			throw new MissingMemberException(o.GetType().Name, name);
		}
		private static object Native(string name) { return RuntimeHelpers.GetUninitializedObject(Resolve(name)); }
		private static void InitTypes()
		{
			sBoardT = Resolve("Lawn.Board"); sZombieT = Resolve("Lawn.Zombie"); sPlantT = Resolve("Lawn.Plant"); sProjectileT = Resolve("Lawn.Projectile"); sAppT = Resolve("Lawn.LawnApp");
		}
		public static object NewBoard(int sun)
		{
			object b = RuntimeHelpers.GetUninitializedObject(sBoardT);
			// 与真实游戏一致：棋盘逻辑屏偏移 Board.mX=80（设计像素 -> 逻辑虚拟屏 800x480 的换算基准）。
			// 测试坐标约定：逻辑屏(400,200) 对应设计像素(400,200)，保持既有断言数值可读；mY=40 仅用于此换算。
			Set(b, "mX", 80); Set(b, "mY", 40); Set(b, "mWidth", 800); Set(b, "mHeight", 480);
			Set(b, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal));
			Set(b, "mPlants", Activator.CreateInstance(typeof(List<>).MakeGenericType(sPlantT)));
			Set(b, "mZombies", Activator.CreateInstance(typeof(List<>).MakeGenericType(sZombieT)));
			Set(b, "mProjectiles", Activator.CreateInstance(typeof(List<>).MakeGenericType(sProjectileT)));
			Set(b, "mCoins", Activator.CreateInstance(typeof(List<>).MakeGenericType(Resolve("Lawn.Coin"))));
			Set(b, "mLawnMowers", Activator.CreateInstance(typeof(List<>).MakeGenericType(Resolve("Lawn.LawnMower"))));
			Set(b, "mGridItems", Activator.CreateInstance(typeof(List<>).MakeGenericType(Resolve("Lawn.GridItem"))));
			Set(b, "mModGridItems", new List<ModGridItem>()); Set(b, "mModCoins", new List<ModCoin>());
			Set(b, "mModGridCellAttributes", new Dictionary<int, int[,]>()); Set(b, "mModGridRowAttributes", new Dictionary<int, int[]>());
			Set(b, "mSunMoney", sun); Set(b, "mCurrentWave", 1); Set(b, "mLevel", 1);
			Type gt = Resolve("Lawn.GridSquareType");
			Array cells = Array.CreateInstance(gt, 9, 6); object grass = Enum.ToObject(gt, 1);
			for (int x = 0; x < 9; x++) for (int y = 0; y < 6; y++) cells.SetValue(grass, x, y);
			Set(b, "mGridSquareType", cells);
			Type rt = Resolve("Lawn.PlantRowType"); Array rows = Array.CreateInstance(rt, 6); object normal = Enum.ToObject(rt, 1);
			for (int y = 0; y < 6; y++) rows.SetValue(normal, y);
			Set(b, "mPlantRow", rows); Set(b, "mBackground", Enum.ToObject(Resolve("Lawn.BackgroundType"), 0));
			object app = RuntimeHelpers.GetUninitializedObject(sAppT); Set(b, "mApp", app);
			try { Set(app, "mBoard", b); } catch { }
			return b;
		}
		public static object AddZombie(object board, int hp, int row, float x, float y, int saveId)
		{
			object z = RuntimeHelpers.GetUninitializedObject(sZombieT);
			sFixtureZombies?.Add(z, null);
			Set(z, "mDead", false); Set(z, "mBodyHealth", hp); Set(z, "mBodyMaxHealth", hp); Set(z, "mRow", row); Set(z, "mPosX", x); Set(z, "mPosY", y); Set(z, "mVelX", 0f);
			Set(z, "mZombieType", Enum.Parse(Resolve("Lawn.ZombieType"), "ZOMBIE_NORMAL")); Set(z, "mZombiePhase", Enum.Parse(Resolve("Lawn.ZombiePhase"), "PHASE_ZOMBIE_NORMAL"));
			Set(z, "mHasHead", false); Set(z, "mHasArm", false); Set(z, "mChilledCounter", 0); Set(z, "mModZombieDefId", 0); Set(z, "mModProjectileType", -1);
			Set(z, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)); try { Set(z, "mBoard", board); } catch { } Set(z, "ModSaveId", saveId);
			((IList)Get(board, "mZombies")).Add(z); return z;
		}
		internal static object AddPlant(object board, int hp, int row, int col, float x, float y, int saveId)
		{
			object p = RuntimeHelpers.GetUninitializedObject(sPlantT);
			Set(p, "mDead", false); Set(p, "mPlantHealth", hp); Set(p, "mPlantMaxHealth", hp); Set(p, "mRow", row); Set(p, "mPlantCol", col); Set(p, "mX", (int)x); Set(p, "mY", (int)y);
			Set(p, "mSeedType", Enum.Parse(Resolve("Lawn.SeedType"), "SEED_SUNFLOWER")); Set(p, "mModFormIndex", 0); Set(p, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal));
			try { Set(p, "mBoard", board); } catch { } Set(p, "ModSaveId", saveId); ((IList)Get(board, "mPlants")).Add(p); return p;
		}
		internal static object AddProjectile(object board, int row, float x, float y, int saveId)
		{
			object pr = RuntimeHelpers.GetUninitializedObject(sProjectileT);
			Set(pr, "mDead", false); Set(pr, "mRow", row); Set(pr, "mPosX", x); Set(pr, "mPosY", y); Set(pr, "mProjectileType", Enum.Parse(Resolve("Lawn.ProjectileType"), "PROJECTILE_ZOMBIE_PEA"));
			Set(pr, "mModData", new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)); try { Set(pr, "mBoard", board); } catch { } Set(pr, "ModSaveId", saveId); ((IList)Get(board, "mProjectiles")).Add(pr); return pr;
		}
		private static int HP(object z) { return (int)Get(z, "mBodyHealth"); }
		private static int PHP(object p) { return (int)Get(p, "mPlantHealth"); }
		private static SpellAimPoint Aim(float x, float y, int row = 1, int col = 3) { return new SpellAimPoint { Valid = true, Row = row, Col = col, X = x, Y = y }; }
		internal static void SetSun(object b, int n) { ModDebugApi.SetSun(b, n); }
		private static int CellX(object b, int col, int row) { return ModNativeWorldApi.GridToPixelX(b, col, row); }
		private static int CellY(object b, int col, int row) { return ModNativeWorldApi.GridToPixelY(b, col, row); }

		// 数值用例使用固定基础伤害。只对本次自检创建的僵尸隔离第三方 Prefix 的数值改写。
		// 保留回调、取消、标记、原生结算与魔法自己的伤害事件。联动检查则走完整宿主管线。
		private static Dictionary<object, int?> sFixtureZombies;
		private static void CaptureDamage(object __instance, int __0)
		{
			if (sFixtureZombies?.ContainsKey(__instance) == true) sFixtureZombies[__instance] = __0;
		}
		private static void RestoreDamage(ModTakeDamageArgs args)
		{
			if (sFixtureZombies.TryGetValue(args.Zombie, out int? requested) && requested.HasValue)
			{
				args.Damage = requested.Value;
				sFixtureZombies[args.Zombie] = null;
			}
		}

		private static int HostDamage(bool spell)
		{
			object board = NewBoard(0);
			object zombie = AddZombie(board, 1000, 1, 400, 200, 1);
			try
			{
				if (spell)
				{
					var def = new SpellDefinition {
						Id = "reaction:damage_probe", Targeting = SpellTargetingMode.Entity, Cost = new NoneCost(),
						Query = new NearestQuery(1) { Of = EntityQuery.OfKind(SpellEntityKind.Zombie) },
						Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant }, Effect = new DamageEffect(10)
					};
					if (!SpellSystem.Cast(board, def, null, Aim(400, 200))) throw new InvalidOperationException("damage probe failed");
				}
				else ModZombieDamageApi.Damage(zombie, 10, ModZombieDamageKind.Special);
				return 1000 - HP(zombie);
			}
			finally { SpellSystem.ClearBoard(board); }
		}

		private static void RunSuites()
		{
			if (ModHooks.GetHandlerCount(ModHookNames.ZombieTakeDamage, true) == 0)
			{
				RunFixedDamageTests();
				return;
			}
			int before = HostDamage(false);
			var takeDamage = sZombieT.GetMethod("TakeDamage", new[] { typeof(int), typeof(uint) });
			var scope = new Harmony("magic_edition.selftest.damage");
			try
			{
				scope.Patch(takeDamage, prefix: new HarmonyMethod(typeof(MagicSelfTest), nameof(CaptureDamage)));
				sFixtureZombies = new Dictionary<object, int?>();
				sLog.AppendLine("Fixed-damage tests isolate external damage multipliers on fixture zombies only.");
				using (ModHooks.AddPrefix<ModTakeDamageArgs>(ModHookNames.ZombieTakeDamage, RestoreDamage))
					RunFixedDamageTests();
			}
			finally
			{
				sFixtureZombies = null;
				scope.Unpatch(takeDamage, HarmonyPatchType.Prefix, scope.Id);
			}
			int after = HostDamage(false), spell = HostDamage(true);
			sLog.AppendLine($"External damage integration (base 10): host before={before}, host after={after}, spell={spell}");
			Check("external modifiers preserved for host and spells", before > 0 && before == after && spell == after);
		}

		private static void RunFixedDamageTests()
		{
			ContentTests(); FormulaStatResourceTests(); QueryTests(); CastInterceptorTests(); FireballReactionTests(); PoisonTests(); SummonTests(); TrapTests();
			MeteorTests(); CurseTests(); ChainTests(); CoinWeatherTests(); ObstacleTests(); ChargedTests(); AutoCastPolicyTests();
			MagicSelfTestUi.CodeSpellTests(); MagicSelfTestUi.AuditTests(); MagicSelfTestUi.GoalRoundTests(); MagicSelfTestUi.BindingTests();
			MagicSelfTestUi.ProfileTests(); MagicFusionRollSelfTest.Run(); SnapshotTests(); PendingQueueTests(); ModConfigAndRenderOrderTests();
			MagicSelfTestUi.UITests();
			ZombieStarRenderTests();
			Section("profile regression", MagicProfileRegressionTests.Run);
			Section("cast regression", MagicCastRegressionTests.Run);
			Section("board and scheduling regression", MagicRuntimeRegressionTests.Run);
			Section("cross-module regression", MagicIntegrationRegressionTests.Run);
		}

		public static bool RunAndWrite(string directory)
		{
			sPass = 0; sFail = 0; sSkipped = 0; sFailures.Clear(); sLog.Clear();
			try
			{
				InitTypes();
				MagicEdition.Tests.ExampleFixtures.Register();
				MagicProfileStore.UsePathForTests(Path.Combine(Path.GetTempPath(), "magic_selftest_profile_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json"));
				RunSuites();
				KeyValuePair<string, Action>[] extra = sExternalSuites.ToArray();
				sExternalSuites.Clear();
				foreach (KeyValuePair<string, Action> kv in extra) Section(kv.Key, kv.Value);
			}
			catch (Exception ex) { sFail++; sFailures.Add("fatal " + ex.GetType().Name + ": " + ex.Message); sLog.AppendLine("FATAL " + ex); }
			string dir = string.IsNullOrEmpty(directory) ? AppDomain.CurrentDomain.BaseDirectory : directory;
			string summary = "MagicEdition Selftest: " + sPass + " passed, " + sFail + " failed, " + sSkipped + " skipped" + (sFail > 0 ? " | " + string.Join("; ", sFailures.Take(15)) : " | PASS");
			sLog.AppendLine(summary);
			try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "magic_selftest_report.txt"), sLog.ToString(), new UTF8Encoding(false)); }
			catch (Exception ex) { SpellLogger.Warn("Cannot write self-test report: " + ex.Message); return false; }
			try { Console.WriteLine("[magic_selftest] " + summary); } catch { }
			return sFail == 0;
		}

		private static void ContentTests()
		{
			Section("content/catalog", delegate
			{
				MagicLoadReport r = MagicContent.LoadReport;
				Check("A01 spells.json zero errors", r != null && r.Errors.Count == 0);
				Check("A02 content counts 1/6/3/18", r.Resources == 1 && r.Statuses == 6 && r.Reactions == 3 && r.Spells == 18);
				string[] required = { "fireball", "poison_mist", "ice_wall", "thorn_trap", "meteor", "summon_circle", "sun_rain", "blood_sacrifice", "curse", "lightning_chain", "spell_drain", "transmute", "purify" };
				foreach (string id in required) Check("A03 sample present " + id, MagicSpellCatalog.Get("magic_edition:" + id) != null);
				SpellDefinition[] all = MagicSpellCatalog.All();
				SpellDefinition[] dataDriven = all.Where(d => d.IsDataDriven).ToArray();
				Check("A04 visible spells=16 (2 hidden helpers)", dataDriven.Count(d => !d.HiddenFromBook) == 16);
				Check("A05 effects/lifecycle/owner/data-driven", dataDriven.All(d => d.Effect != null && d.Lifecycle != null && d.OwnerId == MagicContent.Owner && d.IsDataDriven && !string.IsNullOrEmpty(d.SourceJson)));
				Check("A06 visible names/descriptions localized", dataDriven.Where(d => !d.HiddenFromBook).All(d => !d.Name.StartsWith("spell.") && !d.Description.StartsWith("spell.") && d.Description.Length > 8));
				Check("A07 spell level/upgrade fields removed (no MaxLevel/AutoCastLevel/SpellCast.Level; formula level var unbound)", typeof(SpellDefinition).GetField("MaxLevel") == null && typeof(SpellDefinition).GetField("AutoCastLevel") == null && typeof(SpellDefinition).GetProperty("UpgradeAttributeIds") == null && typeof(SpellCast).GetField("Level") == null && SpellFormula.Evaluate("2 * level", new SpellFormulaContext()) == 0f);
				Check("A08 statuses/reactions/custom content registered", ModStatusRegistry.GetStatusDefinition("magic_edition:burn") != null && ModStatusRegistry.GetStatusDefinition("magic_edition:cursed") != null && ReactionRegistry.GetRules().Length >= 3 && ExampleFixtures.MageSunflowerSeedType >= 100 && ModGridItemApi.GetGridItemDefinition("magic_edition:ice_wall") != null && ModGridItemApi.GetGridItemDefinition("magic_edition:portal_tombstone") != null && ModCoinApi.GetCoinDefinition("magic_edition:sun_drop") != null && ModContentRegistry.GetZombieArchetypeId("magic_edition:summoned_zombie") > 0);
				SpellDefinition fb = MagicSpellCatalog.Get("magic_edition:fireball");
				Check("A09 fireball doc spec", fb.Targeting == SpellTargetingMode.PointAndEntity && fb.Lifecycle.Mode == SpellLifecycleMode.Delayed && fb.Lifecycle.DelayedTicks == 20 && fb.CooldownTicks == 120 && fb.Query is SpatialQuery);
				Check("A10 future schema rejected", MagicContentLoader.LoadJson("{\"schemaVersion\":99,\"spells\":[]}", "t").Errors.Count > 0);
				MagicLoadReport old = MagicContentLoader.LoadJson("{\"spells\":[{\"id\":\"legacy\",\"targetingMode\":\"point\",\"effects\":[{\"op\":\"damage\",\"amount\":\"5\"}]}]}", "old");
				Check("A11 schema v0 migration loads", old.Errors.Count == 0 && MagicSpellCatalog.Get("legacy") != null);
				MagicSpellCatalog.RemoveByOwner(MagicContent.Owner);
				ExampleFixtures.Register();
				Check("A12 catalog reload clean", MagicContent.LoadReport.Errors.Count == 0 && MagicSpellCatalog.Get("legacy") == null && MagicSpellCatalog.All().Length == 18);
				// A13 重进游戏/重载清理后仍能按本地化目录（Mods/魔法版 对应 mod.json id=magic_edition）重新解析并注册冰墙贴图。
				Type guardType = typeof(ModArtRegistry).Assembly.GetType("Lawn.Modding.ModResourceGuard");
				MethodInfo resolveDir = guardType != null ? guardType.GetMethod("ResolveModDirectory", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				string resolvedDir = resolveDir != null ? resolveDir.Invoke(null, new object[] { MagicContent.Owner }) as string : null;
				string expectedDir = Path.GetFullPath(MagicContent.ModDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
				string actualDir = string.IsNullOrEmpty(resolvedDir) ? string.Empty : Path.GetFullPath(resolvedDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
				ModArtRegistry.RemoveArtsByOwner(MagicContent.Owner);
				bool artRemoved = ModArtRegistry.GetArtById(ExampleFixtures.IceWallArtId) == null;
				ExampleFixtures.Register();
				ModArtDefinition reArt = ModArtRegistry.GetArtById(ExampleFixtures.IceWallArtId);
				string iceWallFile = Path.Combine(MagicContent.ModDirectory, "art", "images", "ice_wall.png");
				Check("A13 ice wall art resolves localized MOD dir and re-registers after unload [dir=" + resolvedDir + "]", artRemoved && reArt != null && reArt.OwnerId == MagicContent.Owner && reArt.Path == "ice_wall.png" && File.Exists(iceWallFile) && string.Equals(actualDir, expectedDir, StringComparison.OrdinalIgnoreCase));
			});
		}

		private static void FormulaStatResourceTests()
		{
			Section("formula/stat/resource", delegate
			{
				SpellFormulaContext c = new SpellFormulaContext();
				Check("B01 arithmetic precedence", Math.Abs(SpellFormula.Evaluate("2 + 3 * 4", c) - 14f) < 0.001f && Math.Abs(SpellFormula.Evaluate("(2 + 3) * 4", c) - 20f) < 0.001f);
				Check("B02 builtin funcs", Math.Abs(SpellFormula.Evaluate("max(3,7)-min(2,5)+round(2.6)+clamp(10,0,5)", c) - 13f) < 0.001f && Math.Abs(SpellFormula.Evaluate("2^3", c) - 8f) < 0.001f);
				float v; Check("B03 malformed/empty/injection/zero-division safe", !SpellFormula.TryEvaluate("1 +", c, out v) && !SpellFormula.TryEvaluate("", c, out v) && !SpellFormula.TryEvaluate("System.IO.File.ReadAllText('x')", c, out v) && SpellFormula.TryEvaluate("1/0", c, out v) && v == 0f);
				SpellDefinition fd = new SpellDefinition { Id = "magic_edition:fake" };
				SpellCast fc = new SpellCast { Definition = fd };
				SpellContext sc = new SpellContext { Cast = fc };
				Check("B04 spell-owned formula (no global attributes / no level)", Math.Abs(SpellFormula.Evaluate("20 * (1 + 0.25 * 2)", new SpellFormulaContext { Spell = sc }) - 30f) < 0.001f && !SpellFormula.TryEvaluate("attr('damage_bonus')", new SpellFormulaContext { Spell = sc }, out float removedAttr));
				StatSystem.AddModifier("spell_power", StatOp.Add, 0.2f, "selftest_src"); StatSystem.AddModifier("spell_power", StatOp.Multiply, 0.5f, "selftest_src");
				Check("B05 StatSystem layered formula (base+flat)*(1+pct)", Math.Abs(StatSystem.Compute("spell_power", 10f) - 15.3f) < 0.001f && Math.Abs(SpellFormula.Evaluate("stat('spell_power') * 100", new SpellFormulaContext { Spell = new SpellContext { Cast = new SpellCast { Definition = new SpellDefinition() } } }) - 30f) < 0.001f);
				Check("B06 RemoveBySource restores", StatSystem.RemoveBySource("selftest_src") == 2 && Math.Abs(StatSystem.Compute("spell_power", 10f) - 10f) < 0.001f);
				ModStatDefinition sd = StatSystem.RegisterStat(new ModStatDefinition { Id = "selftest_stat_base", BaseValue = 5f, Name = "测试基础" });
				StatSystem.AddModifier("selftest_stat_base", StatOp.Override, 9f, "selftest_override", 1);
				Check("B07 Override priority", Math.Abs(StatSystem.Compute("selftest_stat_base", 0f) - 9f) < 0.001f); StatSystem.RemoveBySource("selftest_override");
				ModResourceDefinition rd = ResourceRegistry.Register(new ModResourceDefinition { Id = "selftest_energy", Name = "测试能量", MaxValue = 20, InitialValue = 8, RegenPerTick = 2, RegenIntervalTicks = 1, PersistAcrossLevels = true });
				object b = NewBoard(100);
				Check("B08 resource namespacing/initial", rd.Id == "magic_edition:selftest_energy" && ResourceRegistry.Get(b, rd.Id) == 8);
				Check("B09 resource add/spend/clamp", ResourceRegistry.Add(b, rd.Id, 5) == 5 && ResourceRegistry.Get(b, rd.Id) == 13 && ResourceRegistry.TrySpend(b, rd.Id, 10) && ResourceRegistry.Get(b, rd.Id) == 3 && !ResourceRegistry.TrySpend(b, rd.Id, 99));
				ResourceRegistry.Tick(b, 100); ResourceRegistry.Tick(b, 101);
				Check("B10 resource regen by tick", ResourceRegistry.Get(b, rd.Id) == 5);
				Check("B11 builtin mana persistent/regen config", ResourceRegistry.Get("mana") != null && ResourceRegistry.Get("mana").MaxValue == 100 && ResourceRegistry.Get("mana").PersistAcrossLevels && ResourceRegistry.Get("mana").RegenIntervalTicks == 5);
				object b2 = NewBoard(100); ResourceRegistry.RestoreValue(b2, rd.Id, 10); object z = AddZombie(b2, 500, 1, 400, 200, 901);
				SpellDefinition bolt = new SpellDefinition
				{
					Id = "magic_edition:selftest_bolt", OwnerId = MagicContent.Owner, Name = "测试奥术箭", School = SpellSchoolKind.Arcane, Targeting = SpellTargetingMode.Entity,
					Query = new NearestQuery(1) { Of = EntityQuery.OfKind(SpellEntityKind.Zombie) }, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Location },
					Cost = new DiscountedCost(new EnergyCost(rd.Id, 5)), CooldownTicks = 5,
					Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new DamageNode { Amount = "20 * (1 + 0.5)", Target = "query_result" } }))
				};
				MagicSpellCatalog.Register(bolt); SpellCast cast;
				bool ok = SpellSystem.TryCast(b2, bolt, new NullCaster(), Aim(400, 200), null, out cast);
				Check("B12 third-party attr+resource+formula spell", ok && HP(z) == 470 && ResourceRegistry.Get(b2, rd.Id) == 5 && !SpellSystem.Cast(b2, bolt, new NullCaster(), Aim(400, 200)));
				SpellSystem.ClearBoard(b2);
				MagicProfileStore.SyncPersistentResources(b2);
				Check("B13 persistent resource mirror synced", MagicProfileStore.Current.PersistentResources[rd.Id] == 5);
			});
		}

		private static void QueryTests()
		{
			Section("query", delegate
			{
				object b = NewBoard(300); AddPlant(b, 300, 0, 1, 220, 100, 301); AddZombie(b, 500, 1, 400, 200, 302); AddZombie(b, 500, 1, 440, 200, 303); AddZombie(b, 500, 2, 600, 300, 304);
				SpellBoard sb = new SpellBoard(b); SpellCast qc = new SpellCast { Aim = Aim(400, 200), BoardObject = b };
				EntityQuery zq = EntityQuery.OfKind(SpellEntityKind.Zombie); Check("C01 EntityQuery", zq.Resolve(sb, qc).Count() == 3);
				SpatialQuery circle = new SpatialQuery { Shape = SpellAreaShape.Circle, Radius = 80, Ref = "aim", Of = zq };
				Check("C02 Spatial circle", circle.Resolve(sb, qc).Count() == 2);
				AndQuery and = new AndQuery(zq, circle); OrQuery or = new OrQuery(EntityQuery.OfKind(SpellEntityKind.Plant), zq); NotQuery not = new NotQuery(EntityQuery.OfKind(SpellEntityKind.Plant));
				Check("C03 And/Or/Not", and.Resolve(sb, qc).Count() == 2 && or.Resolve(sb, qc).Count() == 4 && not.Resolve(sb, qc).Count() == 3);
				NearestQuery near = new NearestQuery(2) { Of = zq, Ref = "aim" }; List<SpellTarget> nr = near.Resolve(sb, qc).ToList();
				Check("C04 NearestQuery order", nr.Count == 2 && Math.Abs(nr[0].X - ModNativeWorldApi.DesignToScreenX(b, 400f)) < 1f && Math.Abs(nr[1].X - ModNativeWorldApi.DesignToScreenX(b, 440f)) < 1f && nr[0].X < nr[1].X);
				RandomQuery rq = new RandomQuery(2) { Of = zq }; SpellCast rc1 = new SpellCast(); rc1.Variables["rngSeed"] = 7; SpellCast rc2 = new SpellCast(); rc2.Variables["rngSeed"] = 7;
				Check("C05 RandomQuery deterministic per seed", rq.Resolve(sb, rc1).Select(t => t.X).SequenceEqual(rq.Resolve(sb, rc2).Select(t => t.X)));
				foreach (SpellQuery q in new SpellQuery[] { zq, circle, and, or, not, near, rq })
				{
					string js = q.ToJsonString(); SpellQuery back = SpellQuery.Parse(js);
					Check("C06 JSON roundtrip " + q.GetType().Name, JToken.DeepEquals(q.ToJson(), back.ToJson()) && JToken.DeepEquals(JToken.Parse(js), back.ToJson()));
				}
				SpellDefinition fb = MagicSpellCatalog.Get("magic_edition:fireball"); SpatialQuery fbq = fb.Query as SpatialQuery;
				Check("C07 compact withinRadiusOf -> spatial circle", fbq != null && fbq.Shape == SpellAreaShape.Circle && Math.Abs(fbq.Radius - 90f) < 0.01f && fbq.Resolve(sb, qc).Count() == 2);
				bool threw = false; try { SpellQuery.Parse("{\"type\":\"and\",\"queries\":\"oops\"}"); } catch { threw = true; }
				Check("C08 malformed query throws cleanly", threw);
				AreaSelector row = AreaSelector.RowAt(1); NearestNSelector ns = new NearestNSelector(1, zq.AsSelector());
				Check("C09 Area/Nearest selectors", row.Resolve(b, qc).Count == 2 && ns.Resolve(b, qc).Count == 1 && Math.Abs(ns.Resolve(b, qc)[0].X - 400f) < 0.1f);
				ChainSelector chain = new ChainSelector(4, 200f); List<SpellTarget> cr = chain.Resolve(b, new SpellCast { Aim = Aim(400, 200), Targets = new List<SpellTarget> { sb.GetZombies()[0] } });
				Check("C10 chain selector visits 3, visited prevents cycles", cr.Count == 3 && cr.Select(t => t.Zombie.Zombie).Distinct().Count() == 3);
				EntityQuery fq = EntityQuery.FromObject(JObject.Parse("{\"type\":\"zombie\",\"minHealthPercent\":0.8,\"statusId\":\"magic_edition:burn\"}"));
				Check("C11 entity health/status filters", !fq.Matches(sb.GetZombies()[0]));

				// 范围施加必须以图像/原版碰撞箱为依据：僵尸锚点在圆外但碰撞箱已入圈 -> 命中；锚点在圆内但碰撞箱完全在圈外 -> 不命中。
				object bv = NewBoard(300);
				object va = AddZombie(bv, 500, 1, 300, 200, 901); // 锚点在圆心左侧 80 屏幕外，碰撞箱右缘已入圈
				object vb2 = AddZombie(bv, 500, 1, 445, 235, 902); // 锚点在圆内，碰撞箱整体在圆外
				SpellBoard sbv = new SpellBoard(bv); SpellCast qcv = new SpellCast { Aim = Aim(400, 200), BoardObject = bv };
				SpatialQuery visCircle = new SpatialQuery { Shape = SpellAreaShape.Circle, Radius = 80, Ref = "aim", Of = EntityQuery.OfKind(SpellEntityKind.Zombie) };
				List<SpellTarget> visHits = visCircle.Resolve(sbv, qcv).ToList();
				List<SpellTarget> areaHits = AreaSelector.Circle(80f).Resolve(bv, qcv);
				SpellTarget ta = sbv.GetZombies()[0], tb = sbv.GetZombies()[1];
				float rScreen = ModNativeWorldApi.DesignToScreenLength(bv, 80f);
				bool anchorVsBoxSetup = ta.VisualBounds.DistanceTo(400f, 200f) <= rScreen && Math.Sqrt((ta.X - 400f) * (ta.X - 400f) + (ta.Y - 200f) * (ta.Y - 200f)) > rScreen
					&& tb.VisualBounds.DistanceTo(400f, 200f) > rScreen && Math.Sqrt((tb.X - 400f) * (tb.X - 400f) + (tb.Y - 200f) * (tb.Y - 200f)) <= rScreen;
				Check("C12 circle hit driven by image/hitbox, not anchor", anchorVsBoxSetup
					&& visHits.Count == 1 && visHits[0].Zombie.Zombie == va
					&& areaHits.Count == 1 && areaHits[0].Zombie.Zombie == va);
			});
		}

		private static void CastInterceptorTests()
		{
			Section("cast/cost/interceptor", delegate
			{
				object b = NewBoard(100); object z = AddZombie(b, 500, 1, 400, 200, 401);
				SpellDefinition strike = new SpellDefinition
				{
					Id = "magic_edition:selftest_strike", OwnerId = MagicContent.Owner, Name = "测试打击", Targeting = SpellTargetingMode.Entity,
					Query = new NearestQuery(1) { Of = EntityQuery.OfKind(SpellEntityKind.Zombie) }, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant },
					Cost = new DiscountedCost(new SunCost(20)), CooldownTicks = 10,
					Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new DamageNode { Amount = "30", Target = "query_result" } }))
				};
				MagicSpellCatalog.Register(strike);
				int started = 0, completed = 0, applied = 0;
				EventHandler<SpellCastEventArgs> hs = delegate(object o, SpellCastEventArgs e) { if (e.Cast.Definition == strike) started++; };
				EventHandler<SpellCastEventArgs> hc = delegate(object o, SpellCastEventArgs e) { if (e.Cast.Definition == strike) completed++; };
				EventHandler<SpellEffectAppliedEventArgs> ha = delegate(object o, SpellEffectAppliedEventArgs e) { if (e.Cast.Definition == strike) applied++; };
				SpellSystem.SpellCastStarted += hs; SpellSystem.SpellCastCompleted += hc; SpellSystem.SpellEffectApplied += ha;
				SpellCast c1; bool ok1 = SpellSystem.TryCast(b, strike, new NullCaster(), Aim(400, 200), null, out c1);
				Check("D01 instant cast/damage/sun/events", ok1 && HP(z) == 470 && ModSceneQuery.Sun(b) == 80 && started == 1 && completed == 1 && applied == 1);
				Check("D02 cooldown blocks second cast without cost/events", !SpellSystem.Cast(b, strike, new NullCaster(), Aim(400, 200)) && ModSceneQuery.Sun(b) == 80 && HP(z) == 470 && started == 1);
				SpellSystem.Tick(b, 10);
				Check("D03 cooldown expires on tick", SpellSystem.GetCooldownRemainingFor(b, strike) == 0);
				List<string> order = new List<string>();
				IDisposable dA = SpellInterceptorPipeline.Register(SpellInterceptorStage.PreCast, p => { if (p.Cast.Definition == strike) order.Add("A"); }, 10);
				IDisposable dB = SpellInterceptorPipeline.Register(SpellInterceptorStage.PreCast, p => { if (p.Cast.Definition == strike) order.Add("B"); }, 5);
				IDisposable dC = SpellInterceptorPipeline.Register(SpellInterceptorStage.PreCast, p => { if (p.Cast.Definition == strike) order.Add("C"); }, 10);
				IDisposable dP = SpellInterceptorPipeline.Register(SpellInterceptorStage.Pay, p => { if (p.Cast.Definition == strike) p.CostWaived = true; }, 0);
				SetSun(b, 0);
				bool okW = SpellSystem.Cast(b, strike, new NullCaster(), Aim(400, 200));
				Check("D04 interceptors priority/order + Pay waiver", okW && order.SequenceEqual(new[] { "B", "A", "C" }) && ModSceneQuery.Sun(b) == 0 && HP(z) == 440);
				dA.Dispose(); dB.Dispose(); dC.Dispose(); dP.Dispose();
				int ix = SpellInterceptorPipeline.IsolatedExceptions;
				IDisposable dThrow = SpellInterceptorPipeline.Register(SpellInterceptorStage.ValidateEffect, p => { if (p.Cast.Definition == strike) throw new InvalidOperationException("boom"); }, 0);
				SetSun(b, 100); SpellSystem.Tick(b, 20);
				bool okI = SpellSystem.Cast(b, strike, new NullCaster(), Aim(400, 200)); dThrow.Dispose();
				Check("D05 interceptor exception isolated, cast continues", okI && SpellInterceptorPipeline.IsolatedExceptions == ix + 1 && HP(z) == 410 && ModSceneQuery.Sun(b) == 80);
				IDisposable dc = SpellInterceptorPipeline.Register(SpellInterceptorStage.PreCast, p => { if (p.Cast.Definition == strike) p.Cancel("policy"); }, 0);
				SpellSystem.Tick(b, 30); SpellCast cCancel; bool canceled = !SpellSystem.TryCast(b, strike, new NullCaster(), Aim(400, 200), null, out cCancel) && ModSceneQuery.Sun(b) == 80 && HP(z) == 410; dc.Dispose();
				Check("D06 PreCast cancel no side effects", canceled);
				SpellSystem.SpellCastStarted -= hs; SpellSystem.SpellCastCompleted -= hc; SpellSystem.SpellEffectApplied -= ha;
				// HealthCost + graph var
				SpellSystem.ClearBoard(b);
				object bb = NewBoard(100); object bp = AddPlant(bb, 300, 1, 1, 220, 200, 411); object bz = AddZombie(bb, 500, 1, 320, 200, 412);
				SpellCaster pc = new EntityCaster { Target = new SpellBoard(bb).GetPlants()[0], ExplicitFaction = SpellFaction.Plant };
				bool bloodOk = SpellSystem.Cast(bb, MagicSpellCatalog.Get("magic_edition:blood_sacrifice"), pc, default(SpellAimPoint));
				Check("D07 HealthCost 20% + damage=paid*2", bloodOk && PHP(bp) == 240 && HP(bz) == 380);
				object bnp = NewBoard(100); object bz2 = AddZombie(bnp, 500, 1, 300, 200, 413); SpellCast bc;
				Check("D08 blood needs living caster", !SpellSystem.TryCast(bnp, MagicSpellCatalog.Get("magic_edition:blood_sacrifice"), new NullCaster(), default(SpellAimPoint), null, out bc) && HP(bz2) == 500);
			});
		}

		private static void FireballReactionTests()
		{
			Section("fireball/reaction", delegate
			{
				object b = NewBoard(600); object z1 = AddZombie(b, 500, 1, 400, 200, 501); object z2 = AddZombie(b, 500, 1, 440, 210, 502); object z3 = AddZombie(b, 500, 2, 650, 300, 503);
				SpellDefinition fb = MagicSpellCatalog.Get("magic_edition:fireball"); SpellCast cast; bool ok = SpellSystem.TryCast(b, fb, new NullCaster(), Aim(400, 200), null, out cast);
				Check("E01 fireball delayed active, pay 150/CD120, no instant dmg", ok && cast.State == SpellCastState.Active && ModSceneQuery.Sun(b) == 450 && HP(z1) == 500 && SpellSystem.GetCooldownRemainingFor(b, fb) == 120);
				SpellSystem.Tick(b, 19); Check("E02 not applied before 20t", HP(z1) == 500 && SpellSystem.GetActiveCasts(b).Length == 1);
				SpellSystem.Tick(b, 20);
				Check("E03 delayed AoE: z1/z2 500-60=440, far z3 untouched, expired", HP(z1) == 440 && HP(z2) == 440 && HP(z3) == 500 && SpellSystem.GetActiveCasts(b).Length == 0);
				Check("E04 burn status persisted flag", ModStatusRegistry.HasStatus(z1, "magic_edition:burn") && ModStatusRegistry.GetStatusDefinition("magic_edition:burn").PersistAcrossSave);
				Check("E04b ice bind status persisted flag", ModStatusRegistry.GetStatusDefinition(ExampleFixtures.IceBindStatusId) != null && ModStatusRegistry.GetStatusDefinition(ExampleFixtures.IceBindStatusId).PersistAcrossSave);
				Check("E05 vfx + cooldown remains", SpellSystem.GetVisuals(b).Any(v => v.VfxId == "fx_fireball_impact") && SpellSystem.GetCooldownRemainingFor(b, fb) == 100);
				int rBefore = ReactionRegistry.TotalReactionsTriggered; int sunBefore = ModSceneQuery.Sun(b);
				SpellCast frostCast; SpellDefinition frost = MagicSpellCatalog.Get("magic_edition:frost_nova");
				bool frostOk = SpellSystem.TryCast(b, frost, new NullCaster(), Aim(400, 200), null, out frostCast);
				Check("E06 frost nova own sunFormula: 75*(1-0.15*level1)=63", frostOk && sunBefore - ModSceneQuery.Sun(b) == 63);
				Check("E07 frost + melt reaction dmg to both targets", (440 - HP(z1)) >= 60 && (440 - HP(z2)) >= 60 && ReactionRegistry.TotalReactionsTriggered >= rBefore + 2 && ModStatusRegistry.HasStatus(z1, "magic_edition:frostbite") && HP(z3) == 500);
				GraphEffect ge = fb.Effect as GraphEffect; EffectGraph back = EffectGraph.FromJson(JArray.Parse(ge.Graph.ToJsonString()));
				Check("E08 EffectGraph JSON roundtrip", back.Nodes.Count == ge.Graph.Nodes.Count && back.Nodes.Select(n => n.Op).SequenceEqual(ge.Graph.Nodes.Select(n => n.Op)));
				SpellSystem.ClearBoard(b);
			});
		}

		private static void PoisonTests()
		{
			Section("poison/duration", delegate
			{
				object b = NewBoard(500); object z1 = AddZombie(b, 500, 1, 400, 200, 601); object z2 = AddZombie(b, 500, 1, 530, 200, 602);
				SpellDefinition poison = MagicSpellCatalog.Get("magic_edition:poison_mist"); SpellCast cast;
				bool ok = SpellSystem.TryCast(b, poison, new NullCaster(), Aim(400, 200), null, out cast);
				Check("F01 duration active/expires300/sun325/status in zone only", ok && cast.State == SpellCastState.Active && cast.ExpiresAtTick == 300 && ModSceneQuery.Sun(b) == 325 && ModStatusRegistry.HasStatus(z1, "magic_edition:poisoned") && !ModStatusRegistry.HasStatus(z2, "magic_edition:poisoned"));
				SpellSystem.Tick(b, 25); Check("F02 zone tick keeps active, refreshes status", SpellSystem.GetActiveCasts(b).Length == 1 && ModStatusRegistry.GetStatusStacks(z1, "magic_edition:poisoned") == 1);
				SpellSystem.Tick(b, 299); Check("F03 active at 299", SpellSystem.GetActiveCasts(b).Length == 1 && cast.RemainingTicks == 1);
				SpellSystem.Tick(b, 300); Check("F04 expires at 300", SpellSystem.GetActiveCasts(b).Length == 0 && cast.State == SpellCastState.Expired && cast.Completed);
				int before = HP(z1); MethodInfo tickStatus = typeof(ModStatusRegistry).GetMethod("BeforeZombieUpdate", BindingFlags.NonPublic | BindingFlags.Static); for (int i = 0; i < 25; i++) tickStatus.Invoke(null, new object[] { z1 });
				Check("F05 poisoned DoT settles via status registry (interval25)", HP(z1) == before - 5);
				SpellCast up; bool upOk = SpellSystem.TryCast(b, poison, new NullCaster(), Aim(400, 200), null, out up);
				Check("F06 poison_mist recast keeps fixed duration 300t (no level scaling)", upOk && up.ExpiresAtTick == 600 && up.RemainingTicks == 300);
				SpellSystem.ClearBoard(b);
			});
		}

		private static void SummonTests()
		{
			Section("repeating/summon", delegate
			{
				object b = NewBoard(50); SpellDefinition summon = MagicSpellCatalog.Get("magic_edition:summon_circle"); SpellCast cast;
				bool ok = SpellSystem.TryCast(b, summon, new NullCaster(), Aim(400, 200), null, out cast);
				Check("G01 repeating active, initial trigger1, charge bank 3->2", ok && cast.State == SpellCastState.Active && cast.TriggerCount == 1 && SpellSystem.GetCharges(b, summon.Id) == 2 && SpellSystem.GetMaxCharges(b, summon.Id) == 3);
				SpellSystem.Tick(b, 99); bool before100 = cast.TriggerCount == 1;
				SpellSystem.Tick(b, 100); bool at100 = cast.TriggerCount == 2 && cast.State == SpellCastState.Active;
				SpellSystem.Tick(b, 200);
				Check("G02 repeated ticks 100t x3 then expires", before100 && at100 && cast.TriggerCount == 3 && cast.State == SpellCastState.Expired && SpellSystem.GetActiveCasts(b).Length == 0);
				SpellSystem.Tick(b, 260); bool second = SpellSystem.Cast(b, summon, new NullCaster(), Aim(420, 220));
				SpellSystem.Tick(b, 360); bool third = SpellSystem.Cast(b, summon, new NullCaster(), Aim(440, 240));
				Check("G03 charges consumed 2->1->0", second && third && SpellSystem.GetCharges(b, summon.Id) == 0);
				Check("G04 exhausted bank rejects", !SpellSystem.Cast(b, summon, new NullCaster(), Aim(450, 250)));
				SpellSystem.ClearBoard(b);
			});
		}

		private static void TrapTests()
		{
			Section("triggered/trap", delegate
			{
				object b = NewBoard(100); int cx = CellX(b, 3, 1), cy = CellY(b, 3, 1);
				int dx = ModNativeWorldApi.GridToDesignX(b, 3, 1), dy = ModNativeWorldApi.GridToDesignY(b, 3, 1);
				object z = AddZombie(b, 500, 1, dx - 10, dy + 20, 701);
				SpellDefinition trap = MagicSpellCatalog.Get("magic_edition:thorn_trap"); SpellCast cast;
				bool ok = SpellSystem.TryCast(b, trap, new NullCaster(), Aim(cx, cy, 1, 3), null, out cast);
				Check("H01 trap Dormant, charges 2->1, no immediate dmg", ok && cast.State == SpellCastState.Dormant && HP(z) == 500 && SpellSystem.GetCharges(b, trap.Id) == 1 && ModSceneQuery.Sun(b) == 100);
				SpellSystem.Tick(b, 5);
				Check("H02 zombie in cell fires OnFire 46*1.25=57.5->58 dmg + expires", HP(z) == 442 && cast.State == SpellCastState.Expired && SpellSystem.GetActiveCasts(b).Length == 0 && cast.TriggerCount == 1);
				object b2 = NewBoard(100); int cx2 = CellX(b2, 4, 2), cy2 = CellY(b2, 4, 2); SpellCast c2;
				bool armed = SpellSystem.TryCast(b2, trap, new NullCaster(), Aim(cx2, cy2, 2, 4), null, out c2); SpellSystem.Tick(b2, 10);
				int dx2 = ModNativeWorldApi.GridToDesignX(b2, 4, 2), dy2 = ModNativeWorldApi.GridToDesignY(b2, 4, 2);
				object z2 = AddZombie(b2, 300, 2, dx2 - 5, dy2 + 20, 702); SpellSystem.Tick(b2, 11);
				Check("H03 empty cell stays dormant; zombie entering later triggers once", armed && c2.State == SpellCastState.Expired && HP(z2) == 300 - 58 && SpellSystem.GetCharges(b2, trap.Id) == 1);
				SpellSystem.ClearBoard(b); SpellSystem.ClearBoard(b2);
			});
		}

		private static void MeteorTests()
		{
			Section("casttime/meteor", delegate
			{
				object b = NewBoard(600); MagicGameplay.SetObservedBoardForTests(b); object plant = AddPlant(b, 300, 1, 1, 220, 200, 801); object z1 = AddZombie(b, 800, 1, 400, 200, 802); object z2 = AddZombie(b, 800, 1, 460, 210, 803);
				SpellCaster caster = new EntityCaster { Target = new SpellBoard(b).GetPlants()[0], ExplicitFaction = SpellFaction.Plant }; SpellDefinition meteor = MagicSpellCatalog.Get("magic_edition:meteor"); SpellCast cast;
				bool ok = SpellSystem.TryCast(b, meteor, caster, Aim(400, 200), null, out cast);
				Check("I01 meteor charging 120t, paid 250", ok && cast.State == SpellCastState.Charging && cast.ExpiresAtTick == 120 && ModSceneQuery.Sun(b) == 350 && HP(z1) == 800);
				SpellSystem.Tick(b, 60); int sunBefore = ModSceneQuery.Sun(b); ModPlantDamageApi.Damage(plant, 15);
				Check("I02 caster damage interrupts, refunds 250, no effect", cast.State == SpellCastState.Interrupted && cast.Completed && ModSceneQuery.Sun(b) == sunBefore + 250 && HP(z1) == 800 && SpellSystem.GetActiveCasts(b).Length == 0);
				Check("I03 cooldown remains after interrupt", SpellSystem.GetCooldownRemainingFor(b, meteor) > 0);
				SpellSystem.Tick(b, 400); SpellCast cast2; bool ok2 = SpellSystem.TryCast(b, meteor, caster, Aim(400, 200), null, out cast2);
				SpellSystem.Tick(b, 519); bool mid = cast2.State == SpellCastState.Charging && HP(z1) == 800;
				SpellSystem.Tick(b, 520);
				Check("I04 chant completes 190*1.25=237.5->238 AoE + burn2 + expires", ok2 && mid && cast2.State == SpellCastState.Expired && cast2.Completed && HP(z1) == 562 && HP(z2) == 562 && ModStatusRegistry.GetStatusStacks(z1, "magic_edition:burn") == 2);
				Check("I05 caster survives, cost retained", PHP(plant) == 285 && ModSceneQuery.Sun(b) == 350);
				SpellSystem.ClearBoard(b);
			});
		}

		private static void CurseTests()
		{
			Section("curse/reflect", delegate
			{
				object b = NewBoard(500); MagicGameplay.SetObservedBoardForTests(b); object z1 = AddZombie(b, 500, 1, 400, 200, 901); object z2 = AddZombie(b, 500, 1, 520, 200, 902);
				SpellDefinition curse = MagicSpellCatalog.Get("magic_edition:curse"); SpellCast cast; bool ok = SpellSystem.TryCast(b, curse, new NullCaster(), Aim(410, 210), null, out cast);
				Check("J01 curse active on nearest, sin400, cursed status", ok && cast.State == SpellCastState.Active && cast.Targets.Count == 1 && ModStatusRegistry.HasStatus(z1, "magic_edition:cursed") && ModSceneQuery.Sun(b) == 400);
				ModZombieDamageApi.Damage(z1, 40); Check("J02 +25% vulnerability (40->50)", HP(z1) == 450);
				SpellSystem.Tick(b, 25); Check("J03 OnTick reflects 35% raw=14 to nearby other", HP(z2) == 486);
				SpellSystem.Tick(b, 250); Check("J04 expires 250t", cast.State == SpellCastState.Expired && SpellSystem.GetActiveCasts(b).Length == 0);
				ModZombieDamageApi.Damage(z1, 40); Check("J05 after expiry no amplification/reflection", HP(z1) == 410 && HP(z2) == 486);
				SpellSystem.ClearBoard(b);
			});
		}

		private static void ChainTests()
		{
			Section("chain", delegate
			{
				object b = NewBoard(500); object z1 = AddZombie(b, 400, 1, 350, 200, 1001); object z2 = AddZombie(b, 400, 1, 450, 200, 1002); object z3 = AddZombie(b, 400, 1, 550, 200, 1003); object z4 = AddZombie(b, 400, 1, 650, 200, 1004);
				SpellDefinition chain = MagicSpellCatalog.Get("magic_edition:lightning_chain"); SpellCast cast; bool ok = SpellSystem.TryCast(b, chain, new NullCaster(), Aim(350, 200), null, out cast);
				int exp = 400 - (int)Math.Round(34 * 1.25);
				Check("K01 chain hits 4 unique zombies 34*1.25=42.5->42", ok && HP(z1) == exp && HP(z2) == exp && HP(z3) == exp && HP(z4) == exp && ModStatusRegistry.HasStatus(z1, "magic_edition:shocked"));
				Check("K02 sun300 cd120 and blocks recast", ModSceneQuery.Sun(b) == 300 && SpellSystem.GetCooldownRemainingFor(b, chain) == 120 && !SpellSystem.Cast(b, chain, new NullCaster(), Aim(350, 200)));
				SpellSystem.ClearBoard(b);
			});
		}

		private static void CoinWeatherTests()
		{
			Section("weather/coins", delegate
			{
				object b = NewBoard(50); SpellDefinition rain = MagicSpellCatalog.Get("magic_edition:sun_rain"); SpellCast rc; bool ok = SpellSystem.TryCast(b, rain, new NullCaster(), default(SpellAimPoint), null, out rc);
				Check("L01 sun rain free/global active200, 2 coins on apply", ok && rc.State == SpellCastState.Active && rc.ExpiresAtTick == 200 && ModCoinApi.Count(b) == 2 && ModSceneQuery.Sun(b) == 50 && SpellSystem.GetCooldownRemainingFor(b, rain) == 360);
				SpellSystem.Tick(b, 20); bool tick2 = ModCoinApi.Count(b) == 4; SpellSystem.Tick(b, 200);
				Check("L02 tick20 drops + expires200", tick2 && SpellSystem.GetActiveCasts(b).Length == 0 && rc.State == SpellCastState.Expired);
				ModCoin coin = ModCoinApi.GetAll(b)[0]; int sunBefore = ModSceneQuery.Sun(b); coin.Collect();
				Check("L03 custom sun coin Collect awards 15 once", ModSceneQuery.Sun(b) == sunBefore + 15 && coin.IsDead && coin.IsCollected);
				object bd = NewBoard(500); AddProjectile(bd, 1, 260, 200, 1101); AddProjectile(bd, 3, 300, 300, 1102);
				SpellCast dc; bool drain = SpellSystem.TryCast(bd, MagicSpellCatalog.Get("magic_edition:spell_drain"), new NullCaster(), Aim(400, 200, 1, 3), null, out dc);
				Check("L04 drain absorbs row enemy projectile, leaves other row, spawns coin", drain && ModCoinApi.Count(bd) == 1 && ModSceneQuery.Sun(bd) == 425 && ModSceneApi.GetProjectiles(bd).Length == 1);
				ModCoin dr = ModCoinApi.GetAll(bd)[0]; int before = ModSceneQuery.Sun(bd); dr.Collect();
				Check("L05 drained projectile coin pays 15+15 bonus=30", ModSceneQuery.Sun(bd) == before + 30);
				object bt = NewBoard(300); ModCoin c1 = ModCoinApi.Spawn(bt, "magic_edition:sun_drop", 400, 200, 0, 0); SpellDefinition tr = MagicSpellCatalog.Get("magic_edition:transmute"); SpellCast tc;
				bool trans = SpellSystem.TryCast(bt, tr, new NullCaster(), Aim(400, 200), null, out tc);
				Check("L06 transmute collects in radius: 300-100+15=215", trans && c1.IsCollected && c1.IsDead && ModSceneQuery.Sun(bt) == 215);
				SpellCast tc2; Check("L07 transmute with no coins fails before paying", !SpellSystem.TryCast(NewBoard(300), tr, new NullCaster(), Aim(400, 200), null, out tc2));
				SpellSystem.ClearBoard(b); SpellSystem.ClearBoard(bd); SpellSystem.ClearBoard(bt);
			});
		}

		private static void ObstacleTests()
		{
			Section("obstacles", delegate
			{
				object b = NewBoard(500); SpellDefinition wall = MagicSpellCatalog.Get("magic_edition:ice_wall");
				int bxx, byy, bww, bhh; ModNativeWorldApi.GetCellBounds(b, 1, 3, out bxx, out byy, out bww, out bhh);
				int ax = bxx + bww / 2, ay = byy + bhh / 2;
				int cx = ModNativeWorldApi.GridToDesignX(b, 3, 1), cy = ModNativeWorldApi.GridToDesignY(b, 3, 1); SpellCast wc;
				bool ok = SpellSystem.TryCast(b, wall, new NullCaster(), Aim(ax, ay, 1, 3), null, out wc); ModGridItem[] items = ModGridItemApi.GetAll(b);
				Check("M01 ice wall custom item placed, durability480, cost50", ok && items.Length == 1 && items[0].DefinitionId == "magic_edition:ice_wall" && items[0].GridX == 3 && items[0].GridY == 1 && items[0].Timer == 480 && ModSceneQuery.Sun(b) == 450);
				SpellCast w2; bool dup = SpellSystem.TryCast(b, wall, new NullCaster(), Aim(ax, ay, 1, 3), null, out w2);
				Check("M02 occupied cell rejected before paying", !dup && ModSceneQuery.Sun(b) == 450 && ModGridItemApi.Count(b) == 1);
				object z = AddZombie(b, 300, 1, cx, cy + 20, 1201); ModGridItem it = ModGridItemApi.GetAll(b)[0]; ModGridItemDefinition idef = ModGridItemApi.GetGridItemDefinition("magic_edition:ice_wall");
				for (int i = 0; i < 12; i++) idef.Behaviour.OnUpdate(it);
				Check("M03 ice wall pins zombie with ice_bind and wears down", ModStatusRegistry.HasStatus(z, "magic_edition:ice_bind") && it.Timer < 480);
				SpellDefinition purify = MagicSpellCatalog.Get("magic_edition:purify"); SpellCast pc; int sb = ModSceneQuery.Sun(b); bool pur = SpellSystem.TryCast(b, purify, new NullCaster(), Aim(ax, ay, 1, 3), null, out pc);
				Check("M04 purify removes custom obstacle, charges125", pur && ModGridItemApi.Count(b) == 0 && it.IsDead && ModSceneQuery.Sun(b) == sb - 125);
				SpellBoard sbp = new SpellBoard(b); Check("M05 CanPlaceObstacleAt bounds and freed cell", sbp.CanPlaceObstacleAt(1, 4) && sbp.CanPlaceObstacleAt(1, 3) && !sbp.CanPlaceObstacleAt(-1, 0) && !sbp.CanPlaceObstacleAt(1, 9));
				// M06 冰墙贴图绘制矩形严格等于所属格子的完整像素矩形（行/列参数顺序一致，不受物品默认 72×76 尺寸影响）。
				object bb = NewBoard(100); ModGridItem wallItem = ModGridItemApi.Spawn(bb, ExampleFixtures.IceWallId, 3, 1);
				int ex, ey, ew, eh; ModNativeWorldApi.GetCellBounds(bb, 1, 3, out ex, out ey, out ew, out eh);
				int dx = 0, dy = 0, dw = 0, dh = 0; bool hasDrawRect = wallItem != null && IceWallBehaviour.TryGetDrawBounds(wallItem, out dx, out dy, out dw, out dh);
				bool drawRectOk = hasDrawRect && dx == ex && dy == ey && dw == ew && dh == eh && ew > 0 && eh > 0 && (ew != wallItem.Width || eh != wallItem.Height);
				ModGridItemDefinition wallDef = ModGridItemApi.GetGridItemDefinition(ExampleFixtures.IceWallId);
				bool fallbackRectOk = wallDef != null && wallDef.Behaviour != null && wallDef.Behaviour is IceWallBehaviour && wallItem != null && drawRectOk && (int)wallItem.X == ModNativeWorldApi.GridToDesignX(bb, 3, 1) && (int)wallItem.Y == ModNativeWorldApi.GridToDesignY(bb, 3, 1);
				Check("M06 ice wall draw bounds equal full cell bounds (row/col order) [cell=" + ex + "," + ey + "," + ew + "," + eh + " draw=" + dx + "," + dy + "," + dw + "," + dh + "]", fallbackRectOk);
				SpellSystem.ClearBoard(b); SpellSystem.ClearBoard(bb);
			});
		}

		private static void ChargedTests()
		{
			Section("charged", delegate
			{
				object b = NewBoard(100); object z = AddZombie(b, 500, 1, 400, 200, 1301); ResourceRegistry.RestoreValue(b, "mana", 100);
				SpellDefinition ch = MagicSpellCatalog.Get("magic_edition:arcane_charge"); SpellCast c1, c2, c3;
				bool k1 = SpellSystem.TryCast(b, ch, new NullCaster(), Aim(400, 200), null, out c1);
				Check("N01 first charge stored Dormant, mana100->70, no dmg", k1 && c1.State == SpellCastState.Dormant && ResourceRegistry.Get(b, "mana") == 70 && HP(z) == 500);
				SpellSystem.Tick(b, 20); bool k2 = SpellSystem.TryCast(b, ch, new NullCaster(), Aim(400, 200), null, out c2);
				Check("N02 second stored, mana40, no dmg", k2 && c2.State == SpellCastState.Dormant && ResourceRegistry.Get(b, "mana") == 40 && HP(z) == 500);
				SpellSystem.Tick(b, 40); bool k3 = SpellSystem.TryCast(b, ch, new NullCaster(), Aim(400, 200), null, out c3);
				int one = (int)Math.Round(70 * 1.25);
				Check("N03 third overflows: 3 bursts (3*88=264), mana10, all expired", k3 && ResourceRegistry.Get(b, "mana") == 10 && HP(z) == 500 - one * 3 && c1.State == SpellCastState.Expired && c2.State == SpellCastState.Expired && c3.State == SpellCastState.Expired && SpellSystem.GetActiveCasts(b).Length == 0);
				SpellCast c4; Check("N04 insufficient mana rejects and no extra state", !SpellSystem.TryCast(b, ch, new NullCaster(), Aim(400, 200), null, out c4) && ResourceRegistry.Get(b, "mana") == 10);
				SpellSystem.ClearBoard(b);
			});
		}

		private sealed class TestPolicy : ISpellCastingPolicy
		{
			public SpellDefinition Spell; public SpellAimPoint Aim; public int ShouldCalls, PlanCalls;
			public bool ShouldCast(SpellDecisionContext ctx) { this.ShouldCalls++; return true; }
			public SpellCastPlan PlanCast(SpellDecisionContext ctx) { this.PlanCalls++; return new SpellCastPlan { Spell = this.Spell, Aim = this.Aim }; }
		}
		private static void AutoCastPolicyTests()
		{
			Section("autocast/policy/director", delegate
			{
				object b = NewBoard(10); AddPlant(b, 300, 1, 2, 300, 200, 1401); SpellBoard sb = new SpellBoard(b); SpellTarget pt = sb.GetPlants()[0]; MagicGameplay.SetObservedBoardForTests(b);
				bool reg = MagicGameplay.TryRegisterMageSunflower(sb, pt, 300); AutoCastInfo[] infos = SpellAutoCastApi.GetAll(b);
				Check("O01 mage sunflower autocast registered, PersistId", reg && infos.Length == 1 && infos[0].PersistId.StartsWith("mage_sunflower:") && infos[0].Definition.Id == "magic_edition:sun_burst");
				MagicGameplay.TryRegisterMageSunflower(sb, pt, 300); Check("O02 duplicate registration skipped", SpellAutoCastApi.GetAll(b).Length == 1);
				int next = infos[0].NextTick; SpellSystem.Tick(b, next - 1); int s0 = ModSceneQuery.Sun(b);
				Check("O03 not fired before tick", ModSceneQuery.Sun(b) == s0 && SpellAutoCastApi.GetAll(b)[0].CastsDone == 0);
				SpellSystem.Tick(b, next);
				Check("O04 auto cast full pipeline: +50 sun, castsDone1", ModSceneQuery.Sun(b) == s0 + 50 && SpellAutoCastApi.GetAll(b)[0].CastsDone == 1);
				TestPolicy pol = new TestPolicy { Spell = MagicSpellCatalog.Get("magic_edition:sun_burst"), Aim = Aim(300, 200) }; IDisposable att = SpellPolicyRuntime.Attach(b, pol, new EntityCaster { Target = pt }, 20);
				SpellSystem.Tick(b, next + 20);
				Check("O05 policy ShouldCast+PlanCast -> SpellSystem.Cast", pol.ShouldCalls >= 1 && pol.PlanCalls >= 1 && ModSceneQuery.Sun(b) == s0 + 100);
				att.Dispose();
				SpellDirector dir = new SpellDirector(120, 40, 240); dir.ReportPerformance(1f); int fast = dir.NextInterval; dir.ReportPerformance(0f); int slow = dir.NextInterval;
				Check("O06 Director adapts within bounds", fast == 78 && slow == 162 && dir.AdjustForOutcome(false) <= 240);
				SpellAutoCastApi.UnregisterByOwner(MagicContent.Owner); int beforeAttempts = SpellAutoCastApi.TotalCastAttempts; SpellSystem.Tick(b, next + 1000);
				Check("O07 owner unregister stops autocast", SpellAutoCastApi.GetAll(b).Length == 0 && SpellAutoCastApi.TotalCastAttempts == beforeAttempts);
				SpellAutoCastApi.MaxCastsPerTick = 1; object bb = NewBoard(100); MagicGameplay.SetObservedBoardForTests(bb); AddPlant(bb, 300, 0, 0, 180, 100, 1402); AddPlant(bb, 300, 1, 0, 180, 200, 1403); AddPlant(bb, 300, 2, 0, 180, 300, 1404);
				SpellTarget[] ps = new SpellBoard(bb).GetPlants(); AutoCastOptions opt = new AutoCastOptions { InitialDelayTicks = 0, JitterTicks = 0 };
				foreach (SpellTarget p in ps) SpellAutoCastApi.Register(bb, p, MagicSpellCatalog.Get("magic_edition:sun_burst"), 100, opt);
				SpellSystem.Tick(bb, 1); int first = SpellAutoCastApi.GetAll(bb).Count(i => i.CastsDone > 0); SpellSystem.Tick(bb, 2); int second = SpellAutoCastApi.GetAll(bb).Count(i => i.CastsDone > 0); SpellSystem.Tick(bb, 3); int third = SpellAutoCastApi.GetAll(bb).Count(i => i.CastsDone > 0);
				Check("O08 burst throttle MaxCastsPerTick=1 staggers across ticks", first == 1 && second == 2 && third == 3);
				SpellAutoCastApi.MaxCastsPerTick = 8; SpellAutoCastApi.UnregisterByOwner(MagicContent.Owner);
				SpellSystem.ClearBoard(b); SpellSystem.ClearBoard(bb);
			});
		}

		private static void SnapshotTests()
		{
			Section("runtime snapshot", delegate
			{
				MagicGameplay.SetClockForTests(100);
				object src = NewBoard(800); MagicGameplay.SetObservedBoardForTests(src); object plant = AddPlant(src, 300, 1, 2, 220, 200, 2001); object z1 = AddZombie(src, 500, 1, 400, 200, 2002); object z2 = AddZombie(src, 500, 1, 440, 200, 2003);
				SpellSystem.Tick(src, 100); // set runtime clock
				SpellBoard sb = new SpellBoard(src); SpellCaster pc = new EntityCaster { Target = sb.GetPlants()[0], ExplicitFaction = SpellFaction.Plant };
				SpellDefinition fb = MagicSpellCatalog.Get("magic_edition:fireball"), poison = MagicSpellCatalog.Get("magic_edition:poison_mist"), trap = MagicSpellCatalog.Get("magic_edition:thorn_trap"), curse = MagicSpellCatalog.Get("magic_edition:curse"), portal = MagicSpellCatalog.Get("magic_edition:raise_portal");
				SpellCast fbc, pcst, tcst, ccst, prc;
				bool k1 = SpellSystem.TryCast(src, fb, pc, Aim(400, 200), null, out fbc); SpellSystem.Tick(src, 105);
				bool k2 = SpellSystem.TryCast(src, poison, pc, Aim(400, 200), null, out pcst);
				int cx = CellX(src, 5, 2), cy = CellY(src, 5, 2);
				bool k3 = SpellSystem.TryCast(src, trap, pc, Aim(cx, cy, 2, 5), null, out tcst); SpellSystem.Tick(src, 110);
				bool k4 = SpellSystem.TryCast(src, curse, pc, Aim(405, 205), null, out ccst);
				Check("Q01 4 active cast states set", k1 && k2 && k3 && k4 && fbc.State == SpellCastState.Active && pcst.State == SpellCastState.Active && tcst.State == SpellCastState.Dormant && ccst.State == SpellCastState.Active && SpellSystem.GetActiveCasts(src).Length == 4);
				bool k5 = SpellSystem.TryCast(src, portal, pc, Aim(500, 160, 1, 4), null, out prc); MagicGameplay.TryRegisterMageSunflower(sb, sb.GetPlants()[0], 300);
				Check("Q02 source autocasts=2 (mage+portal)", k5 && SpellAutoCastApi.GetAll(src).Length == 2 && ModGridItemApi.Count(src) == 1);
				MagicGameplay.SetClockForTests(110);
				string json = MagicGameplay.BuildRuntimeSnapshot(src);
				Check("Q03 snapshot size/fields reasonable", json.Length > 100 && json.Length < 64 * 1024 && json.Contains("\"casts\"") && json.Contains("\"autoCasts\"") && json.Contains("\"cooldowns\"") && json.Contains("\"charges\"") && json.Contains("\"resources\""));
				object dst = NewBoard(10); MagicGameplay.SetObservedBoardForTests(dst); AddPlant(dst, 300, 1, 2, 220, 200, 2001); object d1 = AddZombie(dst, 500, 1, 400, 200, 2002); object d2 = AddZombie(dst, 500, 1, 440, 200, 2003);
				// 模拟引擎 v4 先恢复了自定义格位物品（传送门）及其 OnSpawn 自动施法；法术运行态再从 Board KV 还原。
				ModGridItemApi.Spawn(dst, ExampleFixtures.PortalTombstoneId, 4, 1);
				string err; bool restored = MagicGameplay.RestoreRuntimeSnapshot(dst, json, out err);
				SpellCast[] act = SpellSystem.GetActiveCasts(dst);
				Check("Q04 restore succeeds, 4 active casts", restored && act.Length == 4 && string.IsNullOrEmpty(err));
				Check("Q05 states restored", act.Any(c => c.Definition.Id.EndsWith(":fireball") && c.State == SpellCastState.Active && c.PendingApplyAtTick == 120) && act.Any(c => c.Definition.Id.EndsWith(":poison_mist") && c.State == SpellCastState.Active) && act.Any(c => c.Definition.Id.EndsWith(":thorn_trap") && c.State == SpellCastState.Dormant) && act.Any(c => c.Definition.Id.EndsWith(":curse") && c.State == SpellCastState.Active));
				Check("Q06 relative timers restored at now=110 (poison expiry405, trap charges1)", act.First(c => c.Definition.Id.EndsWith(":poison_mist")).ExpiresAtTick == 405 && SpellSystem.GetCharges(dst, trap.Id) == 1);
				Check("Q07 cooldowns preserved across save/load", SpellSystem.GetCooldownRemainingFor(dst, fb) == SpellSystem.GetCooldownRemainingFor(src, fb) && SpellSystem.GetCooldownRemainingFor(dst, poison) == SpellSystem.GetCooldownRemainingFor(src, poison));
				AutoCastInfo[] da = SpellAutoCastApi.GetAll(dst), sa = SpellAutoCastApi.GetAll(src);
				Check("Q08 autocasts restored PersistIds/nextTick/castsDone", da.Length == 2 && da.Select(a => a.PersistId).OrderBy(x => x).SequenceEqual(sa.Select(a => a.PersistId).OrderBy(x => x)) && da.First(a => a.PersistId.StartsWith("mage_sunflower:")).NextTick == sa.First(a => a.PersistId.StartsWith("mage_sunflower:")).NextTick);
				SpellSystem.Tick(dst, 120);
				Check("Q09 restored fireball fires at due tick on reloaded zombies (curse amplifies d1: 60*1.25=75)", HP(d1) == 425 && HP(d2) == 440 && !SpellSystem.GetActiveCasts(dst).Any(c => c.Definition.Id.EndsWith(":fireball")));
				int dealt = ModZombieDamageApi.Damage(d1, 40);
				Check("Q10 restored curse resubscribed: +25% (40->50)", dealt == 50 && HP(d1) == 375);
				int tx = CellX(dst, 5, 2) + 5, ty = CellY(dst, 5, 2) + 20; Set(d2, "mRow", 2); Set(d2, "mPosX", (float)tx); Set(d2, "mPosY", (float)ty); int hpBeforeTrap = HP(d2);
				SpellSystem.Tick(dst, 121);
				Check("Q11 restored dormant trap triggers after load", !SpellSystem.GetActiveCasts(dst).Any(c => c.Definition.Id.EndsWith(":thorn_trap")) && HP(d2) == hpBeforeTrap - 58);
				string e2, e3; bool bad = MagicGameplay.RestoreRuntimeSnapshot(NewBoard(1), "{bad", out e2); bool future = MagicGameplay.RestoreRuntimeSnapshot(NewBoard(1), "{\"v\":999,\"casts\":[]}", out e3);
				Check("Q12 corrupt/future snapshots fail safely", !bad && !future && !string.IsNullOrEmpty(e2) && !string.IsNullOrEmpty(e3));
				SpellSystem.ClearBoard(dst); SpellAutoCastApi.UnregisterByOwner(MagicContent.Owner); SpellSystem.ClearBoard(src);
			});
		}

		private static void PendingQueueTests()
		{
			Section("pending queue persistence", delegate
			{
				MagicGameplay.SetClockForTests(100);
				object src = NewBoard(800); MagicGameplay.SetObservedBoardForTests(src);
				object z1 = AddZombie(src, 500, 1, 400, 200, 3001);
				SpellSystem.Tick(src, 100);
				SpellDefinition fb = MagicSpellCatalog.Get("magic_edition:fireball");
				SpellCast fbc;
				Check("R01 fireball cast provides pending ctx", SpellSystem.TryCast(src, fb, new NullCaster(), Aim(400, 200), null, out fbc) && fbc != null);
				SpellSystem.BoardRuntime rt = SpellSystem.GetRuntime(src, false);
				SpellContext ctx = SpellSystem.MakeContext(rt, fbc);
				SpellSystem.ScheduleEffect(ctx, 15, new DamageEffect(25));
				SpellSystem.ScheduleEffect(ctx, 50, new DelayedEffect(5, new CompositeEffect(new ApplyStatusEffect("magic_edition:poisoned", -1, 1), new DamageEffect(5))));
				SpellSystem.ScheduleEffect(ctx, 20, new ActionEffect(c2 => { }));
				Check("R02 queue holds 3 entries", rt.Pending.Count == 3);
				string json = MagicGameplay.BuildRuntimeSnapshot(src);
				JObject root = JObject.Parse(json);
				JArray pend = root["pending"] as JArray;
				Check("R03 serializable pending persisted, delegate effect dropped+counted", pend != null && pend.Count == 2 && (int?)root["pendingDropped"] == 1 && !json.Contains("pendingNotPersisted"));
				Check("R04 due order + shared castId (live cast persisted, no inline)", (int?)pend[0]["dueIn"] == 15 && (long?)pend[0]["castId"] == fbc.RuntimeId && pend[0]["cast"] == null && (string)pend[0]["effect"]["t"] == "damage" && (int?)pend[0]["effect"]["dmg"] == 25);
				Check("R05 nested delayed/composite fields roundtrip", (int?)pend[1]["dueIn"] == 50 && (string)pend[1]["effect"]["t"] == "delayed" && (int?)pend[1]["effect"]["ticks"] == 5 && (string)pend[1]["effect"]["inner"]["t"] == "composite" && ((JArray)pend[1]["effect"]["inner"]["list"]).Count == 2);
				MagicGameplay.SetClockForTests(110);
				object dst = NewBoard(10); MagicGameplay.SetObservedBoardForTests(dst);
				object d1 = AddZombie(dst, 500, 1, 400, 200, 3001);
				SpellSystem.Tick(dst, 110);
				string err;
				Check("R06 restore ok", MagicGameplay.RestoreRuntimeSnapshot(dst, json, out err) && string.IsNullOrEmpty(err));
				SpellSystem.BoardRuntime rt2 = SpellSystem.GetRuntime(dst, false);
				Check("R07 queue rebuilt, dropped entry not restored", rt2.Pending.Count == 2);
				SpellSystem.Tick(dst, 125);
				Check("R08 damage pending fires at restored due (500-25)", HP(d1) == 475);
				SpellSystem.Tick(dst, 130);
				Check("R09 fireball own pending apply still fires (475-60)", HP(d1) == 415);
				SpellSystem.Tick(dst, 160);
				Check("R10 delayed re-arms inner at 165 (poison not yet; fireball only applies burn)", !ModStatusRegistry.HasStatus(d1, "magic_edition:poisoned"));
				SpellSystem.Tick(dst, 165);
				Check("R11 inner composite applied: poison + 5 dmg", ModStatusRegistry.HasStatus(d1, "magic_edition:poisoned") && HP(d1) == 410);
				SpellSystem.Tick(src, 121);
				Check("R12 fireball completed on src", !SpellSystem.GetActiveCasts(src).Any(c => c.Definition.Id.EndsWith(":fireball")));
				SpellSystem.ScheduleEffect(ctx, 10, new DamageEffect(7));
				string json2 = MagicGameplay.BuildRuntimeSnapshot(src);
				JArray pend2 = JObject.Parse(json2)["pending"] as JArray;
				Check("R13 orphan pendings carry inline cast, due order kept", pend2 != null && pend2.Count == 2 && (int?)pend2[0]["dueIn"] == 10 && (int?)pend2[1]["dueIn"] == 29 && pend2.All(p => p["cast"] != null && (long?)p["castId"] == fbc.RuntimeId && (string)p["cast"]["definitionId"] == fb.Id));
				MagicGameplay.SetClockForTests(121);
				object b3 = NewBoard(10); MagicGameplay.SetObservedBoardForTests(b3);
				object d3 = AddZombie(b3, 500, 1, 400, 200, 3001);
				SpellSystem.Tick(b3, 121);
				string err2;
				Check("R14 restore ok", MagicGameplay.RestoreRuntimeSnapshot(b3, json2, out err2) && string.IsNullOrEmpty(err2));
				SpellSystem.Tick(b3, 131);
				Check("R15 orphan damage applied via inline cast targets (500-7)", HP(d3) == 493);
				SpellSystem.ClearBoard(src); SpellSystem.ClearBoard(dst); SpellSystem.ClearBoard(b3);
			});
		}

		// 关卡法术配置 API / 视觉边界 API / 关卡内渲染顺序 API 自检。
		private static void ZombieStarRenderTests()
		{
			Section("zombie-spell-stars", delegate
			{
				ZombieSpellStarRenderer.Initialize();
				ModConfigItem cfg = ModConfigRegistry.Items.FirstOrDefault(i => i != null && string.Equals(i.Id, ZombieSpellStarRenderer.ConfigId, StringComparison.OrdinalIgnoreCase));
				string[] regIds = ModWorldRenderOrderApi.GetRegisteredIds();
				bool regOk = ZombieSpellStarRenderer.IsInitialized && cfg != null && cfg.Kind == ModConfigKind.Toggle && ZombieSpellStarRenderer.DefaultRenderEnabled
					&& regIds.Contains(ZombieSpellStarRenderer.WorldDrawId);
				Check("ZS01 star render registered by default: world draw hook + MOD config Toggle button present", regOk);

				// 法强颜色分档：0~1 不含1 灰，1~2 白，2~3 绿，3~4 黄，4~∞ 红
				SexyColor cGray = ZombieSpellStarRenderer.GetStarColor(0f), cWhite = ZombieSpellStarRenderer.GetStarColor(1f), cGreen = ZombieSpellStarRenderer.GetStarColor(2f);
				SexyColor cYellow = ZombieSpellStarRenderer.GetStarColor(3f), cRed = ZombieSpellStarRenderer.GetStarColor(4f);
				Func<SexyColor, int, int, int, bool> rgb = (c, r, g, b) => (int)c.mRed == r && (int)c.mGreen == g && (int)c.mBlue == b;
				bool tierOk = rgb(ZombieSpellStarRenderer.GetStarColor(0.99f), cGray.mRed, cGray.mGreen, cGray.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(0f), cGray.mRed, cGray.mGreen, cGray.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(1f), cWhite.mRed, cWhite.mGreen, cWhite.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(1.99f), cWhite.mRed, cWhite.mGreen, cWhite.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(2f), cGreen.mRed, cGreen.mGreen, cGreen.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(2.99f), cGreen.mRed, cGreen.mGreen, cGreen.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(3f), cYellow.mRed, cYellow.mGreen, cYellow.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(3.99f), cYellow.mRed, cYellow.mGreen, cYellow.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(4f), cRed.mRed, cRed.mGreen, cRed.mBlue)
					&& rgb(ZombieSpellStarRenderer.GetStarColor(99f), cRed.mRed, cRed.mGreen, cRed.mBlue)
					&& rgb(cGray, 152, 152, 160) && rgb(cWhite, 245, 245, 245) && rgb(cGreen, 80, 225, 85) && rgb(cYellow, 255, 222, 60) && rgb(cRed, 238, 62, 58);
				Check("ZS02 star colors by Power: [0,1) gray, [1,2) white, [2,3) green, [3,4) yellow, [4,inf) red", tierOk);

				// 数量、位置（动画左上角）与排序
				object board = NewBoard(0);
				object z1 = AddZombie(board, 300, 1, 300f, 160f, 9501), z2 = AddZombie(board, 300, 2, 380f, 220f, 9502), z3 = AddZombie(board, 300, 3, 420f, 260f, 9503);
				SpellDefinition sGray = new SpellDefinition { Id = "zs_gray", SchoolId = "fire", Power = 0.5f };
				SpellDefinition sGreen = new SpellDefinition { Id = "zs_green", SchoolId = "water", Power = 2.5f };
				SpellDefinition sRed = new SpellDefinition { Id = "zs_red", SchoolId = "earth", Power = 5f };
				SpellDefinition sWhite = new SpellDefinition { Id = "zs_white", SchoolId = "wind", Power = 1.5f };
				ZombieSpellRollModule.AttachSpellsToZombie(board, z1, new List<SpellDefinition> { sGray, sGreen, sRed });
				ZombieSpellRollModule.AttachSpellsToZombie(board, z3, new List<SpellDefinition> { sWhite });
				Set(z3, "mDead", true); // 死亡僵尸不绘制
				List<ZombieSpellStarRenderer.StarMarker> markers = ZombieSpellStarRenderer.BuildMarkers(board);
				ModVisualBounds vb = ModVisualBoundsApi.GetEntityBounds(board, z1);
				bool posOk = vb.IsValid && markers.Count == 3
					&& markers[0].X == (int)Math.Round(vb.X + ZombieSpellStarRenderer.StarOffsetFromLeft)
					&& markers[0].Y == (int)Math.Round(vb.Y + ZombieSpellStarRenderer.StarOffsetFromTop)
					&& markers[1].X - markers[0].X == (int)ZombieSpellStarRenderer.StarSpacingX
					&& markers[1].Y == markers[0].Y;
				bool cntColorOk = markers.Count == 3
					&& markers[0].SpellId == "zs_gray" && rgb(markers[0].Color, cGray.mRed, cGray.mGreen, cGray.mBlue)
					&& markers[1].SpellId == "zs_green" && rgb(markers[1].Color, cGreen.mRed, cGreen.mGreen, cGreen.mBlue)
					&& markers[2].SpellId == "zs_red" && rgb(markers[2].Color, cRed.mRed, cRed.mGreen, cRed.mBlue);
				ZombieSpellRollModule.ClearSpellsForZombie(board, z1);
				bool clearOk = ZombieSpellStarRenderer.BuildMarkers(board).Count == 0;
				Check("ZS03 one small star per held spell at animation top-left; unarmed/dead zombies omitted; clear removes", posOk && cntColorOk && clearOk);

				// 配置 Toggle 点击切换渲染开关（备份并还原 mod_config.ini，不污染玩家配置）
				bool toggleOk = false;
				if (cfg != null)
				{
					string dir = string.IsNullOrEmpty(ModLoader.ModsDirectory) ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Mods") : ModLoader.ModsDirectory;
					string ownerDir = null;
					try { if (!string.IsNullOrEmpty(cfg.OwnerId)) ownerDir = ModLoader.GetModDirectory(cfg.OwnerId); } catch { }
					if (string.IsNullOrEmpty(ownerDir)) ownerDir = Path.Combine(dir, cfg.OwnerId ?? "magic_edition");
					string ini = Path.Combine(ownerDir, "mod_config.ini");
					bool hadDir = Directory.Exists(ownerDir), hadFile = File.Exists(ini);
					byte[] backup = hadFile ? File.ReadAllBytes(ini) : null;
					bool oldBool = cfg.BoolValue;
					try
					{
						cfg.BoolValue = true; ZombieSpellStarRenderer.SetRenderEnabled(true);
						cfg.Activate(); bool offOk = !cfg.BoolValue && !ZombieSpellStarRenderer.RenderEnabled;
						cfg.Activate(); bool onOk = cfg.BoolValue && ZombieSpellStarRenderer.RenderEnabled;
						toggleOk = offOk && onOk;
					}
					finally
					{
						cfg.BoolValue = oldBool; ZombieSpellStarRenderer.SetRenderEnabled(oldBool);
						try
						{
							if (hadFile) File.WriteAllBytes(ini, backup); else if (File.Exists(ini)) File.Delete(ini);
							// 若目录是本次测试新建且已空，删除之，避免留下空的 Mods/<ownerId> 干扰本地化目录（如 Mods/魔法版）解析。
							if (!hadDir && Directory.Exists(ownerDir) && Directory.GetFileSystemEntries(ownerDir).Length == 0) Directory.Delete(ownerDir, false);
						}
						catch { }
					}
				}
				Check("ZS04 config Toggle button switches star rendering off/on with callback", toggleOk);
			});
		}

		private static void ModConfigAndRenderOrderTests()
		{
			Section("mod-config/visual-bounds/render-order", delegate
			{
				MagicLevelLoadout.ClearAll();
				object board = NewBoard(100); Set(board, "mLevel", 7);
				MagicLevelLoadout.SetLevelSpells(7, new[] { "magic_edition:fireball", "magic_edition:meteor", "magic_edition:no_such_spell", "magic_edition:fireball" });
				string[] lvIds; bool hasLv = MagicLevelLoadout.TryGetLevelSpells(7, out lvIds);
				MagicLevelLoadoutRule rule = MagicLevelLoadout.ResolveRule(board);
				bool idsOk = hasLv && lvIds.Length == 2 && lvIds[0] == "magic_edition:fireball" && lvIds[1] == "magic_edition:meteor";
				bool overrideOk = rule != null && rule.AllowLocked && MagicLevelLoadout.HasRule(board) && MagicLevelLoadout.LevelOf(board) == 7
					&& MagicLevelLoadout.GetAvailableSpellIds(board).SequenceEqual(lvIds)
					&& MagicLevelLoadout.IsAvailable(board, "magic_edition:meteor") && !MagicLevelLoadout.IsAvailable(board, "magic_edition:curse")
					&& MagicLevelLoadout.IsUnlockedFor(board, MagicSpellCatalog.Get("magic_edition:meteor"));
				Check("S01 level rule overrides loadout, forces locked spell, filters unknown/duplicate ids", idsOk && overrideOk);

				object board2 = NewBoard(100); Set(board2, "mLevel", 7);
				MagicLevelLoadout.SetBoardSpells(board2, "magic_edition:curse");
				string[] bdIds; bool hasBd = MagicLevelLoadout.TryGetBoardSpells(board2, out bdIds);
				bool boardRule = hasBd && bdIds.Length == 1 && bdIds[0] == "magic_edition:curse"
					&& MagicLevelLoadout.GetAvailableSpellIds(board2).SequenceEqual(bdIds)
					&& MagicLevelLoadout.IsAvailable(board2, "magic_edition:curse") && !MagicLevelLoadout.IsAvailable(board2, "magic_edition:meteor")
					&& MagicLevelLoadout.IsAvailable(board, "magic_edition:meteor");
				bool boardCleared = MagicLevelLoadout.ClearBoardSpells(board2) && !MagicLevelLoadout.ClearBoardSpells(board2)
					&& !MagicLevelLoadout.TryGetBoardSpells(board2, out bdIds) && MagicLevelLoadout.GetAvailableSpellIds(board2).SequenceEqual(lvIds);
				MagicLevelLoadout.ClearLevelSpells(7);
				string[] profIds = MagicProfileStore.Current.BattleLoadout.ToArray();
				object plain = NewBoard(100); Set(plain, "mLevel", 7);
				bool fallback = !MagicLevelLoadout.HasRule(plain) && MagicLevelLoadout.GetAvailableSpellIds(plain).SequenceEqual(profIds)
					&& MagicLevelLoadout.IsAvailable(plain, "magic_edition:fireball") == MagicProfileStore.Current.IsInLoadout(MagicSpellCatalog.Get("magic_edition:fireball"));
				object lev = NewBoard(100); Set(lev, "mLevel", 9);
				MagicLevelLoadout.SetLevelLoadout(9, new string[0], true);
				bool emptyRule = MagicLevelLoadout.HasRule(lev) && MagicLevelLoadout.GetAvailableSpellIds(lev).Length == 0
					&& !MagicLevelLoadout.IsAvailable(lev, MagicSpellCatalog.Get("magic_edition:fireball"));
				MagicLevelLoadout.ClearLevelSpells(9);
				object b4 = NewBoard(100); Set(b4, "mLevel", 11);
				MagicLevelLoadout.SetLevelSpells(11, false, "magic_edition:fireball", "magic_edition:meteor");
				MagicLevelLoadoutRule r4 = MagicLevelLoadout.ResolveRule(b4);
				bool allowLockedRespect = r4 != null && !r4.AllowLocked
					&& MagicLevelLoadout.IsUnlockedFor(b4, MagicSpellCatalog.Get("magic_edition:fireball"))
					&& MagicLevelLoadout.IsUnlockedFor(b4, MagicSpellCatalog.Get("magic_edition:meteor")) == MagicProfileStore.Current.IsUnlocked(MagicSpellCatalog.Get("magic_edition:meteor"))
					&& MagicLevelLoadout.IsAvailable(b4, "magic_edition:meteor");
				MagicLevelLoadout.ClearAll();
				Check("S02 board rule > level rule > BattleLoadout, empty rule disables, allowLocked=false keeps progress", boardRule && boardCleared && fallback && emptyRule && allowLockedRespect);

				ModVisualBounds box = ModVisualBounds.FromLTRB(100, 100, 140, 148);
				float diag = (float)Math.Sqrt(20.0 * 20.0 + 24.0 * 24.0);
				bool mathOk = box.IsValid && box.Width == 40f && box.Height == 48f && box.CenterX == 120f && box.CenterY == 124f && box.Right == 140f && box.Bottom == 148f
					&& Math.Abs(box.Radius - diag) < 0.01f && box.Contains(100f, 100f) && box.Contains(140f, 148f) && !box.Contains(99f, 124f)
					&& box.DistanceTo(120f, 124f) == 0f && Math.Abs(box.DistanceTo(90f, 124f) - 10f) < 0.001f && Math.Abs(box.DistanceTo(143f, 152f) - 5f) < 0.001f;
				ModVisualBounds inflated = box.Inflate(5f);
				bool inflateOk = inflated.X == 95f && inflated.Y == 95f && inflated.Width == 50f && inflated.Height == 58f;
				object cb = NewBoard(100);
				ModCoin coin = ModCoinApi.Spawn(cb, "magic_edition:sun_drop", 300, 200, 0, 0);
				SpellTarget coinTarget = new SpellTarget { Kind = SpellEntityKind.Coin, Coin = coin };
				ModVisualBounds coinExpected = ModVisualBoundsApi.GetCoinBounds(coin);
				ModVisualBounds coinVisual; bool coinVisualOk = coinTarget.TryGetVisualBounds(out coinVisual);
				bool coinOk = coinVisualOk && coinExpected.IsValid && Math.Abs(coinVisual.X - coinExpected.X) < 0.01f && Math.Abs(coinVisual.Y - coinExpected.Y) < 0.01f
					&& Math.Abs(coinVisual.Width - coinExpected.Width) < 0.01f && Math.Abs(coinVisual.Height - coinExpected.Height) < 0.01f
					&& Math.Abs(coinTarget.VisualCenterX - coinExpected.CenterX) < 0.01f && Math.Abs(coinTarget.VisualRadius - coinExpected.Radius) < 0.01f;
				SpellTarget fallbackTarget = new SpellTarget { Kind = SpellEntityKind.Coin };
				ModVisualBounds fbBounds = fallbackTarget.VisualBounds;
				bool fallbackOk = fbBounds.IsValid && fbBounds.Width == 24f && fbBounds.Height == 24f && Math.Abs(fallbackTarget.VisualCenterX - fbBounds.CenterX) < 0.01f;
				object wb0 = NewBoard(100);
				ModGridItem wall0 = ModGridItemApi.Spawn(wb0, "magic_edition:ice_wall", 3, 1);
				int cix, ciy, ciw, cih; ModNativeWorldApi.GetCellBounds(wb0, 1, 3, out cix, out ciy, out ciw, out cih);
				SpellTarget wallTarget = new SpellTarget { Kind = SpellEntityKind.GridItem, GridItem = wall0 };
				ModVisualBounds wallVisual = wallTarget.VisualBounds;
				bool wallOk = wall0 != null && wallVisual.IsValid && (int)Math.Round(wallVisual.X) == cix && (int)Math.Round(wallVisual.Y) == ciy
					&& (int)Math.Round(wallVisual.Width) == ciw && (int)Math.Round(wallVisual.Height) == cih;
				Check("S03 visual bounds math + SpellTarget coin/grid item bounds follow rendered image (ice wall = full cell)", mathOk && inflateOk && coinOk && fallbackOk && wallOk);

				int fxDraws = 0;
				string ns = ModWorldRenderOrderApi.Register("selftest_fx", ModWorldRenderLayer.BeforePlants, delegate(ModDrawContext d) { fxDraws++; });
				int z; bool gotZ = ModWorldRenderOrderApi.TryGetZOrder("selftest_fx", out z);
				bool regOk = !string.IsNullOrEmpty(ns) && ns.EndsWith(":selftest_fx", StringComparison.Ordinal) && gotZ && z == ModWorldRenderLayer.BeforePlants && fxDraws == 0;
				string ns2 = ModWorldRenderOrderApi.Register("selftest_fx", ModWorldRenderLayer.Zombies - 1, delegate(ModDrawContext d) { fxDraws++; });
				int z2; bool setOk = ns2 == ns && ModWorldRenderOrderApi.TryGetZOrder("selftest_fx", out z2) && z2 == ModWorldRenderLayer.Zombies - 1
					&& ModWorldRenderOrderApi.SetZOrder("selftest_fx", ModWorldRenderLayer.BeforePlants)
					&& ModWorldRenderOrderApi.TryGetZOrder("selftest_fx", out z2) && z2 == ModWorldRenderLayer.BeforePlants
					&& ModWorldRenderOrderApi.GetRegisteredIds().Count(id => id.EndsWith(":selftest_fx", StringComparison.Ordinal)) == 1;
				Check("S04 world render order register/update/SetZOrder/single entry per id", regOk && setOk);

				bool layersOk = ModWorldRenderLayer.ForRow(ModWorldRenderLayer.Plants, 2) == 302000 + 20000
					&& ModWorldRenderLayer.BeforePlants < ModWorldRenderLayer.Plants && ModWorldRenderLayer.Plants < ModWorldRenderLayer.Zombies
					&& ModWorldRenderLayer.Zombies < ModWorldRenderLayer.Top && ModWorldRenderLayer.Top < ModWorldRenderLayer.TopUI;
				ModGridItemDefinition iceDef = ModGridItemApi.GetGridItemDefinition("magic_edition:ice_wall");
				ModGridItem ice = ModGridItemApi.Spawn(wb0, "magic_edition:ice_wall", 4, 2);
				ModCoin topCoin = ModCoinApi.Spawn(wb0, "magic_edition:sun_drop", 420, 200, 0, 0);
				bool zDefOk = iceDef != null && iceDef.WorldZOrder == ModWorldRenderLayer.BeforePlants && ice != null && ice.WorldZOrder == ModWorldRenderLayer.BeforePlants
					&& topCoin != null && topCoin.WorldZOrder == ModWorldRenderLayer.Top;
				Check("S05 WorldZOrder definitions/instances (ice wall BeforePlants, coin default Top) + layer constants", layersOk && zDefOk);

				bool? prevScene = ModUIApi.TestLevelSceneOverride;
				ModUIApi.TestLevelSceneOverride = true; // 无头自检无真实 App：按关卡场景执行世界绘制排序断言
				try
				{
				object rb = NewBoard(100);
				ModGridItem rwall = ModGridItemApi.Spawn(rb, "magic_edition:ice_wall", 3, 1);
				ModCoin rcoin = ModCoinApi.Spawn(rb, "magic_edition:sun_drop", 300, 200, 0, 0);
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type rwType = lawn.GetTypes().First(t => t.Name == "ModWorldRuntime");
				Type riType = lawn.GetTypes().First(t => t.Name == "RenderItem");
				MethodInfo collect = rwType.GetMethod("CollectRenderItems", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
				FieldInfo fZ = riType.GetField("mZPos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				FieldInfo fType = riType.GetField("mRenderObjectType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				FieldInfo fGrid = riType.GetField("mModGridItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				FieldInfo fCoin = riType.GetField("mModCoin", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				FieldInfo fReg = riType.GetField("mModWorldDraw", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				Array arr = Array.CreateInstance(riType, 16);
				for (int i = 0; i < 16; i++) arr.SetValue(RuntimeHelpers.GetUninitializedObject(riType), i);
				object[] cargs = new object[] { rb, arr, 0 };
				collect.Invoke(null, cargs);
				int count = (int)cargs[2];
				int idxWall = -1, idxSelf = -1, idxCoin = -1;
				for (int i = 0; i < count; i++)
				{
					object it = arr.GetValue(i);
					if (ReferenceEquals(fGrid.GetValue(it), rwall)) idxWall = i;
					else if (ReferenceEquals(fCoin.GetValue(it), rcoin)) idxCoin = i;
					else { object regObj = fReg.GetValue(it); ModWorldDrawRegistration r = regObj as ModWorldDrawRegistration; if (r != null && r.Id == "selftest_fx") idxSelf = i; }
				}
				bool firstOrder = idxWall >= 0 && idxSelf >= 0 && idxCoin >= 0 && idxSelf < idxWall && idxWall < idxCoin;
				bool firstZ = firstOrder && (int)fZ.GetValue(arr.GetValue(idxWall)) == ModWorldRenderLayer.BeforePlants && (int)fZ.GetValue(arr.GetValue(idxSelf)) == ModWorldRenderLayer.BeforePlants && (int)fZ.GetValue(arr.GetValue(idxCoin)) == ModWorldRenderLayer.Top;
				bool firstType = firstOrder && fType.GetValue(arr.GetValue(idxWall)).ToString() == "RENDER_ITEM_MOD_GRID_ITEM" && fType.GetValue(arr.GetValue(idxSelf)).ToString() == "RENDER_ITEM_MOD_WORLD_DRAW" && fType.GetValue(arr.GetValue(idxCoin)).ToString() == "RENDER_ITEM_MOD_COIN";
				// 运行时改 WorldZOrder 立即生效：把冰墙提到僵尸层后，法术回调（BeforePlants）先画，冰墙与金币依次在后。
				rwall.WorldZOrder = ModWorldRenderLayer.Zombies;
				Array arr2 = Array.CreateInstance(riType, 16);
				for (int i = 0; i < 16; i++) arr2.SetValue(RuntimeHelpers.GetUninitializedObject(riType), i);
				object[] cargs2 = new object[] { rb, arr2, 0 };
				collect.Invoke(null, cargs2);
				int count2 = (int)cargs2[2];
				int jWall = -1, jSelf = -1, jCoin = -1;
				for (int i = 0; i < count2; i++)
				{
					object it = arr2.GetValue(i);
					if (ReferenceEquals(fGrid.GetValue(it), rwall)) jWall = i;
					else if (ReferenceEquals(fCoin.GetValue(it), rcoin)) jCoin = i;
					else { object regObj = fReg.GetValue(it); ModWorldDrawRegistration r = regObj as ModWorldDrawRegistration; if (r != null && r.Id == "selftest_fx") jSelf = i; }
				}
				bool secondOrder = jSelf >= 0 && jWall >= 0 && jCoin >= 0 && jSelf < jWall && jWall < jCoin && (int)fZ.GetValue(arr2.GetValue(jWall)) == ModWorldRenderLayer.Zombies;
				string dbgTypes = string.Empty;
				for (int i = 0; i < count && i < 8; i++) dbgTypes += fType.GetValue(arr.GetValue(i)) + "@" + fZ.GetValue(arr.GetValue(i)) + ",";
				Check("S06 CollectRenderItems sorts WorldZOrder entries into board z list (custom draw before objects, coin top; dynamic WorldZOrder) [count=" + count + " iw=" + idxWall + " is=" + idxSelf + " ic=" + idxCoin + " j=" + jSelf + "/" + jWall + "/" + jCoin + " types=" + dbgTypes + " ok=" + firstOrder + "/" + firstZ + "/" + firstType + "/" + secondOrder + "]", firstOrder && firstZ && firstType && secondOrder);

				}
				finally { ModUIApi.TestLevelSceneOverride = prevScene; }
				bool unreg = ModWorldRenderOrderApi.Unregister("selftest_fx") && !ModWorldRenderOrderApi.Unregister("selftest_fx")
					&& !ModWorldRenderOrderApi.TryGetZOrder("selftest_fx", out z2) && ModWorldRenderOrderApi.GetRegisteredIds().All(id => !id.EndsWith(":selftest_fx", StringComparison.Ordinal))
					&& ModWorldRenderOrderApi.ClearByOwner("selftest_no_such_owner") == 0;
				Check("S07 unregister removes entry, idempotent, unknown owner clear no-op", unreg);
			});
		}

	}
}
