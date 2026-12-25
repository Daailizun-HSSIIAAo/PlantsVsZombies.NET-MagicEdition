using System;
using System.Collections.Generic;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>内置学派注册：每个学派自行设定卡槽按钮画法与默认法术图像（第三方可注册同结构自定义学派）。</summary>
	public static class MagicSchools
	{
		private sealed class BuiltinSpellSchool : SpellSchool
		{
			private readonly string mId;
			public BuiltinSpellSchool(string id, SpellSchoolDefinition def) : base(def) { this.mId = id; }
			public override void RenderButton(SpellSchoolButtonContext context) { DrawSchoolButton(context, this.mId); }
			public override void RenderDefaultSpellImage(SpellImageContext context) { DrawDefaultImage(context, this.mId, context.IsDetail); }
			public override void RenderDefaultSpellDetailImage(SpellImageContext context) { DrawDefaultImage(context, this.mId, true); }
		}
		private static SexyColor C(int r, int g, int b, int a = 255) { return new SexyColor(r, g, b, a); }
		private static readonly Dictionary<string, SexyColor[]> sPalettes = new Dictionary<string, SexyColor[]>(StringComparer.OrdinalIgnoreCase)
		{
			{ "arcane", new[] { C(174, 142, 255), C(66, 46, 128), C(37, 31, 74) } },
			{ "fire", new[] { C(255, 156, 80), C(138, 48, 34), C(70, 29, 28) } },
			{ "ice", new[] { C(142, 226, 255), C(32, 94, 140), C(25, 52, 84) } },
			{ "nature", new[] { C(154, 235, 126), C(44, 104, 58), C(29, 60, 42) } },
			{ "light", new[] { C(255, 228, 132), C(132, 96, 40), C(72, 56, 27) } },
			{ "spirit", new[] { C(230, 168, 255), C(98, 56, 136), C(50, 33, 80) } },
			{ "curse", new[] { C(244, 112, 162), C(100, 34, 74), C(49, 25, 44) } },
			{ "storm", new[] { C(255, 236, 112), C(102, 90, 30), C(50, 48, 28) } }
		};

		public static void RegisterAll()
		{
			foreach (KeyValuePair<string, SexyColor[]> kv in sPalettes)
			{
				string id = kv.Key; SexyColor accent = kv.Value[0], dark = kv.Value[1], panel = kv.Value[2];
				MagicLoc.Get("school." + id + ".name", id);
				new BuiltinSpellSchool(id, new SpellSchoolDefinition
				{
					Id = id, Name = MagicLoc.Get("school." + id + ".name", id), Description = MagicLoc.Get("school." + id + ".desc", string.Empty),
					Glyph = MagicLoc.Get("school." + id + ".glyph", "✦"), Accent = accent, AccentDark = dark, Panel = panel
				}).Register();
			}
		}

		private static void DrawEmblem(string id, SexyColor accent, SexyColor dark, int cx, int cy, int s)
		{
			ModUIPaint.Circle(cx, cy, s, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 46));
			ModUIPaint.Circle(cx, cy, Math.Max(3, s * 2 / 3), new SexyColor(dark.mRed, dark.mGreen, dark.mBlue, 210));
			switch (id)
			{
				case "fire":
					ModDrawApi.DrawLine(cx - s + 2, cy + s / 2, cx, cy - s, 2, accent); ModDrawApi.DrawLine(cx, cy - s, cx + s - 2, cy + s / 2, 2, accent);
					ModDrawApi.DrawLine(cx - s / 2, cy + s / 2, cx, cy - s / 2, 2, C(255, 230, 150)); break;
				case "ice":
					ModDrawApi.DrawLine(cx, cy - s, cx, cy + s, 2, accent); ModDrawApi.DrawLine(cx - s, cy, cx + s, cy, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy - s * 2 / 3, cx + s * 2 / 3, cy + s * 2 / 3, 2, accent); ModDrawApi.DrawLine(cx + s * 2 / 3, cy - s * 2 / 3, cx - s * 2 / 3, cy + s * 2 / 3, 2, accent); break;
				case "nature":
					ModDrawApi.DrawLine(cx, cy + s, cx, cy - s, 2, accent);
					ModUIPaint.Circle(cx - s / 2, cy - s / 4, s / 2, accent); ModUIPaint.Circle(cx + s / 2, cy - s / 5, s / 2, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 190)); break;
				case "light":
					for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; ModDrawApi.DrawLine(cx + (int)(Math.Cos(a) * s * 0.45), cy + (int)(Math.Sin(a) * s * 0.45), cx + (int)(Math.Cos(a) * s), cy + (int)(Math.Sin(a) * s), 2, accent); } break;
				case "spirit":
					ModDrawApi.DrawLine(cx - s, cy + s / 2, cx - s / 3, cy - s / 3, 2, accent); ModDrawApi.DrawLine(cx - s / 3, cy - s / 3, cx + s / 3, cy + s / 3, 2, accent); ModDrawApi.DrawLine(cx + s / 3, cy + s / 3, cx + s, cy - s / 2, 2, accent); break;
				case "curse":
					ModDrawApi.DrawLine(cx - s, cy, cx, cy - s / 2, 2, accent); ModDrawApi.DrawLine(cx, cy - s / 2, cx + s, cy, 2, accent); ModDrawApi.DrawLine(cx + s, cy, cx, cy + s / 2, 2, accent); ModDrawApi.DrawLine(cx, cy + s / 2, cx - s, cy, 2, accent);
					ModUIPaint.Circle(cx, cy, Math.Max(2, s / 6), C(255, 225, 235)); break;
				case "storm":
					ModDrawApi.DrawLine(cx + s / 3, cy - s, cx - s / 3, cy, 3, accent); ModDrawApi.DrawLine(cx - s / 3, cy, cx + s / 3, cy, 3, accent); ModDrawApi.DrawLine(cx + s / 3, cy, cx - s / 3, cy + s, 3, accent); break;
				default:
					ModDrawApi.DrawLine(cx - s, cy, cx + s, cy, 2, accent); ModDrawApi.DrawLine(cx, cy - s, cx, cy + s, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy - s * 2 / 3, cx + s * 2 / 3, cy + s * 2 / 3, 1, accent); ModDrawApi.DrawLine(cx + s * 2 / 3, cy - s * 2 / 3, cx - s * 2 / 3, cy + s * 2 / 3, 1, accent); break;
			}
		}

		private static void DrawSchoolButton(SpellSchoolButtonContext ctx, string id)
		{
			SpellSchool s = ctx.School; ModUIRect r = ctx.Rect;
			SexyColor accent = s.Accent, dark = s.AccentDark;
			SexyColor bg = ctx.Selected ? new SexyColor(Math.Min(255, dark.mRed + 26), Math.Min(255, dark.mGreen + 26), Math.Min(255, dark.mBlue + 30), 250) : new SexyColor(ctx.Hovered ? Math.Min(255, s.Panel.mRed + 24) : s.Panel.mRed, ctx.Hovered ? Math.Min(255, s.Panel.mGreen + 24) : s.Panel.mGreen, ctx.Hovered ? Math.Min(255, s.Panel.mBlue + 30) : s.Panel.mBlue, 244);
			ModUIPaint.RoundedRect(r, 7, bg);
			ModUIPaint.RoundedOutline(r, 7, ctx.Selected ? accent : (ctx.Hovered ? new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 210) : new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 95)), ctx.Selected ? 2 : 1);
			int cx = r.X + r.Width / 2, cy = r.Y + 18;
			DrawEmblem(id, accent, dark, cx, cy, 13);
			if (!string.IsNullOrEmpty(s.Glyph))
				ModDrawApi.DrawText(s.Glyph, cx, cy - 7, (ctx.Selected || ctx.Hovered) ? C(255, 250, 235) : new SexyColor(accent.mRed, accent.mGreen, accent.mBlue), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 0.9f);
			ModDrawApi.DrawText(s.Name, cx, r.Y + r.Height - 27, ctx.Selected ? C(255, 242, 190) : new SexyColor(Math.Min(255, accent.mRed + 40), Math.Min(255, accent.mGreen + 40), Math.Min(255, accent.mBlue + 40)), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER);
			if (ctx.Selected) ModUIPaint.RoundedRect(new ModUIRect(r.X + 12, r.Bottom - 4, r.Width - 24, 3), 1, accent);
		}

		private static void DrawDefaultImage(SpellImageContext ctx, string id, bool detail = false)
		{
			SpellSchool s = ctx.School ?? SpellSchoolRegistry.Get(id);
			SexyColor accent = s != null ? s.Accent : C(174, 142, 255), dark = s != null ? s.AccentDark : C(66, 46, 128);
			ModUIRect r = ctx.Rect;
			ModUIPaint.GradientRect(r, new SexyColor(Math.Min(255, dark.mRed + 38), Math.Min(255, dark.mGreen + 38), Math.Min(255, dark.mBlue + 46)), new SexyColor(dark.mRed / 2 + 10, dark.mGreen / 2 + 10, dark.mBlue / 2 + 18), false);
			int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
			int baseRadius = Math.Max(12, Math.Min(r.Width, r.Height) / 3);
			for (int ring = 0; ring < 3; ring++) DrawRing(cx, cy, baseRadius + ring * (detail ? 12 : 6), new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, (byte)(120 - ring * 30)), ring == 0 ? 2 : 1);
			DrawEmblem(id, accent, dark, cx, cy, baseRadius);
			string glyph = s != null && !string.IsNullOrEmpty(s.Glyph) ? s.Glyph : "✦";
			ModDrawApi.DrawText(glyph, cx, cy - (detail ? 15 : 10), C(255, 252, 240), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, detail ? 1.8f : 1.2f);
			if (detail && ctx.Spell != null) DrawRing(cx, cy, baseRadius + 34, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 70), 1);
		}

		private static void DrawRing(int cx, int cy, int radius, SexyColor color, int thickness)
		{
			if (radius <= 0) return;
			int px = cx + radius, py = cy; int segs = 36;
			for (int i = 1; i <= segs; i++)
			{
				double a = i * Math.PI * 2 / segs; int x = cx + (int)Math.Round(Math.Cos(a) * radius), y = cy + (int)Math.Round(Math.Sin(a) * radius);
				ModDrawApi.DrawLine(px, py, x, y, thickness, color); px = x; py = y;
			}
		}
	}

	/// <summary>每张法术自行设定的图像（纯绘制）。部分法术不设 Image，用于验证学派默认图像兜底。</summary>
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

	/// <summary>统一按「法术自己的 Image → 学派默认图像」解析并绘制按钮图/详情图；支持纯绘制、已注册美术 Id 与原版图集 Id。</summary>
	public static class MagicSpellArtResolver
	{
		/// <summary>法术未设置图片，或代码法术 Render 主动要求使用默认图时：调用所属学派的默认绘制，最后回退到内置底板。</summary>
		public static void DrawSchoolDefault(SpellDefinition def, ModUIRect rect, ModDrawContext draw, bool detail)
		{
			if (def == null) return;
			SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
			SpellImageContext ctx = new SpellImageContext { Rect = rect, Draw = draw, Spell = def, School = school, IsDetail = detail };
			if (school != null)
			{
				try { if (detail) school.RenderDefaultSpellDetailImage(ctx); else school.RenderDefaultSpellImage(ctx); return; }
				catch (Exception ex) { SpellLogger.Warn("school default image exception: " + ex.Message); }
			}
			ModUIPaint.RoundedRect(rect, 6, new SexyColor(40, 44, 68));
			ModDrawApi.DrawText(string.IsNullOrEmpty(def.IconGlyph) ? "✦" : def.IconGlyph, rect.X + rect.Width / 2, rect.Y + rect.Height / 2 - 10, new SexyColor(255, 240, 210), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 1.5f);
		}
		public static void Draw(SpellDefinition def, ModUIRect rect, ModDrawContext draw, bool detail)
		{
			if (def == null) return;
			SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
			SpellImageDefinition img = detail ? (def.DetailImage ?? def.Image) : def.Image;
			SpellImageContext ctx = new SpellImageContext { Rect = rect, Draw = draw, Spell = def, School = school, IsDetail = detail };
			if (img != null)
			{
				if (img.Render != null) { try { img.Render(ctx); return; } catch (Exception ex) { SpellLogger.Warn("spell image render exception for " + def.Id + ": " + ex.Message); } }
				if (!string.IsNullOrEmpty(img.ArtId))
				{
					if (ModDrawApi.DrawImageStretched(img.ArtId, rect.X, rect.Y, rect.Width, rect.Height, img.FrameIndex)) return;
					if (ModDrawApi.DrawImageStretched("magic_edition:" + img.ArtId, rect.X, rect.Y, rect.Width, rect.Height, img.FrameIndex)) return;
				}
				if (!string.IsNullOrEmpty(img.AtlasImageId))
				{
					if (ModDrawApi.DrawAtlasImageStretched(img.AtlasImageId, rect.X, rect.Y, rect.Width, rect.Height)) return;
				}
			}
			DrawSchoolDefault(def, rect, draw, detail);
		}
	}
}
