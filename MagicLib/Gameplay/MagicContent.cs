using System;
using System.IO;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	/// <summary>
	/// 魔法版通用内容宿主（库部分，不含任何具体派系/法术内容）：
	/// 负责定位 MOD 目录、加载本地化与法术数据文件，并提供与具体法术无关的自动施法选项工厂。
	/// 具体派系与具体内容由改版核心（MagicEdition.dll）注册。
	/// </summary>
	public static class MagicContent
	{
		public const string Owner = "magic_edition";
		public static MagicLoadReport LoadReport;
		public static string ModDirectory = string.Empty;
		/// <summary>可选：由具体内容提供的自定义格位物品视觉边界覆盖（库本身不引用任何具体物品）。</summary>
		public static Func<ModGridItem, ModVisualBounds?> GridItemVisualBoundsOverride;

		public static void Initialize(string modDir)
		{
			ModDirectory = string.IsNullOrEmpty(modDir) ? Path.GetDirectoryName(typeof(MagicContent).Assembly.Location) : modDir;
			MagicLoc.Load(Path.Combine(ModDirectory, "loc.json"));
			LoadReport = MagicContentLoader.LoadFile(Path.Combine(ModDirectory, "spells.json"));
			foreach (string warn in LoadReport.Warnings) SpellLogger.Warn("content warning: " + warn);
			foreach (string err in LoadReport.Errors) SpellLogger.Warn("content error: " + err);
			SpellLogger.Info("content loaded: resources=" + LoadReport.Resources + " statuses=" + LoadReport.Statuses + " reactions=" + LoadReport.Reactions + " spells=" + LoadReport.Spells + " errors=" + LoadReport.Errors.Count);
		}

		// ================= 自动施法选项工厂（同时供实时注册与读档重建） =================
		public const string MageSunflowerPersistPrefix = "mage_sunflower:";
		public const string PortalTombstonePersistPrefix = "portal_tombstone:";

		public static AutoCastOptions CreateMageSunflowerOptions(SpellTarget entity, string persistId)
		{
			SpellDefinition burst = MagicSpellCatalog.Get("magic_edition:sun_burst");
			AutoCastOptions opt = new AutoCastOptions
			{
				InitialDelayTicks = burst != null && burst.HasAutoCast ? burst.AutoCastInitialDelayTicks : 300, JitterTicks = burst != null && burst.HasAutoCast ? burst.AutoCastJitterTicks : 30, PersistId = persistId, MaxCasts = burst != null && burst.HasAutoCast ? burst.AutoCastMaxCasts : 0, CancelOnCasterDeath = true, Level = burst != null && burst.HasAutoCast ? burst.AutoCastLevel : 1,
				ShouldCast = delegate(SpellTarget t)
				{
					if (!t.IsValid || burst == null) return false;
					SpellBoard b = new SpellBoard(SpellAutoCastApi.CurrentBoardForCallback ?? t.BoardHintOrCurrent());
					if (b.Sun < 50) return true;
					foreach (SpellTarget z in b.GetZombies()) if (z.IsValid && z.Row == t.Row) return false;
					return true;
				}
			};
			return opt;
		}

		public static AutoCastOptions CreatePortalTombstoneOptions(ModGridItem item, SpellTarget entity, string persistId)
		{
			SpellDefinition summon = MagicSpellCatalog.Get("magic_edition:portal_summon");
			AutoCastOptions opt = new AutoCastOptions
			{
				InitialDelayTicks = summon != null && summon.HasAutoCast ? summon.AutoCastInitialDelayTicks : 400, JitterTicks = summon != null && summon.HasAutoCast ? summon.AutoCastJitterTicks : 0, PersistId = persistId, MaxCasts = summon != null && summon.HasAutoCast ? summon.AutoCastMaxCasts : 3, CancelOnCasterDeath = true, Level = summon != null && summon.HasAutoCast ? summon.AutoCastLevel : 1,
				OnExhausted = delegate(SpellTarget t) { try { if (item != null && item.IsValid) item.Remove(); } catch { } }
			};
			return opt;
		}

		public static string PersistIdForMage(SpellTarget entity, int row, int col) { return MageSunflowerPersistPrefix + row + ":" + col; }
		public static string PersistIdForPortal(int col, int row) { return PortalTombstonePersistPrefix + col + ":" + row; }
	}
}
