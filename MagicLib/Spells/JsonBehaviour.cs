using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Spells
{
	/// <summary>JSON 声明式内容行为脚本：事件 → 一个或多个 EffectGraph；不执行任意 C# 代码。</summary>
	public sealed class JsonBehaviourSet
	{
		public sealed class Hook { public string Event = string.Empty; public int Interval = 1; public EffectGraph Graph; }
		public readonly List<Hook> Hooks = new List<Hook>();
		private static readonly string[] KnownEvents = { "onInitialize", "onTick", "onFire", "onFormEnter", "onFormExit", "onClick", "onDie", "onSpawn", "onUpdate", "onTakeDamage", "onDeath", "onImpact", "onPlantHit" };
		public bool HasAny { get { return this.Hooks.Count > 0; } }
		public bool HasEvent(string ev) { for (int i = 0; i < this.Hooks.Count; i++) if (string.Equals(this.Hooks[i].Event, ev, StringComparison.OrdinalIgnoreCase)) return true; return false; }
		public IEnumerable<EffectGraph> For(string ev, int timer)
		{
			for (int i = 0; i < this.Hooks.Count; i++)
			{
				Hook h = this.Hooks[i]; if (h.Graph == null) continue;
				bool tickAlias = (string.Equals(ev, "onTick", StringComparison.OrdinalIgnoreCase) || string.Equals(ev, "onUpdate", StringComparison.OrdinalIgnoreCase)) && (string.Equals(h.Event, "onTick", StringComparison.OrdinalIgnoreCase) || string.Equals(h.Event, "onUpdate", StringComparison.OrdinalIgnoreCase));
				if (!tickAlias && !string.Equals(h.Event, ev, StringComparison.OrdinalIgnoreCase)) continue;
				if (h.Event == "onTick" || h.Event == "onUpdate") { if (h.Interval > 1 && timer % h.Interval != 0) continue; }
				yield return h.Graph;
			}
		}
		public static bool LooksLikeScript(JObject o)
		{
			if (o == null) return false;
			if (o["hooks"] is JArray) return true;
			foreach (JProperty p in o.Properties())
				for (int i = 0; i < KnownEvents.Length; i++) if (string.Equals(p.Name, KnownEvents[i], StringComparison.OrdinalIgnoreCase) || string.Equals(p.Name, KnownEvents[i] + "s", StringComparison.OrdinalIgnoreCase)) return true;
			return false;
		}
		public static JsonBehaviourSet Parse(JToken token)
		{
			JObject o = token as JObject; if (o == null) return null;
			JsonBehaviourSet set = new JsonBehaviourSet();
			JArray hooks = o["hooks"] as JArray;
			if (hooks != null) foreach (JToken t in hooks)
			{
				JObject h = t as JObject; if (h == null) continue;
				string ev = Canonical((string)h["event"] ?? (string)h["on"] ?? string.Empty, out int interval);
				if (ev.Length == 0) continue;
				JToken g = h["effects"] ?? h["effectGraph"] ?? h["graph"];
				if (g == null) continue;
				set.Hooks.Add(new Hook { Event = ev, Interval = Math.Max(1, (int?)h["interval"] ?? interval), Graph = EffectGraph.FromJson(g) });
			}
			foreach (JProperty p in o.Properties())
			{
				string ev = Canonical(p.Name, out int defaultInterval); if (ev.Length == 0 || p.Name == "hooks") continue;
				JObject vo = p.Value as JObject; JToken g = p.Value; int interval = defaultInterval;
				if (vo != null) { g = vo["effects"] ?? vo["effectGraph"] ?? vo["graph"] ?? vo; interval = Math.Max(1, (int?)vo["interval"] ?? defaultInterval); }
				if (g == null) continue;
				set.Hooks.Add(new Hook { Event = ev, Interval = interval, Graph = EffectGraph.FromJson(g) });
			}
			return set;
		}
		private static string Canonical(string name, out int interval)
		{
			interval = 1; string n = (name ?? string.Empty).Trim();
			if (n.EndsWith("s", StringComparison.OrdinalIgnoreCase) && n.Length > 1 && !n.Equals("onDie", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 1);
			for (int i = 0; i < KnownEvents.Length; i++) if (string.Equals(n, KnownEvents[i], StringComparison.OrdinalIgnoreCase)) return KnownEvents[i];
			if (string.Equals(n, "onInit", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "onInitialize", StringComparison.OrdinalIgnoreCase)) return "onInitialize";
			if (string.Equals(n, "onUpdate", StringComparison.OrdinalIgnoreCase)) return "onUpdate";
			if (string.Equals(n, "onTick", StringComparison.OrdinalIgnoreCase)) return "onTick";
			if (string.Equals(n, "onFire", StringComparison.OrdinalIgnoreCase)) return "onFire";
			if (string.Equals(n, "onImpact", StringComparison.OrdinalIgnoreCase)) return "onImpact";
			return string.Empty;
		}
	}

	internal static class JsonBehaviourRunner
	{
		private static readonly ConditionalWeakTable<object, object> sRunData = new ConditionalWeakTable<object, object>();
		internal static int NextTick(object entity, string key)
		{
			if (entity == null) return 1; object box = sRunData.GetValue(entity, delegate { return new int[1]; }); int[] c = (int[])box; c[0]++; return c[0];
		}
		internal static SpellTarget ResolveTarget(SpellBoard board, object rawEntity, SpellEntityKind kind)
		{
			if (board == null || !board.IsValid || rawEntity == null) return default(SpellTarget);
			if (kind == SpellEntityKind.Plant) { foreach (SpellTarget pt in board.GetPlants()) if (ReferenceEquals(pt.Plant.Plant, rawEntity)) return pt; }
			else if (kind == SpellEntityKind.Zombie) { foreach (SpellTarget zt in board.GetZombies()) if (ReferenceEquals(zt.Zombie.Zombie, rawEntity)) return zt; }
			else if (kind == SpellEntityKind.Projectile) { foreach (SpellTarget jt in board.GetProjectiles()) if (ReferenceEquals(jt.Projectile.Projectile, rawEntity)) return jt; }
			return default(SpellTarget);
		}
		internal static void Run(JsonBehaviourSet script, string ev, object boardObject, object rawEntity, SpellEntityKind kind, int timer)
		{
			if (script == null || !script.HasEvent(ev)) return;
			foreach (EffectGraph graph in script.For(ev, timer)) RunGraph(graph, boardObject, rawEntity, kind);
		}
		internal static void RunGraph(EffectGraph graph, object boardObject, object rawEntity, SpellEntityKind kind)
		{
			if (graph == null || boardObject == null) return;
			try
			{
				SpellBoard board = new SpellBoard(boardObject); if (!board.IsValid) return;
				SpellTarget target = ResolveTarget(board, rawEntity, kind);
				SpellAimPoint aim = default(SpellAimPoint);
				if (target.IsValid) aim = new SpellAimPoint { Valid = true, Row = Math.Max(0, target.Row), Col = Math.Max(0, target.Col), X = target.X, Y = target.Y };
				SpellDefinition def = new SpellDefinition { Id = "magic_edition:json_behavior", Name = "JSON行为脚本", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = target.IsValid ? SpellBinding.Target : SpellBinding.Location } };
				SpellCast cast = new SpellCast { Definition = def, BoardObject = boardObject, Aim = aim, Level = 1, Binding = target.IsValid ? SpellBinding.Target : SpellBinding.Location };
				if (target.IsValid) cast.Targets.Add(target);
				SpellContext ctx = new SpellContext { Board = board, Cast = cast };
				graph.ToEffect().Apply(ctx);
			}
			catch (Exception ex) { SpellLogger.Warn("JSON behaviour graph failed: " + ex.Message); }
		}
	}

	/// <summary>纯 JSON 植物行为：behavior: { "onTick": {"interval":20,"effects":[...]}, "onInitialize":[...], "onDie":[...] }。</summary>
	public sealed class JsonPlantBehaviour : ModPlantBehaviour
	{
		public readonly JsonBehaviourSet Script;
		public JsonPlantBehaviour(JsonBehaviourSet script) { this.Script = script; }
		public override void OnInitialize(ModPlantContext ctx) { JsonBehaviourRunner.Run(this.Script, "onInitialize", ctx.Board, ctx.Plant, SpellEntityKind.Plant, 0); }
		public override void OnTick(ModPlantContext ctx) { int n = JsonBehaviourRunner.NextTick(ctx.Plant, "P"); JsonBehaviourRunner.Run(this.Script, "onTick", ctx.Board, ctx.Plant, SpellEntityKind.Plant, n); }
		public override void OnFire(ModPlantContext ctx, ref int theProjectileType, ref int theShots) { int n = JsonBehaviourRunner.NextTick(ctx.Plant, "F"); JsonBehaviourRunner.Run(this.Script, "onFire", ctx.Board, ctx.Plant, SpellEntityKind.Plant, n); }
		public override void OnClick(ModPlantContext ctx) { JsonBehaviourRunner.Run(this.Script, "onClick", ctx.Board, ctx.Plant, SpellEntityKind.Plant, 0); }
		public override void OnFormEnter(ModPlantContext ctx, int oldForm, int newForm) { JsonBehaviourRunner.Run(this.Script, "onFormEnter", ctx.Board, ctx.Plant, SpellEntityKind.Plant, 0); }
		public override void OnFormExit(ModPlantContext ctx, int leavingForm, int nextForm) { JsonBehaviourRunner.Run(this.Script, "onFormExit", ctx.Board, ctx.Plant, SpellEntityKind.Plant, 0); }
		public override void OnDie(ModPlantContext ctx) { JsonBehaviourRunner.Run(this.Script, "onDie", ctx.Board, ctx.Plant, SpellEntityKind.Plant, 0); }
	}
	/// <summary>纯 JSON 僵尸行为：behavior: { "onUpdate": {"interval":20,"effects":[...]}, "onSpawn":[...], "onDeath":[...] }。</summary>
	public sealed class JsonZombieBehaviour : ModZombieBehaviour
	{
		public readonly JsonBehaviourSet Script;
		public JsonZombieBehaviour(JsonBehaviourSet script) { this.Script = script; }
		public override void OnSpawn(ModZombieContext ctx) { JsonBehaviourRunner.Run(this.Script, "onSpawn", ctx.Board, ctx.Zombie, SpellEntityKind.Zombie, 0); }
		public override void OnUpdate(ModZombieContext ctx) { int n = JsonBehaviourRunner.NextTick(ctx.Zombie, "Z"); JsonBehaviourRunner.Run(this.Script, "onUpdate", ctx.Board, ctx.Zombie, SpellEntityKind.Zombie, n); }
		public override void OnDeath(ModZombieContext ctx) { JsonBehaviourRunner.Run(this.Script, "onDeath", ctx.Board, ctx.Zombie, SpellEntityKind.Zombie, 0); }
		public override bool OnTakeDamage(ModZombieContext ctx, ref int theDamage, ref uint theDamageFlags) { JsonBehaviourRunner.Run(this.Script, "onTakeDamage", ctx.Board, ctx.Zombie, SpellEntityKind.Zombie, 0); return false; }
	}
	/// <summary>纯 JSON 子弹行为：behavior: { "onUpdate": {"interval":1,"effects":[...]}, "onDie":[...], "onImpact":[...], "onPlantHit":[...] }。</summary>
	public sealed class JsonProjectileBehaviour : ModProjectileBehaviour
	{
		public readonly JsonBehaviourSet Script;
		public JsonProjectileBehaviour(JsonBehaviourSet script) { this.Script = script; }
		public override void OnInitialize(ModProjectileContext ctx) { JsonBehaviourRunner.Run(this.Script, "onInitialize", ctx.Board, ctx.Projectile, SpellEntityKind.Projectile, 0); }
		public override void OnUpdate(ModProjectileContext ctx) { int n = JsonBehaviourRunner.NextTick(ctx.Projectile, "J"); JsonBehaviourRunner.Run(this.Script, "onUpdate", ctx.Board, ctx.Projectile, SpellEntityKind.Projectile, n); }
		public override void OnImpact(ModProjectileContext ctx, ModZombieContext target, ref int damage) { JsonBehaviourRunner.Run(this.Script, "onImpact", ctx.Board, ctx.Projectile, SpellEntityKind.Projectile, 0); }
		public override void OnPlantHit(ModProjectileContext ctx, ModPlantContext plant, ref int damage) { JsonBehaviourRunner.Run(this.Script, "onPlantHit", ctx.Board, ctx.Projectile, SpellEntityKind.Projectile, 0); }
		public override void OnDie(ModProjectileContext ctx) { JsonBehaviourRunner.Run(this.Script, "onDie", ctx.Board, ctx.Projectile, SpellEntityKind.Projectile, 0); }
	}
}
