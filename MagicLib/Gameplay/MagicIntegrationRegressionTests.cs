using System;
using System.IO;
using System.Linq;
using Lawn.Modding;
using MagicEdition.Spells;
using static MagicEdition.Gameplay.MagicSelfTest;

namespace MagicEdition.Gameplay
{
	internal static class MagicIntegrationRegressionTests
	{
		private const string Owner = "magic_integration_test";
		private static SpellDefinition Def(string id, Action<SpellContext> effect = null,
			SpellLifecycleMode mode = SpellLifecycleMode.Instant) => new SpellDefinition
		{
			Id = Owner + ":" + id, OwnerId = Owner, StartsUnlocked = true,
			Targeting = SpellTargetingMode.None, Activation = SpellActivationMode.Passive,
			Lifecycle = new SpellLifecycle { Mode = mode, DurationTicks = 100 },
			Effect = new ActionEffect(effect)
		};

		private static void Unload(string id) =>
			MagicGameplay.OnAnyModUnloading(null, new ModLifecycleEventArgs { Mod = new ModInfo { Id = id } });

		public static void Run()
		{
			try
			{
				Section("profile fallback", Profile);
				Section("real release and selected target", Release);
				Section("binding isolation and fairness", Bindings);
				Section("binding dispatch snapshots", BindingSnapshots);
				Section("dense binding and star snapshots", DenseBindings);
				Section("actual payment and cooldown ownership", Costs);
				Section("nested graphs and staged content", Graphs);
				Section("runtime owner teardown and restore", Lifetime);
			}
			finally { Unload(Owner); }
		}

		private static void Profile()
		{
			string path = Path.Combine(Path.GetTempPath(), "profile-read-" + Guid.NewGuid().ToString("N") + ".json");
			try
			{
				MagicProfileStore.WithTestProfile(path, () =>
				{
					MagicProfileStore.Reload().Wins = 42;
					Check("D03 first launch can save", MagicProfileStore.Save());
					byte[] original = File.ReadAllBytes(path);
					using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
					{
						MagicProfileStore.Reload();
						Check("D03 locked profile stays protected", MagicProfileStore.IsReadOnly && !MagicProfileStore.Save());
					}
					Check("D03 retry reads original without overwriting", !MagicProfileStore.Save() &&
						MagicProfileStore.Current.Wins == 42 && File.ReadAllBytes(path).SequenceEqual(original));
					foreach (string bad in new[] { "", "{", new string('x', MagicProfileStore.MaxProfileBytes + 1) })
					{
						File.WriteAllText(path, bad);
						MagicProfileStore.Reload().Wins = 5;
						Check("D03 preserves invalid profile length " + bad.Length, !MagicProfileStore.Save() &&
							MagicProfileStore.IsReadOnly && File.ReadAllText(path) == bad);
					}
					File.WriteAllBytes(path, original);
					Check("D03 explicit recovery", MagicProfileStore.Reload().Wins == 42 && MagicProfileStore.Save());
				});
			}
			finally { File.Delete(path); }
		}

		private static ModUIWorldPoint Hit(SpellBoard board, SpellTarget target) => new ModUIWorldPoint
		{
			Board = board.BoardObject, Valid = true, Row = target.Row, Col = target.Col,
			X = (int)target.VisualCenterX, Y = (int)target.VisualCenterY
		};

