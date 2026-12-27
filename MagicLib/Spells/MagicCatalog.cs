using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using Newtonsoft.Json.Linq;
using MagicEdition.Gameplay;

namespace MagicEdition.Spells
{
	/// <summary>法术定义注册表（按 Id 查询，允许本地短 Id；Owner 归属 + 卸载清理）。</summary>
	public static class MagicSpellCatalog
	{
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, SpellDefinition> sDefs = new Dictionary<string, SpellDefinition>(StringComparer.OrdinalIgnoreCase);

		public static SpellDefinition Register(SpellDefinition theDefinition)
		{
			if (theDefinition == null || string.IsNullOrWhiteSpace(theDefinition.Id)) throw new ArgumentException("SpellDefinition and Id are required.");
			string owner = string.IsNullOrEmpty(theDefinition.OwnerId) ? ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id : theDefinition.OwnerId;
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			string id = theDefinition.Id.Trim();
			if (id.IndexOf(':') < 0) id = owner + ":" + id;
			theDefinition.Id = id; theDefinition.OwnerId = owner;
			// 僵尸绑定一律被动；非玩家可用法术不允许配置解锁条件（只能游戏中遇到并使用后自动解锁）。
			if (theDefinition.IsZombieBound) theDefinition.Activation = SpellActivationMode.Passive;
			if (!theDefinition.IsUsableBy(SpellUsageFlags.Player)) { theDefinition.UnlockCondition = null; theDefinition.StartsUnlocked = false; theDefinition.UnlockHint = "在游戏内遇到并使用该法术后自动解锁"; }
			SpellDefinition existing;
			lock (sGate)
			{
				if (sDefs.TryGetValue(id, out existing) && existing != null && !string.Equals(existing.OwnerId, owner, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Spell Id collision: " + id);
				if (existing != null && !ReferenceEquals(existing, theDefinition)) existing.IsActive = false;
				theDefinition.IsActive = true;
				sDefs[id] = theDefinition;
			}
			if (existing != null && !ReferenceEquals(existing, theDefinition)) SpellSystem.RetireDefinitions(new[] { existing });
			SpellFusion.RefreshInferredPowers();
			MagicProfileStore.OnSpellRegistered(theDefinition);
			return theDefinition;
		}

		public static SpellDefinition Get(string theId)
		{
			if (string.IsNullOrWhiteSpace(theId)) return null;
			string key = theId.Trim();
			lock (sGate)
			{
				SpellDefinition d;
				if (sDefs.TryGetValue(key, out d) && d != null && d.IsActive) return d;
				foreach (KeyValuePair<string, SpellDefinition> kv in sDefs)
					if (kv.Value != null && kv.Value.IsActive && (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) || kv.Key.EndsWith(":" + key, StringComparison.OrdinalIgnoreCase))) return kv.Value;
				return null;
			}
		}
		public static SpellDefinition[] All()
		{
			lock (sGate) return sDefs.Count == 0 ? Array.Empty<SpellDefinition>() :
				sDefs.Values.Where(d => d != null && d.IsActive).OrderBy(d => d.Id).ToArray();
		}

		// 定义字段可由 MOD 原地修改。每步检查当前值，有匹配时才建立原顺序的完整快照。
		internal static SpellDefinition[] ForDeclarativeAutoCast()
		{
			lock (sGate)
			{
				foreach (var d in sDefs.Values)
					if (d != null && d.IsActive && d.HasDeclarativeAutoCast && d.EffectiveActivation == SpellActivationMode.Passive)
						return All();
				return Array.Empty<SpellDefinition>();
			}
		}
		public static int RemoveByOwner(string ownerId)
		{
			if (string.IsNullOrEmpty(ownerId)) return 0;
			SpellDefinition[] removed;
			lock (sGate)
			{
				removed = sDefs.Values.Where(d => string.Equals(d.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).ToArray();
				foreach (var def in removed) { def.IsActive = false; sDefs.Remove(def.Id); }
			}
			SpellSystem.RetireDefinitions(removed, ownerId);
			if (removed.Length != 0) SpellFusion.RefreshInferredPowers();
			return removed.Length;
		}
		public static bool Unregister(string theId)
		{
			if (string.IsNullOrWhiteSpace(theId)) return false;
			SpellDefinition def;
			lock (sGate)
			{
				if (!sDefs.Remove(theId.Trim(), out def)) return false;
				def.IsActive = false;
			}
			SpellSystem.RetireDefinitions(new[] { def });
			SpellFusion.RefreshInferredPowers();
			return true;
		}
		public static int Clear()
		{
			SpellDefinition[] removed;
			lock (sGate)
			{
				removed = sDefs.Values.ToArray();
				foreach (var d in removed) d.IsActive = false;
				sDefs.Clear();
			}
			SpellSystem.RetireDefinitions(removed);
			if (removed.Length != 0) SpellFusion.RefreshInferredPowers();
			return removed.Length;
		}
	}

	public static class MagicLoc
	{
		private static readonly Dictionary<string, string> sMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		/// <summary>各内容归属自己的本地化表：同名键互不覆盖；查找先归属表，再回退内置全局表。</summary>
		private static readonly Dictionary<string, Dictionary<string, string>> sOwnerMaps = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
		public static void Load(string filePath)
		{
			if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
			try { LoadJson(File.ReadAllText(filePath)); }
			catch (Exception ex) { SpellLogger.Warn("loc.json load failed: " + ex.Message); }
		}
		/// <summary>从字符串加载全局本地化表（供嵌入式自检夹具使用）。</summary>
		public static void LoadJson(string json)
		{
			if (string.IsNullOrEmpty(json)) return;
			JObject o = JObject.Parse(json);
			lock (sMap) { sMap.Clear(); foreach (JProperty p in o.Properties()) sMap[p.Name] = p.Value != null ? p.Value.ToString() : string.Empty; }
		}
		/// <summary>加载第三方 MOD 专属本地化（独立命名空间）；ownerId 为空等同于全局内置表。</summary>
		public static int LoadForOwner(string filePath, string ownerId)
		{
			if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return 0;
			try
			{
				JObject o = JObject.Parse(File.ReadAllText(filePath));
				return LoadTableForOwner(o, ownerId);
			}
			catch (Exception ex) { SpellLogger.Warn("owner loc.json load failed: " + ex.Message); return 0; }
		}
		/// <summary>合并 JSON 根 "locale" / 外部表到归属命名空间（支持直接键值或 {"zh_cn":{...}} 语言分组）。</summary>
		public static int LoadTableForOwner(JObject table, string ownerId)
		{
			if (table == null) return 0;
			string owner = string.IsNullOrWhiteSpace(ownerId) ? MagicContent.Owner : ownerId.Trim();
			int count = 0;
			foreach (JProperty p in table.Properties())
			{
				JObject nested = p.Value as JObject; // 语言分组：zh_cn/zh/zh-cn
				if (nested != null)
				{
					bool looksLikeLang = p.Name.Equals("zh", StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith("zh_", StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith("zh-", StringComparison.OrdinalIgnoreCase) || p.Name.Equals("en", StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith("en_", StringComparison.OrdinalIgnoreCase);
					if (looksLikeLang) count += LoadTableForOwner(nested, owner);
					else count += MergeEntries(owner, nested);
					continue;
				}
				count += MergeEntries(owner, new JObject(new JProperty(p.Name, p.Value)));
			}
			return count;
		}
		private static int MergeEntries(string owner, JObject entries)
		{
			if (entries == null) return 0;
			int n = 0;
			lock (sOwnerMaps)
			{
				Dictionary<string, string> map;
				if (!sOwnerMaps.TryGetValue(owner, out map)) { map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); sOwnerMaps[owner] = map; }
				foreach (JProperty p in entries.Properties()) { map[p.Name] = p.Value != null ? p.Value.ToString() : string.Empty; n++; }
			}
			return n;
		}
		/// <summary>移除某归属的本地化表（MOD 卸载/热重载）。内置 magic_edition 全局表保留。</summary>
		public static int RemoveOwner(string ownerId) { if (string.IsNullOrWhiteSpace(ownerId) || string.Equals(ownerId, MagicContent.Owner, StringComparison.OrdinalIgnoreCase)) return 0; lock (sOwnerMaps) { Dictionary<string, string> m; return sOwnerMaps.TryGetValue(ownerId, out m) && sOwnerMaps.Remove(ownerId) ? m.Count : 0; } }
		public static int OwnerCount(string ownerId) { lock (sOwnerMaps) { Dictionary<string, string> m; return !string.IsNullOrWhiteSpace(ownerId) && sOwnerMaps.TryGetValue(ownerId, out m) ? m.Count : 0; } }
		public static string Get(string keyOrText, string fallback = null) { return Get(keyOrText, fallback, null); }
		public static string Get(string keyOrText, string fallback, string ownerId)
		{
			if (string.IsNullOrEmpty(keyOrText)) return fallback ?? string.Empty;
			if (!string.IsNullOrWhiteSpace(ownerId))
			{
				lock (sOwnerMaps) { Dictionary<string, string> m; string ov; if (sOwnerMaps.TryGetValue(ownerId, out m) && m.TryGetValue(keyOrText, out ov)) return ov; }
				// 也支持带归属前缀的全键：owner:key。
				string prefixed = ownerId + ":" + keyOrText;
				lock (sOwnerMaps) { Dictionary<string, string> m; string ov; if (sOwnerMaps.TryGetValue(ownerId, out m) && m.TryGetValue(prefixed, out ov)) return ov; }
			}
			lock (sMap) { string v; if (sMap.TryGetValue(keyOrText, out v)) return v; }
			return fallback ?? keyOrText;
		}
		public static int Count { get { lock (sMap) return sMap.Count; } }
	}
}
