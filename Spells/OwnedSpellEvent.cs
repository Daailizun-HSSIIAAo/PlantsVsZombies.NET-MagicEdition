using System;
using System.Collections.Generic;
using System.Reflection;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>法术系统事件槽：记录订阅者所属 MOD Owner，支持按 Owner / 程序集退订（热重载清理）。</summary>
	internal sealed class OwnedSpellEvent<T> where T : Delegate
	{
		internal sealed class Slot { public T Handler; public string Owner; public Assembly Assembly; }
		private readonly object mGate = new object();
		private readonly List<Slot> mSlots = new List<Slot>();

		private static string CurrentOwner()
		{
			try
			{
				ModOwner o = ModContext.ResolveOwner(Assembly.GetCallingAssembly());
				if (o != null && !string.IsNullOrEmpty(o.Id)) return o.Id;
			}
			catch { }
			return "unknown";
		}

		public void Add(T theHandler)
		{
			if (theHandler == null) return;
			Assembly asm = theHandler.Method != null ? theHandler.Method.DeclaringType != null ? theHandler.Method.DeclaringType.Assembly : theHandler.Method.Module.Assembly : null;
			lock (this.mGate) this.mSlots.Add(new Slot { Handler = theHandler, Owner = CurrentOwner(), Assembly = asm });
		}

		public void Remove(T theHandler)
		{
			if (theHandler == null) return;
			lock (this.mGate) for (int i = this.mSlots.Count - 1; i >= 0; i--) if (object.Equals(this.mSlots[i].Handler, theHandler)) { this.mSlots.RemoveAt(i); break; }
		}

		public Slot[] Snapshot()
		{
			lock (this.mGate) { Slot[] a = new Slot[this.mSlots.Count]; this.mSlots.CopyTo(a); return a; }
		}

		public int RemoveByOwner(string theOwnerId)
		{
			if (string.IsNullOrEmpty(theOwnerId)) return 0;
			lock (this.mGate)
			{
				int n = 0;
				for (int i = this.mSlots.Count - 1; i >= 0; i--)
					if (string.Equals(this.mSlots[i].Owner, theOwnerId, StringComparison.OrdinalIgnoreCase)) { this.mSlots.RemoveAt(i); n++; }
				return n;
			}
		}

		public int RemoveByAssembly(Assembly theAssembly)
		{
			if (theAssembly == null) return 0;
			lock (this.mGate)
			{
				int n = 0;
				for (int i = this.mSlots.Count - 1; i >= 0; i--)
					if (this.mSlots[i].Assembly == theAssembly) { this.mSlots.RemoveAt(i); n++; }
				return n;
			}
		}

		public int Clear() { lock (this.mGate) { int n = this.mSlots.Count; this.mSlots.Clear(); return n; } }
		public int Count { get { lock (this.mGate) return this.mSlots.Count; } }
	}
}
