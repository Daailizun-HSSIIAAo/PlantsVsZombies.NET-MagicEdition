using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Lawn.Modding;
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

	/// <summary>进度存档读写：按原版玩家档案 Id 分文件保存在 %MyDocuments%/userdata/magic_edition_profile_&lt;playerId&gt;.json（失败回退执行目录）；原子写、坏档安全降级、容量限制。</summary>
	public static class MagicProfileStore
	{
		private const string LegacyFileName = "magic_edition_profile.json";
		private const string ProfileFilePrefix = "magic_edition_profile_";
		private static readonly object sGate = new object();
		private static MagicProfile sCurrent;
		private static string sLoadedPath = string.Empty;
		private static string sLoadedPlayerKey = string.Empty;
		private static string sDirectoryOverride = string.Empty;
		private static string sPlayerKeyOverride = string.Empty;
		// 读取失败的临时默认档绝不能自动覆盖已有进度。成功重读后才允许再次保存。
		private static bool sReadFailed;
		internal static bool IsReadOnly { get { lock (sGate) return sReadFailed; } }
		public static string OverridePath = string.Empty;
		public const int MaxBattleSpells = 6;
		public const int MaxProfileBytes = 256 * 1024;
		private static readonly string[] PreferredDefault = { "magic_edition:fireball", "magic_edition:poison_mist", "magic_edition:ice_wall", "magic_edition:frost_nova", "magic_edition:sun_rain", "magic_edition:blood_sacrifice" };

		private static string BaseDirectory()
		{
			if (!string.IsNullOrEmpty(sDirectoryOverride)) return sDirectoryOverride;
			try
			{
				string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
				if (!string.IsNullOrEmpty(docs)) return Path.Combine(docs, "userdata");
			}
			catch { }
			return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "userdata");
		}

		private static string SanitizePlayerKey(string theRaw)
		{
			if (string.IsNullOrWhiteSpace(theRaw)) return "default";
			StringBuilder sb = new StringBuilder(48);
			string raw = theRaw.Trim();
			for (int i = 0; i < raw.Length && sb.Length < 48; i++)
			{
				char c = raw[i];
				if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-') sb.Append(c);
				else sb.Append('_');
			}
			return sb.Length > 0 ? sb.ToString() : "default";
		}

		private static string ResolvePlayerKey()
		{
			if (!string.IsNullOrEmpty(sPlayerKeyOverride)) return SanitizePlayerKey(sPlayerKeyOverride);
			try { return SanitizePlayerKey(ModContext.GetActivePlayerId()); }
			catch { return "default"; }
		}

		private static string ProfilePathForKey(string thePlayerKey)
		{
			return Path.Combine(BaseDirectory(), ProfileFilePrefix + SanitizePlayerKey(thePlayerKey) + ".json");
		}

		private static string DefaultPath()
		{
			if (!string.IsNullOrEmpty(OverridePath)) return OverridePath;
			return ProfilePathForKey(ResolvePlayerKey());
		}

		public static string PathInUse { get { lock (sGate) { return DefaultPath(); } } }
		public static MagicProfile Current { get { lock (sGate) { return EnsureCurrentLocked(); } } }

		private static MagicProfile EnsureCurrentLocked()
		{
			bool overridden = !string.IsNullOrEmpty(OverridePath);
			string loadedKey = overridden ? string.Empty : ResolvePlayerKey();
			if (sCurrent != null && string.Equals(sLoadedPlayerKey, loadedKey, StringComparison.OrdinalIgnoreCase) &&
				(!overridden || string.Equals(sLoadedPath, OverridePath, StringComparison.OrdinalIgnoreCase)))
				return sCurrent;
			string path = overridden ? OverridePath : ProfilePathForKey(loadedKey);
			// 切档要写回原路径。读取失败时，内存中的默认值不能替换损坏或被占用的旧档。
			if (sCurrent != null && !sReadFailed && !string.IsNullOrEmpty(sLoadedPlayerKey) &&
				!string.Equals(sLoadedPlayerKey, "default", StringComparison.OrdinalIgnoreCase))
				SaveToPathLocked(sLoadedPath, sCurrent);
			sLoadedPath = path;
			sLoadedPlayerKey = loadedKey;
			sCurrent = LoadCore(path, loadedKey);
			return sCurrent;
		}

		/// <summary>原版切换/退出当前玩家档案时主动同步：先把旧档案进度写回旧文件，再载入新档案。测试隔离模式不介入。</summary>
		public static void SyncToActiveProfile()
		{
			lock (sGate)
			{
				if (!string.IsNullOrEmpty(OverridePath) || !string.IsNullOrEmpty(sDirectoryOverride) || !string.IsNullOrEmpty(sPlayerKeyOverride)) return;
				EnsureCurrentLocked();
			}
		}

		public static MagicProfile Reload(string overridePath = null)
		{
			lock (sGate)
			{
				if (overridePath != null)
				{
					OverridePath = overridePath;
					sDirectoryOverride = string.Empty;
					sPlayerKeyOverride = string.Empty;
				}
				sCurrent = null;
				sLoadedPath = string.Empty;
				sLoadedPlayerKey = string.Empty;
				return EnsureCurrentLocked();
			}
		}
		/// <summary>测试用：独立文件路径，不触碰玩家真实进度。</summary>
		public static MagicProfile UsePathForTests(string path)
		{
			lock (sGate)
			{
				OverridePath = path;
				sDirectoryOverride = string.Empty;
				sPlayerKeyOverride = string.Empty;
				sReadFailed = false;
				try { if (File.Exists(path)) File.Delete(path); } catch { }
				sLoadedPath = path;
				sLoadedPlayerKey = string.Empty;
				sCurrent = CreateDefault();
				return sCurrent;
			}
		}
		/// <summary>在专用临时路径隔离执行同步自检；结束后恢复原档案、玩家和读写状态。</summary>
		public static void WithTestProfile(string path, Action test)
		{
			lock (sGate)
			{
				MagicProfile previous = sCurrent;
				bool readFailed = sReadFailed;
				string previousPath = OverridePath;
				string loadedPath = sLoadedPath, loadedKey = sLoadedPlayerKey;
				string directoryOverride = sDirectoryOverride, playerOverride = sPlayerKeyOverride;
				try { UsePathForTests(path); test(); }
				finally
				{
					sCurrent = previous;
					sReadFailed = readFailed;
					OverridePath = previousPath;
					sLoadedPath = loadedPath;
					sLoadedPlayerKey = loadedKey;
					sDirectoryOverride = directoryOverride;
					sPlayerKeyOverride = playerOverride;
				}
			}
		}

		/// <summary>测试用：临时档案目录 + 指定原版玩家档案 Id，用于验证按档案分存与切换。</summary>
		public static void UseProfileDirectoryForTests(string directory, string playerId)
		{
			if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException(nameof(directory));
			lock (sGate)
			{
				OverridePath = string.Empty;
				sDirectoryOverride = directory;
				sPlayerKeyOverride = SanitizePlayerKey(playerId);
				sLoadedPath = string.Empty;
				sLoadedPlayerKey = string.Empty;
				sCurrent = null;
				sReadFailed = false;
			}
		}
		/// <summary>测试用：模拟原版切换玩家档案，下次访问 Current 时自动切换存储文件。</summary>
		public static void SwitchPlayerForTests(string playerId)
		{
			lock (sGate) { sPlayerKeyOverride = SanitizePlayerKey(playerId); }
		}
		public static void ResetForTests()
		{
			lock (sGate)
			{
				sCurrent = null;
				sReadFailed = false;
				sLoadedPath = string.Empty;
				sLoadedPlayerKey = string.Empty;
				sDirectoryOverride = string.Empty;
				sPlayerKeyOverride = string.Empty;
				OverridePath = string.Empty;
			}
		}
		/// <summary>原版档案被删除时同步清理对应魔法版进度文件；若删除的是当前已载入档案，同时丢弃内存态避免切换时回写。</summary>
		public static bool DeleteProfileForPlayerId(string thePlayerId)
		{
			lock (sGate)
			{
				// 单文件自检期间，宿主模拟的档案删除事件不应访问真实玩家目录。
				if (!string.IsNullOrEmpty(OverridePath)) return false;
				string key = SanitizePlayerKey(thePlayerId);
				if (string.IsNullOrEmpty(key) || string.Equals(key, "default", StringComparison.OrdinalIgnoreCase)) return false;
				string path = ProfilePathForKey(key);
				bool wasLoaded = string.Equals(sLoadedPlayerKey, key, StringComparison.OrdinalIgnoreCase)
					|| (!string.IsNullOrEmpty(sLoadedPath) && string.Equals(Path.GetFullPath(sLoadedPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
				if (wasLoaded)
				{
					sCurrent = null;
					sReadFailed = false;
					sLoadedPath = string.Empty;
					sLoadedPlayerKey = string.Empty;
				}
				try
				{
					bool deleted = false;
					if (File.Exists(path)) { File.Delete(path); deleted = true; }
					if (File.Exists(path + ".tmp")) { File.Delete(path + ".tmp"); deleted = true; }
					return deleted;
				}
				catch (Exception ex) { SpellLogger.Warn("profile delete failed: " + ex.Message); return false; }
			}
		}

		private static MagicProfile LoadCore(string path, string playerKey)
		{
			sReadFailed = false;
			try
			{
				if (!File.Exists(path) && !string.IsNullOrEmpty(playerKey) && !string.Equals(playerKey, "default", StringComparison.OrdinalIgnoreCase))
					TryMigrateLegacyProfile(path, playerKey);
				return ReadProfile(path);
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

		private static MagicProfile ReadProfile(string path)
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			if (stream.Length == 0 || stream.Length > MaxProfileBytes)
				throw new InvalidDataException("Invalid profile length: " + stream.Length);
			using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
			JObject data = JObject.Parse(reader.ReadToEnd());
			MagicProfile p = data.ToObject<MagicProfile>();
			Normalize(p);
			if (data.GetValue(nameof(MagicProfile.BattleLoadout), StringComparison.OrdinalIgnoreCase) == null)
				FillDefaultLoadout(p);
			return p;
		}

		private static void TryMigrateLegacyProfile(string targetPath, string playerKey)
		{
			if (string.IsNullOrEmpty(targetPath) || string.IsNullOrEmpty(playerKey) || string.Equals(playerKey, "default", StringComparison.OrdinalIgnoreCase)) return;
			string dir = Path.GetDirectoryName(targetPath);
			if (string.IsNullOrEmpty(dir)) return;
			string legacyPath = Path.Combine(dir, LegacyFileName);
			string markerPath = legacyPath + ".migrated";
			if (string.Equals(Path.GetFullPath(legacyPath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase)) return;
			if (File.Exists(markerPath) || !File.Exists(legacyPath) || File.Exists(targetPath)) return;
			// 与普通读档共用严格校验、缺省卡组和未注册法术的保留规则。
			MagicProfile legacy = ReadProfile(legacyPath);
			if (!SaveToPathLocked(targetPath, legacy, createOnly: true))
				throw new IOException("无法创建分档案进度文件：" + Path.GetFileName(targetPath));
			// 仅首个实际玩家继承全局进度，原始文件作为备份完整保留。
			try { File.Move(legacyPath, markerPath); }
			catch (IOException) when (!File.Exists(markerPath))
			{
				using var marker = new FileStream(markerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
				byte[] text = Encoding.UTF8.GetBytes("migrated to " + Path.GetFileName(targetPath));
				marker.Write(text, 0, text.Length);
			}
			SpellLogger.Info("magic profile migrated from legacy global file to " + Path.GetFileName(targetPath));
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
					// 文件占用解除后只重读原档，本次保存仍失败，避免用会话默认值覆盖它。
					sCurrent = LoadCore(sLoadedPath, sLoadedPlayerKey);
					return false;
				}
				// 明确指定的测试路径优先。正常游戏始终写到内存进度所属的原玩家文件。
				string path = !string.IsNullOrEmpty(OverridePath) ? OverridePath : sLoadedPath;
				return SaveToPathLocked(path, sCurrent);
			}
		}

		private static bool SaveToPathLocked(string path, MagicProfile profile, bool createOnly = false)
		{
			if (profile == null || string.IsNullOrEmpty(path)) return false;
			string tmp = null;
			bool created = false, written = false;
			try
			{
				Normalize(profile);
				string dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
				JObject data = JObject.FromObject(profile);
				data[nameof(MagicProfile.BattleLoadout)] = new JArray(StoredLoadout(profile));
				byte[] bytes = Encoding.UTF8.GetBytes(data.ToString(Formatting.Indented));
				if (bytes.Length > MaxProfileBytes) { SpellLogger.Warn("profile too large, save skipped"); return false; }
				tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
				using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					created = true;
					stream.Write(bytes, 0, bytes.Length);
					stream.Flush(true);
				}
				written = true;
				if (!createOnly && File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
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
