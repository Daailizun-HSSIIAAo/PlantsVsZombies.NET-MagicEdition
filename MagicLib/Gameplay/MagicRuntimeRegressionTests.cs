using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using MagicEdition.Spells;
using static MagicEdition.Gameplay.MagicSelfTest;

namespace MagicEdition.Gameplay
{
	internal static class MagicRuntimeRegressionTests
	{
		private const string Owner = "magic_runtime_test";
		private const string Mana = "magic_edition:mana";
		private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

		public static void Run()
		{
			string path = Path.Combine(Path.GetTempPath(), "magic-runtime-" + Guid.NewGuid().ToString("N") + ".json");
			try
			{
				MagicGameplay.SetClockForTests(0);
				MagicProfileStore.WithTestProfile(path, () =>
				{
					Section("board simulation clock and profile", BoardClock);
					Section("hot load, stage win and invalid snapshot", Boundaries);
					Section("resource regeneration", Regen);
					Section("charge preflight", Charges);
					Section("declarative autocast and fairness", Scheduling);
				});
			}
			finally
			{
				MagicSpellCatalog.RemoveByOwner(Owner);
				MagicGameplay.SetObservedBoardForTests(null);
				File.Delete(path);
			}
		}

		private static SpellDefinition Define(string name, Action<SpellContext> apply)
		{
			return MagicSpellCatalog.Register(new SpellDefinition
			{
				Id = Owner + ":" + name, OwnerId = Owner, StartsUnlocked = true, Targeting = SpellTargetingMode.None,
				Effect = new ActionEffect(apply), Cost = new NoneCost()
			});
		}

		private static void BoardClock()
		{
			object board = NewBoard(0), app = Get(board, "mApp");
			FieldInfo global = typeof(ModHooks).Assembly.GetType("Sexy.GlobalStaticVars").GetField("gSexyAppBase");
			object previous = global.GetValue(null);
			MethodInfo frame = typeof(MagicGameplay).GetMethod("OnUpdateFrame", PrivateStatic);
			MethodInfo start = typeof(MagicGameplay).GetMethod("OnLevelStarted", PrivateStatic);
			MethodInfo simulate = typeof(ModHooks).GetMethod("RunUpdateGameObjectsPostfix", PrivateStatic);
			var step = new ModUpdateGameObjectsArgs { Instance = board, Level = 1 };
			void Update(int n) => frame.Invoke(null, new object[] { null, new ModFrameEventArgs { FrameCount = n } });
			void Step() => simulate.Invoke(null, new object[] { step });
			try
			{
				global.SetValue(null, app);
				Type scene = Get(app, "mGameScene").GetType();
				Set(app, "mGameScene", Enum.Parse(scene, "SCENE_LEVEL_INTRO"));
				MagicProfileStore.Current.PersistentResources[Mana] = 42;
				Update(120);
				Step();
				MagicGameplay.SyncProfileIfReady(board);
				Check("RT01 intro cannot write back or advance", MagicProfileStore.Current.PersistentResources[Mana] == 42 && SpellSystem.GetCurrentTick(board) == 0);
				start.Invoke(null, new object[] { null, new ModBoardEventArgs { Board = board, Level = 1 } });
				Set(app, "mGameScene", Enum.Parse(scene, "SCENE_PLAYING"));
				Check("RT02 level starts with prior mana", ResourceRegistry.Get(board, Mana) == 42);
				int fires = 0;
				SpellDefinition d = Define("delayed", _ => fires++);
				d.Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Delayed, DelayedTicks = 3 };
				d.CooldownTicks = 8;
				bool cast = SpellSystem.Cast(board, d, null, default);
				Step();
				Set(board, "mPaused", true);
				Step();
				for (int i = 121; i <= 240; ++i) Update(i);
				Set(board, "mPaused", false);
				ModPanel panel = ModUIApi.AddPanel(new ModPanelSpec { Id = "runtime_test_pause", Width = 80, Height = 80, PauseGame = true, VisibleIn = ModUIVisibility.Always });
				try
				{
					Step();
					Check("RT03 app frames and UI pause freeze delayed casts and cooldown", cast && ModUIApi.IsGamePausedByUI &&
						fires == 0 && SpellSystem.GetCurrentTick(board) == 1 && SpellSystem.GetCooldownRemaining(board, d.Id) == 7);
				}
				finally { panel?.Close(); }
				Update(241);
				Step();
				Check("RT04 no catch-up after pause", fires == 0 && SpellSystem.GetCurrentTick(board) == 2);
				Step();
				Check("RT05 third simulated step fires once", fires == 1 && SpellSystem.GetCurrentTick(board) == 3);
				for (int i = 4; i <= 120; i++) Step();
				Check("RT06 autosave on 120th simulation step", MagicProfileStore.Current.PersistentResources[Mana] == 66);
				MagicGameplay.ClearBoardRuntime(board);
				Update(360);
				Step();
				MagicGameplay.SyncProfileIfReady(board);
				Check("RT07 settled board cannot overwrite progress", MagicProfileStore.Current.PersistentResources[Mana] == 66 && SpellSystem.GetCurrentTick(board) == 0);
			}
			finally
			{
				global.SetValue(null, previous);
				MagicGameplay.ClearBoardRuntime(board);
				MagicGameplay.SetObservedBoardForTests(null);
			}
		}

