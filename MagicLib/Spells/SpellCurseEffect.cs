using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>诅咒术效果：目标持续受“易伤”增幅（受到的伤害 +Amplify）；受击时记录并周期性向附近敌人反弹 ReflectRatio 的伤害。订阅随到期/驱散/打断清理。</summary>
	public sealed class CurseEffect : SpellEffect
	{
		private sealed class PendingReflect
		{
			public float X, Y, Amount;
			public string ExcludeKey = string.Empty;
		}
		private sealed class CurseState
		{
			public bool Active;
			public SpellCast Cast;
			public object Board;
			public readonly HashSet<string> TargetKeys = new HashSet<string>(StringComparer.Ordinal);
			public readonly List<PendingReflect> Pending = new List<PendingReflect>();
			public Action<ModZombieDamageContext> ZombieHandler;
			public Action<ModPlantDamageContext> PlantHandler;
		}
		public string StatusId = "cursed";
		public int StatusTicks = 220;
		public float Amplify = 0.25f;
		public float ReflectRatio = 0.35f;
		public float ReflectRadius = 260f;
		private const string StateVar = "__curse_state";

		public override void Apply(SpellContext ctx) => Bind(ctx, true);
		internal override void OnRestore(SpellContext ctx) => Bind(ctx, false);

		private void Bind(SpellContext ctx, bool applyStatus)
		{
			if (ctx.Cast == null) return;
			CurseState state;
			object existing;
			if (ctx.Cast.Variables.TryGetValue(StateVar, out existing) && existing is CurseState && ((CurseState)existing).Active)
			{
				state = (CurseState)existing;
				if (!applyStatus) return;
				for (int i = 0; i < ctx.Cast.Targets.Count; i++)
				{
					SpellTarget t = ctx.Cast.Targets[i];
					if (!t.IsValid || !t.CanStatus) continue;
					state.TargetKeys.Add(CurseEffect.KeyOf(t));
					t.ApplyStatus(this.StatusId, this.StatusTicks, 1, ctx.Cast);
				}
				return;
			}
			state = new CurseState { Active = true, Cast = ctx.Cast, Board = ctx.Cast.BoardObject };
			ctx.Cast.Variables[StateVar] = state;
			ctx.Cast.Variables["curse.amplify"] = Amplify;
			ctx.Cast.Variables["curse.reflect"] = ReflectRatio;
			ctx.Cast.Variables["curse.radius"] = ReflectRadius;
			for (int i = 0; i < ctx.Cast.Targets.Count; i++)
			{
				SpellTarget t = ctx.Cast.Targets[i];
				if (!t.IsValid || !t.CanStatus) continue;
				state.TargetKeys.Add(CurseEffect.KeyOf(t));
				if (applyStatus) t.ApplyStatus(this.StatusId, this.StatusTicks, 1, ctx.Cast);
			}
			if (state.TargetKeys.Count == 0) { state.Active = false; return; }
			float amplify = this.Amplify;
			state.ZombieHandler = delegate(ModZombieDamageContext d)
			{
				if (!state.Active || d == null || d.Kind == ModZombieDamageKind.StatusEffect) return;
				string key = "Z:" + RuntimeHelpers.GetHashCode(d.Zombie);
				if (!state.TargetKeys.Contains(key)) return;
				int original = d.Amount;
				if (amplify > 0f) d.Amount = original + Math.Max(1, (int)Math.Round(original * amplify));
				if (this.ReflectRatio > 0f && original > 0) lock (state.Pending) state.Pending.Add(new PendingReflect { X = d.Zombie is ModZombieView ? 0f : 0f, Y = 0f, Amount = original * this.ReflectRatio, ExcludeKey = key });
			};
			state.PlantHandler = delegate(ModPlantDamageContext d)
			{
				if (!state.Active || d == null || d.Kind == ModPlantDamageKind.StatusEffect) return;
				string key = "P:" + RuntimeHelpers.GetHashCode(d.Plant);
				if (!state.TargetKeys.Contains(key)) return;
				int original = d.Amount;
				if (amplify > 0f) d.Amount = original + Math.Max(1, (int)Math.Round(original * amplify));
				if (this.ReflectRatio > 0f && original > 0) lock (state.Pending) state.Pending.Add(new PendingReflect { X = 0f, Y = 0f, Amount = original * this.ReflectRatio, ExcludeKey = key });
			};
			ModZombieDamageApi.ZombieTakingDamage += state.ZombieHandler;
			ModPlantDamageApi.PlantTakingDamage += state.PlantHandler;
		}

		private static string KeyOf(SpellTarget t)
		{
			if (t.Kind == SpellEntityKind.Plant) return "P:" + RuntimeHelpers.GetHashCode(t.Plant.Plant);
			if (t.Kind == SpellEntityKind.Zombie) return "Z:" + RuntimeHelpers.GetHashCode(t.Zombie.Zombie);
			return string.Empty;
		}

		public override void OnTick(SpellContext ctx)
		{
			CurseState state = this.GetState(ctx);
			if (state == null || !state.Active) return;
			List<PendingReflect> pending;
			lock (state.Pending) { if (state.Pending.Count == 0) return; pending = new List<PendingReflect>(state.Pending); state.Pending.Clear(); }
			// 找回每个目标的坐标：优先取当前存活目标。
			SpellBoard board = new SpellBoard(state.Board);
			SpellTarget[] zombies = board.GetZombies();
			if (zombies.Length == 0) return;
			float reflectScreen = ModNativeWorldApi.DesignToScreenLength(state.Board, this.ReflectRadius);
			for (int p = 0; p < pending.Count; p++)
			{
				PendingReflect rec = pending[p];
				float srcX = rec.X, srcY = rec.Y;
				for (int i = 0; i < ctx.Cast.Targets.Count; i++)
				{
					SpellTarget t = ctx.Cast.Targets[i];
					if (t.IsValid && string.Equals(KeyOf(t), rec.ExcludeKey, StringComparison.Ordinal)) { srcX = t.VisualCenterX; srcY = t.VisualCenterY; break; }
				}
				SpellTarget best = default(SpellTarget); float bestDist = float.MaxValue;
				for (int z = 0; z < zombies.Length; z++)
				{
					SpellTarget cand = zombies[z];
					if (!cand.IsValid || !cand.Zombie.IsAlive) continue;
					if (string.Equals(KeyOf(cand), rec.ExcludeKey, StringComparison.Ordinal)) continue;
					// 反射范围按图像/原版碰撞箱到源目标图像中心的最短距离判定。
					float dist = cand.DistanceToPoint(srcX, srcY);
					if (dist > reflectScreen || dist >= bestDist) continue;
					bestDist = dist; best = cand;
				}
				if (best.IsValid)
				{
					int amount = Math.Max(1, (int)Math.Round(rec.Amount));
					best.Damage(amount, ctx.Cast);
					SpellSystem.PlayVfxAt(ctx.Board, "curse_reflect", best.X, best.Y);
					object count; ctx.Cast.Variables.TryGetValue("curse.reflected", out count); ctx.Cast.Variables["curse.reflected"] = (count is int ? (int)count : 0) + 1;
				}
			}
		}

		private CurseState GetState(SpellContext ctx)
		{
			object v;
			return ctx.Cast != null && ctx.Cast.Variables.TryGetValue(StateVar, out v) ? v as CurseState : null;
		}

		private void Cleanup(SpellContext ctx)
		{
			CurseState state = this.GetState(ctx);
			if (state == null) return;
			state.Active = false;
			if (state.ZombieHandler != null) { try { ModZombieDamageApi.ZombieTakingDamage -= state.ZombieHandler; } catch { } state.ZombieHandler = null; }
			if (state.PlantHandler != null) { try { ModPlantDamageApi.PlantTakingDamage -= state.PlantHandler; } catch { } state.PlantHandler = null; }
			if (ctx.Cast != null) ctx.Cast.Variables.Remove(StateVar);
		}

		public override void OnExpire(SpellContext ctx) { this.Cleanup(ctx); }
		public override void OnRemove(SpellContext ctx) { this.Cleanup(ctx); }
		public override void OnInterrupt(SpellContext ctx) { this.Cleanup(ctx); }
	}
}
