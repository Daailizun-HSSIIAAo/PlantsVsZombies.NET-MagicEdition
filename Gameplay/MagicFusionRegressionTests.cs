using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Spells;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Gameplay
{
	/// <summary>跨内容层与引擎的回归用例，使用独立档案和测试棋盘。</summary>
	public static class MagicFusionRegressionTests
	{
		private const string Owner = "magic_fusion_regression";
		private const int InitialArchetype = 187001, FinalArchetype = 187002;

		public static void Run()
		{
			object previous = MagicFactionEnergy.ActiveBoard;
			string path = Path.Combine(Path.GetTempPath(), "magic_fusion_" + Guid.NewGuid().ToString("N") + ".json");
			try
			{
				MagicProfileStore.WithTestProfile(path, () =>
				{
					MagicSelfTest.Section("energy board lifetime", BoardLifetime);
					MagicSelfTest.Section("held spells and death", BindingRewards);
					MagicSelfTest.Section("rolled spell schedule", RollRoundTrip);
					MagicSelfTest.Section("fusion definitions and persistence", FusionRoundTrip);
					MagicSelfTest.Section("initial archetype fallback", InitialRule);
				});
			}
			finally
			{
				SpellFusion.RemoveRecipesByOwner(Owner);
				MagicSpellCatalog.RemoveByOwner(Owner);
				MagicFactionEnergy.SetActiveBoard(previous);
				if (File.Exists(path)) File.Delete(path);
			}
		}

		private static SpellDefinition Spell(string id, string school, Action onCast = null, bool passive = true)
		{
			return MagicSpellCatalog.Register(new SpellDefinition
			{
				Id = Owner + ":" + id, OwnerId = Owner, Name = id, SchoolId = school,
				UsableBy = passive ? SpellUsageFlags.Zombie : SpellUsageFlags.Player,
				Targeting = SpellTargetingMode.None, Cost = new NoneCost(),
				Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant },
				Effect = new ActionEffect(ctx => onCast?.Invoke())
			});
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference AbandonedBoard()
		{
			object board = MagicSelfTest.NewBoard(0);
			MagicFactionEnergy.SetActiveBoard(board);
			MagicFactionEnergy.GetEnergy(board, "fire");
			MagicFactionEnergy.SetActiveBoard(null);
			return new WeakReference(board);
		}

		private static void BoardLifetime()
		{
			WeakReference abandoned = AbandonedBoard();
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			MagicSelfTest.Check("R05 energy table releases unreachable boards", !abandoned.IsAlive);

			object old = MagicSelfTest.NewBoard(0), current = MagicSelfTest.NewBoard(0);
			MagicFactionEnergy.SetActiveBoard(old);
			MagicFactionEnergy.SetActiveBoard(current);
			MagicGameplay.ClearBoardRuntime(old);
			bool keptNew = ReferenceEquals(current, MagicFactionEnergy.ActiveBoard);
			MagicGameplay.ClearBoardRuntime(current);
			MagicSelfTest.Check("R05 exit clears only its own active pointer", keptNew && MagicFactionEnergy.ActiveBoard == null);
		}

		private static void BindingRewards()
		{
			object board = MagicSelfTest.NewBoard(0);
			try
			{
				object z = MagicSelfTest.AddZombie(board, 300, 1, 300, 160, 12001);
				SpellTarget target = SpellBindings.FindRawTarget(board, SpellEntityKind.Zombie, z);
				SpellDefinition fire = Spell("bound", "fire"), water = Spell("death", "water");
				SpellBindingHandle interval = SpellBindings.BindInterval(board, target, fire, 90);
				MagicSelfTest.Check("R10 binding-only zombie has a visible spell",
					interval != null && interval.IsActive && SpellBindings.GetAll(board).Single().Active
					&& ZombieSpellRollModule.GetHeldSpells(board, z).Single() == fire
					&& ZombieSpellStarRenderer.BuildMarkers(board).Single().SpellId == fire.Id);
				SpellBindingHandle death = SpellBindings.BindOnDeath(board, target, water);
				ZombieSpellRollModule.AttachSpellsToZombie(board, z, new List<SpellDefinition> { fire });
				MethodInfo raise = typeof(ModLevelEventApi).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
					.Single(m => m.Name == "RaiseZombie" && m.GetParameters().Length == 3);
				raise.Invoke(null, new object[] { board, z, ModLevelEventKind.ZombieDied });
				MagicSelfTest.Check("R10 death rewards include death binding and deduplicate mixed ownership",
					death != null && !death.IsActive && MagicFactionEnergy.GetEnergy(board, "water") == 1f
					&& MagicFactionEnergy.GetEnergy(board, "fire") == 1f);
			}
			finally { MagicGameplay.ClearBoardRuntime(board); }
		}

		private static void RollRoundTrip()
		{
			object src = MagicSelfTest.NewBoard(0), dst = MagicSelfTest.NewBoard(0);
			try
			{
				List<string> casts = new List<string>();
				SpellDefinition a = Spell("rollA", "fire", () => casts.Add("A")), b = Spell("rollB", "water", () => casts.Add("B"));
				object z = MagicSelfTest.AddZombie(src, 300, 1, 300, 160, 12002);
				MagicSelfTest.AddZombie(dst, 300, 1, 300, 160, 12003);
				object loaded = MagicSelfTest.AddZombie(dst, 300, 1, 300, 160, 12002);
				SpellSystem.Tick(src, 100);
				ZombieSpellRollModule.AttachSpellsToZombie(src, z, new List<SpellDefinition> { a, b }, 45);
				SpellSystem.Tick(src, 123);
				string json = MagicGameplay.BuildRuntimeSnapshot(src);
				bool ok = MagicGameplay.RestoreRuntimeSnapshot(dst, json, out string error);
				MagicSelfTest.Check("R11 rolled spells reattach by entity ID in original order " + error,
					ok && ZombieSpellRollModule.GetHeldSpells(dst, loaded).SequenceEqual(new[] { a, b })
					&& ZombieSpellStarRenderer.BuildMarkers(dst).Select(m => m.SpellId).SequenceEqual(new[] { a.Id, b.Id }));
				int now = SpellSystem.GetCurrentTick(dst);
				Action<int> advance = delta => { SpellSystem.Tick(dst, now + delta); ZombieSpellRollModule.Tick(dst); };
				advance(36); bool before = casts.Count == 0;
				advance(37); bool first = casts.SequenceEqual(new[] { "A" });
				advance(62); bool second = casts.SequenceEqual(new[] { "A", "B" });
				advance(82);
				MagicSelfTest.Check("R11 remaining waits, repeat intervals and energy survive restore",
					before && first && second && casts.SequenceEqual(new[] { "A", "B", "A" })
					&& MagicFactionEnergy.NotifyZombieDied(dst, loaded).Count == 2);
				ZombieSpellRollModule.RemoveByOwner(Owner);
				MagicSelfTest.Check("R11 unloaded definitions stop casting", ZombieSpellRollModule.GetHeldSpells(dst, loaded).Count == 0);
			}
			finally { MagicGameplay.ClearBoardRuntime(src); MagicGameplay.ClearBoardRuntime(dst); }
		}

		private static void FusionRoundTrip()
		{
			object src = MagicSelfTest.NewBoard(0), dst = MagicSelfTest.NewBoard(0);
			string materialKey = Owner + ":material";
			bool materialFactoryCalled = false;
			try
			{
				SpellDefinition a = Spell("a", "fire", passive: false), b = Spell("b", "water", passive: false);
				SpellFusionRecipe recipe = SpellFusion.RegisterRecipe(new SpellFusionRecipe
				{
					Id = Owner + ":recipe", OwnerId = Owner, ResultSpellId = Owner + ":product", Materials = new List<string> { a.Id, b.Id }
				});
				SpellDefinition old = Spell("product", "fire", passive: false);
				bool lateOk = old.FusionOnly && old.SchoolId == SpellFusion.SchoolId && old.Power == 1.5f;
				SpellDefinition product = Spell("product", "wind", passive: false);
				MagicSelfTest.Check("R14 late and replacement definitions get product metadata",
					lateOk && !old.FusionOnly && old.SchoolId == "fire" && old.Power == 1f
					&& product.FusionOnly && product.SchoolId == SpellFusion.SchoolId && product.Power == 1.5f);

				object z = MagicSelfTest.AddZombie(src, 300, 1, 300, 160, 12004);
				object restored = MagicSelfTest.AddZombie(dst, 300, 1, 300, 160, 12004);
				SpellTarget target = SpellBindings.FindRawTarget(src, SpellEntityKind.Zombie, z);
				SpellTarget loaded = SpellBindings.FindRawTarget(dst, SpellEntityKind.Zombie, restored);
				SpellBindings.RegisterPersistFactory(materialKey, ctx => { materialFactoryCalled = true; return null; });
				SpellBindings.BindActive(src, target, a, new SpellBindingOptions { PersistId = materialKey, CountActiveCasts = false, MaxCasts = 2 });
				SpellBindings.BindActive(src, target, b, new SpellBindingOptions { PersistId = Owner + ":other" });
				int fused = SpellFusion.ProcessBoardBindings(src);
				string json = MagicGameplay.BuildRuntimeSnapshot(src);
				bool ok = MagicGameplay.RestoreRuntimeSnapshot(dst, json, out string error);
				SpellBindingInfo info = SpellBindings.GetAll(dst).SingleOrDefault();
				MagicSelfTest.Check("R12 only product persists without invoking material factory " + error,
					fused == 1 && ok && !materialFactoryCalled && info != null && info.Spell == product
					&& !string.IsNullOrEmpty(info.PersistId) && info.PersistId != materialKey);
				MagicSelfTest.Check("R13 opt-out survives JSON without restore factory",
					SpellBindings.CastActive(dst, loaded, product) && SpellBindings.GetAll(dst).Single().CastsDone == 0);
				JObject legacy = JObject.Parse(json);
				((JObject)legacy["bindings"][0]).Remove("countActiveCasts");
				MagicSelfTest.Check("R13 legacy bindings count by default and respect remaining casts",
					MagicGameplay.RestoreRuntimeSnapshot(dst, legacy.ToString(), out error)
					&& SpellBindings.CastActive(dst, loaded, product) && SpellBindings.GetAll(dst).Single().CastsDone == 1
					&& SpellBindings.CastActive(dst, loaded, product) && SpellBindings.GetAll(dst).Length == 0);

				SpellFusionRecipe second = recipe.Clone();
				second.Id += ":second";
				SpellFusion.RegisterRecipe(second);
				SpellFusion.UnregisterRecipe(recipe.Id);
				bool stillProduct = product.FusionOnly && product.SchoolId == SpellFusion.SchoolId;
				SpellFusion.UnregisterRecipe(second.Id);
				MagicSelfTest.Check("R14 last recipe removal restores declaration",
					stillProduct && !product.FusionOnly && product.SchoolId == "wind" && product.Power == 1f);
			}
			finally
			{
				SpellBindings.UnregisterPersistFactory(materialKey);
				MagicGameplay.ClearBoardRuntime(src);
				MagicGameplay.ClearBoardRuntime(dst);
			}
		}

		private static void InitialRule()
		{
			object board = MagicSelfTest.NewBoard(0);
			try
			{
				SpellDefinition selected = Spell("initial", "earth");
				ZombieSpellRollModule.SetArchetypeRule(InitialArchetype, new ZombieSpellRollRule
				{
					Enabled = true, Probabilities = new[] { 1f }, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(selected.Id) }
				});
				object zombie = MagicSelfTest.AddZombie(board, 300, 1, 300, 160, 12005);
				ZombieSpellRollModule.OnEliteWavesPostSpawn(new
				{
					Board = board, Zombie = zombie, SystemKind = 2, InitialArchetypeId = InitialArchetype, FinalArchetypeId = FinalArchetype
				});
				MagicSelfTest.Check("R15 transformed zombie falls back to initial archetype",
					ZombieSpellRollModule.GetHeldSpells(board, zombie).SingleOrDefault() == selected);
			}
			finally
			{
				ZombieSpellRollModule.ClearArchetypeRule(InitialArchetype);
				MagicGameplay.ClearBoardRuntime(board);
			}
		}
	}
}
