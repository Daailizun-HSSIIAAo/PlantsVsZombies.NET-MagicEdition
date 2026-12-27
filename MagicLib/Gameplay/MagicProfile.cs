using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MagicEdition.Spells;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Gameplay
{
	/// <summary>魔法版进度：击杀/通关/施法统计驱动各法术自定义解锁；选择模式保存带入关卡的战斗法术配置；持久资源镜像。</summary>
	public sealed class MagicProfile
	{
		public int Version = 2;
		/// <summary>选择模式带入关卡的战斗法术 Id（最多 MaxBattleSpells 个）。</summary>
		public List<string> BattleLoadout = new List<string>();
		// 尚未注册的法术不占用界面槽位，存盘时再按原顺序合并。
		internal readonly List<KeyValuePair<int, string>> PendingLoadout = new List<KeyValuePair<int, string>>();
		public Dictionary<string, int> PersistentResources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		public int HighestClearedLevel;
		public int ZombiesKilled;
		public int Wins;
		public int TotalCasts;
		/// <summary>非玩家可用的法术：在游戏内遇到并被使用后自动解锁的 Id 集合（不可通过配置解锁条件）。</summary>
		public List<string> EncounteredSpells = new List<string>();
		/// <summary>通过合成等特殊机制直接授予解锁的法术 Id 集合（无论是否 StartsUnlocked 都视为已解锁；对浏览页可见但仍受 FusionOnly 直选限制）。</summary>
		public List<string> GrantedSpells = new List<string>();

		public MagicUnlockContext UnlockContext
		{
			get
			{
				return new MagicUnlockContext { HighestClearedLevel = this.HighestClearedLevel, ZombiesKilled = this.ZombiesKilled, Wins = this.Wins, TotalCasts = this.TotalCasts, LoadoutCount = this.BattleLoadout != null ? this.BattleLoadout.Count : 0 };
			}
		}
		public bool IsUnlocked(SpellDefinition def)
		{
			if (def == null) return false;
			if (this.GrantedSpells != null && this.GrantedSpells.Contains(def.Id, StringComparer.OrdinalIgnoreCase)) return true;
			if (def.FusionOnly) return false;
			if (!def.IsUsableBy(SpellUsageFlags.Player)) return this.EncounteredSpells != null && this.EncounteredSpells.Contains(def.Id, StringComparer.OrdinalIgnoreCase);
			if (def.UnlockCondition == null) return def.StartsUnlocked || def.HiddenFromBook;
			return def.UnlockCondition.IsMet(this.UnlockContext);
		}
		public string UnlockProgress(SpellDefinition def)
		{
			if (def == null) return string.Empty;
			if (this.GrantedSpells != null && this.GrantedSpells.Contains(def.Id, StringComparer.OrdinalIgnoreCase)) return "已通过合成解锁";
			if (!def.IsUsableBy(SpellUsageFlags.Player)) return this.IsUnlocked(def) ? "已在游戏内遇到并使用，自动解锁" : "尚未在游戏内遇到";
			if (def.UnlockCondition == null) return def.StartsUnlocked ? "已解锁" : "未解锁";
			return def.UnlockCondition.ProgressText(this.UnlockContext);
		}
		public bool IsInLoadout(SpellDefinition def) { return def != null && this.BattleLoadout != null && this.BattleLoadout.Contains(def.Id, StringComparer.OrdinalIgnoreCase); }
		public bool IsEquipped(SpellDefinition def) { return this.IsInLoadout(def); }
	}

	/// <summary>进度存档读写：%MyDocuments%/userdata/magic_edition_profile.json（失败回退执行目录）；原子写、坏档安全降级、容量限制。</summary>
	public static class MagicProfileStore
	{
		private static readonly object sGate = new object();
		private static MagicProfile sCurrent;
		// 读取失败的临时默认档绝不能自动覆盖已有进度。成功重读后才允许再次保存。
		private static bool sReadFailed;
		internal static bool IsReadOnly { get { lock (sGate) return sReadFailed; } }
		public static string OverridePath = string.Empty;
		public const int MaxBattleSpells = 6;
		public const int MaxProfileBytes = 256 * 1024;
		private static readonly string[] PreferredDefault = { "magic_edition:fireball", "magic_edition:poison_mist", "magic_edition:ice_wall", "magic_edition:frost_nova", "magic_edition:sun_rain", "magic_edition:blood_sacrifice" };

		private static string DefaultPath()
		{
			if (!string.IsNullOrEmpty(OverridePath)) return OverridePath;
			try
			{
				string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
				if (!string.IsNullOrEmpty(docs)) return Path.Combine(docs, "userdata", "magic_edition_profile.json");
			}
			catch { }
			return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "userdata", "magic_edition_profile.json");
		}
		public static string PathInUse { get { return DefaultPath(); } }
		public static MagicProfile Current { get { lock (sGate) { if (sCurrent == null) sCurrent = LoadCore(); return sCurrent; } } }

		public static MagicProfile Reload(string overridePath = null)
		{
			lock (sGate) { if (overridePath != null) OverridePath = overridePath; sCurrent = LoadCore(); return sCurrent; }
		}
		/// <summary>测试用：独立文件路径，不触碰玩家真实进度。</summary>
		public static MagicProfile UsePathForTests(string path)
		{
			lock (sGate)
			{
				OverridePath = path;
				sReadFailed = false;
				try { if (File.Exists(path)) File.Delete(path); } catch { }
				sCurrent = CreateDefault();
				return sCurrent;
			}
		}
		public static void ResetForTests() { lock (sGate) { sCurrent = null; sReadFailed = false; OverridePath = string.Empty; } }

		/// <summary>在专用临时路径隔离执行同步自检；结束后恢复原档案和路径。</summary>
		public static void WithTestProfile(string path, Action test)
		{
			lock (sGate)
			{
				MagicProfile previous = sCurrent;
				bool readFailed = sReadFailed;
				string previousPath = OverridePath;
				try { UsePathForTests(path); test(); }
				finally { sCurrent = previous; OverridePath = previousPath; sReadFailed = readFailed; }
			}
		}

		private static MagicProfile LoadCore()
		{
			string path = DefaultPath();
			sReadFailed = false;
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
				if (stream.Length == 0 || stream.Length > MaxProfileBytes)
					throw new InvalidDataException("Invalid profile length: " + stream.Length);
				using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
				JObject data = JObject.Parse(reader.ReadToEnd());
				MagicProfile p = data.ToObject<MagicProfile>();
				Normalize(p);
				if (data.GetValue(nameof(MagicProfile.BattleLoadout), StringComparison.OrdinalIgnoreCase) == null)
					FillDefaultLoadout(p);
				return p;
			}
			catch (FileNotFoundException) { }
			catch (DirectoryNotFoundException) { }
			catch (Exception ex)
			{
				sReadFailed = true;
				SpellLogger.Warn("档案读取失败，原档已保留。请解除占用或恢复备份后重载。 " + ex.Message);
			}
			return CreateDefault();
		}

		private static MagicProfile CreateDefault()
		{
			MagicProfile p = new MagicProfile();
			FillDefaultLoadout(p);
			return p;
		}

		private static void FillDefaultLoadout(MagicProfile p)
		{
			p.BattleLoadout = new List<string>();
			foreach (string id in PreferredDefault)
			{
				SpellDefinition d = MagicSpellCatalog.Get(id);
				if (d == null || d.HiddenFromBook || d.FusionOnly || !d.IsUsableBy(SpellUsageFlags.Player) || !p.IsUnlocked(d) || p.BattleLoadout.Count >= MaxBattleSpells) continue;
				p.BattleLoadout.Add(d.Id);
			}
			if (p.BattleLoadout.Count < MaxBattleSpells)
				foreach (SpellDefinition d in MagicSpellCatalog.All())
				{
					if (d.HiddenFromBook || d.FusionOnly || !d.IsUsableBy(SpellUsageFlags.Player) || !p.IsUnlocked(d) || p.BattleLoadout.Count >= MaxBattleSpells) continue;
					if (!p.BattleLoadout.Contains(d.Id, StringComparer.OrdinalIgnoreCase)) p.BattleLoadout.Add(d.Id);
				}
		}

		private static List<string> NormalizeIds(List<string> ids)
		{
			var result = new List<string>();
			if (ids == null) return result;
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string raw in ids)
			{
				if (string.IsNullOrWhiteSpace(raw)) continue;
				string id = raw.Trim();
				if (id.IndexOf(':') < 0) id = MagicSpellCatalog.Get(id)?.Id ?? id;
				if (seen.Add(id)) result.Add(id);
			}
			return result;
		}

		private static List<string> StoredLoadout(MagicProfile p)
		{
			List<string> ids = NormalizeIds(p.BattleLoadout);
			foreach (var slot in p.PendingLoadout)
			{
				// 若玩家已在内容包停用时重新选满六个槽，以新的选择为准。
				if (ids.Count >= MaxBattleSpells) break;
				if (!ids.Contains(slot.Value, StringComparer.OrdinalIgnoreCase))
					ids.Insert(Math.Min(slot.Key, ids.Count), slot.Value);
			}
			return ids;
		}

		internal static void OnSpellRegistered(SpellDefinition def)
		{
			lock (sGate)
			{
				if (sCurrent == null || sCurrent.PendingLoadout.Count == 0) return;
				if (sCurrent.PendingLoadout.Any(kv => string.Equals(kv.Value, def.Id, StringComparison.OrdinalIgnoreCase)
					|| (kv.Value.IndexOf(':') < 0 && def.Id.EndsWith(":" + kv.Value, StringComparison.OrdinalIgnoreCase))))
					ResolveLoadout(sCurrent);
			}
		}

		private static void ResolveLoadout(MagicProfile p)
		{
			List<string> stored = StoredLoadout(p);
			var pending = new List<KeyValuePair<int, string>>();
			var clean = new List<string>();
			foreach (string id in stored)
			{
				if (clean.Count + pending.Count >= MaxBattleSpells) break;
				SpellDefinition d = MagicSpellCatalog.Get(id);
				if (d == null)
				{
					pending.Add(new KeyValuePair<int, string>(clean.Count + pending.Count, id));
					continue;
				}
				if (d.HiddenFromBook || d.FusionOnly || !d.IsUsableBy(SpellUsageFlags.Player) || !p.IsUnlocked(d) || clean.Contains(d.Id, StringComparer.OrdinalIgnoreCase)) continue;
				clean.Add(d.Id);
			}
			p.BattleLoadout = clean;
			p.PendingLoadout.Clear();
			p.PendingLoadout.AddRange(pending);
		}

		private static void Normalize(MagicProfile p)
		{
			if (p.PersistentResources == null) p.PersistentResources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			if (p.HighestClearedLevel < 0) p.HighestClearedLevel = 0;
			if (p.ZombiesKilled < 0) p.ZombiesKilled = 0;
			if (p.Wins < 0) p.Wins = 0;
			if (p.TotalCasts < 0) p.TotalCasts = 0;
			p.GrantedSpells = NormalizeIds(p.GrantedSpells);
			p.EncounteredSpells = NormalizeIds(p.EncounteredSpells);
			ResolveLoadout(p);
		}

		public static bool Save()
		{
			lock (sGate)
			{
				if (sCurrent == null) return false;
				if (sReadFailed)
				{
					// 文件占用解除时恢复原档，但本次保存仍失败，避免用会话默认值覆盖它。
					sCurrent = LoadCore();
					return false;
				}
				string tmp = null;
				bool created = false, written = false;
				try
				{
					Normalize(sCurrent);
					string path = DefaultPath();
					string dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
					JObject data = JObject.FromObject(sCurrent);
					data[nameof(MagicProfile.BattleLoadout)] = new JArray(StoredLoadout(sCurrent));
					byte[] bytes = System.Text.Encoding.UTF8.GetBytes(data.ToString(Formatting.Indented));
					if (bytes.Length > MaxProfileBytes) { SpellLogger.Warn("profile too large, save skipped"); return false; }
					tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
					using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
					{
						created = true;
						stream.Write(bytes, 0, bytes.Length);
						stream.Flush(true);
					}
					written = true;
					if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
					created = false;
					return true;
				}
				catch (Exception ex)
				{
					SpellLogger.Warn((written ? "profile replace failed: " : "profile write failed: ") + ex.Message);
					return false;
				}
				finally
				{
					if (created) try { File.Delete(tmp); } catch (Exception ex) { SpellLogger.Warn("profile temporary file cleanup failed: " + ex.Message); }
				}
			}
		}

		public static bool IsUnlocked(SpellDefinition def) { return Current.IsUnlocked(def); }
		public static bool IsInLoadout(SpellDefinition def) { return Current.IsInLoadout(def); }
		public static bool IsEquipped(SpellDefinition def) { return Current.IsInLoadout(def); }
		public static string UnlockProgress(SpellDefinition def) { return Current.UnlockProgress(def); }

		/// <summary>选择模式：把已解锁法术加入/移出本关战斗配置；达到上限或未解锁返回 false 并给出原因。</summary>
		public static bool TryToggleLoadout(SpellDefinition def, out string theReason)
		{
			theReason = string.Empty;
			if (def == null || def.HiddenFromBook) { theReason = "该法术不能选入关卡"; return false; }
			if (def.FusionOnly) { theReason = "该法术只能通过法术合成获得，不能直接选入"; return false; }
			if (!def.IsUsableBy(SpellUsageFlags.Player)) { theReason = "该法术仅供" + SpellUsageText.Describe(def.UsableBy) + "使用，玩家不可选入"; return false; }
			MagicProfile p = Current;
			if (!p.IsUnlocked(def)) { theReason = "尚未解锁：" + p.UnlockProgress(def); return false; }
			if (p.IsInLoadout(def)) { p.BattleLoadout.RemoveAll(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase)); Save(); return true; }
			if (p.BattleLoadout.Count >= MaxBattleSpells) { theReason = "最多只能带入 " + MaxBattleSpells + " 个法术，请先取消一个"; return false; }
			p.BattleLoadout.Add(def.Id); Save(); return true;
		}

		/// <summary>把法术加入特殊授予解锁列表（如合成产物自动入图鉴），幂等并立即保存。</summary>
		public static bool GrantUnlock(SpellDefinition def)
		{
			if (def == null || string.IsNullOrEmpty(def.Id)) return false;
			lock (sGate)
			{
				MagicProfile p = Current;
				if (p.GrantedSpells == null) p.GrantedSpells = new List<string>();
				bool added = !p.GrantedSpells.Contains(def.Id, StringComparer.OrdinalIgnoreCase);
				if (added) { p.GrantedSpells.Add(def.Id); Save(); }
				return added;
			}
		}
		public static bool IsGrantedUnlock(string spellId)
		{
			if (string.IsNullOrEmpty(spellId)) return false;
			lock (sGate) { List<string> g = Current.GrantedSpells; return g != null && g.Contains(spellId, StringComparer.OrdinalIgnoreCase); }
		}

		public static void RecordZombieKilled()
		{
			MagicProfile p = Current;
			p.ZombiesKilled = Math.Min(999999, p.ZombiesKilled + 1);
			if (p.ZombiesKilled % 5 == 0) Save();
		}
		public static void RecordWin(int theLevel) { RecordWinWithUnlocks(theLevel); }
		/// <summary>记录通关并返回本次通关新解锁的可见玩家法术（用于关卡菜单下方“已解锁...”提示）。</summary>
		public static List<SpellDefinition> RecordWinWithUnlocks(int theLevel)
		{
			MagicProfile p = Current;
			List<string> lockedBefore = new List<string>();
			foreach (SpellDefinition d in MagicSpellCatalog.All())
				if (d != null && !d.HiddenFromBook && d.IsUsableBy(SpellUsageFlags.Player) && !p.IsUnlocked(d)) lockedBefore.Add(d.Id);
			p.Wins = Math.Min(999999, p.Wins + 1);
			if (theLevel > p.HighestClearedLevel) p.HighestClearedLevel = Math.Min(9999, theLevel);
			Save();
			List<SpellDefinition> unlocked = new List<SpellDefinition>();
			foreach (string id in lockedBefore)
			{
				SpellDefinition d = MagicSpellCatalog.Get(id);
				if (d != null && p.IsUnlocked(d)) unlocked.Add(d);
			}
			return unlocked;
		}
		public static void OnCastSucceeded(SpellDefinition def)
		{
			if (def == null) return;
			MagicProfile p = Current;
			if (!def.IsUsableBy(SpellUsageFlags.Player))
			{
				if (p.EncounteredSpells == null) p.EncounteredSpells = new List<string>();
				if (!p.EncounteredSpells.Contains(def.Id, StringComparer.OrdinalIgnoreCase)) { p.EncounteredSpells.Add(def.Id); Save(); }
				return;
			}
			if (def.HiddenFromBook) return;
			p.TotalCasts = Math.Min(9999999, p.TotalCasts + 1);
			Save();
		}
		public static void SyncPersistentResources(object theBoard)
		{
			if (theBoard == null) return;
			MagicProfile p = Current;
			foreach (ModResourceDefinition d in ResourceRegistry.Definitions)
				if (d.PersistAcrossLevels) p.PersistentResources[d.Id] = ResourceRegistry.Get(theBoard, d.Id);
		}
		public static void ApplyPersistentResources(object theBoard)
		{
			if (theBoard == null) return;
			MagicProfile p = Current;
			foreach (ModResourceDefinition d in ResourceRegistry.Definitions)
			{
				if (!d.PersistAcrossLevels) continue;
				int v; if (!p.PersistentResources.TryGetValue(d.Id, out v)) v = d.InitialValue;
				ResourceRegistry.RestoreValue(theBoard, d.Id, v);
			}
		}
	}
}
