using System;
using System.Collections.Generic;
using System.Linq;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>效果抽象：Apply 是需求要求的“传入棋盘与法术对象”的生效入口；其余生命周期钩子可选重写。</summary>
	public abstract class SpellEffect
	{
		public virtual bool Validate(SpellContext ctx) { return true; }
		public virtual void OnChargeStart(SpellContext ctx) { }
		// 触发生命周期：OnChargeStart 负责布防（arm），OnFire 在条件/事件命中时执行实际效果。
		public virtual void OnChannelTick(SpellContext ctx) { }
		public virtual bool CanInterrupt(SpellContext ctx) { return true; }
		public abstract void Apply(SpellContext ctx);
		/// <summary>已生效实例读档后只重建运行时订阅。默认无操作，避免重放伤害、扣费等一次性效果。</summary>
		internal virtual void OnRestore(SpellContext ctx) { }
		public virtual void OnTick(SpellContext ctx) { }
		public virtual void OnFire(SpellContext ctx, object theTrigger) { }
		public virtual void OnExpire(SpellContext ctx) { }
		public virtual void OnInterrupt(SpellContext ctx) { }
		public virtual void OnRemove(SpellContext ctx) { }
	}

	/// <summary>代码定义轨：把委托包装成效果。</summary>
	public sealed class ActionEffect : SpellEffect
	{
		private readonly Action<SpellContext> mApply;
		private readonly Action<SpellContext> mTick;
		private readonly Func<SpellContext, bool> mValidate;
		public ActionEffect(Action<SpellContext> theApply, Action<SpellContext> theTick = null, Func<SpellContext, bool> theValidate = null)
		{ this.mApply = theApply; this.mTick = theTick; this.mValidate = theValidate; }
		public override bool Validate(SpellContext ctx) { return this.mValidate == null || this.mValidate(ctx); }
		public override void Apply(SpellContext ctx) { if (this.mApply != null) this.mApply(ctx); }
		public override void OnTick(SpellContext ctx) { if (this.mTick != null) this.mTick(ctx); }
	}

	/// <summary>顺序组合：每个钩子按子效果顺序转发。</summary>
	public sealed class CompositeEffect : SpellEffect
	{
		public readonly List<SpellEffect> Effects = new List<SpellEffect>();
		public CompositeEffect(params SpellEffect[] theEffects) { if (theEffects != null) for (int i = 0; i < theEffects.Length; i++) if (theEffects[i] != null) this.Effects.Add(theEffects[i]); }
		public CompositeEffect Add(SpellEffect e) { if (e != null) this.Effects.Add(e); return this; }
		public override bool Validate(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) if (!this.Effects[i].Validate(ctx)) return false; return true; }
		public override void OnChargeStart(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnChargeStart(ctx); }
		public override void OnChannelTick(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnChannelTick(ctx); }
		public override bool CanInterrupt(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) if (!this.Effects[i].CanInterrupt(ctx)) return false; return true; }
		public override void Apply(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].Apply(ctx); }
		internal override void OnRestore(SpellContext ctx) { foreach (var effect in Effects) effect.OnRestore(ctx); }
		public override void OnTick(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnTick(ctx); }
		public override void OnFire(SpellContext ctx, object theTrigger) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnFire(ctx, theTrigger); }
		public override void OnExpire(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnExpire(ctx); }
		public override void OnInterrupt(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnInterrupt(ctx); }
		public override void OnRemove(SpellContext ctx) { for (int i = 0; i < this.Effects.Count; i++) this.Effects[i].OnRemove(ctx); }
	}

	/// <summary>条件分支：每次钩子按当前上下文求值。</summary>
	public sealed class ConditionalEffect : SpellEffect
	{
		public Func<SpellContext, bool> Condition;
		public SpellEffect ThenEffect;
		public SpellEffect ElseEffect;
		public ConditionalEffect(Func<SpellContext, bool> theCondition, SpellEffect theThen, SpellEffect theElse = null) { this.Condition = theCondition; this.ThenEffect = theThen; this.ElseEffect = theElse; }
		private SpellEffect Pick(SpellContext ctx) { bool b = false; try { b = this.Condition == null || this.Condition(ctx); } catch { b = false; } return b ? this.ThenEffect : this.ElseEffect; }
		public override bool Validate(SpellContext ctx) { SpellEffect e = this.Pick(ctx); return e == null || e.Validate(ctx); }
		public override void OnChargeStart(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnChargeStart(ctx); }
		public override void OnChannelTick(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnChannelTick(ctx); }
		public override bool CanInterrupt(SpellContext ctx) { SpellEffect e = this.Pick(ctx); return e == null || e.CanInterrupt(ctx); }
		public override void Apply(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.Apply(ctx); }
		public override void OnTick(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnTick(ctx); }
		public override void OnFire(SpellContext ctx, object theTrigger) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnFire(ctx, theTrigger); }
		public override void OnExpire(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnExpire(ctx); }
		public override void OnInterrupt(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnInterrupt(ctx); }
		public override void OnRemove(SpellContext ctx) { SpellEffect e = this.Pick(ctx); if (e != null) e.OnRemove(ctx); }
	}

	/// <summary>延迟/引信组合：立即返回，到点后经运行时队列执行内层效果。</summary>
	public sealed class DelayedEffect : SpellEffect
	{
		public readonly int DelayTicks;
		public readonly SpellEffect Inner;
		public DelayedEffect(int theDelayTicks, SpellEffect theInner) { this.DelayTicks = Math.Max(0, theDelayTicks); this.Inner = theInner; }
		public override bool Validate(SpellContext ctx) { return this.Inner == null || this.Inner.Validate(ctx); }
		public override void Apply(SpellContext ctx)
		{
			if (this.Inner == null) return;
			if (this.DelayTicks <= 0) { this.Inner.Apply(ctx); return; }
			SpellSystem.ScheduleEffect(ctx, this.DelayTicks, this.Inner);
		}
	}

	/// <summary>装饰器：临时把效果倍率写入上下文再调用内层（强化=伤害×1.5）。</summary>
	public class ModifierEffect : SpellEffect
	{
		public readonly SpellEffect Inner;
		public float Multiplier = 1.5f;
		public ModifierEffect(float theMultiplier, SpellEffect theInner) { this.Multiplier = theMultiplier; this.Inner = theInner; }
		private void Run(SpellContext ctx, Action<SpellContext> action)
		{
			float old = 1f;
			object prev;
			bool had = ctx.Cast.Variables.TryGetValue("__effect_multiplier", out prev);
			if (had && prev is float) old = (float)prev;
			ctx.Cast.Variables["__effect_multiplier"] = old * this.Multiplier;
			try { action(ctx); }
			finally { if (had) ctx.Cast.Variables["__effect_multiplier"] = prev; else ctx.Cast.Variables.Remove("__effect_multiplier"); }
		}
		public override bool Validate(SpellContext ctx) { bool ok = true; this.Run(ctx, c => ok = this.Inner == null || this.Inner.Validate(c)); return ok; }
		public override void Apply(SpellContext ctx) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.Apply(c); }); }
		public override void OnTick(SpellContext ctx) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.OnTick(c); }); }
		public override void OnExpire(SpellContext ctx) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.OnExpire(c); }); }
		public override void OnRemove(SpellContext ctx) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.OnRemove(c); }); }
		public override void OnInterrupt(SpellContext ctx) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.OnInterrupt(c); }); }
		public override void OnFire(SpellContext ctx, object trigger) { this.Run(ctx, c => { if (this.Inner != null) this.Inner.OnFire(c, trigger); }); }
	}

	internal static class EffectMath
	{
		public static float Power(SpellContext ctx)
		{
			float p = 1f;
			if (ctx.Cast.Variables.TryGetValue("__effect_multiplier", out object v) && v is float) p *= (float)v;
			return p;
		}
		public static int ScaledDamage(SpellContext ctx, int baseAmount)
		{
			// 每张法术自行在效果数值/公式中定义成长与增伤，不再由全局属性统一放大。
			return Math.Max(0, (int)Math.Round(baseAmount * Power(ctx)));
		}
	}

	/// <summary>对已解析目标造成伤害（走统一伤害管线，自动受护甲/减伤/伤害事件）。</summary>
	public sealed class DamageEffect : SpellEffect
	{
		public int BaseDamage;
		/// <summary>可选伤害类型：等价于基伤公式结果（AdvancedDamageEffect 会设置）；普通伤害默认 Special。</summary>
		public DamageEffect(int theBaseDamage) { this.BaseDamage = Math.Max(0, theBaseDamage); }
		public override void Apply(SpellContext ctx)
		{
			int amount = EffectMath.ScaledDamage(ctx, this.BaseDamage);
			SpellTarget[] targets = ctx.Cast.Targets.ToArray();
			for (int i = 0; i < targets.Length; i++)
			{
				SpellTarget t = targets[i];
				if (!t.IsValid || !t.CanDamage) continue;
				t.Damage(amount, ctx.Cast);
			}
		}
	}

	public sealed class HealEffect : SpellEffect
	{
		public int BaseHeal;
		public HealEffect(int theBaseHeal) { this.BaseHeal = Math.Max(0, theBaseHeal); }
		public override void Apply(SpellContext ctx)
		{
			int amount = Math.Max(0, (int)Math.Round(this.BaseHeal * EffectMath.Power(ctx)));
			for (int i = 0; i < ctx.Cast.Targets.Count; i++)
			{
				SpellTarget t = ctx.Cast.Targets[i];
				if (t.IsValid && t.CanHeal) t.Heal(amount);
			}
		}
	}

	/// <summary>对已解析目标施加 ModStatusRegistry 状态；durationTicks<=0 用定义默认。</summary>
	public sealed class ApplyStatusEffect : SpellEffect
	{
		public string StatusId;
		public int DurationTicks;
		public int Stacks = 1;
		public ApplyStatusEffect(string theStatusId, int theDurationTicks = -1, int theStacks = 1) { this.StatusId = theStatusId; this.DurationTicks = theDurationTicks; this.Stacks = Math.Max(1, theStacks); }
		public override void Apply(SpellContext ctx)
		{
			for (int i = 0; i < ctx.Cast.Targets.Count; i++)
			{
				SpellTarget t = ctx.Cast.Targets[i];
				if (t.IsValid && t.CanStatus) t.ApplyStatus(this.StatusId, this.DurationTicks, this.Stacks, ctx.Cast);
			}
		}
	}

	public sealed class RemoveStatusEffect : SpellEffect
	{
		public string StatusId;
		public RemoveStatusEffect(string theStatusId) { this.StatusId = theStatusId; }
		public override void Apply(SpellContext ctx)
		{
			for (int i = 0; i < ctx.Cast.Targets.Count; i++) { SpellTarget t = ctx.Cast.Targets[i]; if (t.IsValid) t.RemoveStatus(this.StatusId); }
		}
	}

	/// <summary>瞬时摆放原版障碍（墓碑/坑洞/梯子）：纯位置施法。目标/数据由门面统一校验与派发事件。</summary>
	public sealed class PlacementEffect : SpellEffect
	{
		public ObstacleKind Kind;
		public string CustomDefinitionId;
		public PlacementEffect(ObstacleKind theKind) { this.Kind = theKind; }
		public PlacementEffect(string theCustomDefinitionId) { this.CustomDefinitionId = theCustomDefinitionId ?? string.Empty; }
		public override bool Validate(SpellContext ctx)
		{
			if (!ctx.Cast.Aim.Valid) return false;
			if (!string.IsNullOrEmpty(this.CustomDefinitionId)) return ctx.Board.CanPlaceObstacleAt(ctx.Cast.Aim.Row, ctx.Cast.Aim.Col);
			if (this.Kind == ObstacleKind.GraveStone) return ModNativeWorldApi.CanAddGraveStoneAt(ctx.Board.BoardObject, ctx.Cast.Aim.Row, ctx.Cast.Aim.Col);
			return ctx.Board.CanPlaceObstacleAt(ctx.Cast.Aim.Row, ctx.Cast.Aim.Col);
		}
		public override void Apply(SpellContext ctx)
		{
			if (!ctx.Cast.Aim.Valid) return;
			if (!string.IsNullOrEmpty(this.CustomDefinitionId))
			{
				ModGridItem item = ctx.Board.PlaceCustomObstacle(ctx.Cast.Aim.Row, ctx.Cast.Aim.Col, this.CustomDefinitionId);
				if (item != null) ctx.Cast.Variables["placement.custom"] = item;
			}
			else
			{
				ctx.Board.PlaceObstacle(ctx.Cast.Aim.Row, ctx.Cast.Aim.Col, this.Kind);
				ctx.Cast.Variables["placement.row"] = ctx.Cast.Aim.Row;
				ctx.Cast.Variables["placement.col"] = ctx.Cast.Aim.Col;
			}
		}
	}

	/// <summary>持续区域效果：每个 tick 周期对半径内实体结算伤害/状态/治疗；适用于毒雾、灼烧光环、尖刺同时代。</summary>
	public class ZoneEffect : SpellEffect
	{
		public float Radius;
		/// <summary>区域形状：Circle（默认）/Row/Column/Rectangle。</summary>
		public SpellAreaShape Shape = SpellAreaShape.Circle;
		public int Row = -1, Col = -1, MinRow = -1, MaxRow = -1, MinCol = -1, MaxCol = -1;
		public int DamagePerTick;
		public string StatusId = string.Empty;
		public int StatusTicks;
		public int StatusStacks = 1;
		public bool AffectZombies = true;
		public bool AffectPlants;
		public bool IncludeProjectiles;
		public bool IncludeCoins;
		public bool IncludeGridItems;
		public Func<SpellContext, SpellTarget, bool> ExtraFilter;
		public ZoneEffect(float theRadius, int theDamagePerTick = 0) { this.Radius = Math.Max(0f, theRadius); this.DamagePerTick = Math.Max(0, theDamagePerTick); }
		public override bool Validate(SpellContext ctx)
		{
			if (this.Shape == SpellAreaShape.Circle) return ctx.Cast.Aim.Valid;
			if (this.Shape == SpellAreaShape.Row) return this.Row >= 0 || ctx.Cast.Aim.Valid;
			if (this.Shape == SpellAreaShape.Column) return this.Col >= 0 || ctx.Cast.Aim.Valid;
			return this.MinRow >= 0 || this.MaxRow >= 0 || this.MinCol >= 0 || this.MaxCol >= 0 || ctx.Cast.Aim.Valid;
		}
		public virtual SpellTarget[] ResolveZone(SpellContext ctx)
		{
			List<SpellTarget> raw;
			if (this.Shape == SpellAreaShape.Circle)
			{
				AreaSelector area = new AreaSelector(SpellAreaShape.Circle, this.Radius);
				raw = area.Resolve(ctx.Board.BoardObject, ctx.Cast);
			}
			else
			{
				int aimRow = ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Row : 0, aimCol = ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Col : 0;
				int row = this.Row >= 0 ? this.Row : aimRow, col = this.Col >= 0 ? this.Col : aimCol;
				int r0 = this.MinRow >= 0 ? this.MinRow : row, r1 = this.MaxRow >= 0 ? this.MaxRow : row;
				int c0 = this.MinCol >= 0 ? this.MinCol : col, c1 = this.MaxCol >= 0 ? this.MaxCol : col;
				if (r0 > r1) { int tmp = r0; r0 = r1; r1 = tmp; } if (c0 > c1) { int tmp = c0; c0 = c1; c1 = tmp; }
				raw = new List<SpellTarget>();
				foreach (SpellTarget t in ctx.Board.GetAllTargets())
				{
					if (!t.IsValid) continue;
					bool hit;
					if (this.Shape == SpellAreaShape.Row) hit = t.Row == row;
					else if (this.Shape == SpellAreaShape.Column) hit = t.Col == col;
					else hit = t.Row >= r0 && t.Row <= r1 && t.Col >= c0 && t.Col <= c1;
					if (hit) raw.Add(t);
				}
			}
			List<SpellTarget> list = new List<SpellTarget>();
			for (int i = 0; i < raw.Count; i++)
			{
				SpellTarget t = raw[i];
				if (!t.IsValid) continue;
				if (t.Kind == SpellEntityKind.Zombie && !this.AffectZombies) continue;
				if (t.Kind == SpellEntityKind.Plant && !this.AffectPlants) continue;
				if (t.Kind == SpellEntityKind.Projectile && !this.IncludeProjectiles) continue;
				if (t.Kind == SpellEntityKind.Coin && !this.IncludeCoins) continue;
				if (t.Kind == SpellEntityKind.GridItem && !this.IncludeGridItems) continue;
				if (t.Kind == SpellEntityKind.LawnMower) continue;
				if (this.ExtraFilter != null && !this.ExtraFilter(ctx, t)) continue;
				list.Add(t);
			}
			return list.ToArray();
		}
		public override void Apply(SpellContext ctx)
		{
			// 区域法术初次生效即结算一次，之后每 tick 周期结算（周期间隔由生命周期控制）。
			this.OnTick(ctx);
		}
		public override void OnTick(SpellContext ctx)
		{
			SpellTarget[] targets = this.ResolveZone(ctx);
			for (int i = 0; i < targets.Length; i++)
			{
				SpellTarget t = targets[i];
				if (!t.IsValid) continue;
				if (this.DamagePerTick > 0 && t.CanDamage)
				{
					int dmg = Math.Max(0, (int)Math.Round(this.DamagePerTick * EffectMath.Power(ctx)));
					t.Damage(dmg, ctx.Cast);
				}
				if (!string.IsNullOrEmpty(this.StatusId) && t.IsValid && t.CanStatus) t.ApplyStatus(this.StatusId, this.StatusTicks, this.StatusStacks, ctx.Cast);
				if (ctx.Cast != null && ctx.Cast.Definition != null && ctx.Cast.Definition.Tags != null && ctx.Cast.Definition.Tags.Length > 0 && ctx.Board != null && t.IsValid)
				{
					try { ReactionRegistry.ProcessSpellTags(ctx.Board.BoardObject, t, ctx.Cast.Definition.Tags, SpellSystem.GetCurrentTick(ctx.Board.BoardObject)); } catch { }
				}
			}
		}
	}

	/// <summary>召唤僵尸：走现有出怪管线（ModContentRegistry.SpawnZombieAt 自定义原型，底层原版 AddZombieInRow）。重复/周期模式每次 Apply/OnTick 生成 Count 只。</summary>
	public sealed class SpawnEffect : SpellEffect
	{
		public string ArchetypeId;
		public int Count = 1;
		public bool AtAim = true;
		public int Row = -1;
		public int PixelXOffset;
		public SpawnEffect(string theArchetypeId, int theCount = 1) { this.ArchetypeId = theArchetypeId ?? string.Empty; this.Count = Math.Max(1, theCount); }
		private void Spawn(SpellContext ctx)
		{
			int arch = ModContentRegistry.GetZombieArchetypeId(this.ArchetypeId);
			if (arch <= 0) { SpellLogger.Warn("SpawnEffect: archetype not registered: " + this.ArchetypeId); return; }
			int r = this.Row >= 0 ? this.Row : (ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Row : 0);
			// SpellAimPoint.X 为逻辑虚拟屏坐标，SpawnZombieAt 接收设计像素 X。
			float aimDesignX = this.AtAim && ctx.Cast.Aim.Valid ? ModNativeWorldApi.ScreenToDesignX(ctx.Board.BoardObject, ctx.Cast.Aim.X) : ModNativeWorldApi.GridToDesignX(ctx.Board.BoardObject, 0, r);
			int px = (int)Math.Round(aimDesignX) + this.PixelXOffset;
			for (int i = 0; i < this.Count; i++) ModContentRegistry.SpawnZombieAt(ctx.Board.BoardObject, r, px, arch);
		}
		public override bool Validate(SpellContext ctx) { return ModContentRegistry.GetZombieArchetypeId(this.ArchetypeId) > 0 && (this.Row >= 0 || ctx.Cast.Aim.Valid); }
		public override void Apply(SpellContext ctx) { this.Spawn(ctx); }
		public override void OnTick(SpellContext ctx) { this.Spawn(ctx); }
	}

	/// <summary>阳光雨：每次生效在随机格位生成 MOD 自定义阳光投影（ModCoinApi）。</summary>
	public sealed class SunRainEffect : SpellEffect
	{
		public string CoinDefinitionId;
		public int DropsPerTick = 2;
		public int InitialRows = -1;
		public SunRainEffect(string theCoinDefinitionId, int theDropsPerTick = 2) { this.CoinDefinitionId = theCoinDefinitionId ?? string.Empty; this.DropsPerTick = Math.Max(1, theDropsPerTick); }
		private void Drop(SpellContext ctx)
		{
			if (ModCoinApi.GetCoinDefinition(this.CoinDefinitionId) == null) return;
			int cols = Math.Max(1, ctx.Board.Columns), rows = Math.Max(1, ctx.Board.Rows);
			for (int i = 0; i < this.DropsPerTick; i++)
			{
				int row = ctx.Rng.Next(0, rows);
				int col = ctx.Rng.Next(0, cols);
				// ModCoinApi.Spawn 接收设计像素坐标；随机偏移与起始高度沿用设计像素尺度。
				float x = ModNativeWorldApi.GridToDesignX(ctx.Board.BoardObject, col, row) + ctx.Rng.Next(10, 55);
				float y = -20f - ctx.Rng.Next(0, 60);
				ModCoinApi.Spawn(ctx.Board.BoardObject, this.CoinDefinitionId, x, ctx.Rng.Next(0, 150) + y, 0f, 1.2f);
			}
		}
		public override void Apply(SpellContext ctx) { this.Drop(ctx); }
		public override void OnTick(SpellContext ctx) { this.Drop(ctx); }
	}

	/// <summary>播放视觉特效：通过 SpellSystem.VfxPlayed 事件及活动特效列表供 UI/第三方渲染，不依赖游戏内部渲染管线。</summary>
	public sealed class PlayVfxEffect : SpellEffect
	{
		public string VfxId;
		public PlayVfxEffect(string theVfxId) { this.VfxId = theVfxId ?? string.Empty; }
		public override void Apply(SpellContext ctx) { SpellSystem.PlayVfx(ctx, this.VfxId); }
	}

	/// <summary>闪电链：瞬发但在最近目标间跳跃，visited 防环。目标顺序由 ChainSelector 解析。</summary>
	public sealed class ChainDamageEffect : SpellEffect
	{
		public int Jumps = 3;
		public float JumpRadius = 300f;
		public int BaseDamage = 32;
		public string StatusId = string.Empty;
		public int StatusTicks;
		public ChainDamageEffect(int theJumps, float theJumpRadius, int theBaseDamage) { this.Jumps = Math.Max(1, theJumps); this.JumpRadius = Math.Max(0f, theJumpRadius); this.BaseDamage = Math.Max(0, theBaseDamage); }
		public override void Apply(SpellContext ctx)
		{
			List<SpellTarget> chain;
			Func<SpellTarget, bool> pred = delegate(SpellTarget t) { return t.Kind == SpellEntityKind.Zombie && t.IsValid && t.Zombie.IsAlive; };
			if (ctx.Cast.Targets.Count >= 2) chain = ctx.Cast.Targets.Where(pred).ToList();
			else chain = new ChainSelector(this.Jumps, this.JumpRadius, pred).Resolve(ctx.Board.BoardObject, ctx.Cast).Where(pred).ToList();
			if (chain.Count == 0) chain = ctx.Cast.Targets.Where(pred).ToList();
			int amount = EffectMath.ScaledDamage(ctx, this.BaseDamage);
			for (int i = 0; i < chain.Count; i++)
			{
				SpellTarget t = chain[i];
				if (!t.IsValid) continue;
				t.Damage(amount, ctx.Cast);
				if (!string.IsNullOrEmpty(this.StatusId) && t.IsValid) t.ApplyStatus(this.StatusId, this.StatusTicks, 1, ctx.Cast);
				SpellSystem.PlayVfxAt(ctx, "chain_arc", t.X, t.Y);
			}
		}
	}

	/// <summary>法术汲取：将本行敌方子弹吸收并转化为阳光投影（击杀子弹 → ModCoinApi.Spawn）。</summary>
	public sealed class AbsorbProjectilesEffect : SpellEffect
	{
		public string SunCoinId;
		public int SunPerProjectile = 15;
		public bool FromZombieOnly = true;
		public AbsorbProjectilesEffect(string theSunCoinId, int theSunPerProjectile = 15) { this.SunCoinId = theSunCoinId ?? string.Empty; this.SunPerProjectile = Math.Max(0, theSunPerProjectile); }
		public override void Apply(SpellContext ctx)
		{
			SpellTarget[] all = ctx.Cast.Targets.Count > 0 ? ctx.Cast.Targets.ToArray() : ctx.Board.GetProjectiles();
			int row = ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Row : -1;
			int absorbed = 0;
			for (int i = 0; i < all.Length; i++)
			{
				SpellTarget t = all[i];
				if (!t.IsValid || t.Kind != SpellEntityKind.Projectile) continue;
				if (this.FromZombieOnly && !t.Projectile.IsFromZombie) continue;
				if (row >= 0 && t.Projectile.Row != row) continue;
				// SpellTarget.X/Y 为逻辑虚拟屏坐标；ModCoinApi.Spawn 接收设计像素坐标。
				float x = ModNativeWorldApi.ScreenToDesignX(ctx.Board.BoardObject, t.X), y = ModNativeWorldApi.ScreenToDesignY(ctx.Board.BoardObject, t.Y);
				if (t.Kill(ctx.Cast))
				{
					absorbed++;
					if (!string.IsNullOrEmpty(this.SunCoinId) && ModCoinApi.GetCoinDefinition(this.SunCoinId) != null)
					{
						ModCoin coin = ModCoinApi.Spawn(ctx.Board.BoardObject, this.SunCoinId, x, y, 0f, -1.5f);
			// 阳光值存实体 KV（v4 随金币持久化），不再复用 Timer2 计时器字段。
			if (coin != null) ModSaveApi.SetEntityData(coin, "sun_value", Math.Max(1, this.SunPerProjectile).ToString(System.Globalization.CultureInfo.InvariantCulture));
					}
				}
			}
			ctx.Cast.Variables["absorbedProjectiles"] = absorbed;
		}
	}

	/// <summary>点金术：收集已解析的金币（原版 Coin 走 Collect，自定义 ModCoin 走 Collect），自动结算各自货币。</summary>
	public sealed class CollectCoinsEffect : SpellEffect
	{
		public int BonusSunPerCoin;
		public CollectCoinsEffect(int theBonusSunPerCoin = 0) { this.BonusSunPerCoin = Math.Max(0, theBonusSunPerCoin); }
		public override void Apply(SpellContext ctx)
		{
			int n = 0;
			for (int i = 0; i < ctx.Cast.Targets.Count; i++)
			{
				SpellTarget t = ctx.Cast.Targets[i];
				if (!t.IsValid || !t.CanCollect) continue;
				if (t.Collect()) { n++; if (this.BonusSunPerCoin > 0) ctx.Board.AddSun(this.BonusSunPerCoin); }
			}
			ctx.Cast.Variables["collectedCoins"] = n;
		}
	}

	/// <summary>净化术：移除已解析区域内的格位物品（自定义 Remove / 原版 GridItemDie），并派发 ObstacleRemoved。</summary>
	public sealed class PurifyObstaclesEffect : SpellEffect
	{
		public bool RemoveVanilla = true;
		public bool RemoveCustom = true;
		public override void Apply(SpellContext ctx)
		{
			int n = 0;
			for (int i = 0; i < ctx.Cast.Targets.Count; i++)
			{
				SpellTarget t = ctx.Cast.Targets[i];
				if (!t.IsValid || t.Kind != SpellEntityKind.GridItem) continue;
				ObstacleInfo info = t.GridItem != null ? ObstacleInfo.FromCustom(t.GridItem) : (t.VanillaItem is ModNativeGridItemHandle ? ObstacleInfo.FromHandle((ModNativeGridItemHandle)t.VanillaItem) : ObstacleInfo.None);
				if (info.IsCustom && !this.RemoveCustom) continue;
				if (!info.IsCustom && !this.RemoveVanilla) continue;
				if (t.Kill(ctx.Cast))
				{
					n++;
					if (info.Exists) SpellSystem.RaiseObstacleRemoved(ctx.Board, t.Row, t.Col, info);
				}
			}
			ctx.Cast.Variables["purifiedObstacles"] = n;
		}
	}
}
