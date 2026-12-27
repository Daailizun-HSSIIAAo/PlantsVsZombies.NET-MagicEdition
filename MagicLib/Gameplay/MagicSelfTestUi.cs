using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using MagicEdition.Spells;
using MagicEdition.Tests;
using Sexy;

namespace MagicEdition.Gameplay
{
	internal static class MagicSelfTestUi
	{
		private static void Check(string name, bool ok) { MagicSelfTest.Check(name, ok); }

		private sealed class TestEmberSpell : Spell
		{
			public int RenderCalls, SideCalls, CastRenderCalls;
			public bool LastAfterglow, LastActive;
			public float LastProgress;
			public TestEmberSpell(SpellDefinition def) : base(def) { }
			public override void Render(SpellRenderContext context) { this.RenderCalls++; context.DrawDefaultImage(); }
			public override void RenderCast(SpellCastRenderContext context)
			{
				this.CastRenderCalls++; this.LastAfterglow = context.IsAfterglow; this.LastActive = context.IsActive; this.LastProgress = context.Progress;
				context.DrawDefaultMagicCircle(42, 0.25f);
			}
			public override void SideEffect(SpellSideEffectContext context)
			{
				this.SideCalls++;
				if (!context.PayCost()) return;
				context.Board.AddSun(10);
			}
		}

		private sealed class TestRuneSchool : SpellSchool
		{
			public int ButtonCalls, ImageCalls;
			public TestRuneSchool(SpellSchoolDefinition def) : base(def) { }
			public override void RenderButton(SpellSchoolButtonContext context) { this.ButtonCalls++; }
			public override void RenderDefaultSpellImage(SpellImageContext context) { this.ImageCalls++; }
		}

		private sealed class AuditProbeEffect : SpellEffect
		{
			public int Applies, Interrupts, Removes;
			public override void Apply(SpellContext ctx) { this.Applies++; }
			public override void OnInterrupt(SpellContext ctx) { this.Interrupts++; }
			public override void OnRemove(SpellContext ctx) { this.Removes++; }
		}
		private sealed class AuditThrowingSelector : SpellTargetSelector
		{
			public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast) { throw new InvalidOperationException("audit-selector-boom"); }
		}
		private sealed class AuditHookSpell : Spell
		{
			public int ChargeStarts, Ticks, Channels, Fires, Expires, Interrupts, Removes, CanInterrupts;
			public AuditHookSpell(SpellDefinition def) : base(def) { }
			public override void Render(SpellRenderContext context) { }
			public override void SideEffect(SpellSideEffectContext context) { }
			public override void OnChargeStart(SpellContext context) { this.ChargeStarts++; }
			public override void OnTick(SpellContext context) { this.Ticks++; }
			public override void OnChannelTick(SpellContext context) { this.Channels++; }
			public override void OnFire(SpellContext context, object trigger) { this.Fires++; }
			public override void OnExpire(SpellContext context) { this.Expires++; }
			public override void OnInterrupt(SpellContext context) { this.Interrupts++; }
			public override void OnRemove(SpellContext context) { this.Removes++; }
			public override bool CanInterrupt(SpellContext context) { this.CanInterrupts++; return true; }
		}
		private sealed class EmptyAuditSchool : SpellSchool
		{
			public EmptyAuditSchool(SpellSchoolDefinition def) : base(def) { }
			public override void RenderButton(SpellSchoolButtonContext context) { }
			public override void RenderDefaultSpellImage(SpellImageContext context) { }
		}
		private sealed class AuditReleaseSpell : Spell
		{
			public bool RenderCalled;
			public AuditReleaseSpell(SpellDefinition def) : base(def) { }
			public override SpellReleaseMode ReleaseMode { get { return SpellReleaseMode.Cell; } }
			public override void Render(SpellRenderContext context) { context.DrawDefaultImage(); }
			public override void SideEffect(SpellSideEffectContext context) { }
			public override bool CanReleaseAt(SpellReleaseContext context) { if (context.CellRow == 1 && context.CellCol == 0) { context.Reject("审计自定义拒绝"); return false; } return true; }
			public override bool RenderRelease(SpellReleaseRenderContext context) { this.RenderCalled = true; context.DrawCellFrame(context.Danger, 2, true); return true; }
		}

