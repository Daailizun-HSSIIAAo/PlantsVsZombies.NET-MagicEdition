using System;
using System.Collections.Generic;
using Lawn.Modding;
using Newtonsoft.Json.Linq;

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
		// 同一笔施法的可支付性检查、组合费用复核和实扣必须使用相同的随机值。
		internal static int Resolve(SpellCost cost, SpellCast cast, string formula, int fallback)
		{
			if (string.IsNullOrWhiteSpace(formula)) return Math.Max(0, fallback);
			if (cast?.ResolvedCosts != null && cast.ResolvedCosts.TryGetValue(cost, out int cached)) return cached;
			int value = Math.Max(0, fallback);
			if (SpellFormula.TryEvaluate(formula, SpellFormula.ContextFor(cast), out float amount))
				value = (int)Math.Clamp(Math.Floor(amount + 0.0001f), 0d, int.MaxValue);
			else SpellLogger.Warn("Invalid cost formula: " + formula);
			if (cast != null) (cast.ResolvedCosts ??= new Dictionary<SpellCost, int>())[cost] = value;
			return value;
		}

		internal static bool Randomized(string formula) =>
			formula?.IndexOf("random", StringComparison.OrdinalIgnoreCase) >= 0;

		// 只保存框架已知的退款类型。金额已在 Variables 的逐项凭证内，无须重求公式或反序列化外部类型。
		internal static JToken SaveReceipt(SpellCost cost)
		{
			if (cost is DiscountedCost discount) return SaveReceipt(discount.Inner);
			if (cost is CompositeCost composite)
			{
				var parts = new JArray();
				foreach (var part in composite.Parts) parts.Add(SaveReceipt(part));
				return parts;
			}
			if (cost is EnergyCost energy) return new JObject { ["resource"] = energy.ResourceId };
			if (cost is SunCost) return "sun";
			if (cost is ChargeCost) return "charge";
			if (cost is HealthCost) return "health";
			if (cost is CooldownCost) return "cooldown";
			if (!(cost is NoneCost)) SpellLogger.Warn("Custom payment cannot be restored: " + cost.GetType().Name);
			return "none";
		}

		internal static SpellCost RestoreReceipt(JToken token)
		{
			if (token is JArray parts)
			{
				var composite = new CompositeCost();
				foreach (var part in parts) composite.Add(RestoreReceipt(part));
				return composite;
			}
			if (token is JObject o && o["resource"]?.Type == JTokenType.String) return new EnergyCost((string)o["resource"], 0);
			return token.ToString() switch
			{
				"sun" => new SunCost(0),
				"charge" => new ChargeCost(0),
				"health" => new HealthCost(0),
				"cooldown" => new CooldownCost(0),
				_ => new NoneCost()
			};
		}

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

		// 原键继续供效果公式读取合计。组合费用另按子项路径保存实际金额，支持重复资源、
		// 嵌套组合、动态公式，以及施法过程中存读档后的逆序退款。
		public static void Record(SpellCast cast, string key, int amount)
		{
			if (cast == null) return;
			if (cast.CostPath.Length > 0)
			{
				cast.Variables["cost.part" + cast.CostPath] = amount;
				if (cast.Variables.TryGetValue(key, out object old) && old is int total) amount += total;
			}
			cast.Variables[key] = amount;
		}

		public static bool TakeReceipt(SpellCast cast, string key, out int paid)
		{
			paid = 0;
			if (cast == null) return false;
			string receipt = "cost.part" + cast.CostPath;
			if (cast.CostPath.Length > 0 && cast.Variables.TryGetValue(receipt, out object value) && value is int amount)
			{
				paid = amount;
				cast.Variables.Remove(receipt);
				if (cast.Variables.TryGetValue(key, out object old) && old is int total && total > paid)
					cast.Variables[key] = total - paid;
				else cast.Variables.Remove(key);
				return true;
			}
			// 单笔费用及旧版存档只有原键。
			if (!(cast.Variables.TryGetValue(key, out object v) && v is int n)) return false;
			paid = n;
			cast.Variables.Remove(key);
			return true;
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
		/// <summary>可选法术自己的费用公式（可使用 var/stat 等）；非空时优先于固定 Amount。</summary>
		public string Formula = string.Empty;
		public SunCost(int theAmount, string theFormula = null) { this.Amount = Math.Max(0, theAmount); this.Formula = theFormula ?? string.Empty; }
		public int ResolveAmount(SpellCast theCast)
		{
			return CostMath.Resolve(this, theCast, Formula, Amount);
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
			CostMath.Record(theCast, "cost.sun.paid", cost);
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (CostMath.TakeReceipt(theCast, "cost.sun.paid", out int paid)) new SpellBoard(theBoard).AddSun(paid);
		}
	}

	/// <summary>通用资源消耗（法力/血液/怒气/自定义）。</summary>
	public sealed class EnergyCost : SpellCost
	{
		public string ResourceId;
		public int Amount;
		/// <summary>可选资源消耗公式（可使用 resource()/var()/stat() 等）；非空时优先于固定 Amount。</summary>
		public string Formula = string.Empty;
		public EnergyCost(string theResourceId, int theAmount, string theFormula = null) { this.ResourceId = theResourceId; this.Amount = Math.Max(0, theAmount); this.Formula = theFormula ?? string.Empty; }
		public int ResolveAmount(SpellCast theCast)
		{
			return CostMath.Resolve(this, theCast, Formula, Amount);
		}
		public override bool CanAfford(object theBoard, SpellCast theCast)
		{
			return ResourceRegistry.CanAfford(theBoard, this.ResourceId, this.ResolveAmount(theCast));
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			int cost = this.ResolveAmount(theCast);
			if (!ResourceRegistry.TrySpend(theBoard, this.ResourceId, cost)) return false;
			CostMath.Record(theCast, "cost.energy." + this.ResourceId, cost);
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			string key = "cost.energy." + this.ResourceId;
			if (CostMath.TakeReceipt(theCast, key, out int paid)) ResourceRegistry.Add(theBoard, this.ResourceId, paid);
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
			if (cost <= 0) { CostMath.Record(theCast, "cost.health.paid", 0); return true; }
			int before = t.Health;
			t.Damage(cost, this);
			int actual = Math.Max(0, before - t.Health);
			CostMath.Record(theCast, "cost.health.paid", actual);
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (CostMath.TakeReceipt(theCast, "cost.health.paid", out int paid) && paid > 0)
			{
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
			return theCast?.Definition != null && SpellSystem.GetAvailableCharges(theBoard, theCast.Definition) >= this.Amount;
		}
		public override bool TryPay(object theBoard, SpellCast theCast)
		{
			if (!this.CanAfford(theBoard, theCast)) return false;
			SpellSystem.EnsureChargeBank(theBoard, theCast.Definition);
			if (!SpellSystem.TryConsumeCharges(theBoard, theCast.Definition.Id, this.Amount)) return false;
			CostMath.Record(theCast, "cost.charge.paid", this.Amount);
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null || theCast.Definition == null) return;
			if (CostMath.TakeReceipt(theCast, "cost.charge.paid", out int paid)) SpellSystem.AddCharges(theBoard, theCast.Definition.Id, paid);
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
			SpellSystem.StartCastCooldown(theBoard, "cost:" + this.Key(theCast), ticks, theCast);
			CostMath.Record(theCast, "cost.cooldown.paid", ticks);
			return true;
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return;
			if (CostMath.TakeReceipt(theCast, "cost.cooldown.paid", out _)) SpellSystem.RefundCooldown(theBoard, "cost:" + this.Key(theCast), theCast);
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
			if (theCast == null || !this.CanAfford(theBoard, theCast)) return false;
			string parent = theCast.CostPath;
			int paid = 0;
			bool complete = false;
			try
			{
				for (; paid < this.Parts.Count; paid++)
				{
					theCast.CostPath = parent + "." + paid;
					if (!this.Parts[paid].TryPay(theBoard, theCast)) return false;
				}
				complete = true;
				return true;
			}
			catch (Exception ex)
			{
				SpellLogger.Warn("CompositeCost payment failed at " + theCast.CostPath + ": " + ex.Message);
				return false;
			}
			finally
			{
				theCast.CostPath = parent;
				theCast.Variables["cost.parts" + parent] = paid;
				if (!complete) this.Refund(theBoard, theCast);
			}
		}
		public override void Refund(object theBoard, SpellCast theCast)
		{
			if (theCast == null) return;
			string parent = theCast.CostPath;
			string key = "cost.parts" + parent;
			int count = this.Parts.Count;
			if (theCast.Variables.TryGetValue(key, out object value) && value is int paid) count = Math.Min(count, paid);
			theCast.Variables[key] = 0; // 先消费退款凭据，防止第三方退款回调重复结算。
			try
			{
				for (int i = count - 1; i >= 0; i--)
				{
					theCast.CostPath = parent + "." + i;
					try { this.Parts[i].Refund(theBoard, theCast); }
					catch (Exception ex) { SpellLogger.Warn("CompositeCost refund failed at " + theCast.CostPath + ": " + ex.Message); }
				}
			}
			finally { theCast.CostPath = parent; }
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