		private static void Boundaries()
		{
			object board = NewBoard(0), app = Get(board, "mApp");
			Type mode = Get(app, "mGameMode").GetType();
			Set(app, "mGameMode", Enum.Parse(mode, "GAMEMODE_SURVIVAL_NORMAL_STAGE_1"));
			Set(app, "mGameScene", Enum.Parse(Get(app, "mGameScene").GetType(), "SCENE_PLAYING"));
			MagicProfileStore.Current.PersistentResources[Mana] = 58;
			int wins = MagicProfileStore.Current.Wins;
			MethodInfo win = typeof(MagicGameplay).GetMethod("OnLevelWon", PrivateStatic);
			void Win() => win.Invoke(null, new object[] { null, new ModBoardEventArgs { Board = board, Level = 1 } });
			void Step() => MagicGameplay.OnBoardStep(new ModUpdateGameObjectsArgs { Instance = board, Level = 1 });
			try
			{
				Set(board, "mPaused", true);
				MagicGameplay.AttachCurrentGame(board);
				Step();
				Check("RT18 paused hot load applies profile but freezes time", ResourceRegistry.Get(board, Mana) == 58 && SpellSystem.GetCurrentTick(board) == 0);
				Set(board, "mPaused", false);
				Step();
				Set(board, "mLevelAwardSpawned", true);
				Win();
				Set(board, "mLevelAwardSpawned", false);
				Step();
				Check("RT19 intermediate victory keeps the simulation alive", MagicProfileStore.Current.Wins == wins && SpellSystem.GetCurrentTick(board) == 2);
				Set(board, "mModSettled", true);
				Win();
				Win();
				Step();
				Check("RT20 final victory pays once and stops simulation", MagicProfileStore.Current.Wins == wins + 1 && SpellSystem.GetCurrentTick(board) == 0);
				string broken = "{'v':1,'resources':{'magic_edition:mana':2},'cooldowns':{'first':10,'broken':'oops'}}";
				bool loaded = MagicGameplay.RestoreRuntimeSnapshot(board, broken, out string error);
				Check("RT21 malformed late field cannot leak partial state", !loaded && !string.IsNullOrEmpty(error) &&
					MagicProfileStore.Current.PersistentResources[Mana] == 58 && ResourceRegistry.Get(board, Mana) == 58 &&
					SpellSystem.GetCooldownRemaining(board, "first") == 0);
			}
			finally
			{
				MagicGameplay.ClearBoardRuntime(board);
				MagicGameplay.SetObservedBoardForTests(null);
			}
		}

		private static void Regen()
		{
			object a = NewBoard(0), b = NewBoard(0), restored = NewBoard(0);
			ResourceRegistry.Set(a, Mana, 40);
			ResourceRegistry.Set(b, Mana, 40);
			for (int tick = 100; tick <= 110; tick++) ResourceRegistry.Tick(a, tick);
			ResourceRegistry.Tick(b, 100);
			ResourceRegistry.Tick(b, 110);
			Check("RT08 ten individual steps equal one batch", ResourceRegistry.Get(a, Mana) == 42 && ResourceRegistry.Get(b, Mana) == 42);
			ResourceRegistry.Tick(a, 114);
			bool loaded = MagicGameplay.RestoreRuntimeSnapshot(restored, MagicGameplay.BuildRuntimeSnapshot(a), out _);
			ResourceRegistry.Tick(restored, 1);
			ResourceRegistry.Tick(restored, 1);
			Check("RT09 retain partial interval on load and ignore duplicate tick", loaded && ResourceRegistry.Get(restored, Mana) == 43);
			ResourceRegistry.Set(a, Mana, 100);
			ResourceRegistry.Tick(a, 118);
			ResourceRegistry.Set(a, Mana, 40);
			ResourceRegistry.Tick(a, 119);
			Check("RT10 no regeneration credit while full", ResourceRegistry.Get(a, Mana) == 40);
		}

