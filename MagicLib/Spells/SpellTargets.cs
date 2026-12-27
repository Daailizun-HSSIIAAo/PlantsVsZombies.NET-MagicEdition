using System;
using System.Collections.Generic;
using System.Linq;
using Lawn.Modding;

namespace MagicEdition.Spells
{
	/// <summary>广义实体联合：植物/僵尸/子弹/金币/格位物品/小推车。只通过公开管线操作，按 Kind 转发。</summary>
	public struct SpellTarget
	{
		public SpellEntityKind Kind;
		public ModPlantView Plant;
		public ModZombieView Zombie;
		public ModProjectileView Projectile;
		public ModCoin Coin;
		public ModGridItem GridItem;
		/// <summary>原版 Coin/GridItem/LawnMower 的公开句柄，或其它内部对象（不直接解引用）。</summary>
		public object VanillaItem;

		public int Row
		{
			get
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: return this.Plant.Row;
					case SpellEntityKind.Zombie: return this.Zombie.Row;
					case SpellEntityKind.Projectile: return this.Projectile.Row;
					case SpellEntityKind.GridItem: return this.GridItem != null ? this.GridItem.GridY : (this.VanillaItem is ModNativeGridItemHandle ? ((ModNativeGridItemHandle)this.VanillaItem).GridY : -1);
					case SpellEntityKind.Coin:
						if (this.Coin != null) return ModNativeWorldApi.DesignPixelToGridY(this.Coin.Board ?? ModDebugApi.CurrentBoard, this.Coin.X, this.Coin.Y);
						if (this.VanillaItem is ModNativeCoinHandle) { ModNativeCoinHandle hc = (ModNativeCoinHandle)this.VanillaItem; return ModNativeWorldApi.DesignPixelToGridY(hc.Board ?? ModDebugApi.CurrentBoard, hc.X, hc.Y); }
						return -1;
					case SpellEntityKind.LawnMower: return this.VanillaItem is ModNativeMowerHandle ? ((ModNativeMowerHandle)this.VanillaItem).Row : -1;
					default: return -1;
				}
			}
		}

		public int Col
		{
			get
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: return this.Plant.Col;
					case SpellEntityKind.Zombie: return ModNativeWorldApi.DesignPixelToGridX(this.Zombie.Board ?? ModDebugApi.CurrentBoard, this.Zombie.X, this.Zombie.Y);
					case SpellEntityKind.Projectile: return this.Projectile.X < 0 ? -1 : ModNativeWorldApi.DesignPixelToGridX(ModDebugApi.CurrentBoard, this.Projectile.X, this.Projectile.Y);
					case SpellEntityKind.GridItem: return this.GridItem != null ? this.GridItem.GridX : (this.VanillaItem is ModNativeGridItemHandle ? ((ModNativeGridItemHandle)this.VanillaItem).GridX : -1);
					case SpellEntityKind.Coin:
						if (this.Coin != null) return ModNativeWorldApi.DesignPixelToGridX(this.Coin.Board ?? ModDebugApi.CurrentBoard, this.Coin.X, this.Coin.Y);
						if (this.VanillaItem is ModNativeCoinHandle) { ModNativeCoinHandle hc = (ModNativeCoinHandle)this.VanillaItem; return ModNativeWorldApi.DesignPixelToGridX(hc.Board ?? ModDebugApi.CurrentBoard, hc.X, hc.Y); }
						return -1;
					default: return -1;
				}
			}
		}

		/// <summary>实体逻辑虚拟屏 X 坐标（800x480，与 ModDrawApi/指针/GetCellBounds 同一坐标系）。</summary>
		public float X
		{
			get
			{
				object b = ModDebugApi.CurrentBoard; float raw = 0f;
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: raw = this.Plant.X; b = this.Plant.Board ?? b; break;
					case SpellEntityKind.Zombie: raw = this.Zombie.X; b = this.Zombie.Board ?? b; break;
					case SpellEntityKind.Projectile: raw = this.Projectile.X; b = this.Projectile.Board ?? b; break;
					case SpellEntityKind.Coin:
						if (this.Coin != null) { raw = this.Coin.X; b = this.Coin.Board ?? b; }
						else if (this.VanillaItem is ModNativeCoinHandle) { ModNativeCoinHandle hc = (ModNativeCoinHandle)this.VanillaItem; raw = hc.X; b = hc.Board ?? b; }
						break;
					case SpellEntityKind.GridItem:
						if (this.GridItem != null) { raw = this.GridItem.X; b = this.GridItem.Board ?? b; }
						else if (this.VanillaItem is ModNativeGridItemHandle) { ModNativeGridItemHandle hg = (ModNativeGridItemHandle)this.VanillaItem; raw = hg.X; b = hg.Board ?? b; }
						break;
					case SpellEntityKind.LawnMower: raw = this.VanillaItem is ModNativeMowerHandle ? ((ModNativeMowerHandle)this.VanillaItem).X : 0f; break;
				}
				return ModNativeWorldApi.DesignToScreenX(b, raw);
			}
		}

		/// <summary>实体逻辑虚拟屏 Y 坐标（800x480）。</summary>
		public float Y
		{
			get
			{
				object b = ModDebugApi.CurrentBoard; float raw = 0f;
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: raw = this.Plant.Y; b = this.Plant.Board ?? b; break;
					case SpellEntityKind.Zombie: raw = this.Zombie.Y; b = this.Zombie.Board ?? b; break;
					case SpellEntityKind.Projectile: raw = this.Projectile.Y; b = this.Projectile.Board ?? b; break;
					case SpellEntityKind.Coin:
						if (this.Coin != null) { raw = this.Coin.Y; b = this.Coin.Board ?? b; }
						else if (this.VanillaItem is ModNativeCoinHandle) { ModNativeCoinHandle hc = (ModNativeCoinHandle)this.VanillaItem; raw = hc.Y; b = hc.Board ?? b; }
						break;
					case SpellEntityKind.GridItem:
						if (this.GridItem != null) { raw = this.GridItem.Y; b = this.GridItem.Board ?? b; }
						else if (this.VanillaItem is ModNativeGridItemHandle) { ModNativeGridItemHandle hg = (ModNativeGridItemHandle)this.VanillaItem; raw = hg.Y; b = hg.Board ?? b; }
						break;
					case SpellEntityKind.LawnMower: raw = this.VanillaItem is ModNativeMowerHandle ? ((ModNativeMowerHandle)this.VanillaItem).Y : 0f; break;
				}
				return ModNativeWorldApi.DesignToScreenY(b, raw);
			}
		}

		/// <summary>
		/// 实体视觉包围盒（逻辑虚拟屏 800x480）：按实际渲染图像（重动画可见轨道贴图 / 回退贴图 / 格位矩形）计算，
		/// 用于选择圈绘制、命中判定与指针吸附（以图像而不是对象锚点 X/Y 为基准）。
		/// 无法取得图像信息时回退为以 (X,Y) 为中心的近似矩形，保证始终可用。
		/// </summary>
		public bool TryGetVisualBounds(out ModVisualBounds theBounds)
		{
			theBounds = default(ModVisualBounds);
			try
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: if (this.Plant.IsValid) theBounds = ModVisualBoundsApi.GetPlantBounds(this.Plant); break;
					case SpellEntityKind.Zombie: if (this.Zombie.IsValid) theBounds = ModVisualBoundsApi.GetZombieBounds(this.Zombie); break;
					case SpellEntityKind.Projectile: if (this.Projectile.IsValid) theBounds = ModVisualBoundsApi.GetProjectileBounds(this.Projectile); break;
					case SpellEntityKind.Coin:
						if (this.Coin != null) theBounds = ModVisualBoundsApi.GetCoinBounds(this.Coin);
						else if (this.VanillaItem is ModNativeCoinHandle) theBounds = ModVisualBoundsApi.GetNativeCoinBounds((ModNativeCoinHandle)this.VanillaItem);
						break;
					case SpellEntityKind.GridItem:
						if (this.GridItem != null)
						{
							// 具体内容可通过通用钩子覆盖视觉边界（例如整格拉伸的自定义物品）；库不硬编码任何具体物品。
							ModVisualBounds? overrideBounds = MagicEdition.Gameplay.MagicContent.GridItemVisualBoundsOverride != null ? MagicEdition.Gameplay.MagicContent.GridItemVisualBoundsOverride(this.GridItem) : null;
							theBounds = overrideBounds.HasValue && overrideBounds.Value.IsValid
								? overrideBounds.Value
								: ModVisualBoundsApi.GetGridItemBounds(this.GridItem);
						}
						else if (this.VanillaItem is ModNativeGridItemHandle) theBounds = ModVisualBoundsApi.GetNativeGridItemBounds((ModNativeGridItemHandle)this.VanillaItem);
						break;
					case SpellEntityKind.LawnMower:
						if (this.VanillaItem is ModNativeMowerHandle) theBounds = ModVisualBoundsApi.GetNativeMowerBounds((ModNativeMowerHandle)this.VanillaItem);
						break;
				}
			}
			catch { theBounds = default(ModVisualBounds); }
			if (!theBounds.IsValid)
			{
				float x = this.X, y = this.Y;
				float hw = this.Kind == SpellEntityKind.Coin ? 12f : 20f;
				float hh = this.Kind == SpellEntityKind.Coin ? 12f : 24f;
				theBounds = ModVisualBounds.FromLTRB(x - hw, y - hh, x + hw, y + hh);
			}
			return theBounds.IsValid;
		}

		/// <summary>视觉包围盒（始终有效，失败时回退锚点近似矩形）。</summary>
		public ModVisualBounds VisualBounds { get { ModVisualBounds b; this.TryGetVisualBounds(out b); return b; } }
		/// <summary>视觉中心 X（逻辑虚拟屏）；回退为锚点 X。</summary>
		public float VisualCenterX { get { ModVisualBounds b; return this.TryGetVisualBounds(out b) ? b.CenterX : this.X; } }
		/// <summary>视觉中心 Y（逻辑虚拟屏）；回退为锚点 Y。</summary>
		public float VisualCenterY { get { ModVisualBounds b; return this.TryGetVisualBounds(out b) ? b.CenterY : this.Y; } }
		/// <summary>视觉外接圆半径（逻辑虚拟屏）。</summary>
		public float VisualRadius { get { ModVisualBounds b; return this.TryGetVisualBounds(out b) ? b.Radius : 0f; } }

		/// <summary>按实际图像/原版碰撞箱到逻辑虚拟屏点的最近距离（图像内为 0）；法术范围判定的唯一距离依据。</summary>
		public float DistanceToPoint(float theX, float theY) { return this.VisualBounds.DistanceTo(theX, theY); }

		/// <summary>圆形范围是否命中本实体：图像/原版碰撞箱与范围圆相交，而非锚点距离。</summary>
		public bool IntersectsCircle(float theCenterX, float theCenterY, float theRadiusScreen)
		{
			return theRadiusScreen >= 0f && this.VisualBounds.DistanceTo(theCenterX, theCenterY) <= theRadiusScreen;
		}

		/// <summary>两实体图像/原版碰撞箱之间的最近距离（相交为 0）。</summary>
		public float DistanceTo(SpellTarget theOther)
		{
			if (!theOther.IsValid) return float.MaxValue;
			ModVisualBounds a = this.VisualBounds, b = theOther.VisualBounds;
			float dx = a.X > b.Right ? a.X - b.Right : (b.X > a.Right ? b.X - a.Right : 0f);
			float dy = a.Y > b.Bottom ? a.Y - b.Bottom : (b.Y > a.Bottom ? b.Y - a.Bottom : 0f);
			return (float)Math.Sqrt((double)(dx * dx + dy * dy));
		}

		/// <summary>当前生命值；仅植物/僵尸有血量，其余种类返回 -1。</summary>
		public int Health
		{
			get
			{
				if (this.Kind == SpellEntityKind.Plant) return this.Plant.Health;
				if (this.Kind == SpellEntityKind.Zombie) return this.Zombie.Health;
				return -1;
			}
		}

		public int MaxHealth
		{
			get
			{
				if (this.Kind == SpellEntityKind.Plant) return this.Plant.MaxHealth;
				if (this.Kind == SpellEntityKind.Zombie) return this.Zombie.MaxHealth;
				return -1;
			}
		}

		public bool IsValid
		{
			get
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: return this.Plant.IsValid;
					case SpellEntityKind.Zombie: return this.Zombie.IsValid;
					case SpellEntityKind.Projectile: return this.Projectile.IsValid;
					case SpellEntityKind.Coin:
						if (this.Coin != null) return this.Coin.IsValid;
						return this.VanillaItem is ModNativeCoinHandle && ((ModNativeCoinHandle)this.VanillaItem).IsValid;
					case SpellEntityKind.GridItem:
						if (this.GridItem != null) return this.GridItem.IsValid;
						return this.VanillaItem is ModNativeGridItemHandle && ((ModNativeGridItemHandle)this.VanillaItem).IsValid;
					case SpellEntityKind.LawnMower: return this.VanillaItem is ModNativeMowerHandle && ((ModNativeMowerHandle)this.VanillaItem).IsValid;
					default: return false;
				}
			}
		}

		/// <summary>是否为玩家阵营的友好实体（植物/非僵尸子弹/小推车）；环境物品为 false。</summary>
		public bool IsFriendly
		{
			get
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: return true;
					case SpellEntityKind.LawnMower: return true;
					case SpellEntityKind.Projectile: return !this.Projectile.IsFromZombie;
					case SpellEntityKind.Zombie: return false;
					default: return false;
				}
			}
		}

		public bool IsHostile
		{
			get { return this.Kind == SpellEntityKind.Zombie || (this.Kind == SpellEntityKind.Projectile && this.Projectile.IsFromZombie); }
		}

		public bool CanDamage { get { return this.Kind == SpellEntityKind.Plant || this.Kind == SpellEntityKind.Zombie; } }
		public bool CanStatus { get { return this.CanDamage; } }
		/// <summary>金币只能 Collect/Remove，不可当普通敌人 Kill；小推车可走原版 Die。</summary>
		public bool CanKill { get { return this.Kind != SpellEntityKind.Coin; } }
		public bool CanCollect { get { return this.Kind == SpellEntityKind.Coin; } }
		public bool CanHeal { get { return this.Kind == SpellEntityKind.Plant || this.Kind == SpellEntityKind.Zombie; } }

		public int Damage(int theAmount, object theSource = null)
		{
			if (!this.CanDamage || theAmount <= 0) return 0;
			if (SpellSystem.IsInDamageEvent)
			{
				SpellTarget self = this; int amount = theAmount; object source = theSource;
				object board = SpellSystem.DeferredBoardOverride ?? ModDebugApi.CurrentBoard;
				if (SpellSystem.EnqueueDeferred(board, delegate { self.DamageImmediate(amount, source); })) return 0;
			}
			return this.DamageImmediate(theAmount, theSource);
		}
		private int DamageImmediate(int theAmount, object theSource)
		{
			try
			{
				if (this.Kind == SpellEntityKind.Plant) return this.Plant.Damage(theAmount, ModPlantDamageKind.Special, theSource);
				return this.Zombie.Damage(theAmount, ModZombieDamageKind.Special, theSource);
			}
			catch (Exception ex) { SpellLogger.Warn("SpellTarget.Damage exception: " + ex.Message); return 0; }
		}

		public int Heal(int theAmount)
		{
			if (!this.CanHeal || theAmount <= 0) return 0;
			if (SpellSystem.IsInDamageEvent)
			{
				SpellTarget self = this; int amount = theAmount;
				object board = SpellSystem.DeferredBoardOverride ?? ModDebugApi.CurrentBoard;
				if (SpellSystem.EnqueueDeferred(board, delegate { self.HealImmediate(amount); })) return 0;
			}
			return this.HealImmediate(theAmount);
		}
		private int HealImmediate(int theAmount)
		{
			try
			{
				if (this.Kind == SpellEntityKind.Plant)
				{
					int before = this.Plant.Health;
					this.Plant.Heal(theAmount);
					return Math.Max(0, this.Plant.Health - before);
				}
				return this.Zombie.Heal(theAmount);
			}
			catch (Exception ex) { SpellLogger.Warn("SpellTarget.Heal exception: " + ex.Message); return 0; }
		}

		public bool ApplyStatus(string theStatusId, int theTicks = -1, int theStacks = 1, object theSource = null)
		{
			if (!this.CanStatus || string.IsNullOrEmpty(theStatusId)) return false;
			if (SpellSystem.IsInDamageEvent)
			{
				SpellTarget self = this; string id = theStatusId; int ticks = theTicks, stacks = theStacks; object source = theSource;
				object board = SpellSystem.DeferredBoardOverride ?? ModDebugApi.CurrentBoard;
				if (SpellSystem.EnqueueDeferred(board, delegate { self.ApplyStatusImmediate(id, ticks, stacks, source); })) return true;
			}
			return this.ApplyStatusImmediate(theStatusId, theTicks, theStacks, theSource);
		}
		private bool ApplyStatusImmediate(string theStatusId, int theTicks, int theStacks, object theSource)
		{
			try
			{
				if (this.Kind == SpellEntityKind.Plant) return ModStatusRegistry.ApplyStatus(this.Plant.Plant, theStatusId, theTicks, theStacks, theSource);
				return ModStatusRegistry.ApplyStatus(this.Zombie.Zombie, theStatusId, theTicks, theStacks, theSource);
			}
			catch (Exception ex) { SpellLogger.Warn("SpellTarget.ApplyStatus exception: " + ex.Message); return false; }
		}

		public bool HasStatus(string theStatusId)
		{
			if (string.IsNullOrEmpty(theStatusId)) return false;
			if (this.Kind == SpellEntityKind.Plant) return this.Plant.HasStatus(theStatusId);
			if (this.Kind == SpellEntityKind.Zombie) return this.Zombie.HasStatus(theStatusId);
			return false;
		}

		public int GetStatusStacks(string theStatusId)
		{
			if (string.IsNullOrEmpty(theStatusId)) return 0;
			if (this.Kind == SpellEntityKind.Plant) return this.Plant.GetStatusStacks(theStatusId);
			if (this.Kind == SpellEntityKind.Zombie) return this.Zombie.GetStatusStacks(theStatusId);
			return 0;
		}

		public bool RemoveStatus(string theStatusId)
		{
			if (string.IsNullOrEmpty(theStatusId)) return false;
			if (this.Kind == SpellEntityKind.Plant) return ModStatusRegistry.RemoveStatus(this.Plant.Plant, theStatusId);
			if (this.Kind == SpellEntityKind.Zombie) return this.Zombie.RemoveStatus(theStatusId);
			return false;
		}

		/// <summary>按种类语义移除：子弹 Kill、格位物品 Remove、金币 Remove（不结算）、小推车 Die；植物/僵尸走伤害。</summary>
		public bool Kill(object theSource = null)
		{
			if (!this.IsValid) return false;
			try
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Plant: return this.Damage(Math.Max(1, this.MaxHealth + 9999), theSource) >= 0;
					case SpellEntityKind.Zombie: return this.Damage(Math.Max(1, this.MaxHealth + 9999), theSource) >= 0;
					case SpellEntityKind.Projectile: this.Projectile.Kill(); return true;
					case SpellEntityKind.GridItem:
						if (this.GridItem != null) { this.GridItem.Remove(); return true; }
						if (this.VanillaItem is ModNativeGridItemHandle) return ((ModNativeGridItemHandle)this.VanillaItem).Remove();
						return false;
					case SpellEntityKind.LawnMower: return this.VanillaItem is ModNativeMowerHandle && ((ModNativeMowerHandle)this.VanillaItem).Kill();
					case SpellEntityKind.Coin: return false; // 金币走 Collect，不走 Kill
					default: return false;
				}
			}
			catch { return false; }
		}

		/// <summary>移除但不结算货币（金币、子弹、格位物品、小推车）；植物/僵尸返回 false（应走 Kill/Damage）。</summary>
		public bool Remove(object theSource = null)
		{
			if (!this.IsValid) return false;
			try
			{
				switch (this.Kind)
				{
					case SpellEntityKind.Coin:
						if (this.Coin != null) { this.Coin.Remove(); return true; }
						if (this.VanillaItem is ModNativeCoinHandle) return ((ModNativeCoinHandle)this.VanillaItem).Remove();
						return false;
					case SpellEntityKind.Projectile: this.Projectile.Kill(); return true;
					case SpellEntityKind.GridItem: return this.Kill(theSource);
					case SpellEntityKind.LawnMower: return this.Kill(theSource);
					default: return false;
				}
			}
			catch { return false; }
		}

		/// <summary>按定义结算并移除金币（原版走 Collect，自定义走 Collect）；其它种类安全返回 false。</summary>
		public bool Collect()
		{
			if (!this.CanCollect || !this.IsValid) return false;
			try
			{
				if (this.Coin != null) { this.Coin.Collect(); return true; }
				if (this.VanillaItem is ModNativeCoinHandle) return ((ModNativeCoinHandle)this.VanillaItem).Collect();
				return false;
			}
			catch { return false; }
		}

		public static SpellTarget FromPlant(ModPlantView v) { return new SpellTarget { Kind = SpellEntityKind.Plant, Plant = v }; }
		public static SpellTarget FromZombie(ModZombieView v) { return new SpellTarget { Kind = SpellEntityKind.Zombie, Zombie = v }; }
		public static SpellTarget FromProjectile(ModProjectileView v) { return new SpellTarget { Kind = SpellEntityKind.Projectile, Projectile = v }; }
		public static SpellTarget FromCoin(ModCoin v) { return new SpellTarget { Kind = SpellEntityKind.Coin, Coin = v }; }
		public static SpellTarget FromGridItem(ModGridItem v) { return new SpellTarget { Kind = SpellEntityKind.GridItem, GridItem = v }; }
		public static SpellTarget FromVanillaCoin(ModNativeCoinHandle h) { return new SpellTarget { Kind = SpellEntityKind.Coin, VanillaItem = h }; }
		public static SpellTarget FromVanillaGridItem(ModNativeGridItemHandle h) { return new SpellTarget { Kind = SpellEntityKind.GridItem, VanillaItem = h }; }
		public static SpellTarget FromMower(ModNativeMowerHandle h) { return new SpellTarget { Kind = SpellEntityKind.LawnMower, VanillaItem = h }; }
	}

	/// <summary>释放者抽象。Entity=单对象；Predicate=满足谓词的多个实体；Null=环境/脚本。</summary>
	public abstract class SpellCaster
	{
		public abstract bool IsAlive { get; }
		public abstract SpellTarget Entity { get; }
		public abstract SpellFaction Faction { get; }
		public virtual IEnumerable<SpellTarget> Entities { get { SpellTarget e = this.Entity; if (e.IsValid) yield return e; } }
	}

	public sealed class EntityCaster : SpellCaster
	{
		public SpellTarget Target;
		public SpellFaction? ExplicitFaction;
		public override bool IsAlive { get { return this.Target.IsValid; } }
		public override SpellTarget Entity { get { return this.Target; } }
		public override SpellFaction Faction
		{
			get
			{
				if (this.ExplicitFaction.HasValue) return this.ExplicitFaction.Value;
				if (this.Target.IsFriendly) return SpellFaction.Plant;
				if (this.Target.IsHostile) return SpellFaction.Zombie;
				return SpellFaction.Environmental;
			}
		}
	}

	public sealed class PredicateCaster : SpellCaster
	{
		public Func<SpellTarget, bool> Predicate;
		public SpellBoard Board;
		public SpellFaction ExplicitFaction = SpellFaction.Plant;
		public SpellTarget[] Resolved = new SpellTarget[0];
		public override bool IsAlive { get { return this.Resolved.Any(t => t.IsValid); } }
		public override SpellTarget Entity { get { return this.Resolved.FirstOrDefault(t => t.IsValid); } }
		public override SpellFaction Faction { get { return this.ExplicitFaction; } }
		public override IEnumerable<SpellTarget> Entities { get { return this.Resolved.Where(t => t.IsValid); } }
	}

	public sealed class NullCaster : SpellCaster
	{
		public override bool IsAlive { get { return true; } }
		public override SpellTarget Entity { get { return default(SpellTarget); } }
		public override SpellFaction Faction { get { return SpellFaction.Environmental; } }
		public override IEnumerable<SpellTarget> Entities { get { yield break; } }
	}

	/// <summary>受击者选择器抽象：唯一契约是返回对象们（快照）。</summary>
	public abstract class SpellTargetSelector
	{
		public abstract List<SpellTarget> Resolve(object theBoard, SpellCast theCast);
	}

	public sealed class SingleTargetSelector : SpellTargetSelector
	{
		private readonly SpellTarget mTarget;
		public SingleTargetSelector(SpellTarget theTarget) { this.mTarget = theTarget; }
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast) { return new List<SpellTarget> { this.mTarget }; }
	}

	public sealed class PredicateTargetSelector : SpellTargetSelector
	{
		public readonly Func<SpellTarget, bool> Predicate;
		public PredicateTargetSelector(Func<SpellTarget, bool> thePredicate) { this.Predicate = thePredicate; }
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			SpellBoard b = theBoard as SpellBoard ?? new SpellBoard(theBoard);
			List<SpellTarget> list = new List<SpellTarget>();
			SpellTarget[] all = b.GetAllTargets();
			for (int i = 0; i < all.Length; i++)
			{
				try { if (this.Predicate == null || this.Predicate(all[i])) list.Add(all[i]); }
				catch (Exception ex) { SpellLogger.Warn("Predicate selector exception isolated: " + ex.Message); }
			}
			return list;
		}
	}

	public sealed class NoneSelector : SpellTargetSelector
	{
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast) { return new List<SpellTarget>(); }
	}

	public sealed class SelfSelector : SpellTargetSelector
	{
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			List<SpellTarget> list = new List<SpellTarget>();
			if (theCast == null) return list;
			for (int i = 0; i < theCast.Casters.Count; i++)
			{
				SpellCaster c = theCast.Casters[i];
				if (c == null) continue;
				foreach (SpellTarget t in c.Entities) if (t.IsValid) list.Add(t);
			}
			return list;
		}
	}

	public sealed class AllSelector : SpellTargetSelector
	{
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast) { return new PredicateTargetSelector(null).Resolve(theBoard, theCast); }
	}

	public enum SpellAreaShape { Circle, Row, Column, Rectangle }

	/// <summary>区域选择器：以施法瞄点为参照，或显式行列矩形；对全部实体种类通用。</summary>
	public sealed class AreaSelector : SpellTargetSelector
	{
		public SpellAreaShape Shape;
		public float Radius;
		public int Row = -1;
		public int Col = -1;
		public int MinRow = -1, MaxRow = -1, MinCol = -1, MaxCol = -1;

		public AreaSelector(SpellAreaShape theShape, float theRadius = 80f) { this.Shape = theShape; this.Radius = Math.Max(0f, theRadius); }

		public static AreaSelector Circle(float theRadius) { return new AreaSelector(SpellAreaShape.Circle, theRadius); }
		public static AreaSelector RowAt(int theRow) { return new AreaSelector(SpellAreaShape.Row) { Row = theRow }; }
		public static AreaSelector ColumnAt(int theCol) { return new AreaSelector(SpellAreaShape.Column) { Col = theCol }; }
		public static AreaSelector Rect(int theMinRow, int theMinCol, int theMaxRow, int theMaxCol) { return new AreaSelector(SpellAreaShape.Rectangle) { MinRow = theMinRow, MinCol = theMinCol, MaxRow = theMaxRow, MaxCol = theMaxCol }; }

		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			SpellBoard board = theBoard as SpellBoard ?? new SpellBoard(theBoard);
			List<SpellTarget> result = new List<SpellTarget>();
			SpellAimPoint aim = theCast != null ? theCast.Aim : default(SpellAimPoint);
			SpellAimPoint norm = board.NormalizeAim(aim);
			if (this.Shape == SpellAreaShape.Circle && !norm.Valid) return result;
			SpellTarget[] all = board.GetAllTargets();
			float radiusScreen = ModNativeWorldApi.DesignToScreenLength(board.BoardObject, this.Radius);
			for (int i = 0; i < all.Length; i++)
			{
				SpellTarget t = all[i];
				if (!t.IsValid) continue;
				bool hit = false;
				switch (this.Shape)
				{
					case SpellAreaShape.Circle:
					{
						// 以实际图像/原版碰撞箱（视觉包围盒）与范围圆相交判定，不再用实体锚点距离。
						hit = t.IntersectsCircle(norm.X, norm.Y, radiusScreen);
						break;
					}
					case SpellAreaShape.Row: hit = this.Row < 0 || t.Row == this.Row; break;
					case SpellAreaShape.Column: hit = this.Col < 0 || t.Col == this.Col; break;
					case SpellAreaShape.Rectangle:
						hit = t.Row >= Math.Min(this.MinRow, this.MaxRow) && t.Row <= Math.Max(this.MinRow, this.MaxRow) && t.Col >= Math.Min(this.MinCol, this.MaxCol) && t.Col <= Math.Max(this.MinCol, this.MaxCol);
						break;
				}
				if (hit) result.Add(t);
			}
			return result;
		}
	}

	/// <summary>距离锚点最近的 N 个实体（先快照后排序；默认按施法瞄点像素距离，其次格位曼哈顿距离）。</summary>
	public sealed class NearestNSelector : SpellTargetSelector
	{
		public int Count;
		public SpellTargetSelector Source;
		public Func<SpellTarget, float> DistanceScorer;
		public NearestNSelector(int theCount, SpellTargetSelector theSource = null, Func<SpellTarget, float> theDistanceScorer = null)
		{
			this.Count = Math.Max(0, theCount); this.Source = theSource; this.DistanceScorer = theDistanceScorer;
		}
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			if (this.Count == 0) return new List<SpellTarget>();
			SpellBoard board = theBoard as SpellBoard ?? new SpellBoard(theBoard);
			List<SpellTarget> candidates = this.Source != null ? this.Source.Resolve(board.BoardObject, theCast) : new PredicateTargetSelector(null).Resolve(board.BoardObject, theCast);
			SpellAimPoint aim = board.NormalizeAim(theCast != null ? theCast.Aim : default(SpellAimPoint));
			Func<SpellTarget, float> scorer = this.DistanceScorer;
			if (scorer == null)
			{
				if (aim.Valid && (aim.X != 0f || aim.Y != 0f))
					scorer = delegate(SpellTarget t) { return t.DistanceToPoint(aim.X, aim.Y); };
				else if (aim.Valid)
					scorer = delegate(SpellTarget t) { return Math.Abs(t.Row - aim.Row) * 100f + Math.Abs(t.Col - aim.Col) * 80f; };
				else
					scorer = delegate(SpellTarget t) { return t.X; };
			}
			List<KeyValuePair<SpellTarget, float>> scored = new List<KeyValuePair<SpellTarget, float>>();
			for (int i = 0; i < candidates.Count; i++)
			{
				SpellTarget t = candidates[i];
				if (!t.IsValid) continue;
				float d;
				try { d = scorer(t); } catch { d = float.MaxValue; }
				if (float.IsNaN(d)) d = float.MaxValue;
				scored.Add(new KeyValuePair<SpellTarget, float>(t, d));
			}
			scored.Sort(delegate(KeyValuePair<SpellTarget, float> a, KeyValuePair<SpellTarget, float> b)
			{
				int c = a.Value.CompareTo(b.Value);
				if (c != 0) return c;
				c = a.Key.Row.CompareTo(b.Key.Row);
				if (c != 0) return c;
				c = a.Key.Col.CompareTo(b.Key.Col);
				if (c != 0) return c;
				return ((int)a.Key.Kind).CompareTo((int)b.Key.Kind);
			});
			List<SpellTarget> result = new List<SpellTarget>();
			for (int i = 0; i < scored.Count && i < this.Count; i++) result.Add(scored[i].Key);
			return result;
		}
	}

	/// <summary>随机 N 个（使用 Cast.Rng 的确定性随机源；先收集再抽取）。</summary>
	public sealed class RandomNSelector : SpellTargetSelector
	{
		public int Count;
		public SpellTargetSelector Source;
		public RandomNSelector(int theCount, SpellTargetSelector theSource = null) { this.Count = Math.Max(0, theCount); this.Source = theSource; }
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			if (this.Count == 0) return new List<SpellTarget>();
			List<SpellTarget> pool = this.Source != null ? this.Source.Resolve(theBoard, theCast) : new PredicateTargetSelector(null).Resolve(theBoard, theCast);
			pool = pool.Where(t => t.IsValid).ToList();
			Random rng = theCast != null ? theCast.Rng : new Random();
			for (int i = pool.Count - 1; i > 0; i--)
			{
				int j = rng.Next(i + 1);
				SpellTarget tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp;
			}
			if (pool.Count > this.Count) pool.RemoveRange(this.Count, pool.Count - this.Count);
			return pool;
		}
	}

	/// <summary>链式选择器：按距离从当前目标跳到最近未访问目标，visited 防环。</summary>
	public sealed class ChainSelector : SpellTargetSelector
	{
		public int Jumps;
		public float MaxJumpRadius;
		public Func<SpellTarget, bool> CandidatePredicate;
		public ChainSelector(int theJumps, float theMaxJumpRadius = 300f, Func<SpellTarget, bool> theCandidatePredicate = null)
		{
			this.Jumps = Math.Max(1, theJumps); this.MaxJumpRadius = Math.Max(0f, theMaxJumpRadius); this.CandidatePredicate = theCandidatePredicate;
		}
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			List<SpellTarget> result = new List<SpellTarget>();
			if (theCast == null) return result;
			SpellBoard chainBoard = new SpellBoard(theBoard);
			SpellTarget[] all = chainBoard.GetAllTargets();
			float maxJumpScreen = ModNativeWorldApi.DesignToScreenLength(chainBoard.BoardObject, this.MaxJumpRadius);
			HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
			SpellTarget current = theCast.Targets.FirstOrDefault(t => t.IsValid);
			if (!current.IsValid) current = theCast.Casters.SelectMany(c => c != null ? c.Entities : Enumerable.Empty<SpellTarget>()).FirstOrDefault(t => t.IsValid);
			for (int jump = 0; jump < this.Jumps && current.IsValid; jump++)
			{
				string key = Key(current);
				if (visited.Contains(key)) break;
				visited.Add(key);
				result.Add(current);
				SpellTarget best = default(SpellTarget);
				float bestDist = float.MaxValue;
				for (int i = 0; i < all.Length; i++)
				{
					SpellTarget cand = all[i];
					if (!cand.IsValid || visited.Contains(Key(cand))) continue;
					if (cand.Kind != current.Kind) continue;
					if (this.CandidatePredicate != null && !this.CandidatePredicate(cand)) continue;
					// 链式跳跃同样按两实体图像/原版碰撞箱间距，而非锚点间距。
					float dist = current.DistanceTo(cand);
					if (dist > maxJumpScreen || dist >= bestDist) continue;
					bestDist = dist; best = cand;
				}
				current = best;
			}
			return result;
		}
		private static string Key(SpellTarget t)
		{
			// 统一使用 RuntimeHelpers.GetHashCode 身份键，避免自定义实体重写 GetHashCode 造成假去重。
			return Targets.Key(t);
		}
	}

	/// <summary>棋盘公开门面：格位/像素/阳光、原版+自定义实体枚举、障碍摆放与查询。</summary>
	public sealed class SpellBoard
	{
		public readonly object BoardObject;

		public SpellBoard(object theBoard)
		{
			this.BoardObject = theBoard ?? ModDebugApi.CurrentBoard;
		}

		public static SpellBoard Current() { return new SpellBoard(ModDebugApi.CurrentBoard); }
		public bool IsValid { get { return this.BoardObject != null; } }
		public int Columns { get { return ModNativeWorldApi.GetGridColumns(this.BoardObject); } }
		public int Rows { get { return ModNativeWorldApi.GetGridRows(this.BoardObject); } }
		public int Sun { get { return ModSceneQuery.Sun(this.BoardObject); } }
		public int Wave { get { return ModSceneQuery.Wave(this.BoardObject); } }
		public int Level { get { return ModSceneQuery.Level(this.BoardObject); } }
		public int GameMode { get { return ModSceneQuery.GameMode(this.BoardObject); } }

		public bool TrySpendSun(int theAmount)
		{
			if (theAmount < 0 || !this.IsValid) return false;
			int sun = ModSceneQuery.Sun(this.BoardObject);
			if (sun < theAmount) return false;
			ModDebugApi.SetSun(this.BoardObject, sun - theAmount);
			return true;
		}

		public void AddSun(int theAmount)
		{
			if (theAmount == 0 || !this.IsValid) return;
			ModDebugApi.SetSun(this.BoardObject, Math.Max(0, ModSceneQuery.Sun(this.BoardObject) + theAmount));
		}

		public int GridToPixelX(int theCol, int theRow) { return ModNativeWorldApi.GridToPixelX(this.BoardObject, theCol, theRow); }
		public int GridToPixelY(int theCol, int theRow) { return ModNativeWorldApi.GridToPixelY(this.BoardObject, theCol, theRow); }

		/// <summary>
		/// 按逻辑虚拟屏坐标拾取格子：以坡度感知的格子实际矩形（与选择框一致的 GetCellBounds）为准，
		/// 屋顶/自定义坡度地图上与高亮格框完全吻合。
		/// </summary>
		public bool TryPickCell(int theScreenX, int theScreenY, out int theRow, out int theCol)
		{
			return ModNativeWorldApi.TryPickCell(this.BoardObject, theScreenX, theScreenY, out theRow, out theCol);
		}

		public bool InBounds(int theRow, int theCol) { return ModNativeWorldApi.IsCellInBounds(this.BoardObject, theRow, theCol); }

		public SpellAimPoint NormalizeAim(SpellAimPoint theAim)
		{
			if (!theAim.Valid) return theAim;
			if (theAim.X == 0f && theAim.Y == 0f && this.IsValid)
			{
				theAim.X = ModNativeWorldApi.GridToPixelX(this.BoardObject, theAim.Col, theAim.Row);
				theAim.Y = ModNativeWorldApi.GridToPixelY(this.BoardObject, theAim.Col, theAim.Row);
			}
			return theAim;
		}

		/// <summary>读取格子原生地形整数（0 None/1 Grass/2 Dirt/3 Pool/4 HighGround）。</summary>
		public int GetNativeTerrain(int theRow, int theCol) { return ModGridApi.GetNativeTerrain(this.BoardObject, theCol, theRow); }

		public SpellTarget[] GetPlants() { return ModSceneApi.GetPlants(this.BoardObject).Select(SpellTarget.FromPlant).ToArray(); }
		public SpellTarget[] GetZombies() { return ModSceneApi.GetZombies(this.BoardObject).Select(SpellTarget.FromZombie).ToArray(); }
		public SpellTarget[] GetProjectiles() { return ModSceneApi.GetProjectiles(this.BoardObject).Select(SpellTarget.FromProjectile).ToArray(); }
		public SpellTarget[] GetCustomCoins() { return ModCoinApi.GetAll(this.BoardObject).Select(SpellTarget.FromCoin).ToArray(); }
		public SpellTarget[] GetCustomGridItems() { return ModGridItemApi.GetAll(this.BoardObject).Select(SpellTarget.FromGridItem).ToArray(); }

		/// <summary>原版 Coin + MOD 自定义 Coin 的统一视图（先快照）。</summary>
		public SpellTarget[] GetCoins()
		{
			List<SpellTarget> list = new List<SpellTarget>();
			ModNativeCoinHandle[] vanilla = ModNativeWorldApi.GetCoins(this.BoardObject);
			for (int i = 0; i < vanilla.Length; i++) list.Add(SpellTarget.FromVanillaCoin(vanilla[i]));
			ModCoin[] custom = ModCoinApi.GetAll(this.BoardObject);
			for (int i = 0; i < custom.Length; i++) list.Add(SpellTarget.FromCoin(custom[i]));
			return list.ToArray();
		}

		/// <summary>原版 GridItem + MOD 自定义格位物品的统一视图（先快照）。</summary>
		public SpellTarget[] GetGridItems()
		{
			List<SpellTarget> list = new List<SpellTarget>();
			ModNativeGridItemHandle[] vanilla = ModNativeWorldApi.GetGridItems(this.BoardObject);
			for (int i = 0; i < vanilla.Length; i++) list.Add(SpellTarget.FromVanillaGridItem(vanilla[i]));
			ModGridItem[] custom = ModGridItemApi.GetAll(this.BoardObject);
			for (int i = 0; i < custom.Length; i++) list.Add(SpellTarget.FromGridItem(custom[i]));
			return list.ToArray();
		}

		public SpellTarget[] GetLawnMowers() { return ModNativeWorldApi.GetLawnMowers(this.BoardObject).Select(SpellTarget.FromMower).ToArray(); }

		/// <summary>全部种类存活实体快照（谓词/区域/随机选择器的统一底座）。</summary>
		public SpellTarget[] GetAllTargets()
		{
			if (!this.IsValid) return Array.Empty<SpellTarget>();
			// 按原顺序取六类快照，只分配一次最终目标数组，避免区域法术逐类扩容和复制。
			var plants = ModSceneApi.GetPlants(BoardObject);
			var zombies = ModSceneApi.GetZombies(BoardObject);
			var projectiles = ModSceneApi.GetProjectiles(BoardObject);
			var coins = GetCoins();
			var gridItems = GetGridItems();
			var mowers = GetLawnMowers();
			var result = new SpellTarget[plants.Length + zombies.Length + projectiles.Length + coins.Length + gridItems.Length + mowers.Length];
			int i = 0;
			foreach (var plant in plants) result[i++] = SpellTarget.FromPlant(plant);
			foreach (var zombie in zombies) result[i++] = SpellTarget.FromZombie(zombie);
			foreach (var projectile in projectiles) result[i++] = SpellTarget.FromProjectile(projectile);
			coins.CopyTo(result, i);
			gridItems.CopyTo(result, i + coins.Length);
			mowers.CopyTo(result, i + coins.Length + gridItems.Length);
			return result;
		}

		/// <summary>格位合法性（占格/植物/障碍/地形）：自定义障碍不会自动占据原版格，因此由法术门面统一判定。</summary>
		public bool CanPlaceObstacleAt(int theRow, int theCol)
		{
			if (!this.IsValid || !this.InBounds(theRow, theCol)) return false;
			int terrain = this.GetNativeTerrain(theRow, theCol);
			if (terrain != 1 && terrain != 2 && terrain != 4) return false; // 草/泥/高地，不可放水面/无效格
			if (ModSceneApi.GetPlantAt(this.BoardObject, theRow, theCol).IsValid) return false;
			if (ModNativeWorldApi.GetGridItemAt(this.BoardObject, theRow, theCol) != null) return false;
			ModGridItem[] all = ModGridItemApi.GetAll(this.BoardObject);
			for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].GridX == theCol && all[i].GridY == theRow) return false;
			return true;
		}

		/// <summary>放原版障碍；墓碑同时受原版 CanAddGraveStoneAt/doAddGraveStones 约束。</summary>
		public bool PlaceObstacle(int theRow, int theCol, ObstacleKind theKind)
		{
			if (!this.IsValid) return false;
			if (theKind == ObstacleKind.GraveStone)
			{
				if (!ModNativeWorldApi.CanAddGraveStoneAt(this.BoardObject, theRow, theCol)) return false;
			}
			else if (!this.CanPlaceObstacleAt(theRow, theCol)) return false;
			ModNativeGridItemHandle handle = ModNativeWorldApi.AddObstacle(this.BoardObject, theKind == ObstacleKind.GraveStone ? ModVanillaObstacleKind.GraveStone : (theKind == ObstacleKind.Ladder ? ModVanillaObstacleKind.Ladder : ModVanillaObstacleKind.Crater), theRow, theCol);
			if (handle == null) return false;
			SpellSystem.RaiseObstaclePlaced(this, theRow, theCol, ObstacleInfo.FromHandle(handle));
			return true;
		}

		/// <summary>放自定义障碍（如冰墙）；需在 CanPlaceObstacleAt 合法时。</summary>
		public ModGridItem PlaceCustomObstacle(int theRow, int theCol, string theDefinitionId)
		{
			if (string.IsNullOrEmpty(theDefinitionId) || !this.CanPlaceObstacleAt(theRow, theCol)) return null;
			ModGridItem item = ModGridItemApi.Spawn(this.BoardObject, theDefinitionId, theCol, theRow);
			if (item == null || !item.IsValid) return null;
			SpellSystem.RaiseObstaclePlaced(this, theRow, theCol, ObstacleInfo.FromCustom(item));
			return item;
		}

		/// <summary>移除某格全部障碍（自定义+原版），返回是否有移除。</summary>
		public bool RemoveObstacle(int theRow, int theCol)
		{
			if (!this.IsValid) return false;
			int removed = 0;
			ModGridItem[] custom = ModGridItemApi.GetAll(this.BoardObject);
			for (int i = custom.Length - 1; i >= 0; i--)
			{
				ModGridItem it = custom[i];
				if (it == null || it.GridX != theCol || it.GridY != theRow) continue;
				ObstacleInfo info = ObstacleInfo.FromCustom(it);
				it.Remove(); removed++;
				SpellSystem.RaiseObstacleRemoved(this, theRow, theCol, info);
			}
			ModNativeGridItemHandle[] vanilla = ModNativeWorldApi.GetGridItems(this.BoardObject);
			for (int i = vanilla.Length - 1; i >= 0; i--)
			{
				ModNativeGridItemHandle h = vanilla[i];
				if (h == null || h.GridX != theCol || h.GridY != theRow) continue;
				ObstacleInfo info = ObstacleInfo.FromHandle(h);
				if (h.Remove()) { removed++; SpellSystem.RaiseObstacleRemoved(this, theRow, theCol, info); }
			}
			return removed > 0;
		}

		/// <summary>查询某格障碍（原版优先，自定义同格通常被占格规则拒绝）。</summary>
		public ObstacleInfo GetObstacleAt(int theRow, int theCol)
		{
			if (!this.IsValid) return ObstacleInfo.None;
			ModNativeGridItemHandle native = ModNativeWorldApi.GetGridItemAt(this.BoardObject, theRow, theCol);
			if (native != null) return ObstacleInfo.FromHandle(native);
			ModGridItem[] custom = ModGridItemApi.GetAll(this.BoardObject);
			for (int i = 0; i < custom.Length; i++) if (custom[i] != null && custom[i].GridX == theCol && custom[i].GridY == theRow) return ObstacleInfo.FromCustom(custom[i]);
			return ObstacleInfo.None;
		}
	}

	/// <summary>统一障碍视图：原版或自定义格位物品。</summary>
	public sealed class ObstacleInfo
	{
		public bool Exists;
		public bool IsCustom;
		public string Id = string.Empty;
		public int Row = -1, Col = -1;
		public ModGridItem Custom;
		public ModNativeGridItemHandle Vanilla;

		public static ObstacleInfo None { get { return new ObstacleInfo(); } }
		public static ObstacleInfo FromCustom(ModGridItem item)
		{
			if (item == null) return None;
			return new ObstacleInfo { Exists = true, IsCustom = true, Id = item.DefinitionId, Row = item.GridY, Col = item.GridX, Custom = item };
		}
		public static ObstacleInfo FromHandle(ModNativeGridItemHandle handle)
		{
			if (handle == null) return None;
			string name = "vanilla:griditem_" + handle.ItemType;
			switch (handle.ItemType)
			{
				case 1: name = "vanilla:gravestone"; break;
				case 2: name = "vanilla:crater"; break;
				case 3: name = "vanilla:ladder"; break;
				case 4: name = "vanilla:portal_circle"; break;
				case 5: name = "vanilla:portal_square"; break;
				case 7: name = "vanilla:scary_pot"; break;
				case 11: name = "vanilla:rake"; break;
			}
			return new ObstacleInfo { Exists = true, IsCustom = false, Id = name, Row = handle.GridY, Col = handle.GridX, Vanilla = handle };
		}
	}
}