		public static void AuditTests()
		{
			MagicSelfTest.Section("audit-remediation", delegate
			{
				// ① 自定义金币 Row/Col 走真实像素→格位换算，不被 Timer2 干扰；P2⑤b 僵尸/子弹 Col 同口径。
				object cb = MagicSelfTest.NewBoard(100);
				// ModCoin.X/Y 为设计像素；GridToPixelX/Y 为逻辑虚拟屏，因此生成前换算回设计像素。
				int cpx = ModNativeWorldApi.GridToPixelX(cb, 3, 2), cpy = ModNativeWorldApi.GridToPixelY(cb, 3, 2);
				int dcx = ModNativeWorldApi.GridToDesignX(cb, 3, 2), dcy = ModNativeWorldApi.GridToDesignY(cb, 3, 2);
				ModCoin coin = ModCoinApi.Spawn(cb, "magic_edition:sun_drop", dcx, dcy, 0f, 0f); coin.Timer2 = 77;
				SpellTarget ct = SpellTarget.FromCoin(coin);
				int er = ModNativeWorldApi.PixelToGridY(cb, cpx, cpy), ec = ModNativeWorldApi.PixelToGridX(cb, cpx, cpy);
				Check("R01 custom coin Row/Col derived from PixelToGrid, independent of Timer2 [er/ec=" + er + "/" + ec + " row/col=" + ct.Row + "/" + ct.Col + " px/py=" + coin.X + "/" + coin.Y + " cpx/cpy=" + cpx + "/" + cpy + "]", er >= 0 && ec >= 0 && ct.Row == er && ct.Col == ec && ct.Row != 77);
				// ② Query 无损往返：friendly、无 Kind 的 EntityQuery、gridItemType、fixed 坐标。
				EntityQuery eq = new EntityQuery { Friendly = true, StatusId = "magic_edition:burn", MinStacks = 2 };
				EntityQuery eq2 = SpellQuery.Parse(eq.ToJsonString()) as EntityQuery;
				bool qRound = eq2 != null && eq2.Kind == null && eq2.Friendly == true && eq2.StatusId == "magic_edition:burn" && eq2.MinStacks == 2;
				ModGridItem fakeItem = (ModGridItem)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ModGridItem));
				SpellTarget fakeGrid = new SpellTarget { Kind = SpellEntityKind.GridItem, GridItem = fakeItem };
				bool gridType = new EntityQuery { Kind = SpellEntityKind.GridItem, GridItemType = 0 }.Matches(fakeGrid) && !new EntityQuery { GridItemType = 123 }.Matches(fakeGrid);
				object qb = MagicSelfTest.NewBoard(100); MagicSelfTest.AddZombie(qb, 100, 1, 400, 200, 7001);
				SpatialQuery fixedQ = new SpatialQuery { Shape = SpellAreaShape.Circle, Ref = "fixed", X = 400, Y = 200, Radius = 40 };
				SpatialQuery fixedBack = SpellQuery.Parse(fixedQ.ToJsonString()) as SpatialQuery;
				int fixedHits = fixedBack != null ? fixedBack.Resolve(new SpellBoard(qb), null).Count() : -1;
				EntityQuery tagQ = new EntityQuery { Tags = new List<string> { "zombie", "hostile" } };
				int tagHits = tagQ.Resolve(new SpellBoard(qb), null).Count();
				Check("R02 Query JSON roundtrip friendly/no-kind/status/tags/fixed coords + GridItemType matches", qRound && gridType && fixedHits == 1 && tagHits == 1 && fixedBack.Ref == "fixed" && fixedBack.X == 400f && fixedBack.Y == 200f);
				// ③ Triggered 布防不运行效果节点，真正触发时才跑一次。
				object tb = MagicSelfTest.NewBoard(100);
				SpellDefinition trDef = new SpellDefinition { Id = "magic_edition:audit_trigger", Name = "审计触发", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Triggered, TriggerEvent = "audit_fire", Binding = SpellBinding.Board }, Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new AddSunNode { Amount = "7" } }), true) };
				MagicSpellCatalog.Register(trDef);
				SpellCast trCast; bool trOk = SpellSystem.TryCast(tb, trDef, new NullCaster(), default(SpellAimPoint), null, out trCast);
				int trS0 = ModSceneQuery.Sun(tb); int trFired = SpellSystem.NotifyTrigger(tb, "audit_fire"); int trS1 = ModSceneQuery.Sun(tb);
				MagicSpellCatalog.Unregister(trDef.Id); SpellSystem.ClearBoard(tb);
				Check("R03 triggered arm does not execute graph; OnFire executes exactly once", trOk && trS0 == 100 && trFired == 1 && trS1 == 107);
				// ④ TryCast 异常路径调用 OnInterrupt + OnRemove，避免订阅泄漏。
				object eb = MagicSelfTest.NewBoard(100); AuditProbeEffect probe = new AuditProbeEffect();
				SpellDefinition errDef = new SpellDefinition { Id = "magic_edition:audit_error", Name = "审计异常", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.Entity, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board }, Effect = probe };
				MagicSpellCatalog.Register(errDef);
				SpellCast errCast; bool errOk = SpellSystem.TryCast(eb, errDef, new NullCaster(), default(SpellAimPoint), new AuditThrowingSelector(), out errCast);
				MagicSpellCatalog.Unregister(errDef.Id); SpellSystem.ClearBoard(eb);
				Check("R04 TryCast exception path invokes OnInterrupt and OnRemove cleanup hooks [ok=" + errOk + " int=" + probe.Interrupts + " rem=" + probe.Removes + "]", !errOk && probe.Interrupts >= 1 && probe.Removes >= 1);
				// ⑤ nearest_hostile 按施法者阵营取敌对；未知 target 不再静默回退僵尸。
				object nb = MagicSelfTest.NewBoard(100); object np = MagicSelfTest.AddPlant(nb, 300, 1, 2, 220, 200, 7011); object nz = MagicSelfTest.AddZombie(nb, 300, 1, 400, 200, 7012);
				SpellBoard nsb = new SpellBoard(nb); SpellTarget npt = nsb.GetPlants()[0], nzt = nsb.GetZombies()[0];
				EffectGraphContext zctx = new EffectGraphContext { Spell = new SpellContext { Board = nsb, Cast = new SpellCast { Casters = new List<SpellCaster> { new EntityCaster { Target = nzt } } } } };
				SpellTarget[] zHostiles = zctx.Targets("nearest_hostile");
				EffectGraphContext pctx = new EffectGraphContext { Spell = new SpellContext { Board = nsb, Cast = new SpellCast { Casters = new List<SpellCaster> { new EntityCaster { Target = npt } } } } };
				SpellTarget[] pHostiles = pctx.Targets("nearest_hostile"); SpellTarget[] unknown = pctx.Targets("nearest_hostil_missing");
				Check("R05 nearest_hostile faction-aware (zombie caster→plant, plant caster→zombie); unknown target empty", zHostiles.Length == 1 && zHostiles[0].Kind == SpellEntityKind.Plant && pHostiles.Length == 1 && pHostiles[0].Kind == SpellEntityKind.Zombie && unknown.Length == 0);
				// ⑥ 伤害事件窗口内的 SpellTarget.Damage 自动入延迟队列，窗口结束后统一结算。
				object db = MagicSelfTest.NewBoard(100); object dz1 = MagicSelfTest.AddZombie(db, 500, 1, 400, 200, 7021); object dz2 = MagicSelfTest.AddZombie(db, 500, 1, 450, 200, 7022);
				SpellBoard dsb = new SpellBoard(db); SpellTarget dz2t = dsb.GetZombies().First(t => ReferenceEquals(t.Zombie.Zombie, dz2));
				bool inEvent = false; Action<ModZombieDamageContext> dmgHook = delegate(ModZombieDamageContext dc) { inEvent = SpellSystem.IsInDamageEvent; dz2t.Damage(20); };
				SpellSystem.DeferredBoardOverride = db; ModZombieDamageApi.ZombieTakingDamage += dmgHook;
				int beforeDz2 = MagicSelfTest.Get(dz2, "mBodyHealth") is int ? (int)MagicSelfTest.Get(dz2, "mBodyHealth") : 0;
				try { ModZombieDamageApi.Damage(dz1, 1); } finally { ModZombieDamageApi.ZombieTakingDamage -= dmgHook; }
				int duringEnd = (int)MagicSelfTest.Get(dz2, "mBodyHealth"); int flushed = SpellSystem.FlushDeferred(db); int afterFlush = (int)MagicSelfTest.Get(dz2, "mBodyHealth"); SpellSystem.DeferredBoardOverride = null;
				Check("R06 damage inside damage-event window is deferred then settled by FlushDeferred", inEvent && duringEnd == beforeDz2 && flushed >= 1 && afterFlush == beforeDz2 - 20);
				SpellSystem.ClearBoard(db);
				// ⑦ 拦截器顺序与枚举/文档一致：PreCast→Pay→ResolveTarget→ValidateEffect→Apply→PostCast。
				object ib = MagicSelfTest.NewBoard(100); SpellDefinition ibDef = MagicSpellCatalog.Get("magic_edition:sun_burst");
				List<string> stages = new List<string>();
				List<IDisposable> hooks = new List<IDisposable>();
				foreach (SpellInterceptorStage stage in new[] { SpellInterceptorStage.PreCast, SpellInterceptorStage.Pay, SpellInterceptorStage.ResolveTarget, SpellInterceptorStage.ValidateEffect, SpellInterceptorStage.Apply, SpellInterceptorStage.PostCast })
				{
					SpellInterceptorStage captured = stage;
					hooks.Add(SpellInterceptorPipeline.Register(stage, p => { if (p.Cast != null && p.Cast.Definition == ibDef) stages.Add(captured.ToString()); }, 0));
				}
				SpellCast ibCast; bool ibOk = SpellSystem.TryCast(ib, ibDef, new NullCaster(), new SpellAimPoint { Valid = true, Row = 1, Col = 2, X = 300, Y = 200 }, null, out ibCast);
				foreach (IDisposable h in hooks) h.Dispose(); SpellSystem.ClearBoard(ib);
				Check("R07 interceptor stage order is PreCast,Pay,ResolveTarget,ValidateEffect,Apply,PostCast", ibOk && stages.SequenceEqual(new[] { "PreCast", "Pay", "ResolveTarget", "ValidateEffect", "Apply", "PostCast" }));
				// ⑧ Spell 抽象类生命周期钩子全部转发。
				object hb = MagicSelfTest.NewBoard(100);
				SpellDefinition hDef = new SpellDefinition { Id = "magic_edition:audit_hook", Name = "审计钩子", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Triggered, TriggerEvent = "audit_hook_fire", Repeats = 1, Binding = SpellBinding.Board } };
				AuditHookSpell hookSpell = new AuditHookSpell(hDef); hookSpell.Register(); SpellCast hCast; bool hOk = SpellSystem.TryCast(hb, hDef, new NullCaster(), default(SpellAimPoint), null, out hCast);
				int hTriggered = SpellSystem.NotifyTrigger(hb, "audit_hook_fire");
				bool hookOk = hOk && hTriggered == 1 && hookSpell.ChargeStarts == 1 && hookSpell.Fires == 1 && hookSpell.Expires == 1;
				hookSpell.Unregister(); SpellSystem.ClearBoard(hb);
				Check("R08 abstract Spell forwards lifecycle hooks (OnChargeStart/OnFire/OnExpire)", hookOk);
				// ⑨ 资源节点/公式/资源费用公式：消耗 2*2=4，效果加 3*2=6（无等级缩放）。
				ModResourceDefinition arDef = ResourceRegistry.Register(new ModResourceDefinition { Id = "audit_mana", Name = "审计法力", MaxValue = 50, InitialValue = 10 });
				string rid = arDef.Id; object rb = MagicSelfTest.NewBoard(100);
				SpellDefinition resSpell = new SpellDefinition { Id = "magic_edition:audit_resource", Name = "审计资源", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board }, Cost = new EnergyCost(rid, 5, "2 * 2"), Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new AddResourceNode { ResourceId = rid, Amount = "3 * 2" } })) };
				MagicSpellCatalog.Register(resSpell); SpellCast resCast; bool resOk = SpellSystem.TryCast(rb, resSpell, new NullCaster(), default(SpellAimPoint), null, out resCast);
				int manaAfter = ResourceRegistry.Get(rb, rid); float resFormula = SpellFormula.Evaluate("resource('" + rid + "') >= 6 && resourceMax('" + rid + "') == 50 && if(4 >= 2, 1, 0)", SpellFormula.ContextFor(new SpellCast { BoardObject = rb }));
				bool compFormula = SpellFormula.Evaluate("if(2 < 3 && 4 >= 4 && !(1 == 2), 11, 0)", new SpellFormulaContext()) == 11f;
				MagicSpellCatalog.Unregister(resSpell.Id); SpellSystem.ClearBoard(rb);
				Check("R09 resource formula/cost/nodes + comparisons/logic/if supported (10-4+6=12) [ok=" + resOk + " mana=" + manaAfter + " f=" + resFormula + " cmp=" + compFormula + " rid=" + rid + "]", resOk && manaAfter == 12 && resFormula == 1f && compFormula);
				// ⑩ 逐目标公式：按每个目标最大生命 30% 伤害；内嵌查询 target 对象。
				object ptb = MagicSelfTest.NewBoard(100); object pz1 = MagicSelfTest.AddZombie(ptb, 500, 1, 400, 200, 7031); object pz2 = MagicSelfTest.AddZombie(ptb, 100, 1, 450, 200, 7032);
				SpellDefinition perDef = new SpellDefinition { Id = "magic_edition:audit_pertarget", Name = "审计逐目标", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board }, Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new DamageNode { Amount = "floor(target.maxHealth * 0.3)", Target = "all_zombies" } })) };
				MagicSpellCatalog.Register(perDef); SpellCast perCast; bool perOk = SpellSystem.TryCast(ptb, perDef, new NullCaster(), default(SpellAimPoint), null, out perCast);
				int hp1 = (int)MagicSelfTest.Get(pz1, "mBodyHealth"), hp2 = (int)MagicSelfTest.Get(pz2, "mBodyHealth");
				Check("R10 per-target formula uses target.maxHealth per entity (500→350, 100→70) [ok=" + perOk + " hp=" + hp1 + "/" + hp2 + "]", perOk && hp1 == 350 && hp2 == 70);
				SpellSystem.ClearBoard(ptb);
				// ⑪ 第三方 JSON：owner 透传、trigger.when 引擎事件、autocast 模板、coin/gridItem/zombieArchetype/vfx/reactionSettings 段。
				string auditJson = "{\"schemaVersion\":1,\"owner\":\"audit_owner_x\",\"reactionSettings\":{\"tagLifetimeTicks\":77},\"vfx\":[{\"id\":\"audit_fx\",\"color\":[10,20,30,180],\"radius\":40,\"durationTicks\":12,\"shape\":\"glow\"}],\"coins\":[{\"id\":\"audit_coin\",\"name\":\"审计币\",\"sunValue\":3}],\"gridItems\":[{\"id\":\"audit_item\",\"name\":\"审计物\",\"width\":40,\"height\":40}],\"zombieArchetypes\":[{\"id\":\"audit_zombie\",\"name\":\"审计僵尸\",\"healthScale\":1.1}],\"spells\":[{\"id\":\"audit_spell\",\"name\":\"审计法术\",\"school\":\"Fire\",\"targeting\":\"none\",\"activation\":\"passive\",\"autocast\":{\"intervalTicks\":123,\"initialDelayTicks\":45,\"jitterTicks\":7,\"maxCasts\":2,\"persistId\":\"audit.persist\"},\"lifecycle\":{\"mode\":\"triggered\",\"trigger\":{\"when\":\"zombie_died\"}},\"effectGraph\":[{\"op\":\"add_sun\",\"amount\":\"5\"}]}]}";
				MagicLoadReport auditRep = MagicContentLoader.LoadJson(auditJson, "audit-inline", "audit_owner_x");
				SpellDefinition owned = MagicSpellCatalog.Get("audit_owner_x:audit_spell");
				bool ownedOk = auditRep.Errors.Count == 0 && owned != null && owned.OwnerId == "audit_owner_x" && owned.Lifecycle.TriggerEvent == "zombie_died" && owned.HasAutoCast && owned.AutoCastIntervalTicks == 123 && owned.AutoCastInitialDelayTicks == 45 && owned.AutoCastJitterTicks == 7 && owned.AutoCastMaxCasts == 2 && owned.AutoCastPersistId == "audit.persist";
				bool contentOk = ModCoinApi.GetCoinDefinition("audit_owner_x:audit_coin") != null && ModGridItemApi.GetGridItemDefinition("audit_owner_x:audit_item") != null && ModContentRegistry.GetZombieArchetypeId("audit_owner_x:audit_zombie") > 0 && SpellVfxStyleRegistry.Get("audit_owner_x:audit_fx") != null && ReactionRegistry.TagLifetimeTicks == 77 && auditRep.Coins == 1 && auditRep.GridItems == 1 && auditRep.ZombieArchetypes == 1 && auditRep.VfxStyles == 1;
				object ab = MagicSelfTest.NewBoard(100); object ap = MagicSelfTest.AddPlant(ab, 200, 1, 2, 220, 200, 7041); IDisposable autoH = owned != null ? SpellAutoCastApi.RegisterDefinition(ab, new SpellBoard(ab).GetPlants()[0], owned) : null;
				AutoCastInfo[] autoInfos = SpellAutoCastApi.GetAll(ab); bool autoOk = autoH != null && autoInfos.Length == 1 && autoInfos[0].IntervalTicks == 123 && autoInfos[0].PersistId == "audit.persist";
				if (autoH != null) autoH.Dispose();
				SpellBindings.ClearBoard(ab); SpellSystem.ClearBoard(ab); MagicSpellCatalog.RemoveByOwner("audit_owner_x"); ModContentRegistry.UnregisterByOwner("audit_owner_x"); ModGridItemApi.ClearGridItemsByOwner("audit_owner_x"); ModCoinApi.ClearCoinsByOwner("audit_owner_x"); SpellVfxStyleRegistry.RemoveByOwner("audit_owner_x"); ReactionRegistry.TagLifetimeTicks = 120;
				Check("R11 JSON owner/trigger/autocast/content sections(coin/gridItem/zombie/vfx/reactionSettings) load & register", ownedOk && contentOk && autoOk && MagicSpellCatalog.Get("audit_owner_x:audit_spell") == null);
				SpellSystem.ClearBoard(cb);
			});
		}

		public static void CodeSpellTests()
		{
			MagicSelfTest.Section("code-spell", delegate
			{
				SpellDefinition def = new SpellDefinition
				{
					Id = "magic_edition:test_ember", Name = "余烬测试", Description = "代码法术抽象类测试", School = SpellSchoolKind.Arcane, SchoolId = "arcane",
					Targeting = SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board },
					Cost = new SunCost(30), UnlockCondition = MagicUnlockConditions.Always()
				};
				TestEmberSpell code = new TestEmberSpell(def); code.Register();
				SpellDefinition registered = MagicSpellCatalog.Get(def.Id);
				bool structure = registered == def && def.CostManagedBySideEffect && def.Effect != null && def.Image != null && def.Image.Render != null;
				object b = MagicSelfTest.NewBoard(100); SpellCast cast; SpellSystem.Tick(b, 100);
				bool ok = SpellSystem.TryCast(b, def, new NullCaster(), default(SpellAimPoint), null, out cast);
				int sun = ModSceneQuery.Sun(b);
				Check("C01 abstract Spell SideEffect handles cost inside effect (100-30+10=80)", ok && structure && code.SideCalls == 1 && sun == 80 && cast != null && cast.Paid && cast.Completed);
				MagicSpellArtResolver.Draw(def, new ModUIRect(10, 10, 80, 80), null, false);
				MagicSpellArtResolver.Draw(def, new ModUIRect(10, 10, 180, 120), null, true);
				Check("C02 abstract Spell Render drives button and detail art", code.RenderCalls == 2);
				object poor = MagicSelfTest.NewBoard(10); SpellCast poorCast;
				bool poorOk = SpellSystem.TryCast(poor, def, new NullCaster(), default(SpellAimPoint), null, out poorCast);
				Check("C03 SideEffect PayCost failure aborts cleanly without effect/cooldown/active cast", !poorOk && code.SideCalls == 2 && ModSceneQuery.Sun(poor) == 10 && poorCast != null && !poorCast.Paid && poorCast.Completed && SpellSystem.GetActiveCasts(poor).Length == 0);
				IDisposable waive = SpellInterceptorPipeline.Register(SpellInterceptorStage.Pay, p => { if (p.Cast != null && p.Cast.Definition == def) p.CostWaived = true; }, 0);
				object free = MagicSelfTest.NewBoard(10); SpellCast freeCast; bool freeOk = SpellSystem.TryCast(free, def, new NullCaster(), default(SpellAimPoint), null, out freeCast);
				waive.Dispose();
				Check("C04 Pay interceptor waiver respected inside code SideEffect cost", freeOk && ModSceneQuery.Sun(free) == 20 && freeCast != null && freeCast.Paid);
				// 世界释放渲染：活跃持续施法每帧调用 RenderCast，结束后余辉继续一段；瞬间法术成功后进入余辉。
				SpellSystem.RenderCodeSpells(b, null); int cr1 = code.CastRenderCalls; bool cAfter1 = code.LastAfterglow && !code.LastActive;
				SpellSystem.Tick(b, 110); SpellSystem.RenderCodeSpells(b, null); int cr2 = code.CastRenderCalls;
				SpellSystem.Tick(b, 130); SpellSystem.RenderCodeSpells(b, null); int cr3 = code.CastRenderCalls;
				Check("C05 instant Spell afterglow RenderCast drawn then expires (100,110,130)", cr1 == 1 && cr2 == 2 && cr3 == 2 && cAfter1);
				SpellDefinition wardDef = new SpellDefinition
				{
					Id = "magic_edition:test_ember_ward", Name = "余烬结界", School = SpellSchoolKind.Fire, SchoolId = "fire",
					Targeting = SpellTargetingMode.None,
					Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Duration, DurationTicks = 50, Binding = SpellBinding.Board },
					Cost = new SunCost(10), UnlockCondition = MagicUnlockConditions.Always()
				};
				TestEmberSpell ward = new TestEmberSpell(wardDef); ward.Register();
				object rb = MagicSelfTest.NewBoard(100); SpellSystem.Tick(rb, 200); SpellCast wc;
				bool wok = SpellSystem.TryCast(rb, wardDef, new NullCaster(), new SpellAimPoint { Valid = true, Row = 1, Col = 3, X = 360, Y = 240 }, null, out wc);
				SpellSystem.RenderCodeSpells(rb, null); int w1 = ward.CastRenderCalls; bool wActive = ward.LastActive && !ward.LastAfterglow;
				SpellSystem.Tick(rb, 225); SpellSystem.RenderCodeSpells(rb, null); int w2 = ward.CastRenderCalls;
				SpellSystem.Tick(rb, 251); SpellSystem.RenderCodeSpells(rb, null); int w3 = ward.CastRenderCalls; bool wAfter = ward.LastAfterglow;
				Check("C06 active duration spell RenderCast each frame then afterglow; active progress advances [wok=" + wok + " calls=" + w1 + "/" + w2 + "/" + w3 + " active=" + wActive + " after=" + wAfter + " live=" + SpellSystem.GetActiveCasts(rb).Length + " prog=" + ward.LastProgress + "]", wok && w1 == 1 && wActive && w2 == 2 && w3 == 3 && wAfter && SpellSystem.GetActiveCasts(rb).Length == 0);
				// 抽象派系类：注册、按钮/默认法术图由子类绘制；图鉴默认图解析回调到抽象方法。
				SpellSchoolDefinition schoolDef = new SpellSchoolDefinition { Id = "magic_edition:test_school", Name = "测试派系", Glyph = "测", Accent = new SexyColor(120, 220, 200) };
				TestRuneSchool school = new TestRuneSchool(schoolDef); SpellSchool regSchool = school.Register();
				bool schoolReg = ReferenceEquals(regSchool, school) && ReferenceEquals(SpellSchoolRegistry.Get("magic_edition:test_school"), school) && school.Name == "测试派系" && school.Accent.mGreen == 220;
				school.RenderButton(new SpellSchoolButtonContext { Rect = new ModUIRect(0, 0, 80, 60), School = school });
				school.RenderDefaultSpellImage(new SpellImageContext { Rect = new ModUIRect(0, 0, 80, 80), Spell = def, School = school });
				SpellDefinition noImgDef = new SpellDefinition { Id = "magic_edition:test_school_probe", Name = "派系图测试", SchoolId = "magic_edition:test_school" };
				MagicSpellArtResolver.DrawSchoolDefault(noImgDef, new ModUIRect(0, 0, 80, 80), null, false);
				MagicSpellArtResolver.DrawSchoolDefault(noImgDef, new ModUIRect(0, 0, 160, 120), null, true);
				Check("C07 abstract SpellSchool subclass drives button and school default images", schoolReg && school.ButtonCalls == 1 && school.ImageCalls == 3);
				school.Unregister();
				ward.Unregister();
				// 法术自身副作用：支付30、副作用加 10 阳光（无等级参数，结果与基础施放一致）。
				object lb = MagicSelfTest.NewBoard(100); SpellSystem.Tick(lb, 300); SpellCast l2cast;
				int sideBefore2 = code.SideCalls; bool l2ok = SpellSystem.TryCast(lb, def, new NullCaster(), default(SpellAimPoint), null, out l2cast);
				int l2sun = ModSceneQuery.Sun(lb);
				Check("C08 spell-owned SideEffect without level: pays30 adds10 =>80", l2ok && l2cast != null && l2sun == 80 && code.SideCalls == sideBefore2 + 1);
				code.Unregister();
				SpellSystem.ClearBoard(b); SpellSystem.ClearBoard(poor); SpellSystem.ClearBoard(free); SpellSystem.ClearBoard(rb); SpellSystem.ClearBoard(lb);
			});
		}

		public static void GoalRoundTests()
		{
			MagicSelfTest.Section("goal-round", delegate
			{
				// G01 形态绑定：每植物形态 1 主动 + 多被动；不同形态独立；僵尸/子弹等仅被动、多被动。
				SpellAttachments.Clear();
				SpellDefinition fire = MagicSpellCatalog.Get("magic_edition:fireball"), meteor = MagicSpellCatalog.Get("magic_edition:meteor"), sun = MagicSpellCatalog.Get("magic_edition:sun_burst"), portal = MagicSpellCatalog.Get("magic_edition:portal_summon");
				string p0 = SpellAttachments.PlantKey(0, 0), p1 = SpellAttachments.PlantKey(0, 1), pc = SpellAttachments.PlantKey(0, 0, "audit:custom"), r = string.Empty, r2 = string.Empty;
				bool bindActive1 = SpellAttachments.TryBindActive(p0, fire.Id, out r);
				bool rejectSecondActive = !SpellAttachments.TryBindActive(p0, meteor.Id, out r2) && r2.Contains("最多绑定 1 个主动技能");
				bool idempotentActive = SpellAttachments.TryBindActive(p0, fire.Id, out r);
				bool otherFormActive = SpellAttachments.TryBindActive(p1, meteor.Id, out r) && SpellAttachments.TryBindActive(pc, fire.Id, out r);
				bool manyPassive = SpellAttachments.TryBindPassive(p0, sun.Id, out r) && SpellAttachments.TryBindPassive(p0, portal.Id, out r) && SpellAttachments.TryBindPassive("zombie:audit_boss", sun.Id, out r) && SpellAttachments.TryBindPassive("zombie:audit_boss", portal.Id, out r) && SpellAttachments.TryBindPassive("projectile:audit_shot", sun.Id, out r) && SpellAttachments.TryBindPassive("projectile:audit_shot", portal.Id, out r);
				bool nonPlantNoActive = !SpellAttachments.TryBindActive("zombie:audit_boss", fire.Id, out r2) && r2.Contains("不支持主动") && !SpellAttachments.TryBindActive("projectile:audit_shot", fire.Id, out r2) && !SpellAttachments.TryBindActive("griditem:audit", fire.Id, out r2);
				bool records = SpellAttachments.GetActive(p0) == fire && SpellAttachments.GetActive(p1) == meteor && SpellAttachments.GetActive(pc) == fire && SpellAttachments.GetPassiveIds(p0).Length == 2 && SpellAttachments.GetPassiveIds("zombie:audit_boss").Length == 2 && SpellAttachments.GetPassiveIds("projectile:audit_shot").Length == 2;
				// 目标视图解析形态键：原版植物不同形态得到不同键。
				object fb = MagicSelfTest.NewBoard(100); object fp0 = MagicSelfTest.AddPlant(fb, 300, 1, 2, 220, 200, 9701), fp1 = MagicSelfTest.AddPlant(fb, 300, 1, 3, 300, 200, 9702); MagicSelfTest.Set(fp1, "mModFormIndex", 1);
				SpellTarget[] fps = new SpellBoard(fb).GetPlants(); bool keyByForm = SpellAttachments.GetKey(fps[0]) != SpellAttachments.GetKey(fps[1]) && SpellAttachments.GetKey(fps[0]) == SpellAttachments.PlantKey(fps[0].Plant.SeedType, 0, fps[0].Plant.ContentId) && SpellAttachments.GetKey(fps[1]) == SpellAttachments.PlantKey(fps[1].Plant.SeedType, 1, fps[1].Plant.ContentId);
				SpellAttachments.Clear();
				Check("G01 form attachments: one active per plant form + unlimited passives; other kinds passive-only", bindActive1 && rejectSecondActive && idempotentActive && otherFormActive && manyPassive && nonPlantNoActive && records && keyByForm);

				// G02 释放方式由法术决定：对象/格子/任意场地内 + predicate；未设置按 Targeting 默认推导。
				object rb = MagicSelfTest.NewBoard(100); object rp = MagicSelfTest.AddPlant(rb, 300, 1, 2, 220, 200, 9711); object rz = MagicSelfTest.AddZombie(rb, 300, 1, 400, 200, 9712);
				Array gsq = (Array)MagicSelfTest.Get(rb, "mGridSquareType"); Type gst = gsq.GetType().GetElementType(); if (gst != null) gsq.SetValue(Enum.Parse(gst, "GRIDSQUARE_POOL"), 2, 2);
				SpellDefinition cellRule = new SpellDefinition { Id = "magic_edition:audit_release_cell", Name = "泳池限定", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.Point, ReleaseRule = SpellReleaseRules.Rule(SpellReleaseMode.Cell, "cell.pool == 1", "只能释放在泳池格") };
				int cx, cy, cw, ch; ModNativeWorldApi.GetCellBounds(rb, 2, 2, out cx, out cy, out cw, out ch);
				SpellReleaseContext poolCtx = SpellReleaseRules.Evaluate(cellRule, new SpellBoard(rb), cx + cw / 2, cy + ch / 2);
				int gx, gy, gw, gh; ModNativeWorldApi.GetCellBounds(rb, 1, 1, out gx, out gy, out gw, out gh);
				SpellReleaseContext grassCtx = SpellReleaseRules.Evaluate(cellRule, new SpellBoard(rb), gx + gw / 2, gy + gh / 2);
				SpellDefinition anyRule = new SpellDefinition { Id = "magic_edition:audit_release_any", Name = "场地任意", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.PointAndEntity, ReleaseRule = SpellReleaseRules.Rule(SpellReleaseMode.Anywhere, "field.in == 1", "只能释放在场地内") };
				SpellReleaseContext anyIn = SpellReleaseRules.Evaluate(anyRule, new SpellBoard(rb), cx + 13, cy + 17);
				int left, top, right, bottom; ModNativeWorldApi.GetFieldBounds(rb, out left, out top, out right, out bottom);
				SpellReleaseContext anyOut = SpellReleaseRules.Evaluate(anyRule, new SpellBoard(rb), left - 25, top - 25);
				SpellDefinition objRule = new SpellDefinition { Id = "magic_edition:audit_release_obj", Name = "僵尸对象", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.Entity, ReleaseRule = SpellReleaseRules.Rule(SpellReleaseMode.Object, "target.tag.zombie == 1", "只能选择僵尸对象") };
				SpellReleaseContext zObj = SpellReleaseRules.Evaluate(objRule, new SpellBoard(rb), 400, 200), pObj = SpellReleaseRules.Evaluate(objRule, new SpellBoard(rb), 220, 200);
				SpellReleaseMode dCell = SpellReleaseRules.EffectiveMode(new SpellDefinition { Targeting = SpellTargetingMode.Point }), dObj = SpellReleaseRules.EffectiveMode(new SpellDefinition { Targeting = SpellTargetingMode.Entity }), dAny = SpellReleaseRules.EffectiveMode(new SpellDefinition { Targeting = SpellTargetingMode.PointAndEntity });
				Check("G02 release rules: object/cell/anywhere with predicates; default by Targeting [pool=" + poolCtx.Allowed + "/" + poolCtx.CellCol + "," + poolCtx.CellRow + " grass=" + grassCtx.Allowed + "/" + grassCtx.RejectReason + " anyIn=" + anyIn.Allowed + "/" + anyIn.InField + " anyOut=" + anyOut.Allowed + "/" + anyOut.RejectReason + " zObj=" + zObj.Allowed + "/" + zObj.HasTarget + " pObj=" + pObj.Allowed + "/" + pObj.HasTarget + "/" + pObj.RejectReason + "]", poolCtx.Allowed && !grassCtx.Allowed && grassCtx.RejectReason.Contains("泳池") && anyIn.Allowed && !anyOut.Allowed && anyOut.RejectReason.Contains("场地") && zObj.Allowed && pObj.HasTarget && !pObj.Allowed && pObj.RejectReason.Contains("僵尸") && dCell == SpellReleaseMode.Cell && dObj == SpellReleaseMode.Object && dAny == SpellReleaseMode.Anywhere);

				// G02b 选择框贴合单格：DrawCellFrame 使用的整格矩形与 GetCellBounds 完全一致；格内四角都解析为同一格。
				SpellDefinition wallRule = MagicSpellCatalog.Get("magic_edition:ice_wall");
				int fx, fy, fw, fh; ModNativeWorldApi.GetCellBounds(rb, 2, 5, out fx, out fy, out fw, out fh);
				SpellReleaseContext frameCtx = SpellReleaseRules.Evaluate(wallRule, new SpellBoard(rb), fx + fw - 1, fy + fh - 1);
				ModUIRect frameRect;
				bool frameRectOk = SpellReleaseRenderContext.TryGetCellRect(frameCtx, out frameRect) && frameCtx.Allowed && frameCtx.CellRow == 2 && frameCtx.CellCol == 5 && frameRect.X == fx && frameRect.Y == fy && frameRect.Width == fw && frameRect.Height == fh;
				bool cornersOk = ModNativeWorldApi.PixelToGridX(rb, fx, fy) == 5 && ModNativeWorldApi.PixelToGridY(rb, fx, fy) == 2 && ModNativeWorldApi.PixelToGridX(rb, fx + fw - 1, fy + fh - 1) == 5 && ModNativeWorldApi.PixelToGridY(rb, fx + fw - 1, fy + fh - 1) == 2;
				Check("G02b cell selection frame equals exact GetCellBounds rect; corners resolve to same cell", wallRule != null && frameRectOk && cornersOk);

				// G03 代价不足无法进入选点：PrecheckRelease 在进入前返回费用原因；不足时 CastForRelease 也不成功。
				string costPath = Path.Combine(Path.GetTempPath(), "magic_selftest_goal_cost_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json"); MagicProfileStore.UsePathForTests(costPath);
				object poor = MagicSelfTest.NewBoard(100); string poorReason = MagicSpellInput.PrecheckRelease(fire, new SpellBoard(poor));
				MagicSelfTest.SetSun(poor, 200); string richReason = MagicSpellInput.PrecheckRelease(fire, new SpellBoard(poor));
				MagicSelfTest.SetSun(poor, 100); MagicUI.TestBoardOverride = poor; bool castPoor = !MagicSpellInput.CastForRelease(fire.Id) && MagicSpellInput.LastError.Contains("阳光不足"); MagicUI.TestBoardOverride = null;
				Check("G03 cost precheck blocks target selection before entering [poor=" + poorReason + " rich=" + richReason + " castPoor=" + castPoor + " last=" + MagicSpellInput.LastError + "]", poorReason.Contains("阳光不足") && string.IsNullOrEmpty(richReason) && castPoor);

				// G04 状态 JSON 公式与 on_apply/on_expire 钩子：stacks=2 时每 tick 伤害4/治疗2，施加+5阳光，到期+7阳光。
				string stJson = "{\"statuses\":[{\"id\":\"magic_edition:audit_status_fx\",\"name\":\"审计状态\",\"durationTicks\":2,\"maxStacks\":3,\"tickIntervalTicks\":1,\"damagePerTickFormula\":\"2\",\"healPerTickFormula\":\"1\",\"speedMultiplierFormula\":\"if(stacks >= 2, 0.5, 1)\",\"onApply\":[{\"op\":\"add_sun\",\"amount\":\"5\"}],\"onExpire\":[{\"op\":\"add_sun\",\"amount\":\"7\"}]}]}";
				MagicLoadReport stRep = MagicContentLoader.LoadJson(stJson, "audit-status"); object sb = MagicSelfTest.NewBoard(0); object sz = MagicSelfTest.AddZombie(sb, 500, 1, 400, 200, 9721);
				bool stApplied = stRep.Errors.Count == 0 && ModStatusRegistry.GetStatusDefinition("magic_edition:audit_status_fx") != null && ModStatusRegistry.ApplyStatus(sz, "magic_edition:audit_status_fx", 2, 2, null);
				int sunApply = ModSceneQuery.Sun(sb); MethodInfo beforeZ = typeof(ModStatusRegistry).GetMethod("BeforeZombieUpdate", BindingFlags.NonPublic | BindingFlags.Static);
				if (beforeZ != null) { beforeZ.Invoke(null, new object[] { sz }); }
				int hpTick1 = (int)MagicSelfTest.Get(sz, "mBodyHealth"), sunTick1 = ModSceneQuery.Sun(sb);
				if (beforeZ != null) { beforeZ.Invoke(null, new object[] { sz }); }
				int hpFx = (int)MagicSelfTest.Get(sz, "mBodyHealth"), sunFx = ModSceneQuery.Sun(sb); bool stillHas = ModStatusRegistry.HasStatus(sz, "magic_edition:audit_status_fx");
				ModStatusDefinition stDef = ModStatusRegistry.GetStatusDefinition("magic_edition:audit_status_fx"); float healProbe = -1f, dmgProbe = -1f, speedProbe = -1f;
				if (stDef != null) { ModStatusInstance pi = new ModStatusInstance { Definition = stDef, Stacks = 2, RemainingTicks = 2 }; ModStatusContext pctx = new ModStatusContext { Definition = stDef, Instance = pi, Entity = sz }; if (stDef.HealPerTickResolver != null) healProbe = stDef.HealPerTickResolver(pctx); if (stDef.DamagePerTickResolver != null) dmgProbe = stDef.DamagePerTickResolver(pctx); if (stDef.SpeedMultiplierResolver != null) speedProbe = stDef.SpeedMultiplierResolver(pctx); }
				Check("G04 status numeric formulas + on_apply/on_expire hooks [applied=" + stApplied + " errors=" + stRep.Errors.Count + " sun=" + sunApply + "/" + sunFx + " hp=" + hpFx + " tick1=" + hpTick1 + "/sun" + sunTick1 + " has=" + stillHas + " probes=" + dmgProbe + "/" + healProbe + "/" + speedProbe + " max=" + MagicSelfTest.Get(sz, "mBodyMaxHealth") + "]", stApplied && sunApply == 5 && hpFx == 496 && sunFx == 12 && !stillHas);

				// G05 zone 形状 JSON 化：row/rect 仅命中指定行/矩形，不再只能圆形。
				object zb = MagicSelfTest.NewBoard(100); object zr1 = MagicSelfTest.AddZombie(zb, 500, 1, 400, 200, 9731); object zr2 = MagicSelfTest.AddZombie(zb, 500, 2, 400, 300, 9732);
				SpellDefinition rowDef = new SpellDefinition { Id = "magic_edition:audit_zone_row", Name = "行区域", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.Point, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Location }, Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new ZoneNode { Shape = "row", Row = "1", Damage = "10", AffectZombies = true } })) };
				SpellCast zc; bool zOk = SpellSystem.TryCast(zb, rowDef, new NullCaster(), new SpellAimPoint { Valid = true, Row = 0, Col = 2, X = 300, Y = 150 }, null, out zc);
				SpellDefinition rectDef = new SpellDefinition { Id = "magic_edition:audit_zone_rect", Name = "矩形区域", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Targeting = SpellTargetingMode.Point, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Location }, Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new ZoneNode { Shape = "rect", MinRow = "2", MaxRow = "2", MinCol = "0", MaxCol = "8", Damage = "7", AffectZombies = true } })) };
				bool zOk2 = SpellSystem.TryCast(zb, rectDef, new NullCaster(), new SpellAimPoint { Valid = true, Row = 0, Col = 2, X = 300, Y = 150 }, null, out zc);
				int zHp1 = (int)MagicSelfTest.Get(zr1, "mBodyHealth"), zHp2 = (int)MagicSelfTest.Get(zr2, "mBodyHealth");
				Check("G05 zone JSON shapes row/rect target correct rows only [ok=" + zOk + "/" + zOk2 + " hp=" + zHp1 + "/" + zHp2 + "]", zOk && zOk2 && zHp1 == 490 && zHp2 == 493);

				// G06 空派系不显示；排序默认解锁在前→专属→字母正序，专属关闭时回正常字母序、解锁切换后锁定在前。
				EmptyAuditSchool emptySchool = new EmptyAuditSchool(new SpellSchoolDefinition { Id = "audit_empty_school", Name = "空派系", Glyph = "空" }); emptySchool.Register();
				MethodInfo getVis = typeof(MagicUI).GetMethod("GetVisibleSchools", BindingFlags.Static | BindingFlags.NonPublic); SpellSchool[] vis = (SpellSchool[])getVis.Invoke(null, null);
				bool emptyHidden = !vis.Any(s => s.Id == "audit_empty_school") && vis.All(s => MagicSpellCatalog.All().Any(d => d != null && !d.HiddenFromBook && string.Equals(SpellSchoolRegistry.NormalizeId(d.SchoolId), SpellSchoolRegistry.NormalizeId(s.Id), StringComparison.OrdinalIgnoreCase)));
				emptySchool.Unregister(); MethodInfo sortM = typeof(MagicUI).GetMethod("SortSpells", BindingFlags.Static | BindingFlags.NonPublic);
				FieldInfo sfEx = typeof(MagicUI).GetField("sSortExclusiveFirst", BindingFlags.Static | BindingFlags.NonPublic), sfUp = typeof(MagicUI).GetField("sSortUnlockedFirst", BindingFlags.Static | BindingFlags.NonPublic), sfAlpha = typeof(MagicUI).GetField("sSortAlphaAsc", BindingFlags.Static | BindingFlags.NonPublic);
				sfEx.SetValue(null, true); sfUp.SetValue(null, true); sfAlpha.SetValue(null, true);
				List<SpellDefinition> sortedEx = (List<SpellDefinition>)sortM.Invoke(null, new object[] { MagicSpellCatalog.All().Where(d => d != null && !d.HiddenFromBook) });
				int iSun = sortedEx.FindIndex(d => d.Id == "magic_edition:sun_rain"), iFire = sortedEx.FindIndex(d => d.Id == "magic_edition:fireball");
				bool exFirst = iSun >= 0 && iFire >= 0 && iSun < iFire;
				sfEx.SetValue(null, false); List<SpellDefinition> sortedNormal = (List<SpellDefinition>)sortM.Invoke(null, new object[] { MagicSpellCatalog.All().Where(d => d != null && !d.HiddenFromBook) });
				bool normalAlpha = sortedNormal.FindIndex(d => d.Id == "magic_edition:fireball") < sortedNormal.FindIndex(d => d.Id == "magic_edition:sun_rain");
				sfUp.SetValue(null, false); List<SpellDefinition> sortedLockedFirst = (List<SpellDefinition>)sortM.Invoke(null, new object[] { MagicSpellCatalog.All().Where(d => d != null && !d.HiddenFromBook) });
				bool lockedBefore = sortedLockedFirst.FindIndex(d => d.Id == "magic_edition:meteor") < sortedLockedFirst.FindIndex(d => d.Id == "magic_edition:fireball");
				sfUp.SetValue(null, true); sfEx.SetValue(null, true); sfAlpha.SetValue(null, true);
				bool artReady = ModArtRegistry.GetArtById(ExampleFixtures.IceWallArtId) != null;
				Check("G06 empty school hidden, default/exclusive/alpha/unlock sorting toggles, ice wall art registered", emptyHidden && exFirst && normalAlpha && lockedBefore && artReady);

				// G07 代码法术自定义释放规则/渲染覆盖：ReleaseMode 由 Spell 子类决定，CanReleaseAt/RenderRelease 被框架调用。
				AuditReleaseSpell relSpell = new AuditReleaseSpell(new SpellDefinition { Id = "magic_edition:audit_custom_release", Name = "自定释放", Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board } });
				int rx0, ry0, rw0, rh0; ModNativeWorldApi.GetCellBounds(rb, 0, 0, out rx0, out ry0, out rw0, out rh0); int rx1, ry1, rw1, rh1; ModNativeWorldApi.GetCellBounds(rb, 1, 0, out rx1, out ry1, out rw1, out rh1);
				SpellReleaseContext crOk = SpellReleaseRules.Evaluate(relSpell.Definition, new SpellBoard(rb), rx0 + rw0 / 2, ry0 + rh0 / 2), crBad = SpellReleaseRules.Evaluate(relSpell.Definition, new SpellBoard(rb), rx1 + rw1 / 2, ry1 + rh1 / 2);
				bool rendered = relSpell.RenderRelease(new SpellReleaseRenderContext { Definition = relSpell.Definition, Spell = relSpell, Release = crOk, Draw = null, Danger = new SexyColor(255, 112, 104) });
				Check("G07 abstract Spell own release mode/predicate/custom rendering override", crOk.Allowed && !crBad.Allowed && crBad.RejectReason.Contains("审计自定义") && rendered && relSpell.RenderCalled);

				// G08 JSON 纯数据植物/子弹段与 attachments 段：数据定义独立归属，主动/被动绑定限制生效。
				string contentJson = "{\"schemaVersion\":1,\"owner\":\"audit_goal_content\",\"plants\":[{\"id\":\"audit_plant\",\"name\":\"审计植物\",\"visualSeedType\":0,\"maxHealth\":260,\"cost\":75}],\"projectiles\":[{\"id\":\"audit_bullet\",\"name\":\"审计子弹\",\"visualType\":0,\"damage\":17,\"fromZombie\":false}],\"spells\":[{\"id\":\"audit_active\",\"name\":\"审计主动\",\"school\":\"Fire\",\"targeting\":\"none\",\"activation\":\"active\",\"effectGraph\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]},{\"id\":\"audit_passive\",\"name\":\"审计被动\",\"school\":\"Fire\",\"targeting\":\"none\",\"activation\":\"passive\",\"effectGraph\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]}],\"attachments\":[{\"kind\":\"plant\",\"seedType\":0,\"formIndex\":0,\"active\":[\"audit_active\"],\"passive\":[\"audit_passive\"]},{\"target\":\"zombie:type:1\",\"active\":[\"audit_active\"]}]}";
				MagicLoadReport cjRep = MagicContentLoader.LoadJson(contentJson, "audit-goal-content", "audit_goal_content");
				bool cjOk = ModContentRegistry.GetPlantSeedTypeById("audit_goal_content:audit_plant") >= 0 && ModContentRegistry.GetProjectileDefinition(ModContentRegistry.GetProjectileTypeById("audit_goal_content:audit_bullet")) != null && MagicSpellCatalog.Get("audit_goal_content:audit_active") != null && MagicSpellCatalog.Get("audit_goal_content:audit_passive") != null;
				string plant0Key = SpellAttachments.PlantKey(0, 0); bool attOk = SpellAttachments.GetActive(plant0Key) != null && SpellAttachments.GetActive(plant0Key).Id == "audit_goal_content:audit_active" && SpellAttachments.GetPassiveIds(plant0Key).Contains("audit_goal_content:audit_passive") && cjRep.Errors.Any(e => e.Contains("附") || e.Contains("不支持主动") || e.Contains("不支持"));
				SpellAttachments.Clear(); MagicSpellCatalog.RemoveByOwner("audit_goal_content"); ModContentRegistry.UnregisterByOwner("audit_goal_content");
				Check("G08 JSON pure-data plants/projectiles + attachments load; zombie active binding rejected", cjOk && attOk);

				// G09 通关解锁法术：提交到统一奖励界面（法术自身绘制+描述），不再在菜单弹消息。
				string winPath = Path.Combine(Path.GetTempPath(), "magic_selftest_goal_win_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json"); MagicProfileStore.UsePathForTests(winPath);
				MagicProfile winProf = MagicProfileStore.Current; bool lightningLocked = !winProf.IsUnlocked(MagicSpellCatalog.Get("magic_edition:lightning_chain"));
				int pendingBefore = ModAwardRegistry.PendingCount;
				List<SpellDefinition> winUnlocks = MagicProfileStore.RecordWinWithUnlocks(3);
				bool collected = lightningLocked && winUnlocks.Any(d => d.Id == "magic_edition:lightning_chain") && winProf.IsUnlocked(MagicSpellCatalog.Get("magic_edition:lightning_chain"));
				MagicUI.EnqueueWinUnlocks(winUnlocks); string[] winTexts = MagicUI.WinUnlockNoticesForTests;
				bool textsOk = winTexts.Length == winUnlocks.Count && winUnlocks.Any(d => Array.Exists(winTexts, s => s == d.Description || s == d.Name));
				bool submittedToAwards = ModAwardRegistry.PendingCount - pendingBefore == winUnlocks.Count && winUnlocks.Any(d => ModAwardRegistry.CollectPages().Any(p => p.Id == "unlock:" + d.Id && p.Draw != null && p.Description == d.Description));
				object wb = MagicSelfTest.NewBoard(100); MagicSelfTest.Set(wb, "mLevelComplete", true);
				bool noMenuNotice = !MagicUI.ShouldShowWinUnlockNotices(wb) && MagicUI.ComputeWinUnlockNoticeRects(wb, 2).Length == 0;
				MagicUI.ClearWinUnlocks(); bool cleared = MagicUI.WinUnlockNoticesForTests.Length == 0;
				Check("G09 win unlocks submit to award UI (spell draw + description), no menu notice, cleared", collected && textsOk && submittedToAwards && noMenuNotice && cleared);

				// G10 严格 JSON 诊断：未知 effect op 报错；根/法术未知字段写警告；统一报告文本包含 ERROR/WARN 供诊断面板展示。
				string strictJson = "{\"schemaVersion\":1,\"owner\":\"audit_strict_owner\",\"bogusRoot\":1,\"spells\":[{\"id\":\"audit_bad\",\"name\":\"Bad\",\"school\":\"Fire\",\"targeting\":\"none\",\"bogusField\":true,\"effectGraph\":[{\"op\":\"totally_unknown\",\"x\":1},{\"op\":\"add_sun\",\"amount\":\"1\"}]}]}";
				MagicLoadReport strictRep = MagicContentLoader.LoadJson(strictJson, "audit-strict", "audit_strict_owner"); string strictText = strictRep.ToDisplayText();
				bool strictOk = strictRep.Errors.Any(e => e.Contains("unknown effect op") && e.Contains("totally_unknown")) && strictRep.Warnings.Any(w => w.Contains("bogusRoot")) && strictRep.Warnings.Any(w => w.Contains("bogusField")) && strictText.Contains("ERROR:") && strictText.Contains("WARN:");
				MagicSpellCatalog.RemoveByOwner("audit_strict_owner");
				Check("G10 strict loader report: unknown effect op in errors; unknown root/spell fields in warnings; panel text", strictOk);

				// G11 第二遍资源/状态引用校验 + 诊断面板展示：有效跨引用通过；缺失资源/状态公式引用进 Errors；面板可打开/关闭。
				string goodRefJson = "{\"schemaVersion\":1,\"owner\":\"audit_refs_good\",\"resources\":[{\"id\":\"audit_refs_good:audit_mana\",\"name\":\"审计法力\",\"maxValue\":50}],\"statuses\":[{\"id\":\"audit_refs_good:audit_mark\",\"name\":\"审计印记\",\"durationTicks\":10}],\"spells\":[{\"id\":\"audit_ref_good\",\"name\":\"引用有效\",\"school\":\"Fire\",\"targeting\":\"none\",\"effectGraph\":[{\"op\":\"add_resource\",\"resourceId\":\"audit_refs_good:audit_mana\",\"amount\":\"1\"},{\"op\":\"apply_status\",\"statusId\":\"audit_refs_good:audit_mark\",\"durationTicks\":10}]}]}";
				MagicLoadReport goodRef = MagicContentLoader.LoadJson(goodRefJson, "audit-ref-good", "audit_refs_good");
				string badRefJson = "{\"schemaVersion\":1,\"owner\":\"audit_refs_bad\",\"spells\":[{\"id\":\"audit_ref_bad\",\"name\":\"引用错误\",\"school\":\"Fire\",\"targeting\":\"none\",\"effectGraph\":[{\"op\":\"apply_status\",\"statusId\":\"audit_refs_bad:missing_status\",\"durationTicks\":10},{\"op\":\"add_resource\",\"resourceId\":\"audit_refs_bad:missing_res\",\"amount\":\"resource('audit_refs_bad:missing_res2')\"}]}]}";
				MagicLoadReport badRef = MagicContentLoader.LoadJson(badRefJson, "audit-ref-bad", "audit_refs_bad");
				bool validRefs = goodRef.Errors.Count == 0;
				bool invalidRefs = badRef.Errors.Any(e => e.Contains("unresolved status") && e.Contains("missing_status")) && badRef.Errors.Any(e => e.Contains("unresolved resource") && e.Contains("missing_res")) && badRef.Errors.Any(e => e.Contains("unresolved resource formula") && e.Contains("missing_res2"));
				bool panelOpened = MagicDiagnosticsUi.Open(badRef); ModPanel diagPanel = ModUIApi.GetPanels().FirstOrDefault(p => p != null && p.Id == "magic_load_diagnostics");
				bool panelContent = panelOpened && MagicDiagnosticsUi.IsOpen && diagPanel != null && MagicDiagnosticsUi.CurrentText.Contains("ERROR:") && MagicDiagnosticsUi.CurrentText.Contains("missing_status");
				try { if (diagPanel != null && diagPanel.Spec != null && diagPanel.Spec.OnDraw != null) diagPanel.Spec.OnDraw(diagPanel, null); } catch { }
				MagicDiagnosticsUi.Close(); bool panelClosed = !MagicDiagnosticsUi.IsOpen;
				MagicSpellCatalog.RemoveByOwner("audit_refs_good"); MagicSpellCatalog.RemoveByOwner("audit_refs_bad"); try { ResourceRegistry.RemoveByOwner("audit_refs_good"); } catch { }
				Check("G11 two-pass cross references + diagnostics panel (" + goodRef.Errors.Count + " good errors, " + badRef.Errors.Count + " bad errors)", validRefs && invalidRefs && panelContent && panelClosed);

				// G12 声明式自动施法模板 + 归属隔离 locale：第三方植物仅靠 JSON autocast.target 即自动注册，无需自身生成回调调用 RegisterDefinition。
				string autoJson = "{\"schemaVersion\":1,\"owner\":\"audit_auto_owner\",\"locale\":{\"spell.autotest.name\":\"本地化自动法术\"},\"plants\":[{\"id\":\"audit_auto_plant\",\"name\":\"自动施法植物\",\"visualSeedType\":0,\"maxHealth\":300,\"cost\":50,\"behavior\":{\"onInitialize\":[{\"op\":\"add_sun\",\"amount\":\"3\"}],\"onTick\":{\"interval\":2,\"effects\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]}}}],\"projectiles\":[{\"id\":\"audit_auto_bullet\",\"name\":\"JSON行为子弹\",\"visualType\":0,\"damage\":5,\"behavior\":{\"onUpdate\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]}}],\"spells\":[{\"id\":\"audit_auto_passive\",\"name\":\"spell.autotest.name\",\"description\":\"declarative autocast\",\"school\":\"Fire\",\"targeting\":\"none\",\"activation\":\"passive\",\"autocast\":{\"intervalTicks\":10,\"initialDelayTicks\":0,\"jitterTicks\":0,\"target\":\"plant:audit_auto_owner:audit_auto_plant\"},\"effectGraph\":[{\"op\":\"add_sun\",\"amount\":\"7\"}]}]}";
				MagicLoadReport autoRep = MagicContentLoader.LoadJson(autoJson, "audit-auto", "audit_auto_owner");
				string autoSpellId = "audit_auto_owner:audit_auto_passive"; SpellDefinition autoDef = MagicSpellCatalog.Get(autoSpellId);
				bool autoLoaded = autoRep.Errors.Count == 0 && autoDef != null && autoDef.HasDeclarativeAutoCast && autoDef.AutoCastTargetKind == "plant" && autoDef.Name == "本地化自动法术";
				object ab = MagicSelfTest.NewBoard(0); object ap = MagicSelfTest.AddPlant(ab, 300, 1, 2, 220, 200, 9911); int autoSeed = ModContentRegistry.GetPlantSeedTypeById("audit_auto_owner:audit_auto_plant");
				Type seedT = typeof(ModNativeWorldApi).Assembly.GetTypes().First(t => t.Name == "SeedType"); MagicSelfTest.Set(ap, "mSeedType", Enum.ToObject(seedT, autoSeed));
				MagicGameplay.SyncDeclarativeAutoCasts(ab); AutoCastInfo[] regs = SpellAutoCastApi.GetAll(ab);
				bool autoRegistered = autoLoaded && regs.Length == 1 && regs[0].Definition == autoDef && regs[0].Definition.Id == autoSpellId && regs[0].IntervalTicks == 10 && regs[0].PersistId.StartsWith("autocast_template:", StringComparison.OrdinalIgnoreCase);
				MagicGameplay.SyncDeclarativeAutoCasts(ab); bool idempotent = SpellAutoCastApi.GetAll(ab).Length == 1;
				SpellSystem.Tick(ab, 11); AutoCastInfo[] afterTick = SpellAutoCastApi.GetAll(ab); bool castRan = afterTick.Length == 1 && afterTick[0].CastsDone >= 1 && ModSceneQuery.Sun(ab) >= 7;
				// 纯 JSON 行为脚本：加载后植物/子弹得到脚本行为对象；事件 EffectGraph 以实体为 query_result 执行（onInitialize +3，onTick 每2次 +1）。
				ModPlantDefinition autoPlantDef = ModContentRegistry.GetPlantDefinition(autoSeed); ModProjectileDefinition autoProjDef = ModContentRegistry.GetProjectileDefinition(ModContentRegistry.GetProjectileTypeById("audit_auto_owner:audit_auto_bullet"));
				JsonBehaviourSet plantScript = JsonBehaviourSet.Parse(Newtonsoft.Json.Linq.JObject.Parse("{\"onInitialize\":[{\"op\":\"add_sun\",\"amount\":\"3\"}],\"onTick\":{\"interval\":2,\"effects\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]}}")); int sunBeforeBeh = ModSceneQuery.Sun(ab);
				JsonBehaviourRunner.Run(plantScript, "onInitialize", ab, ap, SpellEntityKind.Plant, 0); int sunInit = ModSceneQuery.Sun(ab);
				JsonBehaviourRunner.Run(plantScript, "onTick", ab, ap, SpellEntityKind.Plant, 1); int behSun1 = ModSceneQuery.Sun(ab);
				JsonBehaviourRunner.Run(plantScript, "onTick", ab, ap, SpellEntityKind.Plant, 2); int behSun2 = ModSceneQuery.Sun(ab);
				bool jsonBehaviour = autoPlantDef != null && autoPlantDef.Behaviour is JsonPlantBehaviour && autoProjDef != null && autoProjDef.Behaviour is JsonProjectileBehaviour && sunInit == sunBeforeBeh + 3 && behSun1 == sunInit && behSun2 == sunInit + 1;
				// 同名键第二归属不覆盖第一归属；移除归属后回退全局。
				string locOwner2 = "{\"schemaVersion\":1,\"owner\":\"audit_auto_owner2\",\"locale\":{\"spell.autotest.name\":\"别的归属\"}}"; MagicContentLoader.LoadJson(locOwner2, "audit-auto2", "audit_auto_owner2");
				bool locIsolated = MagicLoc.Get("spell.autotest.name", null, "audit_auto_owner") == "本地化自动法术" && MagicLoc.Get("spell.autotest.name", null, "audit_auto_owner2") == "别的归属" && MagicLoc.Get("spell.autotest.name", "GLOBAL") == "GLOBAL";
				SpellAutoCastApi.ClearBoard(ab); MagicSpellCatalog.RemoveByOwner("audit_auto_owner"); ModContentRegistry.UnregisterByOwner("audit_auto_owner"); MagicLoc.RemoveOwner("audit_auto_owner"); MagicLoc.RemoveOwner("audit_auto_owner2"); MagicSpellCatalog.RemoveByOwner("audit_auto_owner2");
				Check("G12 declarative autocast target auto-registers third-party plant, JSON behavior scripts (plant/projectile) run; owner locale isolated [" + sunBeforeBeh + "/" + sunInit + "/" + behSun1 + "/" + behSun2 + "]", autoLoaded && autoRegistered && idempotent && castRan && locIsolated && jsonBehaviour);

				// G13 释放预览圈自定义绘制：JSON preview.range/affected 样式与代码自定义绘制器可单独接管/隐藏
				string previewJson = "{\"schemaVersion\":1,\"owner\":\"audit_preview_owner\",\"spells\":[{\"id\":\"audit_preview\",\"name\":\"审计预览\",\"school\":\"Fire\",\"targeting\":\"point\",\"preview\":{\"range\":{\"shape\":\"disc\",\"color\":[10,20,30,255],\"thickness\":4,\"fillAlpha\":60,\"radius\":120,\"extraRing\":false},\"affected\":{\"shape\":\"none\"}},\"effectGraph\":[{\"op\":\"add_sun\",\"amount\":\"1\"}]}]}";
				MagicLoadReport pvRep = MagicContentLoader.LoadJson(previewJson, "audit-preview", "audit_preview_owner");
				SpellDefinition pvDef = MagicSpellCatalog.Get("audit_preview_owner:audit_preview");
				bool pvParsed = pvDef != null && pvDef.Preview != null && pvDef.Preview.Range != null && pvDef.Preview.Affected != null
					&& pvDef.Preview.Range.Shape == SpellPreviewShape.Disc && pvDef.Preview.Range.Color.HasValue && pvDef.Preview.Range.Color.Value.mRed == 10
					&& pvDef.Preview.Range.Thickness == 4 && pvDef.Preview.Range.FillAlpha == 60 && pvDef.Preview.Range.Radius == 120
					&& pvDef.Preview.Range.ExtraRing == false && pvDef.Preview.Affected.Shape == SpellPreviewShape.None
					&& !pvRep.Warnings.Any(w => w.Contains("unknown field 'preview'")) && pvRep.Errors.Count == 0;
				object pvBoard = MagicSelfTest.NewBoard(100);
				int pvExpected = (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(pvBoard, 120f));
				bool pvRadius = SpellPreviewPainter.DefaultDesignRadius(MagicSpellCatalog.Get("magic_edition:frost_nova")) == 130
					&& SpellPreviewPainter.ResolveRangeRadius(pvDef, pvBoard) == pvExpected;
				int rangeCb = 0, affectedCb = 0;
				pvDef.Preview.Range.Shape = SpellPreviewShape.Default; pvDef.Preview.Affected.Shape = SpellPreviewShape.Default;
				pvDef.Preview.RangeRenderer = delegate(SpellPreviewRenderContext c) { rangeCb++; return c.IsRange && c.Radius == pvExpected; };
				pvDef.Preview.AffectedRenderer = delegate(SpellPreviewRenderContext c) { affectedCb++; return !c.IsRange; };
				SpellPreviewRenderContext rCtx = new SpellPreviewRenderContext { Definition = pvDef, IsRange = true, CenterX = 100, CenterY = 100, Radius = pvExpected, Accent = new SexyColor(190, 160, 255, 195), Style = pvDef.Preview.Range };
				SpellPreviewRenderContext aCtx = new SpellPreviewRenderContext { Definition = pvDef, IsRange = false, CenterX = 100, CenterY = 100, Radius = 30, Accent = new SexyColor(190, 160, 255, 195), Style = pvDef.Preview.Affected };
				bool pvCustom = SpellPreviewPainter.TryDrawRange(rCtx) && SpellPreviewPainter.TryDrawAffected(aCtx) && rangeCb == 1 && affectedCb == 1;
				pvDef.Preview.Range.Visible = false; pvDef.Preview.Affected.Visible = false;
				bool pvHidden = SpellPreviewPainter.TryDrawRange(rCtx) && SpellPreviewPainter.TryDrawAffected(aCtx) && rangeCb == 1 && affectedCb == 1;
				MagicSpellCatalog.RemoveByOwner("audit_preview_owner");
				Check("G13 spell preview range/affected circles support JSON style + code custom renderers + hide", pvParsed && pvRadius && pvCustom && pvHidden);
			});
		}

		public static void BindingTests()
		{
			MagicSelfTest.Section("bindings", delegate
			{
				object b = MagicSelfTest.NewBoard(100); object plant = MagicSelfTest.AddPlant(b, 300, 1, 2, 220, 200, 9301); object zombie = MagicSelfTest.AddZombie(b, 500, 1, 400, 200, 9302); object proj = MagicSelfTest.AddProjectile(b, 1, 430, 210, 9303);
				SpellBoard sb = new SpellBoard(b); SpellTarget pt = sb.GetPlants()[0], zt = sb.GetZombies()[0], jt = sb.GetProjectiles()[0];
				SpellDefinition sun = MagicSpellCatalog.Get("magic_edition:sun_burst"), fire = MagicSpellCatalog.Get("magic_edition:fireball");
				SpellBindings.ClearBoard(b); SpellSystem.Tick(b, 100);
				// B01 周期触发（隔一段时间自动释放）
				SpellBindingHandle hi = SpellBindings.BindInterval(b, pt, sun, 50, new SpellBindingOptions { IntervalTicks = 50, InitialDelayTicks = 50, PersistId = "test.binding.interval" });
				SpellSystem.Tick(b, 149); SpellBindings.Tick(b); int s0 = ModSceneQuery.Sun(b);
				SpellSystem.Tick(b, 150); SpellBindings.Tick(b); int s1 = ModSceneQuery.Sun(b);
				SpellSystem.Tick(b, 200); SpellBindings.Tick(b); int s2 = ModSceneQuery.Sun(b);
				Check("B01 Interval binding autocasts on schedule", hi != null && s0 == 100 && s1 == 150 && s2 == 200 && hi.IsActive);
				// 主动法术不能注册被动触发；可以显式 BindActive（供点击/脚本调用 CastActive）
				SpellBindingHandle badActive = SpellBindings.BindInterval(b, pt, fire, 50);
				SpellBindingHandle hActive = SpellBindings.BindActive(b, pt, fire);
				Check("B02 active spell rejected by passive triggers but BindActive works", badActive == null && hActive != null);
				if (hActive != null) hActive.Dispose();
				if (hi != null) hi.Dispose();
				// B03 第三方条件注册 + 运行时谓词 + 命名条件轮询
				bool allow = false; bool registered = SpellBindingConditionRegistry.Register("test.allow_cast", ctx => allow);
				MagicSelfTest.SetSun(b, 100);
				SpellBindingOptions co = new SpellBindingOptions { Triggers = SpellBindingTriggers.ConditionPoll, ConditionIntervalTicks = 25, ConditionIds = new List<string> { "test.allow_cast" } };
				SpellBindingHandle hc = SpellBindings.BindWhen(b, pt, sun, ctx => ctx.Board.Sun < 160, 25, co);
				SpellSystem.Tick(b, 225); SpellBindings.Tick(b); int c0 = ModSceneQuery.Sun(b);
				allow = true; SpellSystem.Tick(b, 250); SpellBindings.Tick(b); int c1 = ModSceneQuery.Sun(b);
				allow = false; SpellSystem.Tick(b, 275); SpellBindings.Tick(b); int c2 = ModSceneQuery.Sun(b);
				bool stillRegistered = SpellBindingConditionRegistry.IsRegistered("test.allow_cast"); bool removed = SpellBindingConditionRegistry.Unregister("test.allow_cast");
				Check("B03 third-party named condition + runtime predicate gate ConditionPoll [reg=" + registered + " h=" + (hc != null) + " s=" + c0 + "/" + c1 + "/" + c2 + " registered=" + stillRegistered + "/" + removed + "]", registered && hc != null && c0 == 100 && c1 == 150 && c2 == 150 && stillRegistered && removed && !SpellBindingConditionRegistry.IsRegistered("test.allow_cast"));
				if (hc != null) hc.Dispose();
				// B04 亡语：绑定对象死亡触发一次并移除
				MagicSelfTest.SetSun(b, 100); SpellBindings.Tick(b);
				bool deathCtx = false;
				SpellBindingHandle hd = SpellBindings.BindOnDeath(b, zt, sun, new SpellBindingOptions { PersistId = "test.binding.death", CasterFactory = ctx => new NullCaster(), Conditions = new List<Func<SpellBindingContext, bool>> { ctx => { deathCtx = ctx.Trigger == SpellBindingTriggers.Death && ctx.EventSource.Kind == SpellEntityKind.Zombie || ctx.Bound.Kind == SpellEntityKind.Zombie; return true; } } });
				MagicSelfTest.Set(zombie, "mDead", true); SpellBindings.NotifyZombieDied(b, zombie); int sDeath = ModSceneQuery.Sun(b);
				Check("B04 deathrattle triggered on zombie_death, consumes binding", hd != null && deathCtx && sDeath == 150 && !hd.IsActive && SpellBindings.GetAll(b).All(i => i.PersistId != "test.binding.death"));
				// 复活假僵尸用于后续事件
				MagicSelfTest.Set(zombie, "mDead", false);
				// B05 子弹命中绑定
				MagicSelfTest.SetSun(b, 100);
				SpellBindingHandle hj = SpellBindings.BindOnEvent(b, jt, sun, SpellBindingTriggers.ProjectileHit, new SpellBindingOptions { RemoveOnTrigger = true, CasterFactory = ctx => new NullCaster(), PersistId = "test.binding.hit" });
				SpellBindings.Tick(b); SpellBindings.NotifyProjectileHit(b, proj, zombie); int sHit = ModSceneQuery.Sun(b);
				Check("B05 bullet/projectile hit binding fires on ProjectileHit", hj != null && sHit == 150 && !hj.IsActive);
				// B06 第三方自定义事件与 MaxCasts
				MagicSelfTest.SetSun(b, 100);
				SpellBindingHandle hce = SpellBindings.BindOnEvent(b, zt, sun, SpellBindingTriggers.CustomEvent, new SpellBindingOptions { CustomEventName = "test_roar", MaxCasts = 2, CasterFactory = ctx => new NullCaster() });
				SpellBindings.Tick(b); SpellBindings.NotifyCustomEvent(b, "test_roar", zt); int u1 = ModSceneQuery.Sun(b); SpellBindings.NotifyCustomEvent(b, "test_roar", zt); int u2 = ModSceneQuery.Sun(b); SpellBindings.NotifyCustomEvent(b, "test_roar", zt); int u3 = ModSceneQuery.Sun(b);
				Check("B06 custom event binding x2 capped by MaxCasts", hce != null && u1 == 150 && u2 == 200 && u3 == 200 && !hce.IsActive);
				if (hce != null) hce.Dispose();
				SpellBindings.ClearBoard(b);
				// B07 运行态存档：绑定随棋盘快照保存/恢复，NextTick/CastsDone 相对时间续跑
				object src = MagicSelfTest.NewBoard(1000); object sp = MagicSelfTest.AddPlant(src, 300, 1, 2, 220, 200, 9401);
				SpellSystem.Tick(src, 100);
				SpellBindingHandle hp = SpellBindings.BindInterval(src, new SpellBoard(src).GetPlants()[0], sun, 50, new SpellBindingOptions { IntervalTicks = 50, InitialDelayTicks = 50, PersistId = "test.binding.persist" });
				SpellSystem.Tick(src, 150); SpellBindings.Tick(src); int ps1 = ModSceneQuery.Sun(src);
				MagicGameplay.SetClockForTests(150); string json = MagicGameplay.BuildRuntimeSnapshot(src);
				object dst = MagicSelfTest.NewBoard(1000); MagicSelfTest.AddPlant(dst, 300, 1, 2, 220, 200, 9401); SpellSystem.Tick(dst, 150);
				string err; bool restored = MagicGameplay.RestoreRuntimeSnapshot(dst, json, out err);
				SpellBindingInfo[] info = SpellBindings.GetAll(dst);
				bool restoredBinding = restored && info.Length == 1 && info[0].CastsDone == 1 && info[0].PersistId == "test.binding.persist" && info[0].NextTick == 200;
				SpellSystem.Tick(dst, 200); SpellBindings.Tick(dst); int ps2 = ModSceneQuery.Sun(dst);
				SpellBindingInfo[] info2 = SpellBindings.GetAll(dst);
				Check("B07 binding snapshot/restore preserves state and resumes schedule", hp != null && ps1 == 1050 && restoredBinding && ps2 == 1050 && info2.Length == 1 && info2[0].CastsDone == 2);
				SpellBindings.ClearBoard(src); SpellBindings.ClearBoard(dst);
				// B08 CastActive 计入绑定 CastsDone、触发 BeforeCast/AfterCast、受 MaxCasts 限制并随快照持久化
				SpellBindings.ClearBoard(b);
				int effectCalls = 0, effectSeenPrevCasts = -1, afterCalls = 0, lastAfterOkCalls = 0; bool blockNext = false;
				List<int> beforeSeen = new List<int>(), afterSeen = new List<int>(), varCastsSeen = new List<int>();
				SpellDefinition actDef = new SpellDefinition
				{
					Id = "magic_edition:selftest_active_count", OwnerId = "magic_edition", Name = "主动计数自检",
					UsableBy = SpellUsageFlags.Plant, Activation = SpellActivationMode.Active, Targeting = SpellTargetingMode.Point,
					Cost = new NoneCost(), Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Target },
					Effect = new ActionEffect(ctx =>
					{
						effectCalls++;
						SpellBindingInfo[] cur = SpellBindings.GetAll(ctx.TheBoard).Where(x => x.Spell == ctx.Cast.Definition).ToArray();
						effectSeenPrevCasts = cur.Length > 0 ? cur[0].CastsDone : -1;
						object bc; varCastsSeen.Add(ctx.Cast.Variables.TryGetValue("bindingCasts", out bc) && bc is int ? (int)bc : -999);
					})
				};
				actDef = MagicSpellCatalog.Get(actDef.Id) ?? MagicSpellCatalog.Register(actDef);
				// 无匹配绑定时 CastActive 仍可直接释放，且没有副作用回调，也不注入 bindingCasts
				bool unboundOk = SpellBindings.CastActive(b, pt, actDef) && effectCalls == 1 && afterCalls == 0 && SpellBindings.GetAll(b).Length == 0 && varCastsSeen.Count == 1 && varCastsSeen[0] == -999;
				effectCalls = 0; varCastsSeen.Clear();
				Action<SpellBindingContext> onBefore = c => { beforeSeen.Add(c.CastsDone); if (blockNext) c.Cancel("test_block"); };
				Action<SpellBindingContext, bool> onAfter = (c, ok) => { afterCalls++; if (ok) { lastAfterOkCalls++; afterSeen.Add(c.CastsDone); } };
				SpellBindingHandle hAct = SpellBindings.BindActive(b, pt, actDef, new SpellBindingOptions
				{
					MaxCasts = 3, PersistId = "test.binding.active", BeforeCast = onBefore, AfterCast = onAfter
				});
				bool ac1 = SpellBindings.CastActive(b, pt, actDef);
				SpellBindingInfo[] ai1 = SpellBindings.GetAll(b);
				blockNext = true; bool acCancel = SpellBindings.CastActive(b, pt, actDef); blockNext = false;
				SpellBindingInfo[] aiCancel = SpellBindings.GetAll(b);
				bool ac2 = SpellBindings.CastActive(b, pt, actDef);
				SpellBindingInfo[] ai2 = SpellBindings.GetAll(b);
				int prevBeforeThird = effectSeenPrevCasts;
				List<SpellBindingSnapshot> snaps = SpellBindings.ExportSnapshots(b);
				SpellBindings.RegisterPersistFactory("test.binding.active", rc => new SpellBindingOptions { MaxCasts = 3, PersistId = "test.binding.active", BeforeCast = onBefore, AfterCast = onAfter });
				object dstA = MagicSelfTest.NewBoard(1000); MagicSelfTest.AddPlant(dstA, 300, 1, 2, 220, 200, 9301);
				int restoredA = SpellBindings.RestoreSnapshots(dstA, snaps);
				SpellTarget ptDst = new SpellBoard(dstA).GetPlants()[0];
				SpellBindingInfo[] aiDstBefore = SpellBindings.GetAll(dstA);
				bool ac3 = SpellBindings.CastActive(dstA, ptDst, actDef);
				bool removedAtMax = aiDstBefore.Length == 1 && aiDstBefore[0].CastsDone == 2 && SpellBindings.GetAll(dstA).Length == 0;
				bool b08 = unboundOk && hAct != null && ac1 && !acCancel && ac2 && ac3
					&& ai1.Length == 1 && ai1[0].CastsDone == 1
					&& aiCancel.Length == 1 && aiCancel[0].CastsDone == 1
					&& ai2.Length == 1 && ai2[0].CastsDone == 2
					&& beforeSeen.Count == 4 && beforeSeen[0] == 0 && beforeSeen[1] == 1 && beforeSeen[2] == 1 && beforeSeen[3] == 2
					&& afterSeen.Count == 3 && afterSeen[0] == 1 && afterSeen[1] == 2 && afterSeen[2] == 3 && afterCalls == 3 && lastAfterOkCalls == 3
					&& effectCalls == 3 && prevBeforeThird == 1 && effectSeenPrevCasts == 2
					&& varCastsSeen.Count == 3 && varCastsSeen[0] == 0 && varCastsSeen[1] == 1 && varCastsSeen[2] == 2
					&& restoredA == 1 && removedAtMax;
				Check("B08 CastActive updates CastsDone, BeforeCast/AfterCast, MaxCasts and snapshot persistence [before=" + string.Join(",", beforeSeen) + " after=" + string.Join(",", afterSeen) + " var=" + string.Join(",", varCastsSeen) + "]", b08);
				// B08b 可选开关 CountActiveCasts=false 时 CastActive 对该绑定不计数也不触发回调
				SpellBindings.ClearBoard(b);
				int ncBefore = 0, ncAfter = 0;
				SpellBindingHandle hNoCount = SpellBindings.BindActive(b, pt, actDef, new SpellBindingOptions { CountActiveCasts = false, BeforeCast = c => ncBefore++, AfterCast = (c, ok) => ncAfter++ });
				bool ncOk = SpellBindings.CastActive(b, pt, actDef);
				SpellBindingInfo[] ncInfo = SpellBindings.GetAll(b);
				Check("B08b CastActive CountActiveCasts=false skips counting and callbacks", ncOk && hNoCount != null && ncInfo.Length == 1 && ncInfo[0].CastsDone == 0 && ncBefore == 0 && ncAfter == 0);
				if (hNoCount != null) hNoCount.Dispose();
				if (hAct != null) hAct.Dispose();
				SpellBindings.ClearBoard(dstA); SpellBindings.ClearBoard(b);
				SpellBindings.UnregisterPersistFactory("test.binding.active");
				MagicSpellCatalog.Unregister(actDef.Id);
				// B09 绑定施法注入 cast.Variables["bindingCasts"] 供伤害公式读取，且 DurationFormula 可读取 cast.Variables
				object b9 = MagicSelfTest.NewBoard(1000);
				MagicSelfTest.AddPlant(b9, 300, 1, 2, 220, 200, 9601); MagicSelfTest.AddZombie(b9, 2000, 1, 400, 200, 9602);
				SpellTarget pt9 = new SpellBoard(b9).GetPlants()[0];
				SpellSystem.Tick(b9, 100); SpellBindings.ClearBoard(b9); SpellBindings.Tick(b9);
				SpellDefinition b9Def = new SpellDefinition
				{
					Id = "magic_edition:selftest_binding_casts_var", OwnerId = "magic_edition", Name = "绑定次数变量自检",
					UsableBy = SpellUsageFlags.Plant, Activation = SpellActivationMode.Passive, Targeting = SpellTargetingMode.Point,
					Cost = new NoneCost(),
					Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Duration, DurationTicks = 100, DurationFormula = "100 + bindingCasts * 20", TickIntervalTicks = 50, Binding = SpellBinding.Location },
					Effect = new GraphEffect(new EffectGraph(new EffectNode[] { new DamageNode { Amount = "10 + bindingCasts * 10", Target = "all_zombies" } }))
				};
				b9Def = MagicSpellCatalog.Get(b9Def.Id) ?? MagicSpellCatalog.Register(b9Def);
				SpellBindingHandle hB9 = SpellBindings.BindOnEvent(b9, pt9, b9Def, SpellBindingTriggers.CustomEvent, new SpellBindingOptions { CustomEventName = "b9_ev" });
				int zhp0 = new SpellBoard(b9).GetZombies()[0].Health;
				SpellBindings.Tick(b9); int nB9_1 = SpellBindings.NotifyCustomEvent(b9, "b9_ev", pt9);
				int zhp1 = new SpellBoard(b9).GetZombies()[0].Health;
				SpellCast[] live1 = SpellSystem.GetActiveCasts(b9).Where(c => c.Definition == b9Def).OrderByDescending(c => c.RuntimeId).ToArray();
				SpellBindings.Tick(b9); int nB9_2 = SpellBindings.NotifyCustomEvent(b9, "b9_ev", pt9);
				int zhp2 = new SpellBoard(b9).GetZombies()[0].Health;
				SpellCast[] live2 = SpellSystem.GetActiveCasts(b9).Where(c => c.Definition == b9Def).OrderByDescending(c => c.RuntimeId).ToArray();
				bool b09 = hB9 != null && nB9_1 == 1 && nB9_2 == 1
					&& zhp0 - zhp1 == 10 && zhp1 - zhp2 == 20
					&& live1.Length == 1 && live1[0].RemainingTicks == 100
					&& live2.Length == 2 && live2[0].RemainingTicks == 120;
				Check("B09 bindingCasts flows into damage formula and DurationFormula [dmg=" + (zhp0 - zhp1) + "/" + (zhp1 - zhp2) + " dur=" + (live1.Length > 0 ? live1[0].RemainingTicks : -1) + "/" + (live2.Length > 0 ? live2[0].RemainingTicks : -1) + "]", b09);
				if (hB9 != null) hB9.Dispose();
				SpellBindings.ClearBoard(b9); SpellSystem.ClearBoard(b9); MagicSpellCatalog.Unregister(b9Def.Id);
			});
		}

		public static void ProfileTests()
		{
			MagicSelfTest.Section("profile", delegate
			{
				string path = Path.Combine(Path.GetTempPath(), "magic_selftest_profile_main_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
				MagicProfile prof = MagicProfileStore.UsePathForTests(path);
				SpellDefinition fire = MagicSpellCatalog.Get("magic_edition:fireball"), meteor = MagicSpellCatalog.Get("magic_edition:meteor"), curse = MagicSpellCatalog.Get("magic_edition:curse"), lightning = MagicSpellCatalog.Get("magic_edition:lightning_chain");
				Check("P01 defaults: starters unlocked, no Insight currency, valid loadout", prof.IsUnlocked(fire) && prof.IsEquipped(fire) && !prof.IsUnlocked(meteor) && prof.BattleLoadout.Count == MagicProfileStore.MaxBattleSpells && typeof(MagicProfile).GetField("Insight") == null && typeof(MagicProfileStore).GetMethod("TryUnlock") == null);
				string reason;
				Check("P02 locked spell cannot enter loadout", !MagicProfileStore.TryToggleLoadout(meteor, out reason) && !prof.IsInLoadout(meteor) && !string.IsNullOrEmpty(reason));
				for (int i = 0; i < 59; i++) MagicProfileStore.RecordZombieKilled();
				bool locked59 = !prof.IsUnlocked(meteor);
				MagicProfileStore.RecordZombieKilled();
				Check("P03 kill_zombies custom unlock at 60 without currency deduction", locked59 && prof.IsUnlocked(meteor) && prof.ZombiesKilled == 60 && prof.PersistentResources.Count == 0 && prof.IsUnlocked(curse));
				Check("P04 loadout full rejects another unlocked spell with reason", prof.BattleLoadout.Count == 6 && !MagicProfileStore.TryToggleLoadout(curse, out reason) && !string.IsNullOrEmpty(reason) && !prof.IsInLoadout(curse));
				Check("P05 select mode toggles loadout (remove fire, add meteor)", MagicProfileStore.TryToggleLoadout(fire, out reason) && !prof.IsInLoadout(fire) && prof.BattleLoadout.Count == 5 && MagicProfileStore.TryToggleLoadout(meteor, out reason) && prof.IsInLoadout(meteor) && prof.BattleLoadout.Count == 6);
				Check("P06 clear_level spell locked with progress before win", !prof.IsUnlocked(lightning) && !string.IsNullOrEmpty(prof.UnlockProgress(lightning)));
				MagicProfileStore.RecordWin(2); bool lockedAt2 = !prof.IsUnlocked(lightning); MagicProfileStore.RecordWin(3);
				Check("P07 clear_level custom unlock at level 3; wins tracked", lockedAt2 && prof.IsUnlocked(lightning) && prof.HighestClearedLevel == 3 && prof.Wins == 2);
				int casts = prof.TotalCasts; MagicProfileStore.OnCastSucceeded(fire);
				Check("P08 cast progress increments without insight", prof.TotalCasts == casts + 1 && prof.TotalCasts == 1);
				prof.PersistentResources["magic_edition:mana"] = 42; MagicProfileStore.Save();
				MagicProfile re = MagicProfileStore.Reload(path);
				Check("P09 cross-restart persists loadout/stats/unlocks/persistent resources", re.IsUnlocked(meteor) && re.IsInLoadout(meteor) && !re.IsInLoadout(fire) && re.BattleLoadout.Count == 6 && re.ZombiesKilled == 60 && re.HighestClearedLevel == 3 && re.Wins == 2 && re.TotalCasts == 1 && re.PersistentResources["magic_edition:mana"] == 42);
				File.WriteAllText(path, "{not json"); MagicProfile safe = MagicProfileStore.Reload(path);
				Check("P10 corrupt profile falls back safely to defaults", safe != null && safe.IsUnlocked(fire) && safe.BattleLoadout.Count == MagicProfileStore.MaxBattleSpells && safe.ZombiesKilled == 0);
				File.WriteAllText(path, "{\"Version\":1,\"Insight\":999,\"Unlocked\":[\"missing:x\"],\"Deck\":[\"missing:x\"],\"BattleLoadout\":[\"missing:x\",\"magic_edition:fireball\",\"magic_edition:fireball\",\"magic_edition:meteor\"],\"PersistentResources\":null}");
				MagicProfile miss = MagicProfileStore.Reload(path);
				Check("P11 legacy/unknown loadout IDs and duplicates sanitized", miss.BattleLoadout.All(id => MagicSpellCatalog.Get(id) != null) && !miss.BattleLoadout.Contains("missing:x") && miss.BattleLoadout.Count(id => id == "magic_edition:fireball") == 1 && miss.PersistentResources != null && !miss.IsUnlocked(meteor));
				SpellUnlockCondition custom = MagicUnlockConditions.Custom("custom_demo", "测试自定义条件", c => c.TotalCasts >= 2 && c.ZombiesKilled >= 1, c => "施法 " + c.TotalCasts + "/2、击杀 " + c.ZombiesKilled + "/1");
				MagicUnlockContext c1 = new MagicUnlockContext { TotalCasts = 1, ZombiesKilled = 1 }, c2 = new MagicUnlockContext { TotalCasts = 2, ZombiesKilled = 1 };
				Check("P12 custom predicate unlock supported with progress text", !custom.IsMet(c1) && custom.IsMet(c2) && custom.ProgressText(c2).Contains("2/2") && MagicUnlockConditions.All("全部", custom, MagicUnlockConditions.KillZombies(1)).IsMet(c2));
				// P13 主动/被动：植物绑定可主动或被动，僵尸绑定恒被动；主动法术不能注册为自动施法。
				string autoPath = Path.Combine(Path.GetTempPath(), "magic_selftest_profile_auto_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
				MagicProfile autoProf = MagicProfileStore.UsePathForTests(autoPath);
				SpellDefinition fireD = MagicSpellCatalog.Get("magic_edition:fireball"), sunD = MagicSpellCatalog.Get("magic_edition:sun_burst"), portalD = MagicSpellCatalog.Get("magic_edition:portal_summon"), summonD = MagicSpellCatalog.Get("magic_edition:summon_circle");
				object ab = MagicSelfTest.NewBoard(100); object ap = MagicSelfTest.AddPlant(ab, 300, 0, 0, 180, 100, 9201); SpellTarget apt = new SpellBoard(ab).GetPlants()[0];
				bool fireActive = fireD.IsPlantBound && fireD.EffectiveActivation == SpellActivationMode.Active;
				IDisposable fireAuto = SpellAutoCastApi.Register(ab, apt, fireD, 100, new AutoCastOptions());
				IDisposable sunAuto = SpellAutoCastApi.Register(ab, apt, sunD, 100, new AutoCastOptions());
				bool activationOk = fireActive && fireAuto == null && sunAuto != null && sunD.IsUsableBy(SpellUsageFlags.Plant) && !sunD.IsUsableBy(SpellUsageFlags.Player) && sunD.EffectiveActivation == SpellActivationMode.Passive && portalD.EffectiveActivation == SpellActivationMode.Passive && summonD.IsZombieBound && summonD.EffectiveActivation == SpellActivationMode.Passive;
				if (sunAuto != null) sunAuto.Dispose(); SpellAutoCastApi.ClearBoard(ab);
				Check("P13 plant spells support active/passive; active cannot autocast; zombie-bound forced passive", activationOk);
				// P14 非玩家专属不读取/不保存解锁条件：只能游戏内遇到并使用后自动解锁，且可持久化。
				SpellDefinition zTest = new SpellDefinition { Id = "magic_edition:test_np_zombie", Name = "非玩家测试", UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Active, UnlockCondition = MagicUnlockConditions.KillZombies(99), UnlockHint = "禁止的解锁条件" };
				MagicSpellCatalog.Register(zTest);
				bool zNormalized = zTest.Activation == SpellActivationMode.Passive && zTest.EffectiveActivation == SpellActivationMode.Passive && zTest.UnlockCondition == null && zTest.UnlockHint.Contains("遇到") && !autoProf.IsUnlocked(zTest);
				string zReason; bool zCannotSelect = !MagicProfileStore.TryToggleLoadout(zTest, out zReason) && !string.IsNullOrEmpty(zReason);
				MagicProfileStore.OnCastSucceeded(zTest);
				bool zEncountered = autoProf.IsUnlocked(zTest) && autoProf.EncounteredSpells.Contains(zTest.Id) && autoProf.UnlockProgress(zTest).Contains("遇到");
				bool sunBefore = !autoProf.IsUnlocked(sunD); int castsBeforeSun = autoProf.TotalCasts; MagicProfileStore.OnCastSucceeded(sunD);
				bool sunEncountered = sunBefore && autoProf.IsUnlocked(sunD) && autoProf.EncounteredSpells.Contains(sunD.Id) && autoProf.TotalCasts == castsBeforeSun;
				MagicProfileStore.Save(); MagicProfile encReload = MagicProfileStore.Reload(autoPath);
				bool encPersist = encReload.IsUnlocked(zTest) && encReload.IsUnlocked(sunD) && !encReload.IsUnlocked(portalD);
				MagicSpellCatalog.Unregister(zTest.Id);
				Check("P14 non-player spells ignore configured unlocks; auto-unlock on use, persist, cannot select", zNormalized && zCannotSelect && zEncountered && sunEncountered && encPersist && sunD.UnlockCondition == null && portalD.UnlockCondition == null);
				// P15 按原版玩家档案分文件保存；旧全局档案只迁移给首个实际载入的档案，切换档案互不串用遭遇记录/进度。
				string profileDir = Path.Combine(Path.GetTempPath(), "magic_selftest_profiles_" + System.Diagnostics.Process.GetCurrentProcess().Id);
				try { if (Directory.Exists(profileDir)) Directory.Delete(profileDir, true); } catch { }
				Directory.CreateDirectory(profileDir);
				string legacyPath = Path.Combine(profileDir, "magic_edition_profile.json");
				SpellDefinition p15A = new SpellDefinition { Id = "magic_edition:p15_encounter_a", Name = "档案甲遭遇", UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive };
				SpellDefinition p15B = new SpellDefinition { Id = "magic_edition:p15_encounter_b", Name = "档案乙遭遇", UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive };
				MagicSpellCatalog.Register(p15A); MagicSpellCatalog.Register(p15B);
				bool p15Seed = false, p15PreNoTouch = false, p15Migrated = false, p15Profile2Fresh = false, p15Profile2HasB = false, p15SwitchBack = false, p15Persist2 = false, p15Delete = false, p15DeleteLoaded = false, p15DeletedReloadFresh = false;
				try
				{
					MagicProfileStore.UsePathForTests(legacyPath);
					MagicProfile seed = MagicProfileStore.Current;
					seed.Wins = 7; seed.ZombiesKilled = 13; seed.HighestClearedLevel = 9; seed.TotalCasts = 4;
					seed.EncounteredSpells.Add(p15A.Id);
					MagicProfileStore.Save();
					p15Seed = File.Exists(legacyPath);
					MagicProfileStore.UseProfileDirectoryForTests(profileDir, "default");
					MagicProfile pre = MagicProfileStore.Reload();
					p15PreNoTouch = ReferenceEquals(pre, MagicProfileStore.Current) && pre != null && pre.Wins == 0 && !pre.EncounteredSpells.Contains(p15A.Id)
						&& !File.Exists(Path.Combine(profileDir, "magic_edition_profile_default.json")) && File.Exists(legacyPath);
					MagicProfileStore.SwitchPlayerForTests("101");
					MagicProfile p101 = MagicProfileStore.Current;
					string path101 = MagicProfileStore.PathInUse;
					p15Migrated = p101.Wins == 7 && p101.ZombiesKilled == 13 && p101.EncounteredSpells.Contains(p15A.Id)
						&& string.Equals(Path.GetFileName(path101), "magic_edition_profile_101.json", StringComparison.OrdinalIgnoreCase)
						&& File.Exists(legacyPath + ".migrated") && !File.Exists(legacyPath);
					MagicProfileStore.RecordZombieKilled(); // 14，未到 5 的自动保存点；切档前应写回 101
					MagicProfileStore.SwitchPlayerForTests("202");
					MagicProfile p202 = MagicProfileStore.Current;
					string path202 = MagicProfileStore.PathInUse;
					p15Profile2Fresh = p202 != null && p202.Wins == 0 && p202.ZombiesKilled == 0 && !p202.EncounteredSpells.Contains(p15A.Id)
						&& !string.Equals(path101, path202, StringComparison.OrdinalIgnoreCase)
						&& string.Equals(Path.GetFileName(path202), "magic_edition_profile_202.json", StringComparison.OrdinalIgnoreCase);
					MagicProfileStore.OnCastSucceeded(p15B);
					p15Profile2HasB = p202.EncounteredSpells.Contains(p15B.Id) && !p202.EncounteredSpells.Contains(p15A.Id);
					MagicProfileStore.SwitchPlayerForTests("101");
					MagicProfile p101b = MagicProfileStore.Current;
					p15SwitchBack = p101b.ZombiesKilled == 14 && p101b.Wins == 7 && p101b.EncounteredSpells.Contains(p15A.Id) && !p101b.EncounteredSpells.Contains(p15B.Id);
					MagicProfileStore.SwitchPlayerForTests("202");
					MagicProfile p202b = MagicProfileStore.Current;
					p15Persist2 = p202b.Wins == 0 && p202b.EncounteredSpells.Contains(p15B.Id) && !p202b.EncounteredSpells.Contains(p15A.Id);
					p15Delete = MagicProfileStore.DeleteProfileForPlayerId("101") && !File.Exists(path101) && File.Exists(path202);
					p15DeleteLoaded = MagicProfileStore.DeleteProfileForPlayerId("202") && !File.Exists(path202);
					MagicProfile p202c = MagicProfileStore.Current;
					p15DeletedReloadFresh = p202c != null && p202c.Wins == 0 && p202c.ZombiesKilled == 0 && p202c.EncounteredSpells.Count == 0;
				}
				finally
				{
					try { MagicSpellCatalog.Unregister(p15A.Id); } catch { }
					try { MagicSpellCatalog.Unregister(p15B.Id); } catch { }
					try { Directory.Delete(profileDir, true); } catch { }
				}
				Check("P15 profile files per vanilla profile: legacy migrates once, switching flushes/loads separate EncounteredSpells and stats, deleted profile files cleaned", p15Seed && p15PreNoTouch && p15Migrated && p15Profile2Fresh && p15Profile2HasB && p15SwitchBack && p15Persist2 && p15Delete && p15DeleteLoaded && p15DeletedReloadFresh);
				MagicProfileStore.UsePathForTests(Path.Combine(Path.GetTempPath(), "magic_selftest_profile_snap_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json"));
			});
		}

		private static void UiClick(float x, float y) { ModUIApi.HandlePointerMove(x, y); ModUIApi.HandlePointerDown(x, y); ModUIApi.HandlePointerUp(x, y); }
		private static object UiField(string name) { return typeof(MagicUI).GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null); }
		private static void UiDrag(float x1, float y1, float x2, float y2, int steps = 6)
		{
			ModUIApi.HandlePointerMove(x1, y1); ModUIApi.HandlePointerDown(x1, y1);
			for (int i = 1; i <= steps; i++) ModUIApi.HandlePointerMove(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps);
			ModUIApi.HandlePointerUp(x2, y2);
		}
		private static ModPanel AlbumPanel() { return ModUIApi.GetPanels().FirstOrDefault(p => p != null && p.Id == "magic_album"); }
		private static bool ModUIRectContains(ModUIRect r, float x, float y) { return x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom; }
		private static string DrawSmoke()
		{
			try
			{
				foreach (string name in new[] { "sBookWidget", "sChooserButton", "sReleaseButton", "sFx", "sToast" })
				{
					object w = UiField(name); if (w == null) continue;
					Action<ModCustomWidget, ModDrawContext> draw = MagicSelfTest.Get(w, "OnDraw") as Action<ModCustomWidget, ModDrawContext>;
					if (draw != null) draw((ModCustomWidget)w, null);
				}
				return string.Empty;
			}
			catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message + " | "; }
		}

		public static void UITests()
		{
			MagicSelfTest.Section("ui", delegate
			{
				MagicProfileStore.UsePathForTests(Path.Combine(Path.GetTempPath(), "magic_selftest_profile_ui_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json"));
				bool initialized = false; var dummies = new List<string>(); string drawErr = string.Empty;
				try
				{
					MagicUI.SetTestContext(null, false, default(ModUIRect));
					MagicUI.Initialize(); initialized = true;
					ModPanel[] panels = ModUIApi.GetPanels();
					Check("U01 old HUD spellbar removed; right-bottom release and seed-chooser entries exist", panels.All(p => p == null || p.Id != "magic_spellbar") && panels.All(p => p == null || p.Id != "magic_album") && UiField("sReleaseButton") != null && UiField("sChooserButton") != null && UiField("sFx") != null);
					MagicUI.OpenDefaultBook();
					ModPanel book = AlbumPanel();
					Check("U02 outside game opens Browse mode in 780x520 almanac panel", MagicUI.IsBookOpen && MagicUI.CurrentMode == MagicBookMode.Browse && book != null && book.Rect.Width == 780 && book.Rect.Height == 520);
					if (book == null) return;
					book.Move(10, 10); int ox = book.Rect.X, oy = book.Rect.Y;
					UiClick(ox + MagicUI.SchoolX + 0 * (MagicUI.SchoolBtnW + MagicUI.SchoolGap) + MagicUI.SchoolBtnW / 2f, oy + MagicUI.SchoolY + MagicUI.SchoolH / 2f);
					Check("U03 faction slot click (Fire) filters spells and selects first detail", (string)UiField("sSelectedSchoolId") == "fire" && (string)UiField("sSelectedSpellId") == "magic_edition:fireball");
					drawErr += DrawSmoke();
					// U03b 浏览页只渲染「至少遇到过一个该派系法术」的派系；其它模式仅过滤空派系/隐藏载体。
					MethodInfo getVisSchools = typeof(MagicUI).GetMethod("GetVisibleSchools", BindingFlags.Static | BindingFlags.NonPublic);
					string probeId = "magic_edition:u03b_earth_probe";
					Func<string[]> visIds = delegate() { return ((SpellSchool[])getVisSchools.Invoke(null, null)).Select(s => s.Id).ToArray(); };
					bool earthHiddenBefore = !visIds().Contains("earth");
					SpellDefinition earthProbe = new SpellDefinition { Id = probeId, Name = "土系探测法术", SchoolId = "earth", School = SpellSchoolKind.Arcane, UnlockCondition = MagicUnlockConditions.KillZombies(100000) };
					MagicSpellCatalog.Register(earthProbe); dummies.Add(probeId);
					bool lockedEarthStillHidden = !visIds().Contains("earth");
					MagicUI.OpenBook(MagicBookMode.Select);
					bool otherModeShowsEarth = visIds().Contains("earth");
					MagicUI.OpenBook(MagicBookMode.Browse);
					bool browseHidesEarthAgain = !visIds().Contains("earth");
					MagicProfileStore.Current.EncounteredSpells.Add(probeId);
					bool encounteredEarthVisible = visIds().Contains("earth");
					drawErr += DrawSmoke();
					MagicProfileStore.Current.EncounteredSpells.Remove(probeId);
					MagicUI.OpenBook(MagicBookMode.Browse);
					Check("U03b Browse hides schools with no encountered spell; other modes show non-empty schools; encounter reveals school", earthHiddenBefore && lockedEarthStillHidden && otherModeShowsEarth && browseHidesEarthAgain && encounteredEarthVisible && !visIds().Contains("earth"));
					float meteorX = ox + MagicUI.SplitGridX + 1 * (MagicUI.SplitBtnW + MagicUI.SplitGapX) + MagicUI.SplitBtnW / 2f, meteorY = oy + MagicUI.SplitTop + MagicUI.SplitBtnH / 2f;
					UiClick(meteorX, meteorY);
					Check("U04 locked spell occupies slot; selecting it neither unlocks nor adds", (string)UiField("sSelectedSpellId") == "magic_edition:meteor" && !MagicProfileStore.Current.IsUnlocked(MagicSpellCatalog.Get("magic_edition:meteor")));
					drawErr += DrawSmoke();
					MagicUI.OpenBook(MagicBookMode.Select); book = AlbumPanel(); book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y; UiClick(meteorX, meteorY);
					bool lockedRejected = !MagicProfileStore.Current.IsInLoadout(MagicSpellCatalog.Get("magic_edition:meteor")) && MagicProfileStore.Current.BattleLoadout.Count == 6;
					MagicUI.CloseBook();
					for (int i = 0; i < 60; i++) MagicProfileStore.RecordZombieKilled();
					MagicUI.OpenBook(MagicBookMode.Select); book = AlbumPanel(); book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y; UiClick(meteorX, meteorY);
					bool capRejected = !MagicProfileStore.Current.IsInLoadout(MagicSpellCatalog.Get("magic_edition:meteor")) && MagicProfileStore.Current.BattleLoadout.Count == 6;
					UiClick(ox + MagicUI.SplitGridX + MagicUI.SplitBtnW / 2f, oy + MagicUI.SplitTop + MagicUI.SplitBtnH / 2f);
					bool removedFire = !MagicProfileStore.Current.IsInLoadout(MagicSpellCatalog.Get("magic_edition:fireball")) && MagicProfileStore.Current.BattleLoadout.Count == 5;
					UiClick(meteorX, meteorY);
					bool addedMeteor = MagicProfileStore.Current.IsInLoadout(MagicSpellCatalog.Get("magic_edition:meteor")) && MagicProfileStore.Current.BattleLoadout.Count == 6;
					Check("U05 Select mode: custom kill unlock, cap 6, toggle loadout", MagicUI.CurrentMode == MagicBookMode.Select && lockedRejected && capRejected && removedFire && addedMeteor && typeof(MagicProfile).GetField("Insight") == null);
					// 左下角「专属」弹出列表：五个归属复选（植物/僵尸/玩家/特殊/非专有），可多选 OR；列表为锚定右键菜单式，不占全屏面板。
					MethodInfo getItems = typeof(MagicUI).GetMethod("GetSchoolItems", BindingFlags.Static | BindingFlags.NonPublic);
					ModUIRect filterBtn = MagicUI.GetFilterButtonRect(ox, oy);
					UiClick(filterBtn.X + filterBtn.Width / 2f, filterBtn.Y + filterBtn.Height / 2f);
					ModPopupMenuHandle filterPopup = ModUIApi.GetActivePopupMenu();
					bool filterPopupOpened = filterPopup != null && ModUIApi.IsPopupMenuOpen && filterPopup.IsOpen && !ModUIRectContains(filterPopup.Rect, filterBtn.X + 1, filterBtn.Y + 1) && filterPopup.Rect.Width < 400;
					ModUIRect fi0 = filterPopup != null ? filterPopup.GetItemRect(0) : default(ModUIRect);
					if (filterPopup != null) UiClick(fi0.X + fi0.Width / 2f, fi0.Y + fi0.Height / 2f);
					int maskPlant = (int)UiField("sFilterMask");
					SpellDefinition[] firePlant = (SpellDefinition[])getItems.Invoke(null, new object[] { "fire" });
					SpellDefinition[] naturePlant = (SpellDefinition[])getItems.Invoke(null, new object[] { "nature" });
					ModUIRect fi4 = filterPopup != null ? filterPopup.GetItemRect(4) : default(ModUIRect);
					if (filterPopup != null) UiClick(fi4.X + fi4.Width / 2f, fi4.Y + fi4.Height / 2f);
					int maskPlantNon = (int)UiField("sFilterMask");
					bool filterPopupStayed = filterPopup != null && ModUIApi.IsPopupMenuOpen && ReferenceEquals(ModUIApi.GetActivePopupMenu(), filterPopup);
					SpellDefinition[] firePlantNon = (SpellDefinition[])getItems.Invoke(null, new object[] { "fire" });
					SpellDefinition[] naturePlantNon = (SpellDefinition[])getItems.Invoke(null, new object[] { "nature" });
					if (filterPopup != null) { fi0 = filterPopup.GetItemRect(0); UiClick(fi0.X + fi0.Width / 2f, fi0.Y + fi0.Height / 2f); }
					int maskNonOnly = (int)UiField("sFilterMask");
					SpellDefinition[] fireNonOnly = (SpellDefinition[])getItems.Invoke(null, new object[] { "fire" });
					SpellDefinition[] natureNonOnly = (SpellDefinition[])getItems.Invoke(null, new object[] { "nature" });
					if (filterPopup != null) UiClick(8, 8); bool outsideClosed = !ModUIApi.IsPopupMenuOpen;
					typeof(MagicUI).GetField("sFilterMask", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, 0);
					SpellDefinition blood = MagicSpellCatalog.Get("magic_edition:blood_sacrifice"), curse = MagicSpellCatalog.Get("magic_edition:curse"), raise = MagicSpellCatalog.Get("magic_edition:raise_portal");
					bool bloodPlayerNotZombie = blood.IsUsableBy(SpellUsageFlags.Player) && !blood.IsUsableBy(SpellUsageFlags.Zombie) && blood.Exclusivity == SpellExclusivity.PlayerExclusive && curse.Exclusivity == SpellExclusivity.PlayerExclusive && raise.Exclusivity == SpellExclusivity.PlayerExclusive;
					bool kernelCategories = new SpellDefinition { UsableBy = SpellUsageFlags.Plant }.Exclusivity == SpellExclusivity.PlantExclusive && new SpellDefinition { UsableBy = SpellUsageFlags.Zombie }.Exclusivity == SpellExclusivity.ZombieExclusive && new SpellDefinition { UsableBy = SpellUsageFlags.Player }.Exclusivity == SpellExclusivity.PlayerExclusive && new SpellDefinition { UsableBy = SpellUsageFlags.Special }.Exclusivity == SpellExclusivity.SpecialExclusive && new SpellDefinition { UsableBy = SpellUsageFlags.Plant | SpellUsageFlags.Player }.Exclusivity == SpellExclusivity.NonExclusive && new SpellDefinition { UsableBy = SpellUsageFlags.Zombie | SpellUsageFlags.Plant }.Exclusivity == SpellExclusivity.NonExclusive;
					bool hiddenHelpersClassified = MagicSpellCatalog.Get("magic_edition:sun_burst").Exclusivity == SpellExclusivity.PlantExclusive && MagicSpellCatalog.Get("magic_edition:portal_summon").Exclusivity == SpellExclusivity.SpecialExclusive;
					// 构造一个非玩家可用的僵尸专属法术：内核识别为 ZombieExclusive，但选卡/释放均拒绝玩家选用。
					SpellDefinition zDummy = new SpellDefinition { Id = "magic_edition:uizombieonly", Name = "僵尸测试", SchoolId = "fire", School = SpellSchoolKind.Fire, UsableBy = SpellUsageFlags.Zombie, UnlockCondition = MagicUnlockConditions.Always() };
					MagicSpellCatalog.Register(zDummy); dummies.Add(zDummy.Id);
					string zReason; bool zRejected = !MagicProfileStore.TryToggleLoadout(zDummy, out zReason) && !string.IsNullOrEmpty(zReason) && !MagicSpellCatalog.Get("magic_edition:fireball").UsableBy.ToString().Contains("Zombie");
					SpellBoard probeBoard = new SpellBoard(MagicSelfTest.NewBoard(100));
					string zBlock = MagicSpellInput.BlockReason(zDummy, probeBoard, default(SpellAimPoint), new NullCaster(), false);
					MagicSpellCatalog.Unregister(zDummy.Id); dummies.Remove(zDummy.Id);
					Check("U15 专属 popup filters (OR checkboxes, stays open, outside closes) + kernel categories + non-player spells unselectable [popup=" + filterPopupOpened + "/" + filterPopupStayed + "/" + outsideClosed + " masks=" + maskPlant + "/" + maskPlantNon + "/" + maskNonOnly + " lens=" + firePlant.Length + "/" + naturePlant.Length + "/" + firePlantNon.Length + "/" + naturePlantNon.Length + "/" + fireNonOnly.Length + "/" + natureNonOnly.Length + " rect=" + (filterPopup != null ? filterPopup.Rect.X + "," + filterPopup.Rect.Y + "," + filterPopup.Rect.Width + "," + filterPopup.Rect.Height : "null") + " fi0=" + fi0.X + "," + fi0.Y + "," + fi0.Width + "," + fi0.Height + " checked=" + (filterPopup != null && filterPopup.IsItemChecked(0)) + " kernel=" + (bloodPlayerNotZombie && kernelCategories && hiddenHelpersClassified && zRejected && zBlock.Contains("仅供")) + "]", filterPopupOpened && filterPopupStayed && outsideClosed && maskPlant == 1 && firePlant.Length == 0 && naturePlant.Length == 0 && maskPlantNon == (1 | 16) && firePlantNon.Length == 2 && naturePlantNon.Length == 2 && maskNonOnly == 16 && fireNonOnly.Length == 2 && natureNonOnly.Length == 2 && bloodPlayerNotZombie && kernelCategories && hiddenHelpersClassified && zDummy.Exclusivity == SpellExclusivity.ZombieExclusive && zRejected && zBlock.Contains("仅供") && MagicSpellCatalog.Get("magic_edition:fireball").Exclusivity == SpellExclusivity.NonExclusive && MagicSpellCatalog.Get("magic_edition:fireball").IsUsableBy(SpellUsageFlags.Player));
				MagicUI.CloseBook();
				bool? prevSceneU = ModUIApi.TestLevelSceneOverride;
				ModUIApi.TestLevelSceneOverride = true; // 无头自检无真实 App：按关卡场景测试全局按钮绘制与命中
				try
				{
				object b = MagicSelfTest.NewBoard(200); MagicSelfTest.AddPlant(b, 300, 1, 2, 220, 200, 9101);
				MagicUI.SetTestContext(b, true, new ModUIRect(200, 120, 112, 40)); MagicUI.UpdateGameChrome();
					object chooserW = UiField("sChooserButton");
					ModUIRect chooseRect = (ModUIRect)MagicSelfTest.Get(chooserW, "Rect");
					bool chooserShown = (bool)MagicSelfTest.Get(chooserW, "Visible") && chooseRect.X == 200 && chooseRect.Y == 120 && chooseRect.Width == 112 && chooseRect.Height == 40;
					UiClick(256, 140);
					Check("U06 seed-chooser entry button opens Select mode", chooserShown && MagicUI.IsBookOpen && MagicUI.CurrentMode == MagicBookMode.Select);
					MagicUI.CloseBook();
					MagicUI.SetTestContext(b, false, default(ModUIRect));
					// 用真实游戏棋盘纵向偏移核对钱袋锚点（测试棋盘默认 mY=40 仅用于坐标换算约定）。
					MagicSelfTest.Set(b, "mY", 0);
					object appU07 = MagicSelfTest.Get(b, "mApp");
					object sceneU07 = MagicSelfTest.Get(appU07, "mGameScene");
					MagicSelfTest.Set(appU07, "mGameScene", Enum.ToObject(sceneU07.GetType(), 3)); // SCENE_PLAYING
					MagicUI.UpdateGameChrome();
					object relW = UiField("sReleaseButton");
					ModUIRect coinRect = MagicUI.GetCoinBankRect();
					ModUIRect hiddenRect = (ModUIRect)MagicSelfTest.Get(relW, "Rect");
					int worldZ; bool releaseWorldLayer = ModWorldRenderOrderApi.TryGetZOrder(MagicUI.ReleaseButtonWorldDrawId, out worldZ) && worldZ == ModWorldRenderLayer.BeforePlants;
					bool hiddenAnchor = !MagicUI.IsCoinBankVisible()
						&& hiddenRect.X == coinRect.X && hiddenRect.Y == coinRect.Y + (coinRect.Height - hiddenRect.Height) / 2
						&& hiddenRect.X == MagicUI.ComputeReleaseButtonRect().X && hiddenRect.Y == MagicUI.ComputeReleaseButtonRect().Y;
					MagicSelfTest.Set(b, "mCoinBankFadeCount", 1000);
					MagicUI.UpdateGameChrome();
					ModUIRect relRect = (ModUIRect)MagicSelfTest.Get(relW, "Rect");
					ModUIRect expectedRel = MagicUI.ComputeReleaseButtonRect();
					bool shownRight = MagicUI.IsCoinBankVisible()
						&& relRect.X == expectedRel.X && relRect.Y == expectedRel.Y
						&& relRect.X == coinRect.Right + 5
						&& relRect.Y == coinRect.Y + (coinRect.Height - relRect.Height) / 2
						&& relRect.Right <= MagicUI.SafeScreenWidth && relRect.Bottom <= MagicUI.SafeScreenHeight;
					bool releaseShown = (bool)MagicSelfTest.Get(relW, "Visible") && hiddenAnchor && shownRight
						&& relRect.Width >= 56 && relRect.Width <= 88 && relRect.Height >= 29 && relRect.Height <= 34;
					UiClick(relRect.X + relRect.Width / 2f, relRect.Y + relRect.Height / 2f);
					bool releaseOpened = MagicUI.IsBookOpen && MagicUI.CurrentMode == MagicBookMode.Release;
					book = AlbumPanel();
					MagicSelfTest.Set(b, "mCoinBankFadeCount", 0);
					MagicSelfTest.Set(b, "mY", 40);
					Check("U07 release button anchored to coin bank (moves right when money shown, world layer BeforePlants) opens Release mode, full-width grid uses loadout, game paused", releaseShown && releaseWorldLayer && releaseOpened && book != null && book.PauseGame && book.Rect.Width == 780);
					if (book == null) return;
					drawErr += DrawSmoke();
					book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y;
					// 释放界面取消学院分类：同一页列出全部已带入法术；按默认排序（解锁在前→专属→字母）定位阳光雨。
					MethodInfo getRelease = typeof(MagicUI).GetMethod("GetReleaseItems", BindingFlags.Static | BindingFlags.NonPublic);
					SpellDefinition[] relItems = (SpellDefinition[])getRelease.Invoke(null, null);
					int sunIdx = Array.FindIndex(relItems, d => d != null && d.Id == "magic_edition:sun_rain");
					float rxTile = ox + MagicUI.ReleaseGridX + (sunIdx % MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnW + MagicUI.ReleaseGapX) + MagicUI.ReleaseBtnW / 2f;
					float ryTile = oy + MagicUI.ReleaseTop + (sunIdx / MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnH + MagicUI.ReleaseGapY) + MagicUI.ReleaseBtnH / 2f;
					int coinsBefore = ModCoinApi.Count(b);
					UiClick(rxTile, ryTile);
					SpellCast[] casts = SpellSystem.GetActiveCasts(b);
					bool onlyLoadout = relItems.All(d => d != null && MagicProfileStore.Current.IsInLoadout(d)) && relItems.Length == MagicProfileStore.Current.BattleLoadout.Count;
					Check("U08 Release unified page: all loadout spells, global spell casts and closes book back to game", sunIdx >= 0 && onlyLoadout && !MagicUI.IsBookOpen && ModCoinApi.Count(b) >= coinsBefore + 2 && casts.Any(c => c.Definition != null && c.Definition.Id == "magic_edition:sun_rain"));
					// 先验证代价不足不能进入选点：阳光不足时点击陨石术，法术书保持打开且不出现选择叠层。
					MagicSelfTest.SetSun(b, 10); MagicUI.OpenDefaultBook(); book = AlbumPanel(); book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y;
					SpellDefinition[] poorItems = (SpellDefinition[])getRelease.Invoke(null, null); int poorMeteor = Array.FindIndex(poorItems, d => d != null && d.Id == "magic_edition:meteor");
					UiClick(ox + MagicUI.ReleaseGridX + (poorMeteor % MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnW + MagicUI.ReleaseGapX) + MagicUI.ReleaseBtnW / 2f, oy + MagicUI.ReleaseTop + (poorMeteor / MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnH + MagicUI.ReleaseGapY) + MagicUI.ReleaseBtnH / 2f);
					bool costBlockedBeforeTargeting = MagicUI.IsBookOpen && !(bool)UiField("sTargeting") && MagicSelfTest.Get(UiField("sTargetOverlay"), "Visible") != null && !(bool)MagicSelfTest.Get(UiField("sTargetOverlay"), "Visible");
					Check("U08b insufficient sun never enters target selection and keeps release book open", poorMeteor >= 0 && costBlockedBeforeTargeting);
					MagicSelfTest.SetSun(b, 1000); MagicUI.CloseBook();
					// 非全局法术：重新打开释放页，点击陨石术（anywhere）后关闭图鉴进入手动选点；触摸取消按钮关闭。
					MagicUI.OpenDefaultBook(); book = AlbumPanel(); book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y;
					relItems = (SpellDefinition[])getRelease.Invoke(null, null);
					int meteorIdx = Array.FindIndex(relItems, d => d != null && d.Id == "magic_edition:meteor");
					float mxTile = ox + MagicUI.ReleaseGridX + (meteorIdx % MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnW + MagicUI.ReleaseGapX) + MagicUI.ReleaseBtnW / 2f;
					float myTile = oy + MagicUI.ReleaseTop + (meteorIdx / MagicUI.ReleaseCols) * (MagicUI.ReleaseBtnH + MagicUI.ReleaseGapY) + MagicUI.ReleaseBtnH / 2f;
					UiClick(mxTile, myTile);
					object targetOverlay = UiField("sTargetOverlay");
					bool targetingEntered = (bool)UiField("sTargeting") && (string)UiField("sTargetSpellId") == "magic_edition:meteor" && !MagicUI.IsBookOpen && targetOverlay != null && (bool)MagicSelfTest.Get(targetOverlay, "Visible");
					// Android/触摸路径：点击叠层右上角「取消选择」按钮（不依赖右键/键盘）应取消并隐藏叠层。
					int cancelScreenW = MagicUI.SafeScreenWidth;
					MethodInfo targetClick = typeof(MagicUI).GetMethod("OnTargetClick", BindingFlags.Static | BindingFlags.NonPublic);
					if (targetClick != null) targetClick.Invoke(null, new object[] { cancelScreenW - 132 + 58, 40 });
					bool targetingCancelled = !(bool)UiField("sTargeting") && !(bool)MagicSelfTest.Get(targetOverlay, "Visible");
					Check("U14 Release non-None spell enters manual targeting; on-screen cancel button closes overlay", targetingEntered && targetingCancelled);
					MagicUI.OpenDefaultBook(); book = AlbumPanel(); book.Move(10, 10); ox = book.Rect.X; oy = book.Rect.Y;
					float browseTabX = ox + MagicUI.BookW - 36 - 6 - 62 - 5 - 62 + 31, tabY = oy + 8 + 11;
					UiClick(browseTabX, tabY);
					Check("U09 in-game header tab switches Release -> Browse (paused)", MagicUI.CurrentMode == MagicBookMode.Browse && book != null && book.PauseGame);
					for (int i = 0; i < 10; i++)
					{
						SpellDefinition d = new SpellDefinition { Id = "magic_edition:uipage" + i, Name = "分页测试法术" + i, SchoolId = "fire", School = SpellSchoolKind.Fire, UnlockCondition = MagicUnlockConditions.Always() };
						MagicSpellCatalog.Register(d); dummies.Add(d.Id);
					}
					SpellSchool[] u10Schools = (SpellSchool[])typeof(MagicUI).GetMethod("GetVisibleSchools", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
					int fireIdx = Array.FindIndex(u10Schools, s => s.Id == "fire");
					UiClick(ox + MagicUI.SchoolX + fireIdx * (MagicUI.SchoolBtnW + MagicUI.SchoolGap) + MagicUI.SchoolBtnW / 2f, oy + MagicUI.SchoolY + MagicUI.SchoolH / 2f);
					int fireCount = MagicSpellCatalog.All().Count(d => !d.HiddenFromBook && d.SchoolId == "fire");
					// 法术列表：连续纵向滚动（无翻页）。拖动右侧原版风格白色滚动条到底，滚动量应等于内容高度-视口高度。
					int expectedMaxSpell = 4 * MagicUI.SplitBtnH + 3 * MagicUI.SplitGapY - MagicUI.GridViewportH;
					UiDrag(ox + 438, oy + MagicUI.ContentTop + 30, ox + 438, oy + MagicUI.ContentTop + MagicUI.GridViewportH - 10);
					int scrollSpell = (int)UiField("sSpellScroll");
					long spellBarUntil = (long)UiField("sSpellBarUntil");
					// 滚轮向上回滚一部分，再滚到底，验证连续偏移而非分页跳变。
					ModUIApi.HandlePointerMove(ox + 150, oy + 220);
					Type uiFramework = typeof(ModUIApi).Assembly.GetType("Lawn.Modding.ModUIFramework");
					MethodInfo wheel = uiFramework != null ? uiFramework.GetMethod("HandleWheel", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
					if (wheel != null) wheel.Invoke(null, new object[] { 120 });
					int scrollBack = (int)UiField("sSpellScroll");
					if (wheel != null) wheel.Invoke(null, new object[] { -240 });
					int scrollEnd = (int)UiField("sSpellScroll");
					// 详情文本滚动：自然派系毒雾术介绍较长，右侧滚轮应产生非零滚动偏移。
					int natureIdx = Array.FindIndex(u10Schools, s => s.Id == "nature");
					UiClick(ox + MagicUI.SchoolX + natureIdx * (MagicUI.SchoolBtnW + MagicUI.SchoolGap) + MagicUI.SchoolBtnW / 2f, oy + MagicUI.SchoolY + MagicUI.SchoolH / 2f);
					ModUIApi.HandlePointerMove(ox + 600, oy + 300);
					if (wheel != null) wheel.Invoke(null, new object[] { -120 });
					int detailScroll = (int)UiField("sDetailScroll");
					long detailBarUntil = (long)UiField("sDetailBarUntil");
					drawErr += DrawSmoke();
					// 拖动右侧正文区域本身（不是滚动条）也能向下滚动。
					int detailBeforeDrag = (int)UiField("sDetailScroll");
					UiDrag(ox + 600, oy + 360, ox + 600, oy + 290, 7);
					int detailAfterDrag = (int)UiField("sDetailScroll");
					// 派系横向滑条拖动到右端。
					UiDrag(ox + 76 + 80, oy + 104, ox + MagicUI.BookW - 80, oy + 104);
					int sScroll = (int)UiField("sSchoolScroll");
					SpellSchool[] visSchools = (SpellSchool[])typeof(MagicUI).GetMethod("GetVisibleSchools", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
					int lastIdx = visSchools.Length - 1;
					UiClick(ox + MagicUI.SchoolX + lastIdx * (MagicUI.SchoolBtnW + MagicUI.SchoolGap) - sScroll + MagicUI.SchoolBtnW / 2f, oy + MagicUI.SchoolY + MagicUI.SchoolH / 2f);
					Check("U10 continuous spell/detail scroll + text-area drag + school horizontal scroll work, bars timed [schools=" + string.Join(",", visSchools.Select(s => s.Id)) + " sel=" + UiField("sSelectedSchoolId") + " fire=" + fireCount + " maxSpell=" + expectedMaxSpell + " scroll=" + scrollSpell + "/" + scrollBack + "/" + scrollEnd + " detail=" + detailScroll + "/" + detailBeforeDrag + "/" + detailAfterDrag + " sScroll=" + sScroll + "]", fireCount >= 10 && expectedMaxSpell > 0 && scrollSpell == expectedMaxSpell && scrollBack < scrollSpell && scrollEnd == expectedMaxSpell && spellBarUntil > 0 && detailScroll > 0 && detailBarUntil > 0 && detailAfterDrag > detailBeforeDrag && sScroll > 0 && (string)UiField("sSelectedSchoolId") == visSchools[lastIdx].Id);
					// 左下角「排序」弹出列表：解锁在前↔在后、字母正序↔倒序、专属排序↔正常排序；点击只切换状态，列表保持打开，点击外部关闭并重置默认。
					ModUIRect sortBtn = MagicUI.GetSortButtonRect(ox, oy); UiClick(sortBtn.X + sortBtn.Width / 2f, sortBtn.Y + sortBtn.Height / 2f);
					ModPopupMenuHandle sortPopup = ModUIApi.GetActivePopupMenu();
					bool sortOpened = sortPopup != null && sortPopup.IsOpen && sortPopup.Rect.Width < 400 && sortPopup.Rect.Height < 200 && sortPopup.GetItemText(0) == "解锁在前" && sortPopup.GetItemText(1) == "字母正序" && sortPopup.GetItemText(2) == "专属排序" && sortPopup.IsItemChecked(0) && sortPopup.IsItemChecked(1) && sortPopup.IsItemChecked(2);
					bool sortToggles = false;
					if (sortPopup != null)
					{
						Action<int> pick = delegate(int i) { ModUIRect ir = sortPopup.GetItemRect(i); UiClick(ir.X + ir.Width / 2f, ir.Y + ir.Height / 2f); };
						pick(0); bool u1 = !(bool)UiField("sSortUnlockedFirst") && sortPopup.GetItemText(0) == "解锁在后" && !sortPopup.IsItemChecked(0);
						pick(0); bool u2 = (bool)UiField("sSortUnlockedFirst") && sortPopup.GetItemText(0) == "解锁在前" && sortPopup.IsItemChecked(0);
						pick(1); bool a1 = !(bool)UiField("sSortAlphaAsc") && sortPopup.GetItemText(1) == "字母倒序";
						pick(1); bool a2 = (bool)UiField("sSortAlphaAsc") && sortPopup.GetItemText(1) == "字母正序";
						pick(2); bool e1 = !(bool)UiField("sSortExclusiveFirst") && sortPopup.GetItemText(2) == "正常排序";
						pick(2); bool e2 = (bool)UiField("sSortExclusiveFirst") && sortPopup.GetItemText(2) == "专属排序";
						bool stayed = ModUIApi.IsPopupMenuOpen && ReferenceEquals(ModUIApi.GetActivePopupMenu(), sortPopup);
						UiClick(8, 8); bool closedOutside = !ModUIApi.IsPopupMenuOpen;
						sortToggles = u1 && u2 && a1 && a2 && e1 && e2 && stayed && closedOutside;
					}
					typeof(MagicUI).GetField("sSortUnlockedFirst", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
					typeof(MagicUI).GetField("sSortAlphaAsc", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
					typeof(MagicUI).GetField("sSortExclusiveFirst", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
					Check("U15b 排序 popup toggles unlock/alpha/exclusive states with default labels; stays open; outside closes", sortOpened && sortToggles);
					drawErr += DrawSmoke();
					if (!string.IsNullOrEmpty(drawErr)) Console.WriteLine("[drawErr] " + drawErr);
					Check("U13 draw callbacks execute in Browse/Select/Release without exception", string.IsNullOrEmpty(drawErr));
					UiClick(ox + MagicUI.BookW - 36 + 13, oy + 8 + 11);
					Check("U11 close button hides book and restores in-game release entry", !MagicUI.IsBookOpen && (bool)MagicSelfTest.Get(relW, "Visible") && !(bool)MagicSelfTest.Get(UiField("sChooserButton"), "Visible"));
					MagicUI.ToggleBook(); bool openedRelease = MagicUI.IsBookOpen && MagicUI.CurrentMode == MagicBookMode.Release;
					MagicUI.ToggleBook(); bool closedAgain = !MagicUI.IsBookOpen;
					Check("U12 B key/menu toggle opens Release in game and closes", openedRelease && closedAgain);
					// 通关奖励界面：MOD 全局覆盖层（右下角按钮/选卡入口/提示/选点叠层）全部让位给原生通关奖励卡片与种子包。
					MagicUI.SetTestContext(b, false, default(ModUIRect)); MagicUI.UpdateGameChrome();
					MagicSelfTest.Set(b, "mLevelComplete", true);
					object appB = MagicSelfTest.Get(b, "mApp");
					Type awardT = typeof(ModNativeWorldApi).Assembly.GetTypes().First(t => t.Name == "AwardScreen");
					MagicSelfTest.Set(appB, "mAwardScreen", System.Runtime.Serialization.FormatterServices.GetUninitializedObject(awardT));
					MagicUI.UpdateGameChrome();
					bool awardChromeHidden = !(bool)MagicSelfTest.Get(relW, "Visible") && !(bool)MagicSelfTest.Get(UiField("sChooserButton"), "Visible")
						&& !(bool)MagicSelfTest.Get(UiField("sFx"), "Visible") && !(bool)MagicSelfTest.Get(UiField("sToast"), "Visible")
						&& !(bool)MagicSelfTest.Get(UiField("sTargetOverlay"), "Visible")
						&& ModNativeWorldApi.IsAwardScreenShowing(b) && !MagicUI.ShouldShowWinUnlockNotices(b);
					MagicSelfTest.Set(appB, "mAwardScreen", null); MagicSelfTest.Set(b, "mLevelComplete", false);
					MagicUI.UpdateGameChrome();
					bool restoredAfterAward = (bool)MagicSelfTest.Get(relW, "Visible");
					Check("U17 award screen hides all mod overlays (release/chooser/fx/toast/target) and restores after", awardChromeHidden && restoredAfterAward);
					// 棋盘销毁/退回主菜单不一定触发 LevelLost：OnUpdateFrame 检测到棋盘消失后应主动隐藏局内入口。
					MagicUI.SetTestContext(null, false, default(ModUIRect));
					MagicGameplay.SetObservedBoardForTests(b);
					MethodInfo updateFrame = typeof(MagicGameplay).GetMethod("OnUpdateFrame", BindingFlags.Static | BindingFlags.NonPublic);
					if (updateFrame != null) updateFrame.Invoke(null, new object[] { null, new ModFrameEventArgs { FrameCount = 7 } });
					MagicGameplay.SetObservedBoardForTests(null);
					bool leftHidden = !(bool)MagicSelfTest.Get(relW, "Visible") && !(bool)MagicSelfTest.Get(UiField("sChooserButton"), "Visible");
					Check("U16 board exit hides in-game release/chooser buttons without waiting for LevelLost", leftHidden);
					// 非关卡场景（如禅境花园）不渲染/不命中释放法术入口。
					MagicUI.SetTestContext(b, false, default(ModUIRect));
					MagicUI.UpdateGameChrome();
					ModUIApi.TestLevelSceneOverride = false;
					MagicUI.UpdateGameChrome();
					bool zenHidden = !(bool)MagicSelfTest.Get(relW, "Visible");
					ModUIApi.TestLevelSceneOverride = true;
					MagicUI.UpdateGameChrome();
					bool levelRestored = (bool)MagicSelfTest.Get(relW, "Visible");
					Check("U18 non-level scene (Zen Garden) hides release spell entry and restores in level scene", zenHidden && levelRestored);
				}
				finally { ModUIApi.TestLevelSceneOverride = prevSceneU; }
				}
				finally
				{
					foreach (string id in dummies) { try { MagicSpellCatalog.Unregister(id); } catch { } }
					MagicUI.SetTestContext(null, false, default(ModUIRect));
					if (initialized) MagicUI.Shutdown();
				}
			});
		}
	}
}
