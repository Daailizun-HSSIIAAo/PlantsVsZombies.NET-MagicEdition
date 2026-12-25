using System;
using System.Collections.Generic;
using System.Linq;
using Lawn.Modding;
using Sexy;
using Sexy.TodLib;

namespace MagicEdition.Spells
{
	/// <summary>法术手动释放时的选择方式：对象 / 格子 / 场地内任意位置。Default 时按 Targeting 推导。</summary>
	public enum SpellReleaseMode { Default, Object, Cell, Anywhere }

	/// <summary>一次释放落点判定的上下文：可选对象、格子地形、场地内外、指针坐标、拒绝原因。</summary>
	public sealed class SpellReleaseContext
	{
		public SpellDefinition Definition;
		public Spell Spell;
		public SpellBoard Board;
		public object BoardObject;
		public int PointerX, PointerY;
		public bool InField;
		public int CellRow = -1, CellCol = -1;
		public bool HasCell;
		public string CellTerrain = string.Empty;
		public bool HasPlantAtCell, HasZombieAtCell, HasObstacleAtCell, HasCoinAtCell;
		public bool HasTarget;
		public SpellTarget Target;
		public float TargetDistance;
		public string RejectReason = string.Empty;
		public string RuleRejectReason = "该目标不满足法术释放条件";
		public bool Allowed { get { return this.HasCandidate && string.IsNullOrEmpty(this.RejectReason); } }
		/// <summary>对象/格子/场地候选是否成立（不含 predicate）。</summary>
		public bool HasCandidate
		{
			get
			{
				SpellReleaseMode m = SpellReleaseRules.EffectiveMode(this.Definition);
				if (m == SpellReleaseMode.Object) return this.HasTarget;
				if (m == SpellReleaseMode.Cell) return this.HasCell;
				return this.InField;
			}
		}
		public void Reject(string theReason = null) { this.RejectReason = string.IsNullOrEmpty(theReason) ? this.RuleRejectReason : theReason; }
		/// <summary>构造公式上下文：pointer.* / field.in / cell.* / target.*（由 EffectGraphContext.BindTarget 提供）。</summary>
		public SpellFormulaContext ToFormulaContext()
		{
			SpellCast probe = new SpellCast { Definition = this.Definition, BoardObject = this.BoardObject, Level = 1 };
			if (this.HasCell) probe.Aim = new SpellAimPoint { Valid = true, Row = this.CellRow, Col = this.CellCol, X = this.PointerX, Y = this.PointerY };
			SpellFormulaContext fc = new SpellFormulaContext { Spell = new SpellContext { Board = this.Board, Cast = probe } };
			Action<string, float> set = delegate(string k, float v) { fc.Variables[k] = v; };
			set("pointer.x", this.PointerX); set("pointer.y", this.PointerY); set("pointer.inField", this.InField ? 1f : 0f);
			set("field.in", this.InField ? 1f : 0f);
			set("cell.in", this.HasCell ? 1f : 0f); set("cell.row", this.CellRow); set("cell.col", this.CellCol);
			set("cell.pool", this.CellTerrain == "pool" ? 1f : 0f); set("cell.roof", this.CellTerrain == "roof" ? 1f : 0f);
			set("cell.grass", this.CellTerrain == "grass" ? 1f : 0f); set("cell.dirt", this.CellTerrain == "dirt" ? 1f : 0f);
			set("cell.land", this.CellTerrain == "grass" || this.CellTerrain == "dirt" || this.CellTerrain == "roof" ? 1f : 0f);
			set("cell.plantable", this.HasCell && (this.CellTerrain == "grass" || this.CellTerrain == "dirt") && !this.HasObstacleAtCell ? 1f : 0f);
			set("cell.hasPlant", this.HasPlantAtCell ? 1f : 0f); set("cell.hasZombie", this.HasZombieAtCell ? 1f : 0f);
			set("cell.hasObstacle", this.HasObstacleAtCell ? 1f : 0f); set("cell.hasCoin", this.HasCoinAtCell ? 1f : 0f);
			set("target.found", this.HasTarget ? 1f : 0f);
			if (this.HasTarget && this.Board != null)
			{
				EffectGraphContext gc = new EffectGraphContext { Spell = new SpellContext { Board = this.Board, Cast = probe } };
				gc.BindTarget(this.Target);
				foreach (KeyValuePair<string, float> kv in gc.Variables) fc.Variables[kv.Key] = kv.Value;
				gc.ClearTarget();
				SpellTarget t = this.Target;
				fc.Variables["target.kind.plant"] = t.Kind == SpellEntityKind.Plant ? 1f : 0f;
				fc.Variables["target.kind.zombie"] = t.Kind == SpellEntityKind.Zombie ? 1f : 0f;
				fc.Variables["target.kind.projectile"] = t.Kind == SpellEntityKind.Projectile ? 1f : 0f;
				fc.Variables["target.kind.coin"] = t.Kind == SpellEntityKind.Coin ? 1f : 0f;
				fc.Variables["target.kind.griditem"] = t.Kind == SpellEntityKind.GridItem ? 1f : 0f;
				fc.Variables["target.kind.mower"] = t.Kind == SpellEntityKind.LawnMower ? 1f : 0f;
			}
			return fc;
		}
	}

