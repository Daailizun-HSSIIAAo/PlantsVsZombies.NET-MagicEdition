using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Spells;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Gameplay
{
	/// <summary>
	/// 内容侧：派系法术能量系统（float，关卡内存档，不进玩家档案）。
	/// 杀死持有对应派系法术的僵尸，按法术法强 Power 获得对应派系的能量（同一僵尸多个法术累加）。
	/// 所有已注册派系自动注册能量项（初始 0，不含“综合”本身）；
	/// 综合法术（SchoolId == comprehensive）递归追溯其合成配方的原料，去重后每个底层非综合派系各获得该法术的 Power 能量。
	/// 能量按棋盘（关卡）隔离保存：新开/重开关卡从 0 开始，读取关卡存档时从棋盘 Board KV（随 .dat 关卡存档落盘）恢复，绝不写入 Profile 档案或全局 json 文件。
	/// </summary>
	public static class MagicFactionEnergy
	{
		/// <summary>关卡存档 Board KV 键（存于棋盘 mModData，由原版 Board.SaveToFile / LoadFromFile 的 MOD 段自动写入/读回）。</summary>
		public const string BoardSaveKey = "magic.faction_energy.v1";
		public const int SaveVersion = 1;
		private const string DefaultFallbackSchool = "arcane";

		private sealed class ReferenceComparer : IEqualityComparer<object>
		{
			public static readonly ReferenceComparer Instance = new ReferenceComparer();
			public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
			public int GetHashCode(object obj) { return obj != null ? RuntimeHelpers.GetHashCode(obj) : 0; }
		}

		private static readonly object sGate = new object();
		private static readonly Dictionary<object, Dictionary<string, float>> sByBoard = new Dictionary<object, Dictionary<string, float>>(ReferenceComparer.Instance);
		private static readonly Dictionary<string, float> sFallbackNoBoard = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
		private static object sActiveBoard;
		private static bool sSubscribed;

		/// <summary>某派系能量变化时触发：(派系 Id, 变化后的当前能量)。</summary>
		public static event Action<string, float> EnergyChanged;

		/// <summary>当前活动的关卡棋盘（用于不带 board 参数的便捷重载）；未在关卡内时可能为 null。</summary>
		public static object ActiveBoard
		{
			get { lock (sGate) return sActiveBoard; }
		}

		public static void SetActiveBoard(object board)
		{
			lock (sGate) sActiveBoard = board;
		}

		/// <summary>初始化：自动注册所有已注册派系能量并订阅僵尸死亡与关卡开始/读档事件（幂等，不读取任何全局能量文件）。</summary>
		public static void Initialize()
		{
			EnsureAllSchoolsRegistered();
			lock (sGate)
			{
				if (!sSubscribed)
				{
					ModLevelEventApi.ZombieDied += OnZombieDied;
					ModLevelEventApi.LevelStarted += OnLevelStarted;
					ModLevelEventApi.LevelLoaded += OnLevelLoaded;
					sSubscribed = true;
				}
			}
		}

		/// <summary>卸载：解除事件订阅并清空内存中的关卡能量（不写任何档案文件）。</summary>
		public static void Shutdown()
		{
			lock (sGate)
			{
				if (sSubscribed)
				{
					try { ModLevelEventApi.ZombieDied -= OnZombieDied; } catch { }
					try { ModLevelEventApi.LevelStarted -= OnLevelStarted; } catch { }
					try { ModLevelEventApi.LevelLoaded -= OnLevelLoaded; } catch { }
					sSubscribed = false;
				}
				sByBoard.Clear();
				sFallbackNoBoard.Clear();
				sActiveBoard = null;
			}
		}

		private static void OnLevelStarted(object sender, ModBoardEventArgs e)
		{
			try
			{
				if (e == null || e.Board == null) return;
				lock (sGate) sActiveBoard = e.Board;
				ResetEnergy(e.Board); // 新开/重开关卡：本关能量从 0 开始
			}
			catch (Exception ex) { SpellLogger.Warn("MagicFactionEnergy OnLevelStarted exception isolated: " + ex.Message); }
		}

		private static void OnLevelLoaded(object sender, ModBoardEventArgs e)
		{
			try
			{
				if (e == null || e.Board == null) return;
				lock (sGate) sActiveBoard = e.Board;
				LoadBoard(e.Board); // 读档：从关卡存档的 Board KV 恢复本关能量
			}
			catch (Exception ex) { SpellLogger.Warn("MagicFactionEnergy OnLevelLoaded exception isolated: " + ex.Message); }
		}

		private static string NormalizeSchoolId(string schoolId)
		{
			return string.IsNullOrWhiteSpace(schoolId) ? DefaultFallbackSchool : schoolId.Trim().ToLowerInvariant();
		}

		private static bool IsComprehensive(string schoolId)
		{
			return string.Equals(NormalizeSchoolId(schoolId), SpellFusion.SchoolId, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>遍历 SpellSchoolRegistry 当前全部已注册派系，自动为其在能量表中建立 0 值条目（综合派系本身不建池）。</summary>
		public static void EnsureAllSchoolsRegistered() { EnsureAllSchoolsRegistered(null); }

		public static void EnsureAllSchoolsRegistered(object board)
		{
			SpellSchool[] schools = SpellSchoolRegistry.All();
			lock (sGate)
			{
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				foreach (SpellSchool s in schools)
				{
					if (s == null || string.IsNullOrWhiteSpace(s.Id) || IsComprehensive(s.Id)) continue;
					if (!map.ContainsKey(s.Id)) map[NormalizeSchoolId(s.Id)] = 0f;
				}
			}
		}

		/// <summary>调用方须已持有 sGate。board 为 null 时返回当前活动棋盘（或兜底内存表，永不落盘）。</summary>
		private static Dictionary<string, float> GetOrCreateMapUnsafe(object board)
		{
			object key = board ?? sActiveBoard;
			if (key == null) return sFallbackNoBoard;
			Dictionary<string, float> map;
			if (!sByBoard.TryGetValue(key, out map) || map == null)
			{
				map = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
				sByBoard[key] = map;
			}
			return map;
		}

		private static void EnsureKeyUnsafe(Dictionary<string, float> map, string key)
		{
			if (!map.ContainsKey(key)) map[key] = 0f;
		}

		/// <summary>查询当前活动棋盘上某派系能量（未知派系自动建 0 值条目）。</summary>
		public static float GetEnergy(string schoolId) { return GetEnergy(null, schoolId); }

		public static float GetEnergy(object board, string schoolId)
		{
			string key = NormalizeSchoolId(schoolId);
			lock (sGate)
			{
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				EnsureKeyUnsafe(map, key);
				return map[key];
			}
		}

		public static Dictionary<string, float> GetAllEnergies() { return GetAllEnergies(null); }

		public static Dictionary<string, float> GetAllEnergies(object board)
		{
			lock (sGate)
			{
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				return new Dictionary<string, float>(map, StringComparer.OrdinalIgnoreCase);
			}
		}

		public static string[] GetRegisteredFactions() { return GetRegisteredFactions(null); }

		public static string[] GetRegisteredFactions(object board)
		{
			lock (sGate) return GetOrCreateMapUnsafe(board).Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
		}

		/// <summary>给当前活动棋盘增加派系能量（amount 须为有限浮点数），同步写入关卡 Board KV 并触发 EnergyChanged；返回变化后的值。</summary>
		public static float AddEnergy(string schoolId, float amount) { return AddEnergy(null, schoolId, amount); }

		public static float AddEnergy(object board, string schoolId, float amount)
		{
			if (float.IsNaN(amount) || float.IsInfinity(amount) || amount == 0f) return GetEnergy(board, schoolId);
			float now;
			string key = NormalizeSchoolId(schoolId);
			lock (sGate)
			{
				if (board != null) sActiveBoard = board;
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				EnsureKeyUnsafe(map, key);
				now = map[key] + amount;
				map[key] = now;
			}
			SaveBoard(board);
			EnergyChanged?.Invoke(key, now);
			return now;
		}

		public static bool TrySpendEnergy(string schoolId, float amount) { return TrySpendEnergy(null, schoolId, amount); }

		public static bool TrySpendEnergy(object board, string schoolId, float amount)
		{
			if (float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f) return false;
			float now;
			string key = NormalizeSchoolId(schoolId);
			lock (sGate)
			{
				if (board != null) sActiveBoard = board;
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				EnsureKeyUnsafe(map, key);
				float cur = map[key];
				if (cur + 1e-5f < amount) return false;
				now = Math.Max(0f, cur - amount);
				map[key] = now;
			}
			SaveBoard(board);
			EnergyChanged?.Invoke(key, now);
			return true;
		}

		public static void ResetEnergy() { ResetEnergy(null); }

		/// <summary>清空指定（或当前活动）关卡的所有派系能量为 0（保留自动注册的派系键），并同步关卡 Board KV。</summary>
		public static void ResetEnergy(object board)
		{
			EnsureAllSchoolsRegistered(board);
			List<KeyValuePair<string, float>> notify = new List<KeyValuePair<string, float>>();
			lock (sGate)
			{
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				foreach (string k in map.Keys.ToList())
				{
					if (map[k] != 0f) { map[k] = 0f; notify.Add(new KeyValuePair<string, float>(k, 0f)); }
				}
			}
			SaveBoard(board);
			foreach (KeyValuePair<string, float> kv in notify) EnergyChanged?.Invoke(kv.Key, kv.Value);
		}

		/// <summary>
		/// 解析一个法术在击杀结算时贡献能量的底层派系列表：
		/// 普通法术 → 其自身 SchoolId；综合法术 → 按合成配方 Materials 递归追溯，结果去重并保持发现顺序。
		/// </summary>
		public static string[] ResolveEnergyFactions(SpellDefinition spell)
		{
			List<string> result = new List<string>();
			CollectLeafFactions(spell, new HashSet<string>(StringComparer.OrdinalIgnoreCase), result);
			return result.ToArray();
		}

		private static void CollectLeafFactions(SpellDefinition def, HashSet<string> visiting, List<string> output)
		{
			if (def == null) return;
			string sid = NormalizeSchoolId(def.SchoolId);
			if (!IsComprehensive(sid))
			{
				if (!output.Contains(sid, StringComparer.OrdinalIgnoreCase)) output.Add(sid);
				return;
			}
			if (!visiting.Add(def.Id)) return; // 环状配方保护
			SpellFusionRecipe[] recipes = SpellFusion.GetRecipes();
			SpellFusionRecipe match = recipes != null ? recipes.FirstOrDefault(r => r != null && SameSpellId(r.ResultSpellId, def.Id)) : null;
			if (match != null && match.Materials != null)
			{
				foreach (string mid in match.Materials)
				{
					SpellDefinition mat = MagicSpellCatalog.Get(mid);
					CollectLeafFactions(mat, visiting, output);
				}
			}
			visiting.Remove(def.Id);
		}

		private static bool SameSpellId(string a, string b)
		{
			if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
			if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
			SpellDefinition da = MagicSpellCatalog.Get(a.Trim());
			return da != null && string.Equals(da.Id, b, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>纯计算：给定一组僵尸持有法术，计算击杀后各派系应增加的能量（不修改内部状态）。</summary>
		public static Dictionary<string, float> ComputeKillRewards(IList<SpellDefinition> heldSpells)
		{
			Dictionary<string, float> rewards = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			if (heldSpells == null) return rewards;
			foreach (SpellDefinition def in heldSpells)
			{
				if (def == null) continue;
				float p = def.Power;
				if (float.IsNaN(p) || float.IsInfinity(p) || p <= 0f) continue;
				string[] factions = ResolveEnergyFactions(def);
				foreach (string f in factions)
				{
					float prev; rewards.TryGetValue(f, out prev);
					rewards[f] = prev + p;
				}
			}
			return rewards;
		}

		public static Dictionary<string, float> GrantKillRewards(IList<SpellDefinition> heldSpells) { return GrantKillRewards(null, heldSpells); }

		/// <summary>结算一组持有法术对应的能量奖励：累加到指定（或当前）关卡的能量池、同步关卡 Board KV、触发事件；返回本次实际各派系增加量。</summary>
		public static Dictionary<string, float> GrantKillRewards(object board, IList<SpellDefinition> heldSpells)
		{
			Dictionary<string, float> rewards = ComputeKillRewards(heldSpells);
			if (rewards.Count == 0) return rewards;
			Dictionary<string, float> newTotals = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			lock (sGate)
			{
				if (board != null) sActiveBoard = board;
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				foreach (KeyValuePair<string, float> kv in rewards)
				{
					string key = NormalizeSchoolId(kv.Key);
					EnsureKeyUnsafe(map, key);
					map[key] += kv.Value;
					newTotals[key] = map[key];
				}
			}
			SaveBoard(board);
			foreach (KeyValuePair<string, float> kv in rewards)
			{
				string key = NormalizeSchoolId(kv.Key);
				EnergyChanged?.Invoke(key, newTotals[key]);
			}
			return rewards;
		}

		/// <summary>僵尸死亡结算入口：读取该僵尸当前持有的法术并给该棋盘（关卡）发放对应派系能量。</summary>
		public static Dictionary<string, float> NotifyZombieDied(object board, object zombie)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			lock (sGate) sActiveBoard = board;
			List<SpellDefinition> held = ZombieSpellRollModule.GetHeldSpells(board, zombie);
			return GrantKillRewards(board, held);
		}

		private static void OnZombieDied(object sender, ModZombieEventArgs e)
		{
			try { if (e != null) NotifyZombieDied(e.Board, e.Zombie); }
			catch (Exception ex) { SpellLogger.Warn("MagicFactionEnergy OnZombieDied exception isolated: " + ex.Message); }
		}

		/// <summary>把指定棋盘（缺省为当前活动棋盘）的能量序列化为关卡存档 JSON（纯函数，不落盘）。</summary>
		public static string ExportBoardJson(object board = null)
		{
			JObject root = new JObject();
			root["version"] = SaveVersion;
			JObject mapObj = new JObject();
			lock (sGate)
			{
				Dictionary<string, float> map = GetOrCreateMapUnsafe(board);
				foreach (string k in map.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) mapObj[k] = map[k];
			}
			root["energies"] = mapObj;
			return root.ToString(Newtonsoft.Json.Formatting.None);
		}

		/// <summary>把关卡存档 JSON 恢复到指定棋盘（随后自动补齐已注册但缺失的新派系为 0，忽略综合派系）。返回是否解析成功。</summary>
		public static bool RestoreFromJson(object board, string json)
		{
			Dictionary<string, float> loaded = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			try
			{
				if (!string.IsNullOrWhiteSpace(json))
				{
					JObject root = JObject.Parse(json);
					JObject map = root["energies"] as JObject;
					if (map != null)
					{
						foreach (JProperty p in map.Properties())
						{
							if (IsComprehensive(p.Name)) continue;
							float v;
							try { v = p.Value.Value<float>(); } catch { continue; }
							if (float.IsNaN(v) || float.IsInfinity(v)) continue;
							loaded[NormalizeSchoolId(p.Name)] = v;
						}
					}
				}
			}
			catch (Exception ex) { SpellLogger.Warn("MagicFactionEnergy RestoreFromJson failed (using zeros): " + ex.Message); return false; }

			lock (sGate)
			{
				object key = board ?? sActiveBoard;
				if (key != null)
				{
					Dictionary<string, float> map = new Dictionary<string, float>(loaded, StringComparer.OrdinalIgnoreCase);
					sByBoard[key] = map;
				}
				else
				{
					sFallbackNoBoard.Clear();
					foreach (KeyValuePair<string, float> kv in loaded) sFallbackNoBoard[kv.Key] = kv.Value;
				}
			}
			EnsureAllSchoolsRegistered(board);
			return true;
		}

		/// <summary>把当前内存中的关卡能量同步到棋盘 Board KV（随关卡存档自动落盘；不进 Profile 档案）。</summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static void SaveBoard(object board = null)
		{
			object target;
			lock (sGate) target = board ?? sActiveBoard;
			if (target == null) return;
			string json = ExportBoardJson(target);
			ModSaveApi.SetBoardData(target, BoardSaveKey, json);
		}

		/// <summary>从棋盘 Board KV（关卡存档 MOD 段）读取能量覆盖该棋盘内存状态；无存档数据时清零本关能量。返回是否存在有效存档数据。</summary>
		public static bool LoadBoard(object board)
		{
			if (board == null) return false;
			lock (sGate) sActiveBoard = board;
			string json = ModSaveApi.GetBoardData(board, MagicContent.Owner, BoardSaveKey);
			bool has = !string.IsNullOrEmpty(json);
			if (has) RestoreFromJson(board, json);
			else ResetEnergy(board);
			return has;
		}
	}
}
