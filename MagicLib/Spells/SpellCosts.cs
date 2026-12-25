using System;
using System.Collections.Generic;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>消耗两阶段：CanAfford 零副作用校验，TryPay 扣除（失败返回 false），Refund 回滚。</summary>
	public abstract class SpellCost
	{
		public abstract bool CanAfford(object theBoard, SpellCast theCast);
		public abstract bool TryPay(object theBoard, SpellCast theCast);
		public virtual void Refund(object theBoard, SpellCast theCast) { }
	}

	internal static class CostMath
	{
		public static float Discount(SpellCast cast)
		{
			// 全局 cost_discount 属性已删除：每张法术在自己的费用/公式中定义成长与折扣。
			return 0f;
		}

		public static int Discounted(int amount, SpellCast cast)
		{
			if (amount <= 0) return 0;
			return amount;
		}
	}

	public sealed class NoneCost : SpellCost
	{
		public override bool CanAfford(object theBoard, SpellCast theCast) { return true; }
		public override bool TryPay(object theBoard, SpellCast theCast) { return true; }
	}

	/// <summary>阳光消耗：校验只读当前阳光，扣除经门面写回并触发原版阳光事件，退款加回。</summary>
	public sealed class SunCost : SpellCost
	{
		public int Amount;
		/// <summary>可选法术自己的费用公式（可使用 level/var/stat 等）；非空时优先于固定 Amount。</summary>
		public string Formula = string.Empty;
		public SunCost(int theAmount, string theFormula = null) { this.Amount = Math.Max(0, theAmount); this.Formula = theFormula ?? string.Empty; }
		public int ResolveAmount(SpellCast theCast)
		{
			if (string.IsNullOrEmpty(this.Formula)) return Math.Max(0, this.Amount);
			float v;
			if (SpellFormula.TryEvaluate(this.Formula, SpellFormula.ContextFor(theCast), out v)) return Math.Max(0, (int)Math.Floor(v + 0.0001f));
			SpellLogger.Warn("Invalid SunCost formula: " + this.Formula); return Math.Max(0, this.Amount);
		}
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			return ModSceneQuery.Sun(theBoard) >= this.ResolveAmount(theCast);
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			int cost = this.ResolveAmount(theCast);
			SpellBoard b = new SpellBoard(theBoard);
			if (!b.TrySpendSun(cost)) return false;
			if (theCast != null) theCast.Variables["cost.sun.paid"] = cost;
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			int paid;
			if (theCast != null && theCast.Variables.TryGetValue("cost.sun.paid", out object v) && v is int) { paid = (int)v; theCast.Variables.Remove("cost.sun.paid"); new SpellBoard(theBoard).AddSun(paid); }
		}
	}

	/// <summary>通用资源消耗（法力/血液/怒气/自定义）。</summary>
	public sealed class EnergyCost : SpellCost
	{
		public string ResourceId;
		public int Amount;
		/// <summary>可选资源消耗公式（可使用 level/resource()/var() 等）；非空时优先于固定 Amount。</summary>
		public string Formula = string.Empty;
		public EnergyCost(string theResourceId, int theAmount, string theFormula = null) { this.ResourceId = theResourceId; this.Amount = Math.Max(0, theAmount); this.Formula = theFormula ?? string.Empty; }
		public int ResolveAmount(SpellCast theCast)
		{
			if (string.IsNullOrEmpty(this.Formula)) return Math.Max(0, this.Amount);
			float v;
			if (SpellFormula.TryEvaluate(this.Formula, SpellFormula.ContextFor(theCast), out v)) return Math.Max(0, (int)Math.Floor(v + 0.0001f));
			SpellLogger.Warn("Invalid EnergyCost formula for " + this.ResourceId + ": " + this.Formula); return Math.Max(0, this.Amount);
		}
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			return ResourceRegistry.CanAfford(theBoard, this.ResourceId, this.ResolveAmount(theCast));
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			int cost = this.ResolveAmount(theCast);
			if (!ResourceRegistry.TrySpend(theBoard, this.ResourceId, cost)) return false;
			if (theCast != null) theCast.Variables["cost.energy." + this.ResourceId] = cost;
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			string key = "cost.energy." + this.ResourceId;
			if (theCast != null && theCast.Variables.TryGetValue(key, out object v) && v is int)
			{
				theCast.Variables.Remove(key);
				ResourceRegistry.Add(theBoard, this.ResourceId, (int)v);
			}
		}
	}

	/// <summary>血魔法：按释放者最大生命百分比（或固定值）扣除；不足或不Job致命时失败；Refund 回补实际损失。</summary>
	public sealed class HealthCost : SpellCost
	{
		public float Percent;
		public int Flat;
		public HealthCost(float thePercent = 0.2f) { this.Percent = Math.Max(0f, Math.Min(0.95f, thePercent)); }
		public HealthCost(int theFlat) { this.Flat = Math.Max(0, theFlat); }
		private SpellTarget ResolveCasterTarget(SpellCast cast)
		{
			if (cast == null || cast.Casters == null) return default(SpellTarget);
			for (int i = 0; i < cast.Casters.Count; i++)
			{
				SpellCaster c = cast.Casters[i];
				if (c == null) continue;
				foreach (SpellTarget t in c.Entities) if (t.CanDamage && t.IsValid) return t;
			}
			return default(SpellTarget);
		}
		private int CostFor(SpellCast cast, SpellTarget target)
		{
			int raw = this.Flat > 0 ? this.Flat : (int)Math.Ceiling(Math.Max(0, target.MaxHealth) * this.Percent);
			return CostMath.Discounted(raw, cast);
		}
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			SpellTarget t = this.ResolveCasterTarget(theCast);
			if (!t.IsValid || !t.CanDamage) return this.Flat == 0 && this.Percent <= 0f;
			int cost = this.CostFor(theCast, t);
			return cost <= 0 || (t.Health > cost); // 血祭不能把释放者直接扣死
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			SpellTarget t = this.ResolveCasterTarget(theCast);
			if (!this.CanAfford(theBoard, theCast)) return false;
			int cost = t.IsValid ? this.CostFor(theCast, t) : 0;
			if (cost <= 0) return true;
			int before = t.Health;
			t.Damage(cost, this);
			int actual = Math.Max(0, before - t.Health);
			theCast.Variables["cost.health.paid"] = actual;
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return;
			int paid;
			if (theCast.Variables.TryGetValue("cost.health.paid", out object v) && v is int && (paid = (int)v) > 0)
			{
				theCast.Variables.Remove("cost.health.paid");
				SpellTarget t = this.ResolveCasterTarget(theCast);
				if (t.IsValid) t.Heal(paid);
			}
		}
	}

	/// <summary>充能次数消耗：读取当前法术的充能池（初始/上限由 SpellSystem.ConfigureCharges 或充能法术提供）。</summary>
	public sealed class ChargeCost : SpellCost
	{
		public int Amount;
		public ChargeCost(int theAmount = 1) { this.Amount = Math.Max(0, theAmount); }
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			return theCast != null && theCast.Definition != null && SpellSystem.GetCharges(theBoard, theCast.Definition.Id) >= this.Amount;
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			if (!this.CanAfford(theBoard, theCast)) return false;
			if (!SpellSystem.TryConsumeCharges(theBoard, theCast.Definition.Id, this.Amount)) return false;
			theCast.Variables["cost.charge.paid"] = this.Amount;
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null || theCast.Definition == null) return;
			if (theCast.Variables.Remove("cost.charge.paid")) SpellSystem.AddCharges(theBoard, theCast.Definition.Id, this.Amount);
		}
	}

	/// <summary>冷却即消耗：独立命名冷却槽（板级）；主流程的 CooldownTicks 还会额外进入标准冷却。</summary>
	public sealed class CooldownCost : SpellCost
	{
		public int Ticks;
		public CooldownCost(int theTicks) { this.Ticks = Math.Max(0, theTicks); }
		private string Key(SpellCast cast) { return cast != null && cast.Definition != null ? cast.Definition.Id : "?"; }
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			return SpellSystem.GetCooldownRemaining(theBoard, "cost:" + this.Key(theCast)) <= 0;
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			if (!this.CanAfford(theBoard, theCast)) return false;
			int ticks = CostMath.Discounted(this.Ticks, theCast);
			SpellSystem.StartCooldown(theBoard, "cost:" + this.Key(theCast), ticks);
			theCast.Variables["cost.cooldown.paid"] = ticks;
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return;
			if (theCast.Variables.Remove("cost.cooldown.paid")) SpellSystem.ClearCooldown(theBoard, "cost:" + this.Key(theCast));
		}
	}

	/// <summary>组合消耗：校验全部 → 逐个扣除（失败回滚已付部分）→ Refund 逆序全退。</summary>
	public sealed class CompositeCost : SpellCost
	{
		public readonly List<SpellCost> Parts = new List<SpellCost>();
		public CompositeCost(params SpellCost[] theParts) { if (theParts != null) for (int i = 0; i < theParts.Length; i++) if (theParts[i] != null) this.Parts.Add(theParts[i]); }
		public CompositeCost Add(SpellCost thePart) { if (thePart != null) this.Parts.Add(thePart); return this; }
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			for (int i = 0; i < this.Parts.Count; i++) if (!this.Parts[i].CanAfford(theBoard, theCast)) return false;
			return true;
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			if (!this.CanAfford(theBoard, theCast)) return false;
			int paid = 0;
			for (int i = 0; i < this.Parts.Count; i++)
			{
				if (!this.Parts[i].TryPay(theBoard, theCast)) { for (int j = paid - 1; j >= 0; j--) this.Parts[j].Refund(theBoard, theCast); return false; }
				paid++;
			}
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			for (int i = this.Parts.Count - 1; i >= 0; i--) this.Parts[i].Refund(theBoard, theCast);
		}
	}

	/// <summary>折扣装饰器：启用 cost_discount 属性对内部消耗打折；不改变内部消耗类型。</summary>
	public sealed class DiscountedCost : SpellCost
	{
		public readonly SpellCost Inner;
		public DiscountedCost(SpellCost theInner) { this.Inner = theInner ?? new NoneCost(); }
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return this.Inner.CanAfford(theBoard, null);
			object old; bool had = theCast.Variables.TryGetValue("__cost_discounted", out old);
			theCast.Variables["__cost_discounted"] = true;
			try { return this.Inner.CanAfford(theBoard, theCast); }
			finally { if (had) theCast.Variables["__cost_discounted"] = old; else theCast.Variables.Remove("__cost_discounted"); }
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return this.Inner.TryPay(theBoard, null);
			object old; bool had = theCast.Variables.TryGetValue("__cost_discounted", out old);
			theCast.Variables["__cost_discounted"] = true;
			try { return this.Inner.TryPay(theBoard, theCast); }
			finally { if (had) theCast.Variables["__cost_discounted"] = old; else theCast.Variables.Remove("__cost_discounted"); }
		}
		public override void Refund(object theBoard, SpellCast theCast) { this.Inner.Refund(theBoard, theCast); }
	}
}
