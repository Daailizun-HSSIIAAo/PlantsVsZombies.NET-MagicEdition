// 仅用于无头自检的示例法术夹具（不随改版核心注册，不属于实际游戏内容）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lawn.Modding;
using MagicEdition.Gameplay;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Tests
{
	internal sealed class FixtureSchool : SpellSchool
	{
		public FixtureSchool(SpellSchoolDefinition def) : base(def) { }
		public override void RenderButton(SpellSchoolButtonContext context) { }
		public override void RenderDefaultSpellImage(SpellImageContext context) { }
	}

	public static class ExampleFixtures
	{
		public const string IceWallId = "magic_edition:ice_wall";
		public const string IceWallArtId = "magic_edition:ice_wall";
		public const string IceBindStatusId = "magic_edition:ice_bind";
		public const string ZombieArchetypeId = "magic_edition:summoned_zombie";
		public const string SunDropCoinId = "magic_edition:sun_drop";
		public const string PortalTombstoneId = "magic_edition:portal_tombstone";
		public static int MageSunflowerSeedType = -1;

		public static string FixtureSpellsPath
		{
			get
			{
				string dir = MagicContent.ModDirectory;
				if (!string.IsNullOrEmpty(dir))
				{
					string candidate = Path.Combine(dir, "MagicLib", "Tests", "Fixtures", "example_spells.json");
					if (File.Exists(candidate)) return candidate;
					candidate = Path.Combine(dir, "..", "..", "..", "MagicLib", "Tests", "Fixtures", "example_spells.json");
					if (File.Exists(candidate)) return candidate;
				}
				return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MagicLib", "Tests", "Fixtures", "example_spells.json");
			}
		}

		private static string ReadResource(string name)
		{
			using (System.IO.Stream s = typeof(ExampleFixtures).Assembly.GetManifestResourceStream(name))
			{
				if (s == null) return null;
				using (System.IO.StreamReader r = new System.IO.StreamReader(s, System.Text.Encoding.UTF8)) return r.ReadToEnd();
			}
		}

		public static void Register()
		{
			string locJson = ReadResource("MagicEdition.Tests.Fixtures.loc.json");
			string spellsJson = ReadResource("MagicEdition.Tests.Fixtures.example_spells.json");
			if (!string.IsNullOrEmpty(locJson)) MagicLoc.LoadJson(locJson);
			MagicLoadReport r = MagicContentLoader.LoadJson(spellsJson ?? "{}", "example_spells_fixture");
			MagicContent.LoadReport = r;
			try { ModArtRegistry.RegisterArt(new ModArtDefinition { Id = "ice_wall", Name = "冰墙", Path = "ice_wall.png", FrameCount = 1 }); }
			catch (Exception ex) { SpellLogger.Warn("ice_wall art register skipped: " + ex.Message); }
			RegisterBuiltinStats();
			RegisterIceBindStatus();
			RegisterSummonedZombie();
			RegisterSunDrop();
			RegisterGridItems();
			RegisterMageSunflower();
			ConfigureBuiltinReleaseRules();
			MagicSpellArt.AssignImages();
			// 历史示例法术使用的旧派系 ID 别名（仅自检夹具注册，改版核心不注册这些别名）。
			string[] legacyFactions = { "ice", "nature", "light", "spirit", "storm" };
			foreach (string fid in legacyFactions)
			{
				if (SpellSchoolRegistry.Get(fid) != null) continue;
				new FixtureSchool(new SpellSchoolDefinition { Id = fid, Name = fid, Glyph = "✦" }).Register();
			}
			MagicContent.GridItemVisualBoundsOverride = delegate(ModGridItem item)
			{
				if (item == null || !string.Equals(item.DefinitionId, IceWallId, StringComparison.OrdinalIgnoreCase)) return null;
				int dx, dy, dw, dh;
				return IceWallBehaviour.TryGetDrawBounds(item, out dx, out dy, out dw, out dh) && dw > 0 && dh > 0
					? (ModVisualBounds?)ModVisualBounds.FromLTRB(dx, dy, dx + dw, dy + dh) : null;
			};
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
			if (ModStatusRegistry.GetStatusDefinition(IceBindStatusId) != null) return;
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
	}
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
				z.ApplyStatus(MagicEdition.Tests.ExampleFixtures.IceBindStatusId, 12, 1, item);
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
				try { art = ModDrawApi.DrawImageStretched(MagicEdition.Tests.ExampleFixtures.IceWallArtId, x, y, w, h); } catch { art = false; }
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
namespace MagicEdition.Gameplay
{
	/// <summary>每张法术自行设定的图像（纯绘制）。部分法术不设 Image，用于验证派系默认图像兜底。</summary>
	public static class MagicSpellArt
	{
		private static SexyColor C(int r, int g, int b, int a = 255) { return new SexyColor(r, g, b, a); }
		private static readonly HashSet<string> sSchoolDefaultImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "magic_edition:frost_nova", "magic_edition:arcane_charge" };

		public static void AssignImages()
		{
			foreach (SpellDefinition def in MagicSpellCatalog.All())
			{
				if (sSchoolDefaultImages.Contains(def.Id)) { def.Image = null; def.DetailImage = null; continue; }
				def.Image = SpellImageDefinition.Draw(delegate(SpellImageContext ctx) { DrawSpell(ctx, false); });
				if (def.Id == "magic_edition:fireball" || def.Id == "magic_edition:meteor" || def.Id == "magic_edition:curse" || def.Id == "magic_edition:raise_portal")
					def.DetailImage = SpellImageDefinition.Draw(delegate(SpellImageContext ctx) { DrawSpell(ctx, true); });
				else def.DetailImage = null;
			}
		}

		private static string ShortId(SpellDefinition def) { string id = def != null ? def.Id : string.Empty; int c = id.IndexOf(':'); return c >= 0 ? id.Substring(c + 1) : id; }

		private static void DrawSpell(SpellImageContext ctx, bool detail)
		{
			SpellDefinition def = ctx.Spell; if (def == null) return;
			string id = ShortId(def); SpellSchool school = ctx.School ?? SpellSchoolRegistry.Get(def.SchoolId);
			SexyColor accent = school != null ? school.Accent : C(180, 150, 255);
			SexyColor dark = school != null ? school.AccentDark : C(60, 45, 110);
			ModUIRect r = ctx.Rect; int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
			// 纸张/底色
			SexyColor bgTop = id == "poison_mist" ? C(40, 74, 56) : (id == "blood_sacrifice" ? C(92, 26, 36) : (id == "purify" ? C(76, 94, 118) : (id == "transmute" ? C(104, 76, 28) : dark)));
			SexyColor bgBottom = new SexyColor(Math.Max(0, bgTop.mRed / 2), Math.Max(0, bgTop.mGreen / 2), Math.Max(0, bgTop.mBlue / 2));
			ModUIPaint.GradientRect(r, new SexyColor(Math.Min(255, bgTop.mRed + 42), Math.Min(255, bgTop.mGreen + 42), Math.Min(255, bgTop.mBlue + 42)), bgBottom, false);
			int unit = Math.Max(10, Math.Min(r.Width, r.Height) / 6);
			for (int k = 0; k < 3; k++) CircleOutline(cx, cy, unit * (2 + k), new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, (byte)(90 - k * 24)), k == 0 ? 2 : 1);
			switch (id)
			{
				case "fireball":
					ModUIPaint.Circle(cx, cy + 2, unit, C(255, 132, 58)); ModUIPaint.Circle(cx - unit / 3, cy - unit / 4, unit * 2 / 3, C(255, 205, 92));
					ModDrawApi.DrawLine(cx + unit, cy - unit, cx + unit * 2, cy - unit * 2, 3, C(255, 120, 50)); ModDrawApi.DrawLine(cx + unit * 2, cy - unit * 2, cx + unit * 3, cy - unit, 2, C(255, 200, 80));
					if (detail) { ModDrawApi.DrawLine(cx - unit * 2, cy + unit, cx - unit * 3, cy + unit * 2, 3, C(255, 110, 45)); ModDrawApi.DrawLine(cx - unit * 2, cy - unit, cx - unit * 3, cy - unit * 2, 2, C(255, 170, 70)); }
					break;
				case "poison_mist":
					ModUIPaint.Circle(cx - unit, cy + unit / 3, unit, C(108, 218, 132, 200)); ModUIPaint.Circle(cx + unit / 2, cy, unit * 5 / 4, C(76, 188, 112, 195)); ModUIPaint.Circle(cx + unit * 3 / 2, cy + unit / 2, unit * 3 / 4, C(130, 236, 150, 190));
					for (int k = 0; k < 4; k++) ModDrawApi.DrawLine(cx - unit * 2 + k * unit, cy + unit * 2, cx - unit * 2 + k * unit + unit / 2, cy + unit * 3, 2, C(190, 250, 200, 170));
					break;
				case "ice_wall":
					for (int col = -1; col <= 1; col++) for (int row = -1; row <= 1; row++) ModUIPaint.RoundedRect(new ModUIRect(cx + col * unit + 2, cy + row * unit / 2 + 2, unit - 4, unit / 2 + 4), 3, C(150 + col * 12, 218, 255, 235));
					ModDrawApi.DrawLine(cx - unit * 2, cy - unit, cx - unit / 2, cy + unit * 2, 2, C(235, 250, 255, 210));
					break;
				case "thorn_trap":
					for (int k = -2; k <= 2; k++) { ModDrawApi.DrawLine(cx + k * unit / 2, cy + unit * 2, cx + k * unit / 2, cy - unit, 3, C(226, 150, 132)); ModDrawApi.DrawLine(cx + k * unit / 2, cy + unit * 2, cx + k * unit / 2, cy - unit, 1, C(255, 230, 210)); }
					ModUIPaint.RoundedRect(new ModUIRect(cx - unit * 2, cy + unit, unit * 4, unit / 2), 2, C(82, 44, 42));
					break;
				case "meteor":
					ModUIPaint.Circle(cx + unit / 2, cy, unit * 5 / 4, C(202, 92, 54)); ModUIPaint.Circle(cx + unit / 2, cy, unit * 3 / 4, C(255, 160, 76));
					ModDrawApi.DrawLine(cx - unit, cy - unit, cx + unit * 3, cy - unit * 2, 4, C(255, 126, 46)); ModDrawApi.DrawLine(cx - unit * 2, cy + unit / 2, cx + unit * 2, cy + unit, 2, C(255, 196, 94));
					if (detail) { CircleOutline(cx - unit * 2, cy + unit * 2, unit, C(255, 210, 120, 180), 2); CircleOutline(cx - unit * 2, cy + unit * 2, unit + 8, C(255, 160, 80, 110), 1); }
					break;
				case "summon_circle":
					CircleOutline(cx, cy, unit * 2, C(226, 170, 255), 2); CircleOutline(cx, cy, unit * 3 / 2, C(180, 126, 255), 1);
					for (int k = 0; k < 6; k++) { double a = k * Math.PI / 3; ModDrawApi.DrawLine(cx + (int)(Math.Cos(a) * unit * 3 / 2), cy + (int)(Math.Sin(a) * unit * 3 / 2), cx + (int)(Math.Cos(a + Math.PI) * unit * 3 / 2), cy + (int)(Math.Sin(a + Math.PI) * unit * 3 / 2), 1, C(208, 156, 255, 170)); }
					ModDrawApi.DrawText("召", cx, cy - 7, C(250, 235, 255), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 1.1f);
					break;
				case "sun_rain":
					ModUIPaint.Circle(cx - unit, cy - unit / 2, unit, C(255, 219, 86)); for (int k = 0; k < 8; k++) { double a = k * Math.PI / 4; ModDrawApi.DrawLine(cx - unit + (int)(Math.Cos(a) * unit * 1.2), cy - unit / 2 + (int)(Math.Sin(a) * unit * 1.2), cx - unit + (int)(Math.Cos(a) * unit * 1.6), cy - unit / 2 + (int)(Math.Sin(a) * unit * 1.6), 2, C(255, 230, 130)); }
					for (int k = 0; k < 4; k++) ModDrawApi.DrawLine(cx + k * unit / 2 + 2, cy, cx + k * unit / 2 - 2, cy + unit * 3 / 2, 2, C(150, 225, 255, 210));
					ModUIPaint.Circle(cx + unit, cy + unit / 2, unit / 2, C(180, 238, 255, 220));
					break;
				case "blood_sacrifice":
					ModUIPaint.Circle(cx, cy, unit * 3 / 2, C(236, 76, 96)); ModUIPaint.Circle(cx, cy - unit / 2, unit, C(238, 92, 104)); ModDrawApi.DrawLine(cx, cy - unit * 2, cx, cy - unit * 3 / 2, 3, C(255, 150, 160));
					ModDrawApi.DrawText("血", cx, cy - 8, C(255, 232, 234), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 1.1f);
					break;
				case "curse":
					ModDrawApi.DrawLine(cx - unit * 2, cy, cx, cy - unit, 3, C(206, 120, 255)); ModDrawApi.DrawLine(cx, cy - unit, cx + unit * 2, cy, 3, C(206, 120, 255)); ModDrawApi.DrawLine(cx + unit * 2, cy, cx, cy + unit, 3, C(206, 120, 255)); ModDrawApi.DrawLine(cx, cy + unit, cx - unit * 2, cy, 3, C(206, 120, 255));
					ModUIPaint.Circle(cx, cy, unit / 2, C(255, 210, 240)); CircleOutline(cx, cy, unit * 3, C(230, 150, 255, 130), 1);
					if (detail) { CircleOutline(cx, cy, unit * 4, C(170, 100, 240, 100), 1); ModDrawApi.DrawLine(cx - unit * 3, cy - unit * 2, cx - unit * 4, cy - unit * 3, 2, C(200, 130, 255, 180)); ModDrawApi.DrawLine(cx + unit * 3, cy + unit * 2, cx + unit * 4, cy + unit * 3, 2, C(200, 130, 255, 180)); }
					break;
				case "lightning_chain":
					ModDrawApi.DrawLine(cx + unit, cy - unit * 2, cx - unit / 2, cy, 4, C(255, 238, 120)); ModDrawApi.DrawLine(cx - unit / 2, cy, cx + unit / 2, cy, 4, C(255, 238, 120)); ModDrawApi.DrawLine(cx + unit / 2, cy, cx - unit, cy + unit * 2, 4, C(255, 238, 120));
					ModDrawApi.DrawLine(cx + unit * 2, cy - unit, cx + unit * 3, cy, 2, C(255, 238, 160, 190)); ModDrawApi.DrawLine(cx - unit * 2, cy, cx - unit * 3, cy + unit, 2, C(255, 238, 160, 190));
					break;
				case "spell_drain":
					CircleOutline(cx, cy, unit * 2, C(130, 220, 255, 200), 2); CircleOutline(cx, cy, unit, C(190, 238, 255, 230), 2);
					ModDrawApi.DrawLine(cx - unit * 3, cy, cx - unit / 2, cy, 2, C(255, 226, 140)); ModDrawApi.DrawLine(cx - unit, cy - unit / 2, cx - unit / 2, cy, 2, C(255, 226, 140)); ModDrawApi.DrawLine(cx - unit, cy + unit / 2, cx - unit / 2, cy, 2, C(255, 226, 140));
					ModUIPaint.Circle(cx + unit, cy - unit * 2 / 3, unit / 3, C(255, 230, 120));
					break;
				case "transmute":
					ModUIPaint.Circle(cx, cy, unit * 3 / 2, C(255, 206, 80)); CircleOutline(cx, cy, unit * 3 / 2, C(255, 248, 190), 2); CircleOutline(cx, cy, unit * 2 / 3, C(200, 142, 42), 2);
					ModDrawApi.DrawLine(cx, cy - unit, cx, cy + unit, 2, C(255, 246, 200)); ModDrawApi.DrawLine(cx - unit, cy, cx + unit, cy, 2, C(255, 246, 200));
					break;
				case "purify":
					ModUIPaint.Circle(cx, cy, unit * 3 / 2, C(235, 245, 255)); CircleOutline(cx, cy, unit * 2, C(180, 225, 255, 220), 2);
					for (int k = 0; k < 8; k++) { double a = k * Math.PI / 4; ModDrawApi.DrawLine(cx, cy, cx + (int)(Math.Cos(a) * unit * 2.4), cy + (int)(Math.Sin(a) * unit * 2.4), 2, C(190, 228, 255, 170)); }
					ModDrawApi.DrawText("净", cx, cy - 7, C(72, 96, 128), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 1.1f);
					break;
				case "raise_portal":
					ModUIPaint.RoundedRect(new ModUIRect(cx - unit, cy - unit * 3 / 2, unit * 2, unit * 3), 6, C(66, 42, 104)); ModUIPaint.RoundedOutline(new ModUIRect(cx - unit, cy - unit * 3 / 2, unit * 2, unit * 3), 6, C(190, 140, 255), 2);
					CircleOutline(cx, cy, unit * 3 / 4, C(222, 170, 255), 2); ModUIPaint.Circle(cx, cy, unit / 4, C(246, 230, 255)); ModDrawApi.DrawLine(cx - unit * 3 / 2, cy + unit * 3 / 2, cx + unit * 3 / 2, cy + unit * 3 / 2, 3, C(180, 130, 255));
					if (detail) CircleOutline(cx, cy - unit / 4, unit * 2, C(190, 140, 255, 90), 1);
					break;
				default:
					ModDrawApi.DrawText(string.IsNullOrEmpty(def.IconGlyph) ? "✦" : def.IconGlyph, cx, cy - 10, C(255, 248, 230), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, detail ? 1.7f : 1.25f); break;
			}
			if (detail) { ModUIPaint.RoundedOutline(new ModUIRect(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4), 8, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 160), 1); }
		}

		private static void CircleOutline(int cx, int cy, int radius, SexyColor color, int thickness)
		{
			if (radius <= 0) return; int px = cx + radius, py = cy; int segs = 34;
			for (int i = 1; i <= segs; i++)
			{
				double a = i * Math.PI * 2 / segs; int x = cx + (int)Math.Round(Math.Cos(a) * radius), y = cy + (int)Math.Round(Math.Sin(a) * radius);
				ModDrawApi.DrawLine(px, py, x, y, thickness, color); px = x; py = y;
			}
		}
	}
}