		private static void Charges()
		{
			object board = NewBoard(0);
			var view = new SpellBoard(board);
			SpellDefinition d = Define("charges", _ => { });
			d.ChargeBankMax = d.ChargeInitial = 3;
			d.Cost = new ChargeCost(1);
			MagicLevelLoadout.SetBoardSpells(board, d.Id);
			object other = NewBoard(0);
			var preflight = new SpellCast { Definition = d };
			Check("RT22 cost preflight reads initial pool without spending", d.Cost.CanAfford(other, preflight) &&
				SpellSystem.GetMaxCharges(other, d.Id) == 0 && d.Cost.TryPay(other, preflight) && SpellSystem.GetCharges(other, d.Id) == 2);
			Check("RT11 UI preflight shows initial charges without changing state", MagicSpellInput.PrecheckRelease(d, view) == string.Empty &&
				MagicSpellInput.CastStateText(d, view).Contains("3/3") && SpellSystem.GetMaxCharges(board, d.Id) == 0);
			bool ok = true;
			for (int i = 0; i < 3; i++) ok &= SpellSystem.Cast(board, d, null, default);
			Check("RT12 exhausted charge bank blocks fourth release", ok && SpellSystem.GetCharges(board, d.Id) == 0 &&
				MagicSpellInput.PrecheckRelease(d, view) == "充能耗尽" && !SpellSystem.Cast(board, d, null, default));
			object dst = NewBoard(0);
			bool restored = MagicGameplay.RestoreRuntimeSnapshot(dst, MagicGameplay.BuildRuntimeSnapshot(board), out _);
			Check("RT13 exhausted charges survive load", restored && SpellSystem.GetAvailableCharges(dst, d) == 0 && !SpellSystem.Cast(dst, d, null, default));
		}

		private static void Scheduling()
		{
			object src = NewBoard(0), dst = NewBoard(0);
			AddProjectile(src, 1, 400, 200, 117);
			AddProjectile(dst, 1, 410, 200, 117);
			int casts = 0;
			void Register(string id)
			{
				var def = Define(id, _ => casts++);
				def.Activation = SpellActivationMode.Passive;
				def.HasAutoCast = true;
				def.AutoCastTargetKind = "projectile";
				def.AutoCastTargetId = new SpellBoard(src).GetProjectiles()[0].Projectile.Type.ToString();
				def.AutoCastMaxCasts = 1;
				def.AutoCastIntervalTicks = 100;
				def.AutoCastInitialDelayTicks = def.AutoCastJitterTicks = 0;
			}
			Register("auto1");
			Register("auto2");
			void Advance(object b)
			{
				for (int i = 1; i <= 5; i++) { MagicGameplay.SyncDeclarativeAutoCasts(b); SpellSystem.Tick(b, i); }
			}
			Advance(src);
			Check("RT14 one lifetime cast per entity and spell", casts == 2 && SpellAutoCastApi.GetAll(src).Length == 0);
			Register("auto1");
			MagicGameplay.SyncDeclarativeAutoCasts(src);
			SpellSystem.Tick(src, 6);
			Check("RT23 replacing a definition cannot bypass lifetime cap", casts == 2 && SpellAutoCastApi.ExportSnapshots(src).Length == 2);
			bool restored = MagicGameplay.RestoreRuntimeSnapshot(dst, MagicGameplay.BuildRuntimeSnapshot(src), out _);
			Advance(dst);
			Check("RT15 both exhausted registrations survive load", restored && casts == 2 && SpellAutoCastApi.ExportSnapshots(dst).Length == 2);
			AddProjectile(dst, 1, 480, 200, 118);
			MagicGameplay.SyncDeclarativeAutoCasts(dst);
			SpellSystem.Tick(dst, 6);
			Check("RT16 replacement entity gets its own allowance", casts == 4);

			int priorLimit = SpellAutoCastApi.MaxCastsPerTick;
			try
			{
				object board = NewBoard(0);
				AddZombie(board, 100, 1, 400, 200, 333);
				var target = new SpellBoard(board).GetZombies()[0];
				SpellAutoCastApi.MaxCastsPerTick = 1;
				for (int i = 0; i < 2; ++i)
				{
					var def = Define("fair" + i, _ => { });
					def.Activation = SpellActivationMode.Passive;
					SpellAutoCastApi.Register(board, target, def, 1);
				}
				for (int tick = 1; tick <= 100; tick++) SpellSystem.Tick(board, tick);
				var entries = SpellAutoCastApi.GetAll(board);
				Check("RT17 equal intervals share budget fairly", entries.Length == 2 && entries.All(e => e.CastsDone == 50));
			}
			finally { SpellAutoCastApi.MaxCastsPerTick = priorLimit; }
		}
	}
}
