using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	public sealed class AutoCastOptions
	{
		/// <summary>首次施法延迟 tick（避免开局齐射）。</summary>
		public int InitialDelayTicks;
		/// <summary>条件谓词（为空=每周期必放）；参数为施法者代理目标。</summary>
		public Func<SpellTarget, bool> ShouldCast;
		/// <summary>相对施法者的目标查询；null=用 Definition.Query。</summary>
		public SpellTargetSelector TargetSelector;
		/// <summary>0=不限。</summary>
		public int MaxCasts;
		/// <summary>随机抖动范围 ±ticks（确定性种子，回放兼容）。</summary>
		public int JitterTicks;
		/// <summary>施法者死亡即注销（默认 true）。</summary>
		public bool CancelOnCasterDeath = true;
		/// <summary>持久化键（非空时进入法术运行态存档；读档由宿主按该键重建代理）。空=仅本局运行时。</summary>
		public string PersistId = string.Empty;
		/// <summary>达到 MaxCasts 或自动注销时回调（如传送门墓碑耗尽自毁）；不持久化，读档由工厂重建。</summary>
		public Action<SpellTarget> OnExhausted;
	}

	/// <summary>自动施法可序列化快照（委托不入档，按 PersistId 重建）。</summary>
	public sealed class AutoCastSnapshot
	{
		public string PersistId = string.Empty;
		public string SpellId = string.Empty;
		public string OwnerId = string.Empty;
		public int EntityKind;
		public int EntitySaveId;
		public string EntityDefinitionId = string.Empty;
		public int EntityGridX = -1, EntityGridY = -1;
		public int IntervalTicks;
		public int InitialDelayTicks;
		public int MaxCasts;
		public int JitterTicks;
		public int NextTick;
		public int CastsDone;
		public int JitterSeed;
		public bool CancelOnCasterDeath = true;
	}

	public sealed class AutoCastInfo
	{
		public long Id;
		public string OwnerId = string.Empty;
		public SpellTarget Entity;
		public SpellDefinition Definition;
		public int IntervalTicks;
		public int NextTick;
		public int CastsDone;
		public int MaxCasts;
		public string PersistId = string.Empty;
	}

	/// <summary>自动施法注册表：逐 tick 倒计时，条件满足时走完整 SpellSystem.Cast 管线；同 tick 全局节流。</summary>
	public static class SpellAutoCastApi
	{
		private sealed class Handle : IDisposable
		{
			internal long Id; internal object BoardObject; internal SpellAutoCastApiImpl Impl;
			public string PersistId { get { return this.Impl != null ? this.Impl.GetPersistId(this.BoardObject, this.Id) : string.Empty; } }
			public void Dispose() { if (this.Impl != null) this.Impl.RemoveById(this.BoardObject, this.Id); this.Impl = null; }
		}
		private static readonly object sGate = new object();
		private static readonly ConditionalWeakTable<object, SpellAutoCastApiImpl> sBoards = new ConditionalWeakTable<object, SpellAutoCastApiImpl>();
		private static long sNextId;
		public static int MaxCastsPerTick = 8;
		public static int TotalCastAttempts;
		public static int ThrottledCount;
		/// <summary>自动施法回调执行期间指向当前棋盘（供 ShouldCast 查询真实战场，避免全局当前棋盘在无头测试或切关瞬间不一致）。</summary>
		public static object CurrentBoardForCallback;

		private static SpellAutoCastApiImpl For(object board, bool create)
		{
			if (board == null) return null;
			SpellAutoCastApiImpl impl;
			// ConditionalWeakTable.TryGetValue 本身线程安全：已存在时无需进入全局锁。
			if (sBoards.TryGetValue(board, out impl)) return impl;
			if (!create) return null;
			lock (sGate)
			{
				if (!sBoards.TryGetValue(board, out impl))
				{
					impl = new SpellAutoCastApiImpl(board); sBoards.Add(board, impl);
				}
			}
			return impl;
		}

		public static IDisposable Register(object theBoard, SpellTarget theEntity, SpellDefinition theDef, int theIntervalTicks, AutoCastOptions theOptions = null)
		{
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			if (board == null || theDef == null || !theDef.IsActive || theIntervalTicks <= 0 || !theEntity.IsValid) return null;
			// 主动法术由点击释放，不允许注册为自动施法；被动法术（含全部僵尸绑定）才可自动触发。
			if (theDef.EffectiveActivation != SpellActivationMode.Passive) return null;
			AutoCastOptions opt = theOptions ?? new AutoCastOptions();
			SpellAutoCastApiImpl impl = For(board, true);
			long id = System.Threading.Interlocked.Increment(ref sNextId);
			int now = SpellSystem.GetCurrentTick(board);
			AutoCastEntry r = impl.Create(id, board, theEntity, theDef, theIntervalTicks, opt, now);
			return new Handle { Id = id, BoardObject = board, Impl = impl };
		}

		/// <summary>
		/// 按 JSON autocast 模板把被动法术注册到指定对象：间隔/初始延迟/抖动/上限/等级/条件公式/持久化 Id 全部来自 SpellDefinition。
		/// 第三方在植物/僵尸/自定义物品生成回调中调用即可，无需自行拼 AutoCastOptions。
		/// </summary>
		public static IDisposable RegisterDefinition(object theBoard, SpellTarget theEntity, SpellDefinition theDef, string persistIdOverride = null, int? intervalOverride = null)
		{
			if (theDef == null || !theEntity.IsValid) return null;
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			int interval = Math.Max(1, intervalOverride ?? (theDef.HasAutoCast ? theDef.AutoCastIntervalTicks : 300));
			AutoCastOptions opt = BuildDefinitionOptions(theDef, persistIdOverride ?? (theDef.HasAutoCast ? theDef.AutoCastPersistId : string.Empty), board);
			return Register(board, theEntity, theDef, interval, opt);
		}
		/// <summary>把 JSON autocast 模板转为 AutoCastOptions（不注册；供声明式自动挂接与读档重建共用）。</summary>
		public static AutoCastOptions BuildDefinitionOptions(SpellDefinition theDef, string persistId = null, object theBoard = null)
		{
			if (theDef == null) return null;
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			int interval = Math.Max(1, theDef.HasAutoCast ? theDef.AutoCastIntervalTicks : 300);
			AutoCastOptions opt = new AutoCastOptions
			{
				InitialDelayTicks = theDef.HasAutoCast ? Math.Max(0, theDef.AutoCastInitialDelayTicks) : interval,
				JitterTicks = theDef.HasAutoCast ? Math.Max(0, theDef.AutoCastJitterTicks) : 0,
				MaxCasts = theDef.HasAutoCast ? Math.Max(0, theDef.AutoCastMaxCasts) : 0,
				PersistId = persistId ?? (theDef.HasAutoCast ? theDef.AutoCastPersistId : string.Empty),
				CancelOnCasterDeath = true
			};
			string condition = theDef.HasAutoCast ? (theDef.AutoCastCondition ?? string.Empty).Trim() : string.Empty;
			if (!string.IsNullOrEmpty(condition) && condition != "1" && condition != "true")
			{
				opt.ShouldCast = delegate(SpellTarget t)
				{
					if (!t.IsValid) return false;
					SpellCast probe = new SpellCast { Definition = theDef, BoardObject = board };
					float v;
					try { return SpellFormula.TryEvaluate(condition, SpellFormula.ContextFor(probe), out v) && Math.Abs(v) > 1e-6f; }
					catch (Exception ex) { SpellLogger.Warn("autocast condition invalid (" + theDef.Id + "): " + ex.Message); return false; }
				};
			}
			return opt;
		}

		/// <summary>按持久化快照重建（宿主按 PersistId 提供当前实体与选项工厂）；返回句柄。保留 NextTick/已完成次数。</summary>
		public static IDisposable RestoreSnapshot(object theBoard, AutoCastSnapshot theSnapshot, SpellTarget theEntity, SpellDefinition theDef, AutoCastOptions theOptions)
		{
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			if (board == null || theSnapshot == null || theDef == null || !theEntity.IsValid || theDef.IsActive == false) return null;
			if (theDef.EffectiveActivation != SpellActivationMode.Passive) return null;
			AutoCastOptions opt = theOptions ?? new AutoCastOptions();
			SpellAutoCastApiImpl impl = For(board, true);
			long id = System.Threading.Interlocked.Increment(ref sNextId);
			int restoreNow = SpellSystem.GetCurrentTick(board);
			AutoCastEntry r = impl.Create(id, board, theEntity, theDef, Math.Max(1, theSnapshot.IntervalTicks), opt, restoreNow);
			// snapshot.NextTick 是相对存档时刻的剩余 tick（跨进程/读档后帧计数会重置）。
			r.NextTick = restoreNow + Math.Max(0, theSnapshot.NextTick);
			r.CastsDone = Math.Max(0, theSnapshot.CastsDone);
			r.JitterSeed = theSnapshot.JitterSeed;
			r.JitterRng = new Random(theSnapshot.JitterSeed);
			r.Options.PersistId = theSnapshot.PersistId;
			r.Options.MaxCasts = theSnapshot.MaxCasts;
			r.Options.InitialDelayTicks = theSnapshot.InitialDelayTicks;
			r.Options.JitterTicks = theSnapshot.JitterTicks;
			r.Options.CancelOnCasterDeath = theSnapshot.CancelOnCasterDeath;
			return new Handle { Id = id, BoardObject = board, Impl = impl };
		}

		public static bool Unregister(SpellTarget theEntity)
		{
			if (!theEntity.IsValid) return false;
			string key = EntityKey(theEntity);
			int removed = 0;
			foreach (object board in EnumerateBoardObjects())
			{
				SpellAutoCastApiImpl impl = For(board, false);
				if (impl != null) removed += impl.RemoveByEntity(key);
			}
			return removed > 0;
		}

		public static int UnregisterByOwner(string theOwnerId)
		{
			if (string.IsNullOrEmpty(theOwnerId)) return 0;
			int n = 0;
			foreach (object board in EnumerateBoardObjects())
			{
				SpellAutoCastApiImpl impl = For(board, false);
				if (impl != null) n += impl.RemoveByOwner(theOwnerId);
			}
			return n;
		}

		private static IEnumerable<object> EnumerateBoardObjects()
		{
			List<object> list = new List<object>();
			lock (sGate) foreach (KeyValuePair<object, SpellAutoCastApiImpl> kv in sBoards) list.Add(kv.Key);
			return list;
		}

		internal static string EntityKey(SpellTarget t)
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

		public static AutoCastInfo[] GetAll(object theBoard)
		{
			SpellAutoCastApiImpl impl = For(theBoard ?? ModDebugApi.CurrentBoard, false);
			return impl != null ? impl.SnapshotInfo() : new AutoCastInfo[0];
		}

		internal static bool HasRegistration(object board, SpellTarget entity, SpellDefinition definition)
		{
			SpellAutoCastApiImpl impl = For(board, false);
			return impl != null && impl.HasRegistration(SpellBindings.RawOf(entity), definition);
		}

		public static AutoCastSnapshot[] ExportSnapshots(object theBoard)
		{
			SpellAutoCastApiImpl impl = For(theBoard ?? ModDebugApi.CurrentBoard, false);
			return impl != null ? impl.Export() : new AutoCastSnapshot[0];
		}

		public static int ClearBoard(object theBoard)
		{
			SpellAutoCastApiImpl impl = For(theBoard, false);
			if (impl == null) return 0;
			int n = impl.Clear();
			lock (sGate) sBoards.Remove(theBoard);
			return n;
		}

		public static int Shutdown()
		{
			int n = 0;
			foreach (object b in EnumerateBoardObjects().ToArray()) n += ClearBoard(b);
			return n;
		}

		internal static void Tick(object theBoard, int theNow)
		{
			SpellAutoCastApiImpl impl = For(theBoard, false);
			if (impl != null) impl.Tick(theNow);
		}
	}

	internal sealed class AutoCastEntry
	{
		public bool Exhausted => Options.MaxCasts > 0 && CastsDone >= Options.MaxCasts;
		public long Id;
		public string OwnerId;
		public SpellTarget Entity;
		public SpellDefinition Definition;
		public int IntervalTicks;
		public AutoCastOptions Options;
		public int NextTick;
		public int CastsDone;
		public Random JitterRng;
		public int JitterSeed;
		public string EntityKey;
	}

	internal sealed class SpellAutoCastApiImpl
	{
		private static int StableHash(string text)
		{
			unchecked { int h = 17; if (text != null) for (int i = 0; i < text.Length; i++) h = h * 31 + text[i]; return h; }
		}
		private readonly object mBoard;
		private readonly List<AutoCastEntry> mEntries = new List<AutoCastEntry>();
		private readonly object mGate = new object();
		public SpellAutoCastApiImpl(object board) { this.mBoard = board; }

		// 已耗尽的声明式条目仍占用该实体的注册位，直到实体失效、清理或卸载。
		public bool HasRegistration(object raw, SpellDefinition definition)
		{
			if (raw == null) return false;
			lock (this.mGate)
				foreach (AutoCastEntry e in this.mEntries)
					if (ReferenceEquals(raw, SpellBindings.RawOf(e.Entity)) &&
						string.Equals(e.Definition.Id, definition.Id, StringComparison.OrdinalIgnoreCase))
					{
						// 同 ID 热更新沿用原有次数和下次施法时间。
						if (!ReferenceEquals(e.Definition, definition))
						{
							e.Definition = definition;
							e.IntervalTicks = Math.Max(1, definition.AutoCastIntervalTicks);
							e.Options = SpellAutoCastApi.BuildDefinitionOptions(definition, e.Options.PersistId, this.mBoard);
						}
						return true;
					}
			return false;
		}

		public AutoCastEntry Create(long id, object board, SpellTarget entity, SpellDefinition def, int interval, AutoCastOptions opt, int nextTick)
		{
			lock (this.mGate)
			{
				AutoCastEntry e = new AutoCastEntry();
				e.Id = id; e.OwnerId = def.OwnerId ?? ModContext.ResolveOwner(typeof(SpellAutoCastApi).Assembly).Id;
				e.Entity = entity; e.Definition = def; e.IntervalTicks = interval; e.Options = opt; e.EntityKey = SpellAutoCastApi.EntityKey(entity);
				e.NextTick = nextTick + Math.Max(0, opt.InitialDelayTicks);
				e.JitterSeed = unchecked((int)(e.NextTick * 31L + id * 17L + StableHash(def.Id) + StableHash(e.EntityKey)));
				e.JitterRng = new Random(e.JitterSeed);
				if (opt.JitterTicks > 0) e.NextTick += e.JitterRng.Next(-opt.JitterTicks, opt.JitterTicks + 1);
				if (e.NextTick < nextTick) e.NextTick = nextTick;
				this.mEntries.Add(e);
				return e;
			}
		}

		public string GetPersistId(object board, long id) { lock (this.mGate) { AutoCastEntry e = this.mEntries.FirstOrDefault(x => x.Id == id); return e != null ? e.Options.PersistId ?? string.Empty : string.Empty; } }
		public void RemoveById(object board, long id) { lock (this.mGate) this.mEntries.RemoveAll(x => x.Id == id); }
		public int RemoveByEntity(string key) { lock (this.mGate) return this.mEntries.RemoveAll(x => x.EntityKey == key); }
		public int RemoveByOwner(string owner) { lock (this.mGate) return this.mEntries.RemoveAll(x => string.Equals(x.OwnerId, owner, StringComparison.OrdinalIgnoreCase)); }
		public int Clear() { lock (this.mGate) { int n = this.mEntries.Count; this.mEntries.Clear(); return n; } }

		public void Tick(int now)
		{
			// 绝大多数棋盘没有自动施法条目：不创建 due 列表、不查法术运行时。
			lock (this.mGate) { if (this.mEntries.Count == 0) return; }
			SpellSystem.BoardRuntime srt = SpellSystem.GetRuntime(this.mBoard, true);
			if (srt != null) srt.CurrentTick = now;
			List<AutoCastEntry> due = new List<AutoCastEntry>();
			lock (this.mGate)
			{
				// 四路注销：实体移除/死亡、施法者死亡、定义停用、MOD 卸载（RemoveByOwner/Shutdown）。
				for (int i = this.mEntries.Count - 1; i >= 0; i--)
				{
					AutoCastEntry e = this.mEntries[i];
					// 自动施法者就是被绑定实体本身，因此实体失效总是注销；CancelOnCasterDeath 仅为旧存档字段保留（不再形成自相矛盾的双条件）。
					bool dead = !e.Entity.IsValid;
					if (dead || e.Definition == null || !e.Definition.IsActive) { this.mEntries.RemoveAt(i); continue; }
				}
				foreach (AutoCastEntry e in this.mEntries) if (!e.Exhausted && now >= e.NextTick) due.Add(e);
				due.Sort((a, b) => a.NextTick != b.NextTick ? a.NextTick.CompareTo(b.NextTick) : a.Id.CompareTo(b.Id));
			}
			int cap = Math.Max(1, SpellAutoCastApi.MaxCastsPerTick);
			int processed = 0;
			for (int i = 0; i < due.Count; i++)
			{
				AutoCastEntry e = due[i];
				if (processed >= cap)
				{
					// 保留原到期时间，下一帧优先处理等待最久的条目。
					SpellAutoCastApi.ThrottledCount++;
					continue;
				}
				processed++;
				bool ok = true;
				if (e.Options.ShouldCast != null)
				{
					object prevCb = SpellAutoCastApi.CurrentBoardForCallback;
					SpellAutoCastApi.CurrentBoardForCallback = this.mBoard;
					try { ok = e.Options.ShouldCast(e.Entity); } catch (Exception ex) { SpellLogger.Warn("AutoCast ShouldCast exception: " + ex.Message); ok = false; }
					finally { SpellAutoCastApi.CurrentBoardForCallback = prevCb; }
				}
				int after = now + Math.Max(1, e.IntervalTicks);
				if (e.Options.JitterTicks > 0) after += e.JitterRng.Next(-e.Options.JitterTicks, e.Options.JitterTicks + 1);
				lock (this.mGate) { e.NextTick = Math.Max(now + 1, after); }
				if (!ok) continue;
				SpellAutoCastApi.TotalCastAttempts++;
				SpellAimPoint aim = new SpellAimPoint { Valid = true, Row = e.Entity.Row, Col = e.Entity.Col, X = e.Entity.X, Y = e.Entity.Y };
				SpellCaster caster = new EntityCaster { Target = e.Entity };
				SpellCast cast;
				bool castOk = SpellSystem.TryCast(this.mBoard, e.Definition, caster, aim, e.Options.TargetSelector, out cast);
				if (castOk)
				{
					bool remove = false;
					lock (this.mGate) { e.CastsDone++; if (e.Options.MaxCasts > 0 && e.CastsDone >= e.Options.MaxCasts) remove = true; }
					if (remove)
					{
						if (!e.Definition.HasDeclarativeAutoCast) lock (this.mGate) this.mEntries.Remove(e);
						if (e.Options.OnExhausted != null) { try { e.Options.OnExhausted(e.Entity); } catch (Exception ex) { SpellLogger.Warn("AutoCast OnExhausted exception: " + ex.Message); } }
					}
				}
			}
		}

		public AutoCastInfo[] SnapshotInfo()
		{
			lock (this.mGate) return this.mEntries.Where(e => !e.Exhausted).Select(e => new AutoCastInfo { Id = e.Id, OwnerId = e.OwnerId, Entity = e.Entity, Definition = e.Definition, IntervalTicks = e.IntervalTicks, NextTick = e.NextTick, CastsDone = e.CastsDone, MaxCasts = e.Options.MaxCasts, PersistId = e.Options.PersistId ?? string.Empty }).ToArray();
		}

		public AutoCastSnapshot[] Export()
		{
			lock (this.mGate)
			{
				List<AutoCastSnapshot> list = new List<AutoCastSnapshot>();
				foreach (AutoCastEntry e in this.mEntries)
				{
					if (string.IsNullOrEmpty(e.Options.PersistId) || !e.Entity.IsValid) continue;
					AutoCastSnapshot s = new AutoCastSnapshot();
					s.PersistId = e.Options.PersistId; s.SpellId = e.Definition.Id; s.OwnerId = e.OwnerId;
					s.EntityKind = (int)e.Entity.Kind;
					s.EntitySaveId = ModSaveApi.GetEntitySaveId(SpellBindings.RawOf(e.Entity));
					if (e.Entity.Kind == SpellEntityKind.Coin && e.Entity.Coin != null)
					{
						s.EntityDefinitionId = e.Entity.Coin.DefinitionId;
						s.EntityGridX = e.Entity.Col; s.EntityGridY = e.Entity.Row;
					}
					if (e.Entity.Kind == SpellEntityKind.GridItem && e.Entity.GridItem != null) { s.EntityDefinitionId = e.Entity.GridItem.DefinitionId; s.EntityGridX = e.Entity.GridItem.GridX; s.EntityGridY = e.Entity.GridItem.GridY; }
					s.IntervalTicks = e.IntervalTicks; s.InitialDelayTicks = e.Options.InitialDelayTicks; s.MaxCasts = e.Options.MaxCasts;
					s.JitterTicks = e.Options.JitterTicks; s.NextTick = Math.Max(0, e.NextTick - SpellSystem.GetCurrentTick(this.mBoard)); s.CastsDone = e.CastsDone; s.JitterSeed = e.JitterSeed; s.CancelOnCasterDeath = e.Options.CancelOnCasterDeath;
					list.Add(s);
				}
				return list.ToArray();
			}
		}
	}

	// ================= AI 施法策略 / Director =================
	public sealed class SpellDecisionContext
	{
		public SpellBoard Board;
		public SpellCaster Caster;
		public int CurrentTick;
		public object State;
	}

	public sealed class SpellCastPlan
	{
		public SpellDefinition Spell;
		public SpellCaster Caster;
		public SpellAimPoint Aim;
		public SpellTargetSelector Selector;
		public bool Valid { get { return this.Spell != null; } }
	}

	/// <summary>泛化决策者：评估局势 + 选择法术/目标/位置；输出汇入同一个 SpellSystem.Cast。</summary>
	public interface ISpellCastingPolicy
	{
		bool ShouldCast(SpellDecisionContext ctx);
		SpellCastPlan PlanCast(SpellDecisionContext ctx);
	}

	/// <summary>动态难度导演：按玩家表现（0=压制..1=占优）调整 AI 施法评估频率与可使用等级。</summary>
	public sealed class SpellDirector
	{
		public int MinIntervalTicks = 40;
		public int MaxIntervalTicks = 240;
		public int BaseIntervalTicks = 120;
		public float PlayerPerformance = 0.5f; // 0 玩家被动, 1 玩家强势
		private int mInterval;
		public SpellDirector(int theBaseInterval = 120, int theMin = 40, int theMax = 240) { this.BaseIntervalTicks = Math.Max(1, theBaseInterval); this.MinIntervalTicks = Math.Max(1, theMin); this.MaxIntervalTicks = Math.Max(this.MinIntervalTicks, theMax); this.mInterval = this.BaseIntervalTicks; }
		public int NextInterval { get { return this.mInterval; } }
		public void ReportPerformance(float thePerformance) { this.PlayerPerformance = Math.Max(0f, Math.Min(1f, thePerformance)); this.mInterval = Math.Max(this.MinIntervalTicks, Math.Min(this.MaxIntervalTicks, (int)Math.Round(this.BaseIntervalTicks * (1.35f - 0.7f * this.PlayerPerformance)))); }
		public int AdjustForOutcome(bool theCastSucceeded) { if (!theCastSucceeded) { this.mInterval = Math.Min(this.MaxIntervalTicks, this.mInterval + 5); } return this.mInterval; }
	}

	public sealed class SpellPolicyRuntime
	{
		private sealed class Attachment
		{
			public long Id;
			public ISpellCastingPolicy Policy;
			public SpellCaster Caster;
			public int NextTick;
			public int IntervalTicks;
			public SpellDirector Director;
			public object State;
			public int Casts;
			public bool Invalid;
		}
		private sealed class Handle : IDisposable
		{
			internal long Id; internal object BoardObject;
			public void Dispose() { SpellPolicyRuntime.Remove(this.BoardObject, this.Id); }
		}
		private static readonly object sGate = new object();
		private static readonly ConditionalWeakTable<object, List<Attachment>> sAttachments = new ConditionalWeakTable<object, List<Attachment>>();
		private static long sNextId;
		/// <summary>第三方 CastingPolicy 每 tick 最多实际施法次数（默认 8），超出者顺延到下一 tick。</summary>
		public static int MaxCastsPerTick = 8;
		public static IDisposable Attach(object theBoard, ISpellCastingPolicy thePolicy, SpellCaster theCaster, int theEvaluateIntervalTicks = 20, SpellDirector theDirector = null, object theState = null)
		{
			object board = theBoard ?? ModDebugApi.CurrentBoard;
			if (board == null || thePolicy == null || theEvaluateIntervalTicks <= 0) return null;
			Attachment a = new Attachment { Id = System.Threading.Interlocked.Increment(ref sNextId), Policy = thePolicy, Caster = theCaster, IntervalTicks = theEvaluateIntervalTicks, NextTick = SpellSystem.GetCurrentTick(board) + theEvaluateIntervalTicks, Director = theDirector, State = theState };
			lock (sGate) { List<Attachment> l = sAttachments.GetOrCreateValue(board); l.Add(a); }
			return new Handle { Id = a.Id, BoardObject = board };
		}
		private static void Remove(object board, long id) { if (board == null) return; lock (sGate) { List<Attachment> l; if (sAttachments.TryGetValue(board, out l)) l.RemoveAll(a => a.Id == id); } }
		internal static void Tick(object board, int now)
		{
			List<Attachment> list;
			// CWT 读取线程安全；没有策略附件时不取全局锁。存在时仍在锁内复制，保留回调期间的快照语义。
			if (!sAttachments.TryGetValue(board, out list) || list.Count == 0) return;
			lock (sGate) { if (!sAttachments.TryGetValue(board, out list) || list.Count == 0) return; }
			Attachment[] snapshot;
			lock (list) snapshot = list.ToArray();
			int processed = 0; int cap = Math.Max(1, MaxCastsPerTick);
			for (int i = 0; i < snapshot.Length; i++)
			{
				Attachment a = snapshot[i];
				if (a.Invalid || now < a.NextTick) continue;
				if (a.Caster != null && !a.Caster.IsAlive) { a.Invalid = true; continue; }
				if (processed >= cap) { lock (sGate) a.NextTick = now + 1; continue; }
				int interval = a.Director != null ? a.Director.NextInterval : a.IntervalTicks;
				a.NextTick = now + Math.Max(1, a.IntervalTicks > 0 ? Math.Min(a.IntervalTicks, interval) : interval);
				SpellDecisionContext ctx = new SpellDecisionContext { Board = new SpellBoard(board), Caster = a.Caster, CurrentTick = now, State = a.State };
				bool should = false; SpellCastPlan plan = null;
				try { should = a.Policy.ShouldCast(ctx); if (should) plan = a.Policy.PlanCast(ctx); }
				catch (Exception ex) { SpellLogger.Warn("Casting policy exception isolated: " + ex.Message); should = false; }
				if (!should || plan == null || !plan.Valid) { if (a.Director != null) a.Director.AdjustForOutcome(false); continue; }
				bool ok = SpellSystem.Cast(board, plan.Spell, plan.Caster ?? a.Caster, plan.Aim, plan.Selector);
				processed++;
				if (ok) a.Casts++;
				if (a.Director != null) a.Director.AdjustForOutcome(ok);
			}
			lock (sGate) { List<Attachment> l; if (sAttachments.TryGetValue(board, out l)) l.RemoveAll(a => a.Invalid); }
		}
		public static int Shutdown()
		{
			int n = 0;
			lock (sGate)
			{
				List<object> keys = new List<object>();
				foreach (KeyValuePair<object, List<Attachment>> kv in sAttachments) { n += kv.Value.Count; keys.Add(kv.Key); }
				foreach (object key in keys) sAttachments.Remove(key);
			}
			return n;
		}
	}
}
