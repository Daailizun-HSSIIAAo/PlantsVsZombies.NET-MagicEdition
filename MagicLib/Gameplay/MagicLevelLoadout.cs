using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	/// <summary>某个关卡/棋盘的法术配置规则：本关可用（带入）的法术集合与是否绕过解锁条件。</summary>
	public sealed class MagicLevelLoadoutRule
	{
		/// <summary>本关可用法术 Id（去重、保持配置顺序）。</summary>
		public readonly List<string> Spells = new List<string>();
		/// <summary>true 时规则内的法术即使玩家未解锁也可查看并释放（强制配发）。</summary>
		public bool AllowLocked = true;
		public string Label = string.Empty;

		public MagicLevelLoadoutRule Clone()
		{
			MagicLevelLoadoutRule r = new MagicLevelLoadoutRule { AllowLocked = this.AllowLocked, Label = this.Label };
			r.Spells.AddRange(this.Spells);
			return r;
		}
		public bool Contains(string spellId)
		{
			if (string.IsNullOrEmpty(spellId)) return false;
			for (int i = 0; i < this.Spells.Count; i++) if (string.Equals(this.Spells[i], spellId, StringComparison.OrdinalIgnoreCase)) return true;
			return false;
		}
	}

	/// <summary>
	/// 关卡法术配置 API：让其它 MOD / 脚本可以「强行设定某关卡能用哪些法术」或「直接设定某一局带入的法术」。
	/// 优先级：棋盘实例规则（SetBoardSpells） &gt; 关卡号规则（SetLevelSpells） &gt; 玩家存档的 BattleLoadout。
	/// 传送带、强制选卡等没有选卡界面的特殊关卡也能通过本 API 指定本关可用的法术。
	/// 规则仅存在于运行时（不写入玩家存档），MOD 卸载 / ClearAll 时清空。
	/// </summary>
	public static class MagicLevelLoadout
	{
		private static readonly object sGate = new object();
		private static readonly Dictionary<int, MagicLevelLoadoutRule> sByLevel = new Dictionary<int, MagicLevelLoadoutRule>();
		private static readonly ConditionalWeakTable<object, MagicLevelLoadoutRule> sByBoard = new ConditionalWeakTable<object, MagicLevelLoadoutRule>();
		private static int sVersion;

		/// <summary>配置发生变化时递增，供界面缓存判断是否需要刷新。</summary>
		public static int Version { get { lock (sGate) return sVersion; } }

		// ================= 配置：按关卡号 =================
		/// <summary>强行设定某关卡可用的法术（会覆盖玩家存档的 BattleLoadout；空集合表示本关没有任何法术可用）。</summary>
		/// <param name="level">关卡编号（Board.mLevel，例如冒险 1-1=1、1-2=2）。</param>
		/// <param name="spellIds">法术 Id 列表（未知 Id 会被忽略）。</param>
		/// <param name="allowLocked">是否允许使用未解锁的法术，默认 true（强制配发）。</param>
		public static void SetLevelSpells(int level, IEnumerable<string> spellIds, bool allowLocked = true)
		{
			if (level < 0) return;
			MagicLevelLoadoutRule rule = BuildRule(spellIds, allowLocked);
			lock (sGate) { sByLevel[level] = rule; sVersion++; }
		}
		/// <summary>强行设定某关卡可用的法术（params 便捷重载）。</summary>
		public static void SetLevelSpells(int level, bool allowLocked, params string[] spellIds) { SetLevelSpells(level, (IEnumerable<string>)spellIds, allowLocked); }
		public static void SetLevelSpells(int level, params string[] spellIds) { SetLevelSpells(level, (IEnumerable<string>)spellIds, true); }
		/// <summary>直接设定某关卡「带入」的法术（等同 SetLevelSpells，语义别名）。</summary>
		public static void SetLevelLoadout(int level, IEnumerable<string> spellIds, bool allowLocked = true) { SetLevelSpells(level, spellIds, allowLocked); }
		public static void SetLevelLoadout(int level, bool allowLocked, params string[] spellIds) { SetLevelSpells(level, (IEnumerable<string>)spellIds, allowLocked); }
		public static void SetLevelLoadout(int level, params string[] spellIds) { SetLevelSpells(level, (IEnumerable<string>)spellIds, true); }
		public static bool ClearLevelSpells(int level) { lock (sGate) { bool r = sByLevel.Remove(level); if (r) sVersion++; return r; } }
		public static bool ClearLevelLoadout(int level) { return ClearLevelSpells(level); }
		public static bool TryGetLevelSpells(int level, out string[] theSpellIds)
		{
			MagicLevelLoadoutRule rule;
			lock (sGate) sByLevel.TryGetValue(level, out rule);
			theSpellIds = rule != null ? rule.Spells.ToArray() : null;
			return rule != null;
		}
		public static bool HasLevelRule(int level) { lock (sGate) return sByLevel.ContainsKey(level); }

		// ================= 配置：按棋盘实例 =================
		/// <summary>直接设定某一局（棋盘实例）带入的法术；同一关卡号下次进入不受影响。</summary>
		/// <param name="board">棋盘对象（Board / SpellBoard.BoardObject / ModDebugApi.CurrentBoard）。</param>
		public static void SetBoardSpells(object board, IEnumerable<string> spellIds, bool allowLocked = true)
		{
			if (board == null) return;
			MagicLevelLoadoutRule rule = BuildRule(spellIds, allowLocked);
			lock (sGate) { sByBoard.Remove(board); sByBoard.Add(board, rule); sVersion++; }
		}
		public static void SetBoardSpells(object board, bool allowLocked, params string[] spellIds) { SetBoardSpells(board, (IEnumerable<string>)spellIds, allowLocked); }
		public static void SetBoardSpells(object board, params string[] spellIds) { SetBoardSpells(board, (IEnumerable<string>)spellIds, true); }
		/// <summary>直接设定某一局带入的法术（语义别名）。</summary>
		public static void SetBoardLoadout(object board, IEnumerable<string> spellIds, bool allowLocked = true) { SetBoardSpells(board, spellIds, allowLocked); }
		public static void SetBoardLoadout(object board, bool allowLocked, params string[] spellIds) { SetBoardSpells(board, (IEnumerable<string>)spellIds, allowLocked); }
		public static void SetBoardLoadout(object board, params string[] spellIds) { SetBoardSpells(board, (IEnumerable<string>)spellIds, true); }
		public static bool ClearBoardSpells(object board)
		{
			if (board == null) return false;
			lock (sGate) { bool r = sByBoard.Remove(board); if (r) sVersion++; return r; }
		}
		public static bool ClearBoardLoadout(object board) { return ClearBoardSpells(board); }
		public static bool TryGetBoardSpells(object board, out string[] theSpellIds)
		{
			MagicLevelLoadoutRule rule = null;
			if (board != null) { lock (sGate) sByBoard.TryGetValue(board, out rule); }
			theSpellIds = rule != null ? rule.Spells.ToArray() : null;
			return rule != null;
		}

		/// <summary>清空全部关卡/棋盘规则（MOD 卸载与测试复位用）。</summary>
		public static void ClearAll() { lock (sGate) { sByLevel.Clear(); try { sByBoard.Clear(); } catch { } sVersion++; } }

		// ================= 解析与查询 =================
		/// <summary>解析棋盘对象的关卡号（Board.mLevel）；非棋盘对象返回 0。</summary>
		public static int LevelOf(object board)
		{
			if (board == null) return 0;
			try { return ModSceneQuery.Level(board); } catch { return 0; }
		}

		/// <summary>取当前生效规则：棋盘实例规则优先，其次关卡号规则；都没有返回 null（回退玩家 BattleLoadout）。</summary>
		public static MagicLevelLoadoutRule ResolveRule(object board)
		{
			if (board == null) return null;
			lock (sGate)
			{
				MagicLevelLoadoutRule rule;
				if (sByBoard.TryGetValue(board, out rule)) return rule;
				int level = LevelOf(board);
				if (level >= 0 && sByLevel.TryGetValue(level, out rule)) return rule;
			}
			return null;
		}

		/// <summary>当前棋盘是否被规则覆盖（覆盖后不再使用玩家存档的 BattleLoadout）。</summary>
		public static bool HasRule(object board) { return ResolveRule(board) != null; }

		/// <summary>本关当前可用的法术 Id 列表（运行时视图）：有规则取规则集合，否则取玩家 BattleLoadout；随后执行「相邻合成」折算——相邻材料替换为产物且产物重复占据原材料槽位（列表长度不变，不修改存档原始选择）。</summary>
		public static string[] GetAvailableSpellIds(object board)
		{
			MagicLevelLoadoutRule rule = ResolveRule(board);
			if (rule != null) return SpellFusion.BuildRuntimeLoadout(rule.Spells).ToArray();
			MagicProfile p = MagicProfileStore.Current;
			return p.BattleLoadout != null ? SpellFusion.BuildRuntimeLoadout(p.BattleLoadout).ToArray() : new string[0];
		}

		/// <summary>法术在本关是否可用（按运行时合成后的可用列表判断：材料被相邻合成替换后不再直接可用，产物因占槽而可用）。</summary>
		public static bool IsAvailable(object board, SpellDefinition def)
		{
			if (def == null) return false;
			return GetAvailableSpellIds(board).Contains(def.Id, StringComparer.OrdinalIgnoreCase);
		}
		public static bool IsAvailable(object board, string spellId) { return IsAvailable(board, MagicSpellCatalog.Get(spellId)); }

		/// <summary>法术在本关是否视为已解锁：规则允许绕过解锁时直接为 true，否则走玩家进度。</summary>
		public static bool IsUnlockedFor(object board, SpellDefinition def)
		{
			if (def == null) return false;
			MagicLevelLoadoutRule rule = ResolveRule(board);
			if (rule != null && rule.AllowLocked) return true;
			return MagicProfileStore.Current.IsUnlocked(def);
		}

		/// <summary>把外部传入的 Id 归一化为目录中的规范 Id（未知 Id 返回 null 被忽略）。</summary>
		private static MagicLevelLoadoutRule BuildRule(IEnumerable<string> spellIds, bool allowLocked)
		{
			MagicLevelLoadoutRule rule = new MagicLevelLoadoutRule { AllowLocked = allowLocked };
			if (spellIds == null) return rule;
			foreach (string raw in spellIds)
			{
				if (string.IsNullOrWhiteSpace(raw)) continue;
				SpellDefinition def = MagicSpellCatalog.Get(raw.Trim());
				if (def == null) { SpellLogger.Warn("MagicLevelLoadout: unknown spell id ignored: " + raw); continue; }
				if (!rule.Contains(def.Id)) rule.Spells.Add(def.Id);
			}
			return rule;
		}
	}
}