	/// <summary>自定义选择渲染上下文/辅助；法术可完整自绘，也可调用这些默认样式工具。</summary>
	public sealed class SpellReleaseRenderContext
	{
		public SpellDefinition Definition;
		public Spell Spell;
		public SpellReleaseContext Release;
		public ModDrawContext Draw;
		public SexyColor Accent = new SexyColor(190, 160, 255);
		public SexyColor Danger = new SexyColor(255, 112, 104);
		public int ScreenWidth = 800, ScreenHeight = 480;
		public bool Allowed { get { return this.Release != null && this.Release.Allowed; } }
		/// <summary>格子选择框使用的整格矩形：与 ModNativeWorldApi.GetCellBounds 完全一致，不做额外偏移或缩放。</summary>
		internal static bool TryGetCellRect(SpellReleaseContext release, out ModUIRect rect)
		{
			rect = default(ModUIRect);
			if (release == null || !release.HasCell) return false;
			object board = release.BoardObject ?? (release.Board != null ? release.Board.BoardObject : null);
			if (board == null) return false;
			int x, y, w, h;
			if (!ModNativeWorldApi.GetCellBounds(board, release.CellRow, release.CellCol, out x, out y, out w, out h)) return false;
			if (w <= 0 || h <= 0) return false;
			rect = new ModUIRect(x, y, w, h);
			return true;
		}
		public void DrawCellFrame(SexyColor color, int thickness = 2, bool fill = true)
		{
			ModUIRect r;
			if (!TryGetCellRect(this.Release, out r)) return;
			if (fill) ModUIPaint.RoundedRect(r, 3, new SexyColor(color.mRed, color.mGreen, color.mBlue, 36));
			ModUIPaint.RoundedOutline(r, 3, color, Math.Max(1, thickness));
		}
		/// <summary>在目标视觉中心绘制圆环；半径取 max(radius, 目标图像外接圆半径)，即以图像/视觉边界为基准。</summary>
		public void DrawTargetRing(SexyColor color, int radius = 32, int thickness = 2)
		{
			if (this.Release == null || !this.Release.HasTarget) return;
			SpellTarget target = this.Release.Target;
			ModVisualBounds vb = target.VisualBounds;
			int cx = (int)Math.Round(target.VisualCenterX), cy = (int)Math.Round(target.VisualCenterY);
			int r = Math.Max(radius, vb.IsValid ? (int)Math.Ceiling(vb.Radius) : 0);
			ModUIPaint.Circle(cx, cy, r, new SexyColor(color.mRed, color.mGreen, color.mBlue, 30));
			for (int i = 0; i < 36; i++)
			{
				double a0 = i * Math.PI * 2 / 36, a1 = (i + 1) * Math.PI * 2 / 36;
				ModDrawApi.DrawLine(cx + (int)(Math.Cos(a0) * r), cy + (int)(Math.Sin(a0) * r), cx + (int)(Math.Cos(a1) * r), cy + (int)(Math.Sin(a1) * r), Math.Max(1, thickness), color);
			}
		}
		public void DrawCrosshair(SexyColor color, int radius = 14, int thickness = 2)
		{
			if (this.Release == null) return;
			int cx = this.Release.PointerX, cy = this.Release.PointerY;
			ModDrawApi.DrawLine(cx - radius, cy, cx - 4, cy, thickness, color); ModDrawApi.DrawLine(cx + 4, cy, cx + radius, cy, thickness, color);
			ModDrawApi.DrawLine(cx, cy - radius, cx, cy - 4, thickness, color); ModDrawApi.DrawLine(cx, cy + 4, cx, cy + radius, thickness, color);
			ModUIPaint.Circle(cx, cy, Math.Max(2, thickness), color);
		}
		/// <summary>按法术 preview.range 样式绘制默认范围圈（供 RenderRelease 整层接管时复用）。</summary>
		public void DrawRangePreview(int cx, int cy)
		{
			object board = this.Release != null ? this.Release.BoardObject : null;
			int radius = SpellPreviewPainter.ResolveRangeRadius(this.Definition, board);
			if (radius <= 0) return;
			SpellPreviewPainter.TryDrawRange(new SpellPreviewRenderContext
			{
				Definition = this.Definition, Release = this, Draw = this.Draw, IsRange = true,
				CenterX = cx, CenterY = cy, Radius = radius, Accent = this.Accent,
				Style = this.Definition != null && this.Definition.Preview != null ? this.Definition.Preview.Range : null
			});
		}
		/// <summary>按法术 preview.affected 样式绘制默认受影响对象圈（供 RenderRelease 整层接管时复用）。</summary>
		public void DrawAffectedPreview(SpellTarget target)
		{
			if (!target.IsValid) return;
			int radius = SpellPreviewPainter.ResolveAffectedRadius(this.Definition, target);
			if (radius <= 0) return;
			SpellPreviewPainter.TryDrawAffected(new SpellPreviewRenderContext
			{
				Definition = this.Definition, Release = this, Draw = this.Draw, IsRange = false,
				CenterX = (int)Math.Round(target.VisualCenterX), CenterY = (int)Math.Round(target.VisualCenterY),
				Radius = radius, Accent = this.Accent, Target = target,
				Style = this.Definition != null && this.Definition.Preview != null ? this.Definition.Preview.Affected : null
			});
		}
	}

