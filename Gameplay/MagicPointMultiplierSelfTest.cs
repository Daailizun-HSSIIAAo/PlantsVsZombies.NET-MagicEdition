// ============================================================================
// 内容侧自检：全关卡僵尸/精英点数倍率配置项、默认 6/2、全关卡键覆盖、优先级、
// 动态调整与卸载清理（不调用会写 mod_config.ini 的 Activate/SetChoice，避免污染磁盘）。
// ============================================================================
using System;
using System.Collections.Generic;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicPointMultiplierSelfTest
	{
		private const string OtherOwner = "magic_pm_selftest_other";

		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("point-multiplier (content)", RunTests);
		}

		private static bool Near(float a, float b) { return Math.Abs(a - b) < 0.0005f; }

		private static bool ContextMults(int gameMode, int level, string customId, float ez, float ee)
		{
			float z, e; string owner;
			if (!ModLevelRegistry.TryGetPointMultipliersForContext(gameMode, level, customId, out z, out e, out owner)) return false;
			return Near(z, ez) && Near(e, ee) && string.Equals(owner, MagicPointMultiplierContent.OwnerId, StringComparison.OrdinalIgnoreCase);
		}

		private static void RunTests()
		{
			string prevCustomId = ModLevelRegistry.CurrentLevelId;
			try
			{
				// ---- PM01 配置项注册：Choice 类型、默认档位 6 与 2 ----
				ModConfigItem zItem, eItem;
				bool hasItems = ModConfigRegistry.TryGetItem(MagicPointMultiplierContent.ZombieConfigId, out zItem)
					&& ModConfigRegistry.TryGetItem(MagicPointMultiplierContent.EliteConfigId, out eItem)
					&& zItem != null && eItem != null
					&& zItem.Kind == ModConfigKind.Choice && eItem.Kind == ModConfigKind.Choice
					&& zItem.Options != null && eItem.Options != null
					&& MagicPointMultiplierContent.DefaultZombieOptionIndex < zItem.Options.Length
					&& MagicPointMultiplierContent.DefaultEliteOptionIndex < eItem.Options.Length
					&& zItem.Options[MagicPointMultiplierContent.DefaultZombieOptionIndex] == "6"
					&& eItem.Options[MagicPointMultiplierContent.DefaultEliteOptionIndex] == "2";
				MagicSelfTest.Check("PM01 config choices registered with defaults Z=6 / E=2", hasItems);

				// ---- PM02 默认 6/2 覆盖冒险 1/50、QuickPlay、小游戏 GameMode 与自定义关卡 Id ----
				MagicPointMultiplierContent.ApplyMultipliers(6f, 2f);
				bool adv = ContextMults((int)GameMode.GAMEMODE_ADVENTURE, 1, null, 6f, 2f)
					&& ContextMults((int)GameMode.GAMEMODE_ADVENTURE, 50, null, 6f, 2f)
					&& ContextMults((int)GameMode.GAMEMODE_QUICKPLAY_15, 15, null, 6f, 2f);
				bool mode = ContextMults((int)GameMode.GAMEMODE_CHALLENGE_WAR_AND_PEAS_2, 3, null, 6f, 2f)
					&& ContextMults((int)GameMode.GAMEMODE_CHALLENGE_BEGHOULED, 1, null, 6f, 2f);
				float ez, ee, effE; string mOwner;
				bool eff = ModLevelRegistry.TryGetEffectivePointMultipliersForContext(
					(int)GameMode.GAMEMODE_ADVENTURE, 10, null, out ez, out ee, out effE, out mOwner)
					&& Near(ez, 6f) && Near(ee, 2f) && Near(effE, 12f);
				bool customAll = true;
				int customCount = 0;
				foreach (ModLevelDefinition def in ModLevelRegistry.AllLevels)
				{
					if (def == null || string.IsNullOrEmpty(def.Id)) continue;
					customCount++;
					if (!ContextMults((int)GameMode.GAMEMODE_CHALLENGE_BEGHOULED, 2, def.Id, 6f, 2f)) customAll = false;
				}
				ModLevelRegistry.CurrentLevelId = null;
				MagicSelfTest.Check("PM02 Z=6 E=2 covers adventure 1..50 / quickplay / game modes / custom ids (customs="
					+ customCount + ") and effectiveElite=Z*E=12", adv && mode && eff && customAll);

				// ---- PM03 优先级 100：其它 Owner 用优先级 10 设置同关卡时不被顶掉 ----
				string adv5 = ModLevelSpawnApi.AdventureLevelKey(5);
				using (ModContext.Activate(new ModOwner(OtherOwner, "点数倍率自检", null)))
				{
					ModLevelRegistry.RegisterPointMultipliers(adv5, 99f, 99f, 10);
				}
				MagicPointMultiplierContent.ApplyMultipliers(4f, 3f);
				bool priorityOk = ContextMults((int)GameMode.GAMEMODE_ADVENTURE, 5, null, 4f, 3f)
					&& ContextMults((int)GameMode.GAMEMODE_ADVENTURE, 6, null, 4f, 3f);
				using (ModContext.Activate(new ModOwner(OtherOwner, "点数倍率自检", null)))
				{
					ModLevelRegistry.ClearPointMultipliers(adv5);
				}
				MagicSelfTest.Check("PM03 priority=100 overrides default/low-priority level multipliers", priorityOk);

				// ---- PM04 清理注销后可完全移除本 MOD 倍率项，再按菜单配置恢复；最后再次清理避免污染宿主单测 ----
				MagicPointMultiplierContent.ClearAllRegistrations();
				float rz, re; string ro;
				bool cleared = !ModLevelRegistry.TryGetPointMultipliers(adv5, out rz, out re, out ro)
					&& !ModLevelRegistry.TryGetPointMultipliers("pvz:mode:" + GameMode.GAMEMODE_CHALLENGE_BEGHOULED, out rz, out re, out ro)
					&& MagicPointMultiplierContent.RegisteredKeyCount == 0;
				MagicPointMultiplierContent.ApplyCurrentFromConfig();
				float cz, ce;
				MagicPointMultiplierContent.GetConfiguredMultipliers(out cz, out ce);
				bool restored = ContextMults((int)GameMode.GAMEMODE_ADVENTURE, 7, null, cz, ce)
					&& MagicPointMultiplierContent.RegisteredKeyCount >= 50;
				MagicPointMultiplierContent.ClearAllRegistrations();
				bool cleanedAfter = MagicPointMultiplierContent.RegisteredKeyCount == 0
					&& !ModLevelRegistry.TryGetPointMultipliers(adv5, out rz, out re, out ro);
				MagicSelfTest.Check("PM04 ClearAllRegistrations removes entries, config re-applies, cleanup leaves registry clean", cleared && restored && cleanedAfter);
			}
			finally
			{
				ModLevelRegistry.CurrentLevelId = prevCustomId;
				try { MagicPointMultiplierContent.ClearAllRegistrations(); } catch { }
			}
		}
	}
}
