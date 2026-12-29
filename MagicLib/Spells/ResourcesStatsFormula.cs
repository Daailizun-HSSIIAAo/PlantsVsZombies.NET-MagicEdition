using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>通用资源定义（法力/血液/怒气/卡位…；阳光仍由原版棋盘资源承担并作为特例对接到公式/消耗）。</summary>
	public sealed class ModResourceDefinition
	{
		public string OwnerId = string.Empty;
		public string Id = string.Empty;
		public string Name = string.Empty;
		public string Description = string.Empty;
		public string IconGlyph = "◆";
		public int MaxValue = 100;
		public int InitialValue = 100;
		public int RegenPerTick;
		public int RegenIntervalTicks = 1;
		/// <summary>true=跨关卡/重进存档保留（由法术 MOD 的 Profile 持久化镜像）；false=对局内临时。</summary>
		public bool PersistAcrossLevels;
	}

	/// <summary>棋盘级通用资源注册与读写。定义按 Owner 命名空间隔离；资源值为每棋盘独立运行态。</summary>
	public static class ResourceRegistry
	{
		private sealed class BoardResourceState
		{
			public readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, int> RegenRemainders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public int LastTick = int.MinValue;
		}
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, ModResourceDefinition> sDefs = new Dictionary<string, ModResourceDefinition>(StringComparer.OrdinalIgnoreCase);
		// 定义只在注册/注销时变化；发布不可变数组供每 tick 再生读取，避免热路径反复分配 sDefs.Values.ToArray()。
		private static volatile ModResourceDefinition[] sDefsSnapshot = Array.Empty<ModResourceDefinition>();
		private static readonly ConditionalWeakTable<object, BoardResourceState> sStates = new ConditionalWeakTable<object, BoardResourceState>();

		public static ModResourceDefinition Register(ModResourceDefinition theDefinition)
		{
			if (theDefinition == null || string.IsNullOrWhiteSpace(theDefinition.Id)) throw new ArgumentException("Resource definition and Id are required.");
			string owner = ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id;
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			string id = theDefinition.Id.Trim();
			if (id.IndexOf(':') < 0) id = owner + ":" + id;
			if (theDefinition.MaxValue <= 0) theDefinition.MaxValue = 100;
			theDefinition.MaxValue = Math.Max(1, Math.Min(999999, theDefinition.MaxValue));
			theDefinition.InitialValue = Math.Max(0, Math.Min(theDefinition.MaxValue, theDefinition.InitialValue));
			theDefinition.RegenPerTick = Math.Max(0, theDefinition.RegenPerTick);
			theDefinition.RegenIntervalTicks = Math.Max(1, theDefinition.RegenIntervalTicks);
			lock (sGate)
			{
				ModResourceDefinition old;
				if (sDefs.TryGetValue(id, out old) && old != null && !string.Equals(old.OwnerId, owner, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Resource Id collision: " + id);
				theDefinition.OwnerId = owner; theDefinition.Id = id; sDefs[id] = theDefinition;
				sDefsSnapshot = sDefs.Values.ToArray();
				return theDefinition;
			}
		}

		public static ModResourceDefinition Get(string theId)
		{
			if (string.IsNullOrEmpty(theId)) return null;
			lock (sGate)
			{
				ModResourceDefinition d;
				if (sDefs.TryGetValue(theId, out d)) return d;
				foreach (KeyValuePair<string, ModResourceDefinition> kv in sDefs)
					if (string.Equals(kv.Value.Id, theId, StringComparison.OrdinalIgnoreCase) || kv.Key.EndsWith(":" + theId, StringComparison.OrdinalIgnoreCase)) return kv.Value;
				return null;
			}
		}
		public static ModResourceDefinition[] All() { lock (sGate) return sDefs.Values.ToArray(); }
		public static int RemoveByOwner(string theOwnerId)
		{
			lock (sGate)
			{
				var ids = sDefs.Where(kv => string.Equals(kv.Value.OwnerId, theOwnerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToArray();
				foreach (string id in ids)
				{
					sDefs.Remove(id);
					foreach (var entry in sStates) { entry.Value.Values.Remove(id); entry.Value.RegenRemainders.Remove(id); }
					foreach (var entry in sCapBonus) entry.Value.Remove(id);
				}
				if (ids.Length != 0) sDefsSnapshot = sDefs.Values.ToArray();
				return ids.Length;
			}
		}

		private static string ResolveId(string theId)
		{
			ModResourceDefinition d = Get(theId);
			return d != null ? d.Id : theId;
		}
		private static BoardResourceState State(object theBoard, bool theCreate)
		{
			if (theBoard == null) return null;
			BoardResourceState st;
			if (sStates.TryGetValue(theBoard, out st)) return st;
			if (!theCreate) return null;
			lock (sGate)
			{
				if (!sStates.TryGetValue(theBoard, out st)) { st = new BoardResourceState(); sStates.Add(theBoard, st); }
			}
			return st;
		}
		public static int Get(object theBoard, string theId)
		{
			ModResourceDefinition d = Get(theId); if (d == null) return 0;
			BoardResourceState st = State(theBoard, true);
			lock (sGate)
			{
				int v;
				if (!st.Values.TryGetValue(d.Id, out v)) { v = d.InitialValue; st.Values[d.Id] = v; }
				return v;
			}
		}
		public static int GetMax(object theBoard, string theId) { ModResourceDefinition d = Get(theId); return d != null ? d.MaxValue + ExtraMaxCap(theBoard, d.Id) : 0; }
		private static readonly ConditionalWeakTable<object, Dictionary<string, int>> sCapBonus = new ConditionalWeakTable<object, Dictionary<string, int>>();
		private static int ExtraMaxCap(object board, string id) { if (board == null) return 0; Dictionary<string,int> m; if (!sCapBonus.TryGetValue(board, out m) || m == null) return 0; int v; return m.TryGetValue(id, out v) ? v : 0; }
		/// <summary>临时提高某资源上限（属性/状态加成）；不写入定义。</summary>
		public static void AddMaxBonus(object theBoard, string theId, int theDelta)
		{
			ModResourceDefinition d = Get(theId); if (d == null || theBoard == null) return;
			Dictionary<string,int> m = sCapBonus.GetOrCreateValue(theBoard);
			lock (m) { int v; m.TryGetValue(d.Id, out v); m[d.Id] = Math.Max(0, v + theDelta); }
		}
		public static int Set(object theBoard, string theId, int theValue)
		{
			ModResourceDefinition d = Get(theId); if (d == null) return 0;
			BoardResourceState st = State(theBoard, true);
			int max = GetMax(theBoard, d.Id);
			int clamped = Math.Max(0, Math.Min(max, theValue));
			lock (sGate)
			{
				st.Values[d.Id] = clamped;
				if (clamped >= max) st.RegenRemainders.Remove(d.Id);
			}
			return clamped;
		}
		public static int Add(object theBoard, string theId, int theDelta)
		{
			ModResourceDefinition d = Get(theId); if (d == null) return 0;
			int cur = Get(theBoard, d.Id);
			return Set(theBoard, d.Id, cur + theDelta) - cur;
		}
		public static bool CanAfford(object theBoard, string theId, int theAmount)
		{
			if (theAmount <= 0) return true;
			return Get(theBoard, theId) >= theAmount;
		}
		public static bool TrySpend(object theBoard, string theId, int theAmount)
		{
			if (theAmount < 0) return false;
			ModResourceDefinition d = Get(theId); if (d == null) return false;
			int cur = Get(theBoard, d.Id);
			if (cur < theAmount) return false;
			Set(theBoard, d.Id, cur - theAmount);
			return true;
		}
		/// <summary>按逻辑 tick 推进再生；同一 tick 幂等。返回发生变化的事件数。</summary>
		public static int Tick(object theBoard, int theTick)
		{
			if (theBoard == null) return 0;
			BoardResourceState st = State(theBoard, true);
			ModResourceDefinition[] defs = sDefsSnapshot;
			int events = 0;
			lock (sGate)
			{
				if (st.LastTick == int.MinValue) { st.LastTick = theTick; foreach (ModResourceDefinition d in defs) if (!st.Values.ContainsKey(d.Id)) st.Values[d.Id] = d.InitialValue; return 0; }
				long delta = (long)theTick - st.LastTick;
				if (delta <= 0) return 0;
				st.LastTick = theTick;
				foreach (ModResourceDefinition d in defs)
				{
					if (d.RegenPerTick <= 0) continue;
					int cur; if (!st.Values.TryGetValue(d.Id, out cur)) cur = d.InitialValue;
					int max = GetMax(theBoard, d.Id);
					if (cur >= max) { st.RegenRemainders.Remove(d.Id); continue; }
					int interval = Math.Max(1, d.RegenIntervalTicks);
					st.RegenRemainders.TryGetValue(d.Id, out int carry);
					long elapsed = delta + carry;
					long gain = elapsed / interval * d.RegenPerTick;
					int next = cur + (int)Math.Min(max - cur, gain);
					if (next == max) st.RegenRemainders.Remove(d.Id);
					else st.RegenRemainders[d.Id] = (int)(elapsed % interval);
					if (next > cur) { st.Values[d.Id] = next; events++; }
				}
			}
			return events;
		}
		public static void ResetBoard(object theBoard)
		{
			if (theBoard != null) { lock (sGate) sStates.Remove(theBoard); sCapBonus.Remove(theBoard); }
		}
		internal static KeyValuePair<string, int>[] SnapshotRegen(object board)
		{
			BoardResourceState state = State(board, false);
			lock (sGate) return state == null ? Array.Empty<KeyValuePair<string, int>>() : state.RegenRemainders.ToArray();
		}
		internal static void RestoreRegen(object board, string id, int ticks)
		{
			ModResourceDefinition def = Get(id);
			if (def == null || ticks <= 0 || ticks >= def.RegenIntervalTicks || Get(board, id) >= GetMax(board, id)) return;
			lock (sGate) State(board, true).RegenRemainders[def.Id] = ticks;
		}
		public static KeyValuePair<string,int>[] Snapshot(object theBoard)
		{
			BoardResourceState st = State(theBoard, false); if (st == null) return new KeyValuePair<string,int>[0];
			lock (sGate) return st.Values.ToArray();
		}
		public static void RestoreValue(object theBoard, string theId, int theValue)
		{
			ModResourceDefinition d = Get(theId); if (d == null) return;
			BoardResourceState st = State(theBoard, true);
			lock (sGate) st.Values[d.Id] = Math.Max(0, Math.Min(GetMax(theBoard, d.Id), theValue));
		}
		internal static IEnumerable<ModResourceDefinition> Definitions { get { lock (sGate) return sDefs.Values.ToArray(); } }
	}

	public enum StatOp { Add = 0, Multiply = 1, Override = 2 }

	public sealed class StatModifier
	{
		public string StatId = string.Empty;
		public float Value;
		public StatOp Op = StatOp.Add;
		public string SourceId = string.Empty;
		public int Priority;
	}

	public sealed class ModStatDefinition
	{
		public string Id = string.Empty;
		public string Name = string.Empty;
		public string Description = string.Empty;
		public float BaseValue;
		public string[] Tags = new string[0];
	}

	/// <summary>通用属性公式系统：final = (base + Σflat) × Π(1 + Σpct)，Override 按 Priority 后到者覆盖。</summary>
	public static class StatSystem
	{
		private sealed class ModList { public readonly List<StatModifier> Items = new List<StatModifier>(); }
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, ModStatDefinition> sDefs = new Dictionary<string, ModStatDefinition>(StringComparer.OrdinalIgnoreCase);
		private static readonly List<StatModifier> sGlobal = new List<StatModifier>();
		private static readonly ConditionalWeakTable<object, ModList> sScoped = new ConditionalWeakTable<object, ModList>();
		private static long sOrder;
		private static readonly Dictionary<StatModifier, long> sOrderOf = new Dictionary<StatModifier, long>();

		public static ModStatDefinition RegisterStat(ModStatDefinition theDefinition)
		{
			if (theDefinition == null || string.IsNullOrWhiteSpace(theDefinition.Id)) throw new ArgumentException("Stat definition and Id are required.");
			lock (sGate)
			{
				string id = theDefinition.Id.Trim();
				ModStatDefinition existing;
				if (sDefs.TryGetValue(id, out existing) && existing != null) return existing;
				theDefinition.Id = id; sDefs[id] = theDefinition; return theDefinition;
			}
		}
		public static ModStatDefinition GetStat(string theId) { lock (sGate) { ModStatDefinition d; return theId != null && sDefs.TryGetValue(theId, out d) ? d : null; } }
		public static ModStatDefinition[] GetStats() { lock (sGate) return sDefs.Values.ToArray(); }

		public static StatModifier AddModifier(string theStatId, StatOp theOp, float theValue, string theSourceId, int thePriority = 0) { return AddModifier(null, theStatId, theOp, theValue, theSourceId, thePriority); }
		public static StatModifier AddModifier(object theScope, string theStatId, StatOp theOp, float theValue, string theSourceId, int thePriority = 0)
		{
			if (string.IsNullOrWhiteSpace(theStatId) || float.IsNaN(theValue) || float.IsInfinity(theValue)) return null;
			StatModifier m = new StatModifier { StatId = theStatId.Trim(), Op = theOp, Value = theValue, SourceId = theSourceId ?? string.Empty, Priority = thePriority };
			lock (sGate)
			{
				if (theScope == null) sGlobal.Add(m);
				else sScoped.GetOrCreateValue(theScope).Items.Add(m);
				sOrderOf[m] = ++sOrder;
			}
			return m;
		}
		public static int RemoveBySource(string theSourceId, object theScope = null)
		{
			if (string.IsNullOrEmpty(theSourceId)) return 0;
			lock (sGate)
			{
				int n;
				if (theScope != null) { ModList l; n = sScoped.TryGetValue(theScope, out l) ? l.Items.RemoveAll(m => string.Equals(m.SourceId, theSourceId, StringComparison.OrdinalIgnoreCase)) : 0; return n; }
				n = sGlobal.RemoveAll(m => string.Equals(m.SourceId, theSourceId, StringComparison.OrdinalIgnoreCase));
				foreach (KeyValuePair<object, ModList> kv in sScoped) n += kv.Value.Items.RemoveAll(m => string.Equals(m.SourceId, theSourceId, StringComparison.OrdinalIgnoreCase));
				return n;
			}
		}
		public static float Compute(string theStatId, float theBaseValue) { return Compute(null, theStatId, theBaseValue); }
		public static float Compute(object theScope, string theStatId, float theBaseValue)
		{
			if (string.IsNullOrEmpty(theStatId)) return theBaseValue;
			List<StatModifier> list = new List<StatModifier>();
			lock (sGate)
			{
				for (int i = 0; i < sGlobal.Count; i++) if (string.Equals(sGlobal[i].StatId, theStatId, StringComparison.OrdinalIgnoreCase)) list.Add(sGlobal[i]);
				if (theScope != null) { ModList l; if (sScoped.TryGetValue(theScope, out l)) for (int i = 0; i < l.Items.Count; i++) if (string.Equals(l.Items[i].StatId, theStatId, StringComparison.OrdinalIgnoreCase)) list.Add(l.Items[i]); }
				list.Sort(delegate(StatModifier a, StatModifier b) { long oa = sOrderOf.ContainsKey(a) ? sOrderOf[a] : 0, ob = sOrderOf.ContainsKey(b) ? sOrderOf[b] : 0; return (oa).CompareTo(ob); });
			}
			ModStatDefinition def = GetStat(theStatId);
			float baseValue = theBaseValue == 0f && def != null ? def.BaseValue : theBaseValue;
			float flat = 0f, pct = 0f;
			bool hasOverride = false; float overrideValue = 0f; int overridePriority = int.MinValue;
			for (int i = 0; i < list.Count; i++)
			{
				StatModifier m = list[i];
				if (m.Op == StatOp.Add) flat += m.Value;
				else if (m.Op == StatOp.Multiply) pct += m.Value;
				else if (m.Op == StatOp.Override && (m.Priority > overridePriority || (m.Priority == overridePriority && !hasOverride))) { hasOverride = true; overrideValue = m.Value; overridePriority = m.Priority; }
			}
			if (hasOverride) return overrideValue;
			return (baseValue + flat) * (1f + pct);
		}
		public static int ClearScope(object theScope) { if (theScope == null) return 0; lock (sGate) { ModList l; if (!sScoped.TryGetValue(theScope, out l)) return 0; int n = l.Items.Count; l.Items.Clear(); return n; } }
	}

	/// <summary>公式求值上下文：属性幅度、层数、StatSystem、查询结果计数、随机源与自定义变量。</summary>
	public sealed class SpellFormulaContext
	{
		internal bool ConstantsOnly;
		public SpellContext Spell;
		public Dictionary<string, float> Variables = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
		public int QueryResultCount;
		public bool HasQueryResultCount;
		public Random Rng { get { return this.Spell != null ? this.Spell.Rng : new Random(0); } }
	}

	/// <summary>安全公式求值器：仅白名单运算/函数，递归下降解析，无 eval/反射，表达式长度与深度受限。</summary>
	public static class SpellFormula
	{
		/// <summary>为费用公式等仅有 SpellCast 的场景构造完整上下文（含棋盘、等级与 Cast.Variables）。</summary>
		public static SpellFormulaContext ContextFor(SpellCast theCast)
		{
			SpellContext sc = new SpellContext { Cast = theCast, Board = theCast != null && theCast.BoardObject != null ? new SpellBoard(theCast.BoardObject) : null };
			SpellFormulaContext fc = new SpellFormulaContext { Spell = sc };
			if (theCast != null && theCast.Variables != null)
			{
				foreach (KeyValuePair<string, object> kv in theCast.Variables)
				{
					if (kv.Value is int) fc.Variables[kv.Key] = (int)kv.Value;
					else if (kv.Value is float) fc.Variables[kv.Key] = (float)kv.Value;
					else if (kv.Value is double) fc.Variables[kv.Key] = (float)(double)kv.Value;
					else if (kv.Value is bool) fc.Variables[kv.Key] = (bool)kv.Value ? 1f : 0f;
				}
			}
			return fc;
		}
		public static float Evaluate(string theExpression, SpellFormulaContext theContext)
		{
			float v;
			if (!TryEvaluate(theExpression, theContext, out v)) throw new FormatException("Invalid spell formula: " + theExpression);
			return v;
		}

		public static bool TryEvaluate(string theExpression, SpellFormulaContext theContext, out float theValue)
		{
			theValue = 0f;
			if (string.IsNullOrWhiteSpace(theExpression)) return false;
			try { theValue = (float)new Parser(theExpression, theContext ?? new SpellFormulaContext()).Parse(); return !float.IsNaN(theValue) && !float.IsInfinity(theValue); }
			catch { theValue = 0f; return false; }
		}

		public static int EvaluateInt(string theExpression, SpellFormulaContext theContext, int theFallback = 0)
		{
			float v;
			return TryEvaluate(theExpression, theContext, out v) ? (int)Math.Round(v) : theFallback;
		}

		private sealed class Parser
		{
			private enum TokKind { Number, Ident, String, Op, LParen, RParen, Comma, End }
			private struct Tok { public TokKind Kind; public double Number; public string Text; }
			private readonly List<Tok> mToks = new List<Tok>();
			private int mPos;
			private readonly SpellFormulaContext mCtx;
			private int mDepth;
			public Parser(string expr, SpellFormulaContext ctx)
			{
				this.mCtx = ctx;
				if (expr.Length > 512) throw new FormatException("formula too long");
				int i = 0;
				while (i < expr.Length)
				{
					char c = expr[i];
					if (char.IsWhiteSpace(c)) { i++; continue; }
					if (char.IsDigit(c) || (c == '.' && i + 1 < expr.Length && char.IsDigit(expr[i + 1])))
					{
						int start = i; while (i < expr.Length && (char.IsDigit(expr[i]) || expr[i] == '.')) i++;
						double n; if (!double.TryParse(expr.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) throw new FormatException("bad number");
						this.mToks.Add(new Tok { Kind = TokKind.Number, Number = n }); continue;
					}
					if (char.IsLetter(c) || c == '_')
					{
						int start = i; while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_' || expr[i] == '.')) i++;
						this.mToks.Add(new Tok { Kind = TokKind.Ident, Text = expr.Substring(start, i - start) }); continue;
					}
					if (c == '\'' || c == '"')
					{
						char q = c; i++; int start = i;
						while (i < expr.Length && expr[i] != q) { if (expr[i] == '\\' && i + 1 < expr.Length) i++; i++; }
						if (i >= expr.Length) throw new FormatException("unterminated string");
						this.mToks.Add(new Tok { Kind = TokKind.String, Text = expr.Substring(start, i - start) }); i++; continue;
					}
					if ("+-*/%^<>!=&|".IndexOf(c) >= 0)
					{
						string op = c.ToString();
						if (i + 1 < expr.Length)
						{
							string two = expr.Substring(i, 2);
							if (two == "<=" || two == ">=" || two == "==" || two == "!=" || two == "&&" || two == "||") op = two;
						}
						this.mToks.Add(new Tok { Kind = TokKind.Op, Text = op }); i += op.Length; continue;
					}
					if (c == '(') { this.mToks.Add(new Tok { Kind = TokKind.LParen }); i++; continue; }
					if (c == ')') { this.mToks.Add(new Tok { Kind = TokKind.RParen }); i++; continue; }
					if (c == ',') { this.mToks.Add(new Tok { Kind = TokKind.Comma }); i++; continue; }
					throw new FormatException("unexpected char " + c);
				}
				this.mToks.Add(new Tok { Kind = TokKind.End });
			}
			private Tok Peek { get { return this.mToks[this.mPos]; } }
			private Tok Next() { return this.mToks[this.mPos++]; }
			private bool Match(TokKind k, string text = null) { Tok t = this.Peek; if (t.Kind != k || (text != null && t.Text != text)) return false; this.mPos++; return true; }
			private void Expect(TokKind k, string text = null) { if (!this.Match(k, text)) throw new FormatException("expected " + k + " " + text); }
			public double Parse() { this.mDepth = 0; double v = this.Logic(); if (this.Peek.Kind != TokKind.End) throw new FormatException("trailing tokens"); return v; }
			private double Logic() { double v = this.And(); while (this.Match(TokKind.Op, "||")) { double r = this.And(); v = (v != 0 || r != 0) ? 1 : 0; } return v; }
			private double And() { double v = this.Comparison(); while (this.Match(TokKind.Op, "&&")) { double r = this.Comparison(); v = (v != 0 && r != 0) ? 1 : 0; } return v; }
			private double Comparison()
			{
				double v = this.Expr();
				for (;;)
				{
					string op = null;
					if (this.Match(TokKind.Op, "==")) op = "=="; else if (this.Match(TokKind.Op, "!=")) op = "!="; else if (this.Match(TokKind.Op, "<=")) op = "<="; else if (this.Match(TokKind.Op, ">=")) op = ">="; else if (this.Match(TokKind.Op, "<")) op = "<"; else if (this.Match(TokKind.Op, ">")) op = ">";
					if (op == null) return v;
					double r = this.Expr();
					bool b = op == "==" ? Math.Abs(v - r) < 1e-9 : op == "!=" ? Math.Abs(v - r) >= 1e-9 : op == "<=" ? v <= r : op == ">=" ? v >= r : op == "<" ? v < r : v > r;
					v = b ? 1 : 0;
				}
			}
			private double Expr() { double v = this.Term(); for (;;) { if (this.Match(TokKind.Op, "+")) v += this.Term(); else if (this.Match(TokKind.Op, "-")) v -= this.Term(); else return v; } }
			private double Term() { double v = this.Power(); for (;;) { if (this.Match(TokKind.Op, "*")) v *= this.Power(); else if (this.Match(TokKind.Op, "/")) { double d = this.Power(); v = Math.Abs(d) < 1e-12 ? 0 : v / d; } else if (this.Match(TokKind.Op, "%")) { double d = this.Power(); v = Math.Abs(d) < 1e-12 ? 0 : v % d; } else return v; } }
			private double Power() { double v = this.Unary(); if (this.Match(TokKind.Op, "^")) { double e = this.Power(); v = Math.Pow(v, e); } return v; }
			private double Unary() { if (this.Match(TokKind.Op, "-")) return -this.Unary(); if (this.Match(TokKind.Op, "+")) return this.Unary(); if (this.Match(TokKind.Op, "!")) return this.Unary() == 0 ? 1 : 0; return this.Primary(); }
			private double Primary()
			{
				if (++this.mDepth > 32) throw new FormatException("formula nesting too deep");
				try
				{
					Tok t = this.Next();
					if (t.Kind == TokKind.Number) return t.Number;
					if (t.Kind == TokKind.LParen) { double v = this.Logic(); this.Expect(TokKind.RParen); return v; }
					if (t.Kind == TokKind.Ident)
					{
						string name = t.Text.ToLowerInvariant();
						if (this.Peek.Kind == TokKind.LParen)
						{
							this.Next();
							// stat/var/query 需要字符串键；支持带引号或不带引号的标识符参数。
							if (name == "stat" || name == "var" || name == "query" || name == "resource" || name == "resourcemax" || name == "resource_max" || name == "res")
							{
								if (this.mCtx.ConstantsOnly) throw new FormatException("requires cast context");
								Tok a = this.Next();
								string key = a.Kind == TokKind.String || a.Kind == TokKind.Ident ? a.Text : throw new FormatException("key expected");
								this.Expect(TokKind.RParen);
								if (name == "stat") return StatSystem.Compute(this.mCtx.Spell != null ? this.mCtx.Spell.TheBoard : null, key, 0f);
								if (name == "resource" || name == "res") return this.mCtx.Spell != null ? ResourceRegistry.Get(this.mCtx.Spell.TheBoard, key) : 0;
								if (name == "resourcemax" || name == "resource_max") return this.mCtx.Spell != null ? ResourceRegistry.GetMax(this.mCtx.Spell.TheBoard, key) : 0;
								if (name == "var") { float v; return this.mCtx.Variables.TryGetValue(key, out v) ? v : 0f; }
								if (name == "query") return string.Equals(key, "count", StringComparison.OrdinalIgnoreCase) ? this.mCtx.QueryResultCount : 0;
							}
							if (name == "random")
							{
								if (this.mCtx.ConstantsOnly) throw new FormatException("requires cast context");
								if (this.Match(TokKind.RParen)) return this.mCtx.Rng.NextDouble();
								double lo = this.Logic(); this.Expect(TokKind.Comma); double hi = this.Logic(); this.Expect(TokKind.RParen);
								return lo + (hi - lo) * this.mCtx.Rng.NextDouble();
							}
							List<double> args = new List<double>();
							if (!this.Match(TokKind.RParen))
							{
								do { args.Add(this.Logic()); } while (this.Match(TokKind.Comma));
								this.Expect(TokKind.RParen);
							}
							return ApplyFunction(name, args);
						}
						if (name == "pi") return Math.PI;
						if (name == "e") return Math.E;
						if (this.mCtx.ConstantsOnly) throw new FormatException("requires cast context");
												float var; if (this.mCtx.Variables.TryGetValue(t.Text, out var)) return var;
						ModStatDefinition sd = StatSystem.GetStat(t.Text); if (sd != null) return StatSystem.Compute(this.mCtx.Spell != null ? this.mCtx.Spell.TheBoard : null, t.Text, sd.BaseValue);
						if (string.Equals(t.Text, "targets", StringComparison.OrdinalIgnoreCase) && this.mCtx.Spell != null) return this.mCtx.Spell.Cast.Targets.Count;
						return 0;
					}
					throw new FormatException("unexpected token " + t.Kind);
				}
				finally { this.mDepth--; }
			}
			private static double ApplyFunction(string name, List<double> a)
			{
				double x = a.Count > 0 ? a[0] : 0, y = a.Count > 1 ? a[1] : 0;
				switch (name)
				{
					case "min": if (a.Count == 0) throw new FormatException("min args"); double mn = a[0]; for (int i = 1; i < a.Count; i++) mn = Math.Min(mn, a[i]); return mn;
					case "max": if (a.Count == 0) throw new FormatException("max args"); double mx = a[0]; for (int i = 1; i < a.Count; i++) mx = Math.Max(mx, a[i]); return mx;
					case "abs": return Math.Abs(x);
					case "floor": return Math.Floor(x);
					case "ceil": return Math.Ceiling(x);
					case "round": return a.Count > 1 ? Math.Round(x, Math.Max(0, Math.Min(8, (int)y))) : Math.Round(x);
					case "sqrt": return x <= 0 ? 0 : Math.Sqrt(x);
					case "clamp": { double lo = a.Count > 1 ? a[1] : 0, hi = a.Count > 2 ? a[2] : 1; return Math.Max(lo, Math.Min(hi, x)); }
					case "lerp": { double t = a.Count > 2 ? a[2] : 0; return x + (y - x) * t; }
					case "if": return a.Count >= 3 && x != 0 ? y : (a.Count >= 3 ? a[2] : 0);
					case "sign": return x > 0 ? 1 : (x < 0 ? -1 : 0);
					default: throw new FormatException("unknown function " + name);
				}
			}
		}
	}
}
