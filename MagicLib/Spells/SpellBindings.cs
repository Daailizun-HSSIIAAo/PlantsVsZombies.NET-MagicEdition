using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Gameplay;

namespace MagicEdition.Spells
{
	/// <summary>对象绑定法术的触发方式，可组合（如 Interval | ConditionPoll，或 Deathrattle + Custom）。</summary>
	[Flags]
	public enum SpellBindingTriggers
	{
		None = 0,
		/// <summary>每隔 IntervalTicks 尝试释放（隔一段时间自动释放魔法）。</summary>
		Interval = 1,
		/// <summary>每隔 ConditionIntervalTicks 轮询一次第三方条件，仅条件为真时释放。</summary>
		ConditionPoll = 2,
		/// <summary>亡语：绑定对象死亡时触发（plant_died / zombie_died）。</summary>
		Death = 4,
		Deathrattle = Death,
		/// <summary>绑定对象生成时触发。</summary>
		Spawn = 8,
		/// <summary>绑定对象受到伤害时触发。</summary>
		Damaged = 16,
		/// <summary>绑定子弹/投射物命中时触发。</summary>
		ProjectileHit = 32,
		/// <summary>绑定植物生产阳光时触发。</summary>
		PlantProducedSun = 64,
		/// <summary>第三方自定义事件，配合 CustomEventName 与 NotifyCustomEvent 使用。</summary>
		CustomEvent = 128,
		AllEvents = Death | Spawn | Damaged | ProjectileHit | PlantProducedSun | CustomEvent
	}

	/// <summary>触发时传给第三方条件/回调的上下文。</summary>
	public sealed class SpellBindingContext
	{
		public long BindingId;
		public object BoardObject;
		public SpellBoard Board;
		public SpellTarget Bound;
		public SpellDefinition Spell;
		public SpellBindingTriggers Trigger;
		public SpellTarget EventSource;
		public SpellTarget EventTarget;
		public string EventName = string.Empty;
		public object EventData;
		public int CurrentTick;
		public int CastsDone;
		public bool Cancelled;
		public string CancelReason = string.Empty;
		public SpellBindingTriggers EffectiveTrigger { get { return this.Trigger; } }
		public void Cancel(string reason = null) { this.Cancelled = true; this.CancelReason = reason ?? "cancelled"; }
	}

	/// <summary>第三方判断是否释放魔法的条件接口；注册后可通过 options.ConditionIds / Conditions 绑定。</summary>
	public interface ISpellBindingCondition
	{
		bool ShouldCast(SpellBindingContext context);
	}
	public sealed class DelegateSpellBindingCondition : ISpellBindingCondition
	{
		public Func<SpellBindingContext, bool> Predicate;
		public bool ShouldCast(SpellBindingContext context)
		{
			try { return this.Predicate != null && this.Predicate(context); }
			catch (Exception ex) { SpellLogger.Warn("binding condition exception isolated: " + ex.Message); return false; }
		}
	}