		private static void Release()
		{
			object b = NewBoard(100);
			object previous = MagicUI.TestBoardOverride;
			MagicUI.TestBoardOverride = b;
			try
			{
				AddPlant(b, 10, 1, 1, 200, 200, 401);
				AddPlant(b, 300, 1, 4, 400, 200, 402);
				AddZombie(b, 150, 1, 620, 200, 403);
				var board = new SpellBoard(b);
				string json = @"{'schemaVersion':1,'spells':[{'id':'snap','targeting':'entity',
					'release':{'mode':'object','predicate':'target.kind.zombie'},'effectGraph':[{'op':'damage','amount':10}]}]}";
				MagicContentLoader.LoadJson(json, ownerId: Owner);
				var snap = MagicSpellCatalog.Get(Owner + ":snap");
				var blood = Def("blood");
				blood.Activation = SpellActivationMode.Active;
				blood.Targeting = SpellTargetingMode.Entity;
				blood.ReleaseRule = SpellReleaseRules.Rule(SpellReleaseMode.Object, "target.kind.plant");
				blood.Cost = new HealthCost(25);
				MagicSpellCatalog.Register(blood);
				MagicLevelLoadout.SetBoardSpells(b, blood.Id, snap.Id);
				var plants = board.GetPlants();
				Check("S01 object release damages only selected zombie",
					MagicSpellInput.CastAtHit(snap.Id, Hit(board, board.GetZombies()[0]), true) &&
					board.GetZombies()[0].Health == 140 && plants[1].Health == 300 && plants[0].Health == 10);
				Check("S11 a later affordable plant allows targeting",
					MagicSpellInput.PrecheckRelease(blood, board).Length == 0 &&
					!MagicSpellInput.CastAtHit(blood.Id, Hit(board, plants[0]), true) &&
					MagicSpellInput.CastAtHit(blood.Id, Hit(board, plants[1]), true) && plants[1].Health == 275);
				blood.Cost = new HealthCost(300);
				Check("S11 no affordable caster", MagicSpellInput.PrecheckRelease(blood, board).Length != 0);
			}
			finally { MagicUI.TestBoardOverride = previous; MagicGameplay.ClearBoardRuntime(b); }
		}

		private static void BindingSnapshots()
		{
			object b = NewBoard(100);
			try
			{
				object p = AddPlant(b, 100, 1, 1, 200, 200, 411);
				object z = AddZombie(b, 100, 1, 350, 200, 412);
				object shot = AddProjectile(b, 1, 300, 200, 413);
				var board = new SpellBoard(b);
				var all = board.GetAllTargets();
				Check("combined target snapshot preserves entity order", all.Length >= 3 &&
					ReferenceEquals(all[0].Plant.Plant, p) && ReferenceEquals(all[1].Zombie.Zombie, z) &&
					ReferenceEquals(all[2].Projectile.Projectile, shot));
				var target = board.GetZombies()[0];
				string trace = "";
				var tail = new SpellBindingOptions { CustomEventName = "outer" };
				void Listen(string name, string id, Action<SpellContext> action) =>
					SpellBindings.BindOnEvent(b, target, Def(id, action), SpellBindingTriggers.CustomEvent,
						new SpellBindingOptions { CustomEventName = name });
				Listen("outer", "first_outer", _ =>
				{
					trace += "a";
					tail.Triggers |= SpellBindingTriggers.CustomEvent;
					Listen("outer", "added_outer", _ => trace += "x");
					Listen("inner", "added_inner", _ => trace += "b");
					SpellBindings.NotifyCustomEvent(b, "inner", target);
				});
				SpellBindings.BindOnEvent(b, target, Def("tail", _ => trace += "c"), SpellBindingTriggers.Damaged, tail);
				int fired = SpellBindings.NotifyCustomEvent(b, "outer", target);
				Check("nested dispatch takes a fresh snapshot and outer dispatch reads live options", fired == 2 && trace == "abc");

				bool hit = false;
				var options = new SpellBindingOptions { BeforeCast = ctx => hit =
					ReferenceEquals(ctx.EventSource.Projectile.Projectile, shot) && ReferenceEquals(ctx.EventTarget.Zombie.Zombie, z) };
				SpellBindings.BindOnEvent(b, board.GetProjectiles()[0], Def("hit", _ => { }), SpellBindingTriggers.Damaged, options);
				SpellBindings.NotifyProjectileHit(b, shot, z);
				bool ignored = !hit;
				options.Triggers |= SpellBindingTriggers.ProjectileHit;
				SpellBindings.NotifyProjectileHit(b, shot, z);
				Check("projectile listener can be enabled in place and receives both entities", ignored && hit);

				// 同一实体上的第一个法术移动了施法者，第二个必须重新读取世界坐标。
				float secondX = float.NaN;
				SpellBindings.BindInterval(b, target, Def("move", _ => Set(z, "mPosX", 600f)), 1);
				var readAim = Def("moved", ctx => secondX = ctx.Cast.Aim.X);
				readAim.Targeting = SpellTargetingMode.Point;
				SpellBindings.BindInterval(b, target, readAim, 1);
				float firstX = target.X;
				SpellSystem.Tick(b, 1);
				SpellBindings.Tick(b);
				Check("a callback moving the bound entity invalidates its aim", secondX == target.X && firstX != secondX);
			}
			finally { MagicGameplay.ClearBoardRuntime(b); }
		}

		private static void DenseBindings()
		{
			object b = NewBoard(100);
			try
			{
				var spells = new[] { Def("white"), Def("green"), Def("red") };
				spells[0].Power = 1; spells[1].Power = 2; spells[2].Power = 4;
				SpellBindingHandle first = null;
				int count = 0;
				foreach (int size in new[] { 250, 500, 1000 })
				{
					for (int i = count; i < size; i++)
						AddZombie(b, 100, i % 5, 200 + i % 450, 100 + i % 5 * 65, 10000 + i);
					var zombies = new SpellBoard(b).GetZombies();
					for (; count < size; count++)
					{
						foreach (var spell in spells)
						{
							var h = SpellBindings.BindInterval(b, zombies[count], spell, 4000);
							first ??= h;
						}
					}
					SpellSystem.Tick(b, size);
					SpellBindings.Tick(b);
					var stars = ZombieSpellStarRenderer.BuildMarkers(b);
					bool order = stars.Count == 3 * size;
					for (int k = 0; order && k < stars.Count; k++)
						order = stars[k].SpellId == spells[k % 3].Id && stars[k].Power == spells[k % 3].Power;
					Check($"{3 * size} bindings retain every star in entity and spell order", order);
				}

				var all = new SpellBoard(b).GetZombies();
				first.Dispose();
				int removed = SpellBindings.Unregister(all[1]);
				Set(all[2].Zombie.Zombie, "mDead", true);
				SpellBindings.Tick(b);
				Check("handle, entity and death removal keep marker and public snapshots consistent",
					removed == 3 && SpellBindings.GetAll(b).Length == 2993 &&
					ZombieSpellStarRenderer.BuildMarkers(b).Count == 2993 &&
					ZombieSpellRollModule.GetHeldSpells(b, all[0].Zombie.Zombie).SequenceEqual(spells.Skip(1)) &&
					ZombieSpellRollModule.GetHeldSpells(b, all[1].Zombie.Zombie).Count == 0 &&
					ZombieSpellRollModule.GetHeldSpells(b, all[2].Zombie.Zombie).Count == 0);

				// 原始整数轮廓，先外轮廓与内凹线交替，再补五条外角线，最后填充中心。
				var vertices = new[] { (0,-5), (1,-2), (5,-2), (2,1), (3,4), (0,2), (-3,4), (-2,1), (-5,-2), (-1,-2) };
				var parts = ZombieSpellStarRenderer.BuildStarParts();
				int pos = 0;
				bool Next((int x, int y) from, (int x, int y) to, int width) =>
					parts[pos++] == from.x && parts[pos++] == from.y && parts[pos++] == to.x &&
					parts[pos++] == to.y && parts[pos++] == width;
				bool match = parts.Length == 105;
				for (int i = 0; match && i < 10; i++)
					match = Next(vertices[(i + 9) % 10], vertices[i], 1) && (i % 2 == 0 || Next((0,0), vertices[i], 2));
				for (int i = 0; match && i < 10; i += 2) match = Next((0,0), vertices[i], 2);
				Check("compiled star preserves all original strokes and central fill", match && Next((-2,-2), (4,4), 0));
			}
			finally { MagicGameplay.ClearBoardRuntime(b); }
		}

		private static void Bindings()
		{
			object b = NewBoard(100);
			AddZombie(b, 150, 1, 400, 200, 404);
			AddZombie(b, 150, 1, 600, 200, 405);
			var targets = new SpellBoard(b).GetZombies();
			SpellTarget t = targets[0];
			int limit = SpellBindings.MaxCastsPerTick;
			try
			{
				int fire = 0, ice = 0, other = 0;
				SpellBindings.BindOnEvent(b, t, Def("fire", c =>
				{
					if (++fire < 4) SpellBindings.NotifyCustomEvent(b, "fire", t);
				}), SpellBindingTriggers.CustomEvent, new SpellBindingOptions { CustomEventName = "fire", MaxCasts = 1, CooldownTicks = 100 });
				SpellBindings.BindOnEvent(b, t, Def("ice", c => ice++), SpellBindingTriggers.CustomEvent,
					new SpellBindingOptions { CustomEventName = "ice" });
				SpellBindings.BindOnEvent(b, targets[1], Def("other", c => other++), SpellBindingTriggers.CustomEvent,
					new SpellBindingOptions { CustomEventName = "fire" });
				SpellBindings.NotifyCustomEvent(b, "Fire", t);
				Check("S02 S05 source, name and passive recursion", fire == 1 && ice == 0 && other == 0);
				Check("S05 broadcast and empty name", SpellBindings.NotifyCustomEvent(b, "fire") == 1 &&
					other == 1 && ice == 0 && SpellBindings.NotifyCustomEvent(b, "") == 0);

				int before = 0, applied = 0;
				var active = Def("active", c => applied++);
				active.Activation = SpellActivationMode.Active;
				SpellBindings.BindActive(b, t, active, new SpellBindingOptions
				{
					MaxCasts = 2, CooldownTicks = 3,
					BeforeCast = c =>
					{
						if (++before == 1) c.Cancel();
						else if (before < 5) SpellBindings.CastActive(b, t, active);
					}
				});
				Check("S02 cancellation, retry, active recursion and cooldown",
					!SpellBindings.CastActive(b, t, active) && SpellBindings.CastActive(b, t, active) &&
					!SpellBindings.CastActive(b, t, active) && before == 2 && applied == 1);
				SpellSystem.Tick(b, 3);
				Check("S02 next active cast after cooldown", SpellBindings.CastActive(b, t, active) && applied == 2);

				SpellBindings.MaxCastsPerTick = 1;
				int first = 0, second = 0;
				SpellBindings.BindInterval(b, t, Def("first", c => first++), 1);
				SpellBindings.BindInterval(b, t, Def("second", c => second++), 1);
				for (int i = 4; i < 104; i++) { SpellSystem.Tick(b, i); SpellBindings.Tick(b); SpellBindings.Tick(b); }
				Check("S06 shared tick budget rotates fairly", first == 50 && second == 50);
			}
			finally { SpellBindings.MaxCastsPerTick = limit; MagicGameplay.ClearBoardRuntime(b); }
		}

		private sealed class ExplicitCostSpell : Spell
		{
			public bool Reject, Manual;
			public ExplicitCostSpell() : base(Def("explicit", null, SpellLifecycleMode.Duration)) { }
			public override void Render(SpellRenderContext ctx) { }
			public override void SideEffect(SpellSideEffectContext ctx)
			{
				if (!ctx.PayCost(new CompositeCost(new SunCost(10), new SunCost(15)))) return;
				if (Manual) { ctx.RefundCost(); ctx.RefundCost(); }
				if (Reject) ctx.Fail("cancel");
			}
		}

		private static void Costs()
		{
			object b = NewBoard(100);
			object restored = NewBoard(75);
			try
			{
				var code = new ExplicitCostSpell { Reject = true };
				var d = MagicSpellCatalog.Register(code.Definition);
				Check("S04 failed explicit composite payment refunded",
					!SpellSystem.Cast(b, d, null, default) && ModSceneQuery.Sun(b) == 100);
				code.Manual = true;
				Check("S04 multiple refund calls are harmless", !SpellSystem.Cast(b, d, null, default) && ModSceneQuery.Sun(b) == 100);
				code.Manual = code.Reject = false;
				bool paid = SpellSystem.TryCast(b, d, null, default, null, out var cast);
				string json = MagicGameplay.BuildRuntimeSnapshot(b);
				Check("S04 interrupt and restored explicit receipt",
					paid && ModSceneQuery.Sun(b) == 75 && SpellSystem.InterruptCast(b, cast) && ModSceneQuery.Sun(b) == 100 &&
					MagicGameplay.RestoreRuntimeSnapshot(restored, json, out _) &&
					SpellSystem.InterruptCast(restored, SpellSystem.GetActiveCasts(restored).Single()) && ModSceneQuery.Sun(restored) == 100);
				int fired = 0;
				var slot = Def("slot", c => { if (++fired == 1) throw new InvalidOperationException("test cancellation"); }, SpellLifecycleMode.Delayed);
				slot.Cost = new CooldownCost(5); slot.Lifecycle.DelayedTicks = 8;
				MagicSpellCatalog.Register(slot); MagicLevelLoadout.SetBoardSpells(b, slot.Id);
				Check("S03 UI sees cost cooldown", SpellSystem.Cast(b, slot, null, default) &&
					MagicSpellInput.PrecheckRelease(slot, new SpellBoard(b)).Contains("冷却"));
				SpellSystem.Tick(b, 6);
				bool next = SpellSystem.Cast(b, slot, null, default);
				SpellSystem.Tick(b, 8);
				Check("S03 old failure leaves newer slot intact", next && SpellSystem.GetCooldownRemainingFor(b, slot) == 3 &&
					!SpellSystem.Cast(b, slot, null, default));
				var fee = Def("cost");
				fee.Cost = new DiscountedCost(new SunCost(0, "25+15"));
				Check("S12 static formula display", MagicSpellInput.CostShort(fee) == "阳40" &&
					MagicSpellInput.CostLong(fee) == "阳光 40" && SpellSystem.Cast(b, fee, null, default) && ModSceneQuery.Sun(b) == 60);
				var random = new SunCost(0, "random(10,50)");
				fee.Cost = new DiscountedCost(new CompositeCost(random));
				var probe = new SpellCast { Definition = fee, BoardObject = b };
				probe.Variables["rngSeed"] = 1;
				int estimate = random.ResolveAmount(probe);
				Check("S12 dynamic display and same-cast random quote", MagicSpellInput.CostShort(fee).Contains("动态") &&
					fee.Cost.CanAfford(b, probe) && fee.Cost.TryPay(b, probe) && ModSceneQuery.Sun(b) == 60 - estimate);
			}
			finally { MagicGameplay.ClearBoardRuntime(b); MagicGameplay.ClearBoardRuntime(restored); }
		}

		private static void Graphs()
		{
			object b = NewBoard(100);
			AddZombie(b, 150, 1, 400, 200, 501);
			AddZombie(b, 230, 1, 520, 200, 502);
			try
			{
				string json = @"{'schemaVersion':1,'spells':[{'id':'multi','targeting':'entity','query':{'type':'zombie'},
					'effectGraph':[{'op':'for_each_target','do':[{'op':'add_sun','amount':'target.maxHealth/10'},
					{'op':'damage','amount':10},{'op':'for_each_target','target':'targets','do':[{'op':'add_sun','amount':1}]},
					{'op':'add_sun','amount':'target.maxHealth/10'}]}]}]}";
				var rep = MagicContentLoader.LoadJson(json, ownerId: Owner);
				var d = MagicSpellCatalog.Get(Owner + ":multi");
				Check("S07 nested scope restores target, explicit targets iterates original set", rep.Errors.Count == 0 &&
					SpellSystem.Cast(b, d, null, default) && ModSceneQuery.Sun(b) == 180 &&
					new SpellBoard(b).GetZombies().Select(z => z.Health).SequenceEqual(new[] { 140, 220 }));
				foreach (string node in new[]
				{
					"{'op':'dammage'}",
					"{'op':'if','then':[{'op':'dammage'}]}",
					"{'op':'delay','next':[{'op':'damage','target':'no_such_target'}]}",
					"{'op':'random','branches':[[{'op':'loop','next':[{'op':'dammage'}]}]]}",
					"{'op':'add_resource','resourceId':'missing:test_resource'}"
				})
				{
					var failed = MagicContentLoader.LoadJson("{'schemaVersion':1,'spells':[{'id':'multi','effectGraph':[" + node + "]}]}", ownerId: Owner);
					Check("S09 invalid replacement retains prior definition " + node,
						failed.Errors.Any(e => e.Contains("spells[0].effectGraph")) && failed.Spells == 0 &&
						ReferenceEquals(d, MagicSpellCatalog.Get(d.Id)) && d.IsActive);
				}
				const string other = "magic_integration_other";
				const string data = @"{'schemaVersion':1,'owner':'ignored','resources':[{'id':'stock','initialValue':99}],
					'reactions':[{'id':'match','tagA':'t','tagB':'s','effectGraph':[]}]}";
				using (ModContext.Activate(new ModOwner(Owner, Owner, typeof(MagicIntegrationRegressionTests).Assembly)))
				{
					try
					{
						MagicContentLoader.LoadJson(data, ownerId: Owner);
						MagicContentLoader.LoadJson(data, ownerId: other);
						string stock = other + ":stock";
						Check("S10 explicit ownership isolates equal local names", ResourceRegistry.Get(stock)?.OwnerId == other &&
							ReactionRegistry.GetRules().Any(r => r.Id == other + ":match" && r.OwnerId == other) &&
							ModContext.Current.Id == Owner && ResourceRegistry.TrySpend(b, stock, 10));
						Unload(other);
						Check("S10 uninstall removes only selected owner", ResourceRegistry.Get(stock) == null &&
							ResourceRegistry.Get(Owner + ":stock") != null && !ReactionRegistry.GetRules().Any(r => r.OwnerId == other));
						MagicContentLoader.LoadJson(data, ownerId: other);
						Check("S10 re-register starts clean", ResourceRegistry.Get(b, stock) == 99);
					}
					finally { Unload(other); }
				}
			}
			finally { MagicGameplay.ClearBoardRuntime(b); }
		}

		private static void Lifetime()
		{
			object b = NewBoard(100), loaded = NewBoard(100);
			try
			{
				int count = 0;
				var named = MagicSpellCatalog.Register(Def("curse", c => count++, SpellLifecycleMode.Duration));
				SpellSystem.Cast(b, named, null, default);
				string json = MagicGameplay.BuildRuntimeSnapshot(b);
				Check("D09 unrelated custom curse is not reapplied on either load",
					MagicGameplay.RestoreRuntimeSnapshot(loaded, json, out _) &&
					MagicGameplay.RestoreRuntimeSnapshot(loaded, json, out _) && count == 1);
				var old = MagicSpellCatalog.Register(Def("replaced", c => count++, SpellLifecycleMode.Delayed));
				old.Lifecycle.DelayedTicks = 2;
				SpellSystem.Cast(b, old, null, default);
				var fresh = MagicSpellCatalog.Register(Def("replaced", c => count++));
				SpellSystem.Tick(b, 3);
				Check("S08 same-ID replacement retires old definition", !old.IsActive &&
					!SpellSystem.Cast(b, old, null, default) && count == 1 && SpellSystem.Cast(b, fresh, null, default) && count == 2);
				var delayed = MagicSpellCatalog.Register(Def("later", c => count++, SpellLifecycleMode.Delayed));
				delayed.Lifecycle.DelayedTicks = 4;
				var queued = MagicSpellCatalog.Register(Def("queued", c => SpellSystem.ScheduleEffect(c, 3, new ActionEffect(_ => count++))));
				var bank = MagicSpellCatalog.Register(Def("bank", c => count++, SpellLifecycleMode.Charged));
				SpellSystem.Cast(b, delayed, null, default);
				SpellSystem.Cast(b, queued, null, default);
				SpellSystem.Cast(b, bank, null, default);
				Unload(Owner);
				SpellSystem.Tick(b, 20);
				Check("S08 owner teardown removes active, charged and queued instances",
					!SpellSystem.Cast(b, fresh, null, default) && SpellSystem.ReleaseCharged(b, bank.Id) == 0 &&
					SpellSystem.GetActiveCasts(b).Length == 0 && SpellSystem.GetActiveCasts(loaded).Length == 0 && count == 2);
			}
			finally { MagicGameplay.ClearBoardRuntime(b); MagicGameplay.ClearBoardRuntime(loaded); }
		}
	}
}
