using System;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicCastRegressionTests
	{
		public static void Run()
		{
			MagicSelfTest.Section("cast regression / triggers", Triggers);
			MagicSelfTest.Section("cast regression / composite cost", Costs);
			MagicSelfTest.Section("cast regression / failed activation", FailedActivation);
			MagicSelfTest.Section("cast regression / channel", Channel);
			MagicSelfTest.Section("cast regression / projectile", Projectile);
		}

		private static SpellDefinition Definition(string name, SpellLifecycleMode mode)
		{
			return new SpellDefinition {
				Id = "reaction:cast_test_" + name, Targeting = SpellTargetingMode.None,
				Lifecycle = new SpellLifecycle { Mode = mode }, Effect = new ActionEffect(null)
			};
		}

		private static SpellCast Arm(object board, string listen, string emit, int repeats = 1)
		{
			SpellDefinition def = Definition(listen, SpellLifecycleMode.Triggered);
			def.Lifecycle.TriggerEvent = listen;
			def.Lifecycle.Repeats = repeats;
			EffectGraph graph = new EffectGraph();
			if (emit != null) graph.Nodes.Add(new EmitEventNode { EventName = emit });
			def.Effect = new GraphEffect(graph, true);
			if (!SpellSystem.TryCast(board, def, new NullCaster(), default, null, out SpellCast cast))
				throw new InvalidOperationException("Cannot arm " + listen);
			return cast;
		}

		private static void Triggers()
		{
			object board = MagicSelfTest.NewBoard(0);
			SpellCast self = Arm(board, "self", "self");
			int checks = 0;
			// 即使回归到无保护的版本，也只允许有限次递归。
			self.Definition.Lifecycle.TriggerWhen = ctx => ++checks <= 4;
			SpellSystem.NotifyTrigger(board, "self");
			MagicSelfTest.Check("Cast04a self-emitting graph fires once", checks == 1 && self.TriggerCount == 1 && self.Completed);

			SpellCast a = Arm(board, "a", "b", 0);
			SpellCast b = Arm(board, "b", "a", 0);
			int entries = 0;
			a.Definition.Lifecycle.TriggerWhen = ctx => ++entries <= 4;
			SpellSystem.NotifyTrigger(board, "a");
			SpellSystem.NotifyTrigger(board, "a");
			MagicSelfTest.Check("Cast04b mutual event recursion stops and both guards reset", a.TriggerCount == 2 && b.TriggerCount == 2);

			SpellCast predicate = Arm(board, "predicate", null);
			int predicates = 0;
			predicate.Definition.Lifecycle.TriggerWhen = ctx => {
				if (++predicates < 4) SpellSystem.NotifyTrigger(board, "predicate");
				return true;
			};
			SpellSystem.NotifyTrigger(board, "predicate");
			MagicSelfTest.Check("Cast04c condition is protected before OnFire", predicates == 1 && predicate.TriggerCount == 1);

			var first = Arm(board, "switch", null);
			var later = Arm(board, "initial", null);
			first.Definition.Lifecycle.TriggerWhen = _ => { later.Definition.Lifecycle.TriggerEvent = "switch"; return true; };
			MagicSelfTest.Check("trigger dispatch respects earlier callbacks changing later listeners",
				SpellSystem.NotifyTrigger(board, "switch") == 2 && later.Completed);

			for (int i = 0; i <= SpellSystem.MaxTriggerAttemptsPerChain; i++) Arm(board, "fanout", null);
			int fired = SpellSystem.NotifyTrigger(board, "fanout");
			MagicSelfTest.Check("Cast04d independent listeners share a bounded chain, next event gets a fresh budget",
				fired == SpellSystem.MaxTriggerAttemptsPerChain && SpellSystem.NotifyTrigger(board, "fanout") == 1);
			SpellSystem.ClearBoard(board);
		}

		private sealed class ThrowingCost : SpellCost
		{
			public override bool CanAfford(object board, SpellCast cast) { return true; }
			public override bool TryPay(object board, SpellCast cast) { throw new InvalidOperationException("test payment failure"); }
		}

		private static void Costs()
		{
			object board = MagicSelfTest.NewBoard(100);
			ResourceRegistry.Set(board, "mana", 100);
			SpellDefinition def = Definition("cost", SpellLifecycleMode.Instant);
			def.Cost = new CompositeCost(new EnergyCost("mana", 20), new EnergyCost("mana", 30), new EnergyCost("mana", 60));
			bool ok = SpellSystem.Cast(board, def, new NullCaster(), default);
			MagicSelfTest.Check("Cast16a rejected third payment rolls back both mana charges", !ok && ResourceRegistry.Get(board, "mana") == 100);

			var nested = new CompositeCost(new SunCost(10), new EnergyCost("mana", 20));
			def.Cost = new CompositeCost(nested, nested, new ThrowingCost());
			ok = SpellSystem.Cast(board, def, new NullCaster(), default);
			MagicSelfTest.Check("Cast16b throwing cost rolls back repeated nested items",
				!ok && ModSceneQuery.Sun(board) == 100 && ResourceRegistry.Get(board, "mana") == 100);

			var cast = new SpellCast { BoardObject = board, Definition = def };
			var cost = new CompositeCost(nested, new SunCost(15), new EnergyCost("mana", 30));
			ok = cost.TryPay(board, cast) && (int)cast.Variables["cost.sun.paid"] == 25 && ResourceRegistry.Get(board, "mana") == 50;
			cost.Refund(board, cast);
			ResourceRegistry.TrySpend(board, "mana", 10);
			cost.Refund(board, cast);
			MagicSelfTest.Check("Cast16c aggregate is visible and each receipt can be refunded only once",
				ok && ModSceneQuery.Sun(board) == 100 && ResourceRegistry.Get(board, "mana") == 90);
			SpellSystem.ClearBoard(board);
		}

		private sealed class FailingSpell : Spell
		{
			public int Ticks;
			public FailingSpell(SpellDefinition definition) : base(definition) { }
			public override void Render(SpellRenderContext ctx) { }
			public override void SideEffect(SpellSideEffectContext ctx)
			{
				if (!ctx.PayCost()) return;
				SpellSystem.ScheduleEffect(ctx.Context, 1, new ActionEffect(c => Ticks++));
				ctx.Fail("regression");
			}
			public override void OnTick(SpellContext ctx) { Ticks++; }
		}

		private static void FailedActivation()
		{
			foreach (var mode in new[] { SpellLifecycleMode.Duration, SpellLifecycleMode.Repeating, SpellLifecycleMode.Permanent })
			{
				object board = MagicSelfTest.NewBoard(0);
				SpellDefinition def = Definition("fail_" + mode, mode);
				def.CooldownTicks = 50;
				def.Cost = new SunCost(50);
				def.Lifecycle.TickIntervalTicks = 1;
				def.Lifecycle.DurationTicks = 3;
				var spell = new FailingSpell(def);
				int failed = 0, succeeded = 0, applied = 0;
				EventHandler<SpellCastEventArgs> completed = (sender, e) => {
					if (e.Cast.Definition != def) return;
					if (e.Success) succeeded++; else failed++;
				};
				EventHandler<SpellEffectAppliedEventArgs> hit = (sender, e) => { if (e.Cast.Definition == def) applied++; };
				SpellSystem.SpellCastCompleted += completed;
				SpellSystem.SpellEffectApplied += hit;
				try
				{
					bool poor = SpellSystem.Cast(board, def, new NullCaster(), default);
					MagicSelfTest.SetSun(board, 100);
					bool paid = SpellSystem.TryCast(board, def, new NullCaster(), default, null, out SpellCast cast);
					SpellSystem.Tick(board, 1);
					SpellSystem.Tick(board, 3);
					MagicSelfTest.Check("Cast17 " + mode + " payment rejection and failure after payment have no cooldown, tick or success",
						!poor && !paid && cast != null && cast.Refunded && ModSceneQuery.Sun(board) == 100
						&& failed == 2 && succeeded == 0 && applied == 0 && spell.Ticks == 0
						&& SpellSystem.GetActiveCasts(board).Length == 0 && SpellSystem.GetCooldownRemainingFor(board, def) == 0);
				}
				finally
				{
					SpellSystem.SpellCastCompleted -= completed;
					SpellSystem.SpellEffectApplied -= hit;
					SpellSystem.ClearBoard(board);
				}
			}
		}

		private static void Channel()
		{
			object board = MagicSelfTest.NewBoard(0);
			SpellSystem.Tick(board, 1000);
			ResourceRegistry.Set(board, "mana", 100);
			int applied = 0;
			SpellDefinition def = Definition("channel", SpellLifecycleMode.Channelled);
			def.CastTimeTicks = 60;
			def.Lifecycle.UpkeepResourceId = "mana";
			def.Lifecycle.UpkeepAmount = 1;
			def.Effect = new ActionEffect(ctx => applied++);
			SpellSystem.TryCast(board, def, new NullCaster(), default, null, out SpellCast cast);
			for (int i = 1001; i <= 1059; i++) SpellSystem.Tick(board, i);
			bool waiting = cast.State == SpellCastState.Charging && cast.ExpiresAtTick == 1060 && applied == 0;
			SpellSystem.Tick(board, 1060);
			MagicSelfTest.Check("Cast19 starts at tick 1000, channels 60 ticks including upkeep and applies at 1060",
				waiting && cast.State == SpellCastState.Active && applied == 1 && ResourceRegistry.Get(board, "mana") == 40);
			SpellSystem.ClearBoard(board);
		}

		private static void Projectile()
		{
			object board = MagicSelfTest.NewBoard(0);
			MagicSelfTest.AddPlant(board, 300, 1, 1, 200f, 200f, 7461);
			var caster = new EntityCaster { Target = new SpellBoard(board).GetPlants()[0] };
			SpellAimPoint aim = SpellAimPoint.FromCell(1, 3, caster.Target.X + ModNativeWorldApi.DesignToScreenLength(board, 150f), caster.Target.Y);
			int hits = 0;
			SpellDefinition def = Definition("projectile", SpellLifecycleMode.Projectile);
			def.Targeting = SpellTargetingMode.Point;
			def.Lifecycle.ProjectileSpeed = 100;
			def.Lifecycle.ProjectileHitRadius = 10;
			def.Effect = new ActionEffect(ctx => hits++);
			SpellSystem.TryCast(board, def, caster, aim, null, out SpellCast cast);
			SpellSystem.Tick(board, 1);
			bool inFlight = hits == 0 && cast.IsLive;
			SpellSystem.Tick(board, 2);
			MagicSelfTest.Check("Cast22a projectile moves 100 + 50 and lands on tick 2",
				inFlight && hits == 1 && cast.Completed && Math.Abs(cast.ProjectileX - aim.X) < 0.01f);
			SpellSystem.Tick(board, 100);
			MagicSelfTest.Check("Cast22b a hit is never repeated", hits == 1 && SpellSystem.GetActiveCasts(board).Length == 0);

			def.Lifecycle.ProjectileSpeed = 1;
			def.Lifecycle.DurationTicks = 2;
			SpellSystem.TryCast(board, def, caster, aim, null, out cast);
			SpellSystem.Tick(board, 101);
			SpellSystem.Tick(board, 102);
			MagicSelfTest.Check("Cast22c flight timeout prevents leaks", cast.Completed && cast.InterruptReason == "projectile-timeout" && hits == 1);

			object zombie = MagicSelfTest.AddZombie(board, 300, 1, 630f, 200f, 7462);
			SpellTarget target = new SpellBoard(board).GetZombies()[0];
			def.Targeting = SpellTargetingMode.Entity;
			def.Lifecycle.Binding = SpellBinding.Target;
			def.Lifecycle.ProjectileSpeed = 1000;
			SpellSystem.TryCast(board, def, caster, aim, new SingleTargetSelector(target), out cast);
			MagicSelfTest.Set(zombie, "mPosX", 550f);
			SpellSystem.Tick(board, 103);
			MagicSelfTest.Check("Cast22d homing projectile resolves moving target bounds before stepping",
				cast.Completed && hits == 2 && target.DistanceToPoint(cast.ProjectileX, cast.ProjectileY) < 0.01f);
			SpellSystem.ClearBoard(board);
		}
	}
}
