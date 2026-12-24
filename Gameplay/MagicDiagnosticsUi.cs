using System;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;
using Sexy.TodLib;

namespace MagicEdition.Gameplay
{
	/// <summary>
	/// 严格内容加载诊断面板：展示最新 MagicLoadReport 的 ERROR/WARN 全部条目（未知 effect op、未知字段、第二遍资源/状态引用校验失败等）。
	/// F8 开关；加载存在错误时自动打开，正常时不打扰游戏。
	/// </summary>
	public static class MagicDiagnosticsUi
	{
		private static ModPanel sPanel;
		private static ModKeyBinding sKey;
		private static MagicLoadReport sReport;

		public static bool IsOpen { get { return sPanel != null && ModUIApi.IsPanelAlive(sPanel.Handle) && sPanel.Visible; } }
		public static string CurrentText { get { return (sReport ?? MagicContent.LoadReport ?? new MagicLoadReport()).ToDisplayText(); } }
		public static void Initialize()
		{
			if (sKey != null) return;
			try
			{
				sKey = ModUIApi.RegisterKeyBinding(new ModKeyBindingSpec
				{
					Id = "magic_load_diagnostics_f8", KeyCode = 119, Priority = 24, Description = "法术内容加载诊断报告",
					Callback = delegate { if (IsOpen) Close(); else Open(); return true; }
				});
			}
			catch (Exception ex) { SpellLogger.Warn("diagnostics key binding failed: " + ex.Message); }
		}
		public static void Shutdown()
		{
			Close();
			if (sKey != null) { try { ModUIApi.UnregisterKeyBinding(sKey.Id); } catch { } sKey = null; }
			sReport = null;
		}
		public static bool Open(MagicLoadReport report = null)
		{
			if (IsOpen) Close();
			sReport = report ?? MagicContent.LoadReport;
			try
			{
				int sw = Math.Max(640, ModDrawApi.ScreenWidth > 0 ? Math.Min(760, ModDrawApi.ScreenWidth - 16) : 680), sh = Math.Max(420, ModDrawApi.ScreenHeight > 0 ? Math.Min(500, ModDrawApi.ScreenHeight - 16) : 450);
				sPanel = ModUIApi.AddPanel(new ModPanelSpec
				{
					Id = "magic_load_diagnostics", Title = "法术内容加载诊断报告", Width = sw, Height = sh, Anchor = ModUIAnchor.Center, Modal = true, PauseGame = true,
					CloseOnEscape = true, CloseOnBack = true, Lifecycle = ModUILifecycle.Session, VisibleIn = ModUIVisibility.Always, ZOrder = 420, CacheToRenderTarget = false,
					OnDraw = DrawReport,
					OnClose = delegate(ModPanel p) { sPanel = null; }
				});
				return sPanel != null;
			}
			catch (Exception ex) { SpellLogger.Warn("diagnostics panel open failed: " + ex.Message); sPanel = null; return false; }
		}
		public static void Close()
		{
			ModPanel p = sPanel; sPanel = null;
			if (p == null) return;
			try { if (ModUIApi.IsPanelAlive(p.Handle)) { p.Visible = false; ModUIApi.RemovePanel(p.Handle); } } catch { }
		}
		private static void DrawReport(ModPanel p, ModDrawContext dc)
		{
			string text = CurrentText ?? string.Empty;
			string[] lines = text.Replace("\r", string.Empty).Split('\n');
			int x = p.Rect.X + 20, y = p.Rect.Y + 44, bottom = p.Rect.Bottom - 52, lineH = 19, shown = 0;
			for (int i = 0; i < lines.Length; i++)
			{
				string line = lines[i] ?? string.Empty;
				if (y + lineH > bottom) break;
				SexyColor col = line.StartsWith("ERROR:", StringComparison.Ordinal) ? new SexyColor(255, 132, 116) : (line.StartsWith("WARN:", StringComparison.Ordinal) ? new SexyColor(255, 218, 132) : (line.StartsWith("Magic content", StringComparison.Ordinal) ? new SexyColor(255, 240, 210) : new SexyColor(210, 196, 172)));
				try { ModDrawApi.DrawText(line, x, y, col, DrawStringJustification.DS_ALIGN_LEFT, 0.9f); } catch { }
				y += lineH; shown++;
			}
			if (shown < lines.Length) { try { ModDrawApi.DrawText("… 其余 " + (lines.Length - shown) + " 行已写入日志 / magic_selftest_report.txt", x, bottom - 4, new SexyColor(184, 160, 132), DrawStringJustification.DS_ALIGN_LEFT, 0.82f); } catch { } }
			try
			{
				ModDrawApi.DrawLine(p.Rect.X + 14, p.Rect.Bottom - 38, p.Rect.Right - 14, p.Rect.Bottom - 38, 1, new SexyColor(170, 130, 88, 160));
				ModDrawApi.DrawText("F8 / Esc 关闭 · 未知 effect op 与无效定义记为 ERROR，未知字段记为 WARN", x, p.Rect.Bottom - 30, new SexyColor(230, 204, 160), DrawStringJustification.DS_ALIGN_LEFT, 0.84f);
			}
			catch { }
		}
	}
}
