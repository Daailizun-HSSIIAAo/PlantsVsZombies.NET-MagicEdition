using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>一个对象形态的法术绑定记录：最多 1 个主动技能，被动技能数量不限。</summary>
	public sealed class SpellAttachmentRecord
	{
		public string TargetKey = string.Empty;
		public string ActiveSpellId = string.Empty;
		public List<string> PassiveSpellIds = new List<string>();
		public string OwnerId = string.Empty;
	}

	/// <summary>
	/// 形态级法术绑定表：植物（原版/多形态/自定义形态）、僵尸、子弹、格位物品等按“形态键”绑定。
	/// 植物每形态最多 1 个 Active 法术 + 任意多个 Passive；僵尸/子弹/格位物品等其他对象仅支持 Passive（Active 一律拒绝）。
	/// 植物形态键 = 内容 Id 或原版 seedType + 形态索引，覆盖原版植物、原版多形态、新植物、新植物多形态。
	/// </summary>
	public static class SpellAttachments
	{
		public const int MaxActivePerForm = 1;
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, SpellAttachmentRecord> sRecords = new Dictionary<string, SpellAttachmentRecord>(StringComparer.OrdinalIgnoreCase);

		private static string OwnerOfCaller(Assembly asm) { try { string o = ModContext.ResolveOwner(asm).Id; return string.IsNullOrEmpty(o) || o == "unknown" ? "magic_edition" : o; } catch { return "magic_edition"; } }
		public static string PlantKey(int seedType, int formIndex = 0, string contentId = null) { return "plant:" + (string.IsNullOrEmpty(contentId) ? "seed:" + seedType : contentId.Trim()) + ":form:" + Math.Max(0, formIndex); }
		public static string ZombieKey(int zombieTypeOrArchetype, string contentId = null) { return "zombie:" + (string.IsNullOrEmpty(contentId) ? "type:" + zombieTypeOrArchetype : contentId.Trim()); }
		public static string ProjectileKey(int projectileType, string contentId = null) { return "projectile:" + (string.IsNullOrEmpty(contentId) ? "type:" + projectileType : contentId.Trim()); }
		public static string GridItemKey(string definitionId) { return "griditem:" + (string.IsNullOrEmpty(definitionId) ? "vanilla" : definitionId.Trim()); }
		public static string CoinKey(string definitionId) { return "coin:" + (string.IsNullOrEmpty(definitionId) ? "vanilla" : definitionId.Trim()); }
		/// <summary>把任意实体视图解析为其形态键（原版与自定义、不同形态索引各自独立）。</summary>
		public static string GetKey(SpellTarget t)
		{
			if (!t.IsValid) return string.Empty;
			switch (t.Kind)
			{
				case SpellEntityKind.Plant: return PlantKey(t.Plant.SeedType, t.Plant.FormIndex, t.Plant.ContentId);
				case SpellEntityKind.Zombie: return ZombieKey(t.Zombie.ZombieType, t.Zombie.ArchetypeContentId);
				case SpellEntityKind.Projectile: return ProjectileKey(t.Projectile.Type);
				case SpellEntityKind.GridItem: return GridItemKey(t.GridItem != null ? t.GridItem.DefinitionId : (t.VanillaItem is ModNativeGridItemHandle ? "native:" + ((ModNativeGridItemHandle)t.VanillaItem).ItemType : string.Empty));
				case SpellEntityKind.Coin: return CoinKey(t.Coin != null ? t.Coin.DefinitionId : "vanilla");
				default: return "mower";
			}
		}
		public static bool SupportsActive(string targetKey) { return !string.IsNullOrEmpty(targetKey) && targetKey.StartsWith("plant:", StringComparison.OrdinalIgnoreCase); }
		private static SpellAttachmentRecord GetOrCreate(string key) { SpellAttachmentRecord r; if (!sRecords.TryGetValue(key, out r)) { r = new SpellAttachmentRecord { TargetKey = key }; sRecords[key] = r; } return r; }
		/// <summary>绑定主动技能：仅植物形态；同一形态已有不同主动技能时拒绝（最多 1 个）。</summary>
		public static bool TryBindActive(string targetKey, string spellId, out string reason, string ownerId = null)
		{
			reason = string.Empty;
			if (string.IsNullOrWhiteSpace(targetKey) || string.IsNullOrWhiteSpace(spellId)) { reason = "绑定目标与法术 Id 不能为空"; return false; }
			if (!SupportsActive(targetKey)) { reason = "该对象类型不支持主动技能（僵尸/子弹/物品等仅支持被动技能）"; return false; }
			SpellDefinition def = MagicSpellCatalog.Get(spellId); if (def != null && def.EffectiveActivation != SpellActivationMode.Active) { reason = "被动法术不能绑定为主动技能：" + def.Id; return false; }
			string id = def != null ? def.Id : spellId.Trim();
			lock (sGate)
			{
				SpellAttachmentRecord r = GetOrCreate(targetKey);
				if (!string.IsNullOrEmpty(r.ActiveSpellId) && !string.Equals(r.ActiveSpellId, id, StringComparison.OrdinalIgnoreCase)) { reason = "该形态已绑定主动技能 " + r.ActiveSpellId + "，每个形态最多绑定 1 个主动技能"; return false; }
				r.ActiveSpellId = id; if (!string.IsNullOrEmpty(ownerId)) r.OwnerId = ownerId;
				return true;
			}
		}
		/// <summary>绑定被动技能：植物/僵尸/子弹/物品等均可，数量不限；同一法术重复绑定幂等。</summary>
		public static bool TryBindPassive(string targetKey, string spellId, out string reason, string ownerId = null)
		{
			reason = string.Empty;
			if (string.IsNullOrWhiteSpace(targetKey) || string.IsNullOrWhiteSpace(spellId)) { reason = "绑定目标与法术 Id 不能为空"; return false; }
			SpellDefinition def = MagicSpellCatalog.Get(spellId); string id = def != null ? def.Id : spellId.Trim();
			if (def != null && def.EffectiveActivation != SpellActivationMode.Passive) { reason = "主动法术不能绑定为被动技能：" + def.Id; return false; }
			if (def != null && def.IsZombieBound && targetKey.StartsWith("plant:", StringComparison.OrdinalIgnoreCase)) { reason = "僵尸绑定法术只能绑定到僵尸对象"; return false; }
			lock (sGate)
			{
				SpellAttachmentRecord r = GetOrCreate(targetKey);
				if (!r.PassiveSpellIds.Contains(id, StringComparer.OrdinalIgnoreCase)) r.PassiveSpellIds.Add(id);
				if (!string.IsNullOrEmpty(ownerId)) r.OwnerId = ownerId;
				return true;
			}
		}
		/// <summary>按目标形态和法术自身激活模式绑定：Active 仅植物且受每形态 1 个限制；Passive 不限数量。</summary>
		public static bool TryBind(SpellTarget target, SpellDefinition spell, out string reason)
		{
			reason = string.Empty;
			if (!target.IsValid || spell == null) { reason = "无效的目标或法术"; return false; }
			string key = GetKey(target); if (string.IsNullOrEmpty(key)) { reason = "无法解析绑定形态"; return false; }
			if (spell.EffectiveActivation == SpellActivationMode.Active) return TryBindActive(key, spell.Id, out reason, spell.OwnerId);
			return TryBindPassive(key, spell.Id, out reason, spell.OwnerId);
		}
		public static bool UnbindActive(string targetKey, string spellId = null)
		{
			if (string.IsNullOrWhiteSpace(targetKey)) return false;
			lock (sGate) { SpellAttachmentRecord r; if (!sRecords.TryGetValue(targetKey, out r) || string.IsNullOrEmpty(r.ActiveSpellId)) return false; if (!string.IsNullOrEmpty(spellId) && !string.Equals(r.ActiveSpellId, spellId, StringComparison.OrdinalIgnoreCase)) return false; r.ActiveSpellId = string.Empty; return true; }
		}
		public static bool UnbindPassive(string targetKey, string spellId)
		{
			if (string.IsNullOrWhiteSpace(targetKey) || string.IsNullOrWhiteSpace(spellId)) return false;
			lock (sGate) { SpellAttachmentRecord r; if (!sRecords.TryGetValue(targetKey, out r)) return false; return r.PassiveSpellIds.RemoveAll(id => string.Equals(id, spellId, StringComparison.OrdinalIgnoreCase)) > 0; }
		}
		public static SpellDefinition GetActive(string targetKey)
		{
			string id; lock (sGate) { SpellAttachmentRecord r; if (string.IsNullOrEmpty(targetKey) || !sRecords.TryGetValue(targetKey, out r)) return null; id = r.ActiveSpellId; }
			return string.IsNullOrEmpty(id) ? null : MagicSpellCatalog.Get(id);
		}
		public static string[] GetPassiveIds(string targetKey)
		{
			lock (sGate) { SpellAttachmentRecord r; return !string.IsNullOrEmpty(targetKey) && sRecords.TryGetValue(targetKey, out r) ? r.PassiveSpellIds.ToArray() : new string[0]; }
		}
		public static SpellDefinition[] GetPassives(string targetKey) { return GetPassiveIds(targetKey).Select(id => MagicSpellCatalog.Get(id)).Where(d => d != null).ToArray(); }
		public static SpellAttachmentRecord Get(string targetKey) { lock (sGate) { SpellAttachmentRecord r; return !string.IsNullOrEmpty(targetKey) && sRecords.TryGetValue(targetKey, out r) ? r : null; } }
		public static string[] AllKeys() { lock (sGate) return sRecords.Keys.ToArray(); }
		public static int RemoveByOwner(string ownerId) { if (string.IsNullOrEmpty(ownerId)) return 0; lock (sGate) { List<string> keys = sRecords.Where(kv => string.Equals(kv.Value.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList(); foreach (string k in keys) sRecords.Remove(k); return keys.Count; } }
		public static void Clear() { lock (sGate) sRecords.Clear(); }
	}
}
