using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>魔法版静态内容：spells.json + 少量代码定义（自定义植物/格位物品/阳光投影/僵尸原型/冰墙禁锢状态）。</summary>
	public static class MagicContent
	{
		public const string Owner = "magic_edition";
		public const string ManaId = "mana";
		public const string IceBindStatusId = "magic_edition:ice_bind";
		public const string ZombieArchetypeId = "magic_edition:summoned_zombie";
		public const string IceWallId = "magic_edition:ice_wall";
		public const string PortalTombstoneId = "magic_edition:portal_tombstone";
		public const string SunDropCoinId = "magic_edition:sun_drop";
		public const string IceWallArtId = "magic_edition:ice_wall";
		public static int MageSunflowerSeedType = -1;
		public static MagicLoadReport LoadReport;
		public static string ModDirectory = string.Empty;

		public static void Initialize(string modDir)
		{
			ModDirectory = string.IsNullOrEmpty(modDir) ? Path.GetDirectoryName(typeof(MagicContent).Assembly.Location) : modDir;
			MagicLoc.Load(Path.Combine(ModDirectory, "loc.json"));
			try { ModArtRegistry.RegisterArt(new ModArtDefinition { Id = "ice_wall", Name = "冰墙", Path = "ice_wall.png", FrameCount = 1 }); }
			catch (Exception ex) { SpellLogger.Warn("ice_wall art register skipped: " + ex.Message); }
			MagicSchools.RegisterAll();
			RegisterBuiltinStats();
			RegisterIceBindStatus();
			RegisterSummonedZombie();
			RegisterSunDrop();
			RegisterGridItems();
			RegisterMageSunflower();
			LoadReport = MagicContentLoader.LoadFile(Path.Combine(ModDirectory, "spells.json"));
			ConfigureBuiltinReleaseRules();
			MagicSpellArt.AssignImages();
			foreach (string warn in LoadReport.Warnings) SpellLogger.Warn("content warning: " + warn);
			foreach (string err in LoadReport.Errors) SpellLogger.Warn("content error: " + err);
			SpellLogger.Info("content loaded: resources=" + LoadReport.Resources + " statuses=" + LoadReport.Statuses + " reactions=" + LoadReport.Reactions + " spells=" + LoadReport.Spells + " errors=" + LoadReport.Errors.Count);
		}

		private static void RegisterBuiltinStats()
		{
			StatSystem.RegisterStat(new ModStatDefinition { Id = "spell_power", Name = "法术强度", Description = "通用法术效果倍率（0.1=+10%）。" });
			StatSystem.RegisterStat(new ModStatDefinition { Id = "fire_power", Name = "火焰强度", Description = "火系法术/反应强度。" });
			StatSystem.RegisterStat(new ModStatDefinition { Id = "ice_power", Name = "冰霜强度", Description = "冰系法术/反应强度。" });
			StatSystem.RegisterStat(new ModStatDefinition { Id = "storm_power", Name = "雷霆强度", Description = "雷系法术/反应强度。" });
			StatSystem.RegisterStat(new ModStatDefinition { Id = "mana_regen_bonus", Name = "魔力回复", Description = "每周期额外魔力恢复。" });
		}
		/// <summary>内置法术的释放方式（对象/格子/场地任意位置）与 predicate；未设置的外部法术走 Targeting 默认推导。</summary>
		private static void ConfigureBuiltinReleaseRules()
		{
			Action<string, SpellReleaseMode, string, string> set = delegate(string id, SpellReleaseMode mode, string pred, string reason)
			{
				SpellDefinition d = MagicSpellCatalog.Get("magic_edition:" + id); if (d == null) return;
				d.ReleaseRule = SpellReleaseRules.Rule(mode, pred, reason);
			};
			set("fireball", SpellReleaseMode.Anywhere, "field.in == 1", "火球术只能释放在场地内");
			set("poison_mist", SpellReleaseMode.Anywhere, "field.in == 1", "毒雾术只能释放在场地内");
			set("meteor", SpellReleaseMode.Anywhere, "field.in == 1", "陨石术只能释放在场地内");
			set("frost_nova", SpellReleaseMode.Anywhere, "field.in == 1", "冰霜新星只能释放在场地内");
			set("arcane_charge", SpellReleaseMode.Anywhere, "field.in == 1", "奥术充能只能释放在场地内");
			set("ice_wall", SpellReleaseMode.Cell, "cell.in == 1", "冰墙术必须选择棋盘内的格子");
			set("thorn_trap", SpellReleaseMode.Cell, "cell.in == 1", "尖刺陷阱必须选择棋盘内的格子");
			set("summon_circle", SpellReleaseMode.Cell, "cell.in == 1", "召唤阵必须选择棋盘内的格子");
			set("raise_portal", SpellReleaseMode.Cell, "cell.in == 1", "唤灵墓碑必须选择棋盘内的格子");
			set("blood_sacrifice", SpellReleaseMode.Object, "target.tag.plant == 1", "血祭只能选择植物作为释放者");
			set("curse", SpellReleaseMode.Object, "target.tag.zombie == 1", "诅咒术只能选择僵尸");
			set("lightning_chain", SpellReleaseMode.Object, "target.tag.zombie == 1", "闪电链只能选择僵尸");
			set("spell_drain", SpellReleaseMode.Object, "target.tag.zombie_projectile == 1", "法术汲取只能选择敌方子弹");
			set("transmute", SpellReleaseMode.Object, "target.tag.coin == 1", "点金术只能选择金币或阳光");
			set("purify", SpellReleaseMode.Object, "target.tag.grid_item == 1", "净化术只能选择格位物品");
		}

		private static void RegisterIceBindStatus()
		{
			if (ModStatusRegistry.GetStatusDefinition(MagicContent.IceBindStatusId) != null) return;
			try
			{
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					Id = IceBindStatusId, Name = "冰墙禁锢", DurationTicks = 12, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 0f, TargetEntity = ModStatusTarget.Zombie, TintR = 150, TintG = 215, TintB = 255, PersistAcrossSave = true
				});
			}
			catch (Exception ex) { SpellLogger.Warn("ice_bind status register failed: " + ex.Message); }
		}

		private static void RegisterSummonedZombie()
		{
			try
			{
				ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
				{
					Id = "summoned_zombie", Name = "召唤僵尸", BaseZombieType = 0, ElitePoints = 0, ZombiePoints = 1, ZombieWeight = 0,
					HealthScale = 0.85f, SpeedScale = 0.9f, Description = "魔法召唤阵与传送门墓碑生成的普通僵尸。",
					AlmanacVisibility = ModAlmanacVisibility.Hide, ShowInSeedPreview = false
				});
			}
			catch (Exception ex) { SpellLogger.Warn("summoned_zombie register failed: " + ex.Message); }
		}

		private static void RegisterSunDrop()
		{
			try
			{
				ModCoinDefinition def = new ModCoinDefinition
				{
					Id = "sun_drop", Name = "阳光投影", Width = 30, Height = 30, SunValue = 15, MoneyValue = 0, LifetimeTicks = 600, Gravity = 0.10f,
					ApplyVelocity = true, AutoAwardOnCollect = true, LayerOrder = 20, Behaviour = new SunDropBehaviour()
				};
				ModCoinApi.RegisterCoin(def);
			}
			catch (Exception ex) { SpellLogger.Warn("sun_drop register failed: " + ex.Message); }
		}

		private static void RegisterGridItems()
		{
			try
			{
				ModGridItemApi.RegisterGridItem(new ModGridItemDefinition
				{
					Id = "ice_wall", Name = "冰墙", Width = 72, Height = 76, LayerOrder = 20,
					WorldZOrder = ModWorldRenderLayer.BeforePlants, // 法术产物：在植物/僵尸等场上对象之前渲染
					Behaviour = new IceWallBehaviour()
				});
			}
			catch (Exception ex) { SpellLogger.Warn("ice_wall register failed: " + ex.Message); }
			try
			{
				ModGridItemApi.RegisterGridItem(new ModGridItemDefinition
				{
					Id = "portal_tombstone", Name = "传送门墓碑", Width = 74, Height = 84, LayerOrder = 8,
					WorldZOrder = ModWorldRenderLayer.BeforePlants, // 法术产物：在植物/僵尸等场上对象之前渲染
					Behaviour = new PortalTombstoneBehaviour()
				});
			}
			catch (Exception ex) { SpellLogger.Warn("portal_tombstone register failed: " + ex.Message); }
		}

		private static void RegisterMageSunflower()
		{
			try
			{
				ModPlantDefinition def = new ModPlantDefinition
				{
					Id = "mage_sunflower", Name = "法师向日葵", VisualSeedType = (int)Lawn.SeedType.SEED_SUNFLOWER, Cost = 100, RefreshTime = 750, MaxHealth = 300,
					ProducesSun = false, AttackInterval = 0, ProjectileType = -1, AlwaysAvailable = true, Behaviour = new MageSunflowerBehaviour()
				};
				MageSunflowerSeedType = ModContentRegistry.RegisterPlant(def);
				try { ModAlmanacRegistry.RegisterEntry(new ModAlmanacEntry { Id = "magic_edition.mage_sunflower", Kind = "plant", TargetContentId = def.Id, Title = "法师向日葵", Description = "魔法版植物：每 300 tick 自动检测战场；阳光不足 50 或本行无敌人时自动施放阳光爆发，获得 50 点阳光。" }); } catch { }
			}
			catch (Exception ex) { SpellLogger.Warn("mage_sunflower register failed: " + ex.Message); }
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

	internal static class SpellTargetHints
	{
		/// <summary>为 ShouldCast 获取当前棋盘（代理线程始终在游戏主线程）。</summary>
		public static object BoardHintOrCurrent(this SpellTarget t) { return ModDebugApi.CurrentBoard; }
	}

	// ================= 自定义金币：阳光投影 =================
	public sealed class SunDropBehaviour : ModCoinBehaviour
	{
		public override void OnDraw(ModCoin coin, ModDrawContext d)
		{
			if (coin == null) return;
			// ModCoin.X/Y 为设计像素；世界绘制 API 使用逻辑虚拟屏（800x480）坐标，必须换算。
			int x = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(coin.Board, coin.X + coin.Width / 2f));
			int y = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(coin.Board, coin.Y + coin.Height / 2f));
			try
			{
				ModDrawApi.FillRect(x - 12, y - 12, 24, 24, new SexyColor(255, 214, 70, 220));
				ModDrawApi.DrawOutlineRect(x - 12, y - 12, 24, 24, new SexyColor(255, 248, 190), 2);
				ModDrawApi.DrawLine(x - 8, y, x + 8, y, 2, new SexyColor(255, 250, 210));
				ModDrawApi.DrawLine(x, y - 8, x, y + 8, 2, new SexyColor(255, 250, 210));
			}
			catch { }
		}
		public override void OnCollect(ModCoin coin)
		{
			if (coin == null) return;
			string raw = ModSaveApi.GetEntityData(coin, "sun_value");
			int sun;
			if (int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out sun) && sun > 0)
			{
				try { new SpellBoard(coin.Board).AddSun(sun); } catch { }
			}
			try { ModSaveApi.RemoveEntityData(coin, "sun_value"); } catch { }
		}
	}

	// ================= 自定义格位物品：冰墙 =================
	public sealed class IceWallBehaviour : ModGridItemBehaviour
	{
		public const int DefaultDurability = 480;
		public override void OnSpawn(ModGridItem item) { if (item != null) item.Timer = DefaultDurability; }
		public override bool BlocksPlantingAt(ModGridItem item, int gridX, int gridY)
		{
			if (item == null || item.IsDead) return false;
			return item.GridX == gridX && item.GridY == gridY;
		}
		public override void OnUpdate(ModGridItem item)
		{
			if (item == null || item.IsDead) return;
			SpellBoard board = new SpellBoard(item.Board);
			// item.X/Y 为设计像素，而 SpellTarget.X/Y 与 GetCellBounds 为逻辑虚拟屏坐标（800x480）。
			float centerScreenX = ModNativeWorldApi.DesignToScreenX(item.Board, item.X + item.Width / 2f);
			float centerScreenY = ModNativeWorldApi.DesignToScreenY(item.Board, item.Y + item.Height / 2f);
			int cx = (int)Math.Round(centerScreenX);
			int wx, wy, ww, wh;
			if (!TryGetDrawBounds(item, out wx, out wy, out ww, out wh) || ww <= 0) return;
			// 冰墙晶体的实际视觉横向范围（ice_wall.png 两侧留白约 12% / 10%），僵尸必须贴到晶体边缘才被阻挡。
			float wallLeft = wx + ww * 0.12f;
			float wallRight = wx + ww * 0.90f;
			int contact = 0;
			foreach (SpellTarget z in board.GetZombies())
			{
				if (!z.IsValid || !z.Zombie.IsAlive || z.Row != item.GridY) continue;
				float zx, zy, zw, zh;
				bool touching;
				if (ModVisualBoundsApi.TryGetZombieBounds(z.Zombie, out zx, out zy, out zw, out zh) && zw > 0f)
				{
					// 与僵尸实际图像包围盒相交：僵尸从右侧走来，其左缘贴到冰墙右缘即触发禁锢，隔一格不会触发。
					touching = zx <= wallRight && zx + zw >= wallLeft;
				}
				else
				{
					// 无重动画/无头上下文：退回僵尸中心必须落在冰墙本格范围内（不再使用 ±48 的跨格范围）。
					touching = z.X >= wallLeft && z.X <= wallRight;
				}
				if (!touching) continue;
				contact++;
				z.ApplyStatus(MagicContent.IceBindStatusId, 12, 1, item);
			}
			if (contact > 0)
			{
				item.CustomFloat += contact;
				// 每个接触僵尸每 4 tick 磨损 1 点耐久（Timer 存当前耐久）。
				if (((int)item.CustomFloat) % 4 == 0) item.Timer -= contact;
				if (item.Timer <= 0)
				{
					SpellSystem.PlayVfxAt(board.BoardObject, "ice_wall_break", cx, centerScreenY + ModNativeWorldApi.DesignToScreenLength(item.Board, 30f));
					item.Remove();
				}
			}
		}
		/// <summary>冰墙绘制矩形：优先取所属格子的完整像素矩形（与选择框/格子边界同源）；无棋盘几何时退回物品自身尺寸。</summary>
		internal static bool TryGetDrawBounds(ModGridItem item, out int x, out int y, out int w, out int h)
		{
			x = y = w = h = 0;
			if (item == null) return false;
			int bx, by, bw, bh;
			if (ModNativeWorldApi.GetCellBounds(item.Board, item.GridY, item.GridX, out bx, out by, out bw, out bh) && bw > 0 && bh > 0)
			{
				// 严格绘制在所属格子的完整像素矩形内（与选择框/格子边界同源），不再悬浮溢出。
				x = bx; y = by; w = bw; h = bh;
				return true;
			}
			x = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(item.Board, item.X + 4f));
			y = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(item.Board, item.Y + 2f));
			w = Math.Max(20, (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(item.Board, Math.Max(0, item.Width - 8))));
			h = Math.Max(20, (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(item.Board, Math.Max(0, item.Height - 8))));
			return true;
		}
		public override void OnDraw(ModGridItem item, ModDrawContext d)
		{
			if (item == null) return;
			int x, y, w, h;
			if (!TryGetDrawBounds(item, out x, out y, out w, out h)) return;
			int durability = Math.Max(0, Math.Min(DefaultDurability, item.Timer));
			float ratio = durability / (float)DefaultDurability;
			try
			{
				bool art = false;
				try { art = ModDrawApi.DrawImageStretched(MagicContent.IceWallArtId, x, y, w, h); } catch { art = false; }
				if (!art)
				{
					// 贴图尚未加载时的降级：半透明冰青色晶体块 + 高光，而不是缺图蓝条纹占位框。
					int ix = x + Math.Max(4, w / 10), iy = y + Math.Max(4, h / 10), iw = Math.Max(12, w - Math.Max(8, w / 5)), ih = Math.Max(12, h - Math.Max(8, h / 5));
					ModDrawApi.FillRect(ix, iy, iw, ih, new SexyColor(128, 211, 246, 225));
					ModDrawApi.DrawOutlineRect(ix, iy, iw, ih, new SexyColor(36, 102, 148), 2);
					ModDrawApi.FillRect(ix + 4, iy + 4, Math.Max(4, iw / 3), Math.Max(4, ih - 8), new SexyColor(225, 249, 255, 150));
					ModDrawApi.DrawLine(ix + iw / 2, iy + 5, ix + iw - 8, iy + ih / 2, 1, new SexyColor(234, 252, 255, 220));
				}
				int barW = Math.Max(20, w - 24), barX = x + 12, barY = y + h - 10, barH = 6;
				ModDrawApi.FillRect(barX - 1, barY - 1, barW + 2, barH + 2, new SexyColor(19, 48, 74, 235));
				ModDrawApi.FillRect(barX, barY, Math.Max(0, (int)(barW * ratio)), barH, ratio > 0.35f ? new SexyColor(120, 245, 200) : new SexyColor(255, 130, 110));
			}
			catch { }
		}
	}

	// ================= 自定义格位物品：传送门墓碑 =================
	public sealed class PortalTombstoneBehaviour : ModGridItemBehaviour
	{
		public override void OnSpawn(ModGridItem item)
		{
			if (item == null || item.IsDead) return;
			try
			{
				SpellDefinition spell = MagicSpellCatalog.Get("magic_edition:portal_summon");
				if (spell == null) return;
				SpellBoard board = new SpellBoard(item.Board);
				SpellTarget target = board.GetGridItems().FirstOrDefault(t => t.Kind == SpellEntityKind.GridItem && t.GridItem != null && ReferenceEquals(t.GridItem, item));
				if (!target.IsValid) return;
				string persistId = MagicContent.PersistIdForPortal(item.GridX, item.GridY);
				AutoCastOptions options = MagicContent.CreatePortalTombstoneOptions(item, target, persistId);
				SpellAutoCastApi.Unregister(target);
				SpellAutoCastApi.Register(item.Board, target, spell, 400, options);
			}
			catch (Exception ex) { SpellLogger.Warn("PortalTombstone OnSpawn failed: " + ex.Message); }
		}
		public override void OnDraw(ModGridItem item, ModDrawContext d)
		{
			if (item == null) return;
			// item.X/Y 为设计像素；ModDrawApi 使用逻辑虚拟屏坐标，因此位置与尺寸都要换算。
			int x = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(item.Board, item.X + 10f));
			int y = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(item.Board, item.Y + 2f));
			int w = Math.Max(24, (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(item.Board, Math.Max(0, item.Width - 20))));
			int h = Math.Max(30, (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(item.Board, Math.Max(0, item.Height - 6))));
			try
			{
				ModDrawApi.FillRect(x, y, w, h, new SexyColor(58, 36, 90, 220));
				ModDrawApi.DrawOutlineRect(x, y, w, h, new SexyColor(190, 120, 255), 2);
				int cx = x + w / 2, cy = y + h / 2;
				for (int r = 12; r <= 26; r += 7) ModDrawApi.DrawOutlineRect(cx - r, cy - r * 2 / 3, r * 2, r * 4 / 3, new SexyColor(160, 110, 255, 210), 1);
				ModDrawApi.FillRect(cx - 3, cy - 3, 6, 6, new SexyColor(245, 220, 255));
				ModDrawApi.DrawText("门", cx, y + 5, new SexyColor(240, 225, 255));
			}
			catch { }
		}
	}

	// ================= 自定义植物：法师向日葵 =================
	public sealed class MageSunflowerBehaviour : ModPlantBehaviour
	{
		public override void OnInitialize(ModPlantContext ctx)
		{
			if (ctx == null) return;
			try
			{
				SpellDefinition burst = MagicSpellCatalog.Get("magic_edition:sun_burst");
				if (burst == null) return;
				SpellBoard board = new SpellBoard(ctx.Board);
				foreach (SpellTarget p in board.GetPlants()) if (ReferenceEquals(p.Plant.Plant, ctx.Plant)) { MagicGameplay.TryRegisterMageSunflower(board, p, 300); break; }
			}
			catch (Exception ex) { SpellLogger.Warn("MageSunflower OnInitialize failed: " + ex.Message); }
		}
	}
}
