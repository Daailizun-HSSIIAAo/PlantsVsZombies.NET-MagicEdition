using System;
using System.Collections.Generic;
using System.Reflection;
using Lawn.Modding;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>JSON 可描述的轻量 VFX 外观：颜色/半径/持续 tick/形状（ring | glow | burst）。</summary>
	public sealed class SpellVfxStyle
	{
		public string Id = string.Empty;
		public SexyColor Color = new SexyColor(190, 160, 255, 210);
		public int Radius = 24;
		public int DurationTicks = 30;
		public string Shape = "ring";
		public string OwnerId = string.Empty;
	}
	public static class SpellVfxStyleRegistry
	{
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, SpellVfxStyle> sStyles = new Dictionary<string, SpellVfxStyle>(StringComparer.OrdinalIgnoreCase);
		public static SpellVfxStyle Register(SpellVfxStyle style, string ownerOverride = null)
		{
			if (style == null || string.IsNullOrWhiteSpace(style.Id)) return null;
			string owner = !string.IsNullOrWhiteSpace(ownerOverride) ? ownerOverride.Trim() : ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id;
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			style.Id = style.Id.Trim(); style.OwnerId = owner;
			style.Radius = Math.Max(1, Math.Min(512, style.Radius)); style.DurationTicks = Math.Max(1, Math.Min(1200, style.DurationTicks));
			if (string.IsNullOrWhiteSpace(style.Shape)) style.Shape = "ring";
			string key = style.Id.IndexOf(':') >= 0 ? style.Id : owner + ":" + style.Id;
			lock (sGate) sStyles[key] = style;
			return style;
		}
		public static SpellVfxStyle Get(string id)
		{
			if (string.IsNullOrWhiteSpace(id)) return null;
			lock (sGate) { SpellVfxStyle s; if (sStyles.TryGetValue(id.Trim(), out s)) return s; return sStyles.TryGetValue("magic_edition:" + id.Trim(), out s) ? s : null; }
		}
		public static int RemoveByOwner(string ownerId) { if (string.IsNullOrEmpty(ownerId)) return 0; lock (sGate) { List<string> keys = new List<string>(); foreach (KeyValuePair<string, SpellVfxStyle> kv in sStyles) if (string.Equals(kv.Value.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)) keys.Add(kv.Key); foreach (string k in keys) sStyles.Remove(k); return keys.Count; } }
		public static void Clear() { lock (sGate) sStyles.Clear(); }
	}
}
