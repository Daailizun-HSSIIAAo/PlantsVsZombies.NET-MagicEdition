using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Gameplay;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>代码法术渲染上下文：Render 在法术卡图片/详情大图需要绘制时被调用；可自行绘制，也可调用 DrawDefaultImage/DrawArt/DrawAtlasImage。</summary>
	public sealed class SpellRenderContext
	{
		public ModUIRect Rect;
		public ModDrawContext Draw;
		public Spell Spell;
		public SpellDefinition Definition;
		public SpellSchool School;
		public bool IsDetail;

		/// <summary>使用所属派系注册的默认图像（不递归回本法术的 Render）。</summary>
		public bool DrawDefaultImage() { MagicSpellArtResolver.DrawSchoolDefault(this.Definition, this.Rect, this.Draw, this.IsDetail); return true; }
		/// <summary>绘制已注册 MOD 美术图片。</summary>
		public bool DrawArt(string artId, int frameIndex = 0) { return !string.IsNullOrEmpty(artId) && ModDrawApi.DrawImageStretched(artId, this.Rect.X, this.Rect.Y, this.Rect.Width, this.Rect.Height, frameIndex); }
		/// <summary>绘制原版图集图片（例如 IMAGE_ALMANAC_*）。</summary>
		public bool DrawAtlasImage(string imageId) { return !string.IsNullOrEmpty(imageId) && ModDrawApi.DrawAtlasImageStretched(imageId, this.Rect.X, this.Rect.Y, this.Rect.Width, this.Rect.Height); }
	}

	/// <summary>
	/// 世界释放渲染上下文：法术被释放时每帧为活跃施法调用 RenderCast；施法结束/瞬间生效后还会在余辉期间调用（IsAfterglow=true）。
	/// 可在目标位置绘制法阵、范围圈、光束、弹道、进度环等；内置 DrawMagicCircle 等辅助。
	/// </summary>
	public sealed class SpellCastRenderContext
	{
		public Spell Spell;
		public SpellDefinition Definition;
		public SpellCast Cast;
		public SpellBoard Board;
		public ModDrawContext Draw;
		public SpellAimPoint Aim;
		public int CurrentTick, StartedTick, AgeTicks, RemainingTicks, TriggerCount;
		public float X, Y;
		public int Level { get { return this.Cast != null ? this.Cast.Level : 1; } }
		public SexyColor Accent = new SexyColor(190, 160, 255);
		public bool IsActive, IsAfterglow, IsCharging, IsDelayed, IsProjectile;
		/// <summary>0..1 释放进度：吟唱按 CastTime；持续/延迟按持续时间推进；余辉为 1。</summary>
		public float Progress
		{
			get
			{
				if (this.IsAfterglow) return 1f;
				int span = 0;
				if (this.IsCharging && this.Definition != null) span = Math.Max(1, this.Definition.CastTimeTicks > 0 ? this.Definition.CastTimeTicks : (this.Definition.Lifecycle != null ? Math.Max(this.Definition.Lifecycle.DelayedTicks, this.Definition.Lifecycle.DurationTicks) : 1));
				else if (this.Cast != null && this.Cast.ExpiresAtTick > this.StartedTick) span = this.Cast.ExpiresAtTick - this.StartedTick;
				if (span <= 0) return 1f;
				return Math.Max(0f, Math.Min(1f, (float)(this.CurrentTick - this.StartedTick) / span));
			}
		}
		public void DrawLine(float x1, float y1, float x2, float y2, int thickness, SexyColor color) { ModDrawApi.DrawLine((int)x1, (int)y1, (int)x2, (int)y2, Math.Max(1, thickness), color); }
		public void DrawGlow(int radius, SexyColor color) { if (radius > 0) ModUIPaint.Circle((int)this.X, (int)this.Y, radius, color); }
		/// <summary>在目标位置绘制圆环。</summary>
		public void DrawRing(int radius, SexyColor color, int thickness = 2) { if (radius <= 0) return; int cx = (int)this.X, cy = (int)this.Y; int n = 40; for (int i = 0; i < n; i++) { double a0 = i * Math.PI * 2 / n, a1 = (i + 1) * Math.PI * 2 / n; ModDrawApi.DrawLine(cx + (int)(Math.Cos(a0) * radius), cy + (int)(Math.Sin(a0) * radius), cx + (int)(Math.Cos(a1) * radius), cy + (int)(Math.Sin(a1) * radius), Math.Max(1, thickness), color); } }
		/// <summary>在目标位置绘制旋转法阵：双层法阵环、虚线符文环、星形连线与光晕。spin 为弧度旋转量。</summary>
		public void DrawMagicCircle(int radius, SexyColor color, float spin = 0f)
		{
			if (radius <= 0) return;
			int cx = (int)this.X, cy = (int)this.Y;
			ModUIPaint.Circle(cx, cy, radius, new SexyColor(color.mRed, color.mGreen, color.mBlue, 24));
			ModUIPaint.Circle(cx, cy, Math.Max(4, radius * 2 / 3), new SexyColor(color.mRed, color.mGreen, color.mBlue, 18));
			this.DrawRing(radius, color, 2);
			this.DrawRing(Math.Max(4, radius - 4), new SexyColor(255, 245, 220, 140), 1);
			this.DrawRing(Math.Max(3, radius * 3 / 4), new SexyColor(color.mRed, color.mGreen, color.mBlue, 200), 1);
			// 外圈 12 段旋转弧线（符文字段）
			for (int i = 0; i < 12; i++)
			{
				double a0 = spin + i * Math.PI / 6 + 0.10, a1 = spin + i * Math.PI / 6 + 0.38;
				int r0 = radius - 12, r1 = radius - 12;
				if (r0 <= 2) continue;
				ModDrawApi.DrawLine(cx + (int)(Math.Cos(a0) * r0), cy + (int)(Math.Sin(a0) * r0), cx + (int)(Math.Cos(a1) * r1), cy + (int)(Math.Sin(a1) * r1), 2, new SexyColor(255, 244, 210, 210));
			}
			// 内圈双三角星阵
			int starR = Math.Max(6, radius * 3 / 4);
			for (int i = 0; i < 6; i++)
			{
				double a0 = spin * 1.5 + i * Math.PI / 3, a1 = spin * 1.5 + (i + 2) * Math.PI / 3;
				ModDrawApi.DrawLine(cx + (int)(Math.Cos(a0) * starR), cy + (int)(Math.Sin(a0) * starR), cx + (int)(Math.Cos(a1) * starR), cy + (int)(Math.Sin(a1) * starR), 1, new SexyColor(color.mRed, color.mGreen, color.mBlue, 190));
			}
			ModUIPaint.Circle(cx, cy, Math.Max(3, radius / 10), new SexyColor(255, 244, 210, 210));
		}
		/// <summary>用当前派系主色绘制法阵。</summary>
		public void DrawDefaultMagicCircle(int radius, float spin = 0f) { this.DrawMagicCircle(radius, this.Accent, spin); }
	}

	/// <summary>代码法术副作用上下文：副作用负责实际效果并在其中处理费用（先调用 PayCost 再执行效果）。</summary>
	public sealed class SpellSideEffectContext
	{
		public Spell Spell;
		public SpellDefinition Definition;
		public SpellContext Context;
		public SpellCast Cast { get { return this.Context != null ? this.Context.Cast : null; } }
		public SpellBoard Board { get { return this.Context != null ? this.Context.Board : null; } }
		public object BoardObject { get { return this.Context != null ? this.Context.TheBoard : null; } }
		public SpellAimPoint Aim { get { return this.Cast != null ? this.Cast.Aim : default(SpellAimPoint); } }
		public List<SpellTarget> Targets { get { return this.Cast != null ? this.Cast.Targets : new List<SpellTarget>(); } }
		public List<SpellCaster> Casters { get { return this.Cast != null ? this.Cast.Casters : new List<SpellCaster>(); } }
		public int CurrentTick { get { return SpellSystem.GetCurrentTick(this.BoardObject); } }
		public int Level { get { return this.Cast != null ? this.Cast.Level : 1; } }
		/// <summary>true 表示费用已在本副作用中支付（或已确认免费/被拦截器豁免）。</summary>
		public bool CostPaid;
		public bool Failed;
		public string FailureReason = string.Empty;

		/// <summary>声明该法术无需支付 Definition.Cost。</summary>
		public bool NoCost() { if (this.Cast != null) this.Cast.Paid = true; this.CostPaid = true; return true; }
		/// <summary>只检查是否付得起，不扣费；供副作用内部先做无副作用校验。</summary>
		public bool CanAffordCost(SpellCost explicitCost = null)
		{
			SpellCost cost = explicitCost ?? (this.Definition != null ? this.Definition.Cost : null);
			if (cost == null || cost is NoneCost) return true;
			if (this.Cast != null && this.Cast.Variables.TryGetValue("__code_cost_waived", out object w) && w is bool && (bool)w) return true;
			try { return cost.CanAfford(this.BoardObject, this.Cast); } catch (Exception ex) { SpellLogger.Warn("SideEffect CanAffordCost exception: " + ex.Message); return false; }
		}
		/// <summary>在副作用中支付费用；Definition.Cost 为 null/NoneCost、或 Pay 拦截器宣布 CostWaived 时直接通过。失败时设置 Failed/CancellationReason 并返回 false。</summary>
		public bool PayCost(SpellCost explicitCost = null)
		{
			if (this.CostPaid) return true;
			SpellCost cost = explicitCost ?? (this.Definition != null ? this.Definition.Cost : null);
			if (cost == null || cost is NoneCost) { if (this.Cast != null) this.Cast.Paid = true; this.CostPaid = true; return true; }
			if (this.Cast != null && this.Cast.Variables.TryGetValue("__code_cost_waived", out object waived) && waived is bool && (bool)waived) { this.Cast.Paid = true; this.CostPaid = true; return true; }
			bool ok = false;
			try { ok = cost.CanAfford(this.BoardObject, this.Cast) && cost.TryPay(this.BoardObject, this.Cast); }
			catch (Exception ex) { SpellLogger.Warn("SideEffect PayCost exception: " + ex.Message); ok = false; }
			if (!ok) { this.Fail("cannot-afford"); return false; }
			if (this.Cast != null) this.Cast.Paid = true;
			this.CostPaid = true; return true;
		}
		/// <summary>在副作用内主动退款（通常由框架在打断/移除时自动处理已支付的 Definition.Cost）。</summary>
		public void RefundCost()
		{
			SpellCost cost = this.Definition != null ? this.Definition.Cost : null;
			if (cost == null || this.Cast == null || !this.Cast.Paid || this.Cast.Refunded) return;
			try { cost.Refund(this.BoardObject, this.Cast); this.Cast.Refunded = true; this.CostPaid = false; }
			catch (Exception ex) { SpellLogger.Warn("SideEffect RefundCost exception: " + ex.Message); }
		}
		/// <summary>让本次副作用失败：不会触发效果，框架以失败结束该次施法。</summary>
		public void Fail(string reason) { this.Failed = true; this.FailureReason = string.IsNullOrEmpty(reason) ? "side-effect-failed" : reason; if (this.Cast != null) this.Cast.Variables["__side_effect_failed"] = this.FailureReason; }
		public void AwardUnlock() { if (this.Cast != null) this.Cast.Variables["__code_award_unlock"] = 1; }
	}

	/// <summary>
	/// 代码法术抽象基类：只要求实现两个抽象函数——Render（界面/图鉴绘制）与 SideEffect（实际效果；费用在副作用内通过 PayCost/NoCost 处理）。
	/// 构造后 Definition 自动注册到所属程序集 Owner；Definition.Image 由 Render 驱动，Definition.Effect 由 SideEffect 驱动，即可复用图鉴、释放、绑定、自动施法、打断、存档与反应全管线。
	/// 示例：
	///   public sealed class Ember : Spell {
	///       public Ember() : base(new SpellDefinition { Id="my_mod:ember", Name="余烬", Cost=new SunCost(25), Targeting=SpellTargetingMode.None, Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = SpellBinding.Board } }) {}
	///       public override void Render(SpellRenderContext ctx) { ctx.DrawDefaultImage(); }
	///       public override void SideEffect(SpellSideEffectContext ctx) { if (!ctx.PayCost()) return; ctx.Board.AddSun(10); }
	///   }
	/// </summary>
	public abstract class Spell
	{
		public SpellDefinition Definition { get; private set; }

		protected Spell(SpellDefinition theDefinition)
		{
			if (theDefinition == null) throw new ArgumentNullException("theDefinition");
			this.Definition = theDefinition;
			this.Definition.CostManagedBySideEffect = true;
			this.Definition.CodeSpell = this;
			this.Definition.Effect = new SpellSideEffectAdapter(this);
			this.Definition.Image = SpellImageDefinition.Draw(delegate(SpellImageContext image)
			{
				SpellRenderContext rc = new SpellRenderContext { Rect = image.Rect, Draw = image.Draw, Spell = this, Definition = this.Definition, School = image.School, IsDetail = image.IsDetail };
				try { this.Render(rc); }
				catch (Exception ex) { SpellLogger.Warn("Spell.Render exception (" + (this.Definition.Id ?? "?") + "): " + ex.Message); rc.DrawDefaultImage(); }
			});
		}

		/// <summary>抽象函数 1：渲染法术图像/外观（卡框图片、图鉴大图）。</summary>
		public abstract void Render(SpellRenderContext context);
		/// <summary>抽象函数 2：执行真实副作用；费用也必须在其中处理（通常首行 if (!ctx.PayCost()) return;）。</summary>
		public abstract void SideEffect(SpellSideEffectContext context);
		/// <summary>可选重写：法术释放时的世界渲染（目标位置法阵/范围/光束/进度等），活跃施法每帧及瞬间生效后的余辉期间调用。</summary>
		public virtual void RenderCast(SpellCastRenderContext context) { }
		/// <summary>释放选择方式：对象 / 格子 / 任意位置；Default 时按 Definition.Targeting 或 JSON release.mode 推导。</summary>
		public virtual SpellReleaseMode ReleaseMode { get { return this.Definition.ReleaseRule != null ? this.Definition.ReleaseRule.Mode : SpellReleaseMode.Default; } }
		/// <summary>释放落点是否允许（可检查对象/格子/场地与自定义 predicate）；默认使用 JSON ReleaseRule。</summary>
		public virtual bool CanReleaseAt(SpellReleaseContext context) { return this.Definition.ReleaseRule == null || this.Definition.ReleaseRule.Allow(context); }
		/// <summary>自定义释放选择渲染：返回 true 表示已完整绘制并接管默认选择框/准星渲染；默认使用 ReleaseRule.Renderer 或框架默认渲染。</summary>
		public virtual bool RenderRelease(SpellReleaseRenderContext context)
		{
			if (this.Definition.ReleaseRule != null && this.Definition.ReleaseRule.Renderer != null) { try { return this.Definition.ReleaseRule.Renderer(context); } catch (Exception ex) { SpellLogger.Warn("Spell.RenderRelease exception: " + ex.Message); } }
			return false;
		}
		/// <summary>自定义释放范围圈：返回 true 表示已完整绘制并接管默认范围圈；默认使用 Definition.Preview.RangeRenderer。</summary>
		public virtual bool RenderPreviewRange(SpellPreviewRenderContext context)
		{
			if (this.Definition.Preview != null && this.Definition.Preview.RangeRenderer != null) { try { return this.Definition.Preview.RangeRenderer(context); } catch (Exception ex) { SpellLogger.Warn("Spell.RenderPreviewRange exception: " + ex.Message); } }
			return false;
		}
		/// <summary>自定义受影响对象圈：返回 true 表示已完整绘制并接管默认提示圈；默认使用 Definition.Preview.AffectedRenderer。</summary>
		public virtual bool RenderPreviewAffected(SpellPreviewRenderContext context)
		{
			if (this.Definition.Preview != null && this.Definition.Preview.AffectedRenderer != null) { try { return this.Definition.Preview.AffectedRenderer(context); } catch (Exception ex) { SpellLogger.Warn("Spell.RenderPreviewAffected exception: " + ex.Message); } }
			return false;
		}

		/// <summary>可选：副作用前的无副作用校验（不支付费用）；默认通过。</summary>
		public virtual bool ValidateSideEffect(SpellContext context) { return true; }
		// ---- 可选生命周期钩子：与 SpellEffect 完全对等，代码法术可参与吟唱/持续/周期/触发等全部生命周期 ----
		public virtual void OnChargeStart(SpellContext context) { }
		public virtual void OnChannelTick(SpellContext context) { }
		public virtual bool CanInterrupt(SpellContext context) { return true; }
		public virtual void OnTick(SpellContext context) { }
		public virtual void OnFire(SpellContext context, object trigger) { }
		public virtual void OnExpire(SpellContext context) { }
		public virtual void OnInterrupt(SpellContext context) { }
		public virtual void OnRemove(SpellContext context) { }

		/// <summary>按当前调用程序集作为 Owner 注册到 MagicSpellCatalog。</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public SpellDefinition Register()
		{
			string owner;
			try { owner = ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id; }
			catch { owner = "magic_edition"; }
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			this.Definition.OwnerId = owner;
			return MagicSpellCatalog.Register(this.Definition);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public bool Unregister() { return MagicSpellCatalog.Unregister(this.Definition.Id); }
	}

	/// <summary>把抽象 Spell.SideEffect 适配到既有 SpellEffect 管线；费用不再由外部 TryCast 扣除，失败通过变量通知框架。</summary>
	internal sealed class SpellSideEffectAdapter : SpellEffect
	{
		private readonly Spell mSpell;
		public SpellSideEffectAdapter(Spell spell) { this.mSpell = spell; }
		public override bool Validate(SpellContext ctx) { try { return this.mSpell.ValidateSideEffect(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.ValidateSideEffect exception: " + ex.Message); return false; } }
		public override void OnChargeStart(SpellContext ctx) { try { this.mSpell.OnChargeStart(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnChargeStart exception: " + ex.Message); } }
		public override void OnChannelTick(SpellContext ctx) { try { this.mSpell.OnChannelTick(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnChannelTick exception: " + ex.Message); } }
		public override bool CanInterrupt(SpellContext ctx) { try { return this.mSpell.CanInterrupt(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.CanInterrupt exception: " + ex.Message); return true; } }
		public override void OnTick(SpellContext ctx) { try { this.mSpell.OnTick(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnTick exception: " + ex.Message); } }
		public override void OnFire(SpellContext ctx, object trigger) { try { this.mSpell.OnFire(ctx, trigger); } catch (Exception ex) { SpellLogger.Warn("Spell.OnFire exception: " + ex.Message); } }
		public override void OnExpire(SpellContext ctx) { try { this.mSpell.OnExpire(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnExpire exception: " + ex.Message); } }
		public override void OnInterrupt(SpellContext ctx) { try { this.mSpell.OnInterrupt(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnInterrupt exception: " + ex.Message); } }
		public override void OnRemove(SpellContext ctx) { try { this.mSpell.OnRemove(ctx); } catch (Exception ex) { SpellLogger.Warn("Spell.OnRemove exception: " + ex.Message); } }
		public override void Apply(SpellContext ctx)
		{
			SpellSideEffectContext sc = new SpellSideEffectContext { Spell = this.mSpell, Definition = this.mSpell.Definition, Context = ctx };
			try { this.mSpell.SideEffect(sc); }
			catch (Exception ex) { sc.Fail("side-effect-exception"); SpellLogger.Warn("Spell.SideEffect exception (" + (this.mSpell.Definition.Id ?? "?") + "): " + ex.Message); }
			if (sc.Failed && ctx.Cast != null) ctx.Cast.Variables["__side_effect_failed"] = sc.FailureReason;
		}
	}
}
