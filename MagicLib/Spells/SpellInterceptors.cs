using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	public enum SpellInterceptorStage { PreCast, Pay, ResolveTarget, ValidateEffect, Apply, PostCast }

	/// <summary>一次施法在主流程各阶段共享的可变管线上下文。拦截器可修改 Cast/Aim/目标或取消。</summary>
	public sealed class SpellPipelineContext
	{
		public SpellBoard Board;
		public SpellCast Cast;
		public object BoardObject { get { return this.Cast != null ? this.Cast.BoardObject : (this.Board != null ? this.Board.BoardObject : null); } }
		internal SpellSystem.BoardRuntime Runtime;
		public bool Canceled;
		public string CancelReason = string.Empty;
		/// <summary>Pay 阶段置 true 可免除本次消耗（法术反制/免费施法）。</summary>
		public bool CostWaived;
		public bool Paid;
		public bool SkipTargetValidation;
		public void Cancel(string theReason = "interceptor") { this.Canceled = true; this.CancelReason = theReason ?? "interceptor"; }
	}

	/// <summary>六阶段拦截器注册表：同阶段按 Priority 升序、再按注册序稳定执行；异常隔离、防同阶段重入。</summary>
	public static class SpellInterceptorPipeline
	{
		private sealed class Entry
		{
			public SpellInterceptorStage Stage;
			public int Priority;
			public long Order;
			public Action<SpellPipelineContext> Handler;
			public string Owner;
			public Assembly Assembly;
		}
		private sealed class Registration : IDisposable
		{
			private Entry mEntry;
			public Registration(Entry e) { this.mEntry = e; }
			public void Dispose()
			{
				Entry e = this.mEntry; this.mEntry = null;
				if (e != null) SpellInterceptorPipeline.Unregister(e);
			}
		}
		private static readonly object sGate = new object();
		private static readonly List<Entry> sEntries = new List<Entry>();
		private static long sNextOrder;
		[ThreadStatic] private static HashSet<string> tActive;
		public static int IsolatedExceptions;

		public static IDisposable Register(SpellInterceptorStage theStage, Action<SpellPipelineContext> theHandler, int thePriority = 0)
		{
			if (theHandler == null) return null;
			Assembly asm = theHandler.Method != null && theHandler.Method.DeclaringType != null ? theHandler.Method.DeclaringType.Assembly : null;
			string owner = ModContext.ResolveOwner(asm ?? Assembly.GetCallingAssembly()).Id;
			Entry e = new Entry { Stage = theStage, Priority = thePriority, Handler = theHandler, Owner = owner, Assembly = asm };
			lock (sGate) { e.Order = ++sNextOrder; sEntries.Add(e); }
			return new Registration(e);
		}

		private static void Unregister(Entry e) { lock (sGate) sEntries.Remove(e); }

		public static int RemoveByOwner(string theOwner)
		{
			if (string.IsNullOrEmpty(theOwner)) return 0;
			lock (sGate) return sEntries.RemoveAll(e => string.Equals(e.Owner, theOwner, StringComparison.OrdinalIgnoreCase));
		}

		public static int Count { get { lock (sGate) return sEntries.Count; } }

		public static bool Dispatch(SpellInterceptorStage theStage, SpellPipelineContext theContext)
		{
			if (theContext == null) return false;
			Entry[] list;
			lock (sGate)
			{
				if (sEntries.Count == 0) return !theContext.Canceled;
				list = sEntries.Where(e => e.Stage == theStage).OrderBy(e => e.Priority).ThenBy(e => e.Order).ToArray();
			}
			if (list.Length == 0) return !theContext.Canceled;
			// 防同一施法在同一阶段被拦截器递归触发：重入调用直接跳过该阶段处理，避免死循环。
			if (tActive == null) tActive = new HashSet<string>(StringComparer.Ordinal);
			string token = theStage + ":" + (theContext.Cast != null ? theContext.Cast.RuntimeId : 0);
			if (!tActive.Add(token)) return !theContext.Canceled;
			try
			{
				for (int i = 0; i < list.Length; i++)
				{
					try
					{
						using (ModContext.Activate(new ModOwner(string.IsNullOrEmpty(list[i].Owner) ? "unknown" : list[i].Owner, list[i].Owner, list[i].Assembly)))
							list[i].Handler(theContext);
					}
					catch (Exception ex)
					{
						IsolatedExceptions++;
						SpellLogger.Warn("Spell interceptor [" + theStage + "] owner=" + list[i].Owner + " exception isolated: " + ex.Message);
					}
					if (theContext.Canceled) break;
				}
			}
			finally { tActive.Remove(token); }
			return !theContext.Canceled;
		}
	}
}