	/// <summary>法术释放规则：mode 决定对象/格子/任意位置；Predicate 筛选；Renderer 自定选择渲染（返回 true 接管默认渲染）。</summary>
	public sealed class SpellReleaseRule
	{
		public SpellReleaseMode Mode = SpellReleaseMode.Default;
		public Func<SpellReleaseContext, bool> Predicate;
		public string RejectReason = "该目标不满足法术释放条件";
		public Func<SpellReleaseRenderContext, bool> Renderer;
		public bool Allow(SpellReleaseContext ctx)
		{
			if (this.Predicate == null) return true;
			try { return this.Predicate(ctx); }
			catch (Exception ex) { SpellLogger.Warn("release predicate exception isolated: " + ex.Message); return false; }
		}
	}

	public static class SpellReleaseRules
	{
		public static Func<SpellReleaseContext, bool> Formula(string expression)
		{
			return delegate(SpellReleaseContext rc)
			{
				float v;
				if (!SpellFormula.TryEvaluate(expression, rc.ToFormulaContext(), out v)) { rc.RejectReason = "释放条件公式无效"; return false; }
				return Math.Abs(v) > 1e-6f;
			};
		}
		public static SpellReleaseRule Rule(SpellReleaseMode mode, string predicate = null, string rejectReason = null)
		{
			return new SpellReleaseRule { Mode = mode, Predicate = string.IsNullOrWhiteSpace(predicate) ? null : Formula(predicate), RejectReason = string.IsNullOrEmpty(rejectReason) ? "该目标不满足法术释放条件" : rejectReason };
		}
		public static SpellReleaseMode ModeOf(SpellDefinition def) { return def != null && def.ReleaseRule != null ? def.ReleaseRule.Mode : SpellReleaseMode.Default; }
		/// <summary>有效模式：代码 Spell 可覆盖 ReleaseMode；否则取 JSON ReleaseRule.Mode；未设置时按旧 Targeting 推导（Entity→对象，Point→格子，PointAndEntity/None→任意位置）。</summary>
		public static SpellReleaseMode EffectiveMode(SpellDefinition def)
		{
			if (def == null) return SpellReleaseMode.Cell;
			SpellReleaseMode m = SpellReleaseMode.Default;
			if (def.CodeSpell != null) { try { m = def.CodeSpell.ReleaseMode; } catch { } }
			if (m == SpellReleaseMode.Default && def.ReleaseRule != null) m = def.ReleaseRule.Mode;
			if (m != SpellReleaseMode.Default) return m;
			switch (def.Targeting)
			{
				case SpellTargetingMode.Entity: return SpellReleaseMode.Object;
				case SpellTargetingMode.Point: return SpellReleaseMode.Cell;
				default: return SpellReleaseMode.Anywhere;
			}
		}
		public static bool IsImmediate(SpellDefinition def) { return def != null && def.Targeting == SpellTargetingMode.None; }
		private static float TargetRadius(SpellEntityKind k) { return k == SpellEntityKind.Coin ? 34f : (k == SpellEntityKind.Projectile ? 40f : (k == SpellEntityKind.GridItem ? 46f : 58f)); }
		public static SpellReleaseContext Evaluate(SpellDefinition def, SpellBoard board, int px, int py)
		{
			SpellReleaseContext ctx = new SpellReleaseContext { Definition = def, Spell = def != null ? def.CodeSpell : null, Board = board, BoardObject = board != null ? board.BoardObject : null, PointerX = px, PointerY = py };
			if (def == null || board == null || !board.IsValid) { ctx.RejectReason = "当前不在对局中"; return ctx; }
			SpellReleaseMode mode = EffectiveMode(def);
			try
			{
				// 格子拾取与选择框同一矩形（坡度感知）：屋顶/自定义坡度地图上所见即所选。
				int col, row;
				if (board.TryPickCell(px, py, out row, out col) && row >= 0 && row < board.Rows && col >= 0 && col < board.Columns)
				{
					ctx.HasCell = true; ctx.CellRow = row; ctx.CellCol = col; ctx.CellTerrain = ModNativeWorldApi.GetCellTerrain(board.BoardObject, row, col);
				}
			}
			catch { }
			// 场地内 = 指针落在某个实际格子的可见矩形内（坡度地图上不再使用会包含坡外角落的外接矩形）。
			ctx.InField = ctx.HasCell;
			if (ctx.HasCell)
			{
				int x, y, w, h;
				if (ModNativeWorldApi.GetCellBounds(board.BoardObject, ctx.CellRow, ctx.CellCol, out x, out y, out w, out h))
				{
					// 以视觉包围盒与格子矩形相交判定（不再仅用锚点 X ± 固定半宽）。
					float cellPad = ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 4f);
					foreach (SpellTarget t in board.GetPlants()) if (t.IsValid && t.Col == ctx.CellCol && t.Row == ctx.CellRow) { ctx.HasPlantAtCell = true; break; }
					foreach (SpellTarget t in board.GetZombies())
					{
						if (!t.IsValid || t.Row != ctx.CellRow) continue;
						ModVisualBounds vb = t.VisualBounds;
						if (vb.Right >= x - cellPad && vb.X <= x + w + cellPad) { ctx.HasZombieAtCell = true; break; }
					}
					foreach (SpellTarget t in board.GetGridItems())
					{
						if (t.GridItem != null) { if (t.IsValid && t.Col == ctx.CellCol && t.Row == ctx.CellRow) { ctx.HasObstacleAtCell = true; break; } }
						else if (t.IsValid)
						{
							ModVisualBounds vb = t.VisualBounds;
							if (vb.CenterX >= x && vb.CenterX < x + w && vb.CenterY >= y - h * 0.5f && vb.CenterY < y + h) { ctx.HasObstacleAtCell = true; break; }
						}
					}
					foreach (SpellTarget t in board.GetCoins())
					{
						if (!t.IsValid || t.Row != ctx.CellRow) continue;
						ModVisualBounds vb = t.VisualBounds;
						if (vb.Right >= x - cellPad && vb.X <= x + w + cellPad) { ctx.HasCoinAtCell = true; break; }
					}
				}
			}
			if (mode == SpellReleaseMode.Object)
			{
				SpellTarget[] all = board.GetAllTargets();
				float best = float.MaxValue;
				for (int i = 0; i < all.Length; i++)
				{
					SpellTarget t = all[i]; if (!t.IsValid) continue;
					// 以视觉包围盒到指针的最近距离判定（图像内为 0），容差沿用种类半径（含金币宽度）。
					ModVisualBounds vb = t.VisualBounds;
					float d = vb.DistanceTo(px, py);
					float radius = ModNativeWorldApi.DesignToScreenLength(board.BoardObject, TargetRadius(t.Kind));
					if (t.Kind == SpellEntityKind.Coin && t.Coin != null) radius = Math.Max(radius, ModNativeWorldApi.DesignToScreenLength(board.BoardObject, t.Coin.Width));
					if (d <= radius && d < best) { best = d; ctx.HasTarget = true; ctx.Target = t; ctx.TargetDistance = d; }
				}
				if (!ctx.HasTarget) { ctx.RejectReason = "请将指针移动到有效对象上"; return ctx; }
			}
			if (mode == SpellReleaseMode.Cell && !ctx.HasCell) { ctx.RejectReason = "请选择棋盘内的有效格子"; return ctx; }
			if (mode == SpellReleaseMode.Anywhere && !ctx.InField) { ctx.RejectReason = "请选择游戏场地内的位置"; return ctx; }
			bool allowed = true; string why = null;
			if (def.ReleaseRule != null) ctx.RuleRejectReason = def.ReleaseRule.RejectReason;
			if (def.CodeSpell != null) { try { allowed = def.CodeSpell.CanReleaseAt(ctx); why = ctx.RejectReason; } catch (Exception ex) { allowed = false; why = "release validation exception: " + ex.Message; } }
			else if (def.ReleaseRule != null)
			{
				ctx.RuleRejectReason = def.ReleaseRule.RejectReason;
				allowed = def.ReleaseRule.Allow(ctx); why = ctx.RejectReason;
			}
			if (!allowed) ctx.RejectReason = !string.IsNullOrEmpty(why) ? why : ctx.RuleRejectReason;
			return ctx;
		}
	}
}
