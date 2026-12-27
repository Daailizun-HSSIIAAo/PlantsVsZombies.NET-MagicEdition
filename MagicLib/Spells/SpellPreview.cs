using System;
using Lawn.Modding;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>释放预览圈的形状；Default 沿用框架默认样式。</summary>
	public enum SpellPreviewShape { Default, Ring, Disc, Crosshair, None }

	/// <summary>
	/// 单个释放预览圈的样式覆盖（范围圈 / 受影响对象圈）。
	/// 未设置的字段沿用框架默认；Shape=None 或 Visible=false 可单独隐藏该圈。
	/// radius 对范围圈为设计像素（经 DesignToScreenLength 换算），对受影响圈为屏幕像素最小半径。
	/// </summary>
	public sealed class SpellPreviewStyle
	{
		public bool Visible = true;
		public SpellPreviewShape Shape = SpellPreviewShape.Default;
		public SexyColor? Color;
		public SexyColor? SecondaryColor;
		public int? Thickness;
		public int? FillAlpha;
		public int? Radius;
		public bool? ExtraRing;
	}

	/// <summary>法术的两个释放预览圈配置与代码自定义绘制器。</summary>
	public sealed class SpellPreview
	{
		public SpellPreviewStyle Range = new SpellPreviewStyle();
		public SpellPreviewStyle Affected = new SpellPreviewStyle();
		/// <summary>返回 true 表示已完整自绘范围圈，跳过默认绘制。</summary>
		public SpellPreviewRenderer RangeRenderer;
		/// <summary>返回 true 表示已完整自绘受影响对象圈，跳过默认绘制。</summary>
		public SpellPreviewRenderer AffectedRenderer;
	}

	/// <summary>自定义预览圈绘制器；返回 true 表示已完整绘制并接管该圈默认样式。</summary>
	public delegate bool SpellPreviewRenderer(SpellPreviewRenderContext context);

	/// <summary>单个预览圈的绘制上下文：坐标、最终半径、默认配色与样式覆盖均就绪。</summary>
	public sealed class SpellPreviewRenderContext
	{
		public SpellDefinition Definition;
		public SpellReleaseRenderContext Release;
		public ModDrawContext Draw;
		public bool IsRange;
		public int CenterX, CenterY, Radius;
		public SexyColor Accent;
		public SpellTarget Target;
		public SpellPreviewStyle Style;

		/// <summary>按当前样式覆盖绘制默认圈；自定义绘制器可先调用它以叠加自定义效果。</summary>
		public void DrawDefault()
		{
			if (this.IsRange) SpellPreviewPainter.DrawRangeDefault(this);
			else SpellPreviewPainter.DrawAffectedDefault(this);
		}
	}

	/// <summary>释放预览圈统一绘制入口：代码自定义回调优先，其次 JSON 样式覆盖，最后完全兼容的默认样式。</summary>
	public static class SpellPreviewPainter
	{
		private static readonly SexyColor sDefaultAffectedColor = new SexyColor(255, 226, 122, 235);
		private static readonly SexyColor sDefaultAffectedOuter = new SexyColor(255, 160, 72, 110);

		public static bool TryDrawRange(SpellPreviewRenderContext ctx)
		{
			if (ctx == null) return false;
			SpellDefinition def = ctx.Definition;
			SpellPreviewStyle style = def != null && def.Preview != null ? def.Preview.Range : null;
			if (style != null && (!style.Visible || style.Shape == SpellPreviewShape.None)) return true;
			if (def != null && def.CodeSpell != null)
			{
				try { if (def.CodeSpell.RenderPreviewRange(ctx)) return true; }
				catch (Exception ex) { SpellLogger.Warn("Spell.RenderPreviewRange failed: " + ex.Message); }
			}
			if (def != null && def.Preview != null && def.Preview.RangeRenderer != null)
			{
				try { if (def.Preview.RangeRenderer(ctx)) return true; }
				catch (Exception ex) { SpellLogger.Warn("spell preview range renderer failed: " + ex.Message); }
			}
			DrawRangeDefault(ctx);
			return true;
		}

		public static bool TryDrawAffected(SpellPreviewRenderContext ctx)
		{
			if (ctx == null) return false;
			SpellDefinition def = ctx.Definition;
			SpellPreviewStyle style = def != null && def.Preview != null ? def.Preview.Affected : null;
			if (style != null && (!style.Visible || style.Shape == SpellPreviewShape.None)) return true;
			if (def != null && def.CodeSpell != null)
			{
				try { if (def.CodeSpell.RenderPreviewAffected(ctx)) return true; }
				catch (Exception ex) { SpellLogger.Warn("Spell.RenderPreviewAffected failed: " + ex.Message); }
			}
			if (def != null && def.Preview != null && def.Preview.AffectedRenderer != null)
			{
				try { if (def.Preview.AffectedRenderer(ctx)) return true; }
				catch (Exception ex) { SpellLogger.Warn("spell preview affected renderer failed: " + ex.Message); }
			}
			DrawAffectedDefault(ctx);
			return true;
		}

		/// <summary>范围圈的设计像素半径（与 spells.json 的 query.withinRadiusOf.r / zone.radius 一致）。</summary>
		public static int DefaultDesignRadius(SpellDefinition def)
		{
			string id = def != null && def.Id != null ? def.Id : string.Empty;
			if (id.EndsWith(":poison_mist", StringComparison.OrdinalIgnoreCase)) return 105;
			if (id.EndsWith(":fireball", StringComparison.OrdinalIgnoreCase)) return 90;
			if (id.EndsWith(":frost_nova", StringComparison.OrdinalIgnoreCase)) return 130;
			if (id.EndsWith(":meteor", StringComparison.OrdinalIgnoreCase)) return 150;
			if (id.EndsWith(":arcane_charge", StringComparison.OrdinalIgnoreCase)) return 85;
			return 0;
		}

		/// <summary>范围圈最终屏幕半径：优先采用 preview.range.radius 覆盖，再按设计像素换算。</summary>
		public static int ResolveRangeRadius(SpellDefinition def, object boardObject)
		{
			SpellPreviewStyle st = def != null && def.Preview != null ? def.Preview.Range : null;
			int design = st != null && st.Radius.HasValue ? st.Radius.Value : DefaultDesignRadius(def);
			if (design <= 0) return 0;
			if (boardObject == null) return Math.Max(1, design);
			return Math.Max(1, (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(boardObject, design)));
		}

		/// <summary>受影响对象圈默认最小半径（按实体类别）；preview.affected.radius 可覆盖。</summary>
		public static int ResolveAffectedRadius(SpellDefinition def, SpellTarget t)
		{
			if (!t.IsValid) return 0;
			SpellPreviewStyle st = def != null && def.Preview != null ? def.Preview.Affected : null;
			int minR = st != null && st.Radius.HasValue ? st.Radius.Value
				: (t.Kind == SpellEntityKind.Zombie ? 28 : (t.Kind == SpellEntityKind.Plant ? 34 : (t.Kind == SpellEntityKind.Coin ? 18 : 22)));
			ModVisualBounds tb = t.VisualBounds;
			return Math.Max(minR, tb.IsValid ? (int)Math.Ceiling(tb.Radius) : 0);
		}

		public static void DrawRangeDefault(SpellPreviewRenderContext ctx)
		{
			if (ctx == null || ctx.Radius <= 0) return;
			SpellPreviewStyle st = ctx.Style;
			SexyColor primary = st != null && st.Color.HasValue ? st.Color.Value : WithAlpha(ctx.Accent, 195);
			SexyColor secondary = st != null && st.SecondaryColor.HasValue ? st.SecondaryColor.Value : new SexyColor(255, 255, 255, 58);
			int thick = st != null && st.Thickness.HasValue ? st.Thickness.Value : 2;
			int fill = st != null && st.FillAlpha.HasValue ? st.FillAlpha.Value : 26;
			bool extra = st == null || !st.ExtraRing.HasValue || st.ExtraRing.Value;
			DrawStyled(ctx.CenterX, ctx.CenterY, ctx.Radius, primary, secondary, thick, fill, extra,
				st != null ? st.Shape : SpellPreviewShape.Default, true);
		}

		public static void DrawAffectedDefault(SpellPreviewRenderContext ctx)
		{
			if (ctx == null || ctx.Radius <= 0) return;
			SpellPreviewStyle st = ctx.Style;
			SexyColor primary = st != null && st.Color.HasValue ? st.Color.Value : sDefaultAffectedColor;
			SexyColor secondary = st != null && st.SecondaryColor.HasValue ? st.SecondaryColor.Value : sDefaultAffectedOuter;
			int thick = st != null && st.Thickness.HasValue ? st.Thickness.Value : 2;
			int fill = st != null && st.FillAlpha.HasValue ? st.FillAlpha.Value : 0;
			bool extra = st == null || !st.ExtraRing.HasValue || st.ExtraRing.Value;
			DrawStyled(ctx.CenterX, ctx.CenterY, ctx.Radius, primary, secondary, thick, fill, extra,
				st != null ? st.Shape : SpellPreviewShape.Default, false);
		}

		private static void DrawStyled(int cx, int cy, int radius, SexyColor primary, SexyColor secondary,
			int thickness, int fillAlpha, bool extraRing, SpellPreviewShape shape, bool isRange)
		{
			if (shape == SpellPreviewShape.None) return;
			if (shape == SpellPreviewShape.Crosshair)
			{
				int r = Math.Max(8, radius), t = Math.Max(1, thickness);
				ModDrawApi.DrawLine(cx - r, cy, cx - 4, cy, t, primary);
				ModDrawApi.DrawLine(cx + 4, cy, cx + r, cy, t, primary);
				ModDrawApi.DrawLine(cx, cy - r, cx, cy - 4, t, primary);
				ModDrawApi.DrawLine(cx, cy + 4, cx, cy + r, t, primary);
				ModUIPaint.Circle(cx, cy, Math.Max(2, t), primary);
				return;
			}
			if (shape == SpellPreviewShape.Disc)
			{
				ModUIPaint.Circle(cx, cy, radius, fillAlpha > 0 ? WithAlpha(primary, fillAlpha) : WithAlpha(primary, Math.Max(24, primary.mAlpha / 3)));
				return;
			}
			if (fillAlpha > 0) ModUIPaint.Circle(cx, cy, radius, WithAlpha(primary, fillAlpha));
			DrawFxRing(cx, cy, radius, primary, Math.Max(1, thickness));
			if (extraRing) DrawFxRing(cx, cy, Math.Max(1, isRange ? radius - 3 : radius + 4), secondary, isRange ? 1 : Math.Max(1, thickness - 1));
		}

		private static SexyColor WithAlpha(SexyColor c, int alpha)
		{
			c.mAlpha = (byte)Math.Max(0, Math.Min(255, alpha));
			return c;
		}

		private static readonly (double X, double Y)[] UnitRing = CreateUnitRing();

		private static (double X, double Y)[] CreateUnitRing()
		{
			var points = new (double X, double Y)[28];
			for (int i = 0; i < points.Length; i++)
			{
				double angle = (i + 1) * Math.PI * 2 / points.Length;
				points[i] = (Math.Cos(angle), Math.Sin(angle));
			}
			return points;
		}

		public static void DrawFxRing(int cx, int cy, int radius, SexyColor color, int thickness)
		{
			if (radius <= 1) return; int px = cx + radius, py = cy;
			foreach (var point in UnitRing)
			{
				int x = cx + (int)Math.Round(point.X * radius), y = cy + (int)Math.Round(point.Y * radius);
				ModDrawApi.DrawLine(px, py, x, y, thickness, color); px = x; py = y;
			}
		}
	}
}