	/// <summary>命名条件注册表：第三方注册“是否释放”的判断函数，绑定可通过 ConditionIds 引用。按程序集 Owner 自动清理。</summary>
	public static class SpellBindingConditionRegistry
	{
		private sealed class Entry { public string OwnerId, Id; public ISpellBindingCondition Condition; }
		private static readonly object sGate = new object();
		private static readonly Dictionary<string, Entry> sConditions = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
		private static string OwnerOfCaller(Assembly asm)
		{
			try { string id = ModContext.ResolveOwner(asm).Id; return string.IsNullOrEmpty(id) || id == "unknown" ? "magic_edition" : id; }
			catch { return "magic_edition"; }
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool Register(string id, Func<SpellBindingContext, bool> predicate)
		{
			return Register(id, new DelegateSpellBindingCondition { Predicate = predicate }, OwnerOfCaller(Assembly.GetCallingAssembly()));
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool Register(string id, ISpellBindingCondition condition)
		{
			return Register(id, condition, OwnerOfCaller(Assembly.GetCallingAssembly()));
		}
		private static bool Register(string id, ISpellBindingCondition condition, string owner)
		{
			if (string.IsNullOrWhiteSpace(id) || condition == null) return false;
			string key = id.Trim();
			lock (sGate)
			{
				Entry old;
				if (sConditions.TryGetValue(key, out old) && old != null && !string.Equals(old.OwnerId, owner, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("spell binding condition id collision: " + key);
				sConditions[key] = new Entry { OwnerId = owner, Id = key, Condition = condition };
			}
			return true;
		}
		public static ISpellBindingCondition Get(string id)
		{
			if (string.IsNullOrWhiteSpace(id)) return null;
			lock (sGate) { Entry e; return sConditions.TryGetValue(id.Trim(), out e) ? e.Condition : null; }
		}
		public static bool IsRegistered(string id) { return Get(id) != null; }
		public static bool Unregister(string id, string ownerId = null)
		{
			if (string.IsNullOrWhiteSpace(id)) return false;
			lock (sGate)
			{
				Entry e; if (!sConditions.TryGetValue(id.Trim(), out e)) return false;
				if (ownerId != null && !string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)) return false;
				sConditions.Remove(e.Id); return true;
			}
		}
		public static int RemoveByOwner(string ownerId)
		{
			if (string.IsNullOrEmpty(ownerId)) return 0;
			lock (sGate)
			{
				List<string> keys = sConditions.Where(kv => string.Equals(kv.Value.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
				foreach (string k in keys) sConditions.Remove(k); return keys.Count;
			}
		}
		public static int Count { get { lock (sGate) return sConditions.Count; } }
		public static void Clear() { lock (sGate) sConditions.Clear(); }
	}

	/// <summary>绑定配置：触发方式、周期、最大次数、冷却、条件、施法者/落点工厂与持久化工厂标识。</summary>
	public sealed class SpellBindingOptions
	{
		public SpellBindingTriggers Triggers = SpellBindingTriggers.None;
		public int IntervalTicks;
		public int InitialDelayTicks = -1;
		public int JitterTicks;
		public int MaxCasts;
		public int CooldownTicks;
		public int ConditionIntervalTicks = 20;
		public string CustomEventName = string.Empty;
		public bool RemoveOnTrigger;
		public bool PersistAcrossSave = true;
		/// <summary>非空且 PersistAcrossSave=true 时进入运行态存档；读档必须由注册的 PersistFactory 重建完整选项（含不可序列化委托）。工厂未注册时快照进入延迟队列，注册后自动补建，绝不降级为无条件绑定。</summary>
		public string PersistId = string.Empty;
		/// <summary>运行时条件谓词（AND）；所有条件为真且 BeforeCast 未取消才会释放。</summary>
		public List<Func<SpellBindingContext, bool>> Conditions = new List<Func<SpellBindingContext, bool>>();
		/// <summary>引用 SpellBindingConditionRegistry 的命名条件（AND）。</summary>
		public List<string> ConditionIds = new List<string>();
		public Func<SpellBindingContext, SpellCaster> CasterFactory;
		public Func<SpellBindingContext, SpellAimPoint> AimFactory;
		public SpellTargetSelector Selector;
		/// <summary>真正施法前的最后审核：可设置 ctx.Cancelled / ctx.CancelReason 阻止本次释放。</summary>
		public Action<SpellBindingContext> BeforeCast;
		/// <summary>每次触发尝试结束后回调；(context, castSucceeded)。ctx.CastsDone 在成功时已回写为本次之后的新次数。</summary>
		public Action<SpellBindingContext, bool> AfterCast;
		/// <summary>CastActive 是否计入该绑定的 CastsDone 并触发其 BeforeCast/AfterCast；默认 true。设为 false 时 CastActive 对该绑定等同无绑定直接施法。</summary>
		public bool CountActiveCasts = true;
	}

	public sealed class SpellBindingRestoreContext
	{
		public object BoardObject;
		public SpellTarget Bound;
		public SpellDefinition Spell;
		public SpellBindingSnapshot Snapshot;
	}

	public sealed class SpellBindingInfo
	{
		public long Id; public string OwnerId = string.Empty; public SpellDefinition Spell; public SpellTarget Bound; public SpellBindingTriggers Triggers; public int IntervalTicks; public int CastsDone; public int NextTick; public int NextConditionTick; public string PersistId = string.Empty; public bool Active;
	}

	public sealed class SpellBindingHandle : IDisposable
	{
		internal object BoardObject; internal long Id; internal object EntryRef;
		public long BindingId { get { return this.Id; } }
		public bool IsActive { get { return SpellBindings.IsActive(this.BoardObject, this.Id); } }
		public void Dispose() { SpellBindings.Remove(this.BoardObject, this.Id); }
	}

	public sealed class SpellBindingSnapshot
	{
		public string PersistId = string.Empty, SpellId = string.Empty, OwnerId = string.Empty, CustomEventName = string.Empty, EntityDefinitionId = string.Empty;
		public int EntityKind, EntitySaveId = -1, EntityGridX = -1, EntityGridY = -1;
		public int Triggers, IntervalTicks, InitialDelayTicks, JitterTicks, MaxCasts, CooldownTicks, ConditionIntervalTicks;
		public bool RemoveOnTrigger, PersistAcrossSave = true;
		/// <summary>
		/// 该绑定是否携带无法序列化的运行时委托（条件谓词、自定义 CasterFactory/AimFactory/Selector、BeforeCast/AfterCast）。
		/// true 时读档必须等对应 PersistFactory 注册后重建，禁止用纯标量兜底；默认 true（旧存档/手工快照缺省按最安全处理）。
		/// 仅当原绑定全部为可序列化的标量配置（如普通 Interval）时才为 false，可无工厂自动重建。
		/// </summary>
		public bool RequiresFactory = true;
		public bool CountActiveCasts = true;
		public List<string> ConditionIds = new List<string>();
		public int CastsDone, NextTickIn = -1, NextConditionIn = -1, ReadyIn = -1, JitterSeed;
	}

	/// <summary>
	/// 统一对象绑定法术服务：任意 SpellTarget（植物/僵尸/子弹/格位物品/金币/小推车）可绑定被动触发或主动点击法术。
	/// 支持亡语等事件触发、周期触发、第三方条件轮询、命名条件/运行时谓词、冷却、最大次数、防递归预算、第三方持久化工厂与读档续跑。
	/// </summary>
	public static class SpellBindings
	{
		private sealed class Binding
		{
			public long Id; public string OwnerId = string.Empty; public object BoardObject; public SpellBoard Board; public SpellTarget Bound; public object RawKey;
			public SpellDefinition Def; public SpellBindingOptions Opt; public int NextTick = -1, NextConditionTick = -1, ReadyTick; public int CastsDone; public int JitterSeed; public Random JitterRng;
			public SpellAimPoint LastAim; public bool HasLastAim; public bool Invalid, Busy;
		}
		private sealed class BoardState
		{
			public readonly List<Binding> Bindings = new List<Binding>();
			// RawKey 在绑定期间不变。只索引实体与添加顺序，不缓存 MOD 可随时修改的触发选项。
			// 所有结构修改均持有 sGate；事件分发在锁内复制对应实体的快照后再调用外部代码。
			public readonly Dictionary<object, List<Binding>> ByEntity = new(ReferenceEqualityComparer.Instance);

			public void Add(Binding item)
			{
				Bindings.Add(item);
				if (item.RawKey == null) return;
				if (!ByEntity.TryGetValue(item.RawKey, out var group))
					ByEntity.Add(item.RawKey, group = new List<Binding>(3));
				group.Add(item);
			}

			private void Unindex(Binding item)
			{
				if (item.RawKey == null || !ByEntity.TryGetValue(item.RawKey, out var group)) return;
				group.Remove(item);
				if (group.Count == 0) ByEntity.Remove(item.RawKey);
			}

			public void Remove(Binding item)
			{
				if (Bindings.Remove(item)) Unindex(item);
			}

			public int RemoveAll(Predicate<Binding> predicate)
			{
				int kept = 0;
				for (int i = 0; i < Bindings.Count; i++)
				{
					Binding item = Bindings[i];
					if (predicate(item)) { Unindex(item); continue; }
					if (i != kept) Bindings[kept] = item;
					kept++;
				}
				int removed = Bindings.Count - kept;
				if (removed != 0) Bindings.RemoveRange(kept, removed);
				return removed;
			}

			public int BudgetTick = -1, Successful, Reserved;
			public long NextDueId;
			public void UpdateBudget(int now)
			{
				if (BudgetTick != now) { BudgetTick = now; Successful = 0; }
				sCastsThisTick = Successful;
			}
			public bool Full => Successful + Reserved >= Math.Max(1, MaxCastsPerTick);
		}

		// 回调可重入并修改绑定表。每层独占一份引用快照，归还时清空，不能跨帧保留棋盘。
		private readonly ref struct BindingBatch
		{
			private readonly Binding[] items;
			public readonly int Length;
			public Binding this[int index] => items[index];

			public BindingBatch(BoardState state, SpellBindingTriggers trigger = SpellBindingTriggers.None, object raw = null)
			{
				lock (sGate)
				{
					var list = state.Bindings;
					if (raw != null && !state.ByEntity.TryGetValue(raw, out list)) return;
					if (list.Count == 0) return;
					if (trigger != SpellBindingTriggers.None)
					{
						// 无监听时不必扫描场上所有实体取事件来源。触发后仍逐项读取可变选项。
						int i = 0;
						for (; i < list.Count; i++)
						{
							var b = list[i];
							if (!b.Invalid && !b.Busy && (b.Opt.Triggers & trigger) != 0) break;
						}
						if (i == list.Count) return;
					}
					Length = list.Count;
					items = ArrayPool<Binding>.Shared.Rent(Length);
					list.CopyTo(items);
				}
			}

			public void Dispose()
			{
				if (items != null) ArrayPool<Binding>.Shared.Return(items, clearArray: true);
			}
		}
		private sealed class PendingRestore
		{
			public WeakReference BoardRef;
			public SpellBindingSnapshot Snapshot;
		}
		private sealed class FactoryEntry { public string OwnerId, PersistId; public Func<SpellBindingRestoreContext, SpellBindingOptions> Factory; }
		private static readonly object sGate = new object();
		private static readonly ConditionalWeakTable<object, BoardState> sBoards = new ConditionalWeakTable<object, BoardState>();
		private static readonly Dictionary<string, FactoryEntry> sFactories = new Dictionary<string, FactoryEntry>(StringComparer.OrdinalIgnoreCase);
		// 读档时尚未注册 PersistFactory 的快照：延迟恢复队列。工厂注册后自动补建；绝不再用丢失委托的无条件选项兜底。
		private static readonly List<PendingRestore> sPendingRestores = new List<PendingRestore>();
		private static long sNextId; private static int sCastsThisTick, sDepth;
		public const int MaxDepth = 8;
		/// <summary>每 tick 所有绑定合计最多成功尝试次数；防亡语/反应风暴。</summary>
		public static int MaxCastsPerTick = 16;
		public static int TotalCastsThisTick { get { return sCastsThisTick; } }
		public static int CurrentDepth { get { return sDepth; } }

		private static string OwnerOfCaller(Assembly asm)
		{
			try { string id = ModContext.ResolveOwner(asm).Id; return string.IsNullOrEmpty(id) || id == "unknown" ? "magic_edition" : id; }
			catch { return "magic_edition"; }
		}
		private static BoardState For(object board, bool create)
		{
			if (board == null) return null;
			BoardState s;
			// 只读查询不应偷偷创建并泄漏空 BoardState；创建仅在需要时加锁。
			if (sBoards.TryGetValue(board, out s)) return s;
			if (!create) return null;
			lock (sGate)
			{
				if (!sBoards.TryGetValue(board, out s)) { s = new BoardState(); sBoards.Add(board, s); }
				return s;
			}
		}
		internal static object RawOf(SpellTarget t)
		{
			if (!t.IsValid) return null;
			switch (t.Kind)
			{
				case SpellEntityKind.Plant: return t.Plant.Plant;
				case SpellEntityKind.Zombie: return t.Zombie.Zombie;
				case SpellEntityKind.Projectile: return t.Projectile.Projectile;
				case SpellEntityKind.Coin: return t.Coin != null ? (object)t.Coin : t.VanillaItem;
				case SpellEntityKind.GridItem: return t.GridItem != null ? (object)t.GridItem : t.VanillaItem;
				case SpellEntityKind.LawnMower: return t.VanillaItem;
				default: return null;
			}
		}
		public static SpellTarget FindRawTarget(object board, SpellEntityKind kind, object raw)
		{
			if (board == null || raw == null) return default(SpellTarget);
			try
			{
				if (kind == SpellEntityKind.Plant) { foreach (ModPlantView vp in ModSceneApi.GetPlants(board, true)) if (ReferenceEquals(vp.Plant, raw)) return SpellTarget.FromPlant(vp); }
				else if (kind == SpellEntityKind.Zombie) { foreach (ModZombieView vz in ModSceneApi.GetZombies(board, true)) if (ReferenceEquals(vz.Zombie, raw)) return SpellTarget.FromZombie(vz); }
				else if (kind == SpellEntityKind.Projectile) { foreach (ModProjectileView vj in ModSceneApi.GetProjectiles(board, true)) if (ReferenceEquals(vj.Projectile, raw)) return SpellTarget.FromProjectile(vj); }
			}
			catch { }
			return default(SpellTarget);
		}
		private static bool IsAliveBound(Binding b)
		{
			try { return b.Bound.IsValid; } catch { return false; }
		}
		private static SpellAimPoint AimFromTarget(SpellBoard board, SpellTarget t)
		{
			if (!t.IsValid || board == null || !board.IsValid) return default(SpellAimPoint);
			float x = t.X, y = t.Y;
			int row = t.Row, col = t.Kind == SpellEntityKind.Zombie ? ModNativeWorldApi.PixelToGridX(board.BoardObject, (int)x, (int)y) : t.Col;
			int rows = board.Rows;
			if (row < 0 || row >= rows) { try { row = ModNativeWorldApi.PixelToGridY(board.BoardObject, (int)x, (int)y); } catch { } }
			if (row < 0 || row >= rows) row = 0;
			if (col < 0 || col >= board.Columns) col = 0;
			return new SpellAimPoint { Valid = true, Row = row, Col = col, X = x, Y = y };
		}
		// ================= 绑定入口 =================
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle Bind(object board, SpellTarget target, SpellDefinition spell, SpellBindingOptions options = null)
		{
			return BindCore(board, target, spell, options ?? new SpellBindingOptions(), OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle BindOnDeath(object board, SpellTarget target, SpellDefinition spell, SpellBindingOptions options = null)
		{
			SpellBindingOptions o = options ?? new SpellBindingOptions(); o.Triggers |= SpellBindingTriggers.Death;
			return BindCore(board, target, spell, o, OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle BindInterval(object board, SpellTarget target, SpellDefinition spell, int intervalTicks, SpellBindingOptions options = null)
		{
			SpellBindingOptions o = options ?? new SpellBindingOptions(); o.Triggers |= SpellBindingTriggers.Interval; o.IntervalTicks = intervalTicks;
			return BindCore(board, target, spell, o, OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle BindWhen(object board, SpellTarget target, SpellDefinition spell, Func<SpellBindingContext, bool> condition, int pollIntervalTicks = 20, SpellBindingOptions options = null)
		{
			SpellBindingOptions o = options ?? new SpellBindingOptions(); o.Triggers |= SpellBindingTriggers.ConditionPoll; if (pollIntervalTicks > 0) o.ConditionIntervalTicks = pollIntervalTicks; if (condition != null) o.Conditions.Add(condition);
			return BindCore(board, target, spell, o, OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle BindOnEvent(object board, SpellTarget target, SpellDefinition spell, SpellBindingTriggers trigger, SpellBindingOptions options = null)
		{
			SpellBindingOptions o = options ?? new SpellBindingOptions(); o.Triggers |= trigger;
			return BindCore(board, target, spell, o, OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellBindingHandle BindActive(object board, SpellTarget target, SpellDefinition spell, SpellBindingOptions options = null)
		{
			// 主动绑定：只有点击/脚本显式调用 CastActive 时才释放；不参与 Interval/ConditionPoll。
			SpellBindingOptions o = options ?? new SpellBindingOptions(); o.Triggers = SpellBindingTriggers.None;
			return BindCore(board, target, spell, o, OwnerOfCaller(Assembly.GetCallingAssembly()), null);
		}
		private static SpellBindingHandle BindCore(object boardArg, SpellTarget target, SpellDefinition def, SpellBindingOptions opt, string owner, Binding restoreFrom)
		{
			if (boardArg == null || def == null || !def.IsActive || !target.IsValid || opt == null) return null;
			// 关卡预览/UI 僵尸不是实战单位：拒绝绑定法术（避免预览结束统一清除时被当成亡语触发）
			if (target.Kind == SpellEntityKind.Zombie && ModWaveApi.IsNonGameplayZombie(RawOf(target))) return null;
			// 僵尸绑定强制被动；主动法术不允许被动自动触发（Death/Condition/Interval/事件等）；主动绑定模式 Triggers=None 仅允许通过 CastActive 显式点击。
			if (def.EffectiveActivation == SpellActivationMode.Active && opt.Triggers != SpellBindingTriggers.None) return null;
			if (opt.Triggers == SpellBindingTriggers.None && def.EffectiveActivation != SpellActivationMode.Active) { /* 被动法术也可显式 CastActive/脚本触发 */ }
			Binding b = new Binding
			{
				OwnerId = string.IsNullOrEmpty(owner) ? "unknown" : owner, BoardObject = boardArg, Board = new SpellBoard(boardArg), Bound = target, RawKey = RawOf(target), Def = def, Opt = opt,
				JitterSeed = unchecked((int)(System.Threading.Interlocked.Increment(ref sNextId) * 2654435761u))
			};
			b.Id = b.JitterSeed; b.JitterRng = new Random(b.JitterSeed);
			if (def.EffectiveActivation == SpellActivationMode.Passive && (opt.Triggers & SpellBindingTriggers.ConditionPoll) != 0 && (opt.Triggers & SpellBindingTriggers.Interval) == 0 && opt.IntervalTicks <= 0 && opt.ConditionIntervalTicks <= 0) opt.ConditionIntervalTicks = 20;
			int now = SpellSystem.GetCurrentTick(boardArg);
			if ((opt.Triggers & SpellBindingTriggers.Interval) != 0 && opt.IntervalTicks > 0)
			{
				int first = opt.InitialDelayTicks >= 0 ? opt.InitialDelayTicks : opt.IntervalTicks;
				b.NextTick = now + Math.Max(0, first);
			}
			if ((opt.Triggers & SpellBindingTriggers.ConditionPoll) != 0)
			{
				int ci = Math.Max(1, opt.ConditionIntervalTicks);
				b.NextConditionTick = now + (opt.InitialDelayTicks >= 0 ? Math.Max(0, opt.InitialDelayTicks) : ci);
			}
			b.HasLastAim = target.IsValid; if (b.HasLastAim) b.LastAim = AimFromTarget(b.Board, target);
			if (restoreFrom != null)
			{
				b.CastsDone = restoreFrom.CastsDone; b.NextTick = restoreFrom.NextTick; b.NextConditionTick = restoreFrom.NextConditionTick; b.ReadyTick = restoreFrom.ReadyTick; b.JitterSeed = restoreFrom.JitterSeed; b.JitterRng = new Random(b.JitterSeed); b.LastAim = restoreFrom.LastAim; b.HasLastAim = restoreFrom.HasLastAim;
			}
			BoardState state = For(boardArg, true); lock (sGate) state.Add(b);
			Action<object, SpellTarget, SpellDefinition> added = BindingAdded;
			if (added != null) { try { added(boardArg, target, def); } catch (Exception ex) { SpellLogger.Warn("BindingAdded observer exception isolated: " + ex.Message); } }
			return new SpellBindingHandle { BoardObject = boardArg, Id = b.Id, EntryRef = b };
		}

		/// <summary>新绑定添加后触发（board, target, spell）。观察者若要移除/重绑应排队到安全时机（如 Tick）执行，避免递归修改。</summary>
		public static event Action<object, SpellTarget, SpellDefinition> BindingAdded;

		public sealed class SpellBindingDetail
		{
			public long Id;
			public SpellDefinition Spell;
			public SpellBindingOptions Options;
			public SpellTarget Target;
			/// <summary>底层实体对象引用（用于判断多个绑定是否绑在同一个实体上）。</summary>
			public object RawTarget;
		}

		/// <summary>返回棋盘上当前所有有效绑定的详细快照（含 Options 深拷贝），供对象法术集合检查/合成替换使用。</summary>
		public static SpellBindingDetail[] GetBindingDetails(object board)
		{
			BoardState s = For(board, false); if (s == null) return new SpellBindingDetail[0];
			List<SpellBindingDetail> list = new List<SpellBindingDetail>();
			lock (sGate)
			{
				foreach (Binding b in s.Bindings)
				{
					if (b == null || b.Invalid) continue;
					list.Add(new SpellBindingDetail { Id = b.Id, Spell = b.Def, Options = CloneOptions(b.Opt), Target = b.Bound, RawTarget = b.RawKey });
				}
			}
			return list.ToArray();
		}

		public static SpellBindingOptions CloneOptions(SpellBindingOptions o)
		{
			if (o == null) return new SpellBindingOptions();
			return new SpellBindingOptions
			{
				Triggers = o.Triggers, IntervalTicks = o.IntervalTicks, InitialDelayTicks = o.InitialDelayTicks, JitterTicks = o.JitterTicks,
				MaxCasts = o.MaxCasts, CooldownTicks = o.CooldownTicks, ConditionIntervalTicks = o.ConditionIntervalTicks,
				CustomEventName = o.CustomEventName ?? string.Empty, RemoveOnTrigger = o.RemoveOnTrigger, PersistAcrossSave = o.PersistAcrossSave,
				PersistId = o.PersistId ?? string.Empty,
				Conditions = o.Conditions != null ? new List<Func<SpellBindingContext, bool>>(o.Conditions) : new List<Func<SpellBindingContext, bool>>(),
				ConditionIds = o.ConditionIds != null ? new List<string>(o.ConditionIds) : new List<string>(),
				CasterFactory = o.CasterFactory, AimFactory = o.AimFactory, Selector = o.Selector,
				BeforeCast = o.BeforeCast, AfterCast = o.AfterCast, CountActiveCasts = o.CountActiveCasts
			};
		}

		public static bool IsActive(object board, long id)
		{
			if (board == null) return false; BoardState state = For(board, false); if (state == null) return false;
			lock (sGate) return state.Bindings.Any(b => b.Id == id && !b.Invalid);
		}
		public static bool Remove(object board, long id)
		{
			if (board == null) return false; BoardState state = For(board, false); if (state == null) return false;
			lock (sGate) return state.RemoveAll(b => b.Id == id) > 0;
		}
		public static int Unregister(SpellTarget target)
		{
			if (!target.IsValid) return 0; object raw = RawOf(target); int removed = 0;
			foreach (object board in BoardObjects()) { BoardState s = For(board, false); if (s == null) continue; lock (sGate) removed += s.RemoveAll(b => ReferenceEquals(b.RawKey, raw)); }
			return removed;
		}
		public static int RemoveByOwner(string ownerId)
		{
			if (string.IsNullOrEmpty(ownerId)) return 0; int removed = 0;
			foreach (object board in BoardObjects()) { BoardState s = For(board, false); if (s == null) continue; lock (sGate) removed += s.RemoveAll(b => string.Equals(b.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)); }
			SpellBindingConditionRegistry.RemoveByOwner(ownerId);
			lock (sGate)
			{
				foreach (string k in sFactories.Where(kv => string.Equals(kv.Value.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList()) sFactories.Remove(k);
				sPendingRestores.RemoveAll(p => p != null && p.Snapshot != null && string.Equals(p.Snapshot.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));
			}
			return removed;
		}
		public static int ClearBoard(object board)
		{
			if (board == null) return 0;
			lock (sGate)
			{
				sPendingRestores.RemoveAll(p => p != null && p.BoardRef != null && ReferenceEquals(p.BoardRef.Target, board));
				if (!sBoards.TryGetValue(board, out BoardState state)) return 0;
				foreach (var b in state.Bindings) b.Invalid = true;
				sBoards.Remove(board);
				return state.Bindings.Count;
			}
		}
		internal static void RemoveInactiveDefinitions()
		{
			lock (sGate)
				foreach (var entry in sBoards) entry.Value.RemoveAll(b => !b.Def.IsActive);
		}
		public static void ClearAll()
		{
			foreach (object board in BoardObjects()) ClearBoard(board);
			lock (sGate) { sFactories.Clear(); sPendingRestores.Clear(); } SpellBindingConditionRegistry.Clear(); sCastsThisTick = 0; sDepth = 0;
		}
		private static List<object> BoardObjects() { List<object> list = new List<object>(); lock (sGate) { foreach (KeyValuePair<object, BoardState> kv in sBoards) list.Add(kv.Key); } return list; }
		// One scratch set per render thread. Rent removes it from the cache for
		// reentrant draw calls. No entity or definition survives Dispose.
		[ThreadStatic] private static ZombieSpellSnapshot sFreeSnapshot;

		internal sealed class ZombieSpellSnapshot : IDisposable
		{
			internal readonly Dictionary<object, List<SpellDefinition>> Groups = new(ReferenceEqualityComparer.Instance);
			internal readonly List<SpellDefinition> Held = new(4);
			internal readonly List<ModZombieView> Zombies = new();
			internal readonly Action<ModZombieView> AddZombie;
			internal int Count;
			private readonly Stack<List<SpellDefinition>> recycled = new();

			internal ZombieSpellSnapshot() { AddZombie = Zombies.Add; }

			internal void Capture(object board)
			{
				if (!sBoards.TryGetValue(board, out var state)) return;
				lock (sGate)
				{
					foreach (var entry in state.ByEntity)
					{
						List<SpellDefinition> group = null;
						foreach (Binding b in entry.Value)
						{
							if (b.Invalid || b.Bound.Kind != SpellEntityKind.Zombie || !b.Def.IsActive) continue;
							if (group == null)
								Groups.Add(entry.Key, group = recycled.Count == 0 ? new List<SpellDefinition>(3) : recycled.Pop());
							group.Add(b.Def);
							Count++;
						}
					}
				}
			}

			public void Dispose()
			{
				// 只限制保留的空缓冲大小，绘制本身不限制僵尸或星标数量。
				bool keep = Groups.Count <= 2048 && Held.Capacity <= 128 && Zombies.Capacity <= 2048;
				foreach (var group in Groups.Values)
				{
					group.Clear();
					if (keep && group.Capacity <= 64) recycled.Push(group);
				}
				Groups.Clear();
				Held.Clear();
				Zombies.Clear();
				Count = 0;
				if (keep) sFreeSnapshot = this;
			}
		}

		internal static ZombieSpellSnapshot RentZombieSpells()
		{
			var snapshot = sFreeSnapshot;
			sFreeSnapshot = null;
			return snapshot ?? new ZombieSpellSnapshot();
		}

		internal static void AppendZombieSpells(object board, object zombie, List<SpellDefinition> spells)
		{
			if (board == null || zombie == null || !sBoards.TryGetValue(board, out var state)) return;
			lock (sGate)
			{
				if (!state.ByEntity.TryGetValue(zombie, out var bindings)) return;
				foreach (Binding b in bindings)
					if (!b.Invalid && b.Bound.Kind == SpellEntityKind.Zombie && b.Def.IsActive)
						spells.Add(b.Def);
			}
		}

		public static SpellBindingInfo[] GetAll(object board)
		{
			BoardState s = For(board, false); if (s == null) return new SpellBindingInfo[0];
			lock (sGate) return s.Bindings.Where(b => !b.Invalid).Select(b => new SpellBindingInfo { Id = b.Id, OwnerId = b.OwnerId, Spell = b.Def, Bound = b.Bound, Triggers = b.Opt.Triggers, IntervalTicks = b.Opt.IntervalTicks, CastsDone = b.CastsDone, NextTick = b.NextTick, NextConditionTick = b.NextConditionTick, PersistId = b.Opt.PersistId, Active = true }).ToArray();
		}

		// ================= 条件 / 触发判定 =================
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool RegisterCondition(string id, Func<SpellBindingContext, bool> predicate)
		{
			return SpellBindingConditionRegistry.Register(id, predicate);
		}
		private static bool EvaluateConditions(Binding b, SpellBindingContext ctx)
		{
			foreach (Func<SpellBindingContext, bool> pred in b.Opt.Conditions)
			{
				if (pred == null) continue;
				try { if (!pred(ctx)) return false; } catch (Exception ex) { SpellLogger.Warn("binding predicate exception isolated: " + ex.Message); return false; }
			}
			foreach (string id in b.Opt.ConditionIds)
			{
				ISpellBindingCondition c = SpellBindingConditionRegistry.Get(id); if (c == null) { SpellLogger.Warn("binding condition not registered: " + id); return false; }
				try { if (!c.ShouldCast(ctx)) return false; } catch (Exception ex) { SpellLogger.Warn("binding registered condition exception isolated: " + ex.Message); return false; }
			}
			try { if (b.Opt.BeforeCast != null) { b.Opt.BeforeCast(ctx); if (ctx.Cancelled) return false; } }
			catch (Exception ex) { SpellLogger.Warn("binding BeforeCast exception isolated: " + ex.Message); return false; }
			return true;
		}
		private static bool TryFire(Binding b, SpellBindingTriggers trigger, SpellTarget eventSource, SpellTarget eventTarget, object eventData, string eventName)
		{
			if (b == null || b.Invalid || b.Busy || b.Def == null || !b.Def.IsActive) return false;
			int now = SpellSystem.GetCurrentTick(b.BoardObject);
			var state = For(b.BoardObject, false);
			state.UpdateBudget(now);
			if (now < b.ReadyTick || sDepth >= MaxDepth || state.Full ||
				(b.Opt.MaxCasts > 0 && b.CastsDone >= b.Opt.MaxCasts)) return false;
			// 在用户定义的取点、条件、BeforeCast 和 AfterCast 回调期间都保留占用。
			b.Busy = true;
			state.Reserved++;
			sDepth++;
			bool success = false;
			try { return success = FireCore(b, trigger, eventSource, eventTarget, eventData, eventName, now); }
			finally
			{
				b.Busy = false;
				sDepth--;
				state.Reserved--;
				if (success) state.Successful++;
				sCastsThisTick = state.Successful;
			}
		}

		private static bool FireCore(Binding b, SpellBindingTriggers trigger, SpellTarget eventSource,
			SpellTarget eventTarget, object eventData, string eventName, int now)
		{
			SpellAimPoint aim = default(SpellAimPoint);
			SpellBindingContext ctx = new SpellBindingContext { BindingId = b.Id, BoardObject = b.BoardObject, Board = b.Board, Bound = b.Bound, Spell = b.Def, Trigger = trigger, EventSource = eventSource, EventTarget = eventTarget, EventData = eventData, EventName = eventName ?? string.Empty, CurrentTick = now, CastsDone = b.CastsDone };
			try
			{
				if (b.Opt.AimFactory != null) aim = b.Opt.AimFactory(ctx);
				if (!aim.Valid)
				{
					if (trigger == SpellBindingTriggers.ProjectileHit && eventTarget.IsValid) aim = AimFromTarget(b.Board, eventTarget);
					else if (trigger == SpellBindingTriggers.Damaged && eventSource.IsValid) aim = AimFromTarget(b.Board, eventSource);
					else if (b.HasLastAim) aim = b.LastAim;
					else if (b.Bound.IsValid) aim = AimFromTarget(b.Board, b.Bound);
				}
			}
			catch (Exception ex) { SpellLogger.Warn("binding aim factory exception isolated: " + ex.Message); aim = b.LastAim; }
			if (!EvaluateConditions(b, ctx)) return false;
			SpellCaster caster = null;
			try { if (b.Opt.CasterFactory != null) caster = b.Opt.CasterFactory(ctx); } catch (Exception ex) { SpellLogger.Warn("binding caster factory exception isolated: " + ex.Message); }
			if (caster == null)
			{
				if (b.Bound.IsValid) caster = new EntityCaster { Target = b.Bound };
				else if (eventSource.IsValid) caster = new EntityCaster { Target = eventSource };
				else caster = new NullCaster();
			}
			if (b.Invalid || !b.Def.IsActive) return false;
			bool ok = false;
			try
			{
				SpellCast cast;
				Dictionary<string, object> initVars = new Dictionary<string, object>(StringComparer.Ordinal) { ["bindingCasts"] = b.CastsDone };
				ok = SpellSystem.TryCast(b.BoardObject, b.Def, caster, aim, b.Opt.Selector, out cast, initVars);
			}
			catch (Exception ex) { SpellLogger.Warn("binding cast exception isolated: " + ex.Message); ok = false; }
			if (ok)
			{
				b.CastsDone++; ctx.CastsDone = b.CastsDone; b.ReadyTick = now + Math.Max(0, b.Opt.CooldownTicks);
				if (b.Opt.MaxCasts > 0 && b.CastsDone >= b.Opt.MaxCasts) b.Invalid = true;
			}
			if (b.Opt.AfterCast != null) { try { b.Opt.AfterCast(ctx, ok); } catch (Exception ex) { SpellLogger.Warn("binding AfterCast exception isolated: " + ex.Message); } }
			return ok;
		}

		// ================= 周期 / 轮询 Tick =================
		/// <summary>每逻辑帧调用（MagicGameplay.UpdateFrame 已接入）；驱动 Interval 与 ConditionPoll。事件触发通过 Notify* 立即执行。</summary>
		public static void Tick(object board)
		{
			BoardState state = For(board, false); if (state == null) return;
			int now = SpellSystem.GetCurrentTick(board); state.UpdateBudget(now);
			using var snap = new BindingBatch(state);
			int first = 0;
			if (state.NextDueId != 0)
				for (int i = 0; i < snap.Length; i++)
					if (snap[i].Id == state.NextDueId) { first = i; break; }
			state.NextDueId = 0;
			object aimedEntity = null;
			SpellAimPoint liveAim = default;
			int position = first;
			bool invalidated = false;
			for (int i = 0; i < snap.Length; i++)
			{
				Binding b = snap[position];
				if (++position == snap.Length) position = 0;
				if (b.Invalid || b.Busy) continue;
				if (b.Bound.Kind == SpellEntityKind.Zombie && ModWaveApi.IsNonGameplayZombie(b.RawKey))
				{
					b.Invalid = true; invalidated = true; continue;
				}
				if (!b.Bound.IsValid)
				{
					// 死亡事件应已同步派发；这里只清理没有 Death 监听或错过事件的失效绑定。
					b.Invalid = true; invalidated = true; continue;
				}
				// 死亡动画先于 Death 事件。保留绑定供亡语触发，暂停周期和条件轮询，避免同一帧重复施法。
				if (b.Bound.Kind == SpellEntityKind.Zombie && (!b.Bound.Zombie.IsAlive || b.Bound.Health <= 0))
					continue;
				bool intervalDue = (b.Opt.Triggers & SpellBindingTriggers.Interval) != 0 && b.Opt.IntervalTicks > 0 && b.NextTick >= 0 && now >= b.NextTick;
				bool condDue = (b.Opt.Triggers & SpellBindingTriggers.ConditionPoll) != 0 && b.NextConditionTick >= 0 && now >= b.NextConditionTick;
				// 到期前不读取位置/重建 LastAim：带 AimFactory 的绑定实际触发时由工厂（及 FireCore 兜底）取点，
				// 未到期时的 LastAim 刷新不参与任何结果。没有 AimFactory 的旧/第三方绑定保留逐 tick 位置跟踪语义。
				if (!intervalDue && !condDue && b.Opt.AimFactory != null) continue;
				// 连续绑定在同一只僵尸上的法术共享位置。任何施法尝试都可能经回调改变坐标。
				if (aimedEntity == null || !ReferenceEquals(aimedEntity, b.RawKey))
				{
					liveAim = AimFromTarget(b.Board, b.Bound);
					aimedEntity = b.Bound.Kind == SpellEntityKind.Zombie ? b.RawKey : null;
				}
				if (liveAim.Valid) { b.LastAim = liveAim; b.HasLastAim = true; }
				if (!intervalDue && !condDue) continue;
				if (state.Full)
				{
					// 不推进未处理项的到期时间。下次从第一个未得到配额的绑定继续。
					if (state.NextDueId == 0) state.NextDueId = b.Id;
					continue;
				}
				if (intervalDue)
				{
					int jitter = b.Opt.JitterTicks > 0 && b.JitterRng != null ? b.JitterRng.Next(0, b.Opt.JitterTicks + 1) : 0;
					b.NextTick = now + Math.Max(1, b.Opt.IntervalTicks) + jitter;
				}
				if (condDue) b.NextConditionTick = now + Math.Max(1, b.Opt.ConditionIntervalTicks);
				SpellBindingTriggers trigger = intervalDue ? SpellBindingTriggers.Interval : SpellBindingTriggers.ConditionPoll;
				aimedEntity = null;
				TryFire(b, trigger, b.Bound, default(SpellTarget), null, trigger == SpellBindingTriggers.Interval ? "interval" : "condition_poll");
				if (b.Invalid) invalidated = true;
			}
			if (invalidated) lock (sGate) state.RemoveAll(b => b.Invalid);
		}

		// ================= 事件触发（亡语/受伤/子弹命中/自定义） =================
		private static int NotifyRaw(object board, SpellBindingTriggers trigger, SpellEntityKind? kind, object raw, SpellTarget eventTarget, object payload, string eventName, object hitZombie = null)
		{
			if (board == null || sDepth >= MaxDepth) return 0;
			if (kind == SpellEntityKind.Zombie && raw != null && ModWaveApi.IsNonGameplayZombie(raw)) return 0;
			BoardState state = For(board, false); if (state == null) return 0;
			int fired = 0;
			using var snap = new BindingBatch(state, trigger, raw);
			if (snap.Length == 0) return 0;
			if (hitZombie != null) eventTarget = FindRawTarget(board, SpellEntityKind.Zombie, hitZombie);
			SpellTarget eventSource = kind.HasValue ? FindRawTarget(board, kind.Value, raw) : default;
			sDepth++;
			try
			{
				for (int i = 0; i < snap.Length; i++)
				{
					Binding b = snap[i]; if (b.Invalid || b.Busy || (b.Opt.Triggers & trigger) == 0) continue;
					if (trigger == SpellBindingTriggers.CustomEvent)
					{
						if (string.IsNullOrEmpty(b.Opt.CustomEventName) || !string.Equals(b.Opt.CustomEventName, eventName, StringComparison.OrdinalIgnoreCase)) continue;
						if (raw != null && !ReferenceEquals(b.RawKey, raw)) continue;
					}
					else
					{
						if (raw != null && !ReferenceEquals(b.RawKey, raw)) continue;
						if (raw == null) continue;
					}
					bool ok = TryFire(b, trigger, eventSource, eventTarget, payload, eventName);
					if (ok) fired++;
					if (trigger == SpellBindingTriggers.Death || (ok && b.Opt.RemoveOnTrigger) || b.Invalid)
					{
						b.Invalid = true;
						lock (sGate) state.Remove(b);
					}
				}
			}
			finally { sDepth--; }
			return fired;
		}
		/// <summary>引擎/第三方显式触发绑定事件；eventName 可自定义，source 用于匹配绑定对象（无效时匹配所有 CustomEvent 绑定同事件名）。</summary>
		public static int NotifyCustomEvent(object board, string eventName, SpellTarget source = default(SpellTarget), object payload = null, SpellTarget eventTarget = default(SpellTarget))
		{
			if (string.IsNullOrEmpty(eventName)) return 0;
			object raw = source.IsValid ? RawOf(source) : null;
			if (source.IsValid && raw == null) return 0;
			return NotifyRaw(board, SpellBindingTriggers.CustomEvent, source.IsValid ? source.Kind : null, raw, eventTarget, payload, eventName);
		}
		public static void NotifyPlantDied(object board, object rawPlant) { NotifyRaw(board, SpellBindingTriggers.Death, SpellEntityKind.Plant, rawPlant, default(SpellTarget), null, "plant_died"); }
		public static void NotifyZombieDied(object board, object rawZombie) { NotifyRaw(board, SpellBindingTriggers.Death, SpellEntityKind.Zombie, rawZombie, default(SpellTarget), null, "zombie_died"); }
		public static void NotifyPlantSpawned(object board, object rawPlant) { NotifyRaw(board, SpellBindingTriggers.Spawn, SpellEntityKind.Plant, rawPlant, default(SpellTarget), null, "plant_spawned"); }
		public static void NotifyZombieSpawned(object board, object rawZombie) { NotifyRaw(board, SpellBindingTriggers.Spawn, SpellEntityKind.Zombie, rawZombie, default(SpellTarget), null, "zombie_spawned"); }
		public static void NotifyZombieDamaged(object board, object rawZombie, object payload = null) { NotifyRaw(board, SpellBindingTriggers.Damaged, SpellEntityKind.Zombie, rawZombie, default(SpellTarget), payload, "zombie_damaged"); }
		public static void NotifyPlantDamaged(object board, object rawPlant, object payload = null) { NotifyRaw(board, SpellBindingTriggers.Damaged, SpellEntityKind.Plant, rawPlant, default(SpellTarget), payload, "plant_damaged"); }
		public static void NotifyProjectileHit(object board, object rawProjectile, object rawTargetZombie = null, object payload = null)
		{
			NotifyRaw(board, SpellBindingTriggers.ProjectileHit, SpellEntityKind.Projectile, rawProjectile, default, payload, "projectile_hit", rawTargetZombie);
		}
		public static void NotifyPlantProducedSun(object board, object rawPlant, object payload = null) { NotifyRaw(board, SpellBindingTriggers.PlantProducedSun, SpellEntityKind.Plant, rawPlant, default(SpellTarget), payload, "plant_produced_sun"); }

		/// <summary>主动点击绑定：第三方/UI 点击绑定的对象时调用；校验主动权限（被动法术也可脚本显式触发），强制在对象有效时使用其为施法者。
		/// 若该对象上存在同法术且 CountActiveCasts=true 的有效绑定，则先执行各绑定的 BeforeCast（可通过 ctx.Cancel 取消），成功施法后累加绑定 CastsDone、受 MaxCasts 限制并回调 AfterCast；无匹配绑定则直接施法。</summary>
		public static bool CastActive(object board, SpellTarget target, SpellDefinition spell, SpellAimPoint aim = default(SpellAimPoint), SpellCaster caster = null, SpellTargetSelector selector = null)
		{
			if (board == null || spell == null || !spell.IsActive || !target.IsValid) return false;
			if (spell.EffectiveActivation == SpellActivationMode.Passive && (spell.IsZombieBound || !spell.IsUsableBy(SpellUsageFlags.Player))) return false;
			SpellAimPoint realAim = aim.Valid ? aim : AimFromTarget(new SpellBoard(board), target);
			SpellCaster realCaster = caster ?? new EntityCaster { Target = target };
			int now = SpellSystem.GetCurrentTick(board);
			object raw = RawOf(target);
			List<Binding> matched = new List<Binding>();
			BoardState state = For(board, false);
			if (state != null && raw != null)
			{
				lock (sGate)
				{
					foreach (Binding b in state.Bindings)
					{
						if (b == null || b.Def == null || b.Opt == null || !b.Opt.CountActiveCasts) continue;
						if (!ReferenceEquals(b.Def, spell) && (string.IsNullOrEmpty(spell.Id) || !string.Equals(b.Def.Id, spell.Id, StringComparison.OrdinalIgnoreCase))) continue;
						if (!ReferenceEquals(b.RawKey, raw)) continue;
						if (b.Busy) return false;
						if (b.Invalid || !b.Def.IsActive) continue;
						if (now < b.ReadyTick || (b.Opt.MaxCasts > 0 && b.CastsDone >= b.Opt.MaxCasts)) return false;
						matched.Add(b);
					}
					state.RemoveAll(b => b.Invalid && !b.Busy);
				}
			}
			if (matched.Count == 0) return SpellSystem.TryCast(board, spell, realCaster, realAim, selector, out _);
			state.UpdateBudget(now);
			if (state.Full || sDepth >= MaxDepth) return false;
			foreach (var b in matched) b.Busy = true;
			state.Reserved++;
			sDepth++;
			bool success = false;
			try { return success = CastActiveCore(board, spell, realCaster, realAim, selector, now, matched); }
			finally
			{
				sDepth--;
				state.Reserved--;
				if (success) state.Successful++;
				sCastsThisTick = state.Successful;
				foreach (var b in matched) b.Busy = false;
				lock (sGate) state.RemoveAll(b => b.Invalid && !b.Busy);
			}
		}

		private static bool CastActiveCore(object board, SpellDefinition spell, SpellCaster realCaster, SpellAimPoint realAim,
			SpellTargetSelector selector, int now, List<Binding> matched)
		{
			List<KeyValuePair<Binding, SpellBindingContext>> contexts = new List<KeyValuePair<Binding, SpellBindingContext>>();
			foreach (Binding b in matched)
			{
				SpellBindingContext ctx = new SpellBindingContext
				{
					BindingId = b.Id, BoardObject = b.BoardObject, Board = b.Board, Bound = b.Bound, Spell = b.Def, Trigger = SpellBindingTriggers.None,
					EventSource = b.Bound, EventName = "active", CurrentTick = now, CastsDone = b.CastsDone
				};
				try { if (b.Opt.BeforeCast != null) b.Opt.BeforeCast(ctx); }
				catch (Exception ex) { SpellLogger.Warn("binding CastActive BeforeCast exception isolated: " + ex.Message); }
				if (ctx.Cancelled || b.Invalid || !b.Def.IsActive) return false;
				contexts.Add(new KeyValuePair<Binding, SpellBindingContext>(b, ctx));
			}
			SpellCast cast;
			Dictionary<string, object> initVars = matched.Count > 0 ? new Dictionary<string, object>(StringComparer.Ordinal) { ["bindingCasts"] = matched[0].CastsDone } : null;
			bool ok = SpellSystem.TryCast(board, spell, realCaster, realAim, selector, out cast, initVars);
			foreach (KeyValuePair<Binding, SpellBindingContext> kv in contexts)
			{
				Binding b = kv.Key; SpellBindingContext ctx = kv.Value;
				if (ok)
				{
					b.CastsDone++; ctx.CastsDone = b.CastsDone; b.ReadyTick = now + Math.Max(0, b.Opt.CooldownTicks);
					if (b.Opt.MaxCasts > 0 && b.CastsDone >= b.Opt.MaxCasts)
					{
						b.Invalid = true;
					}
				}
				if (b.Opt.AfterCast != null) { try { b.Opt.AfterCast(ctx, ok); } catch (Exception ex) { SpellLogger.Warn("binding CastActive AfterCast exception isolated: " + ex.Message); } }
			}
			return ok;
		}

		// ================= 持久化：第三方工厂 + 自动重建 =================
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static bool RegisterPersistFactory(string persistId, Func<SpellBindingRestoreContext, SpellBindingOptions> factory)
		{
			if (string.IsNullOrWhiteSpace(persistId) || factory == null) return false;
			string owner = OwnerOfCaller(Assembly.GetCallingAssembly()); string key = persistId.Trim();
			lock (sGate)
			{
				FactoryEntry old; if (sFactories.TryGetValue(key, out old) && old != null && !string.Equals(old.OwnerId, owner, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("spell binding persistId collision: " + key);
				sFactories[key] = new FactoryEntry { OwnerId = owner, PersistId = key, Factory = factory };
			}
			ResolvePendingRestores(key);
			return true;
		}
		public static bool UnregisterPersistFactory(string persistId, string ownerId = null)
		{
			if (string.IsNullOrWhiteSpace(persistId)) return false;
			string key = persistId.Trim();
			lock (sGate)
			{
				FactoryEntry e; if (!sFactories.TryGetValue(key, out e)) return false; if (ownerId != null && !string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)) return false;
				sFactories.Remove(e.PersistId);
				sPendingRestores.RemoveAll(p => p != null && p.Snapshot != null && string.Equals(p.Snapshot.PersistId, key, StringComparison.OrdinalIgnoreCase));
				return true;
			}
		}
		public static List<SpellBindingSnapshot> ExportSnapshots(object board)
		{
			List<SpellBindingSnapshot> list = new List<SpellBindingSnapshot>(); if (board == null) return list;
			BoardState state = For(board, false); if (state == null) return list;
			int now = SpellSystem.GetCurrentTick(board); Binding[] snap; lock (sGate) snap = state.Bindings.ToArray();
			foreach (Binding b in snap)
			{
				if (b.Invalid || !b.Opt.PersistAcrossSave || string.IsNullOrEmpty(b.Opt.PersistId) || !b.Bound.IsValid) continue;
				SpellBindingSnapshot s = new SpellBindingSnapshot
				{
					PersistId = b.Opt.PersistId, SpellId = b.Def.Id, OwnerId = b.OwnerId, Triggers = (int)b.Opt.Triggers, IntervalTicks = b.Opt.IntervalTicks, InitialDelayTicks = b.Opt.InitialDelayTicks,
					JitterTicks = b.Opt.JitterTicks, MaxCasts = b.Opt.MaxCasts, CooldownTicks = b.Opt.CooldownTicks, ConditionIntervalTicks = b.Opt.ConditionIntervalTicks,
					RemoveOnTrigger = b.Opt.RemoveOnTrigger, PersistAcrossSave = b.Opt.PersistAcrossSave, CountActiveCasts = b.Opt.CountActiveCasts, ConditionIds = new List<string>(b.Opt.ConditionIds), CustomEventName = b.Opt.CustomEventName,
					CastsDone = b.CastsDone, NextTickIn = b.NextTick >= 0 ? Math.Max(0, b.NextTick - now) : -1, NextConditionIn = b.NextConditionTick >= 0 ? Math.Max(0, b.NextConditionTick - now) : -1,
					ReadyIn = b.ReadyTick > now ? b.ReadyTick - now : 0, JitterSeed = b.JitterSeed, EntityKind = (int)b.Bound.Kind
				};
				s.RequiresFactory = (b.Opt != null) && ((b.Opt.Conditions != null && b.Opt.Conditions.Count > 0) || b.Opt.CasterFactory != null || b.Opt.AimFactory != null
					|| b.Opt.Selector != null || b.Opt.BeforeCast != null || b.Opt.AfterCast != null);
				if (b.Bound.Kind == SpellEntityKind.Plant) s.EntitySaveId = ModSaveApi.GetEntitySaveId(b.Bound.Plant.Plant);
				else if (b.Bound.Kind == SpellEntityKind.Zombie) s.EntitySaveId = ModSaveApi.GetEntitySaveId(b.Bound.Zombie.Zombie);
				else if (b.Bound.Kind == SpellEntityKind.GridItem && b.Bound.GridItem != null) { s.EntityDefinitionId = b.Bound.GridItem.DefinitionId; s.EntityGridX = b.Bound.GridItem.GridX; s.EntityGridY = b.Bound.GridItem.GridY; }
				else continue;
				list.Add(s);
			}
			return list;
		}
		/// <summary>尚未等到 PersistFactory 注册而延迟恢复的绑定数量（工厂注册后会自动补建）。</summary>
		public static int PendingRestoreCount { get { lock (sGate) return sPendingRestores.Count; } }
		/// <summary>
		/// 恢复读档绑定。带运行时委托（条件谓词、自定义施法者/瞄点/选择器、BeforeCast/AfterCast）的绑定（RequiresFactory=true，旧存档缺省也按 true）必须由已注册的 PersistFactory 重建完整 SpellBindingOptions；
		/// 找不到工厂时绝不退化成「丢失条件/委托的无条件绑定」，而是进入延迟队列等待工厂注册（RegisterPersistFactory 时自动补建）；工厂抛出异常同样延迟且记录警告。
		/// 仅 RequiresFactory=false 的纯标量绑定（如普通 Interval）才允许无工厂自动重建。工厂提供的选项与快照标量参数用 ApplySnapshotRuntimeOptions 合并，快照运行参数权威。
		/// </summary>
		public static int RestoreSnapshots(object board, IEnumerable<SpellBindingSnapshot> snapshots)
		{
			if (board == null || snapshots == null) return 0; SpellBoard sb = new SpellBoard(board); if (!sb.IsValid) return 0; int now = SpellSystem.GetCurrentTick(board); int restored = 0;
			foreach (SpellBindingSnapshot s in snapshots)
			{
				if (s == null || string.IsNullOrEmpty(s.PersistId) || string.IsNullOrEmpty(s.SpellId)) continue;
				SpellDefinition def = MagicSpellCatalog.Get(s.SpellId); if (def == null || !def.IsActive) continue;
				SpellTarget target = default(SpellTarget);
				if (s.EntityKind == (int)SpellEntityKind.Plant) { foreach (SpellTarget tp in sb.GetPlants()) if (ModSaveApi.GetEntitySaveId(tp.Plant.Plant) == s.EntitySaveId) { target = tp; break; } }
				else if (s.EntityKind == (int)SpellEntityKind.Zombie) { foreach (SpellTarget tz in sb.GetZombies()) if (ModSaveApi.GetEntitySaveId(tz.Zombie.Zombie) == s.EntitySaveId) { target = tz; break; } }
				else if (s.EntityKind == (int)SpellEntityKind.GridItem) { foreach (SpellTarget tg in sb.GetGridItems()) if (tg.GridItem != null && string.Equals(tg.GridItem.DefinitionId, s.EntityDefinitionId, StringComparison.OrdinalIgnoreCase) && tg.GridItem.GridX == s.EntityGridX && tg.GridItem.GridY == s.EntityGridY) { target = tg; break; } }
				if (!target.IsValid) continue;
				SpellBindingOptions opt = null;
				Func<SpellBindingRestoreContext, SpellBindingOptions> factory = null; string factoryError = null;
				lock (sGate) { FactoryEntry fe; if (sFactories.TryGetValue(s.PersistId, out fe) && fe != null) factory = fe.Factory; }
				if (factory == null)
				{
					if (s.RequiresFactory) { QueuePendingRestore(board, s); continue; }
					// 原绑定全部为可序列化标量配置（无自定义条件/施法者/瞄点/前后回调），无工厂时可安全自动重建。
					opt = new SpellBindingOptions();
				}
				else
				{
					try { opt = factory(new SpellBindingRestoreContext { BoardObject = board, Bound = target, Spell = def, Snapshot = s }); }
					catch (Exception ex) { factoryError = ex.Message; }
				}
				if (opt == null)
				{
					if (s.RequiresFactory)
					{
						QueuePendingRestore(board, s);
						SpellLogger.Warn("binding restore deferred: persist factory for '" + s.PersistId + "' " + (factoryError != null ? "threw: " + factoryError : "returned null"));
						continue;
					}
					// 标量型绑定工厂失败时仍可无损回退到纯标量重建。
					if (factoryError != null) SpellLogger.Warn("binding restore factory failed for scalar-only binding '" + s.PersistId + "', using scalar rebuild: " + factoryError);
					opt = new SpellBindingOptions();
				}
				ApplySnapshotRuntimeOptions(opt, s);
				Binding restore = new Binding { CastsDone = s.CastsDone, NextTick = s.NextTickIn >= 0 ? now + s.NextTickIn : -1, NextConditionTick = s.NextConditionIn >= 0 ? now + s.NextConditionIn : -1, ReadyTick = now + Math.Max(0, s.ReadyIn), JitterSeed = s.JitterSeed, HasLastAim = s.Triggers == 0 };
				SpellBindingHandle h = BindCore(board, target, def, opt, string.IsNullOrEmpty(s.OwnerId) ? "unknown" : s.OwnerId, restore);
				if (h != null) restored++;
			}
			return restored;
		}

		/// <summary>工厂负责重建不可序列化的委托（Conditions/CasterFactory/AimFactory/BeforeCast/AfterCast 等）；快照负责权威的持久化标量运行参数，两者合并。</summary>
		private static void ApplySnapshotRuntimeOptions(SpellBindingOptions opt, SpellBindingSnapshot s)
		{
			if (opt == null || s == null) return;
			opt.Triggers = (SpellBindingTriggers)s.Triggers;
			opt.IntervalTicks = s.IntervalTicks;
			opt.InitialDelayTicks = s.InitialDelayTicks;
			opt.JitterTicks = s.JitterTicks;
			opt.MaxCasts = s.MaxCasts;
			opt.CooldownTicks = s.CooldownTicks;
			opt.ConditionIntervalTicks = s.ConditionIntervalTicks;
			opt.RemoveOnTrigger = s.RemoveOnTrigger;
			opt.CustomEventName = s.CustomEventName ?? string.Empty;
			opt.PersistAcrossSave = s.PersistAcrossSave;
			opt.PersistId = s.PersistId;
			opt.CountActiveCasts = s.CountActiveCasts;
			if (opt.ConditionIds == null) opt.ConditionIds = new List<string>();
			if (s.ConditionIds != null) foreach (string id in s.ConditionIds) if (!string.IsNullOrEmpty(id) && !opt.ConditionIds.Contains(id)) opt.ConditionIds.Add(id);
		}

		private static void QueuePendingRestore(object board, SpellBindingSnapshot s)
		{
			if (board == null || s == null) return;
			bool already = false;
			lock (sGate)
			{
				for (int i = 0; i < sPendingRestores.Count; i++)
				{
					PendingRestore p = sPendingRestores[i];
					if (p == null || p.Snapshot == null || p.BoardRef == null) continue;
					if (!ReferenceEquals(p.BoardRef.Target, board)) continue;
					if (!string.Equals(p.Snapshot.PersistId, s.PersistId, StringComparison.OrdinalIgnoreCase) || p.Snapshot.EntityKind != s.EntityKind || p.Snapshot.EntitySaveId != s.EntitySaveId) continue;
					already = true; break;
				}
				if (!already) sPendingRestores.Add(new PendingRestore { BoardRef = new WeakReference(board), Snapshot = s });
			}
			if (!already) SpellLogger.Warn("binding restore deferred: no persist factory registered for '" + s.PersistId + "' (entityKind=" + s.EntityKind + ", saveId=" + s.EntitySaveId + "); waiting for RegisterPersistFactory");
		}

		/// <summary>PersistFactory 注册后自动补建之前因缺工厂而延迟的读档绑定；棋盘已回收/目标实体已不存在则丢弃。</summary>
		private static void ResolvePendingRestores(string persistId)
		{
			if (string.IsNullOrWhiteSpace(persistId)) return;
			List<PendingRestore> due = new List<PendingRestore>();
			lock (sGate)
			{
				for (int i = sPendingRestores.Count - 1; i >= 0; i--)
				{
					PendingRestore p = sPendingRestores[i];
					if (p == null || p.Snapshot == null) { sPendingRestores.RemoveAt(i); continue; }
					if (!string.Equals(p.Snapshot.PersistId, persistId, StringComparison.OrdinalIgnoreCase)) continue;
					sPendingRestores.RemoveAt(i); due.Add(p);
				}
			}
			for (int i = 0; i < due.Count; i++)
			{
				PendingRestore p = due[i]; object board = p.BoardRef != null ? p.BoardRef.Target : null;
				if (board == null) continue;
				RestoreSnapshots(board, new SpellBindingSnapshot[] { p.Snapshot });
			}
		}
		public static int Shutdown()
		{
			int n = 0; foreach (object board in BoardObjects()) n += ClearBoard(board);
			lock (sGate) { sFactories.Clear(); sPendingRestores.Clear(); } SpellBindingConditionRegistry.Clear(); sCastsThisTick = 0; sDepth = 0; return n;
		}
	}
}
