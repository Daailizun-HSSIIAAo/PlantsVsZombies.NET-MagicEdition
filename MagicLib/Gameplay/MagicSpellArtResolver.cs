using System;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;

namespace MagicEdition.Gameplay
{
	/// <summary>统一按「法术自己的 Image → 派系默认图像」解析并绘制按钮图/详情图；支持纯绘制、已注册美术 Id 与原版图集 Id。</summary>
	public static class MagicSpellArtResolver
	{
		/// <summary>法术未设置图片，或代码法术 Render 主动要求使用默认图时：调用所属派系的默认绘制，最后回退到内置底板。</summary>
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