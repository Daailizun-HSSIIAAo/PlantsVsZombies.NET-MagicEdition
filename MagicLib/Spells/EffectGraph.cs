using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lawn.Modding;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Spells
{
	/// <summary>效果图节点：Execute 访问图上下文（含棋盘/施法实例/变量/公式/Rng）。</summary>
	public abstract class EffectNode
	{
		public abstract string Op { get; }
		public abstract void Execute(EffectGraphContext ctx);
		public abstract JObject ToJson();
	}

	public sealed class EffectGraph
	{
		public readonly List<EffectNode> Nodes = new List<EffectNode>();
		/// <summary>加载时遇到但未注册的 effect op（由内容加载器写入严格报告，不静默回退）。</summary>
		public readonly List<string> UnknownOps = new List<string>();
		private static readonly HashSet<string> sKnownOps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "damage","heal","apply_status","applystatus","remove_status","removestatus","spawn","spawn_plant","place_obstacle","placeobstacle","remove_obstacle","removeobstacle","delay","condition","if","loop","repeat","for_each_target","foreach_target","each_target","random","emit_event","emitevent","play_vfx","playvfx","vfx","set_variable","setvar","zone","pulse","zone_pulse","add_sun","add_resource","gain_resource","add_mana","spend_resource","consume_resource","spend_mana","chain_damage","chain","absorb_projectiles","absorb","collect_coins","collectcoins","purify_obstacles","purifyobstacles","sun_rain","sunrain","curse","reflect_curse" };
		public EffectGraph() { }
		public EffectGraph(IEnumerable<EffectNode> theNodes) { if (theNodes != null) foreach (EffectNode n in theNodes) if (n != null) this.Nodes.Add(n); }
		public SpellEffect ToEffect() { return new GraphEffect(this); }
		public string ToJsonString() { return ToJson().ToString(Newtonsoft.Json.Formatting.None); }
		// 直接在原始 JSON 上检查，保留完整路径。解析器会跳过不认识的节点，解析后已无法区分遗漏与空分支。
		internal static bool ValidateJson(JToken token, List<string> errors)
		{
			int before = errors.Count;
			void CheckNode(JToken node)
			{
				if (!(node is JObject o)) { errors.Add(node.Path + ": effect node must be an object"); return; }
				string op = ((string)o["op"] ?? (string)o["type"] ?? string.Empty).Trim().ToLowerInvariant();
				if (!sKnownOps.Contains(op)) { errors.Add(node.Path + ": unknown effect op '" + op + "'"); return; }
				JToken target = o["target"] ?? o["at"] ?? o["query"];
				if (target?.Type == JTokenType.String && !target.ToString().TrimStart().StartsWith("{", StringComparison.Ordinal) &&
					!EffectGraphContext.IsKnownTargetName(target.ToString()))
					errors.Add(target.Path + ": unknown effect target '" + target + "'");
				switch (op)
				{
					case "if": case "condition":
						CheckList(o["then"] ?? o["next"] ?? o["children"]);
						CheckList(o["else"]);
						break;
					case "delay": case "loop": case "repeat":
						CheckList(o["next"] ?? o["children"] ?? o["nodes"]);
						break;
					case "for_each_target": case "foreach_target": case "each_target":
						CheckList(o["do"] ?? o["children"] ?? o["nodes"] ?? o["then"]);
						break;
					case "random":
						if ((o["branches"] ?? o["options"] ?? o["cases"]) is JArray branches)
							foreach (var branch in branches) CheckList(branch);
						else errors.Add(o.Path + ": random requires a branch array");
						break;
				}
			}
			void CheckList(JToken list)
			{
				if (list == null) return;
				if (list is JObject wrapper && (wrapper["op"] != null || wrapper["type"] != null))
				{ CheckNode(wrapper); return; }
				if (list is JObject group) list = group["nodes"] ?? group["next"] ?? group["children"] ?? group["effectGraph"] ?? group;
				if (list is JArray nodes) foreach (var child in nodes) CheckNode(child);
				else errors.Add(list.Path + ": effect node array required");
			}
			CheckList(token);
			return errors.Count == before;
		}
		public JArray ToJson() { JArray a = new JArray(); foreach (EffectNode n in this.Nodes) a.Add(n.ToJson()); return a; }
		public static EffectGraph FromJson(JToken token)
		{
			EffectGraph g = new EffectGraph();
			JArray arr = token as JArray;
			if (arr == null && token is JObject o)
			{
				if (o["op"] != null || o["type"] != null) arr = new JArray(o.DeepClone());
				else arr = (o["nodes"] ?? o["next"] ?? o["children"] ?? o["effectGraph"]) as JArray;
			}
			if (arr == null) return g;
			foreach (JToken t in arr)
			{
				JObject jo = t as JObject;
				string op = jo != null ? (((string)jo["op"] ?? (string)jo["type"] ?? string.Empty).Trim().ToLowerInvariant()) : string.Empty;
				if (jo != null && (op.Length == 0 || !sKnownOps.Contains(op))) { string bad = op.Length == 0 ? "(empty)" : op; if (!g.UnknownOps.Contains(bad)) g.UnknownOps.Add(bad); }
				EffectNode n = EffectNodeFactory.Parse(t); if (n != null) g.Nodes.Add(n);
			}
			return g;
		}
		/// <summary>加载期检查所有节点的 target/at 名称，未知名称由调用方报告，不在运行期静默回退到僵尸。</summary>
		public List<string> UnknownTargets()
		{
			List<string> bad = new List<string>();
			foreach (EffectNode n in this.Nodes)
			{
				string target = null;
				if (n is DamageNode) target = ((DamageNode)n).Target;
				else if (n is HealNode) target = ((HealNode)n).Target;
				else if (n is ApplyStatusNode) target = ((ApplyStatusNode)n).Target;
				else if (n is RemoveStatusNode) target = ((RemoveStatusNode)n).Target;
				else if (n is RemoveObstacleNode) target = ((RemoveObstacleNode)n).Target;
				else if (n is PlayVfxNode) target = ((PlayVfxNode)n).Target;
				if (target != null && !EffectGraphContext.IsKnownTargetName(target) && !bad.Contains(target, StringComparer.OrdinalIgnoreCase)) bad.Add(target);
			}
			return bad;
		}
	}

	internal static class FormulaEval
	{
		public static SpellFormulaContext Context(EffectGraphContext ctx)
		{
			SpellFormulaContext fc = new SpellFormulaContext { Spell = ctx.Spell, QueryResultCount = ctx.Spell != null && ctx.Spell.Cast != null ? ctx.Spell.Cast.Targets.Count : 0, HasQueryResultCount = true };
			foreach (KeyValuePair<string, float> kv in ctx.Variables) fc.Variables[kv.Key] = kv.Value;
			return fc;
		}
		public static float Float(string expr, EffectGraphContext ctx, float fallback = 0f)
		{
			if (string.IsNullOrWhiteSpace(expr)) return fallback;
			float v;
			if (float.TryParse(expr.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
			return SpellFormula.TryEvaluate(expr, Context(ctx), out v) ? v : fallback;
		}
		public static int Int(string expr, EffectGraphContext ctx, int fallback = 0) { return (int)Math.Round(Float(expr, ctx, fallback)); }
		public static bool Bool(string expr, EffectGraphContext ctx)
		{
			if (string.IsNullOrWhiteSpace(expr)) return false;
			string s = expr.Trim().ToLowerInvariant();
			if (s == "true" || s == "1") return true;
			if (s == "false" || s == "0") return false;
			return Float(expr, ctx, 0f) != 0f;
		}
		public static string Text(JToken t, string def = null, string key = null)
		{
			if (t == null) return def;
			if (t is JObject && key != null) { JToken v = ((JObject)t)[key]; return v != null && v.Type != JTokenType.Null ? v.ToString() : def; }
			return t.Type == JTokenType.Null ? def : t.ToString().Trim('\"', '\'');
		}
		public static string NumOrExpr(JToken t, string def = null)
		{
			if (t == null || t.Type == JTokenType.Null) return def;
			if (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) return Convert.ToString(((JValue)t).Value, CultureInfo.InvariantCulture);
			return t.ToString();
		}
	}

	public sealed class EffectGraphContext
	{
		public SpellContext Spell;
		public Dictionary<string, float> Variables = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
		internal List<SpellEffect> Stateful = new List<SpellEffect>();
		public SpellBoard Board { get { return this.Spell != null ? this.Spell.Board : null; } }
		public SpellCast Cast { get { return this.Spell != null ? this.Spell.Cast : null; } }
		public Random Rng { get { return this.Spell != null ? this.Spell.Rng : new Random(0); } }
		public float Eval(string expr, float fallback = 0f) { return FormulaEval.Float(expr, this, fallback); }
		private readonly List<string> mTargetKeys = new List<string>();
		private SpellTarget? mBoundTarget;

		// 只保存目标变量，循环体修改的其他局部变量仍然对外层可见。
		internal readonly struct TargetScope : IDisposable
		{
			private readonly EffectGraphContext context;
			private readonly SpellTarget? previous;
			private readonly KeyValuePair<string, float>[] values;

			internal TargetScope(EffectGraphContext ctx, SpellTarget target)
			{
				context = ctx;
				previous = ctx.mBoundTarget;
				values = previous.HasValue
					? ctx.mTargetKeys.Select(k => new KeyValuePair<string, float>(k, ctx.Variables[k])).ToArray()
					: null;
				ctx.BindTarget(target);
			}
			public void Dispose()
			{
				context.ClearTarget();
				context.mBoundTarget = previous;
				if (values == null) return;
				foreach (var kv in values)
				{
					context.Variables[kv.Key] = kv.Value;
					context.mTargetKeys.Add(kv.Key);
				}
			}
		}
		/// <summary>逐目标公式：把 target.health/maxHealth/healthPercent/friendly/hostile/faction/x/y/row/col/sunValue/tag.* 写入公式变量。</summary>
		public void BindTarget(SpellTarget t)
		{
			this.ClearTarget();
			mBoundTarget = t;
			if (!t.IsValid) return;
			Action<string, float> set = delegate(string k, float v) { this.Variables[k] = v; if (!this.mTargetKeys.Contains(k)) this.mTargetKeys.Add(k); };
			set("target.health", t.Health); set("target.maxHealth", t.MaxHealth);
			set("target.healthPercent", t.Health >= 0 && t.MaxHealth > 0 ? (float)t.Health / t.MaxHealth : 0f);
			set("target.hpPct", t.Health >= 0 && t.MaxHealth > 0 ? (float)t.Health / t.MaxHealth : 0f);
			set("target.friendly", t.IsFriendly ? 1f : 0f); set("target.hostile", t.IsHostile ? 1f : 0f);
			set("target.faction", t.IsFriendly ? 0f : (t.IsHostile ? 1f : 2f));
			set("target.x", t.X); set("target.y", t.Y); set("target.row", t.Row); set("target.col", t.Col);
			set("target.sunValue", t.Coin != null ? t.Coin.SunValue : 0f);
			List<string> tags = MagicEdition.Spells.Targets.DescribeTags(t);
			set("target.tagCount", tags.Count);
			foreach (string tag in tags) { string key = "target.tag." + new string(tag.Select(ch => char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '_').ToArray()); set(key, 1f); }
		}
		public void ClearTarget()
		{
			mBoundTarget = null;
			for (int i = 0; i < this.mTargetKeys.Count; i++) this.Variables.Remove(this.mTargetKeys[i]);
			this.mTargetKeys.Clear();
		}
		public float EvalForTarget(string expr, SpellTarget target, float fallback = 0f)
		{
			using (new TargetScope(this, target)) return this.Eval(expr, fallback);
		}
		public SpellTarget[] Targets(string name)
		{
			List<SpellTarget> list = new List<SpellTarget>();
			if (this.Board == null) return list.ToArray();
			string t = (name ?? "target").Trim().ToLowerInvariant();
			// 缺省目标跟随循环，显式 query_result / targets 仍可读取原始目标集。
			if ((t == "target" || t.Length == 0) && mBoundTarget.HasValue)
				return mBoundTarget.Value.IsValid ? new[] { mBoundTarget.Value } : Array.Empty<SpellTarget>();
			switch (t)
			{
				case "query_result": case "targets": case "target": case "":
					if (this.Cast != null) list.AddRange(this.Cast.Targets.Where(x => x.IsValid)); break;
				case "self": case "caster": case "casters":
					if (this.Cast != null) foreach (SpellCaster c in this.Cast.Casters) if (c != null) foreach (SpellTarget e in c.Entities) if (e.IsValid) list.Add(e); break;
				case "all_zombies": case "zombies": list.AddRange(this.Board.GetZombies()); break;
				case "all_plants": case "plants": list.AddRange(this.Board.GetPlants()); break;
				case "all_coins": case "coins": list.AddRange(this.Board.GetCoins()); break;
				case "all_grid_items": case "grid_items": case "obstacles": list.AddRange(this.Board.GetGridItems()); break;
				case "projectiles": list.AddRange(this.Board.GetProjectiles()); break;
				case "all": list.AddRange(this.Board.GetAllTargets()); break;
				case "nearest_hostile":
				{
					float cx = this.Cast != null && this.Cast.Aim.Valid ? this.Cast.Aim.X : 0f, cy = this.Cast != null && this.Cast.Aim.Valid ? this.Cast.Aim.Y : 0f;
					SpellFaction casterSide = SpellFaction.Plant;
					if (this.Cast != null) foreach (SpellCaster c in this.Cast.Casters) { if (c == null) continue; try { if (c.Faction == SpellFaction.Zombie) casterSide = SpellFaction.Zombie; } catch { } foreach (SpellTarget e in c.Entities) if (e.IsValid) { cx = e.X; cy = e.Y; break; } }
					SpellTarget nearest = default(SpellTarget); float best = float.MaxValue;
					// 施法者为僵尸侧时“最近敌人”是植物；植物/玩家/环境侧仍是僵尸。
					IEnumerable<SpellTarget> candidates = casterSide == SpellFaction.Zombie ? (IEnumerable<SpellTarget>)this.Board.GetPlants() : this.Board.GetZombies();
					foreach (SpellTarget z in candidates) { if (!z.IsValid) continue; float dx = z.X - cx, dy = z.Y - cy; float d = dx * dx + dy * dy; if (d < best) { best = d; nearest = z; } }
					if (nearest.IsValid) list.Add(nearest);
					break;
				}
				default:
					{
						SpellEntityKind? kind = ParseKind(t);
						if (kind.HasValue) list.AddRange(EntityQuery.OfKind(kind.Value).Resolve(this.Board, this.Cast));
						else SpellLogger.Warn("Unknown effect target name '" + t + "' (not falling back to zombies)");
						break;
					}
			}
			return list.ToArray();
		}
		private static SpellEntityKind? ParseKind(string t) { return SpellQuery.ParseKind(new JValue(t)); }
		public static bool IsKnownTargetName(string name)
		{
			string t = (name ?? "query_result").Trim().ToLowerInvariant();
			switch (t)
			{
				case "query_result": case "targets": case "target": case "": case "self": case "caster": case "casters":
				case "all_zombies": case "zombies": case "all_plants": case "plants": case "all_coins": case "coins":
				case "all_grid_items": case "grid_items": case "obstacles": case "projectiles": case "all": case "nearest_hostile": case "aim":
					return true;
				default: return ParseKind(t).HasValue;
			}
		}
	}

	/// <summary>把效果图编译为普通 SpellEffect，兼容生命周期钩子与代码定义轨。</summary>
	public sealed class GraphEffect : SpellEffect
	{
		public readonly EffectGraph Graph;
		public bool TriggerMode;
		private readonly long mId = System.Threading.Interlocked.Increment(ref sNextId);
		private static long sNextId;
		public GraphEffect(EffectGraph theGraph) { this.Graph = theGraph ?? new EffectGraph(); }
		public GraphEffect(EffectGraph theGraph, bool theTriggerMode) { this.Graph = theGraph ?? new EffectGraph(); this.TriggerMode = theTriggerMode; }
		private string StateKey { get { return "__graph_state_" + this.mId; } }
		private List<SpellEffect> GetState(SpellCast cast)
		{
			if (cast == null) return null;
			object v; return cast.Variables.TryGetValue(this.StateKey, out v) ? v as List<SpellEffect> : null;
		}
		private EffectGraphContext NewContext(SpellContext ctx)
		{
			EffectGraphContext gc = new EffectGraphContext { Spell = ctx };
			if (ctx.Cast != null)
			{
				foreach (KeyValuePair<string, object> kv in ctx.Cast.Variables)
				{
					if (kv.Value is int) gc.Variables[kv.Key] = (int)kv.Value;
					else if (kv.Value is float) gc.Variables[kv.Key] = (float)kv.Value;
					else if (kv.Value is double) gc.Variables[kv.Key] = (float)(double)kv.Value;
				}
				if (ctx.Cast.Variables.TryGetValue("cost.health.paid", out object hp) && hp is int) gc.Variables["paid_health"] = (int)hp;
				if (ctx.Cast.Variables.TryGetValue("cost.sun.paid", out object sp) && sp is int) gc.Variables["paid_sun"] = (int)sp;
			}
			return gc;
		}
		private void RunNodes(EffectGraphContext gc)
		{
			for (int i = 0; i < this.Graph.Nodes.Count; i++)
			{
				try { this.Graph.Nodes[i].Execute(gc); }
				catch (Exception ex) { SpellLogger.Warn("EffectGraph node " + this.Graph.Nodes[i].Op + " exception isolated: " + ex.Message); }
			}
		}
		public override bool Validate(SpellContext ctx)
		{
			if (ctx == null || this.Graph == null) return false;
			for (int i = 0; i < this.Graph.Nodes.Count; i++)
			{
				PlaceObstacleNode place = this.Graph.Nodes[i] as PlaceObstacleNode;
				if (place == null) continue;
				if (ctx.Cast == null || !ctx.Cast.Aim.Valid) return false;
				int row = ctx.Cast.Aim.Row, col = ctx.Cast.Aim.Col;
				string k = (place.Kind ?? string.Empty).Trim();
				if (string.Equals(k, "gravestone", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "grave", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "tombstone", StringComparison.OrdinalIgnoreCase))
				{
					if (!ModNativeWorldApi.CanAddGraveStoneAt(ctx.Board.BoardObject, row, col)) return false;
				}
				else if (string.Equals(k, "ladder", StringComparison.OrdinalIgnoreCase))
				{
					if (!ModNativeWorldApi.CanAddLadderAt(ctx.Board.BoardObject, row, col)) return false;
				}
				else if (string.Equals(k, "crater", StringComparison.OrdinalIgnoreCase))
				{
					if (!ModNativeWorldApi.CanAddCraterAt(ctx.Board.BoardObject, row, col)) return false;
				}
				else if (!ctx.Board.CanPlaceObstacleAt(row, col)) return false;
			}
			return true;
		}
		public override void Apply(SpellContext ctx)
		{
			if (this.Graph == null || this.TriggerMode) return;
			EffectGraphContext gc = this.NewContext(ctx);
			this.RunNodes(gc);
			if (gc.Stateful.Count > 0 && ctx.Cast != null) ctx.Cast.Variables[this.StateKey] = gc.Stateful;
		}
		internal override void OnRestore(SpellContext ctx)
		{
			if (Graph == null || ctx.Cast == null || TriggerMode || GetState(ctx.Cast) != null) return;
			var vars = ctx.Cast.Variables;
			CurseEffect curse;
			if (vars.TryGetValue("curse.amplify", out var a) && a is float amplify &&
				vars.TryGetValue("curse.reflect", out var r) && r is float reflect &&
				vars.TryGetValue("curse.radius", out var d) && d is float radius)
				curse = new CurseEffect { Amplify = amplify, ReflectRatio = reflect, ReflectRadius = radius };
			else
			{
				// 旧档没有快照参数。仅恢复无条件的顶层订阅，不执行图或重新判定分支。
				var node = Graph.Nodes.OfType<CurseNode>().FirstOrDefault();
				if (node == null) return;
				curse = node.Create(NewContext(ctx));
			}
			curse.OnRestore(ctx);
			vars[StateKey] = new List<SpellEffect> { curse };
		}
		public override void OnChargeStart(SpellContext ctx)
		{
			// 触发式在布防阶段（OnChargeStart）只登记触发器，不执行效果节点；真正命中时由 OnFire 执行。
			if (this.TriggerMode) return;
		}
		public override void OnFire(SpellContext ctx, object theTrigger)
		{
			if (!this.TriggerMode) return;
			EffectGraphContext gc = this.NewContext(ctx);
			List<SpellEffect> existing = this.GetState(ctx.Cast);
			if (existing != null && existing.Count > 0) gc.Stateful.AddRange(existing);
			this.RunNodes(gc);
			if (gc.Stateful.Count > 0 && ctx.Cast != null) ctx.Cast.Variables[this.StateKey] = gc.Stateful;
		}
		public override void OnTick(SpellContext ctx)
		{
			List<SpellEffect> state = this.GetState(ctx.Cast);
			if (state != null && state.Count > 0)
			{
				for (int i = 0; i < state.Count; i++) { try { state[i].OnTick(ctx); } catch (Exception ex) { SpellLogger.Warn("Stateful graph tick exception: " + ex.Message); } }
				return;
			}
			if (this.TriggerMode) return;
			if (this.Graph == null) return;
			this.RunNodes(this.NewContext(ctx));
		}
		public override void OnExpire(SpellContext ctx)
		{
			List<SpellEffect> state = this.GetState(ctx.Cast);
			if (state == null) return;
			for (int i = 0; i < state.Count; i++) { try { state[i].OnExpire(ctx); } catch { } }
			if (ctx.Cast != null) ctx.Cast.Variables.Remove(this.StateKey);
		}
		public override void OnRemove(SpellContext ctx)
		{
			List<SpellEffect> state = this.GetState(ctx.Cast);
			if (state == null) return;
			for (int i = 0; i < state.Count; i++) { try { state[i].OnRemove(ctx); } catch { } }
			if (ctx.Cast != null) ctx.Cast.Variables.Remove(this.StateKey);
		}
		public override void OnInterrupt(SpellContext ctx)
		{
			List<SpellEffect> state = this.GetState(ctx.Cast);
			if (state == null) return;
			for (int i = 0; i < state.Count; i++) { try { state[i].OnInterrupt(ctx); } catch { } }
			if (ctx.Cast != null) ctx.Cast.Variables.Remove(this.StateKey);
		}
	}

	internal static class EffectNodeFactory
	{
		public static EffectNode Parse(JToken token)
		{
			JObject o = token as JObject;
			if (o == null) return null;
			string op = ((string)o["op"] ?? (string)o["type"] ?? string.Empty).Trim().ToLowerInvariant();
			switch (op)
			{
				case "damage": return DamageNode.From(o);
				case "heal": return HealNode.From(o);
				case "apply_status": case "applystatus": return ApplyStatusNode.From(o);
				case "remove_status": case "removestatus": return RemoveStatusNode.From(o);
				case "spawn": return SpawnNode.From(o);
				case "spawn_plant": return SpawnPlantNode.From(o);
				case "place_obstacle": case "placeobstacle": return PlaceObstacleNode.From(o);
				case "remove_obstacle": case "removeobstacle": return RemoveObstacleNode.From(o);
				case "delay": return DelayNode.From(o);
				case "condition": case "if": return ConditionNode.From(o);
				case "loop": case "repeat": return LoopNode.From(o);
				case "for_each_target": case "foreach_target": case "each_target": return ForEachTargetNode.From(o);
				case "random": return RandomNode.From(o);
				case "emit_event": case "emitevent": return EmitEventNode.From(o);
				case "play_vfx": case "playvfx": case "vfx": return PlayVfxNode.From(o);
				case "set_variable": case "setvar": return SetVariableNode.From(o);
				case "zone": case "pulse": case "zone_pulse": return ZoneNode.From(o);
				case "add_sun": return AddSunNode.From(o);
				case "add_resource": case "gain_resource": case "add_mana": return AddResourceNode.From(o);
				case "spend_resource": case "consume_resource": case "spend_mana": return SpendResourceNode.From(o);
				case "chain_damage": case "chain": return ChainDamageNode.From(o);
				case "absorb_projectiles": case "absorb": return AbsorbProjectilesNode.From(o);
				case "collect_coins": case "collectcoins": return CollectCoinsNode.From(o);
				case "purify_obstacles": case "purifyobstacles": return PurifyObstaclesNode.From(o);
				case "sun_rain": case "sunrain": return SunRainNode.From(o);
				case "curse": case "reflect_curse": return CurseNode.From(o);
				default: SpellLogger.Warn("EffectGraph unknown op skipped: " + op); return null;
			}
		}
		public static List<EffectNode> ParseList(JToken token)
		{
			List<EffectNode> list = new List<EffectNode>();
			JArray arr = token as JArray;
			if (arr == null && token is JObject)
			{
				JObject o = (JObject)token;
				if (o["op"] != null || o["type"] != null) { EffectNode n = Parse(o); if (n != null) list.Add(n); return list; }
				arr = (o["nodes"] ?? o["next"] ?? o["children"] ?? o["effectGraph"]) as JArray;
			}
			if (arr != null) foreach (JToken t in arr) { EffectNode n = Parse(t); if (n != null) list.Add(n); }
			return list;
		}
		public static JObject Base(string op) { return new JObject { ["op"] = op }; }
	}

	/// <summary>节点 target 既可为旧字符串名，也可为内嵌 SpellQuery JSON 对象（如 {"type":"zombie","withinRadiusOf":{"ref":"aim","r":130}}）。</summary>
	internal static class TargetSpec
	{
		public static void Parse(JObject o, out string target, out SpellQuery query)
		{
			JToken tok = o["target"] ?? o["query"];
			query = null; target = "target";
			if (tok == null || tok.Type == JTokenType.Null) return;
			if (tok is JObject) { query = SpellQuery.FromJson(tok); return; }
			string s = tok.ToString().Trim();
			if (s.StartsWith("{", StringComparison.Ordinal)) { query = SpellQuery.FromJson(JToken.Parse(s)); return; }
			target = s;
		}
		public static SpellTarget[] Resolve(EffectGraphContext ctx, string target, SpellQuery query)
		{
			if (query != null && ctx.Board != null) return query.Resolve(ctx.Board, ctx.Cast).Where(t => t.IsValid).ToArray();
			return ctx.Targets(target);
		}
		public static void Write(JObject o, string target, SpellQuery query)
		{
			if (query != null) o["target"] = query.ToJson(); else o["target"] = target ?? "query_result";
		}
	}

	public sealed class DamageNode : EffectNode
	{
		public string Amount = "10";
		public string Target = "target";
		public SpellQuery Query;
		public bool PerTarget = true;
		public override string Op { get { return "damage"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			SpellTarget[] targets = TargetSpec.Resolve(ctx, this.Target, this.Query);
			if (this.PerTarget)
			{
				float pow = EffectMath.Power(ctx.Spell);
				for (int i = 0; i < targets.Length; i++)
				{
					SpellTarget t = targets[i]; if (!t.IsValid || !t.CanDamage) continue;
					float perRaw = ctx.EvalForTarget(this.Amount, t, 0f);
					int dmg = Math.Max(0, (int)Math.Round(perRaw * pow));
					if (dmg > 0) t.Damage(dmg, ctx.Cast);
				}
				return;
			}
			float raw = ctx.Eval(this.Amount, 0f);
			int onceAmount = Math.Max(0, (int)Math.Round(raw * EffectMath.Power(ctx.Spell)));
			for (int i = 0; i < targets.Length; i++) { SpellTarget t = targets[i]; if (t.IsValid && t.CanDamage) t.Damage(onceAmount, ctx.Cast); }
		}
		public static DamageNode From(JObject o)
		{
			DamageNode n = new DamageNode(); n.Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["value"], "10"); TargetSpec.Parse(o, out n.Target, out n.Query); n.PerTarget = (bool?)o["perTarget"] ?? true; return n;
		}
		public override JObject ToJson() { JObject o = new JObject { ["op"] = "damage", ["amount"] = this.Amount }; TargetSpec.Write(o, this.Target, this.Query); o["perTarget"] = this.PerTarget; return o; }
	}

	public sealed class HealNode : EffectNode
	{
		public string Amount = "10";
		public string Target = "target";
		public SpellQuery Query;
		public bool PerTarget = true;
		public override string Op { get { return "heal"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			SpellTarget[] targets = TargetSpec.Resolve(ctx, this.Target, this.Query);
			if (this.PerTarget)
			{
				float pow = EffectMath.Power(ctx.Spell);
				for (int i = 0; i < targets.Length; i++)
				{
					SpellTarget t = targets[i]; if (!t.IsValid || !t.CanHeal) continue;
					int perHeal = Math.Max(0, (int)Math.Round(ctx.EvalForTarget(this.Amount, t, 0f) * pow));
					if (perHeal > 0) t.Heal(perHeal);
				}
				return;
			}
			int onceHeal = Math.Max(0, (int)Math.Round(ctx.Eval(this.Amount, 0f) * EffectMath.Power(ctx.Spell)));
			for (int i = 0; i < targets.Length; i++) { SpellTarget t = targets[i]; if (t.IsValid && t.CanHeal) t.Heal(onceHeal); }
		}
		public static HealNode From(JObject o) { HealNode n = new HealNode(); n.Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["value"], "10"); TargetSpec.Parse(o, out n.Target, out n.Query); n.PerTarget = (bool?)o["perTarget"] ?? true; return n; }
		public override JObject ToJson() { JObject o = new JObject { ["op"] = "heal", ["amount"] = this.Amount }; TargetSpec.Write(o, this.Target, this.Query); o["perTarget"] = this.PerTarget; return o; }
	}

	public sealed class ApplyStatusNode : EffectNode
	{
		public string StatusId = string.Empty;
		public string DurationTicks = "-1";
		public string Stacks = "1";
		public string Target = "target";
		public SpellQuery Query;
		public override string Op { get { return "apply_status"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (string.IsNullOrEmpty(this.StatusId)) return;
			int ticks = FormulaEval.Int(this.DurationTicks, ctx, -1);
			int stacks = Math.Max(1, FormulaEval.Int(this.Stacks, ctx, 1));
			foreach (SpellTarget t in TargetSpec.Resolve(ctx, this.Target, this.Query)) if (t.IsValid && t.CanStatus) t.ApplyStatus(this.StatusId, ticks, stacks, ctx.Cast);
		}
		public static ApplyStatusNode From(JObject o)
		{
			ApplyStatusNode n = new ApplyStatusNode(); n.StatusId = (string)o["statusId"] ?? (string)o["id"] ?? string.Empty;
			n.DurationTicks = FormulaEval.NumOrExpr(o["durationTicks"] ?? o["ticks"] ?? o["duration"], "-1"); n.Stacks = FormulaEval.NumOrExpr(o["stacks"] ?? o["stack"], "1"); TargetSpec.Parse(o, out n.Target, out n.Query); return n;
		}
		public override JObject ToJson() { JObject o = new JObject { ["op"] = "apply_status", ["statusId"] = this.StatusId, ["durationTicks"] = this.DurationTicks, ["stacks"] = this.Stacks }; TargetSpec.Write(o, this.Target, this.Query); return o; }
	}

	public sealed class RemoveStatusNode : EffectNode
	{
		public string StatusId = string.Empty;
		public string Target = "target";
		public override string Op { get { return "remove_status"; } }
		public override void Execute(EffectGraphContext ctx) { foreach (SpellTarget t in ctx.Targets(this.Target)) if (t.IsValid) t.RemoveStatus(this.StatusId); }
		public static RemoveStatusNode From(JObject o) { return new RemoveStatusNode { StatusId = (string)o["statusId"] ?? (string)o["id"] ?? string.Empty, Target = (string)o["target"] ?? "target" }; }
		public override JObject ToJson() { return new JObject { ["op"] = "remove_status", ["statusId"] = this.StatusId, ["target"] = this.Target }; }
	}

	public sealed class SpawnNode : EffectNode
	{
		public string ArchetypeId = string.Empty;
		public string Count = "1";
		public string Row = "-1";
		public string PixelX = "-1";
		public override string Op { get { return "spawn"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			int arch = ModContentRegistry.GetZombieArchetypeId(this.ArchetypeId);
			if (arch <= 0) { SpellLogger.Warn("SpawnNode archetype not registered: " + this.ArchetypeId); return; }
			int count = Math.Max(1, Math.Min(100, FormulaEval.Int(this.Count, ctx, 1)));
			int row = FormulaEval.Int(this.Row, ctx, -1); if (row < 0 && ctx.Cast != null && ctx.Cast.Aim.Valid) row = ctx.Cast.Aim.Row; if (row < 0) row = 0;
			// PixelX 配置为设计像素；Aim.X / GridToPixelX 为逻辑虚拟屏坐标，SpawnZombieAt 接收设计像素 X。
			int px = FormulaEval.Int(this.PixelX, ctx, -1);
			if (px < 0 && ctx.Cast != null && ctx.Cast.Aim.Valid) px = (int)Math.Round(ModNativeWorldApi.ScreenToDesignX(ctx.Board.BoardObject, ctx.Cast.Aim.X));
			if (px < 0 && ctx.Board != null) px = ModNativeWorldApi.GridToDesignX(ctx.Board.BoardObject, 0, row);
			for (int i = 0; i < count; i++) ModContentRegistry.SpawnZombieAt(ctx.Board.BoardObject, row, px, arch);
		}
		public static SpawnNode From(JObject o)
		{
			SpawnNode n = new SpawnNode(); n.ArchetypeId = (string)o["archetypeId"] ?? (string)o["id"] ?? string.Empty;
			n.Count = FormulaEval.NumOrExpr(o["count"], "1"); n.Row = FormulaEval.NumOrExpr(o["row"], "-1"); n.PixelX = FormulaEval.NumOrExpr(o["pixelX"] ?? o["x"], "-1"); return n;
		}
		public override JObject ToJson() { return new JObject { ["op"] = "spawn", ["archetypeId"] = this.ArchetypeId, ["count"] = this.Count, ["row"] = this.Row, ["pixelX"] = this.PixelX }; }
	}

	/// <summary>在指定格位种下已注册植物（原版或 MOD 自定义种子类型）。</summary>
	public sealed class SpawnPlantNode : EffectNode
	{
		public string PlantId = string.Empty;
		public string Row = "-1", Col = "-1";
		public override string Op { get { return "spawn_plant"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board == null || ctx.Cast == null || string.IsNullOrEmpty(this.PlantId)) return;
			int seed = ModContentRegistry.GetPlantSeedTypeById(this.PlantId);
			if (seed < 0 && this.PlantId.IndexOf(':') < 0 && ctx.Cast.Definition != null && !string.IsNullOrEmpty(ctx.Cast.Definition.OwnerId)) seed = ModContentRegistry.GetPlantSeedTypeById(ctx.Cast.Definition.OwnerId + ":" + this.PlantId);
			if (seed < 0) { SpellLogger.Warn("SpawnPlantNode unknown plant id: " + this.PlantId); return; }
			int row = FormulaEval.Int(this.Row, ctx, -1), col = FormulaEval.Int(this.Col, ctx, -1);
			if (row < 0 && ctx.Cast.Aim.Valid) row = ctx.Cast.Aim.Row; if (col < 0 && ctx.Cast.Aim.Valid) col = ctx.Cast.Aim.Col;
			if (row < 0 || col < 0) return;
			ModContentRegistry.PlacePlant(ctx.Board.BoardObject, seed, row, col);
		}
		public static SpawnPlantNode From(JObject o) { return new SpawnPlantNode { PlantId = (string)o["plantId"] ?? (string)o["id"] ?? (string)o["seedType"] ?? string.Empty, Row = FormulaEval.NumOrExpr(o["row"], "-1"), Col = FormulaEval.NumOrExpr(o["col"] ?? o["column"], "-1") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "spawn_plant", ["plantId"] = this.PlantId, ["row"] = this.Row, ["col"] = this.Col }; }
	}

	public sealed class PlaceObstacleNode : EffectNode
	{
		public string Kind = "gravestone";
		public string Row = "-1";
		public string Col = "-1";
		public override string Op { get { return "place_obstacle"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board == null || ctx.Cast == null) return;
			int row = FormulaEval.Int(this.Row, ctx, -1), col = FormulaEval.Int(this.Col, ctx, -1);
			if (row < 0) row = ctx.Cast.Aim.Row; if (col < 0) col = ctx.Cast.Aim.Col;
			string k = (this.Kind ?? string.Empty).Trim().ToLowerInvariant();
			if (k == "gravestone" || k == "grave" || k == "tombstone") ctx.Board.PlaceObstacle(row, col, ObstacleKind.GraveStone);
			else if (k == "crater") ctx.Board.PlaceObstacle(row, col, ObstacleKind.Crater);
			else if (k == "ladder") ctx.Board.PlaceObstacle(row, col, ObstacleKind.Ladder);
			else ctx.Board.PlaceCustomObstacle(row, col, this.Kind);
		}
		public static PlaceObstacleNode From(JObject o) { return new PlaceObstacleNode { Kind = (string)o["kind"] ?? (string)o["id"] ?? "gravestone", Row = FormulaEval.NumOrExpr(o["row"], "-1"), Col = FormulaEval.NumOrExpr(o["col"], "-1") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "place_obstacle", ["kind"] = this.Kind, ["row"] = this.Row, ["col"] = this.Col }; }
	}

	public sealed class RemoveObstacleNode : EffectNode
	{
		public string Radius = "0";
		public bool AtAim = true;
		public string Target = "target";
		public override string Op { get { return "remove_obstacle"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board == null) return;
			float r = ctx.Eval(this.Radius, 0f);
			if (r > 0f && ctx.Cast != null && ctx.Cast.Aim.Valid)
			{
				SpellAimPoint aim = ctx.Board.NormalizeAim(ctx.Cast.Aim);
				foreach (SpellTarget t in new AreaSelector(SpellAreaShape.Circle, r).Resolve(ctx.Board.BoardObject, ctx.Cast)) if (t.Kind == SpellEntityKind.GridItem && t.IsValid) t.Kill(ctx.Cast);
			}
			else if (this.AtAim && ctx.Cast != null && ctx.Cast.Aim.Valid) ctx.Board.RemoveObstacle(ctx.Cast.Aim.Row, ctx.Cast.Aim.Col);
			else foreach (SpellTarget t in ctx.Targets(this.Target)) if (t.IsValid && t.Kind == SpellEntityKind.GridItem) t.Kill(ctx.Cast);
		}
		public static RemoveObstacleNode From(JObject o) { return new RemoveObstacleNode { Radius = FormulaEval.NumOrExpr(o["radius"] ?? o["r"], "0"), AtAim = (bool?)o["atAim"] ?? true, Target = (string)o["target"] ?? "target" }; }
		public override JObject ToJson() { return new JObject { ["op"] = "remove_obstacle", ["radius"] = this.Radius, ["atAim"] = this.AtAim, ["target"] = this.Target }; }
	}

	public sealed class DelayNode : EffectNode
	{
		public string Ticks = "20";
		public List<EffectNode> Children = new List<EffectNode>();
		public override string Op { get { return "delay"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Spell == null) return;
			int ticks = Math.Max(0, FormulaEval.Int(this.Ticks, ctx, 0));
			EffectGraph g = new EffectGraph(this.Children);
			if (ticks == 0) g.ToEffect().Apply(ctx.Spell);
			else SpellSystem.ScheduleEffect(ctx.Spell, ticks, g.ToEffect());
		}
		public static DelayNode From(JObject o)
		{
			DelayNode n = new DelayNode(); n.Ticks = FormulaEval.NumOrExpr(o["ticks"] ?? o["delayTicks"] ?? o["delay"], "20");
			n.Children = EffectNodeFactory.ParseList(o["next"] ?? o["children"] ?? o["nodes"]); return n;
		}
		public override JObject ToJson() { JArray a = new JArray(); foreach (EffectNode n in this.Children) a.Add(n.ToJson()); return new JObject { ["op"] = "delay", ["ticks"] = this.Ticks, ["next"] = a }; }
	}

	public sealed class ConditionNode : EffectNode
	{
		public string Condition = "0";
		public List<EffectNode> ThenNodes = new List<EffectNode>();
		public List<EffectNode> ElseNodes = new List<EffectNode>();
		public override string Op { get { return "condition"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			bool ok = FormulaEval.Bool(this.Condition, ctx);
			// 在原上下文执行分支，保留 for_each_target 写入的 target.*、循环 index 与其他变量。
			EffectiveChildren.Run(ok ? this.ThenNodes : this.ElseNodes, ctx);
		}
		public static ConditionNode From(JObject o)
		{
			ConditionNode n = new ConditionNode(); n.Condition = FormulaEval.NumOrExpr(o["condition"] ?? o["when"] ?? o["expr"], "0");
			n.ThenNodes = EffectNodeFactory.ParseList(o["then"] ?? o["next"] ?? o["children"]); n.ElseNodes = EffectNodeFactory.ParseList(o["else"]); return n;
		}
		public override JObject ToJson()
		{
			JArray a = new JArray(); foreach (EffectNode n in this.ThenNodes) a.Add(n.ToJson());
			JArray b = new JArray(); foreach (EffectNode n in this.ElseNodes) b.Add(n.ToJson());
			return new JObject { ["op"] = "condition", ["condition"] = this.Condition, ["then"] = a, ["else"] = b };
		}
	}

	/// <summary>逐目标执行子节点：循环内可通过 target.health/target.maxHealth/target.healthPercent/target.friendly/target.hostile/target.faction/target.tag.* 等公式变量按单个目标计算。</summary>
	public sealed class ForEachTargetNode : EffectNode
	{
		public string Target = "target";
		public SpellQuery Query;
		public List<EffectNode> Children = new List<EffectNode>();
		public override string Op { get { return "for_each_target"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			SpellTarget[] targets = TargetSpec.Resolve(ctx, this.Target, this.Query);
			for (int i = 0; i < targets.Length; i++)
			{
				SpellTarget t = targets[i]; if (!t.IsValid) continue;
				using (new EffectGraphContext.TargetScope(ctx, t))
					EffectiveChildren.Run(Children, ctx);
			}
		}
		public static ForEachTargetNode From(JObject o) { ForEachTargetNode n = new ForEachTargetNode(); TargetSpec.Parse(o, out n.Target, out n.Query); n.Children = EffectNodeFactory.ParseList(o["do"] ?? o["children"] ?? o["nodes"] ?? o["then"]); return n; }
		public override JObject ToJson() { JArray a = new JArray(); foreach (EffectNode n in this.Children) a.Add(n.ToJson()); JObject o = new JObject { ["op"] = "for_each_target" }; TargetSpec.Write(o, this.Target, this.Query); o["do"] = a; return o; }
	}

	public sealed class LoopNode : EffectNode
	{
		public string Count = "3";
		public List<EffectNode> Children = new List<EffectNode>();
		public override string Op { get { return "loop"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			int count = Math.Max(0, Math.Min(1000, FormulaEval.Int(this.Count, ctx, 0)));
			for (int i = 0; i < count; i++)
			{
				ctx.Variables["index"] = i;
				EffectiveChildren.Run(this.Children, ctx);
			}
		}
		public static LoopNode From(JObject o) { LoopNode n = new LoopNode(); n.Count = FormulaEval.NumOrExpr(o["count"] ?? o["times"] ?? o["n"], "1"); n.Children = EffectNodeFactory.ParseList(o["next"] ?? o["children"] ?? o["nodes"]); return n; }
		public override JObject ToJson() { JArray a = new JArray(); foreach (EffectNode n in this.Children) a.Add(n.ToJson()); return new JObject { ["op"] = "loop", ["count"] = this.Count, ["next"] = a }; }
	}

	public sealed class RandomNode : EffectNode
	{
		public List<List<EffectNode>> Branches = new List<List<EffectNode>>();
		public override string Op { get { return "random"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (this.Branches.Count == 0) return;
			EffectiveChildren.Run(this.Branches[ctx.Rng.Next(this.Branches.Count)], ctx);
		}
		public static RandomNode From(JObject o)
		{
			RandomNode n = new RandomNode();
			JArray branches = (o["branches"] ?? o["options"] ?? o["cases"]) as JArray;
			if (branches != null) foreach (JToken b in branches) n.Branches.Add(EffectNodeFactory.ParseList(b));
			return n;
		}
		public override JObject ToJson() { JArray outer = new JArray(); foreach (List<EffectNode> b in this.Branches) { JArray inner = new JArray(); foreach (EffectNode n in b) inner.Add(n.ToJson()); outer.Add(inner); } return new JObject { ["op"] = "random", ["branches"] = outer }; }
	}

	internal static class EffectiveChildren
	{
		public static void Run(List<EffectNode> nodes, EffectGraphContext ctx)
		{
			for (int i = 0; i < nodes.Count; i++) { try { nodes[i].Execute(ctx); } catch (Exception ex) { SpellLogger.Warn("EffectNode " + nodes[i].Op + " exception isolated: " + ex.Message); } }
		}
	}

	public sealed class EmitEventNode : EffectNode
	{
		public string EventName = string.Empty;
		public string Payload = string.Empty;
		public override string Op { get { return "emit_event"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board != null && !string.IsNullOrEmpty(this.EventName)) SpellSystem.NotifyTrigger(ctx.Board.BoardObject, this.EventName, this.Payload);
		}
		public static EmitEventNode From(JObject o) { return new EmitEventNode { EventName = (string)o["event"] ?? (string)o["name"] ?? (string)o["id"] ?? string.Empty, Payload = (string)o["payload"] ?? string.Empty }; }
		public override JObject ToJson() { return new JObject { ["op"] = "emit_event", ["event"] = this.EventName, ["payload"] = this.Payload }; }
	}

	public sealed class PlayVfxNode : EffectNode
	{
		public string VfxId = string.Empty;
		public string Target = "aim";
		public override string Op { get { return "play_vfx"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Spell == null || string.IsNullOrEmpty(this.VfxId)) return;
			if (string.Equals(this.Target, "aim", StringComparison.OrdinalIgnoreCase) || ctx.Cast == null) { SpellSystem.PlayVfx(ctx.Spell, this.VfxId); return; }
			foreach (SpellTarget t in ctx.Targets(this.Target)) SpellSystem.PlayVfxAt(ctx.Board, this.VfxId, t.X, t.Y);
		}
		public static PlayVfxNode From(JObject o) { return new PlayVfxNode { VfxId = (string)o["id"] ?? (string)o["vfxId"] ?? string.Empty, Target = (string)o["at"] ?? (string)o["target"] ?? "aim" }; }
		public override JObject ToJson() { return new JObject { ["op"] = "play_vfx", ["id"] = this.VfxId, ["at"] = this.Target }; }
	}

	public sealed class SetVariableNode : EffectNode
	{
		public string Name = string.Empty;
		public string Expression = "0";
		public override string Op { get { return "set_variable"; } }
		public override void Execute(EffectGraphContext ctx) { if (!string.IsNullOrEmpty(this.Name)) ctx.Variables[this.Name] = ctx.Eval(this.Expression, 0f); }
		public static SetVariableNode From(JObject o) { return new SetVariableNode { Name = (string)o["name"] ?? (string)o["var"] ?? string.Empty, Expression = FormulaEval.NumOrExpr(o["value"] ?? o["expr"], "0") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "set_variable", ["name"] = this.Name, ["value"] = this.Expression }; }
	}

	public sealed class AddSunNode : EffectNode
	{
		public string Amount = "25";
		public override string Op { get { return "add_sun"; } }
		public override void Execute(EffectGraphContext ctx) { if (ctx.Board != null) ctx.Board.AddSun(ctx.Eval(this.Amount, 0f) > 0 ? (int)Math.Round(ctx.Eval(this.Amount, 0f)) : 0); }
		public static AddSunNode From(JObject o) { return new AddSunNode { Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["value"], "25") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "add_sun", ["amount"] = this.Amount }; }
	}

	/// <summary>增加棋盘 MOD 资源（纯 JSON 可写“击杀回蓝/吸血回能”等经济效果）。</summary>
	public sealed class AddResourceNode : EffectNode
	{
		public string ResourceId = string.Empty;
		public string Amount = "10";
		public override string Op { get { return "add_resource"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board == null || string.IsNullOrEmpty(this.ResourceId)) return;
			int n = Math.Max(0, (int)Math.Round(ctx.Eval(this.Amount, 0f)));
			if (n > 0) ctx.Variables["resource_added"] = ResourceRegistry.Add(ctx.Board.BoardObject, this.ResourceId, n);
		}
		public static AddResourceNode From(JObject o) { return new AddResourceNode { ResourceId = (string)o["resourceId"] ?? (string)o["resource"] ?? (string)o["id"] ?? string.Empty, Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["value"], "10") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "add_resource", ["resourceId"] = this.ResourceId, ["amount"] = this.Amount }; }
	}

	/// <summary>消耗棋盘 MOD 资源；成功写 resource_spent=1、失败写 0（后续节点可用变量/条件判断）。</summary>
	public sealed class SpendResourceNode : EffectNode
	{
		public string ResourceId = string.Empty;
		public string Amount = "10";
		public override string Op { get { return "spend_resource"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			if (ctx.Board == null || string.IsNullOrEmpty(this.ResourceId)) { ctx.Variables["resource_spent"] = 0; return; }
			int n = Math.Max(0, (int)Math.Round(ctx.Eval(this.Amount, 0f)));
			bool ok = n <= 0 || ResourceRegistry.TrySpend(ctx.Board.BoardObject, this.ResourceId, n);
			ctx.Variables["resource_spent"] = ok ? 1 : 0;
		}
		public static SpendResourceNode From(JObject o) { return new SpendResourceNode { ResourceId = (string)o["resourceId"] ?? (string)o["resource"] ?? (string)o["id"] ?? string.Empty, Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["value"], "10") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "spend_resource", ["resourceId"] = this.ResourceId, ["amount"] = this.Amount }; }
	}

	public sealed class ZoneNode : EffectNode
	{
		public string Radius = "90";
		/// <summary>区域形状 circle/row/column/rect；row/column/rect 使用 row/col/minRow/maxRow/minCol/maxCol（-1 时取施法落点）。</summary>
		public string Shape = "circle", Row = "-1", Col = "-1", MinRow = "-1", MaxRow = "-1", MinCol = "-1", MaxCol = "-1";
		public string Damage = "0";
		public string StatusId = string.Empty;
		public string StatusTicks = "-1";
		public string Stacks = "1";
		public bool AffectZombies = true, AffectPlants = false, IncludeProjectiles, IncludeCoins, IncludeGridItems;
		public override string Op { get { return "zone"; } }
		public override void Execute(EffectGraphContext ctx)
		{
		ZoneEffect z = new ZoneEffect(ctx.Eval(this.Radius, 80f), Math.Max(0, (int)Math.Round(ctx.Eval(this.Damage, 0f))));
		string shape = (this.Shape ?? "circle").Trim().ToLowerInvariant();
		z.Shape = shape == "row" ? SpellAreaShape.Row : (shape == "column" || shape == "col" ? SpellAreaShape.Column : ((shape == "rect" || shape == "rectangle") ? SpellAreaShape.Rectangle : SpellAreaShape.Circle));
		z.Row = FormulaEval.Int(this.Row, ctx, -1); z.Col = FormulaEval.Int(this.Col, ctx, -1);
		z.MinRow = FormulaEval.Int(this.MinRow, ctx, -1); z.MaxRow = FormulaEval.Int(this.MaxRow, ctx, -1); z.MinCol = FormulaEval.Int(this.MinCol, ctx, -1); z.MaxCol = FormulaEval.Int(this.MaxCol, ctx, -1);
			z.StatusId = this.StatusId; z.StatusTicks = (int)Math.Round(ctx.Eval(this.StatusTicks, -1f)); z.StatusStacks = Math.Max(1, (int)Math.Round(ctx.Eval(this.Stacks, 1f)));
			z.AffectZombies = this.AffectZombies; z.AffectPlants = this.AffectPlants; z.IncludeProjectiles = this.IncludeProjectiles; z.IncludeCoins = this.IncludeCoins; z.IncludeGridItems = this.IncludeGridItems;
			z.Apply(ctx.Spell);
		}
		public static ZoneNode From(JObject o)
		{
			return new ZoneNode
			{
		Radius = FormulaEval.NumOrExpr(o["radius"] ?? o["r"], "90"), Shape = (string)o["shape"] ?? "circle", Row = FormulaEval.NumOrExpr(o["row"], "-1"), Col = FormulaEval.NumOrExpr(o["col"] ?? o["column"], "-1"), MinRow = FormulaEval.NumOrExpr(o["minRow"], "-1"), MaxRow = FormulaEval.NumOrExpr(o["maxRow"], "-1"), MinCol = FormulaEval.NumOrExpr(o["minCol"], "-1"), MaxCol = FormulaEval.NumOrExpr(o["maxCol"], "-1"), Damage = FormulaEval.NumOrExpr(o["damage"] ?? o["damagePerTick"], "0"),
				StatusId = (string)o["statusId"] ?? string.Empty, StatusTicks = FormulaEval.NumOrExpr(o["statusTicks"] ?? o["durationTicks"], "-1"), Stacks = FormulaEval.NumOrExpr(o["stacks"], "1"),
				AffectZombies = (bool?)o["affectZombies"] ?? true, AffectPlants = (bool?)o["affectPlants"] ?? false,
				IncludeProjectiles = (bool?)o["includeProjectiles"] ?? false, IncludeCoins = (bool?)o["includeCoins"] ?? false, IncludeGridItems = (bool?)o["includeGridItems"] ?? false
			};
		}
		public override JObject ToJson()
		{
		return new JObject { ["op"] = "zone", ["shape"] = this.Shape, ["radius"] = this.Radius, ["row"] = this.Row, ["col"] = this.Col, ["minRow"] = this.MinRow, ["maxRow"] = this.MaxRow, ["minCol"] = this.MinCol, ["maxCol"] = this.MaxCol, ["damage"] = this.Damage, ["statusId"] = this.StatusId, ["statusTicks"] = this.StatusTicks, ["stacks"] = this.Stacks, ["affectZombies"] = this.AffectZombies, ["affectPlants"] = this.AffectPlants, ["includeProjectiles"] = this.IncludeProjectiles, ["includeCoins"] = this.IncludeCoins, ["includeGridItems"] = this.IncludeGridItems };
		}
	}

	public sealed class ChainDamageNode : EffectNode
	{
		public string Jumps = "3";
		public string JumpRadius = "280";
		public string Amount = "32";
		public string StatusId = string.Empty;
		public string StatusTicks = "0";
		public override string Op { get { return "chain_damage"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			ChainDamageEffect e = new ChainDamageEffect(Math.Max(1, FormulaEval.Int(this.Jumps, ctx, 3)), ctx.Eval(this.JumpRadius, 280f), Math.Max(0, (int)Math.Round(ctx.Eval(this.Amount, 32f))));
			e.StatusId = this.StatusId; e.StatusTicks = FormulaEval.Int(this.StatusTicks, ctx, 0); e.Apply(ctx.Spell);
		}
		public static ChainDamageNode From(JObject o) { return new ChainDamageNode { Jumps = FormulaEval.NumOrExpr(o["jumps"] ?? o["count"], "3"), JumpRadius = FormulaEval.NumOrExpr(o["jumpRadius"] ?? o["radius"], "280"), Amount = FormulaEval.NumOrExpr(o["amount"] ?? o["damage"], "32"), StatusId = (string)o["statusId"] ?? string.Empty, StatusTicks = FormulaEval.NumOrExpr(o["statusTicks"], "0") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "chain_damage", ["jumps"] = this.Jumps, ["jumpRadius"] = this.JumpRadius, ["amount"] = this.Amount, ["statusId"] = this.StatusId, ["statusTicks"] = this.StatusTicks }; }
	}

	public sealed class AbsorbProjectilesNode : EffectNode
	{
		public string SunCoinId = string.Empty;
		public string SunPerProjectile = "15";
		public bool FromZombieOnly = true;
		public override string Op { get { return "absorb_projectiles"; } }
		public override void Execute(EffectGraphContext ctx)
		{
			AbsorbProjectilesEffect e = new AbsorbProjectilesEffect(this.SunCoinId, Math.Max(0, FormulaEval.Int(this.SunPerProjectile, ctx, 15))); e.FromZombieOnly = this.FromZombieOnly; e.Apply(ctx.Spell);
		}
		public static AbsorbProjectilesNode From(JObject o) { return new AbsorbProjectilesNode { SunCoinId = (string)o["sunCoinId"] ?? (string)o["coinId"] ?? string.Empty, SunPerProjectile = FormulaEval.NumOrExpr(o["sunPerProjectile"] ?? o["sun"], "15"), FromZombieOnly = (bool?)o["fromZombieOnly"] ?? true }; }
		public override JObject ToJson() { return new JObject { ["op"] = "absorb_projectiles", ["sunCoinId"] = this.SunCoinId, ["sunPerProjectile"] = this.SunPerProjectile, ["fromZombieOnly"] = this.FromZombieOnly }; }
	}

	public sealed class CollectCoinsNode : EffectNode
	{
		public string BonusSun = "0";
		public override string Op { get { return "collect_coins"; } }
		public override void Execute(EffectGraphContext ctx) { new CollectCoinsEffect(Math.Max(0, FormulaEval.Int(this.BonusSun, ctx, 0))).Apply(ctx.Spell); }
		public static CollectCoinsNode From(JObject o) { return new CollectCoinsNode { BonusSun = FormulaEval.NumOrExpr(o["bonusSun"] ?? o["bonus"], "0") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "collect_coins", ["bonusSun"] = this.BonusSun }; }
	}

	public sealed class PurifyObstaclesNode : EffectNode
	{
		public bool RemoveVanilla = true, RemoveCustom = true;
		public override string Op { get { return "purify_obstacles"; } }
		public override void Execute(EffectGraphContext ctx) { PurifyObstaclesEffect e = new PurifyObstaclesEffect(); e.RemoveVanilla = this.RemoveVanilla; e.RemoveCustom = this.RemoveCustom; e.Apply(ctx.Spell); }
		public static PurifyObstaclesNode From(JObject o) { return new PurifyObstaclesNode { RemoveVanilla = (bool?)o["removeVanilla"] ?? true, RemoveCustom = (bool?)o["removeCustom"] ?? true }; }
		public override JObject ToJson() { return new JObject { ["op"] = "purify_obstacles", ["removeVanilla"] = this.RemoveVanilla, ["removeCustom"] = this.RemoveCustom }; }
	}

	public sealed class SunRainNode : EffectNode
	{
		public string CoinId = string.Empty;
		public string Drops = "2";
		public override string Op { get { return "sun_rain"; } }
		public override void Execute(EffectGraphContext ctx) { SunRainEffect e = new SunRainEffect(this.CoinId, Math.Max(1, FormulaEval.Int(this.Drops, ctx, 2))); e.Apply(ctx.Spell); }
		public static SunRainNode From(JObject o) { return new SunRainNode { CoinId = (string)o["coinId"] ?? (string)o["sunCoinId"] ?? string.Empty, Drops = FormulaEval.NumOrExpr(o["drops"] ?? o["dropsPerTick"] ?? o["count"], "2") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "sun_rain", ["coinId"] = this.CoinId, ["drops"] = this.Drops }; }
	}

	public sealed class CurseNode : EffectNode
	{
		public string StatusId = "cursed";
		public string StatusTicks = "220";
		public string Amplify = "0.25";
		public string ReflectRatio = "0.35";
		public string ReflectRadius = "260";
		public override string Op { get { return "curse"; } }
		internal CurseEffect Create(EffectGraphContext ctx)
		{
			CurseEffect e = new CurseEffect();
			e.StatusId = this.StatusId; e.StatusTicks = FormulaEval.Int(this.StatusTicks, ctx, 220); e.Amplify = ctx.Eval(this.Amplify, 0.25f); e.ReflectRatio = ctx.Eval(this.ReflectRatio, 0.35f); e.ReflectRadius = ctx.Eval(this.ReflectRadius, 260f);
			return e;
		}
		public override void Execute(EffectGraphContext ctx)
		{
			CurseEffect e = Create(ctx);
			e.Apply(ctx.Spell);
			ctx.Stateful.Add(e);
		}
		public static CurseNode From(JObject o) { return new CurseNode { StatusId = (string)o["statusId"] ?? "cursed", StatusTicks = FormulaEval.NumOrExpr(o["statusTicks"] ?? o["durationTicks"], "220"), Amplify = FormulaEval.NumOrExpr(o["amplify"] ?? o["vulnerable"], "0.25"), ReflectRatio = FormulaEval.NumOrExpr(o["reflectRatio"] ?? o["reflect"], "0.35"), ReflectRadius = FormulaEval.NumOrExpr(o["reflectRadius"] ?? o["radius"], "260") }; }
		public override JObject ToJson() { return new JObject { ["op"] = "curse", ["statusId"] = this.StatusId, ["statusTicks"] = this.StatusTicks, ["amplify"] = this.Amplify, ["reflectRatio"] = this.ReflectRatio, ["reflectRadius"] = this.ReflectRadius }; }
	}
}
