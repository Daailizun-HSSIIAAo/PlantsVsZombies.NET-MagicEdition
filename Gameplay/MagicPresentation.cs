using System;
using System.Collections.Generic;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>
	/// 改版核心（具体内容）：注册本改版内置的 16 个派系（含天气派系）及其卡槽按钮/默认法术图绘制。
	/// 库（MagicLib.dll）不包含任何派系或法术具体内容；新增派系只需在此处追加定义。
	/// </summary>
	public static class MagicSchools
	{
		private sealed class FactionSchool : SpellSchool
		{
			private readonly string mId;
			public FactionSchool(string id, SpellSchoolDefinition def) : base(def) { this.mId = id; }
			public override void RenderButton(SpellSchoolButtonContext context) { DrawButton(context, this.mId); }
			public override void RenderDefaultSpellImage(SpellImageContext context) { DrawDefaultImage(context, this.mId, context.IsDetail); }
			public override void RenderDefaultSpellDetailImage(SpellImageContext context) { DrawDefaultImage(context, this.mId, true); }
		}

		private sealed class FactionDef
		{
			public string Id;
			public string Name;
			public string Glyph;
			public string Group;
			public string Description;
			public int AccentR, AccentG, AccentB;
			public int DarkR, DarkG, DarkB;
		}

		private static SexyColor C(int r, int g, int b, int a = 255) { return new SexyColor(r, g, b, a); }

		// 四元素 / 时空 / 其余独立派系，顺序即浏览页默认展示顺序。
		private static readonly FactionDef[] sFactions =
		{
			new FactionDef { Id = "earth",       Name = "土",       Glyph = "土", Group = "四元素", Description = "岩土、壁垒与厚重根基的派系。", AccentR = 198, AccentG = 162, AccentB = 106, DarkR = 92,  DarkG = 66,  DarkB = 40 },
			new FactionDef { Id = "water",       Name = "水",       Glyph = "水", Group = "四元素", Description = "潮汐、疗愈与流动性质的派系。", AccentR = 106, AccentG = 190, AccentB = 238, DarkR = 32,  DarkG = 78,  DarkB = 116 },
			new FactionDef { Id = "fire",        Name = "火",       Glyph = "火", Group = "四元素", Description = "灼烧、爆裂与烈焰的派系。",     AccentR = 255, AccentG = 146, AccentB = 76,  DarkR = 122, DarkG = 44,  DarkB = 30 },
			new FactionDef { Id = "wind",        Name = "风",       Glyph = "风", Group = "四元素", Description = "疾风、吹飞与迅捷的派系。",     AccentR = 168, AccentG = 232, AccentB = 208, DarkR = 46,  DarkG = 96,  DarkB = 84 },
			new FactionDef { Id = "time",        Name = "时间",     Glyph = "时", Group = "时空",   Description = "延缓、回溯与加速的派系。",     AccentR = 196, AccentG = 172, AccentB = 255, DarkR = 68,  DarkG = 52,  DarkB = 118 },
			new FactionDef { Id = "space",       Name = "空间",     Glyph = "空", Group = "时空",   Description = "位移、折跃与场域的派系。",     AccentR = 132, AccentG = 206, AccentB = 255, DarkR = 36,  DarkG = 64,  DarkB = 112 },
			new FactionDef { Id = "flesh",       Name = "血肉派系", Glyph = "血", Description = "血祭、肉体强化与献祭的派系。",                 AccentR = 238, AccentG = 96,  AccentB = 108, DarkR = 112, DarkG = 34,  DarkB = 42 },
			new FactionDef { Id = "plague",      Name = "疫病派系", Glyph = "疫", Description = "毒雾、腐化与传染的派系。",                     AccentR = 152, AccentG = 224, AccentB = 110, DarkR = 46,  DarkG = 92,  DarkB = 44 },
			new FactionDef { Id = "undead",      Name = "亡灵派系", Glyph = "亡", Description = "召唤、尸骸与灵体的派系。",                     AccentR = 176, AccentG = 186, AccentB = 204, DarkR = 48,  DarkG = 54,  DarkB = 70 },
			new FactionDef { Id = "holy_light",  Name = "圣光派系", Glyph = "圣", Description = "净化、守护与太阳恩泽的派系。",                 AccentR = 255, AccentG = 228, AccentB = 138, DarkR = 122, DarkG = 92,  DarkB = 38 },
			new FactionDef { Id = "arcane",      Name = "奥术派系", Glyph = "奥", Description = "星辉、法力与纯粹术式的派系。",                 AccentR = 174, AccentG = 142, AccentB = 255, DarkR = 66,  DarkG = 46,  DarkB = 128 },
			new FactionDef { Id = "curse",       Name = "诅咒派系", Glyph = "咒", Description = "咒印、削弱与反制的派系。",                     AccentR = 230, AccentG = 128, AccentB = 196, DarkR = 94,  DarkG = 36,  DarkB = 74 },
			new FactionDef { Id = "mind",        Name = "心灵派系", Glyph = "心", Description = "催眠、感知与精神干涉的派系。",                 AccentR = 214, AccentG = 156, AccentB = 242, DarkR = 82,  DarkG = 44,  DarkB = 108 },
			new FactionDef { Id = "thunder",     Name = "雷霆派系", Glyph = "雷", Description = "连锁闪电与雷霆冲击的派系。",                   AccentR = 255, AccentG = 236, AccentB = 112, DarkR = 98,  DarkG = 86,  DarkB = 28 },
			new FactionDef { Id = "physical",    Name = "物理派系", Glyph = "物", Description = "投射、钝击与纯粹物理威力的派系。",             AccentR = 206, AccentG = 196, AccentB = 176, DarkR = 78,  DarkG = 74,  DarkB = 68 },
			new FactionDef { Id = "weather",     Name = "天气派系", Glyph = "天", Group = "天象", Description = "酸雨、血雾、阴云与天候异象的派系。", AccentR = 150, AccentG = 220, AccentB = 206, DarkR = 38,  DarkG = 76,  DarkB = 84 }
		};

		public static void RegisterAll()
		{
			foreach (FactionDef f in sFactions)
			{
				string name = MagicLoc.Get("faction." + f.Id + ".name", f.Name);
				string desc = MagicLoc.Get("faction." + f.Id + ".desc", f.Description);
				string glyph = MagicLoc.Get("faction." + f.Id + ".glyph", f.Glyph);
				new FactionSchool(f.Id, new SpellSchoolDefinition
				{
					Id = f.Id,
					Name = name,
					Description = desc,
					Group = f.Group ?? string.Empty,
					Glyph = glyph,
					Accent = C(f.AccentR, f.AccentG, f.AccentB),
					AccentDark = C(f.DarkR, f.DarkG, f.DarkB),
					Panel = C(f.DarkR / 2 + 12, f.DarkG / 2 + 12, f.DarkB / 2 + 18)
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
				case "thunder":
					ModDrawApi.DrawLine(cx - s + 2, cy + s / 2, cx, cy - s, 2, accent);
					ModDrawApi.DrawLine(cx, cy - s, cx + s - 2, cy + s / 2, 2, accent);
					ModDrawApi.DrawLine(cx - s / 2, cy + s / 2, cx, cy - s / 2, 2, C(255, 230, 150));
					break;
				case "water":
				case "ice":
					ModDrawApi.DrawLine(cx, cy - s, cx, cy + s, 2, accent);
					ModDrawApi.DrawLine(cx - s, cy, cx + s, cy, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy - s * 2 / 3, cx + s * 2 / 3, cy + s * 2 / 3, 2, accent);
					ModDrawApi.DrawLine(cx + s * 2 / 3, cy - s * 2 / 3, cx - s * 2 / 3, cy + s * 2 / 3, 2, accent);
					break;
				case "earth":
				case "physical":
					ModDrawApi.DrawLine(cx - s, cy + s / 2, cx, cy - s / 2, 2, accent);
					ModDrawApi.DrawLine(cx, cy - s / 2, cx + s, cy + s / 2, 2, accent);
					ModDrawApi.DrawLine(cx - s, cy + s / 2, cx + s, cy + s / 2, 2, accent);
					break;
				case "wind":
				case "space":
					ModDrawApi.DrawLine(cx - s, cy - s / 3, cx + s, cy - s / 3, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy + s / 3, cx + s * 2 / 3, cy + s / 3, 2, accent);
					ModDrawApi.DrawLine(cx - s / 3, cy + s, cx + s / 3, cy + s, 2, accent);
					break;
				case "time":
					ModDrawApi.DrawLine(cx, cy, cx, cy - s, 2, accent);
					ModDrawApi.DrawLine(cx, cy, cx + s * 3 / 4, cy + s / 3, 2, accent);
					break;
				case "weather":
					// 云团 + 酸雨雨丝
					ModDrawApi.DrawLine(cx - s, cy - s / 4, cx + s, cy - s / 4, 2, accent);
					ModDrawApi.DrawLine(cx - s * 3 / 4, cy - s * 2 / 3, cx + s * 2 / 3, cy - s * 2 / 3, 2, accent);
					ModDrawApi.DrawLine(cx - s, cy - s / 4, cx - s * 3 / 4, cy - s * 2 / 3, 2, accent);
					ModDrawApi.DrawLine(cx + s * 2 / 3, cy - s * 2 / 3, cx + s, cy - s / 4, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy + s / 6, cx - s * 3 / 4, cy + s * 2 / 3, 2, accent);
					ModDrawApi.DrawLine(cx, cy + s / 6, cx - s / 12, cy + s * 2 / 3, 2, accent);
					ModDrawApi.DrawLine(cx + s * 2 / 3, cy + s / 6, cx + s * 7 / 12, cy + s * 2 / 3, 2, accent);
					break;
				case "holy_light":
					for (int i = 0; i < 8; i++)
					{
						double a = i * Math.PI / 4;
						ModDrawApi.DrawLine(cx + (int)(Math.Cos(a) * s * 0.45), cy + (int)(Math.Sin(a) * s * 0.45), cx + (int)(Math.Cos(a) * s), cy + (int)(Math.Sin(a) * s), 2, accent);
					}
					break;
				case "curse":
				case "mind":
					ModDrawApi.DrawLine(cx - s, cy, cx, cy - s / 2, 2, accent);
					ModDrawApi.DrawLine(cx, cy - s / 2, cx + s, cy, 2, accent);
					ModDrawApi.DrawLine(cx + s, cy, cx, cy + s / 2, 2, accent);
					ModDrawApi.DrawLine(cx, cy + s / 2, cx - s, cy, 2, accent);
					ModUIPaint.Circle(cx, cy, Math.Max(2, s / 6), C(255, 225, 235));
					break;
				default:
					ModDrawApi.DrawLine(cx - s, cy, cx + s, cy, 2, accent);
					ModDrawApi.DrawLine(cx, cy - s, cx, cy + s, 2, accent);
					ModDrawApi.DrawLine(cx - s * 2 / 3, cy - s * 2 / 3, cx + s * 2 / 3, cy + s * 2 / 3, 1, accent);
					ModDrawApi.DrawLine(cx + s * 2 / 3, cy - s * 2 / 3, cx - s * 2 / 3, cy + s * 2 / 3, 1, accent);
					break;
			}
		}

		private static void DrawButton(SpellSchoolButtonContext ctx, string id)
		{
			SpellSchool s = ctx.School;
			ModUIRect r = ctx.Rect;
			SexyColor accent = s.Accent, dark = s.AccentDark;
			SexyColor bg = ctx.Selected
				? new SexyColor(Math.Min(255, dark.mRed + 26), Math.Min(255, dark.mGreen + 26), Math.Min(255, dark.mBlue + 30), 250)
				: new SexyColor(ctx.Hovered ? Math.Min(255, s.Panel.mRed + 24) : s.Panel.mRed,
					ctx.Hovered ? Math.Min(255, s.Panel.mGreen + 24) : s.Panel.mGreen,
					ctx.Hovered ? Math.Min(255, s.Panel.mBlue + 30) : s.Panel.mBlue, 244);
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
				double a = i * Math.PI * 2 / segs;
				int x = cx + (int)Math.Round(Math.Cos(a) * radius), y = cy + (int)Math.Round(Math.Sin(a) * radius);
				ModDrawApi.DrawLine(px, py, x, y, thickness, color); px = x; py = y;
			}
		}
	}
}
