using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	public sealed class SpellCastEventArgs : EventArgs
	{
		public SpellCast Cast;
		public object Board;
		public bool Canceled;
		public string Reason = string.Empty;
		public bool Success;
	}

	public sealed class SpellEffectAppliedEventArgs : EventArgs
	{
		public SpellCast Cast;
		public SpellEffect Effect;
		public object Board;
	}

	public sealed class SpellObstacleEventArgs : EventArgs
	{
		public SpellCast Cast;
		public object Board;
		public int Row;
		public int Col;
		public ObstacleInfo Obstacle;
	}

	public sealed class SpellVfxEventArgs : EventArgs
	{
		public string VfxId;
		public int CastRuntimeId;
		public float X;
		public float Y;
		public object Board;
		public int ExpiresAtTick;
	}

	public sealed class SpellVisual
	{
		public int Id;
		public string VfxId;
		public float X, Y;
		public int CreatedTick;
		public int ExpiresAtTick;
		public long CastRuntimeId;
	}

	/// <summary>法术系统主入口：校验、两阶段消耗、目标解析、状态机、tick 管线、事件与等级清理。</summary>
	public static class SpellSystem
	{
		internal sealed class PendingSpellEffect
		{
			public long Id;
			public int DueTick;
			public SpellContext Context;
			public SpellEffect Effect;
		}
		internal sealed class CodeCastVisual
		{
			public SpellDefinition Definition;
			public SpellCast Cast;
			public SpellAimPoint Aim;
			public int StartedTick, EndsTick;
			public float X, Y;
		}

		internal sealed class BoardRuntime
		{
			public object BoardObject;
			public long NextId = 1;
			public int CurrentTick;
			public readonly List<SpellCast> Casts = new List<SpellCast>();
			public readonly List<PendingSpellEffect> Pending = new List<PendingSpellEffect>();
			public readonly Dictionary<string, int> Cooldowns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, long> CooldownOwners = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, int> Charges = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, int> ChargeMax = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			public readonly Dictionary<string, List<SpellCast>> Charged = new Dictionary<string, List<SpellCast>>(StringComparer.OrdinalIgnoreCase);
			public readonly List<SpellVisual> Visuals = new List<SpellVisual>();
			internal readonly List<CodeCastVisual> CodeVisuals = new List<CodeCastVisual>();
			internal readonly List<Action> DeferredOperations = new List<Action>();
			public int NextVisualId = 1;
		}
		/// <summary>测试/无头环境可指定延迟结算的目标棋盘；真实游戏优先 ModDebugApi.CurrentBoard。</summary>
		public static object DeferredBoardOverride;
		/// <summary>在伤害事件窗口内排队伤害/状态/治疗操作，窗口结束后由 Tick/FlushDeferred 统一结算。</summary>
		public static bool EnqueueDeferred(object theBoard, Action theOperation)
		{
			if (theOperation == null) return false;
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			if (board == null) return false;
			BoardRuntime rt = GetRuntime(board, true);
			lock (sGate) { if (rt.DeferredOperations.Count >= 512) { SpellLogger.Warn("deferred spell operation queue full, dropped"); return false; } rt.DeferredOperations.Add(theOperation); }
			return true;
		}
		public static bool IsInDamageEvent { get { return ModZombieDamageApi.IsInEvent || ModPlantDamageApi.IsInEvent; } }
		/// <summary>事件窗口结束后结算延迟操作；每帧最多 64 项，异常隔离。</summary>
		public static int FlushDeferred(object theBoard)
		{
			if (theBoard == null || IsInDamageEvent) return 0;
			BoardRuntime rt = GetRuntime(theBoard, false); if (rt == null) return 0;
			int done = 0;
			while (done < 64)
			{
				Action op = null; lock (sGate) { if (rt.DeferredOperations.Count == 0) break; op = rt.DeferredOperations[0]; rt.DeferredOperations.RemoveAt(0); }
				if (op == null) continue;
				try { op(); } catch (Exception ex) { SpellLogger.Warn("deferred spell operation exception isolated: " + ex.Message); }
				done++;
			}
			return done;
		}

		private static readonly object sGate = new object();
		private static readonly ConditionalWeakTable<object, BoardRuntime> sRuntimes = new ConditionalWeakTable<object, BoardRuntime>();
		[ThreadStatic] private static int tDepth;
		// emit_event 可以直接回调 NotifyTrigger，不经过 TryCast。整个同步事件链共用预算。
		internal const int MaxTriggerAttemptsPerChain = 256;
		private const int MaxTriggerDepth = 32;
		private const int DefaultProjectileLifetimeTicks = 3600;
		[ThreadStatic] private static int tTriggerDepth;
		[ThreadStatic] private static int tTriggerAttemptsLeft;

		private static readonly OwnedSpellEvent<EventHandler<SpellCastEventArgs>> sCastStarted = new OwnedSpellEvent<EventHandler<SpellCastEventArgs>>();
		private static readonly OwnedSpellEvent<EventHandler<SpellCastEventArgs>> sCastCompleted = new OwnedSpellEvent<EventHandler<SpellCastEventArgs>>();
		private static readonly OwnedSpellEvent<EventHandler<SpellEffectAppliedEventArgs>> sEffectApplied = new OwnedSpellEvent<EventHandler<SpellEffectAppliedEventArgs>>();
		private static readonly OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>> sObstaclePlaced = new OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>>();
		private static readonly OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>> sObstacleRemoved = new OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>>();
		private static readonly OwnedSpellEvent<EventHandler<SpellVfxEventArgs>> sVfxPlayed = new OwnedSpellEvent<EventHandler<SpellVfxEventArgs>>();

		public static event EventHandler<SpellCastEventArgs> SpellCastStarted { add { sCastStarted.Add(value); } remove { sCastStarted.Remove(value); } }
		public static event EventHandler<SpellCastEventArgs> SpellCastCompleted { add { sCastCompleted.Add(value); } remove { sCastCompleted.Remove(value); } }
		public static event EventHandler<SpellEffectAppliedEventArgs> SpellEffectApplied { add { sEffectApplied.Add(value); } remove { sEffectApplied.Remove(value); } }
		public static event EventHandler<SpellObstacleEventArgs> ObstaclePlaced { add { sObstaclePlaced.Add(value); } remove { sObstaclePlaced.Remove(value); } }
		public static event EventHandler<SpellObstacleEventArgs> ObstacleRemoved { add { sObstacleRemoved.Add(value); } remove { sObstacleRemoved.Remove(value); } }
		public static event EventHandler<SpellVfxEventArgs> SpellVfxPlayed { add { sVfxPlayed.Add(value); } remove { sVfxPlayed.Remove(value); } }

		public static int RemoveHandlersByOwner(string theOwnerId)
		{
			return sCastStarted.RemoveByOwner(theOwnerId) + sCastCompleted.RemoveByOwner(theOwnerId) + sEffectApplied.RemoveByOwner(theOwnerId)
				+ sObstaclePlaced.RemoveByOwner(theOwnerId) + sObstacleRemoved.RemoveByOwner(theOwnerId) + sVfxPlayed.RemoveByOwner(theOwnerId);
		}

		internal static int RemoveHandlersByAssembly(System.Reflection.Assembly asm)
		{
			return sCastStarted.RemoveByAssembly(asm) + sCastCompleted.RemoveByAssembly(asm) + sEffectApplied.RemoveByAssembly(asm)
				+ sObstaclePlaced.RemoveByAssembly(asm) + sObstacleRemoved.RemoveByAssembly(asm) + sVfxPlayed.RemoveByAssembly(asm);
		}

		internal static BoardRuntime GetRuntime(object theBoard, bool theCreate)
		{
			if (theBoard == null) return null;
			BoardRuntime rt;
			// ConditionalWeakTable 的并发读取无需锁；只有首次创建棋盘运行时才同步。
			if (sRuntimes.TryGetValue(theBoard, out rt)) return rt;
			if (!theCreate) return null;
			lock (sGate)
			{
				if (!sRuntimes.TryGetValue(theBoard, out rt))
				{
					rt = new BoardRuntime { BoardObject = theBoard };
					sRuntimes.Add(theBoard, rt);
				}
			}
			return rt;
		}

		internal static SpellContext MakeContext(BoardRuntime rt, SpellCast cast)
		{
			SpellBoard b = cast != null && cast.BoardObject != null ? new SpellBoard(cast.BoardObject) : new SpellBoard(rt != null ? rt.BoardObject : null);
			return new SpellContext { Board = b, Cast = cast, Runtime = rt };
		}

		// ================= 公开运行时查询 =================
		public static int GetCurrentTick(object theBoard) { BoardRuntime rt = GetRuntime(theBoard, false); return rt != null ? rt.CurrentTick : 0; }
		public static SpellCast[] GetActiveCasts(object theBoard) => SnapshotLiveCasts(theBoard, false);

		internal static SpellCast[] SnapshotLiveCasts(object board, bool requireCharging)
		{
			BoardRuntime rt = GetRuntime(board, false);
			if (rt == null) return Array.Empty<SpellCast>();
			lock (sGate)
			{
				// 没有吟唱时受伤事件不需要快照。有吟唱时保持原有遍历，回调可能修改后续项。
				if (requireCharging && !rt.Casts.Exists(static c => c?.State == SpellCastState.Charging))
					return Array.Empty<SpellCast>();
				return rt.Casts.Where(c => c != null && c.IsLive).ToArray();
			}
		}
		public static SpellCast[] GetActiveCastsByOwner(object theBoard, string theOwnerId)
		{
			SpellCast[] all = GetActiveCasts(theBoard);
			if (string.IsNullOrEmpty(theOwnerId)) return all;
			return all.Where(c => c.Definition != null && string.Equals(c.Definition.OwnerId, theOwnerId, StringComparison.OrdinalIgnoreCase)).ToArray();
		}
		public static SpellCast FindCast(object theBoard, long theRuntimeId)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null) return null;
			lock (sGate) return rt.Casts.FirstOrDefault(c => c != null && c.RuntimeId == theRuntimeId);
		}
		public static SpellVisual[] GetVisuals(object theBoard) { BoardRuntime rt = GetRuntime(theBoard, false); if (rt == null) return new SpellVisual[0]; lock (sGate) return rt.Visuals.ToArray(); }

		// ================= 冷却 / 充能 / 周期充能池 =================
		public static int GetCooldownRemaining(object theBoard, string theKey)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || string.IsNullOrEmpty(theKey)) return 0;
			lock (sGate) { int ready; return rt.Cooldowns.TryGetValue(theKey, out ready) ? Math.Max(0, ready - rt.CurrentTick) : 0; }
		}
		public static int GetCooldownRemainingFor(object theBoard, SpellDefinition theDefinition)
		{
			if (theDefinition == null) return 0;
			return Math.Max(GetCooldownRemaining(theBoard, theDefinition.Id), GetCooldownRemaining(theBoard, "cost:" + theDefinition.Id));
		}
		public static void StartCooldown(object theBoard, string theKey, int theTicks)
			=> StartCastCooldown(theBoard, theKey, theTicks, null);
		internal static void StartCastCooldown(object theBoard, string theKey, int theTicks, SpellCast cast)
		{
			if (theBoard == null || string.IsNullOrEmpty(theKey)) return;
			BoardRuntime rt = GetRuntime(theBoard, true);
			lock (sGate)
			{
				if (cast == null || theTicks <= 0) rt.CooldownOwners.Remove(theKey);
				else
				{
					if (cast.RuntimeId == 0) cast.RuntimeId = rt.NextId++;
					rt.CooldownOwners[theKey] = cast.RuntimeId;
				}
				if (theTicks <= 0) rt.Cooldowns.Remove(theKey);
				else rt.Cooldowns[theKey] = rt.CurrentTick + theTicks;
			}
		}
		public static void ClearCooldown(object theBoard, string theKey)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || string.IsNullOrEmpty(theKey)) return;
			lock (sGate) { rt.Cooldowns.Remove(theKey); rt.CooldownOwners.Remove(theKey); }
		}
		internal static void RefundCooldown(object board, string key, SpellCast cast)
		{
			BoardRuntime rt = GetRuntime(board, false);
			if (rt == null || cast == null) return;
			lock (sGate)
			{
				if (!rt.CooldownOwners.TryGetValue(key, out long owner) || owner != cast.RuntimeId) return;
				rt.Cooldowns.Remove(key);
				rt.CooldownOwners.Remove(key);
			}
		}
		public static void ConfigureCharges(object theBoard, string theSpellId, int theMax, int theInitial = -1)
		{
			if (theBoard == null || string.IsNullOrEmpty(theSpellId)) return;
			BoardRuntime rt = GetRuntime(theBoard, true);
			lock (sGate)
			{
				int max = Math.Max(0, theMax);
				rt.ChargeMax[theSpellId] = max;
				rt.Charges[theSpellId] = Math.Max(0, Math.Min(max, theInitial >= 0 ? theInitial : max));
			}
		}
		public static int GetCharges(object theBoard, string theSpellId)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || string.IsNullOrEmpty(theSpellId)) return 0;
			lock (sGate) { int n; return rt.Charges.TryGetValue(theSpellId, out n) ? n : 0; }
		}
		/// <summary>读取实际充能，只有棋盘尚未建立该池时才显示初始值。预检不写入棋盘。</summary>
		public static int GetAvailableCharges(object board, SpellDefinition def)
		{
			if (board == null || def == null || string.IsNullOrEmpty(def.Id)) return 0;
			BoardRuntime rt = GetRuntime(board, false);
			lock (sGate)
			{
				if (rt != null && rt.Charges.TryGetValue(def.Id, out int current)) return current;
				return Math.Max(0, def.ChargeInitial < 0 ? def.ChargeBankMax : Math.Min(def.ChargeBankMax, def.ChargeInitial));
			}
		}
		internal static void EnsureChargeBank(object board, SpellDefinition def)
		{
			if (def.ChargeBankMax > 0 && GetMaxCharges(board, def.Id) <= 0)
				ConfigureCharges(board, def.Id, def.ChargeBankMax, GetAvailableCharges(board, def));
		}
		public static int GetMaxCharges(object theBoard, string theSpellId)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || string.IsNullOrEmpty(theSpellId)) return 0;
			lock (sGate) { int n; return rt.ChargeMax.TryGetValue(theSpellId, out n) ? n : 0; }
		}
		public static int AddCharges(object theBoard, string theSpellId, int theCount)
		{
			if (theBoard == null || string.IsNullOrEmpty(theSpellId) || theCount == 0) return 0;
			BoardRuntime rt = GetRuntime(theBoard, true);
			lock (sGate)
			{
				int cur; rt.Charges.TryGetValue(theSpellId, out cur);
				int max; bool hasMax = rt.ChargeMax.TryGetValue(theSpellId, out max);
				int next = cur + theCount;
				if (next < 0) next = 0;
				if (hasMax && max >= 0 && next > max) next = max;
				rt.Charges[theSpellId] = next;
				return next - cur;
			}
		}
		public static bool TryConsumeCharges(object theBoard, string theSpellId, int theCount)
		{
			if (theBoard == null || string.IsNullOrEmpty(theSpellId) || theCount < 0) return false;
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null) return false;
			lock (sGate)
			{
				int cur; rt.Charges.TryGetValue(theSpellId, out cur);
				if (cur < theCount) return false;
				rt.Charges[theSpellId] = cur - theCount;
				return true;
			}
		}

		public static int ReleaseCharged(object theBoard, string theSpellId)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null) return 0;
			List<SpellCast> toRelease;
			lock (sGate)
			{
				List<SpellCast> bank;
				if (!rt.Charged.TryGetValue(theSpellId ?? string.Empty, out bank) || bank.Count == 0) return 0;
				toRelease = new List<SpellCast>(bank);
				bank.Clear();
			}
			return ReleaseChargedCasts(rt, toRelease);
		}

		private static int ReleaseChargedCasts(BoardRuntime rt, List<SpellCast> theCasts)
		{
			int n = 0;
			for (int i = 0; i < theCasts.Count; i++)
			{
				SpellCast cast = theCasts[i];
				if (cast == null || cast.Completed || cast.Definition == null || !cast.Definition.IsActive || cast.Definition.Effect == null) continue;
				SpellContext ctx = MakeContext(rt, cast);
				if (!ApplyEffectWithEvent(rt, ctx, cast.Definition.Effect)) continue;
				cast.State = SpellCastState.Expired; cast.Completed = true; cast.RemainingTicks = 0;
				try { cast.Definition.Effect.OnExpire(ctx); } catch (Exception ex) { SpellLogger.Warn("Charged OnExpire exception: " + ex.Message); }
				lock (sGate) rt.Casts.Remove(cast);
				RaiseCastCompleted(cast, true, string.Empty, false);
				n++;
			}
			return n;
		}

		// ================= 消耗/效果/tick 公共辅助 =================
		private static int AdjustedCooldown(SpellDefinition def, SpellCast cast)
		{
			if (def == null || def.CooldownTicks <= 0) return 0;
			return Math.Max(0, def.CooldownTicks);
		}

		/// <summary>持续/延迟/周期时长：法术可在 Lifecycle.DurationFormula 自行定义（可使用 var/stat 等公式变量）；否则使用固定 DurationTicks。</summary>
		private static int EffectiveDuration(SpellContext ctx, SpellLifecycle lc, int theBaseTicks)
		{
			if (lc != null && !string.IsNullOrEmpty(lc.DurationFormula))
			{
				SpellFormulaContext fc = new SpellFormulaContext { Spell = ctx };
				if (ctx != null && ctx.Cast != null && ctx.Cast.Variables != null)
				{
					foreach (KeyValuePair<string, object> kv in ctx.Cast.Variables)
					{
						if (kv.Value is int) fc.Variables[kv.Key] = (int)kv.Value;
						else if (kv.Value is float) fc.Variables[kv.Key] = (float)kv.Value;
						else if (kv.Value is double) fc.Variables[kv.Key] = (float)(double)kv.Value;
						else if (kv.Value is bool) fc.Variables[kv.Key] = (bool)kv.Value ? 1f : 0f;
					}
				}
				float v;
				if (SpellFormula.TryEvaluate(lc.DurationFormula, fc, out v)) return Math.Max(0, (int)Math.Round(v));
				SpellLogger.Warn("Invalid lifecycle durationFormula: " + lc.DurationFormula); return theBaseTicks;
			}
			if (theBaseTicks <= 0) return theBaseTicks;
			return theBaseTicks;
		}

		private static bool ValidateLocation(SpellBoard board, SpellDefinition def, SpellCast cast)
		{
			switch (def.Targeting)
			{
				case SpellTargetingMode.None:
					cast.Aim = default(SpellAimPoint);
					return true;
				case SpellTargetingMode.Point:
				case SpellTargetingMode.PointAndEntity:
					if (!cast.Aim.Valid || !board.InBounds(cast.Aim.Row, cast.Aim.Col)) return false;
					break;
				case SpellTargetingMode.Entity:
					break;
			}
			cast.Aim = board.NormalizeAim(cast.Aim);
			if (def.CastRangeTiles >= 0 && cast.Aim.Valid)
			{
				bool anyCaster = false;
				bool inRange = false;
				for (int i = 0; i < cast.Casters.Count; i++)
				{
					SpellCaster c = cast.Casters[i];
					if (c == null) continue;
					foreach (SpellTarget t in c.Entities)
					{
						if (!t.IsValid) continue;
						anyCaster = true;
						int tr = t.Row, tc = t.Col;
						if (tr < 0 || tc < 0) { inRange = true; break; }
						double dr = tr - cast.Aim.Row, dc = tc - cast.Aim.Col;
						if (Math.Sqrt(dr * dr + dc * dc) <= def.CastRangeTiles + 0.001) { inRange = true; break; }
					}
					if (inRange) break;
				}
				if (anyCaster && !inRange) return false;
			}
			return true;
		}

		private static List<SpellTarget> ResolveInitialTargets(SpellBoard board, SpellDefinition def, SpellCast cast, SpellTargetSelector selector)
		{
			if (def.Targeting == SpellTargetingMode.None || def.Targeting == SpellTargetingMode.Point) return new List<SpellTarget>();
			List<SpellTarget> list;
			if (selector != null) list = selector.Resolve(board.BoardObject, cast);
			else if (def.Query != null) list = def.Query.Resolve(board, cast).ToList();
			else if (def.Targeting == SpellTargetingMode.Entity) list = new SelfSelector().Resolve(board.BoardObject, cast);
			else list = new List<SpellTarget>();
			List<SpellTarget> valid = new List<SpellTarget>();
			HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			for (int i = 0; i < list.Count; i++)
			{
				SpellTarget t = list[i];
				if (!t.IsValid) continue;
				string key = TargetKey(t);
				if (seen.Add(key)) valid.Add(t);
			}
			return valid;
		}
		private static string TargetKey(SpellTarget t)
		{
			switch (t.Kind)
			{
				case SpellEntityKind.Plant: return "P:" + RuntimeHelpers.GetHashCode(t.Plant.Plant);
				case SpellEntityKind.Zombie: return "Z:" + RuntimeHelpers.GetHashCode(t.Zombie.Zombie);
				case SpellEntityKind.Projectile: return "J:" + RuntimeHelpers.GetHashCode(t.Projectile.Projectile);
				case SpellEntityKind.Coin: return "C:" + (t.Coin != null ? RuntimeHelpers.GetHashCode(t.Coin) : RuntimeHelpers.GetHashCode(t.VanillaItem));
				case SpellEntityKind.GridItem: return "G:" + (t.GridItem != null ? RuntimeHelpers.GetHashCode(t.GridItem) : RuntimeHelpers.GetHashCode(t.VanillaItem));
				case SpellEntityKind.LawnMower: return "M:" + RuntimeHelpers.GetHashCode(t.VanillaItem);
				default: return "?";
			}
		}

		/// <summary>主入口。theSelector 为 null 时使用 Definition.Query（无 Query 时 Entity=Self、其余空）。</summary>
		public static bool Cast(object theBoard, SpellDefinition theDef, SpellCaster theCaster, SpellAimPoint theAim, SpellTargetSelector theSelector = null)
		{
			SpellCast ignored;
			return TryCast(theBoard, theDef, theCaster, theAim, theSelector, out ignored);
		}

		internal static void RefundPaidCost(object boardObject, SpellDefinition theDef, SpellCast cast, bool costWaived)
		{
			if (costWaived || cast == null || !cast.Paid || cast.Refunded) return;
			SpellCost receipt = cast.PaidCost ?? theDef?.Cost;
			if (receipt == null) return;
			cast.Refunded = true; // 在进入第三方退款回调前先消费凭证。
			try { receipt.Refund(boardObject, cast); }
			catch (Exception ex) { SpellLogger.Warn("RefundPaidCost exception: " + ex.Message); }
		}

		public static bool TryCast(object theBoard, SpellDefinition theDef, SpellCaster theCaster, SpellAimPoint theAim, SpellTargetSelector theSelector, out SpellCast theCast)
		{
			return TryCast(theBoard, theDef, theCaster, theAim, theSelector, out theCast, null);
		}

		/// <summary>与 6 参 TryCast 相同，但允许在施法管线启动前预置 cast.Variables（数值/布尔变量可直接被 DamageFormula/DurationFormula 等公式读取）。</summary>
		public static bool TryCast(object theBoard, SpellDefinition theDef, SpellCaster theCaster, SpellAimPoint theAim, SpellTargetSelector theSelector, out SpellCast theCast, Dictionary<string, object> theInitialVariables)
		{
			theCast = null;
			object boardObject = theBoard ?? ModDebugApi.CurrentBoard;
			if (boardObject == null || theDef == null || !theDef.IsActive || string.IsNullOrEmpty(theDef.Id) || theDef.Effect == null) return false;
			if (tDepth > 8) { SpellLogger.Warn("SpellSystem recursion guard: cast depth > 8 for " + theDef.Id); return false; }
			BoardRuntime rt = GetRuntime(boardObject, true);
			SpellBoard board = new SpellBoard(boardObject);
			SpellCast cast = new SpellCast();
			if (theInitialVariables != null)
			{
				foreach (KeyValuePair<string, object> kv in theInitialVariables)
					if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null) cast.Variables[kv.Key] = kv.Value;
			}
			cast.RuntimeId = rt.NextId++;
			cast.Definition = theDef; cast.BoardObject = boardObject;
			cast.Aim = board.NormalizeAim(theAim);
			cast.State = SpellCastState.Charging;
			if (theCaster != null) cast.Casters.Add(theCaster);
			cast.Binding = theDef.Lifecycle != null ? theDef.Lifecycle.Binding : SpellBinding.Location;
			cast.StartedTick = rt.CurrentTick;
			cast.RemainingTicks = 0;
			SpellContext ctx = MakeContext(rt, cast);
			tDepth++;
			try
			{
				// 解锁由上层卡组/进度处理；这里做冷却与位置校验。
				if (GetCooldownRemaining(boardObject, theDef.Id) > 0) return false;
				EnsureChargeBank(boardObject, theDef);
				if (!ValidateLocation(board, theDef, cast)) return false;
				SpellPipelineContext pipe = new SpellPipelineContext { Board = board, Cast = cast, Runtime = rt };
				if (!SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.PreCast, pipe)) return false;
				if (pipe.Canceled) return false;
				// 阶段顺序与枚举/文档一致：PreCast → Pay → ResolveTarget → ValidateEffect → Apply → PostCast。
				// 两阶段消耗：先纯校验，再扣除；任何后续失败通过 RefundPaidCost 回滚。
				SpellCost cost = theDef.Cost;
				// 代码法术（Spell.CostManagedBySideEffect）：费用在 SideEffect 内通过 ctx.PayCost 处理，框架不提前扣除，只运行 Pay 拦截器并传递豁免标记。
				bool costInSideEffect = theDef.CostManagedBySideEffect;
				bool canAfford = costInSideEffect || cost == null || cost.CanAfford(boardObject, cast);
				pipe.CostWaived = false;
				if (!SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.Pay, pipe)) return false;
				if (pipe.Canceled) { RaiseCastCompleted(cast, false, pipe.CancelReason ?? "interceptor", true); return false; }
				if (!canAfford && !pipe.CostWaived) { RaiseCastCompleted(cast, false, "cannot-afford", true); return false; }
				if (costInSideEffect)
				{
					cast.Variables["__code_cost_waived"] = pipe.CostWaived;
					cast.Paid = false; pipe.Paid = false;
				}
				else
				{
					if (cost != null && !pipe.CostWaived)
					{
						bool paid = false;
						try { paid = cost.TryPay(boardObject, cast); } catch (Exception ex) { SpellLogger.Warn("Cost.TryPay exception: " + ex.Message); }
						if (!paid) { RaiseCastCompleted(cast, false, "pay-failed", true); return false; }
						cast.PaidCost = cost;
					}
					cast.Paid = pipe.Paid = !pipe.CostWaived;
				}
				SpellCastEventArgs started = new SpellCastEventArgs { Cast = cast, Board = boardObject };
				RaiseStarted(started);
				if (started.Canceled) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); RaiseCastCompleted(cast, false, started.Reason ?? "canceled", true); return false; }
				// 目标解析
				List<SpellTarget> targets = ResolveInitialTargets(board, theDef, cast, theSelector);
				cast.Targets = targets;
				if (!SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.ResolveTarget, pipe)) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); return false; }
				if (pipe.Canceled) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); RaiseCastCompleted(cast, false, pipe.CancelReason ?? "interceptor", true); return false; }
				cast.Targets = cast.Targets.Where(t => t.IsValid).ToList();
				if ((theDef.Targeting == SpellTargetingMode.Entity || theDef.Targeting == SpellTargetingMode.PointAndEntity) && cast.Targets.Count == 0 && !pipe.SkipTargetValidation) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); RaiseCastCompleted(cast, false, "no-targets", true); return false; }
				// 效果校验
				bool valid = false;
				try { valid = theDef.Effect.Validate(ctx); } catch (Exception ex) { SpellLogger.Warn("Effect.Validate exception: " + ex.Message); }
				if (!valid) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); RaiseCastCompleted(cast, false, "validate-failed", true); return false; }
				if (!SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.ValidateEffect, pipe)) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); return false; }
				if (pipe.Canceled) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); RaiseCastCompleted(cast, false, pipe.CancelReason ?? "interceptor", true); return false; }
				if (!SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.Apply, pipe) || pipe.Canceled)
				{
					RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived);
					cast.State = SpellCastState.Interrupted; cast.Completed = true;
					RaiseCastCompleted(cast, false, pipe.CancelReason ?? "interceptor-apply", false);
					return false;
				}
				if (!theDef.IsActive) { RefundPaidCost(boardObject, theDef, cast, pipe.CostWaived); return false; }
				int now = rt.CurrentTick;
				SpellLifecycle lc = theDef.Lifecycle ?? new SpellLifecycle();
				int effectiveDuration = EffectiveDuration(ctx, lc, lc.DurationTicks);
				SpellLifecycleMode mode = lc.Mode;
				bool startedOk = true;
				// 以 CastTimeTicks 显式声明的法术即使 Lifecycle.Mode 未改也视为吟唱。
				if (mode == SpellLifecycleMode.Instant && theDef.CastTimeTicks > 0) mode = SpellLifecycleMode.CastTime;
				lock (sGate) rt.Casts.Add(cast);
				switch (mode)
				{
					case SpellLifecycleMode.Instant:
					{
						startedOk = ApplyEffectWithEvent(rt, ctx, theDef.Effect);
						if (!startedOk) break;
						cast.TriggerCount = 1;
						FinishCast(rt, cast, SpellCastState.Expired, true, string.Empty);
						break;
					}
					case SpellLifecycleMode.CastTime:
					{
						int charge = Math.Max(1, theDef.CastTimeTicks > 0 ? theDef.CastTimeTicks : Math.Max(1, lc.DelayedTicks > 0 ? lc.DelayedTicks : lc.DurationTicks));
						cast.State = SpellCastState.Charging; cast.RemainingTicks = charge;
						cast.ExpiresAtTick = now + charge;
						cast.NextChannelAtTick = now + Math.Max(1, lc.ChannelIntervalTicks);
						try { theDef.Effect.OnChargeStart(ctx); } catch (Exception ex) { SpellLogger.Warn("OnChargeStart exception: " + ex.Message); }
						break;
					}
					case SpellLifecycleMode.Channelled:
					{
						int charge = Math.Max(0, theDef.CastTimeTicks > 0 ? theDef.CastTimeTicks : lc.DelayedTicks);
						cast.State = SpellCastState.Charging; cast.RemainingTicks = charge;
						cast.ExpiresAtTick = now + charge;
						cast.NextChannelAtTick = now + Math.Max(1, lc.ChannelIntervalTicks);
						try { theDef.Effect.OnChargeStart(ctx); } catch (Exception ex) { SpellLogger.Warn("OnChargeStart exception: " + ex.Message); }
						break;
					}
					case SpellLifecycleMode.Delayed:
					{
						cast.State = SpellCastState.Active;
						cast.PendingApplyAtTick = now + Math.Max(0, lc.DelayedTicks);
						cast.ExpiresAtTick = effectiveDuration > 0 ? cast.PendingApplyAtTick + effectiveDuration : 0;
						cast.RemainingTicks = effectiveDuration;
						break;
					}
					case SpellLifecycleMode.Projectile:
					{
						cast.State = SpellCastState.Active;
						float sx = cast.Aim.X, sy = cast.Aim.Y;
						for (int i = 0; i < cast.Casters.Count; i++)
						{
							SpellCaster c = cast.Casters[i]; if (c == null) continue;
							foreach (SpellTarget t in c.Entities) if (t.IsValid) { sx = t.X; sy = t.Y; break; }
							if (sx != cast.Aim.X || sy != cast.Aim.Y) break;
						}
						cast.ProjectileX = sx; cast.ProjectileY = sy;
						float tx = cast.Aim.Valid ? cast.Aim.X : 0f, ty = cast.Aim.Valid ? cast.Aim.Y : 0f;
						float dx = tx - sx, dy = ty - sy; float len = (float)Math.Sqrt(dx * dx + dy * dy);
						// 配置速度为设计像素/tick；ProjectileX/Y 使用逻辑虚拟屏坐标，因此按 Constants.S 缩放。
						float speed = ModNativeWorldApi.DesignToScreenLength(boardObject, lc.ProjectileSpeed > 0f ? lc.ProjectileSpeed : 14f);
						if (len > 0.001f) { cast.ProjectileVelocityX = dx / len * speed; cast.ProjectileVelocityY = dy / len * speed; }
						cast.ProjectileStarted = true;
						cast.RemainingTicks = effectiveDuration > 0 ? effectiveDuration : DefaultProjectileLifetimeTicks;
						cast.ExpiresAtTick = now + cast.RemainingTicks;
						break;
					}
					case SpellLifecycleMode.Charged:
					{
						cast.State = SpellCastState.Dormant;
						int max = lc.MaxCharges > 0 ? lc.MaxCharges : 3;
				max = Math.Max(1, max);
						bool release = false;
						lock (sGate)
						{
							List<SpellCast> bank;
							if (!rt.Charged.TryGetValue(theDef.Id, out bank)) { bank = new List<SpellCast>(); rt.Charged[theDef.Id] = bank; }
							bank.Add(cast);
							release = bank.Count >= max;
						}
						if (release)
						{
							ReleaseCharged(boardObject, theDef.Id);
							startedOk = !cast.Interrupted;
						}
						break;
					}
					case SpellLifecycleMode.Triggered:
						cast.State = SpellCastState.Dormant; cast.NextTickAtTick = -1;
						try { theDef.Effect.OnChargeStart(ctx); } catch (Exception ex) { SpellLogger.Warn("Triggered arm OnChargeStart exception: " + ex.Message); }
						break;
					case SpellLifecycleMode.Repeating:
					case SpellLifecycleMode.Duration:
					case SpellLifecycleMode.Permanent:
					default:
					{
						cast.State = SpellCastState.Active;
						int duration = effectiveDuration > 0 ? effectiveDuration : (mode == SpellLifecycleMode.Duration ? 1 : 0);
						cast.RemainingTicks = duration;
						cast.ExpiresAtTick = duration > 0 ? now + duration : 0;
						int interval = lc.TickIntervalTicks > 0 ? lc.TickIntervalTicks : (mode == SpellLifecycleMode.Repeating ? 50 : (duration > 0 && lc.TickIntervalTicks > 0 ? lc.TickIntervalTicks : 0));
						if (mode == SpellLifecycleMode.Repeating && lc.TickIntervalTicks <= 0) interval = 50;
						cast.NextTickAtTick = interval > 0 ? now + interval : -1;
						if (mode == SpellLifecycleMode.Repeating) cast.NextTickAtTick = now + Math.Max(1, lc.TickIntervalTicks > 0 ? lc.TickIntervalTicks : 50);
						cast.TriggerCount = 1; // Apply 视为首次生效
						startedOk = ApplyEffectWithEvent(rt, ctx, theDef.Effect);
						if (!startedOk) break;
						if (mode == SpellLifecycleMode.Repeating && lc.Repeats > 0 && cast.TriggerCount >= lc.Repeats)
							FinishCast(rt, cast, SpellCastState.Expired, true, string.Empty, true);
						break;
					}
				}
				// 进入冷却（成功启动后）
				if (!theDef.IsActive) startedOk = false;
				if (startedOk && (cast.IsLive || cast.State == SpellCastState.Expired))
				{
					int cd = AdjustedCooldown(theDef, cast);
					if (cd > 0) StartCastCooldown(boardObject, theDef.Id, cd, cast);
				}
				if (startedOk) SpellInterceptorPipeline.Dispatch(SpellInterceptorStage.PostCast, pipe);
				theCast = cast;
				return startedOk;
			}
			catch (Exception ex)
			{
				SpellLogger.Warn("SpellSystem.Cast exception for " + theDef.Id + ": " + ex);
				// 异常路径同样执行清理钩子，避免事件/状态订阅泄漏（与正常打断/移除对称）。
				try { if (theDef.Effect != null) theDef.Effect.OnInterrupt(ctx); } catch (Exception hookEx) { SpellLogger.Warn("OnInterrupt cleanup exception: " + hookEx.Message); }
				try { if (theDef.Effect != null) theDef.Effect.OnRemove(ctx); } catch (Exception hookEx) { SpellLogger.Warn("OnRemove cleanup exception: " + hookEx.Message); }
				RefundPaidCost(boardObject, theDef, cast, false);
				cast.State = SpellCastState.Interrupted; cast.Completed = true;
				lock (sGate) rt.Casts.Remove(cast);
				return false;
			}
			finally { tDepth--; }
		}

		private static bool ApplyEffectWithEvent(BoardRuntime rt, SpellContext ctx, SpellEffect effect)
		{
			if (effect == null) return true;
			SpellCast cast = ctx.Cast;
			string failure = null;
			try { effect.Apply(ctx); }
			catch (Exception ex) { failure = "apply-exception"; SpellLogger.Warn("Spell effect Apply exception (" + cast.Definition.Id + "): " + ex); }
			if (cast.Definition.CostManagedBySideEffect && cast.Variables.TryGetValue("__side_effect_failed", out object reason))
				failure = reason as string ?? "side-effect-failed";
			if (failure == null)
			{
				RaiseEffectApplied(cast, effect, rt.BoardObject);
				return true;
			}
			// 所有生命周期共用失败出口。先停止调度，再清理钩子、退费，只发送一次失败完成事件。
			if (cast.Completed) return false;
			cast.InterruptReason = failure;
			cast.State = SpellCastState.Interrupted;
			cast.Interrupted = true;
			lock (sGate)
			{
				rt.Pending.RemoveAll(p => p?.Context?.Cast == cast);
				// 延迟/吟唱可能已在启动时进入冷却，不影响此后同名法术的新冷却。
				RefundCooldown(rt.BoardObject, cast.Definition.Id, cast);
			}
			try { effect.OnInterrupt(ctx); } catch (Exception ex) { SpellLogger.Warn("Failed apply cleanup exception: " + ex.Message); }
			bool waived = cast.Variables.TryGetValue("__code_cost_waived", out object w) && w is bool flag && flag;
			RefundPaidCost(rt.BoardObject, cast.Definition, cast, waived);
			FinishCast(rt, cast, SpellCastState.Interrupted, false, failure);
			return false;
		}

		/// <summary>终止并移除：Expired 自然结束，调用 OnExpire；Removed 外部清除；Interrupted 打断并退款。</summary>
		private static void FinishCast(BoardRuntime rt, SpellCast cast, SpellCastState state, bool success, string reason, bool callOnExpire = false)
		{
			if (cast == null) return;
			if (cast.Completed) { lock (sGate) rt.Casts.Remove(cast); return; }
			SpellContext ctx = MakeContext(rt, cast);
			if (state == SpellCastState.Expired && callOnExpire)
			{
				try { cast.Definition.Effect.OnExpire(ctx); } catch (Exception ex) { SpellLogger.Warn("OnExpire exception: " + ex.Message); }
			}
			cast.State = state; cast.RemainingTicks = 0; cast.Completed = true;
			if (!string.IsNullOrEmpty(reason)) cast.InterruptReason = reason;
			lock (sGate)
			{
				rt.Casts.Remove(cast);
				List<SpellCast> bank;
				if (cast.Definition != null && rt.Charged.TryGetValue(cast.Definition.Id, out bank) && bank != null) bank.Remove(cast);
				if (success) AddCodeAfterglowLocked(rt, cast);
			}
			RaiseCastCompleted(cast, success, reason ?? string.Empty, false);
		}
		private static void AddCodeAfterglowLocked(BoardRuntime rt, SpellCast cast)
		{
			if (rt == null || cast == null || cast.Definition == null || cast.Definition.CodeSpell == null || cast.Definition.CastRenderDurationTicks <= 0) return;
			float fx, fy; ResolveCastFocus(cast, out fx, out fy);
			rt.CodeVisuals.Add(new CodeCastVisual { Definition = cast.Definition, Cast = cast, Aim = cast.Aim, StartedTick = cast.StartedTick, EndsTick = rt.CurrentTick + cast.Definition.CastRenderDurationTicks, X = fx, Y = fy });
		}

		private static void ResolveCastFocus(SpellCast cast, out float x, out float y)
		{
			x = 0f; y = 0f; if (cast == null) return;
			if (cast.Aim.Valid) { x = cast.Aim.X; y = cast.Aim.Y; return; }
			if (cast.Targets != null) for (int i = 0; i < cast.Targets.Count; i++) { SpellTarget t = cast.Targets[i]; if (t.IsValid) { x = t.X; y = t.Y; return; } }
			if (cast.Casters != null) for (int i = 0; i < cast.Casters.Count; i++)
			{
				SpellCaster c = cast.Casters[i]; if (c == null) continue;
				foreach (SpellTarget t in c.Entities) if (t.IsValid) { x = t.X; y = t.Y; return; }
			}
			if (cast.ProjectileStarted) { x = cast.ProjectileX; y = cast.ProjectileY; }
		}

		/// <summary>
		/// 代码法术（Spell 子类）的世界内释放渲染：活跃施法每帧调用 RenderCast；瞬间/已结束施法在余辉期内继续调用（IsAfterglow=true）。
		/// 由 MagicUI.DrawWorldFx 每帧调用；异常隔离。
		/// </summary>
		public static void RenderCodeSpells(object theBoard, ModDrawContext draw)
		{
			if (TryGetRenderFrame(theBoard, out var frame, false)) RenderCodeFrame(frame, draw);
		}

		// 本次绘制共享一份快照，避免重复遍历活动施法。外部渲染回调始终在锁外执行。
		internal readonly struct RenderFrame
		{
			internal readonly BoardRuntime Runtime;
			internal readonly int Tick;
			internal readonly SpellCast[] Casts;
			internal readonly SpellVisual[] Visuals;
			internal readonly CodeCastVisual[] CodeVisuals;

			internal RenderFrame(BoardRuntime runtime, bool includeWorld)
			{
				Runtime = runtime;
				Tick = runtime.CurrentTick;
				Casts = runtime.Casts.ToArray();
				Visuals = includeWorld ? runtime.Visuals.ToArray() : Array.Empty<SpellVisual>();
				CodeVisuals = runtime.CodeVisuals.ToArray();
			}
		}

		internal static bool TryGetRenderFrame(object board, out RenderFrame frame, bool includeWorld = true)
		{
			frame = default;
			if (board == null) return false;
			lock (sGate)
			{
				if (!sRuntimes.TryGetValue(board, out var rt) ||
					(rt.Casts.Count == 0 && rt.CodeVisuals.Count == 0 && (!includeWorld || rt.Visuals.Count == 0))) return false;
				frame = new RenderFrame(rt, includeWorld);
				return true;
			}
		}

		internal static void RenderCodeFrame(in RenderFrame frame, ModDrawContext draw)
		{
			int now = frame.Tick;
			var rt = frame.Runtime;
			foreach (var cast in frame.Casts)
				if (cast?.Definition?.CodeSpell != null && !cast.Completed)
					RenderOneCodeCast(rt, cast.Definition, cast, draw, now, false, default, 0f, 0f);
			foreach (CodeCastVisual v in frame.CodeVisuals)
			{
				if (v?.Definition?.CodeSpell == null || v.EndsTick <= now) continue;
				if (v.Cast != null && !v.Cast.Completed) continue; // 活跃中已由 casts 路径绘制，避免重复
				RenderOneCodeCast(rt, v.Definition, v.Cast, draw, now, true, v.Aim, v.X, v.Y);
			}
		}
		private static void RenderOneCodeCast(BoardRuntime rt, SpellDefinition def, SpellCast cast, ModDrawContext draw, int now, bool afterglow, SpellAimPoint afterAim, float fx, float fy)
		{
			if (def == null || !def.IsActive || def.CodeSpell == null || cast == null) return;
			try
			{
				float x = fx, y = fy;
				if (!afterglow) ResolveCastFocus(cast, out x, out y);
				SpellCastRenderContext rc = new SpellCastRenderContext
				{
					Spell = def.CodeSpell, Definition = def, Cast = cast, Board = new SpellBoard(rt.BoardObject), Draw = draw,
					Aim = afterglow && afterAim.Valid ? afterAim : cast.Aim, CurrentTick = now, StartedTick = cast.StartedTick,
					AgeTicks = Math.Max(0, now - cast.StartedTick), RemainingTicks = afterglow ? 0 : cast.RemainingTicks, TriggerCount = cast.TriggerCount,
					X = x, Y = y, IsActive = !afterglow, IsAfterglow = afterglow,
					IsCharging = !afterglow && cast.State == SpellCastState.Charging,
					IsDelayed = !afterglow && cast.PendingApplyAtTick >= 0,
					IsProjectile = !afterglow && cast.ProjectileStarted
				};
				SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
				if (school != null) rc.Accent = school.Accent;
				def.CodeSpell.RenderCast(rc);
			}
			catch (Exception ex) { SpellLogger.Warn("Spell.RenderCast exception (" + (def.Id ?? "?") + "): " + ex.Message); }
			finally { }
		}

		private static void ExpireOrRemove(BoardRuntime rt, SpellCast cast, SpellCastState state)
		{
			if (cast == null || cast.Completed) return;
			SpellContext ctx = MakeContext(rt, cast);
			if (state == SpellCastState.Interrupted)
			{
				try { cast.Definition.Effect.OnInterrupt(ctx); } catch (Exception ex) { SpellLogger.Warn("OnInterrupt exception: " + ex.Message); }
				RefundPaidCost(rt.BoardObject, cast.Definition, cast, false);
				cast.State = state; cast.Completed = true; cast.Interrupted = true; cast.RemainingTicks = 0;
			}
			else if (state == SpellCastState.Removed)
			{
				try { cast.Definition.Effect.OnRemove(ctx); } catch (Exception ex) { SpellLogger.Warn("OnRemove exception: " + ex.Message); }
				cast.State = state; cast.Completed = true; cast.RemainingTicks = 0;
			}
			else
			{
				try { cast.Definition.Effect.OnExpire(ctx); } catch (Exception ex) { SpellLogger.Warn("OnExpire exception: " + ex.Message); }
				cast.State = SpellCastState.Expired; cast.Completed = true; cast.RemainingTicks = 0;
			}
			lock (sGate)
			{
				rt.Casts.Remove(cast);
				List<SpellCast> bank;
				if (cast.Definition != null && rt.Charged.TryGetValue(cast.Definition.Id, out bank) && bank != null) bank.Remove(cast);
				if (state == SpellCastState.Expired) AddCodeAfterglowLocked(rt, cast);
			}
			RaiseCastCompleted(cast, state == SpellCastState.Expired, cast.InterruptReason ?? string.Empty, false);
		}

		/// <summary>打断读条/引导/持续法术：遵循 Effect.CanInterrupt；触发 OnInterrupt 并 Refund 已付消耗。</summary>
		public static bool InterruptCast(object theBoard, SpellCast theCast, string theReason = "interrupted")
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || theCast == null || !theCast.IsLive) return false;
			SpellContext ctx = MakeContext(rt, theCast);
			bool can = true;
			try { can = theCast.Definition.Effect.CanInterrupt(ctx); } catch { can = false; }
			if (!can) return false;
			theCast.InterruptReason = theReason;
			ExpireOrRemove(rt, theCast, SpellCastState.Interrupted);
			return true;
		}

		/// <summary>移除（驱散/摧毁/关卡结束）：触发 OnRemove，不退款。</summary>
		public static bool RemoveCast(object theBoard, SpellCast theCast, string theReason = "removed")
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || theCast == null || !theCast.IsLive) return false;
			theCast.InterruptReason = theReason;
			ExpireOrRemove(rt, theCast, SpellCastState.Removed);
			return true;
		}

		public static int Dispel(object theBoard, Func<SpellCast, bool> thePredicate)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null) return 0;
			SpellCast[] snapshot;
			lock (sGate) snapshot = rt.Casts.ToArray();
			int n = 0;
			for (int i = 0; i < snapshot.Length; i++)
			{
				SpellCast c = snapshot[i];
				if (c == null || c.Completed) continue;
				bool match = false;
				try { match = thePredicate == null || thePredicate(c); } catch { match = false; }
				if (match && RemoveCast(theBoard, c, "dispelled")) n++;
			}
			return n;
		}

		/// <summary>延迟组合效果入队（按逻辑 tick 到期执行；当前 Cast 的 ctx 保留）。</summary>
		public static void ScheduleEffect(SpellContext ctx, int delayTicks, SpellEffect effect)
		{
			if (ctx == null || effect == null || ctx.Cast?.Definition?.IsActive == false) return;
			BoardRuntime rt = ctx.Runtime ?? GetRuntime(ctx.Board != null ? ctx.Board.BoardObject : null, true);
			if (rt == null) return;
			PendingSpellEffect p = new PendingSpellEffect { Id = rt.NextId++, DueTick = rt.CurrentTick + Math.Max(0, delayTicks), Context = ctx, Effect = effect };
			lock (sGate) rt.Pending.Add(p);
		}

		private static bool MatchesTrigger(SpellCast cast, string eventName)
		{
			if (cast == null || cast.State != SpellCastState.Dormant || cast.Completed || cast.Definition?.IsActive != true) return false;
			var lifecycle = cast.Definition.Lifecycle;
			return lifecycle?.Mode == SpellLifecycleMode.Triggered && string.Equals(lifecycle.TriggerEvent, eventName, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>事件驱动触发投递：唤醒休眠且 TriggerEvent 匹配的法术，调用 OnFire。</summary>
		public static int NotifyTrigger(object theBoard, string theEventName, object thePayload = null)
		{
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null || string.IsNullOrEmpty(theEventName) || tTriggerDepth >= MaxTriggerDepth) return 0;
			if (tTriggerDepth == 0) tTriggerAttemptsLeft = MaxTriggerAttemptsPerChain;
			if (tTriggerAttemptsLeft <= 0) return 0;
			tTriggerDepth++;
			try
			{
				SpellCast[] snapshot;
				lock (sGate)
				{
					int first = 0;
					while (first < rt.Casts.Count && !MatchesTrigger(rt.Casts[first], theEventName)) first++;
					if (first == rt.Casts.Count) return 0;
					snapshot = rt.Casts.ToArray();
				}
				int fired = 0;
				for (int i = 0; i < snapshot.Length && tTriggerAttemptsLeft > 0; i++)
				{
					SpellCast c = snapshot[i];
					if (!MatchesTrigger(c, theEventName)) continue;
					if (FireDormant(rt, c, thePayload)) fired++;
				}
				return fired;
			}
			finally { tTriggerDepth--; }
		}

		private static bool FireDormant(BoardRuntime rt, SpellCast cast, object payload)
		{
			SpellLifecycle lc = cast.Definition.Lifecycle ?? new SpellLifecycle();
			if (cast.TriggerInProgress || (lc.Repeats > 0 && cast.TriggerCount >= lc.Repeats)) return false;
			if (tTriggerDepth > 0) tTriggerAttemptsLeft--;
			cast.TriggerInProgress = true;
			try
			{
				SpellContext ctx = MakeContext(rt, cast);
				if (lc.TriggerWhen != null)
				{
					bool pass = false;
					try { pass = lc.TriggerWhen(ctx); } catch (Exception ex) { SpellLogger.Warn("TriggerWhen exception: " + ex.Message); }
					if (!pass || cast.Completed) return false;
				}
				cast.TriggerCount++;
				try { cast.Definition.Effect.OnFire(ctx, payload); }
				catch (Exception ex) { SpellLogger.Warn("OnFire exception: " + ex.Message); }
				if (lc.Repeats > 0 && cast.TriggerCount >= lc.Repeats) ExpireOrRemove(rt, cast, SpellCastState.Expired);
				return true;
			}
			finally { cast.TriggerInProgress = false; }
		}

		// 每帧重新指向当前碰撞箱中心。飞行线段不越过中心，故线段到轴对齐碰撞箱
		// 的最短距离必在终点取得，包含高速弹体在单帧中穿过整个目标的情况。
		private static bool MoveProjectile(BoardRuntime rt, SpellCast cast, SpellLifecycle lc, ModVisualBounds target)
		{
			float tx = target.IsValid ? target.CenterX : cast.Aim.X;
			float ty = target.IsValid ? target.CenterY : cast.Aim.Y;
			float dx = tx - cast.ProjectileX, dy = ty - cast.ProjectileY;
			float distance = (float)Math.Sqrt(dx * dx + dy * dy);
			float speed = ModNativeWorldApi.DesignToScreenLength(rt.BoardObject, lc.ProjectileSpeed > 0f ? lc.ProjectileSpeed : 14f);
			float radius = ModNativeWorldApi.DesignToScreenLength(rt.BoardObject, lc.ProjectileHitRadius > 0f ? lc.ProjectileHitRadius : 28f);
			float fraction = distance <= speed || distance <= 0.001f ? 1f : speed / distance;
			cast.ProjectileVelocityX = dx * fraction;
			cast.ProjectileVelocityY = dy * fraction;
			cast.ProjectileX += cast.ProjectileVelocityX;
			cast.ProjectileY += cast.ProjectileVelocityY;
			return target.IsValid ? target.DistanceTo(cast.ProjectileX, cast.ProjectileY) <= radius
				: !cast.Aim.Valid || distance <= speed + radius;
		}

		// ================= tick 管线 =================
		/// <summary>推进棋盘上的法术（逻辑 tick）。游戏侧从 ModEvents.UpdateFrame 转调；测试/脚本可直接调用。</summary>
		public static int Tick(object theBoard, int theTick)
		{
			if (theBoard == null) return 0;
			// 始终建立/推进当前棋盘时钟：首帧即使尚未施法也记录逻辑帧，之后首次 Cast 的冷却/延迟才会以正确时间起算。
			BoardRuntime rt = GetRuntime(theBoard, true);
			rt.CurrentTick = theTick;
			// 自动施法/AI 策略也是 tick 管线中的项，先于效果推进结算；它们内部走完整 Cast。
			SpellAutoCastApi.Tick(theBoard, theTick);
			SpellPolicyRuntime.Tick(theBoard, theTick);
			rt = GetRuntime(theBoard, false);
			if (rt == null) return 0;
			rt.CurrentTick = theTick;
			int actions = 0;
			// 1) 延迟/队列效果
			for (int guard = 0; guard < 512; guard++)
			{
				PendingSpellEffect due = null;
				lock (sGate)
				{
					for (int i = 0; i < rt.Pending.Count; i++) if (rt.Pending[i] != null && rt.Pending[i].DueTick <= theTick && (due == null || rt.Pending[i].DueTick < due.DueTick || (rt.Pending[i].DueTick == due.DueTick && rt.Pending[i].Id < due.Id))) due = rt.Pending[i];
					if (due != null) rt.Pending.Remove(due);
				}
				if (due == null) break;
				if (due.Context?.Cast?.Definition?.IsActive == false) continue;
				actions++;
				try { due.Effect.Apply(due.Context); } catch (Exception ex) { SpellLogger.Warn("Pending effect Apply exception: " + ex.Message); }
				RaiseEffectApplied(due.Context.Cast, due.Effect, rt.BoardObject);
			}
			// 2) 活跃/吟唱/休眠法术快照推进
			SpellCast[] snapshot;
			lock (sGate)
			{
				// 空载零分配快路径：手动统计存活条目，避免每 tick 为 LINQ 迭代器/空结果分配。
				int liveCount = 0;
				for (int ci = 0; ci < rt.Casts.Count; ci++) { SpellCast cc = rt.Casts[ci]; if (cc != null && !cc.Completed) liveCount++; }
				if (liveCount == 0) snapshot = Array.Empty<SpellCast>();
				else
				{
					snapshot = new SpellCast[liveCount];
					int write = 0;
					for (int ci = 0; ci < rt.Casts.Count; ci++) { SpellCast cc = rt.Casts[ci]; if (cc != null && !cc.Completed) snapshot[write++] = cc; }
				}
				if (rt.Visuals.Count != 0) rt.Visuals.RemoveAll(v => v == null || v.ExpiresAtTick <= theTick);
				if (rt.CodeVisuals.Count != 0) rt.CodeVisuals.RemoveAll(v => v == null || v.EndsTick <= theTick);
			}
			for (int i = 0; i < snapshot.Length; i++)
			{
				SpellCast cast = snapshot[i];
				if (cast.Completed) continue;
				if (cast.Definition == null || cast.Definition.Effect == null || !cast.Definition.IsActive)
				{
					if (cast.Definition != null && cast.Definition.Effect != null) { try { cast.Definition.Effect.OnRemove(MakeContext(rt, cast)); } catch { } }
					cast.State = SpellCastState.Removed; cast.Completed = true; lock (sGate) rt.Casts.Remove(cast); continue;
				}
				try
				{
					SpellContext ctx = MakeContext(rt, cast);
					SpellLifecycle lc = cast.Definition.Lifecycle ?? new SpellLifecycle();
					SpellLifecycleMode mode = lc.Mode;
					if (mode == SpellLifecycleMode.Instant && cast.Definition.CastTimeTicks > 0) mode = SpellLifecycleMode.CastTime;
					// 归属轴清理
					if (mode == SpellLifecycleMode.Charged)
					{
						if (cast.State == SpellCastState.Dormant) continue; // 等待满溢/手动释放
					}
					if (cast.Casters.Count > 0 && (cast.Binding == SpellBinding.Caster || cast.State == SpellCastState.Charging))
					{
						bool anyAlive = cast.Casters.Any(c => c != null && c.IsAlive);
						if (!anyAlive)
						{
							if (cast.State == SpellCastState.Charging) { InterruptCast(rt.BoardObject, cast, "caster-dead"); actions++; }
							else { ExpireOrRemove(rt, cast, SpellCastState.Removed); actions++; }
							continue;
						}
					}
					if (mode != SpellLifecycleMode.Projectile && cast.Binding == SpellBinding.Target && cast.Targets.Count > 0 && !cast.Targets.Any(t => t.IsValid))
					{
						ExpireOrRemove(rt, cast, SpellCastState.Expired); actions++; continue;
					}
					if (cast.State == SpellCastState.Charging)
					{
						if (cast.Aim.Valid) cast.Aim = ctx.Board.NormalizeAim(cast.Aim);
						if (mode == SpellLifecycleMode.Channelled)
						{
							if (theTick >= cast.NextChannelAtTick)
							{
								cast.NextChannelAtTick = theTick + Math.Max(1, lc.ChannelIntervalTicks);
								try { cast.Definition.Effect.OnChannelTick(ctx); } catch (Exception ex) { SpellLogger.Warn("OnChannelTick exception: " + ex.Message); }
								actions++;
							}
							if (!string.IsNullOrEmpty(lc.UpkeepResourceId) && lc.UpkeepAmount > 0)
							{
								cast.ChannelPaidTicks++;
								if (!ResourceRegistry.TrySpend(rt.BoardObject, lc.UpkeepResourceId, lc.UpkeepAmount))
								{
									InterruptCast(rt.BoardObject, cast, "upkeep-unpaid"); actions++; continue;
								}
							}
						}
						cast.RemainingTicks = Math.Max(0, cast.ExpiresAtTick - theTick);
						if (theTick >= cast.ExpiresAtTick)
						{
							cast.State = SpellCastState.Active;
							if (mode == SpellLifecycleMode.Channelled)
							{
								int duration = EffectiveDuration(ctx, lc, lc.DurationTicks);
								cast.RemainingTicks = duration;
								cast.ExpiresAtTick = duration > 0 ? theTick + duration : 0;
								int interval = lc.TickIntervalTicks > 0 ? lc.TickIntervalTicks : 0;
								cast.NextTickAtTick = interval > 0 ? theTick + interval : -1;
								cast.TriggerCount = 1;
								ApplyEffectWithEvent(rt, ctx, cast.Definition.Effect);
								actions++;
							}
							else
							{
								bool ok = ApplyEffectWithEvent(rt, ctx, cast.Definition.Effect);
								actions++;
								if (ok) FinishCast(rt, cast, SpellCastState.Expired, true, string.Empty);
							}
						}
						continue;
					}
					if (cast.State == SpellCastState.Dormant)
					{
						if (mode == SpellLifecycleMode.Triggered)
						{
							if (lc.DurationTicks > 0 && theTick >= cast.StartedTick + EffectiveDuration(ctx, lc, lc.DurationTicks))
							{
								ExpireOrRemove(rt, cast, SpellCastState.Expired); actions++; continue;
							}
							// 无事件名时由轮询触发（TriggerWhen 为空=每个 tick，非空=条件成立时）。
							if (string.IsNullOrEmpty(lc.TriggerEvent))
							{
								if (FireDormant(rt, cast, null)) actions++;
							}
						}
						continue;
					}
					if (cast.State != SpellCastState.Active) continue;
					// 弹体旅行
					if (mode == SpellLifecycleMode.Projectile)
					{
						// 旧档弹体可能没有到期帧，按已飞行时间补上上限。
						if (cast.ExpiresAtTick <= 0) cast.ExpiresAtTick = cast.StartedTick + DefaultProjectileLifetimeTicks;
						cast.RemainingTicks = Math.Max(0, cast.ExpiresAtTick - theTick);
						if (!cast.ProjectileStarted || theTick > cast.ExpiresAtTick)
						{
							FinishCast(rt, cast, SpellCastState.Expired, false, "projectile-timeout"); actions++; continue;
						}
						ModVisualBounds target = default(ModVisualBounds);
						if (cast.Binding == SpellBinding.Target && cast.Targets.Count > 0)
						{
							SpellTarget primary = cast.Targets.FirstOrDefault(t => t.IsValid);
							if (primary.IsValid) primary.TryGetVisualBounds(out target);
							else if (lc.ProjectileLostTarget == ProjectileLostTargetBehavior.Fizzle) { FinishCast(rt, cast, SpellCastState.Expired, false, "projectile-target-lost"); actions++; continue; }
						}
						if (MoveProjectile(rt, cast, lc, target))
						{
							if (ApplyEffectWithEvent(rt, ctx, cast.Definition.Effect))
								FinishCast(rt, cast, SpellCastState.Expired, true, string.Empty);
							actions++;
						}
						else if (cast.RemainingTicks == 0)
						{
							FinishCast(rt, cast, SpellCastState.Expired, false, "projectile-timeout");
							actions++;
						}
						continue;
					}
					// 延迟生效
					if (cast.PendingApplyAtTick >= 0)
					{
						if (theTick < cast.PendingApplyAtTick) continue;
						cast.PendingApplyAtTick = -1;
						bool applyOk = ApplyEffectWithEvent(rt, ctx, cast.Definition.Effect);
						actions++;
						if (!applyOk) continue;
						if (cast.ExpiresAtTick <= 0)
						{
							FinishCast(rt, cast, SpellCastState.Expired, true, string.Empty);
							continue;
						}
						cast.NextTickAtTick = lc.TickIntervalTicks > 0 ? theTick + lc.TickIntervalTicks : -1;
						cast.TriggerCount = 1;
					}
					// 时长/周期
					if (cast.ExpiresAtTick > 0)
					{
						cast.RemainingTicks = Math.Max(0, cast.ExpiresAtTick - theTick);
						if (theTick >= cast.ExpiresAtTick)
						{
							ExpireOrRemove(rt, cast, SpellCastState.Expired); actions++; continue;
						}
					}
					if (cast.NextTickAtTick >= 0 && theTick >= cast.NextTickAtTick)
					{
						int interval = lc.TickIntervalTicks > 0 ? lc.TickIntervalTicks : 50;
						cast.NextTickAtTick = theTick + interval;
						cast.TriggerCount++;
						try { cast.Definition.Effect.OnTick(ctx); } catch (Exception ex) { SpellLogger.Warn("OnTick exception: " + ex.Message); }
						actions++;
						if (mode == SpellLifecycleMode.Repeating && lc.Repeats > 0 && cast.TriggerCount >= lc.Repeats)
						{
							ExpireOrRemove(rt, cast, SpellCastState.Expired); continue;
						}
						if (cast.ExpiresAtTick > 0 && theTick >= cast.ExpiresAtTick) { ExpireOrRemove(rt, cast, SpellCastState.Expired); continue; }
					}
				}
				catch (Exception ex) { SpellLogger.Warn("Tick cast exception: " + ex); }
			}
			if (!IsInDamageEvent) actions += FlushDeferred(theBoard);
			return actions;
		}

		// 在目录锁之外执行。先使所有快照失效，再调用清理钩子，避免卸载过程再入旧法术。
		internal static void RetireDefinitions(SpellDefinition[] definitions, string owner = null)
		{
			if (definitions.Length == 0 && string.IsNullOrEmpty(owner)) return;
			var retired = new HashSet<SpellDefinition>(definitions);
			bool Matches(SpellDefinition d) => d != null && (retired.Contains(d) ||
				(owner != null && string.Equals(owner, d.OwnerId, StringComparison.OrdinalIgnoreCase)));
			var cleanup = new List<(BoardRuntime runtime, SpellCast cast)>();
			lock (sGate)
			{
				foreach (var entry in sRuntimes)
				{
					BoardRuntime rt = entry.Value;
					foreach (SpellCast cast in rt.Casts)
					{
						if (!Matches(cast?.Definition) || cast.Completed) continue;
						cast.Definition.IsActive = false;
						cast.Completed = true;
						cast.State = SpellCastState.Removed;
						cleanup.Add((rt, cast));
					}
					rt.Casts.RemoveAll(c => Matches(c?.Definition));
					rt.Pending.RemoveAll(p => Matches(p?.Context?.Cast?.Definition));
					rt.CodeVisuals.RemoveAll(v => Matches(v?.Definition));
					foreach (var def in definitions)
					{
						string id = def.Id;
						rt.Charged.Remove(id);
						rt.Charges.Remove(id);
						rt.ChargeMax.Remove(id);
						rt.Cooldowns.Remove(id);
						rt.Cooldowns.Remove("cost:" + id);
						rt.CooldownOwners.Remove(id);
						rt.CooldownOwners.Remove("cost:" + id);
					}
					foreach (var bank in rt.Charged.Values) bank.RemoveAll(c => Matches(c?.Definition));
				}
			}
			SpellBindings.RemoveInactiveDefinitions();
			foreach (var item in cleanup)
			{
				try { item.cast.Definition.Effect?.OnRemove(MakeContext(item.runtime, item.cast)); }
				catch (Exception ex) { SpellLogger.Warn("retired spell cleanup: " + ex.Message); }
			}
		}

		/// <summary>仅清理法术主运行时（施法/冷却/充能/视觉/延迟队列）；不清理 ReactionRegistry、AutoCast、SpellBindings、ResourceRegistry。完整棋盘清理请用 MagicGameplay.ClearBoardRuntime。</summary>
		public static int ClearBoard(object theBoard, bool theNotifyEvents = false)
		{
			if (theBoard == null) return 0;
			BoardRuntime rt = GetRuntime(theBoard, false);
			if (rt == null) return 0;
			int n = 0;
			SpellCast[] snapshot;
			lock (sGate) snapshot = rt.Casts.ToArray();
			for (int i = 0; i < snapshot.Length; i++)
			{
				SpellCast c = snapshot[i];
				if (c == null) continue;
				try { c.Definition.Effect.OnRemove(MakeContext(rt, c)); } catch { }
				c.State = SpellCastState.Removed; c.Completed = true; n++;
				if (theNotifyEvents) RaiseCastCompleted(c, false, "board-cleared", false);
			}
			lock (sGate)
			{
				rt.Casts.Clear(); rt.Charged.Clear(); rt.Pending.Clear(); rt.Cooldowns.Clear(); rt.CooldownOwners.Clear(); rt.Charges.Clear(); rt.ChargeMax.Clear(); rt.Visuals.Clear(); rt.CodeVisuals.Clear(); rt.DeferredOperations.Clear();
			}
			sRuntimes.Remove(theBoard);
			return n;
		}

		/// <summary>MOD 卸载/热重载清理：清空全部棋盘运行时并退订本程序集处理器。</summary>
		public static int Shutdown()
		{
			int n = 0;
			List<object> boards = new List<object>();
			lock (sGate) foreach (KeyValuePair<object, BoardRuntime> kv in sRuntimes) boards.Add(kv.Key);
			for (int i = 0; i < boards.Count; i++) n += ClearBoard(boards[i], false);
			n += RemoveHandlersByAssembly(typeof(SpellSystem).Assembly);
			return n;
		}

		// ================= 事件派发 =================
		private static void RaiseStarted(SpellCastEventArgs args)
		{
			OwnedSpellEvent<EventHandler<SpellCastEventArgs>>.Slot[] list = sCastStarted.Snapshot();
			for (int i = 0; i < list.Length; i++)
			{
				try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("SpellCastStarted handler exception: " + ex.Message); }
				if (args.Canceled) break;
			}
		}

		private static void RaiseCastCompleted(SpellCast cast, bool success, string reason, bool canceled)
		{
			SpellCastEventArgs args = new SpellCastEventArgs { Cast = cast, Board = cast != null ? cast.BoardObject : null, Success = success, Reason = reason ?? string.Empty, Canceled = canceled };
			OwnedSpellEvent<EventHandler<SpellCastEventArgs>>.Slot[] list = sCastCompleted.Snapshot();
			for (int i = 0; i < list.Length; i++) { try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("SpellCastCompleted handler exception: " + ex.Message); } }
		}

		private static void RaiseEffectApplied(SpellCast cast, SpellEffect effect, object board)
		{
			SpellEffectAppliedEventArgs args = new SpellEffectAppliedEventArgs { Cast = cast, Effect = effect, Board = board };
			OwnedSpellEvent<EventHandler<SpellEffectAppliedEventArgs>>.Slot[] list = sEffectApplied.Snapshot();
			for (int i = 0; i < list.Length; i++) { try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("SpellEffectApplied handler exception: " + ex.Message); } }
		}

		internal static void RaiseObstaclePlaced(SpellBoard board, int row, int col, ObstacleInfo info)
		{
			SpellObstacleEventArgs args = new SpellObstacleEventArgs { Board = board != null ? board.BoardObject : null, Row = row, Col = col, Obstacle = info };
			OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>>.Slot[] list = sObstaclePlaced.Snapshot();
			for (int i = 0; i < list.Length; i++) { try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("ObstaclePlaced handler exception: " + ex.Message); } }
		}

		internal static void RaiseObstacleRemoved(SpellBoard board, int row, int col, ObstacleInfo info)
		{
			SpellObstacleEventArgs args = new SpellObstacleEventArgs { Board = board != null ? board.BoardObject : null, Row = row, Col = col, Obstacle = info };
			OwnedSpellEvent<EventHandler<SpellObstacleEventArgs>>.Slot[] list = sObstacleRemoved.Snapshot();
			for (int i = 0; i < list.Length; i++) { try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("ObstacleRemoved handler exception: " + ex.Message); } }
		}

		internal static void PlayVfx(SpellContext ctx, string vfxId)
		{
			if (ctx == null || string.IsNullOrEmpty(vfxId)) return;
			float x = ctx.Cast != null ? (ctx.Cast.Aim.Valid ? ctx.Cast.Aim.X : 0f) : 0f;
			float y = ctx.Cast != null ? (ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Y : 0f) : 0f;
			PlayVfxAt(ctx, vfxId, x, y);
		}

		internal static void PlayVfxAt(SpellContext ctx, string vfxId, float x, float y)
		{
			if (ctx == null || string.IsNullOrEmpty(vfxId)) return;
			BoardRuntime rt = ctx.Runtime ?? GetRuntime(ctx.Board != null ? ctx.Board.BoardObject : null, false);
			SpellVfxStyle vfxStyle = SpellVfxStyleRegistry.Get(vfxId);
			int expires = rt != null ? rt.CurrentTick + (vfxStyle != null ? vfxStyle.DurationTicks : 30) : 0;
			if (rt != null)
			{
				SpellVisual v = new SpellVisual { Id = rt.NextVisualId++, VfxId = vfxId, X = x, Y = y, CreatedTick = rt.CurrentTick, ExpiresAtTick = expires, CastRuntimeId = ctx.Cast != null ? (int)ctx.Cast.RuntimeId : 0 };
				lock (sGate) rt.Visuals.Add(v);
			}
			SpellVfxEventArgs args = new SpellVfxEventArgs { VfxId = vfxId, X = x, Y = y, ExpiresAtTick = expires, Board = rt != null ? rt.BoardObject : null, CastRuntimeId = ctx.Cast != null ? (int)ctx.Cast.RuntimeId : 0 };
			OwnedSpellEvent<EventHandler<SpellVfxEventArgs>>.Slot[] list = sVfxPlayed.Snapshot();
			for (int i = 0; i < list.Length; i++) { try { list[i].Handler(null, args); } catch (Exception ex) { SpellLogger.Warn("SpellVfxPlayed handler exception: " + ex.Message); } }
		}

		public static void PlayVfxAt(object theBoard, string theVfxId, float theX, float theY)
		{
			SpellContext ctx = new SpellContext { Board = new SpellBoard(theBoard), Cast = null, Runtime = GetRuntime(theBoard, false) };
			if (ctx.Runtime == null) { /* no runtime: still emit event */ SpellVfxEventArgs args = new SpellVfxEventArgs { VfxId = theVfxId, X = theX, Y = theY, Board = theBoard, ExpiresAtTick = 0 }; var l = sVfxPlayed.Snapshot(); for (int i = 0; i < l.Length; i++) { try { l[i].Handler(null, args); } catch { } } return; }
			PlayVfxAt(ctx, theVfxId, theX, theY);
		}
	}
}
