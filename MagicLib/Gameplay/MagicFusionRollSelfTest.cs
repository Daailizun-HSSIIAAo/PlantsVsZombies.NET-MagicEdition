using System;
using System.Collections.Generic;
using System.Linq;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	/// <summary>法术合成（Power/FusionOnly/综合派系/相邻占槽/绑定合成）与僵尸抽法术（链式概率/权重/去重/优先级/系统1真扣/系统2无视点数）自检。</summary>
	internal static class MagicFusionRollSelfTest
	{
		private const string TestOwner = "magic_fusion_roll_selftest";

		public static void Run()
		{
			MagicSelfTest.Section("Fusion & Zombie Spell Roll", () =>
			{
				SpellDefinition a = MakeSpell("fa"), b = MakeSpell("fb"), c = MakeSpell("fc"), r = MakeSpell("fr");
				SpellDefinition s1 = MakeSpell("s1"), s2 = MakeSpell("s2"), s3 = MakeSpell("s3");
				string[] ids = new string[] { a.Id, b.Id, c.Id, r.Id, s1.Id, s2.Id, s3.Id };
				List<string> savedLoadout = new List<string>(MagicProfileStore.Current.BattleLoadout ?? new List<string>());
				List<string> savedGranted = new List<string>(MagicProfileStore.Current.GrantedSpells ?? new List<string>());
				string savedCustomLevel = ModLevelRegistry.CurrentLevelId;
				object board = MagicSelfTest.NewBoard(500);
				SpellFusion.Initialize();

				try
				{
					// ---- F01 JSON power / fusionOnly ----
					MagicLoadReport jr = MagicContentLoader.LoadJson("{\"spells\":[{\"id\":\"json_p\",\"name\":\"强度测试\",\"targeting\":\"point\",\"power\":2.5,\"fusionOnly\":true,\"effects\":[{\"op\":\"damage\",\"amount\":\"5\"}]}]}", "selftest_fusion", TestOwner);
					SpellDefinition jp = MagicSpellCatalog.Get(TestOwner + ":json_p");
					MagicSelfTest.Check("FR01 JSON parses power (2.5) and fusionOnly [errs=" + (jr != null ? string.Join("|", jr.Errors.ToArray()) : "null") + " id=" + (jp != null ? jp.Id + " p=" + jp.Power + " f=" + jp.FusionOnly : "null") + "]", jr.Errors.Count == 0 && jp != null && Math.Abs(jp.Power - 2.5f) < 0.001f && jp.FusionOnly);
					MagicSpellCatalog.Unregister(TestOwner + ":json_p");

					// ---- F01b 状态极性 JSON：Buff/Debuff 可显式定义，省略默认 Neutral ----
					MagicLoadReport pr = MagicContentLoader.LoadJson("{\"statuses\":[{\"id\":\"pol_buff\",\"durationTicks\":20,\"polarity\":\"Buff\"},{\"id\":\"pol_debuff\",\"durationTicks\":20,\"polarity\":\"Debuff\"},{\"id\":\"pol_neutral\",\"durationTicks\":20}]}", "selftest_polarity", TestOwner);
					ModStatusDefinition polB = ModStatusRegistry.GetStatusDefinition("pol_buff"), polD = ModStatusRegistry.GetStatusDefinition("pol_debuff"), polN = ModStatusRegistry.GetStatusDefinition("pol_neutral");
					bool polarityLoadOk = pr != null && pr.Errors.Count == 0 && polB != null && polB.Polarity == ModStatusPolarity.Buff && polB.IsBuff && !polB.IsDebuff
						&& polD != null && polD.Polarity == ModStatusPolarity.Debuff && polD.IsDebuff && !polD.IsBuff
						&& polN != null && polN.Polarity == ModStatusPolarity.Neutral && !polN.IsBuff && !polN.IsDebuff;
					bool builtinPolarityOk = ModStatusRegistry.GetStatusDefinition(ModStatusRegistry.ZombieChillStatusId).IsDebuff && ModStatusRegistry.GetStatusDefinition(ModStatusRegistry.ZombieButterStatusId).IsDebuff && ModStatusRegistry.GetStatusDefinition(ModStatusRegistry.ZombieFreezeStatusId).IsDebuff;
					MagicSelfTest.Check("FR01b status polarity: JSON Buff/Debuff parsed, omitted defaults Neutral; native zombie chill/butter/freeze Debuff [errs=" + (pr != null ? string.Join("|", pr.Errors.ToArray()) : "null") + "]", polarityLoadOk && builtinPolarityOk);

					// ---- F02 综合派系 / 配方注册自动标记 ----
					SpellFusion.RegisterRecipe("fr_reg", new List<string> { a.Id, b.Id }, r.Id);
					SpellSchool compSchool = SpellSchoolRegistry.Get(SpellFusion.SchoolId);
					MagicSelfTest.Check("FR02 recipe sets result SchoolId=comprehensive, FusionOnly and registers 综合 school",
						compSchool != null && compSchool.Name == "综合" && string.Equals(r.SchoolId, SpellFusion.SchoolId, StringComparison.OrdinalIgnoreCase) && r.FusionOnly);
					string reason;
					MagicProfileStore.GrantUnlock(r);
					bool grantedUnlocked = MagicProfileStore.Current.IsUnlocked(r) && MagicProfileStore.IsGrantedUnlock(r.Id);
					bool directRejected = !MagicProfileStore.TryToggleLoadout(r, out reason) && !string.IsNullOrEmpty(reason);
					MagicSelfTest.Check("FR03 product auto-unlocked into almanac but direct loadout selection rejected", grantedUnlocked && directRejected);
					// 撤销上一步注册产生的配方，避免影响后续矩阵；保留产物标记测试
					SpellFusion.ClearAllRecipes();

					// ---- F03 方式二：选卡时只存原始顺序，进游戏运行时相邻才合成且占多槽 ----
					SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":ab", Materials = new List<string> { a.Id, b.Id }, ResultSpellId = r.Id });
					List<string> raw = new List<string> { a.Id, c.Id, b.Id }; // A 与 B 不相邻（隔着 C）
					List<string> nonAdj = SpellFusion.BuildRuntimeLoadout(raw);
					MagicSelfTest.Check("FR04 non-adjacent materials do not fuse", nonAdj.SequenceEqual(raw));

					List<string> adjRaw = new List<string> { a.Id, b.Id, c.Id };
					List<string> runtime = SpellFusion.BuildRuntimeLoadout(adjRaw);
					MagicSelfTest.Check("FR05 adjacent materials fuse in runtime into product occupying multiple slots (length unchanged)",
						runtime.Count == 3 && runtime[0] == r.Id && runtime[1] == r.Id && runtime[2] == c.Id && adjRaw.SequenceEqual(new[] { a.Id, b.Id, c.Id }) && MagicProfileStore.Current.IsUnlocked(r));

					// 存档 BattleLoadout 保持原始顺序与内容，GetAvailableSpellIds 返回合成后运行时视图
					MagicProfileStore.Current.BattleLoadout = new List<string> { a.Id, b.Id, c.Id };
					string[] runtimeIds = MagicLevelLoadout.GetAvailableSpellIds(board);
					MagicSelfTest.Check("FR06 BattleLoadout stays raw while GetAvailableSpellIds & IsAvailable use runtime fused list",
						MagicProfileStore.Current.BattleLoadout.SequenceEqual(new[] { a.Id, b.Id, c.Id }) && runtimeIds.SequenceEqual(new[] { r.Id, r.Id, c.Id })
						&& MagicLevelLoadout.IsAvailable(board, r) && !MagicLevelLoadout.IsAvailable(board, a) && MagicLevelLoadout.IsAvailable(board, c));

					// Ordered 与无序配方：无序 [B,A] 也命中；有序 A+B 不匹配 [B,A]
					SpellFusion.ClearAllRecipes();
					SpellFusionRecipe ord = SpellFusion.RegisterRecipe(TestOwner + ":ord_ab", new List<string> { a.Id, b.Id }, r.Id, true);
					List<string> rev = SpellFusion.BuildRuntimeLoadout(new List<string> { b.Id, a.Id });
					SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":unord_ab", Materials = new List<string> { a.Id, b.Id }, ResultSpellId = r.Id, Ordered = false });
					// 清掉有序避免竞争
					SpellFusion.UnregisterRecipe(ord.Id);
					List<string> rev2 = SpellFusion.BuildRuntimeLoadout(new List<string> { b.Id, a.Id });
					MagicSelfTest.Check("FR07 Ordered recipe requires exact sequence; unordered accepts adjacent permutation",
						rev.SequenceEqual(new[] { b.Id, a.Id }) && rev2.SequenceEqual(new[] { r.Id, r.Id }));

					// ---- F04 方式一：同一对象绑定合成（不同对象不混合、玩家已选不参与） ----
					SpellFusion.ClearAllRecipes();
					SpellFusion.RegisterRecipe(new SpellFusionRecipe { Id = TestOwner + ":bind_ab", Materials = new List<string> { a.Id, b.Id }, ResultSpellId = r.Id });
					object z1 = MagicSelfTest.AddZombie(board, 500, 1, 300f, 100f, 7001);
					object z2 = MagicSelfTest.AddZombie(board, 500, 1, 380f, 100f, 7002);
					SpellTarget t1 = SpellBindings.FindRawTarget(board, SpellEntityKind.Zombie, z1);
					SpellTarget t2 = SpellBindings.FindRawTarget(board, SpellEntityKind.Zombie, z2);
					SpellBindings.BindActive(board, t1, a);
					SpellBindings.BindActive(board, t2, b); // B 绑在另一只怪上，不能凑对
					MagicSelfTest.Check("FR08 bindings on different zombies do not fuse together", SpellFusion.ProcessBoardBindings(board) == 0);
					SpellBindings.BindActive(board, t1, b); // 同一个 z1 上补齐 B
					SpellBindings.BindActive(board, t1, c); // 额外无关绑定保留
					int fusedCount = SpellFusion.ProcessBoardBindings(board);
					SpellBindings.SpellBindingDetail[] afterZ1 = SpellBindings.GetBindingDetails(board).Where(d => ReferenceEquals(d.RawTarget, z1)).ToArray();
					bool t1HasResult = afterZ1.Any(d => d.Spell != null && d.Spell.Id == r.Id) && afterZ1.Any(d => d.Spell != null && d.Spell.Id == c.Id)
						&& !afterZ1.Any(d => d.Spell != null && (d.Spell.Id == a.Id || d.Spell.Id == b.Id));
					bool t2KeptB = SpellBindings.GetBindingDetails(board).Any(d => ReferenceEquals(d.RawTarget, z2) && d.Spell != null && d.Spell.Id == b.Id);
					MagicSelfTest.Check("FR09 same-entity bound materials fuse into result binding while unrelated/foreign bindings stay", fusedCount >= 1 && t1HasResult && t2KeptB);
					SpellBindings.ClearBoard(board);
					SpellFusion.ClearBoard(board);

					// ---- R01 链式概率：p1 未中则 0 个且不再调用随机；p1 中了才抽 p2，概率独立可调 ----
					int randCalls = 0;
					Queue<double> seqMiss1 = new Queue<double>(new[] { 0.9, 0.0 });
					ZombieSpellRollRule chainRule = new ZombieSpellRollRule { Probabilities = new float[] { 0.5f, 0.25f }, MaxDraws = 5, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 1f) } };
					Func<double> miss1Rand = () => { randCalls++; return seqMiss1.Count > 0 ? seqMiss1.Dequeue() : 0.0; };
					List<SpellDefinition> miss1 = ZombieSpellRollModule.RollSpells(chainRule, 10, 100, false, miss1Rand, out int spentMiss1);
					MagicSelfTest.Check("FR10 chain probability: p1=0.5 miss yields 0 spells and never attempts 2nd draw", miss1.Count == 0 && randCalls == 1 && spentMiss1 == 0);

					// 第一次抽权重(用掉1次rand)，第二次概率判定返回 >=0.25 不中就终止
					seqMiss1 = new Queue<double>(new[] { 0.1, 0.05, 0.8 }); // 0.1<0.5 中1；权重0.05选s1；第二次概率0.8>=0.25 不中
					randCalls = 0;
					List<SpellDefinition> p2miss = ZombieSpellRollModule.RollSpells(chainRule, 10, 100, false, () => { randCalls++; return seqMiss1.Count > 0 ? seqMiss1.Dequeue() : 0.99; }, out _);
					MagicSelfTest.Check("FR11 independent p2=0.25 applied after p1 hit; chain stops on p2 miss", p2miss.Count == 1 && p2miss[0].Id == s1.Id && randCalls == 3);

					// ---- R02 权重随机 + 不重复 ----
					ZombieSpellRollRule wRule = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f, 1f }, MaxDraws = 3, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 9f), new ZombieSpellPoolEntry(s2.Id, 1f) } };
					// 每次抽取无概率随机（p=1），只调用权重随机：0.0 -> s1(高权重)，第二次候选只剩 s2(权重1) 必中
					Queue<double> wSeq = new Queue<double>(new[] { 0.05, 0.5 });
					List<SpellDefinition> wRes = ZombieSpellRollModule.RollSpells(wRule, 1, 100, false, () => wSeq.Count > 0 ? wSeq.Dequeue() : 0.5, out _);
					MagicSelfTest.Check("FR12 weighted pick selects high-weight first and never repeats same spell on one zombie",
						wRes.Count == 2 && wRes[0].Id == s1.Id && wRes[1].Id == s2.Id && wRes.Select(x => x.Id).Distinct().Count() == wRes.Count);

					// ---- R03 系统1容量筛选+真扣 vs 系统2不考虑点数 ----
					s1.Power = 1f; s2.Power = 1f; // 法强1：首次10，第二次 10×1×1.5=15
					ZombieSpellRollRule budgetRule = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f }, MaxDraws = 2, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 1f) } };
					List<SpellDefinition> sys1Res = ZombieSpellRollModule.RollSpells(budgetRule, 10, 25, true, () => 0.0, out int sys1Spent);
					List<SpellDefinition> sys2Res = ZombieSpellRollModule.RollSpells(budgetRule, 10, 0, false, () => 0.0, out int sys2Spent);
					// 新口径：每个法术原始费用=基础点数×Power=10，累计后再乘总数量倍率并只在最后取整。
					// 1个：ceil(10×1×1)=10；2个：ceil((10+10)×1)=20（总数2倍率仍为1）。
					List<SpellDefinition> sys1ZeroRes = ZombieSpellRollModule.RollSpells(budgetRule, 10, 0, true, () => 0.0, out int sys1ZeroSpent);
					MagicSelfTest.Check("FR13 system1 sums raw base×Power then applies total-count multiplier and ceils once (Power=1 base10: one=10, two=ceil(20×1)=20; capacity25 fits both) while system2 ignores points",
						sys1Res.Count == 2 && sys1Spent == 20 && sys2Res.Count == 2 && sys2Spent == 0
						&& sys1ZeroRes.Count == 0 && sys1ZeroSpent == 0);
					// 候选为空保留此前已抽到的法术：容量 25 能抽 2 个，但第 3 个高费/超容量停止
					s1.Power = 0.5f; s2.Power = 2f; // cost 5 and 20
					ZombieSpellRollRule partialRule = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f, 1f }, MaxDraws = 3, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 1f) } };
					// 强制先抽 s1：按 Id 字典序稳定排序，s1/s2 字典序由 Guid/字符串决定，用权重把 s2 权重设 0? 权重<=0不入池 -> 直接仅 s1 测保留配置
					partialRule.Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f) };
					List<SpellDefinition> keepOne = ZombieSpellRollModule.RollSpells(partialRule, 10, 15, true, () => 0.0, out int keepSpent);
					MagicSelfTest.Check("FR14 when all remaining candidates exceed capacity/no fresh spell, keeps already-drawn config (Power0.5 single draw cost = ceil(10×0.5×1)=5)", keepOne.Count == 1 && keepSpent == 5);

					// ---- R04 三档优先级：关卡 > 原型/原版 > 全局，逐字段合并 ----
					ZombieSpellRollModule.ClearAllRules();
					ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule { MaxDraws = 1, CastIntervalTicks = 77, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(a.Id, 1f) } });
					ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_NORMAL, new ZombieSpellRollRule { Probabilities = new float[] { 0.5f, 0.25f } });
					ZombieSpellRollModule.SetLevelRule(1, new ZombieSpellRollRule { MaxDraws = 3 });
					ZombieSpellRollModule.SetCustomLevelRule("selftest_custom_lvl", new ZombieSpellRollRule { MaxDraws = 4 });
					ModLevelRegistry.CurrentLevelId = "not_matching_level";
					ZombieSpellRollRule merged1 = ZombieSpellRollModule.ResolveEffectiveRule(board, (int)ZombieType.ZOMBIE_NORMAL, 0);
					ModLevelRegistry.CurrentLevelId = "selftest_custom_lvl";
					ZombieSpellRollRule merged2 = ZombieSpellRollModule.ResolveEffectiveRule(board, (int)ZombieType.ZOMBIE_NORMAL, 0);
					MagicSelfTest.Check("FR15 rule merge priority level > vanilla/archetype > global, field-by-field + customLevelId highest",
						merged1.MaxDraws == 3 && Math.Abs(merged1.Probabilities[0] - 0.5f) < 0.001f && Math.Abs(merged1.Probabilities[1] - 0.25f) < 0.001f
						&& merged1.Spells.Count == 1 && merged1.Spells[0].SpellId == a.Id && merged1.CastIntervalTicks == 77
						&& merged2.MaxDraws == 4 && Math.Abs(merged2.Probabilities[0] - 0.5f) < 0.001f);

					// ---- FR16 跨程序集真实集成：elite_waves PostSpawnContext -> 抽取 -> 僵尸施法按法术自身 Cost 扣费（不豁免） ----
					ModLoader.TryGetLoadedModAssembly("elite_waves", out var provider);
					Type hooksT = provider?.GetType("EliteWaves.EliteWavesPostSpawnHooks", false);
					Type ctxT = hooksT != null ? hooksT.Assembly.GetType("EliteWaves.EliteWavesPostSpawnContext", false) : null;
					ZombieSpellRollModule.ClearAllRules();
					ZombieSpellRollModule.Initialize();
					bool hooked = hooksT != null && ZombieSpellRollModule.IsHookRegistered && (int)hooksT.GetProperty("Count").GetValue(null, null) > 0;
					int castApplied = 0; int sunBefore = 0; int sys2Ret = -1; int sys1RetSmallBudget = -1; int sys1RetEnough = -1;
					bool paidByDesign = false; bool blockedWhenPoor = false;
					int originalSun = new SpellBoard(board).Sun;
					if (ctxT != null && hooked)
					{
						var count = hooksT.GetProperty("Count");
						int registered = (int)count.GetValue(null);
						ZombieSpellRollModule.DetachEliteWaves();
						bool detached = (int)count.GetValue(null) == registered - 1;
						ZombieSpellRollModule.Initialize();
						ZombieSpellRollModule.Initialize();
						MagicSelfTest.Check("E02 detach and reconnect one live provider", detached && (int)count.GetValue(null) == registered);
						SpellDefinition zs = MakeSpell("zcast");
						zs.Targeting = SpellTargetingMode.None;
						zs.UsableBy = SpellUsageFlags.Player;
						zs.Activation = SpellActivationMode.Active;
						zs.Cost = new SunCost(25);
						zs.CooldownTicks = 0;
						zs.Power = 1f;
						CountingEffect.AppliedCount = 0;
						zs.Effect = new CountingEffect();

						ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule { Probabilities = new float[] { 1f }, MaxDraws = 1, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(zs.Id, 1f) }, CastIntervalTicks = 30 });
						object zc = MagicSelfTest.AddZombie(board, 500, 1, 310f, 120f, 7010);
						SpellBoard sb = new SpellBoard(board);
						sb.AddSun(500);
						sunBefore = sb.Sun;

						object ctx2 = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctx2, board, null);
						ctxT.GetProperty("Zombie").SetValue(ctx2, zc, null);
						ctxT.GetProperty("Wave").SetValue(ctx2, 1, null);
						ctxT.GetProperty("SystemKind").SetValue(ctx2, 2, null);
						ctxT.GetProperty("BaseZombieType").SetValue(ctx2, 0, null);
						ctxT.GetProperty("RemainingBudget").SetValue(ctx2, 0, null);
						sys2Ret = ZombieSpellRollModule.OnEliteWavesPostSpawn(ctx2);
						for (int t = 1; t <= 220; t += 5)
						{
							SpellSystem.Tick(board, t);
							ZombieSpellRollModule.Tick(board);
						}
						castApplied = CountingEffect.AppliedCount;
						int sunAfter = new SpellBoard(board).Sun;
						paidByDesign = castApplied > 0 && sunAfter < sunBefore && (sunBefore - sunAfter) == 25 * castApplied;

						// 阳光不足时：不豁免费用，法术应施放失败且不扣阳光
						ZombieSpellRollModule.ClearBoard(board);
						SpellDefinition zsPoor = MakeSpell("zcast_poor");
						zsPoor.Targeting = SpellTargetingMode.None;
						zsPoor.UsableBy = SpellUsageFlags.Player;
						zsPoor.Activation = SpellActivationMode.Active;
						zsPoor.Cost = new SunCost(50);
						zsPoor.CooldownTicks = 0;
						zsPoor.Power = 1f;
						CountingEffect.AppliedCount = 0;
						zsPoor.Effect = new CountingEffect();
						ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule { Probabilities = new float[] { 1f }, MaxDraws = 1, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(zsPoor.Id, 1f) }, CastIntervalTicks = 30 });
						object zp = MagicSelfTest.AddZombie(board, 500, 3, 350f, 160f, 7013);
						ModDebugApi.SetSun(board, 10);
						object ctxP = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctxP, board, null); ctxT.GetProperty("Zombie").SetValue(ctxP, zp, null);
						ctxT.GetProperty("Wave").SetValue(ctxP, 1, null); ctxT.GetProperty("SystemKind").SetValue(ctxP, 2, null);
						ctxT.GetProperty("BaseZombieType").SetValue(ctxP, 0, null); ctxT.GetProperty("RemainingBudget").SetValue(ctxP, 0, null);
						ZombieSpellRollModule.OnEliteWavesPostSpawn(ctxP);
						for (int t = 1000; t <= 1220; t += 5)
						{
							SpellSystem.Tick(board, t);
							ZombieSpellRollModule.Tick(board);
						}
						blockedWhenPoor = CountingEffect.AppliedCount == 0 && ModSceneQuery.Sun(board) == 10;
						ModDebugApi.SetSun(board, originalSun);

						// 系统1 返回值测试：容量 0 时必带的首抽仍保留并按默认费用计入返回值；容量充足时同样按默认费用扣正数（MaxDraws=1 只抽首抽，两者相等）
						SpellDefinition cheap = MagicSpellCatalog.Get(s3.Id); cheap.Power = 1f;
						ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule { Probabilities = new float[] { 1f }, MaxDraws = 1, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(cheap.Id, 1f) } });
						object z1a = MagicSelfTest.AddZombie(board, 500, 2, 330f, 140f, 7011);
						object ctxA = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctxA, board, null); ctxT.GetProperty("Zombie").SetValue(ctxA, z1a, null);
						ctxT.GetProperty("Wave").SetValue(ctxA, 1, null); ctxT.GetProperty("SystemKind").SetValue(ctxA, 1, null);
						ctxT.GetProperty("BaseZombieType").SetValue(ctxA, 0, null); ctxT.GetProperty("RemainingBudget").SetValue(ctxA, 0, null);
						ctxT.GetProperty("RemainingZombieBudget").SetValue(ctxA, 0, null);
						sys1RetSmallBudget = ZombieSpellRollModule.OnEliteWavesPostSpawn(ctxA);

						object z1b = MagicSelfTest.AddZombie(board, 500, 2, 360f, 140f, 7012);
						object ctxB = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctxB, board, null); ctxT.GetProperty("Zombie").SetValue(ctxB, z1b, null);
						ctxT.GetProperty("Wave").SetValue(ctxB, 1, null); ctxT.GetProperty("SystemKind").SetValue(ctxB, 1, null);
						ctxT.GetProperty("BaseZombieType").SetValue(ctxB, 0, null); ctxT.GetProperty("RemainingBudget").SetValue(ctxB, 0, null);
						ctxT.GetProperty("RemainingZombieBudget").SetValue(ctxB, 10000, null);
						sys1RetEnough = ZombieSpellRollModule.OnEliteWavesPostSpawn(ctxB);
						int sys1HeldEnough = ZombieSpellRollModule.GetHeldSpells(board, z1b).Count;

						MagicSelfTest.Check("FR17 system1 non-elite uses separate zombie budget: zero zombie budget yields no spell even with elite budget0; sufficient zombie budget attaches spell, reports cost through ZombiePointsSpent, and elite-point return stays0", sys1RetSmallBudget == 0 && sys1RetEnough == 0 && sys1HeldEnough == 1 && Convert.ToInt32(ctxT.GetProperty("ZombiePointsSpent").GetValue(ctxB, null)) > 0);
						MagicSelfTest.Check("FR16 cross-assembly hook + zombie cast pays spell's own SunCost (25/cast deducted) and is blocked when sun insufficient (no waiver) [applied=" + castApplied + ", paidOk=" + paidByDesign + ", poorBlocked=" + blockedWhenPoor + "]",
							sys2Ret == 0 && paidByDesign && blockedWhenPoor);

						// FR17b 非精英普通僵尸（显式全局规则）：系统1以僵尸点数为基础，法强2.0使首抽费用翻倍；仅看僵尸点数预算，精英预算再多也不代付、不被扣。
						zs.Power = 2f;
						ZombieSpellRollModule.SetGlobalRule(new ZombieSpellRollRule { Probabilities = new float[] { 1f }, MaxDraws = 1, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(zs.Id, 1f) }, CastIntervalTicks = 30 });
						int normalBasePoints = Math.Max(0, ModContentRegistry.GetVanillaZombiePoints((ZombieType)0, board, 1));
						int poweredCost = ZombieSpellRollModule.ComputeSpellCost(normalBasePoints, 2f, 1f);
						ZombieSpellRollModule.ClearBoard(board); SpellBindings.ClearBoard(board);
						object zpLow = MagicSelfTest.AddZombie(board, 500, 2, 380f, 150f, 7014);
						object ctxLow = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctxLow, board, null); ctxT.GetProperty("Zombie").SetValue(ctxLow, zpLow, null); ctxT.GetProperty("Wave").SetValue(ctxLow, 1, null);
						ctxT.GetProperty("SystemKind").SetValue(ctxLow, 1, null); ctxT.GetProperty("BaseZombieType").SetValue(ctxLow, 0, null);
						ctxT.GetProperty("ConvertedToElite").SetValue(ctxLow, false, null); ctxT.GetProperty("FinalArchetypeId").SetValue(ctxLow, 0, null);
						ctxT.GetProperty("RemainingBudget").SetValue(ctxLow, 10000, null);
						ctxT.GetProperty("RemainingZombieBudget").SetValue(ctxLow, Math.Max(0, poweredCost - 1), null);
						int retLow = ZombieSpellRollModule.OnEliteWavesPostSpawn(ctxLow);
						int heldLow = ZombieSpellRollModule.GetHeldSpells(board, zpLow).Count;
						int zombieSpentLow = Convert.ToInt32(ctxT.GetProperty("ZombiePointsSpent").GetValue(ctxLow, null));
						ZombieSpellRollModule.ClearBoard(board); SpellBindings.ClearBoard(board);
						object zpEnough = MagicSelfTest.AddZombie(board, 500, 2, 410f, 150f, 7015);
						object ctxEnough = Activator.CreateInstance(ctxT);
						ctxT.GetProperty("Board").SetValue(ctxEnough, board, null); ctxT.GetProperty("Zombie").SetValue(ctxEnough, zpEnough, null); ctxT.GetProperty("Wave").SetValue(ctxEnough, 1, null);
						ctxT.GetProperty("SystemKind").SetValue(ctxEnough, 1, null); ctxT.GetProperty("BaseZombieType").SetValue(ctxEnough, 0, null);
						ctxT.GetProperty("ConvertedToElite").SetValue(ctxEnough, false, null); ctxT.GetProperty("FinalArchetypeId").SetValue(ctxEnough, 0, null);
						ctxT.GetProperty("RemainingBudget").SetValue(ctxEnough, 10000, null);
						ctxT.GetProperty("RemainingZombieBudget").SetValue(ctxEnough, poweredCost, null);
						int retEnough = ZombieSpellRollModule.OnEliteWavesPostSpawn(ctxEnough);
						int heldEnough = ZombieSpellRollModule.GetHeldSpells(board, zpEnough).Count;
						int zombieSpentEnough = Convert.ToInt32(ctxT.GetProperty("ZombiePointsSpent").GetValue(ctxEnough, null));
						MagicSelfTest.Check("FR17b non-elite zombie points are multiplied by spell Power in system1: normal base=" + normalBasePoints + ", Power2 first draw costs " + poweredCost + "; with elite budget10000 untouched, zombie budget cost-1 yields 0 spells/spent0, zombie budget=cost yields spell and reports full powered zombie-point spend [low=" + heldLow + "/" + zombieSpentLow + "/eliteRet=" + retLow + " enough=" + heldEnough + "/" + zombieSpentEnough + "/eliteRet=" + retEnough + "]",
							poweredCost > normalBasePoints && retLow == 0 && heldLow == 0 && zombieSpentLow == 0 && retEnough == 0 && heldEnough == 1 && zombieSpentEnough == poweredCost);
						zs.Power = 1f;
						ZombieSpellRollModule.ClearBoard(board); SpellBindings.ClearBoard(board);
					}
					else if (hooksT == null && !ModLoader.IsModLoaded("elite_waves") &&
						!Environment.GetCommandLineArgs().Contains("--magic-require-elite-waves"))
					{
						MagicSelfTest.Skip("FR16 elite_waves not installed (cross-assembly cast)");
						MagicSelfTest.Skip("FR17 elite_waves not installed (spawn budget)");
					}
					else MagicSelfTest.Check("FR16 required elite_waves hook or context unavailable", false);

					// ---- FR18 法术默认权重 SpellDefinition.Weight 与法术表权重 Weight 同时存在（相乘得到有效权重） ----
					MagicLoadReport wr = MagicContentLoader.LoadJson("{\"spells\":[{\"id\":\"json_w\",\"name\":\"权重测试\",\"targeting\":\"point\",\"weight\":2.5,\"effects\":[{\"op\":\"damage\",\"amount\":\"5\"}]}]}", "selftest_weight", TestOwner);
					SpellDefinition jw = MagicSpellCatalog.Get(TestOwner + ":json_w");
					bool jsonWOk = jw != null && Math.Abs(jw.Weight - 2.5f) < 0.001f && wr != null && wr.Errors.Count == 0;

					SpellDefinition wa = MakeSpell("weight_a"); wa.Weight = 2f;   // 默认权重 2
					SpellDefinition wb = MakeSpell("weight_b"); wb.Weight = 1f;   // 默认权重 1
					// 法术表权重：wa=3, wb=1；有效权重 wa=6, wb=1（总和 7）。若只看单套权重阈值分别为 2/3、3/4，乘积阈值应为 6/7≈0.857。
					ZombieSpellRollRule wrule = new ZombieSpellRollRule { Probabilities = new float[] { 1f }, MaxDraws = 1, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(wa.Id, 3f), new ZombieSpellPoolEntry(wb.Id, 1f) } };
					int spentW = 0;
					List<SpellDefinition> rHigh = ZombieSpellRollModule.RollSpells(wrule, 1, 100, false, () => 0.8d, out spentW); // u=0.8 < 6/7 且 > 2/3、3/4
					List<SpellDefinition> rLow = ZombieSpellRollModule.RollSpells(wrule, 1, 100, false, () => 0.5d, out spentW); // u=0.5 < 6/7 -> 也应选中 wa
					bool mulOk = rHigh.Count == 1 && rHigh[0].Id == wa.Id && rLow.Count == 1 && rLow[0].Id == wa.Id;
					// 再取 u=0.95 > 6/7 -> 选中 wb，证明是概率分布而非恒选第一个
					List<SpellDefinition> rWb = ZombieSpellRollModule.RollSpells(wrule, 1, 100, false, () => 0.95d, out spentW);
					mulOk = mulOk && rWb.Count == 1 && rWb[0].Id == wb.Id;
					// 法术默认权重设为 0 后，即使法术表权重 > 0 也不参与随机
					wb.Weight = 0f;
					List<SpellDefinition> rZero = ZombieSpellRollModule.RollSpells(wrule, 1, 100, false, () => 0.99d, out spentW);
					mulOk = mulOk && rZero.Count == 1 && rZero[0].Id == wa.Id;
					wa.Weight = 1f; wb.Weight = 1f; // 默认权重都为 1 时退化为只看法术表权重（向后兼容）
					List<SpellDefinition> rCompat = ZombieSpellRollModule.RollSpells(wrule, 1, 100, false, () => 0.8d, out spentW);
					mulOk = mulOk && rCompat.Count == 1 && rCompat[0].Id == wb.Id; // 条目权重 3:1 -> u=0.8*4=3.2 > 3 选第二个 wb
					MagicSelfTest.Check("FR18 spell default Weight and pool entry Weight coexist (effective = default * entry, JSON weight parsed, 0 weight excluded)", jsonWOk && mulOk);

					// ---- FR19 默认概率表 (1, 0.5, 0.2, 0.1, 0.1) + 默认总数量倍率 (1, 1, 1.5, 2, 2.5) ----
					float[] dp = ZombieSpellRollRule.CreateDefault().Probabilities;
					ZombieSpellRollRule defaultMerged = ZombieSpellRollRule.Merge(null, null, null);
					bool probOk = dp.Length == 5 && dp[0] == 1f && Math.Abs(dp[1] - 0.5f) < 1e-5f && Math.Abs(dp[2] - 0.2f) < 1e-5f
						&& Math.Abs(dp[3] - 0.1f) < 1e-5f && Math.Abs(dp[4] - 0.1f) < 1e-5f
						&& defaultMerged.Probabilities.Length == 5 && Math.Abs(defaultMerged.Probabilities[2] - 0.2f) < 1e-5f;
					float[] expectMul = new float[] { 1f, 1f, 1.5f, 2f, 2.5f };
					bool mulDefOk = true;
					for (int i = 0; i < expectMul.Length; i++)
						if (Math.Abs(ZombieSpellRollModule.GetCostMultiplier(defaultMerged, i) - expectMul[i]) > 0.0005f) mulDefOk = false;
					MagicSelfTest.Check("FR19 default probabilities {1,0.5,0.2,0.1,0.1} and default total-count point multipliers {1,1,1.5,2,2.5}", probOk && mulDefOk);

					// ---- FR20 总抽取数量倍率实际作用于系统1累计法强预算筛选与真扣（可逐项覆盖、可改线性增量、三档可合并；不影响系统2） ----
					s1.Power = 1f; s2.Power = 1f; s3.Power = 1f; // 基础费用均为 10*1 = 10
					ZombieSpellRollRule stepRule = new ZombieSpellRollRule
					{
						Probabilities = new float[] { 1f, 1f, 1f }, MaxDraws = 3,
						Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 1f), new ZombieSpellPoolEntry(s3.Id, 1f) }
					};
					// 新口径（Power均1、基础10）：1个 ceil(10×1)=10；2个 ceil(20×1)=20；3个 ceil(30×1.5)=45。只在累计后取整一次。
					// 容量40：前2个累计20≤40，加入第3个后45>40 -> 停止，保留2个，总消耗20。
					List<SpellDefinition> r22 = ZombieSpellRollModule.RollSpells(stepRule, 10, 40, true, () => 0.0, out int sp22);
					// 容量45：3个法术累计45恰好等于容量 -> 抽满3个，总消耗45。
					List<SpellDefinition> r23 = ZombieSpellRollModule.RollSpells(stepRule, 10, 48, true, () => 0.0, out int sp23);
					// 系统2：不受倍率/预算影响
					List<SpellDefinition> rSys2 = ZombieSpellRollModule.RollSpells(stepRule, 10, 0, false, () => 0.0, out int spSys2);
					// 逐项覆盖：按总抽取数量取总倍率；第2个设0表示总倍率为0，两法术累计 ceil(20×0)=0（不是只免第二个）。
					ZombieSpellRollRule ovRule = stepRule.Clone();
					ovRule.CostMultipliers = new float[] { 1f, 0f }; // 第1个总倍率1→10；第2个总倍率0→0；第3个回退1.5→45>容量10停止
					List<SpellDefinition> rZeroCost = ZombieSpellRollModule.RollSpells(ovRule, 10, 10, true, () => 0.0, out int spZeroCost);
					ZombieSpellRollRule halfRule = stepRule.Clone();
					halfRule.CostMultipliers = new float[] { 1f, 0.5f };
					// 第2个覆盖倍率0.5：累计 ceil(20×0.5)=10≤容量15；第3个回退默认总数3倍率1.5：需ceil(30×1.5)=45>15停止 -> 抽2个，总消耗10。
					List<SpellDefinition> rHalf = ZombieSpellRollModule.RollSpells(halfRule, 10, 15, true, () => 0.0, out int spHalf);
					// 三档合并：第2个覆盖为3；第3个未覆盖回退线性增量（自定义步进2：1+(3-1)×2=5）；halfRule第3个回退默认1.5。
					ZombieSpellRollRule mergedMul = ZombieSpellRollRule.Merge(
						new ZombieSpellRollRule { CostStepMultiplier = 2f },
						new ZombieSpellRollRule { CostMultipliers = new float[] { 1f, 3f } }, null);
					bool mergeMulOk = mergedMul.CostStepMultiplier == 2f
						&& Math.Abs(ZombieSpellRollModule.GetCostMultiplier(mergedMul, 1) - 3f) < 1e-4f
						&& Math.Abs(ZombieSpellRollModule.GetCostMultiplier(mergedMul, 2) - 3f) < 1e-4f
						&& Math.Abs(ZombieSpellRollModule.GetCostMultiplier(mergedMul, 3) - 5f) < 1e-4f
						&& Math.Abs(ZombieSpellRollModule.GetCostMultiplier(halfRule, 2) - 1.5f) < 1e-4f;
					MagicSelfTest.Check("FR20 total-sum multiplier by spell count (Power1 base10: n1=10, n2=ceil(20×1)=20, n3=ceil(30×1.5)=45; capacity40 keeps 2 costing20, capacity48 fits 3 costing45), supports total-count override and 3-tier merge, ignores system2 [r22=" + r22.Count + "/" + sp22 + " r23=" + r23.Count + "/" + sp23 + "]",
						r22.Count == 2 && sp22 == 20 && r23.Count == 3 && sp23 == 45
						&& rSys2.Count == 3 && spSys2 == 0
						&& rZeroCost.Count == 2 && spZeroCost == 0
						&& rHalf.Count == 2 && spHalf == 10 && mergeMulOk);

					// ---- FR20b 顺序无关 + 只在累计后向上取整：不同 Power 的两法术无论先抽谁总费用相同；3 个0.5在基础1总倍率1.5下只取整一次 ----
					s1.Power = 0.5f; s2.Power = 2f; s3.Power = 0.5f;
					ZombieSpellRollRule orderA = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f }, MaxDraws = 2, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 100f), new ZombieSpellPoolEntry(s2.Id, 1f) } };
					List<SpellDefinition> firstOrder = ZombieSpellRollModule.RollSpells(orderA, 10, 100, true, () => 0.0, out int orderCostA);
					ZombieSpellRollRule orderB = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f }, MaxDraws = 2, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 100f) } };
					List<SpellDefinition> reverseOrder = ZombieSpellRollModule.RollSpells(orderB, 10, 100, true, () => 0.5, out int orderCostB);
					s2.Power = 0.5f;
					ZombieSpellRollRule roundRule = new ZombieSpellRollRule { Probabilities = new float[] { 1f, 1f, 1f }, MaxDraws = 3, Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(s1.Id, 1f), new ZombieSpellPoolEntry(s2.Id, 1f), new ZombieSpellPoolEntry(s3.Id, 1f) } };
					List<SpellDefinition> rounding = ZombieSpellRollModule.RollSpells(roundRule, 1, 3, true, () => 0.0, out int roundingCost);
					bool orderIndependent = firstOrder.Count == 2 && reverseOrder.Count == 2
						&& firstOrder[0].Id == s1.Id && reverseOrder[0].Id == s2.Id && orderCostA == 25 && orderCostB == 25;
					// ceil((0.5+0.5+0.5)×1×1.5)=ceil(2.25)=3，不是先对每个0.5取整成1再累计。
					bool roundOnce = rounding.Count == 3 && roundingCost == 3
						&& ZombieSpellRollModule.ComputeCumulativeSpellCost(1, new float[] { 0.5f, 0.5f, 0.5f }, 1.5f) == 3
						&& ZombieSpellRollModule.ComputeCumulativeSpellCost(3, new float[] { 0.5f, 0.5f, 0.5f }, 1.5f) == 7;
					MagicSelfTest.Check("FR20b cumulative cost is order-independent and rounds only once: base10 Power0.5+2 yields25 either draw order; base1 three Power0.5 ×count-3 multiplier1.5 ceil(1.5×1.5)=ceil2.25=3 (base3 ->ceil6.75=7) [order=" + orderCostA + "/" + orderCostB + " rounding=" + rounding.Count + "/" + roundingCost + "]",
						orderIndependent && roundOnce);
					s1.Power = 1f; s2.Power = 1f; s3.Power = 1f;

					// ---- FR21 合成冲突过滤（默认开启）：产物已抽中则不抽其材料；产物材料已在本次已抽中时则不直接抽产物 ----
					// 当前已注册配方 a + b -> r（bind_ab）。等权重候选中按指定目标返回随机数 u，精确命中目标项。
					Func<IEnumerable<SpellDefinition>, SpellDefinition, double> uPick = (set, target) =>
					{
						List<string> s = set.Select(d => d.Id).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
						return (s.IndexOf(target.Id) + 0.5) / s.Count;
					};
					ZombieSpellRollRule fPool = new ZombieSpellRollRule
					{
						Probabilities = new float[] { 1f, 1f, 1f, 1f }, MaxDraws = 4,
						Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(r.Id, 1f), new ZombieSpellPoolEntry(a.Id, 1f), new ZombieSpellPoolEntry(b.Id, 1f), new ZombieSpellPoolEntry(s1.Id, 1f) }
					};
					// 规则1：第1抽先中产物 r；此后材料 a/b 因“产物已抽中”被跳过，第2抽只能抽无关法术 s1，第3抽无候选停止 -> [r, s1]
					List<SpellDefinition> rRule1 = ZombieSpellRollModule.RollSpells(fPool, 1, 100, false,
						MakeSeqRand(new double[] { uPick(new[] { r, a, b, s1 }, r), 0.0, 0.0 }), out _);
					// 关闭开关后同样抽序应把 4 个全部抽中
					ZombieSpellRollRule fPoolOff = fPool.Clone(); fPoolOff.AvoidFusionDrawConflicts = false;
					// 同样首轮选 r 后其余无过滤地抽：第2抽从剩 3 个里用 u=0 选第1个，第3抽从剩 2 个选第1个，第4抽选最后 1 个
					List<SpellDefinition> rRule1Off = ZombieSpellRollModule.RollSpells(fPoolOff, 1, 100, false,
						MakeSeqRand(new double[] { uPick(new[] { r, a, b, s1 }, r), 0.0, 0.0, 0.0 }), out _);

					// 规则2：池 {a, b, r}；先抽 a，再抽 b；此时 r 的材料 {a,b} 已在本次已抽中里 -> 第3抽不直接抽 r，停止，结果 [a, b]
					ZombieSpellRollRule abPool = new ZombieSpellRollRule
					{
						Probabilities = new float[] { 1f, 1f, 1f }, MaxDraws = 3,
						Spells = new List<ZombieSpellPoolEntry> { new ZombieSpellPoolEntry(a.Id, 1f), new ZombieSpellPoolEntry(b.Id, 1f), new ZombieSpellPoolEntry(r.Id, 1f) }
					};
					List<SpellDefinition> rRule2 = ZombieSpellRollModule.RollSpells(abPool, 1, 100, false,
						MakeSeqRand(new double[] { uPick(new[] { a, b, r }, a), uPick(new[] { b, r }, b), 0.0 }), out _);
					// 部分材料已抽（只抽了 a）时不触发规则2；未抽任何材料时也不触发规则2
					bool partialNotBlocked = !ZombieSpellRollModule.IsFusionDrawBlocked(r, new List<SpellDefinition> { a })
						&& !ZombieSpellRollModule.IsFusionDrawBlocked(r, new List<SpellDefinition>())
						&& ZombieSpellRollModule.IsFusionDrawBlocked(r, new List<SpellDefinition> { b, a })
						&& ZombieSpellRollModule.IsFusionDrawBlocked(a, new List<SpellDefinition> { r })
						&& !ZombieSpellRollModule.IsFusionDrawBlocked(s1, new List<SpellDefinition> { r });
					bool fusionSwitchOk = ZombieSpellRollRule.Merge(new ZombieSpellRollRule { AvoidFusionDrawConflicts = false }, null, new ZombieSpellRollRule { AvoidFusionDrawConflicts = true }).AvoidFusionDrawConflicts == true
						&& ZombieSpellRollRule.Merge(new ZombieSpellRollRule { AvoidFusionDrawConflicts = false }, null, null).AvoidFusionDrawConflicts == false
						&& (ZombieSpellRollRule.CreateDefault().AvoidFusionDrawConflicts ?? false);

					MagicSelfTest.Check("FR21 fusion draw conflict filter: drawn result skips materials; ready-materials result skipped directly; switch & merge work [r1=" + string.Join(",", rRule1.Select(x => x.Name)) + " count=" + rRule1.Count + "/" + rRule1Off.Count + " r2=" + rRule2.Count + "]",
						rRule1.Count == 2 && rRule1[0].Id == r.Id && rRule1[1].Id == s1.Id
						&& rRule1Off.Count == 4
						&& rRule2.Count == 2 && rRule2.Any(x => x.Id == a.Id) && rRule2.Any(x => x.Id == b.Id) && !rRule2.Any(x => x.Id == r.Id)
						&& partialNotBlocked && fusionSwitchOk);

					// ---- FR22 合成法术未显式设定法强时自动推断：Σ原料有效法强 × 总数量倍率，不含基础点数且不取整；2个倍率1、3个倍率1.5，支持递归/显式覆盖 ----
					SpellDefinition mA = MakeSpell("fp_ma"), mB = MakeSpell("fp_mb"), mC = MakeSpell("fp_mc"), mD = MakeSpell("fp_md");
					mA.Power = 1.2f; mB.Power = 0.5f; mC.Power = 2.0f; mD.Power = 4.0f;
					SpellDefinition mid = MakeSpell("fp_mid"), top = MakeSpell("fp_top"), expR = MakeSpell("fp_expr");
					expR.Power = 9.5f; // 显式设定
					// 先注册配方后注册产物：测 MagicCatalog.Register 触发补算
					SpellFusionRecipe lateRec = SpellFusion.RegisterRecipe(TestOwner + ":fp_late_rec", new List<string> { mA.Id, mB.Id }, TestOwner + ":fp_late2");
					SpellDefinition lateRes2 = new SpellDefinition { Id = TestOwner + ":fp_late2", OwnerId = TestOwner, Name = "晚注册产物", Cost = new NoneCost() };
					MagicSpellCatalog.Register(lateRes2); // 对象初始化器未写 Power → HasExplicitPower=false
					SpellFusionRecipe rMid = SpellFusion.RegisterRecipe(TestOwner + ":fp_mid_rec", new List<string> { mA.Id, mB.Id }, mid.Id);
					SpellFusionRecipe rTop = SpellFusion.RegisterRecipe(TestOwner + ":fp_top_rec", new List<string> { mid.Id, mC.Id, mD.Id }, top.Id); // 3 个原料
					SpellFusionRecipe rExp = SpellFusion.RegisterRecipe(TestOwner + ":fp_exp_rec", new List<string> { mA.Id, mB.Id }, expR.Id);
					MagicLoadReport jrPower = MagicContentLoader.LoadJson("{\"spells\":[{\"id\":\"fp_json_explicit\",\"name\":\"显式1.0\",\"power\":1.0,\"effects\":[{\"op\":\"damage\",\"amount\":\"1\"}]},{\"id\":\"fp_json_infer\",\"name\":\"未写power\",\"effects\":[{\"op\":\"damage\",\"amount\":\"1\"}]}]}", "selftest_fp", TestOwner);
					SpellDefinition jsonExp = MagicSpellCatalog.Get(TestOwner + ":fp_json_explicit"), jsonInf = MagicSpellCatalog.Get(TestOwner + ":fp_json_infer");
					SpellFusionRecipe rJsonExp = SpellFusion.RegisterRecipe(TestOwner + ":fp_je", new List<string> { mA.Id, mB.Id }, jsonExp.Id);
					SpellFusionRecipe rJsonInf = SpellFusion.RegisterRecipe(TestOwner + ":fp_ji", new List<string> { mA.Id, mB.Id }, jsonInf.Id);
					float expInferred = (float)((1.2d + 0.5d) * 1d); // 1.7×1=1.7，保留浮点不取整
					float expTop = (float)(((double)expInferred + 2d + 4d) * 1.5d); // (1.7+2+4)×1.5=11.55
					bool baseInfOk = jrPower.Errors.Count == 0
						&& Math.Abs(mid.Power - expInferred) < 0.001f && !mid.HasExplicitPower
						&& Math.Abs(top.Power - expTop) < 0.001f
						&& Math.Abs(lateRes2.Power - expInferred) < 0.001f
						&& Math.Abs(expR.Power - 9.5f) < 0.001f && expR.HasExplicitPower
						&& Math.Abs(jsonExp.Power - 1.0f) < 0.001f && jsonExp.HasExplicitPower // JSON 显式写 power:1 也算显式设定
						&& Math.Abs(jsonInf.Power - expInferred) < 0.001f && !jsonInf.HasExplicitPower
						&& Math.Abs(SpellFusion.ComputeInferredPower(expR.Id) - expInferred) < 0.001f; // ComputeInferredPower 纯按配方算
					SpellFusion.UnregisterRecipe(rMid.Id); // 移除 mid 配方后 mid 非显式设定 → 回退 1
					bool removeOk = Math.Abs(mid.Power - 1f) < 0.001f;
					foreach (SpellFusionRecipe rr in new[] { lateRec, rTop, rExp, rJsonExp, rJsonInf }) if (rr != null) SpellFusion.UnregisterRecipe(rr.Id);
					MagicSpellCatalog.Unregister(lateRes2.Id); MagicSpellCatalog.Unregister(jsonExp.Id); MagicSpellCatalog.Unregister(jsonInf.Id);
					MagicSpellCatalog.Unregister(mA.Id); MagicSpellCatalog.Unregister(mB.Id); MagicSpellCatalog.Unregister(mC.Id); MagicSpellCatalog.Unregister(mD.Id);
					MagicSelfTest.Check("FR22 fusion result without explicit Power infers sum(material effective Powers)*total-count multiplier WITHOUT ceil/basePoints (2 materials x1: 1.2+0.5->1.7; recursive 3 materials x1.5: (1.7+2+4)*1.5->11.55), explicit/JSON override and reset on recipe removal [mid=" + mid.Power + " top=" + top.Power + "]",
						baseInfOk && removeOk);
				}
				finally
				{
					try { SpellFusion.ClearAllRecipes(); } catch { }
					try { ZombieSpellRollModule.ClearAllRules(); } catch { }
					try { SpellBindings.ClearBoard(board); SpellSystem.ClearBoard(board, false); } catch { }
					try { SpellFusion.ClearBoard(board); ZombieSpellRollModule.ClearBoard(board); } catch { }
					try { MagicSpellCatalog.RemoveByOwner(TestOwner); } catch { }
					try { ModLevelRegistry.CurrentLevelId = savedCustomLevel; } catch { }
					MagicProfileStore.Current.BattleLoadout = savedLoadout;
					MagicProfileStore.Current.GrantedSpells = savedGranted;
					try { MagicProfileStore.Save(); } catch { }
					foreach (SpellDefinition d in new[] { a, b, c, r, s1, s2, s3 }) if (d != null) MagicSpellCatalog.Unregister(d.Id);
				}
			});
		}

		private sealed class CountingEffect : SpellEffect
		{
			public static int AppliedCount;
			public override void Apply(SpellContext ctx) { AppliedCount++; }
		}

		private static Func<double> MakeSeqRand(double[] seq)
		{
			Queue<double> q = new Queue<double>(seq ?? new double[0]);
			return () => q.Count > 0 ? q.Dequeue() : 0.0;
		}

		private static SpellDefinition MakeSpell(string localId)
		{
			SpellDefinition def = new SpellDefinition
			{
				Id = TestOwner + ":" + localId,
				OwnerId = TestOwner,
				Name = "合成自检_" + localId,
				Description = "自检夹具法术",
				SchoolId = "fire",
				Targeting = SpellTargetingMode.Point,
				UsableBy = SpellUsageFlags.Plant,
				Activation = SpellActivationMode.Active,
				Cost = new NoneCost()
			};
			return MagicSpellCatalog.Register(def);
		}
	}
}
