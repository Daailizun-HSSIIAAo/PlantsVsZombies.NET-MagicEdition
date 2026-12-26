// ============================================================================
// 内容侧：全关卡僵尸点数 / 精英点数倍率设置（默认 Z=6、E=2，可在 MOD 菜单调整）。
//
// 入口：F9 MOD 菜单 → 魔法版（magic_edition）→ 配置段两个 Choice 配置项（点击循环切换，
// 自动持久化到 Mods/magic_edition/mod_config.ini）。
//
// 宿主语义（ModLevelRegistry / elite_waves）：
//   * ZombiePointsMultiplier = Z：在 Board.PickZombieWaves 规划每波基础点数后乘 Z。
//   * ElitePointsMultiplier = E：精英点数独立倍率；系统1精英预算先由已乘 Z 的波次点数
//     算出 rawElitePoints，再乘 E。因此相对原版波预算的精英总倍率 = Z × E（默认 6×2=12）。
//
// 「所有关卡」覆盖方式：宿主 RegisterPointMultipliers 按关卡键精确匹配，没有通配符键；
// 而上下文解析顺序为 自定义关卡 Id > pvz:adventure:<1..50> > pvz:mode:<GameMode>。
// 因此这里对所有 GameMode 枚举键 + 冒险/QuickPlay 1..50 关号键 + ModLevelRegistry.AllLevels
// 中全部自定义关卡 Id（含其它 MOD 的关卡）统一注册，并在 LevelStarted 时补齐当前棋盘精确键
// 与新注册的自定义关卡 Id。优先级取 100，避免被默认优先级 0 的关卡注册项顶掉。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicPointMultiplierContent
	{
		public const string OwnerId = MagicContent.Owner;
		public const string ZombieConfigId = "magic_global_zombie_points_multiplier";
		public const string EliteConfigId = "magic_global_elite_points_multiplier";
		public const float DefaultZombieMultiplier = 6f;
		public const float DefaultEliteMultiplier = 2f;
		public const int DefaultZombieOptionIndex = 5;
		public const int DefaultEliteOptionIndex = 4;
		public const int Priority = 100;

		internal static readonly string[] ZombieOptions = { "1", "2", "3", "4", "5", "6", "8", "10", "12", "20" };
		internal static readonly string[] EliteOptions = { "0", "0.5", "1", "1.5", "2", "3", "4", "6", "8" };

		private static readonly object sGate = new object();
		private static readonly HashSet<string> sRegisteredKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private static bool sSubscribed;

		private static readonly Type sBoardType = Type.GetType("Lawn.Board, LAWN", false);
		private static readonly FieldInfo sBoardZMult = sBoardType != null ? sBoardType.GetField("mModZombiePointsMultiplier", BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sBoardEMult = sBoardType != null ? sBoardType.GetField("mModElitePointsMultiplier", BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sBoardEffEMult = sBoardType != null ? sBoardType.GetField("mModEffectiveElitePointsMultiplier", BindingFlags.NonPublic | BindingFlags.Instance) : null;

		/// <summary>applyOnStartup=false 用于 --mod-verify 无头自检：只登记菜单项与事件，由自检用例临时应用并清理，避免预先污染全局倍率表导致宿主倍率单测失败。</summary>
		public static void Initialize(bool applyOnStartup = true)
		{
			lock (sGate)
			{
				ModConfigRegistry.RegisterChoice(ZombieConfigId, "全关卡僵尸点数倍率", ZombieOptions, DefaultZombieOptionIndex, OnZombieChoiceChanged, false);
				ModConfigRegistry.RegisterChoice(EliteConfigId, "全关卡精英点数倍率(独立)", EliteOptions, DefaultEliteOptionIndex, OnEliteChoiceChanged, false);
				if (!sSubscribed)
				{
					ModLevelEventApi.LevelStarted += OnLevelStarted;
					sSubscribed = true;
				}
				if (applyOnStartup) ApplyCurrentFromConfig();
			}
		}

		public static void Shutdown()
		{
			lock (sGate)
			{
				if (sSubscribed)
				{
					try { ModLevelEventApi.LevelStarted -= OnLevelStarted; } catch { }
					sSubscribed = false;
				}
				ClearAllRegistrations();
			}
		}

		/// <summary>读取当前菜单配置选中的两个倍率。</summary>
		public static void GetConfiguredMultipliers(out float zombieMultiplier, out float eliteMultiplier)
		{
			ModConfigItem zItem;
			ModConfigItem eItem;
			zombieMultiplier = DefaultZombieMultiplier;
			eliteMultiplier = DefaultEliteMultiplier;
			if (ModConfigRegistry.TryGetItem(ZombieConfigId, out zItem) && zItem != null && zItem.Kind == ModConfigKind.Choice)
			{
				float v;
				if (TryOptionValue(zItem, out v)) zombieMultiplier = v;
			}
			if (ModConfigRegistry.TryGetItem(EliteConfigId, out eItem) && eItem != null && eItem.Kind == ModConfigKind.Choice)
			{
				float v;
				if (TryOptionValue(eItem, out v)) eliteMultiplier = v;
			}
		}

		public static void ApplyCurrentFromConfig()
		{
			float z, e;
			GetConfiguredMultipliers(out z, out e);
			ApplyMultipliers(z, e);
		}

		/// <summary>
		/// 对全部关卡键注册/更新 Z 与 E（不写 mod_config.ini，便于代码调用与自检）。
		/// 僵尸点数预算在关卡 InitLevel 规划波次时定型：菜单改动对后续进入/重开的关卡完整生效；
		/// 当前已在场的棋盘会同步刷新缓存倍率字段（影响尚未缓存的点数查询）。
		/// </summary>
		public static void ApplyMultipliers(float zombieMultiplier, float eliteMultiplier)
		{
			if (float.IsNaN(zombieMultiplier) || float.IsInfinity(zombieMultiplier) || zombieMultiplier < 0f)
				throw new ArgumentOutOfRangeException(nameof(zombieMultiplier));
			if (float.IsNaN(eliteMultiplier) || float.IsInfinity(eliteMultiplier) || eliteMultiplier < 0f)
				throw new ArgumentOutOfRangeException(nameof(eliteMultiplier));

			lock (sGate)
			{
				HashSet<string> next = CollectTargetKeys(null);
				List<string> stale = new List<string>();
				foreach (string oldKey in sRegisteredKeys)
				{
					if (!next.Contains(oldKey)) stale.Add(oldKey);
				}
				for (int i = 0; i < stale.Count; i++)
				{
					try { ModLevelRegistry.ClearPointMultipliers(stale[i]); } catch { }
					sRegisteredKeys.Remove(stale[i]);
				}
				foreach (string key in next)
				{
					try
					{
						ModLevelRegistry.RegisterPointMultipliers(key, zombieMultiplier, eliteMultiplier, Priority);
						sRegisteredKeys.Add(key);
					}
					catch (Exception ex)
					{
						try { SpellLogger.Info("[point_mult] register failed key=" + key + ": " + ex.Message); } catch { }
					}
				}
			}
		}

		internal static void ClearAllRegistrations()
		{
			lock (sGate)
			{
				foreach (string key in sRegisteredKeys)
				{
					try { ModLevelRegistry.ClearPointMultipliers(key); } catch { }
				}
				sRegisteredKeys.Clear();
			}
		}

		internal static int RegisteredKeyCount
		{
			get { lock (sGate) return sRegisteredKeys.Count; }
		}

		private static HashSet<string> CollectTargetKeys(object extraBoard)
		{
			HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (int lv = 1; lv <= 50; lv++) keys.Add(ModLevelSpawnApi.AdventureLevelKey(lv));
			foreach (object raw in Enum.GetValues(typeof(GameMode)))
			{
				GameMode mode = (GameMode)raw;
				if (Enum.IsDefined(typeof(GameMode), mode)) keys.Add(ModLevelSpawnApi.GameModeKey(mode));
			}
			try
			{
				foreach (ModLevelDefinition def in ModLevelRegistry.AllLevels)
				{
					if (def != null && !string.IsNullOrWhiteSpace(def.Id)) keys.Add(def.Id.Trim());
				}
			}
			catch { }
			if (!string.IsNullOrWhiteSpace(ModLevelRegistry.CurrentLevelId)) keys.Add(ModLevelRegistry.CurrentLevelId.Trim());
			if (extraBoard != null)
			{
				try
				{
					string boardKey = ModLevelSpawnApi.GetLevelKeyForBoard(extraBoard);
					if (!string.IsNullOrWhiteSpace(boardKey)) keys.Add(boardKey.Trim());
				}
				catch { }
			}
			return keys;
		}

		private static void SyncBoardCachedFields(object board, float z, float e)
		{
			if (board == null || sBoardType == null || !sBoardType.IsInstanceOfType(board)) return;
			try
			{
				if (sBoardZMult != null) sBoardZMult.SetValue(board, z);
				if (sBoardEMult != null) sBoardEMult.SetValue(board, e);
				if (sBoardEffEMult != null) sBoardEffEMult.SetValue(board, z * e);
			}
			catch { }
		}

		private static void SyncCurrentBoard(float z, float e)
		{
			try { SyncBoardCachedFields(ModSceneQuery.CurrentBoard(), z, e); } catch { }
		}

		private static bool TryOptionValue(ModConfigItem item, out float value)
		{
			value = 1f;
			if (item == null || item.Options == null || item.Options.Length == 0) return false;
			int idx = Math.Max(0, Math.Min(item.Options.Length - 1, item.IntValue));
			return float.TryParse(item.Options[idx], NumberStyles.Float, CultureInfo.InvariantCulture, out value)
				&& !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
		}

		private static void OnZombieChoiceChanged(int index)
		{
			ApplyCurrentFromConfig();
			float z, e;
			GetConfiguredMultipliers(out z, out e);
			SyncCurrentBoard(z, e);
		}

		private static void OnEliteChoiceChanged(int index)
		{
			ApplyCurrentFromConfig();
			float z, e;
			GetConfiguredMultipliers(out z, out e);
			SyncCurrentBoard(z, e);
		}

		private static void OnLevelStarted(object sender, ModBoardEventArgs e)
		{
			try
			{
				lock (sGate)
				{
					ApplyCurrentFromConfig();
					// 把当前棋盘精确键也补进注册表（应对运行时动态生成、尚未进入 AllLevels 快照的自定义关卡）
					if (e != null && e.Board != null)
					{
						float z, ev;
						GetConfiguredMultipliers(out z, out ev);
						string key = ModLevelSpawnApi.GetLevelKeyForBoard(e.Board);
						if (!string.IsNullOrWhiteSpace(key) && !sRegisteredKeys.Contains(key.Trim()))
						{
							string k = key.Trim();
							ModLevelRegistry.RegisterPointMultipliers(k, z, ev, Priority);
							sRegisteredKeys.Add(k);
						}
						SyncBoardCachedFields(e.Board, z, ev);
					}
				}
			}
			catch { }
		}

	}
}
