using System;
using System.Collections.Generic;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>
	/// 支持库侧：为持有法术的僵尸在其动画左上角绘制小星星（每持有一个法术一颗）。
	/// 星星颜色按法术法强 Power 分档：[0,1) 灰、[1,2) 白、[2,3) 绿、[3,4) 黄、[4,+∞) 红。
	/// 通过 ModConfigRegistry 在游戏「MOD 菜单」配置项中注册 Toggle 按钮（默认开启），持久化到 mod_config.ini。
	/// </summary>
	public static class ZombieSpellStarRenderer
	{
		/// <summary>配置项 Id（归属 magic_edition）。</summary>
		public const string ConfigId = "zombie_spell_stars_render";
		/// <summary>世界绘制回调注册的局部 Id（ModWorldRenderOrderApi.Register 会自动拼 owner 前缀）。</summary>
		public const string LocalDrawId = "zombie_spell_stars";
		/// <summary>世界绘制回调完整命名空间 Id。</summary>
		public const string WorldDrawId = "magic_edition:zombie_spell_stars";
		/// <summary>默认是否开启渲染（true = 默认开启）。</summary>
		public const bool DefaultRenderEnabled = true;

		// 小星星布局参数（逻辑虚拟屏像素）：外接半径 5，每行 6 颗，间距 11。
		public const float StarOuterRadius = 5f;
		public const int StarsPerRow = 6;
		public const float StarSpacingX = 11f;
		public const float StarSpacingY = 11f;
		public const float StarOffsetFromLeft = 5f;
		public const float StarOffsetFromTop = 4f;

		private static readonly object sGate = new object();
		private static bool sInitialized;
		private static bool sRenderEnabled = DefaultRenderEnabled;
		private static ModConfigItem sConfigItem;
		private static string sRegisteredDrawNs = string.Empty;

		// 五角星 10 个顶点的单位坐标（外/内交替，从正上方开始，预计算避免每帧重复三角运算）
		private static readonly float[] sVertX;
		private static readonly float[] sVertY;

		static ZombieSpellStarRenderer()
		{
			sVertX = new float[10]; sVertY = new float[10];
			for (int k = 0; k < 10; k++)
			{
				double a = -Math.PI * 0.5 + k * Math.PI / 5.0;
				float len = (k % 2 == 0) ? 1f : 0.48f;
				sVertX[k] = (float)Math.Cos(a) * len;
				sVertY[k] = (float)Math.Sin(a) * len;
			}
		}

		/// <summary>渲染器是否已完成初始化（配置项与世界绘制钩子已挂载）。</summary>
		public static bool IsInitialized { get { lock (sGate) return sInitialized; } }

		/// <summary>当前是否启用星星渲染（与库配置开关同步；默认开启）。</summary>
		public static bool RenderEnabled { get { lock (sGate) return sRenderEnabled; } }

		/// <summary>代码方式开关渲染（不写盘；配置菜单按钮会自行持久化并回调此方法）。</summary>
		public static void SetRenderEnabled(bool enabled) { lock (sGate) sRenderEnabled = enabled; }

		/// <summary>初始化配置项与世界绘制钩子（幂等，在 MagicGameplay.BindEvents 中自动调用）。</summary>
		public static void Initialize()
		{
			lock (sGate)
			{
				try
				{
					sRegisteredDrawNs = ModWorldRenderOrderApi.Register(LocalDrawId, ModWorldRenderLayer.Top, DrawWorldCallback, false);
				}
				catch (Exception ex) { SpellLogger.Warn("ZombieSpellStarRenderer world draw register failed: " + ex.Message); }

				try
				{
					sConfigItem = ModConfigRegistry.RegisterToggle(ConfigId, "渲染僵尸法术星星", DefaultRenderEnabled, delegate(bool v) { SetRenderEnabled(v); }, false);
					if (sConfigItem != null) sRenderEnabled = sConfigItem.BoolValue; // 尊重已保存的玩家配置；无存档时即默认 true
				}
				catch (Exception ex) { SpellLogger.Warn("ZombieSpellStarRenderer config toggle register failed: " + ex.Message); }

				sInitialized = true;
			}
		}

		/// <summary>卸载绘制钩子（在 MagicGameplay.UnbindEvents 中自动调用）。配置项定义保留以便热重载复用与保留玩家开关。</summary>
		public static void Shutdown()
		{
			lock (sGate)
			{
				try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sRegisteredDrawNs) ? sRegisteredDrawNs : WorldDrawId); } catch { }
				sRegisteredDrawNs = string.Empty;
				sInitialized = false;
			}
		}

		/// <summary>法强对应的星星颜色：Power&lt;1 灰；[1,2) 白；[2,3) 绿；[3,4) 黄；[4,+∞) 红（NaN/负数按灰色处理）。</summary>
		public static SexyColor GetStarColor(float power)
		{
			if (!(power >= 1f)) return new SexyColor(152, 152, 160);      // [0,1)（含负数/NaN）：灰
			if (power < 2f) return new SexyColor(245, 245, 245);          // [1,2)：白
			if (power < 3f) return new SexyColor(80, 225, 85);            // [2,3)：绿
			if (power < 4f) return new SexyColor(255, 222, 60);           // [3,4)：黄
			return new SexyColor(238, 62, 58);                            // [4,+∞)：红
		}

		/// <summary>一颗待绘制星星的描述（屏幕逻辑坐标中心、颜色、对应法强与法术 Id），便于测试与自定义渲染复用。</summary>
		public sealed class StarMarker
		{
			public int X, Y;
			public SexyColor Color;
			public float Power;
			public string SpellId = string.Empty;
		}

		/// <summary>
		/// 计算当前棋盘所有存活且持有法术的僵尸对应的星星标记列表：位置在其动画左上角（视觉包围盒左上），有几个法术几颗。
		/// 不执行任何绘制调用，可在无头自检中直接断言数量、位置与颜色。
		/// </summary>
		public static List<StarMarker> BuildMarkers(object board)
		{
			List<StarMarker> result = new List<StarMarker>();
			if (board == null) return result;
			ModZombieView[] zombies;
			try { zombies = ModSceneApi.GetZombies(board, false); }
			catch { return result; }

			foreach (ModZombieView zv in zombies)
			{
				object rawZombie = zv.Zombie;
				if (rawZombie == null || ModWaveApi.IsNonGameplayZombie(rawZombie)) continue;
				List<SpellDefinition> held = ZombieSpellRollModule.GetHeldSpells(board, rawZombie);
				if (held == null || held.Count == 0) continue;

				ModVisualBounds b = default(ModVisualBounds);
				try { b = ModVisualBoundsApi.GetEntityBounds(board, rawZombie); } catch { }
				if (!b.IsValid) continue;

				for (int i = 0; i < held.Count; i++)
				{
					SpellDefinition def = held[i];
					if (def == null) continue;
					int col = i % StarsPerRow, row = i / StarsPerRow;
					int cx = (int)Math.Round(b.X + StarOffsetFromLeft + col * StarSpacingX);
					int cy = (int)Math.Round(b.Y + StarOffsetFromTop + row * StarSpacingY);
					result.Add(new StarMarker { X = cx, Y = cy, Color = GetStarColor(def.Power), Power = def.Power, SpellId = def.Id });
				}
			}
			return result;
		}

		private static void DrawWorldCallback(ModDrawContext ctx)
		{
			if (!RenderEnabled) return;
			object board = ctx != null && ctx.Board != null ? ctx.Board : ModSceneQuery.CurrentBoard();
			if (board == null) return;
			try
			{
				List<StarMarker> markers = BuildMarkers(board);
				foreach (StarMarker m in markers) DrawSmallStar(m.X, m.Y, StarOuterRadius, m.Color);
			}
			catch (Exception ex) { SpellLogger.Warn("ZombieSpellStarRenderer draw exception isolated: " + ex.Message); }
		}

		/// <summary>用原语线条与中心填充画一颗小而清晰的五角星（10 段轮廓 + 5 条臂 + 中心填充）。</summary>
		private static void DrawSmallStar(int cx, int cy, float outerRadius, SexyColor color)
		{
			int px = cx + (int)Math.Round(sVertX[9] * outerRadius), py = cy + (int)Math.Round(sVertY[9] * outerRadius);
			for (int k = 0; k < 10; k++)
			{
				int vx = cx + (int)Math.Round(sVertX[k] * outerRadius), vy = cy + (int)Math.Round(sVertY[k] * outerRadius);
				ModDrawApi.DrawLine(px, py, vx, vy, 1, color);
				if ((k & 1) == 1) ModDrawApi.DrawLine(cx, cy, vx, vy, 2, color); // 内凹顶点再向中心补粗线，增强五角填充感
				px = vx; py = vy;
			}
			for (int k = 0; k < 10; k += 2)
			{
				int tx = cx + (int)Math.Round(sVertX[k] * outerRadius), ty = cy + (int)Math.Round(sVertY[k] * outerRadius);
				ModDrawApi.DrawLine(cx, cy, tx, ty, 2, color); // 5 个星角中心线
			}
			ModDrawApi.FillRect(cx - 2, cy - 2, 4, 4, color);
		}
	}
}
