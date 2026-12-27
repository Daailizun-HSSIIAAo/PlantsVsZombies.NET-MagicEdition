using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	public sealed class ReactionOutcome
	{
		public string Id = string.Empty;
		public string Name = string.Empty;
		public string Description = string.Empty;
		/// <summary>反应后是否消耗/移除对应元素标签（默认 true）。</summary>
		public bool ConsumeTags = true;
	}

	public sealed class ReactionRule
	{
		public string OwnerId = string.Empty;
		public string Id = string.Empty;
		public string TagA = string.Empty;
		public string TagB = string.Empty;
		public ReactionOutcome Outcome;
		public SpellEffect Effect;
		/// <summary>同实体同规则冷却 tick（防反应风暴）。</summary>
		public int CooldownTicks = 20;
		public SpellDefinition ReactionSpell;
	}

	public sealed class ReactionTriggeredEventArgs : EventArgs
	{
		public ReactionRule Rule;
		public string TargetKey = string.Empty;
		public int Tick;
		public object Board;
		public bool Executed;
	}

	/// <summary>元素/标签反应注册表：同实体标签命中规则 → 复用 SpellSystem 执行反应法术；实体冷却 + 全局每 tick 预算 + 深度限制。</summary>
	public static class ReactionRegistry
	{
		private sealed class TargetAura
		{
			public readonly Dictionary<string, int> Tags = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, int> CooldownUntil = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		}
		private sealed class BoardReactionState
		{
			public readonly Dictionary<string, TargetAura> Auras = new Dictionary<string, TargetAura>(StringComparer.Ordinal);
			public int BudgetTick = int.MinValue;
			public int BudgetUsed;
		}
		private static readonly object sGate = new object();
		private static readonly List<ReactionRule> sRules = new List<ReactionRule>();
		private static readonly ConditionalWeakTable<object, BoardReactionState> sStates = new ConditionalWeakTable<object, BoardReactionState>();
		[ThreadStatic] private static int tDepth;
		public static int TagLifetimeTicks = 120;
		public static int MaxReactionsPerTickPerBoard = 12;
		public static int MaxReactionDepth = 4;
		public static int TotalReactionsTriggered;
		public static int TotalReactionsSuppressed;
		private static readonly OwnedSpellEvent<EventHandler<ReactionTriggeredEventArgs>> sTriggered = new OwnedSpellEvent<EventHandler<ReactionTriggeredEventArgs>>();
		public static event EventHandler<ReactionTriggeredEventArgs> ReactionTriggered { add { sTriggered.Add(value); } remove { sTriggered.Remove(value); } }
		public static int RemoveHandlersByOwner(string ownerId)
		{
			int n = sTriggered.RemoveByOwner(ownerId);
			SpellDefinition[] removed;
			lock (sGate)
			{
				removed = sRules.Where(r => string.Equals(r.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
					.Select(r => r.ReactionSpell).Where(d => d != null).ToArray();
				foreach (var d in removed) d.IsActive = false;
				n += sRules.RemoveAll(r => string.Equals(r.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));
			}
			SpellSystem.RetireDefinitions(removed);
			return n;
		}

		public static ReactionRule RegisterReaction(ReactionRule theRule)
		{
			if (theRule == null) throw new ArgumentNullException("theRule");
			if (string.IsNullOrWhiteSpace(theRule.TagA) || string.IsNullOrWhiteSpace(theRule.TagB)) throw new ArgumentException("Reaction tags A/B are required.");
			string owner = ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id;
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			string id = string.IsNullOrWhiteSpace(theRule.Id) ? (theRule.TagA + "_" + theRule.TagB) : theRule.Id.Trim();
			if (id.IndexOf(':') < 0) id = owner + ":" + id;
			theRule.OwnerId = owner; theRule.Id = id;
			theRule.TagA = theRule.TagA.Trim().ToLowerInvariant(); theRule.TagB = theRule.TagB.Trim().ToLowerInvariant();
			if (theRule.Outcome == null) theRule.Outcome = new ReactionOutcome { Id = "reaction", Name = id, Description = "元素反应" };
			if (theRule.CooldownTicks < 0) theRule.CooldownTicks = 0;
			SpellDefinition def = new SpellDefinition();
			def.OwnerId = owner; def.Id = "reaction:" + id; def.Name = theRule.Outcome.Name; def.Description = theRule.Outcome.Description;
			def.Targeting = SpellTargetingMode.Entity; def.Effect = theRule.Effect ?? new ActionEffect(null); def.Cost = null; def.Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Target, PersistAcrossSave = false };
			theRule.ReactionSpell = def;
			SpellDefinition replaced;
			lock (sGate)
			{
				var previous = sRules.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
				if (previous != null && !string.Equals(previous.OwnerId, owner, StringComparison.OrdinalIgnoreCase))
					throw new InvalidOperationException("Reaction Id collision: " + id);
				replaced = previous?.ReactionSpell;
				if (replaced != null && !ReferenceEquals(replaced, def)) replaced.IsActive = false;
				sRules.RemoveAll(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
				sRules.Add(theRule);
			}
			if (replaced != null && !ReferenceEquals(replaced, def)) SpellSystem.RetireDefinitions(new[] { replaced });
			return theRule;
		}

		public static ReactionRule[] GetRules() { lock (sGate) return sRules.ToArray(); }
		public static int ClearRules() { lock (sGate) { int n = sRules.Count; sRules.Clear(); return n; } }

		/// <summary>把一次法术命中携带的标签作用于目标并判定反应；每个目标最多触发一次匹配（按规则注册序），同 tick 全局预算内。</summary>
		public static int ProcessSpellTags(object theBoard, SpellTarget theTarget, IEnumerable<string> theTags, int theTick, string theSkippedRulePrefix = "reaction:")
		{
			if (theBoard == null || !theTarget.IsValid || theTags == null || tDepth >= MaxReactionDepth) return 0;
			List<string> tags = theTags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim().ToLowerInvariant()).Distinct().ToList();
			if (tags.Count == 0) return 0;
			string targetKey = Targets.Key(theTarget);
			BoardReactionState state = sStates.GetOrCreateValue(theBoard);
			List<ReactionRule> execute = new List<ReactionRule>();
			lock (sGate)
			{
				TargetAura aura;
				if (!state.Auras.TryGetValue(targetKey, out aura)) { aura = new TargetAura(); state.Auras[targetKey] = aura; }
				foreach (string key in aura.Tags.Where(kv => kv.Value <= theTick).Select(kv => kv.Key).ToList()) aura.Tags.Remove(key);
				foreach (KeyValuePair<string,int> kv in aura.CooldownUntil.Where(kv => kv.Value <= theTick).ToList()) aura.CooldownUntil.Remove(kv.Key);
				if (state.BudgetTick != theTick) { state.BudgetTick = theTick; state.BudgetUsed = 0; }
				foreach (string incoming in tags)
				{
					ReactionRule matched = null;
					string consumedOther = null;
					foreach (ReactionRule rule in sRules.ToArray())
					{
						string other = null;
						if (string.Equals(rule.TagA, incoming, StringComparison.OrdinalIgnoreCase)) other = rule.TagB;
						else if (string.Equals(rule.TagB, incoming, StringComparison.OrdinalIgnoreCase)) other = rule.TagA;
						if (other == null || !aura.Tags.ContainsKey(other)) continue;
						int ready; if (aura.CooldownUntil.TryGetValue(rule.Id, out ready) && ready > theTick) continue;
						if (state.BudgetUsed >= MaxReactionsPerTickPerBoard) break;
						matched = rule; consumedOther = other; break;
					}
					if (matched == null) { aura.Tags[incoming] = theTick + Math.Max(1, TagLifetimeTicks); continue; }
					state.BudgetUsed++;
					aura.CooldownUntil[matched.Id] = theTick + Math.Max(0, matched.CooldownTicks);
					if (matched.Outcome == null || matched.Outcome.ConsumeTags) { aura.Tags.Remove(consumedOther); }
					else { aura.Tags[consumedOther] = theTick + Math.Max(1, TagLifetimeTicks); }
					execute.Add(matched);
				}
			}
			// 在锁外执行反应法术，避免锁内重入 Cast/事件；每个规则每个目标一次。
			foreach (ReactionRule rule in execute)
			{
				bool ok = false;
				tDepth++;
				try
				{
					SpellAimPoint aim = new SpellAimPoint { Valid = true, Row = theTarget.Row, Col = theTarget.Col, X = theTarget.X, Y = theTarget.Y };
					SpellCast rc;
					ok = SpellSystem.TryCast(theBoard, rule.ReactionSpell, new NullCaster(), aim, new SingleTargetSelector(theTarget), out rc);
				}
				catch (Exception ex) { SpellLogger.Warn("Reaction effect exception (" + rule.Id + "): " + ex.Message); }
				finally { tDepth--; }
				TotalReactionsTriggered++;
				Raise(new ReactionTriggeredEventArgs { Rule = rule, TargetKey = targetKey, Tick = theTick, Board = theBoard, Executed = ok });
			}
			return execute.Count;
		}

		/// <summary>直接对目标注入标签（脚本/测试/状态触发用），等价于一次命中的标签结算。</summary>
		public static int Trigger(object theBoard, SpellTarget theTarget, string theTag, int theTick) { return ProcessSpellTags(theBoard, theTarget, new string[] { theTag }, theTick); }
		public static int Trigger(object theBoard, SpellTarget theTarget, string[] theTags, int theTick) { return ProcessSpellTags(theBoard, theTarget, theTags, theTick); }
		public static void ClearBoard(object theBoard) { if (theBoard != null) sStates.Remove(theBoard); }
		public static string[] GetActiveTags(object theBoard, SpellTarget target, int tick)
		{
			BoardReactionState st; if (theBoard == null || !sStates.TryGetValue(theBoard, out st)) return new string[0];
			lock (sGate) { TargetAura aura; if (!st.Auras.TryGetValue(Targets.Key(target), out aura)) return new string[0]; return aura.Tags.Where(kv => kv.Value > tick).Select(kv => kv.Key).ToArray(); }
		}
		private static void Raise(ReactionTriggeredEventArgs args)
		{
			foreach (var slot in sTriggered.Snapshot()) { try { slot.Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("ReactionTriggered handler exception: " + ex.Message); } }
		}
	}
}
