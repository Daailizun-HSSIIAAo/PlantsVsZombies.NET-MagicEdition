using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>派系按钮渲染上下文：派系注册的 RenderButton 可完全自定义按钮的绘制（卡槽外形、图案、文字、动画状态均可）。</summary>
	public sealed class SpellSchoolButtonContext
	{
		public ModUIRect Rect;
		public ModCustomWidget Widget;
		public SpellSchool School;
		public bool Selected;
		public bool Hovered;
		public int Index;
	}

	/// <summary>法术图像渲染上下文：既可绘制在法术按钮的框内，也可绘制在右侧图鉴详情的大图区域。</summary>
	public sealed class SpellImageContext
	{
		public ModUIRect Rect;
		public ModDrawContext Draw;
		public SpellDefinition Spell;
		public SpellSchool School;
		public bool IsDetail;
	}

	/// <summary>法术图像来源：纯绘制委托（自行绘制）或已注册美术/原版图集 Id（单纯一张图片）；为空则由派系默认图像兜底。</summary>
	public sealed class SpellImageDefinition
	{
		public string ArtId = string.Empty;
		public string AtlasImageId = string.Empty;
		public int FrameIndex;
		public Action<SpellImageContext> Render;

		public static SpellImageDefinition Draw(Action<SpellImageContext> theRenderer) { return new SpellImageDefinition { Render = theRenderer }; }
		public static SpellImageDefinition Art(string theArtId, int theFrameIndex = 0) { return new SpellImageDefinition { ArtId = theArtId ?? string.Empty, FrameIndex = theFrameIndex }; }
		public static SpellImageDefinition Atlas(string theImageId) { return new SpellImageDefinition { AtlasImageId = theImageId ?? string.Empty }; }
	}

	/// <summary>派系数据载体：Id/名称/配色/纹章等；具体绘制行为由抽象类 SpellSchool 的子类实现。</summary>
	public sealed class SpellSchoolDefinition
	{
		public string OwnerId = string.Empty;
		public string Id = string.Empty;
		public string Name = string.Empty;
		public string Description = string.Empty;
		/// <summary>可选派系分组（例如「四元素」「时空」）；为空表示独立派系。</summary>
		public string Group = string.Empty;
		public string Glyph = "✦";
		public SexyColor Accent = new SexyColor(160, 130, 255);
		public SexyColor AccentDark = new SexyColor(52, 38, 88);
		public SexyColor Panel = new SexyColor(34, 38, 58);
	}

	/// <summary>
	/// 抽象派系类：与 Spell 对应，子类继承后实现 RenderButton（派系卡槽按钮如何显示）与 RenderDefaultSpellImage（派系默认法术图/未设置图片的法术兜底）。
	/// </summary>
	public abstract class SpellSchool
	{
		public SpellSchoolDefinition Definition { get; private set; }
		protected SpellSchool(SpellSchoolDefinition theDefinition)
		{
			if (theDefinition == null) throw new ArgumentNullException("theDefinition");
			this.Definition = theDefinition;
		}
		public string Id { get { return this.Definition.Id; } }
		public string OwnerId { get { return this.Definition.OwnerId; } }
		public string Name { get { return this.Definition.Name; } }
		public string Description { get { return this.Definition.Description; } }
		public string Group { get { return this.Definition.Group; } }
		public string Glyph { get { return this.Definition.Glyph; } }
		public SexyColor Accent { get { return this.Definition.Accent; } }
		public SexyColor AccentDark { get { return this.Definition.AccentDark; } }
		public SexyColor Panel { get { return this.Definition.Panel; } }

		/// <summary>抽象函数 1：绘制派系卡槽按钮；按钮外形、图案、文字、选中/悬停状态均由派系自定义。</summary>
		public abstract void RenderButton(SpellSchoolButtonContext context);
		/// <summary>抽象函数 2：绘制派系默认法术图像（法术未设图片时用于按钮框与详情大图）。</summary>
		public abstract void RenderDefaultSpellImage(SpellImageContext context);
		/// <summary>可选：详情大图的默认画法；默认转发到 RenderDefaultSpellImage。</summary>
		public virtual void RenderDefaultSpellDetailImage(SpellImageContext context) { this.RenderDefaultSpellImage(context); }

		/// <summary>按当前调用程序集作为 Owner 注册；注册后图鉴顶栏/默认图片即使用该子类。</summary>
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		public SpellSchool Register()
		{
			string owner;
			try { owner = ModContext.ResolveOwner(Assembly.GetCallingAssembly()).Id; }
			catch { owner = "magic_edition"; }
			if (string.IsNullOrEmpty(owner) || owner == "unknown") owner = "magic_edition";
			this.Definition.OwnerId = owner;
			return SpellSchoolRegistry.Register(this);
		}
		public bool Unregister() { return SpellSchoolRegistry.Unregister(this.Definition.Id); }
	}

	public static class SpellSchoolRegistry
	{
		private static readonly object sLock = new object();
		private static readonly Dictionary<string, SpellSchool> sSchools = new Dictionary<string, SpellSchool>(StringComparer.OrdinalIgnoreCase);
		private static readonly List<string> sOrder = new List<string>();

		public static string NormalizeId(string theId)
		{
			if (string.IsNullOrWhiteSpace(theId)) return "arcane";
			return theId.Trim().ToLowerInvariant();
		}

		public static SpellSchool Register(SpellSchool theSchool)
		{
			if (theSchool == null || theSchool.Definition == null || string.IsNullOrWhiteSpace(theSchool.Definition.Id)) throw new ArgumentException("SpellSchool instance with Definition.Id is required.");
			SpellSchoolDefinition def = theSchool.Definition;
			string owner = string.IsNullOrEmpty(def.OwnerId) ? "magic_edition" : def.OwnerId;
			string id = NormalizeId(def.Id);
			def.Id = id; def.OwnerId = owner;
			if (string.IsNullOrEmpty(def.Name)) def.Name = id;
			if (string.IsNullOrEmpty(def.Glyph)) def.Glyph = "✦";
			lock (sLock)
			{
				SpellSchool old;
				if (sSchools.TryGetValue(id, out old) && old != null && !string.Equals(old.OwnerId, owner, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Spell school Id collision: " + id);
				sSchools[id] = theSchool;
				if (!sOrder.Contains(id)) sOrder.Add(id);
			}
			return theSchool;
		}

		public static SpellSchool Get(string theId)
		{
			string id = NormalizeId(theId);
			lock (sLock) { SpellSchool s; return sSchools.TryGetValue(id, out s) ? s : null; }
		}

		public static SpellSchool[] All()
		{
			lock (sLock) return sOrder.Select(id => sSchools.TryGetValue(id, out SpellSchool s) ? s : null).Where(s => s != null).ToArray();
		}
		public static bool Unregister(string theId)
		{
			string id = NormalizeId(theId);
			lock (sLock) { if (sSchools.Remove(id)) { sOrder.Remove(id); return true; } return false; }
		}

		public static int RemoveByOwner(string theOwnerId)
		{
			if (string.IsNullOrEmpty(theOwnerId)) return 0;
			lock (sLock)
			{
				List<string> remove = sSchools.Where(kv => string.Equals(kv.Value.OwnerId, theOwnerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
				for (int i = 0; i < remove.Count; i++) { sSchools.Remove(remove[i]); sOrder.Remove(remove[i]); }
				return remove.Count;
			}
		}
	}

	/// <summary>解锁判定进度快照（由魔法版 Profile 提供；第三方可按需扩展）。</summary>
	public sealed class MagicUnlockContext
	{
		public int HighestClearedLevel;
		public int ZombiesKilled;
		public int Wins;
		public int TotalCasts;
		public int LoadoutCount;
	}

	/// <summary>法术自定义解锁条件：每张法术自己声明（击杀数/通关关卡/施法次数/任意自定义谓词）与说明、进度文本。</summary>
	public sealed class SpellUnlockCondition
	{
		public string Id = "always";
		public string Description = string.Empty;
		public int Threshold;
		public Func<MagicUnlockContext, bool> Predicate;
		public Func<MagicUnlockContext, string> ProgressFormatter;

		public bool IsMet(MagicUnlockContext ctx)
		{
			try { return this.Predicate == null || this.Predicate(ctx ?? new MagicUnlockContext()); }
			catch { return false; }
		}

		public string ProgressText(MagicUnlockContext ctx)
		{
			try { return this.ProgressFormatter != null ? this.ProgressFormatter(ctx ?? new MagicUnlockContext()) : (this.IsMet(ctx) ? "已达成" : "未达成"); }
			catch { return "未达成"; }
		}
	}

	public static class MagicUnlockConditions
	{
		public static SpellUnlockCondition Always(string desc = null)
		{
			return new SpellUnlockCondition { Id = "always", Description = desc ?? "初始即解锁", Threshold = 0, Predicate = c => true, ProgressFormatter = c => "已解锁" };
		}
		public static SpellUnlockCondition KillZombies(int count, string desc = null)
		{
			count = Math.Max(1, count);
			return new SpellUnlockCondition
			{
				Id = "kill_zombies", Threshold = count, Description = desc ?? ("累计击杀 " + count + " 只僵尸"),
				Predicate = c => c.ZombiesKilled >= count, ProgressFormatter = c => "已击杀 " + Math.Min(c.ZombiesKilled, count) + " / " + count + " 只僵尸"
			};
		}
		public static SpellUnlockCondition ClearLevel(int level, string desc = null)
		{
			level = Math.Max(1, level);
			return new SpellUnlockCondition
			{
				Id = "clear_level", Threshold = level, Description = desc ?? ("通关第 " + level + " 关（任意模式）"),
				Predicate = c => c.HighestClearedLevel >= level, ProgressFormatter = c => "最高通关：第 " + c.HighestClearedLevel + " 关 / 需要第 " + level + " 关"
			};
		}
		public static SpellUnlockCondition WinCount(int count, string desc = null)
		{
			count = Math.Max(1, count);
			return new SpellUnlockCondition
			{
				Id = "wins", Threshold = count, Description = desc ?? ("累计通关 " + count + " 次"),
				Predicate = c => c.Wins >= count, ProgressFormatter = c => "已通关 " + Math.Min(c.Wins, count) + " / " + count + " 次"
			};
		}
		public static SpellUnlockCondition CastCount(int count, string desc = null)
		{
			count = Math.Max(1, count);
			return new SpellUnlockCondition
			{
				Id = "cast_count", Threshold = count, Description = desc ?? ("累计成功施法 " + count + " 次"),
				Predicate = c => c.TotalCasts >= count, ProgressFormatter = c => "已施法 " + Math.Min(c.TotalCasts, count) + " / " + count + " 次"
			};
		}
		public static SpellUnlockCondition Custom(string id, string desc, Func<MagicUnlockContext, bool> pred, Func<MagicUnlockContext, string> progress = null)
		{
			return new SpellUnlockCondition { Id = string.IsNullOrEmpty(id) ? "custom" : id, Description = desc ?? "", Predicate = pred, ProgressFormatter = progress };
		}
		public static SpellUnlockCondition All(string desc, params SpellUnlockCondition[] parts)
		{
			parts = parts ?? new SpellUnlockCondition[0];
			return new SpellUnlockCondition
			{
				Id = "all", Description = desc, Predicate = c => parts.All(p => p != null && p.IsMet(c)),
				ProgressFormatter = c => string.Join("；", parts.Where(p => p != null).Select(p => p.ProgressText(c)))
			};
		}
		public static SpellUnlockCondition Any(string desc, params SpellUnlockCondition[] parts)
		{
			parts = parts ?? new SpellUnlockCondition[0];
			return new SpellUnlockCondition
			{
				Id = "any", Description = desc, Predicate = c => parts.Any(p => p != null && p.IsMet(c)),
				ProgressFormatter = c => string.Join(" 或 ", parts.Where(p => p != null).Select(p => p.ProgressText(c)))
			};
		}
	}
	public static class SpellUsageText
	{
		public static string Describe(SpellUsageFlags flags)
		{
			List<string> parts = new List<string>();
			if ((flags & SpellUsageFlags.Plant) != 0) parts.Add("植物");
			if ((flags & SpellUsageFlags.Zombie) != 0) parts.Add("僵尸");
			if ((flags & SpellUsageFlags.Player) != 0) parts.Add("玩家");
			if ((flags & SpellUsageFlags.Special) != 0) parts.Add("特殊对象");
			return parts.Count == 0 ? "无" : string.Join("、", parts);
		}
		public static string CategoryName(SpellExclusivity ex)
		{
			switch (ex)
			{
				case SpellExclusivity.PlantExclusive: return "植物专属";
				case SpellExclusivity.ZombieExclusive: return "僵尸专属";
				case SpellExclusivity.PlayerExclusive: return "玩家专属";
				case SpellExclusivity.SpecialExclusive: return "特殊专属";
				default: return "非专有";
			}
		}
	}
}
