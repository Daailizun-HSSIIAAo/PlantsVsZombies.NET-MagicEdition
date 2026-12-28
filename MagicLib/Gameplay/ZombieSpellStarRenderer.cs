using System;
using System.Collections.Generic;
using System.Reflection;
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

		// 五角星 10 个顶点的像素偏移（外/内交替，从正上方开始，预计算避免每帧重复三角运算）
		private static readonly int[] sVertX;
		private static readonly int[] sVertY;

		// 原生僵尸不可见状态判定：反射读取宿主公开字段，避免给 MagicLib 增加编译期宿主内部类型依赖。
		private static readonly Type sZombieType = typeof(ModZombieContext).Assembly.GetType("Lawn.Zombie");
		private static readonly FieldInfo sZombiePhaseField = sZombieType != null ? sZombieType.GetField("mZombiePhase", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sZombieHeightField = sZombieType != null ? sZombieType.GetField("mZombieHeight", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly int sPhaseRisingFromGrave = ZombieEnumValue("ZombiePhase", "PHASE_RISING_FROM_GRAVE");
		private static readonly int sPhaseDancerRising = ZombieEnumValue("ZombiePhase", "PHASE_DANCER_RISING");
		private static readonly int sPhaseDiggerTunneling = ZombieEnumValue("ZombiePhase", "PHASE_DIGGER_TUNNELING");
		private static readonly int sPhaseDiggerTunnelingPauseWithoutAxe = ZombieEnumValue("ZombiePhase", "PHASE_DIGGER_TUNNELING_PAUSE_WITHOUT_AXE");
		private static readonly int sPhaseDiggerRising = ZombieEnumValue("ZombiePhase", "PHASE_DIGGER_RISING");
		private static readonly int sPhaseDiggerRiseWithoutAxe = ZombieEnumValue("ZombiePhase", "PHASE_DIGGER_RISE_WITHOUT_AXE");
		private static readonly int sHeightGettingBungeeDropped = ZombieEnumValue("ZombieHeight", "HEIGHT_GETTING_BUNGEE_DROPPED");
		private static readonly int sInvisighoulGameMode = HostEnumValue("Lawn.GameMode", "GAMEMODE_CHALLENGE_INVISIGHOUL");

		static ZombieSpellStarRenderer()
		{
			sVertX = new int[10]; sVertY = new int[10];
			for (int k = 0; k < 10; k++)
			{
				double a = -Math.PI * 0.5 + k * Math.PI / 5.0;
				float len = (k % 2 == 0) ? 1f : 0.48f;
				sVertX[k] = (int)Math.Round((float)Math.Cos(a) * len * StarOuterRadius);
				sVertY[k] = (int)Math.Round((float)Math.Sin(a) * len * StarOuterRadius);
			}
		}

		private static int ZombieEnumValue(string enumName, string memberName)
		{
			return sZombieType != null && sZombieType.Assembly.GetType("Lawn." + enumName) != null
				? HostEnumValue("Lawn." + enumName, memberName) : int.MinValue;
		}

		private static int HostEnumValue(string typeName, string memberName)
		{
			try
			{
				Type enumType = typeof(ModZombieContext).Assembly.GetType(typeName);
				if (enumType == null || !enumType.IsEnum) return int.MinValue;
				return Convert.ToInt32(Enum.Parse(enumType, memberName));
			}
			catch { return int.MinValue; }
		}

		/// <summary>僵尸当前是否处于不渲染本体的状态：Invisighoul 隐身挑战、入土/钻地/从地面冒出的阶段，以及 Bungee 尚未落地不可见的阶段。</summary>
		private static bool IsVisiblyHidden(object board, object rawZombie)
		{
			try
			{
				// 隐身挑战中原版 Draw 完全跳过僵尸本体/die/reanim，只允许 UI 预览；预览僵尸已被 IsNonGameplayZombie 排除，因此这里全部隐藏。
				if (sInvisighoulGameMode != int.MinValue && ModSceneQuery.GameMode(board) == sInvisighoulGameMode) return true;
				if (sZombiePhaseField != null)
				{
					int phase = Convert.ToInt32(sZombiePhaseField.GetValue(rawZombie));
					if (phase == sPhaseRisingFromGrave || phase == sPhaseDancerRising
						|| phase == sPhaseDiggerTunneling || phase == sPhaseDiggerTunnelingPauseWithoutAxe
						|| phase == sPhaseDiggerRising || phase == sPhaseDiggerRiseWithoutAxe)
					{
						return true;
					}
				}
				if (sZombieHeightField != null)
				{
					int height = Convert.ToInt32(sZombieHeightField.GetValue(rawZombie));
					if (height == sHeightGettingBungeeDropped) return true;
				}
			}
			catch { }
			return false;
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
			if (board != null) VisitMarkers(board, result);
			return result;
		}

		// The public query owns its results. Actual painting needs no intermediate marker objects.
		private static void VisitMarkers(object board, List<StarMarker> result)
		{
			using var snapshot = SpellBindings.RentZombieSpells();
			try { snapshot.Capture(board); }
			catch (Exception ex) { SpellLogger.Warn("Star marker binding query failed: " + ex.Message); }
			if (snapshot.Count == 0 && !ZombieSpellRollModule.HasRollStates(board)) return;
			var zombies = snapshot.Zombies;
			try { ModSceneApi.ForEachZombie(board, snapshot.AddZombie); }
			catch { return; }
			if (zombies.Count == 0) return;
			result?.EnsureCapacity(Math.Min(snapshot.Count, 4096));
			var draw = result == null ? StarGlyph.Draw : null;
			var held = snapshot.Held;
			var byZombie = snapshot.Groups;
			foreach (ModZombieView zv in zombies)
			{
				object rawZombie = zv.Zombie;
				if (rawZombie == null || ModWaveApi.IsNonGameplayZombie(rawZombie) || IsVisiblyHidden(board, rawZombie)) continue;
				IReadOnlyList<SpellDefinition> bound = Array.Empty<SpellDefinition>();
				if (byZombie.TryGetValue(rawZombie, out var group)) bound = group;
				ZombieSpellRollModule.CollectHeldSpells(board, rawZombie, held, bound);
				if (held.Count == 0) continue;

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
					if (result == null) draw(cx, cy, GetStarColor(def.Power));
					else result.Add(new StarMarker { X = cx, Y = cy, Color = GetStarColor(def.Power), Power = def.Power, SpellId = def.Id });
				}
			}
		}

		private static void DrawWorldCallback(ModDrawContext ctx)
		{
			if (!RenderEnabled) return;
			object board = ctx != null && ctx.Board != null ? ctx.Board : ModSceneQuery.CurrentBoard();
			if (board == null) return;
			try
			{
				VisitMarkers(board, null);
			}
			catch (Exception ex) { SpellLogger.Warn("ZombieSpellStarRenderer draw exception isolated: " + ex.Message); }
		}

		// 仅首次实际绘制时查询宿主能力；旧宿主直接使用原有画法，BuildMarkers 不依赖绘图设备。
		private static class StarGlyph
		{
			internal static readonly Action<int, int, SexyColor> Draw;

			static StarGlyph()
			{
				Draw = DrawSmallStar;
				try
				{
					var compiler = typeof(ModDrawApi).GetMethod("CompileLineGlyph",
						BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int[]) }, null);
					if (compiler?.Invoke(null, new object[] { BuildStarParts() }) is Action<int, int, SexyColor> draw)
						Draw = draw;
				}
				catch (Exception ex) { SpellLogger.Warn("Cannot precompute star geometry: " + ex.Message); }
			}
		}

		// 与 DrawSmallStar 的图元顺序一致，所有坐标为相对中心的整数像素。
		internal static int[] BuildStarParts()
		{
			int[] parts = new int[21 * 5];
			int index = 0;
			void Add(int x1, int y1, int x2, int y2, int width)
			{
				parts[index++] = x1; parts[index++] = y1;
				parts[index++] = x2; parts[index++] = y2; parts[index++] = width;
			}
			for (int k = 0; k < 10; k++)
			{
				int prev = (k + 9) % 10;
				Add(sVertX[prev], sVertY[prev], sVertX[k], sVertY[k], 1);
				if ((k & 1) == 1) Add(0, 0, sVertX[k], sVertY[k], 2);
			}
			for (int k = 0; k < 10; k += 2) Add(0, 0, sVertX[k], sVertY[k], 2);
			Add(-2, -2, 4, 4, 0);
			return parts;
		}

		/// <summary>用原语线条与中心填充画一颗小而清晰的五角星（10 段轮廓 + 5 条臂 + 中心填充）。</summary>
		private static void DrawSmallStar(int cx, int cy, SexyColor color)
		{
			int px = cx + sVertX[9], py = cy + sVertY[9];
			for (int k = 0; k < 10; k++)
			{
				int vx = cx + sVertX[k], vy = cy + sVertY[k];
				ModDrawApi.DrawLine(px, py, vx, vy, 1, color);
				if ((k & 1) == 1) ModDrawApi.DrawLine(cx, cy, vx, vy, 2, color); // 内凹顶点再向中心补粗线，增强五角填充感
				px = vx; py = vy;
			}
			for (int k = 0; k < 10; k += 2)
			{
				int tx = cx + sVertX[k], ty = cy + sVertY[k];
				ModDrawApi.DrawLine(cx, cy, tx, ty, 2, color); // 5 个星角中心线
			}
			ModDrawApi.FillRect(cx - 2, cy - 2, 4, 4, color);
		}
	}
}
