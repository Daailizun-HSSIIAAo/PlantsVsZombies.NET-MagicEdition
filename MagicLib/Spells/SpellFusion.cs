using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lawn.Modding;
using MagicEdition.Gameplay;
using Sexy;

namespace MagicEdition.Spells
{
	/// <summary>
	/// 法术合成配方：≥2 个材料法术合成 1 个产物法术。
	/// 产物自动归属「综合」派系并标记 FusionOnly（自动入已解锁图鉴，但不能在选卡页直接选入）。
	/// </summary>
	public sealed class SpellFusionRecipe
	{
		public string Id = string.Empty;
		public List<string> Materials = new List<string>();
		public string ResultSpellId = string.Empty;
		/// <summary>方式二（选卡相邻）：true 要求材料顺序与配方完全一致；false 为多重集匹配（顺序不限，但必须紧贴在一起）。</summary>
		public bool Ordered;
		/// <summary>是否参与方式二（选卡页已选顺序条相邻合成）。</summary>
		public bool EnableOnLoadout = true;
		/// <summary>是否参与方式一（同一世界对象身上绑定多个法术触发合成；不区分顺序，只看材料多重集是否齐备）。</summary>
		public bool EnableOnBinding = true;
		public string OwnerId = string.Empty;
		/// <summary>
		/// 可选：方式一合成产物的绑定选项定制钩子。材料绑定选项合并（触发器并集 + 补齐周期）之后、正式绑定产物之前调用，
		/// 可就地覆盖产物触发方式/周期/最大次数/持久化 Id/施法者与瞄点工厂等（例如产物固定为「每 3s 触发、最多 3 次」，
		/// 而不沿用材料的时间参数）。方式二（选卡合成）不涉及绑定，不会调用。不参与存档序列化，需在内容初始化时注册配方时提供。
		/// </summary>
		public Action<SpellBindingOptions> ProductBindingTweaks;

		public SpellFusionRecipe Clone()
		{
			return new SpellFusionRecipe
			{
				Id = this.Id, Materials = new List<string>(this.Materials), ResultSpellId = this.ResultSpellId,
				Ordered = this.Ordered, EnableOnLoadout = this.EnableOnLoadout, EnableOnBinding = this.EnableOnBinding, OwnerId = this.OwnerId,
				ProductBindingTweaks = this.ProductBindingTweaks
			};
		}
	}

	/// <summary>
	/// 法术合成系统（MagicLib 子模块）：
	/// 1) 合成产物学派固定为「综合」（Id = comprehensive），未遇到过该派系的任何法术时不在浏览页显示，产物一旦合成/授予解锁即自动加入已解锁图鉴；
	/// 2) 方式一（绑定合成）：仅针对绑定到植物/僵尸等世界实体身上的法术集合，凑齐配方材料时移除原料绑定并绑定产物；玩家本人的已选法术不参与；
	/// 3) 方式二（选卡相邻合成）：选卡阶段不执行合成、不显示结果（保留原始选择与顺序供调整）；进游戏后的运行时可用法术列表中，
	///    相邻连续片段匹配配方时替换为产物，产物重复占据原材料的多个槽位（长度不变、不释放空位），不相邻不合成。
	/// </summary>
	public static class SpellFusion
	{
		public const string SchoolId = "comprehensive";
		public const string SchoolName = "综合";
		private const int MaxBindingFusionsPerTargetPerTick = 8;

		private sealed class ReferenceComparer : IEqualityComparer<object>
		{
			public static readonly ReferenceComparer Instance = new ReferenceComparer();
			public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
			public int GetHashCode(object obj) { return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj); }
		}

		private sealed class RecipeEntry
		{
			public SpellFusionRecipe Recipe;
			public long Sequence;
		}

		private sealed class ComprehensiveSchool : SpellSchool
		{
			public ComprehensiveSchool(SpellSchoolDefinition def) : base(def) { }

			public override void RenderButton(SpellSchoolButtonContext ctx)
			{
				if (ctx == null || ctx.School == null) return;
				SpellSchool s = ctx.School; ModUIRect r = ctx.Rect;
				SexyColor accent = s.Accent, dark = s.AccentDark;
				SexyColor bg = ctx.Selected
					? new SexyColor(Math.Min(255, dark.mRed + 30), Math.Min(255, dark.mGreen + 24), Math.Min(255, dark.mBlue + 30), 250)
					: new SexyColor(ctx.Hovered ? Math.Min(255, s.Panel.mRed + 22) : s.Panel.mRed, ctx.Hovered ? Math.Min(255, s.Panel.mGreen + 18) : s.Panel.mGreen, ctx.Hovered ? Math.Min(255, s.Panel.mBlue + 24) : s.Panel.mBlue, 244);
				ModUIPaint.RoundedRect(r, 7, bg);
				ModUIPaint.RoundedOutline(r, 7, ctx.Selected || ctx.Hovered ? accent : new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 100), ctx.Selected ? 2 : 1);
				int cx = r.X + r.Width / 2, cy = r.Y + 18;
				ModUIPaint.Circle(cx, cy, 13, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 46));
				ModDrawApi.DrawLine(cx - 9, cy + 5, cx + 9, cy - 5, 2, new SexyColor(255, 170, 110));
				ModDrawApi.DrawLine(cx - 9, cy - 5, cx + 9, cy + 5, 2, new SexyColor(150, 220, 255));
				ModDrawApi.DrawText(s.Glyph, cx, cy - 7, new SexyColor(255, 250, 235), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, 0.9f);
				ModDrawApi.DrawText(s.Name, cx, r.Y + r.Height - 27, ctx.Selected ? new SexyColor(255, 242, 190) : new SexyColor(255, 220, 170), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER);
				if (ctx.Selected) ModUIPaint.RoundedRect(new ModUIRect(r.X + 12, r.Bottom - 4, r.Width - 24, 3), 1, accent);
			}

			public override void RenderDefaultSpellImage(SpellImageContext ctx)
			{
				SpellSchool s = ctx != null && ctx.School != null ? ctx.School : SpellSchoolRegistry.Get(SchoolId);
				if (s == null || ctx == null) return;
				SexyColor accent = s.Accent, dark = s.AccentDark;
				ModUIRect r = ctx.Rect;
				ModUIPaint.GradientRect(r, new SexyColor(Math.Min(255, dark.mRed + 45), Math.Min(255, dark.mGreen + 28), Math.Min(255, dark.mBlue + 40)), new SexyColor(dark.mRed / 2 + 12, dark.mGreen / 2 + 12, dark.mBlue / 2 + 18), false);
				int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
				int baseR = Math.Max(12, Math.Min(r.Width, r.Height) / 3);
				for (int ring = 0; ring < 3; ring++)
					DrawRing(cx, cy, baseR + ring * (ctx.IsDetail ? 12 : 6), new SexyColor(255, 210 - ring * 20, 120 + ring * 35, 120 - ring * 30), ring == 0 ? 2 : 1);
				ModDrawApi.DrawLine(cx - baseR, cy + baseR / 2, cx + baseR, cy - baseR / 2, 2, new SexyColor(255, 175, 115));
				ModDrawApi.DrawLine(cx - baseR, cy - baseR / 2, cx + baseR, cy + baseR / 2, 2, new SexyColor(150, 220, 255));
				ModDrawApi.DrawText(s.Glyph, cx, cy - (ctx.IsDetail ? 15 : 10), new SexyColor(255, 252, 240), Sexy.TodLib.DrawStringJustification.DS_ALIGN_CENTER, ctx.IsDetail ? 1.8f : 1.2f);
			}

			private static void DrawRing(int cx, int cy, int radius, SexyColor color, int thickness)
			{
				if (radius <= 0) return;
				int px = cx + radius, py = cy, segs = 36;
				for (int i = 1; i <= segs; i++)
				{
					double a = i * Math.PI * 2 / segs;
					int x = cx + (int)Math.Round(Math.Cos(a) * radius), y = cy + (int)Math.Round(Math.Sin(a) * radius);
					ModDrawApi.DrawLine(px, py, x, y, thickness, color); px = x; py = y;
				}
			}
		}

		private static readonly object sGate = new object();
		private static readonly Dictionary<string, RecipeEntry> sRecipes = new Dictionary<string, RecipeEntry>(StringComparer.OrdinalIgnoreCase);
		private static long sNextSequence;
		private static int sVersion;
		private static bool sBound;
		private static readonly HashSet<object> sDirtyBoards = new HashSet<object>(ReferenceComparer.Instance);
		private static readonly Dictionary<int, SpellFusionRecipe[]> sLoadoutCache = new Dictionary<int, SpellFusionRecipe[]>();
		private static int sLoadoutCacheVersion = -1;

		public static int Version { get { lock (sGate) return sVersion; } }

		public static void EnsureSchool()
		{
			if (SpellSchoolRegistry.Get(SchoolId) != null) return;
			try
			{
				SpellSchoolRegistry.Register(new ComprehensiveSchool(new SpellSchoolDefinition
				{
					Id = SchoolId,
					Name = SchoolName,
					Description = "由多种法术融合而成的综合学派。合成法术会自动加入已解锁图鉴，但不能直接选入；在选卡页让材料相邻排列，进入关卡后即自动合成（产物占据原材料槽位）。",
					OwnerId = MagicContent.Owner,
					Group = string.Empty,
					Glyph = "合",
					Accent = new SexyColor(255, 208, 112),
					AccentDark = new SexyColor(116, 66, 128),
					Panel = new SexyColor(64, 40, 76)
				}));
			}
			catch (Exception ex) { SpellLogger.Warn("SpellFusion EnsureSchool exception: " + ex.Message); }
		}

		/// <summary>挂载绑定变化监听（幂等）；只把棋盘加入待检查集合，实际替换延迟到 Tick 中安全执行。</summary>
		public static void Initialize()
		{
			EnsureSchool();
			lock (sGate)
			{
				if (sBound) return;
				sBound = true;
			}
			SpellBindings.BindingAdded += OnBindingAdded;
		}

		public static void Shutdown()
		{
			lock (sGate)
			{
				sBound = false;
				sDirtyBoards.Clear();
			}
			try { SpellBindings.BindingAdded -= OnBindingAdded; } catch { }
			ClearAllRecipes();
		}

		public static void ClearBoard(object board)
		{
			if (board == null) return;
			lock (sGate) sDirtyBoards.Remove(board);
		}

		// ================= 配方注册 =================
		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellFusionRecipe RegisterRecipe(SpellFusionRecipe theRecipe)
		{
			return RegisterRecipeInternal(theRecipe, ModContext.ResolveOwner(System.Reflection.Assembly.GetCallingAssembly()).Id);
		}

		private static SpellFusionRecipe RegisterRecipeInternal(SpellFusionRecipe theRecipe, string ownerId)
		{
			if (theRecipe == null) throw new ArgumentNullException("theRecipe");
			if (theRecipe.Materials == null || theRecipe.Materials.Count < 2) throw new ArgumentException("Spell fusion recipe requires at least 2 materials.");
			if (string.IsNullOrWhiteSpace(theRecipe.ResultSpellId)) throw new ArgumentException("Spell fusion recipe ResultSpellId is required.");

			SpellFusionRecipe r = theRecipe.Clone();
			r.OwnerId = string.IsNullOrWhiteSpace(r.OwnerId) ? (string.IsNullOrWhiteSpace(ownerId) || ownerId == "unknown" ? MagicContent.Owner : ownerId) : r.OwnerId;
			r.Materials = r.Materials.Where(m => !string.IsNullOrWhiteSpace(m)).Select(CanonicalSpellId).ToList();
			r.ResultSpellId = CanonicalSpellId(r.ResultSpellId);
			if (r.Materials.Count < 2) throw new ArgumentException("Spell fusion recipe requires at least 2 non-empty materials.");
			if (string.IsNullOrWhiteSpace(r.Id)) r.Id = r.OwnerId + ":" + string.Join("+", r.Materials.ToArray()) + "=" + r.ResultSpellId;

			EnsureSchool();
			lock (sGate)
			{
				sRecipes[r.Id] = new RecipeEntry { Recipe = r, Sequence = ++sNextSequence };
				sVersion++;
			}
			RefreshInferredPowers();
			return r;
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellFusionRecipe RegisterRecipe(string theResultSpellId, params string[] theMaterialSpellIds)
		{
			SpellFusionRecipe r = new SpellFusionRecipe { ResultSpellId = theResultSpellId, Materials = theMaterialSpellIds != null ? new List<string>(theMaterialSpellIds) : new List<string>() };
			return RegisterRecipeInternal(r, ModContext.ResolveOwner(System.Reflection.Assembly.GetCallingAssembly()).Id);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		public static SpellFusionRecipe RegisterRecipe(string theId, IEnumerable<string> theMaterials, string theResultSpellId, bool theOrdered = false)
		{
			SpellFusionRecipe r = new SpellFusionRecipe { Id = theId, Materials = theMaterials != null ? new List<string>(theMaterials) : new List<string>(), ResultSpellId = theResultSpellId, Ordered = theOrdered };
			return RegisterRecipeInternal(r, ModContext.ResolveOwner(System.Reflection.Assembly.GetCallingAssembly()).Id);
		}

		public static bool UnregisterRecipe(string theId)
		{
			if (string.IsNullOrWhiteSpace(theId)) return false;
			lock (sGate)
			{
				if (!sRecipes.Remove(theId)) return false;
				sVersion++;
			}
			RefreshInferredPowers();
			return true;
		}

		public static int RemoveRecipesByOwner(string theOwnerId)
		{
			if (string.IsNullOrWhiteSpace(theOwnerId)) return 0;
			int removed;
			lock (sGate)
			{
				List<string> keys = sRecipes.Where(kv => string.Equals(kv.Value.Recipe.OwnerId, theOwnerId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
				foreach (string k in keys) sRecipes.Remove(k);
				if (keys.Count > 0) sVersion++;
				removed = keys.Count;
			}
			if (removed > 0) RefreshInferredPowers();
			return removed;
		}

		public static SpellFusionRecipe[] GetRecipes()
		{
			lock (sGate) return sRecipes.Values.OrderBy(e => e.Sequence).Select(e => e.Recipe.Clone()).ToArray();
		}

		public static void ClearAllRecipes()
		{
			lock (sGate) { sRecipes.Clear(); sVersion++; }
			RefreshInferredPowers();
		}

		// ================= 合成产物法强自动推断 =================
		// 按定义对象保留声明值。同一 Id 在热重载后可能对应另一份声明。
		private sealed class ProductDeclaration
		{
			public string SchoolId;
			public bool FusionOnly;
			public float Power;
		}
		private static readonly Dictionary<SpellDefinition, ProductDeclaration> sProducts = new Dictionary<SpellDefinition, ProductDeclaration>();

		/// <summary>
		/// 同步合成产物派系与直选限制，仅对未显式设定法强（HasExplicitPower == false）的产物推断法强。
		/// 产物法强 = ceil( Σ各原料有效法强 × 原料数量对应的默认总倍率 )，即复用抽法术累计费用公式但去掉基础点数：
		/// ZombieSpellRollModule.GetCostMultiplier(null, 原料数 - 1)，原料数 1..5 默认倍率为 1、1、1.5、2、2.5。
		/// 例：2 个原料 Power 1.0 + 1.5 = 2.5，总倍率 1 → ceil(2.5)=3；3 个原料 Power 1、1.2、1.5 之和 3.7 ×1.5=5.55 → ceil=6。
		/// 若某原料也是未显式设定法强的合成产物，则先递归推断该原料的法强（含环状配方保护）。
		/// </summary>
		public static void RefreshInferredPowers()
		{
			lock (sGate)
			{
				if (sRecipes.Count == 0 && sProducts.Count == 0) return;
				// 配方允许先于内容注册。第一次能解析短 Id 时将其固定为带归属的完整 Id。
				List<SpellFusionRecipe> recipes = sRecipes.Values.OrderBy(e => e.Sequence).Select(e => e.Recipe).ToList();
				foreach (SpellFusionRecipe r in recipes)
				{
					r.ResultSpellId = CanonicalSpellId(r.ResultSpellId);
					for (int i = 0; i < r.Materials.Count; i++) r.Materials[i] = CanonicalSpellId(r.Materials[i]);
				}
				sLoadoutCacheVersion = -1;
				Dictionary<string, SpellFusionRecipe> byResult = BuildFirstRecipeMap(recipes);
				// 先还原已撤销或被替换的产物，以便其他配方立即按原料的原始法强计算。
				foreach (SpellDefinition old in sProducts.Keys.ToArray())
				{
					if (byResult.ContainsKey(old.Id) && ReferenceEquals(MagicSpellCatalog.Get(old.Id), old)) continue;
					ProductDeclaration original = sProducts[old];
					old.SchoolId = original.SchoolId;
					old.FusionOnly = original.FusionOnly;
					if (!old.HasExplicitPower) old.SetInferredPower(original.Power);
					sProducts.Remove(old);
				}
				foreach (KeyValuePair<string, SpellFusionRecipe> kv in byResult)
				{
					SpellDefinition def = MagicSpellCatalog.Get(kv.Key);
					if (def == null) continue;
					if (!sProducts.ContainsKey(def))
						sProducts.Add(def, new ProductDeclaration { SchoolId = def.SchoolId, FusionOnly = def.FusionOnly, Power = def.Power });
					def.SchoolId = SchoolId;
					def.FusionOnly = true;
					if (!def.HasExplicitPower)
						def.SetInferredPower(ComputeInferredFromRecipe(kv.Value, byResult, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
				}
			}
		}

		/// <summary>按配方计算某合成产物的推断法强（无论该产物是否显式设定过法强；无对应配方则返回其当前 Power）。</summary>
		public static float ComputeInferredPower(string theResultSpellId)
		{
			if (string.IsNullOrWhiteSpace(theResultSpellId)) return 1f;
			SpellDefinition resultDef = MagicSpellCatalog.Get(theResultSpellId);
			string key = resultDef != null ? resultDef.Id : CanonicalSpellId(theResultSpellId);
			List<SpellFusionRecipe> recipes;
			lock (sGate) recipes = sRecipes.Values.OrderBy(e => e.Sequence).Select(e => e.Recipe.Clone()).ToList();
			Dictionary<string, SpellFusionRecipe> byResult = BuildFirstRecipeMap(recipes);
			SpellFusionRecipe found;
			if (!byResult.TryGetValue(key, out found)) return resultDef != null ? resultDef.Power : 1f;
			return ComputeInferredFromRecipe(found, byResult, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
		}

		private static Dictionary<string, SpellFusionRecipe> BuildFirstRecipeMap(List<SpellFusionRecipe> recipes)
		{
			Dictionary<string, SpellFusionRecipe> map = new Dictionary<string, SpellFusionRecipe>(StringComparer.OrdinalIgnoreCase);
			foreach (SpellFusionRecipe r in recipes)
			{
				if (r == null || string.IsNullOrWhiteSpace(r.ResultSpellId)) continue;
				string key = CanonicalSpellId(r.ResultSpellId);
				if (!map.ContainsKey(key)) map[key] = r;
			}
			return map;
		}

		private static float ComputeInferredFromRecipe(SpellFusionRecipe recipe, Dictionary<string, SpellFusionRecipe> byResult, HashSet<string> visiting)
		{
			if (recipe == null || recipe.Materials == null || recipe.Materials.Count == 0) return 1f;
			string resultKey = recipe.ResultSpellId;
			if (!visiting.Add(resultKey)) return 1f; // 环状配方保护：环上回退 1 防止死循环
			double sum = 0d;
			foreach (string mid in recipe.Materials)
			{
				SpellDefinition mat = MagicSpellCatalog.Get(mid);
				double mp = 0d;
				if (mat != null)
				{
					if (mat.HasExplicitPower) mp = mat.Power;
					else
					{
						SpellFusionRecipe matRecipe;
						if (!string.IsNullOrWhiteSpace(mat.Id) && byResult.TryGetValue(mat.Id, out matRecipe))
							mp = ComputeInferredFromRecipe(matRecipe, byResult, visiting);
						else mp = mat.Power;
					}
				}
				if (double.IsNaN(mp) || double.IsInfinity(mp) || mp < 0d) mp = 0d;
				sum += mp;
				if (sum >= float.MaxValue) { sum = float.MaxValue; break; }
			}
			visiting.Remove(resultKey);
			float mul = ZombieSpellRollModule.GetCostMultiplier(null, recipe.Materials.Count - 1); // 1..5 个原料：1、1、1.5、2、2.5
			double raw = sum * (double)mul;
			if (double.IsNaN(raw) || raw <= 0d) return 0f;
			if (double.IsInfinity(raw) || raw > float.MaxValue) return float.MaxValue;
			double inferred = Math.Ceiling(raw - 1e-6); // 只对最终累计法强取整，不乘任何基础点数
			if (double.IsNaN(inferred) || inferred <= 0d) return 0f;
			return inferred >= float.MaxValue ? float.MaxValue : (float)inferred;
		}

		private static string CanonicalSpellId(string raw)
		{
			string t = raw.Trim();
			SpellDefinition def = MagicSpellCatalog.Get(t);
			return def != null ? def.Id : t;
		}

		// ================= 方式二：运行时可用列表相邻合成（占多个槽位，不改存档） =================
		/// <summary>
		/// 把原始已选法术列表折算为「本关运行时可用列表」：返回列表长度与输入严格相等。
		/// 从左到右扫描连续相邻片段，命中配方（默认不区分顺序的多重集匹配，Ordered=true 时按顺序匹配）则把该段全部替换为产物 Id，
		/// 因此 N 个相邻材料合成 1 个产物后，运行时对应位置为 N 个产物（占 N 个槽位）；不相邻或凑不齐材料不合成。
		/// 每次命中产物会调用 MagicProfileStore.GrantUnlock 自动加入已解锁图鉴。
		/// </summary>
		public static List<string> BuildRuntimeLoadout(IList<string> theRawLoadout)
		{
			List<string> result = new List<string>();
			if (theRawLoadout == null) return result;
			for (int i = 0; i < theRawLoadout.Count; i++) result.Add(theRawLoadout[i]);

			SpellFusionRecipe[] candidates = GetLoadoutCandidates();
			if (candidates.Length == 0 || result.Count < 2) return result;

			for (int i = 0; i < result.Count; i++)
			{
				SpellFusionRecipe hit = null;
				for (int r = 0; r < candidates.Length; r++)
				{
					SpellFusionRecipe recipe = candidates[r];
					int m = recipe.Materials.Count;
					if (i + m > result.Count) continue;
					if (MatchesAdjacentWindow(result, i, m, recipe)) { hit = recipe; break; }
				}
				if (hit != null)
				{
					for (int k = 0; k < hit.Materials.Count; k++) result[i + k] = hit.ResultSpellId;
					GrantProduct(hit.ResultSpellId);
					i += hit.Materials.Count - 1;
				}
			}
			return result;
		}

		private static bool MatchesAdjacentWindow(List<string> list, int start, int count, SpellFusionRecipe recipe)
		{
			if (recipe.Ordered)
			{
				for (int k = 0; k < count; k++) if (!string.Equals(list[start + k], recipe.Materials[k], StringComparison.OrdinalIgnoreCase)) return false;
				return true;
			}
			Dictionary<string, int> need = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			foreach (string m in recipe.Materials) { int c; need.TryGetValue(m, out c); need[m] = c + 1; }
			Dictionary<string, int> got = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			for (int k = 0; k < count; k++)
			{
				string id = list[start + k];
				int c; got.TryGetValue(id, out c); got[id] = c + 1;
			}
			foreach (KeyValuePair<string, int> kv in need)
			{
				int g; if (!got.TryGetValue(kv.Key, out g) || g != kv.Value) return false;
			}
			return got.Count == need.Count;
		}

		private static SpellFusionRecipe[] GetLoadoutCandidates()
		{
			lock (sGate)
			{
				if (sLoadoutCacheVersion == sVersion && sLoadoutCache.TryGetValue(1, out SpellFusionRecipe[] cached)) return cached;
				SpellFusionRecipe[] arr = sRecipes.Values
					.Where(e => e.Recipe.EnableOnLoadout && e.Recipe.Materials.Count >= 2 && MagicSpellCatalog.Get(e.Recipe.ResultSpellId) != null)
					.OrderByDescending(e => e.Recipe.Materials.Count)
					.ThenByDescending(e => e.Sequence)
					.Select(e => e.Recipe.Clone())
					.ToArray();
				sLoadoutCache[1] = arr; sLoadoutCacheVersion = sVersion;
				return arr;
			}
		}

		private static void GrantProduct(string spellId)
		{
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def != null) MagicProfileStore.GrantUnlock(def);
		}

		// ================= 方式一：同一世界对象绑定多个法术触发合成 =================
		private static void OnBindingAdded(object board, SpellTarget target, SpellDefinition spell)
		{
			if (board == null || !target.IsValid) return;
			if (target.Kind != SpellEntityKind.Plant && target.Kind != SpellEntityKind.Zombie) return;
			lock (sGate) sDirtyBoards.Add(board);
		}

		/// <summary>由 MagicGameplay.OnBoardStep 在 SpellBindings.Tick(board) 之后调用，仅处理有新增绑定的棋盘。</summary>
		public static void Tick(object board)
		{
			if (board == null) return;
			bool dirty;
			lock (sGate) dirty = sDirtyBoards.Remove(board);
			if (!dirty) return;
			try { ProcessBoardBindings(board); }
			catch (Exception ex) { SpellLogger.Warn("SpellFusion Tick exception isolated: " + ex.Message); }
		}

		/// <summary>立即检查指定棋盘上所有绑定到同一实体的法术集合，触发可满足的方式一合成（自检/调试也可直接调用）。</summary>
		public static int ProcessBoardBindings(object board)
		{
			if (board == null) return 0;
			SpellFusionRecipe[] recipes;
			lock (sGate) recipes = sRecipes.Values.Where(e => e.Recipe.EnableOnBinding && e.Recipe.Materials.Count >= 2).OrderByDescending(e => e.Recipe.Materials.Count).ThenByDescending(e => e.Sequence).Select(e => e.Recipe.Clone()).ToArray();
			if (recipes.Length == 0) return 0;

			SpellBindings.SpellBindingDetail[] all = SpellBindings.GetBindingDetails(board);
			Dictionary<object, List<SpellBindings.SpellBindingDetail>> groups = new Dictionary<object, List<SpellBindings.SpellBindingDetail>>(ReferenceComparer.Instance);
			foreach (SpellBindings.SpellBindingDetail d in all)
			{
				if (d == null || d.RawTarget == null || d.Spell == null) continue;
				if (d.Target.Kind != SpellEntityKind.Plant && d.Target.Kind != SpellEntityKind.Zombie) continue;
				List<SpellBindings.SpellBindingDetail> list;
				if (!groups.TryGetValue(d.RawTarget, out list)) { list = new List<SpellBindings.SpellBindingDetail>(); groups[d.RawTarget] = list; }
				list.Add(d);
			}

			int fusedTotal = 0;
			foreach (List<SpellBindings.SpellBindingDetail> group in groups.Values)
			{
				if (!group[0].Target.IsValid) continue;
				int localFusions = 0;
				bool changed = true;
				while (changed && localFusions < MaxBindingFusionsPerTargetPerTick && group[0].Target.IsValid)
				{
					changed = false;
					foreach (SpellFusionRecipe recipe in recipes)
					{
						List<int> picked = PickMaterialSubset(group, recipe.Materials);
						if (picked == null) continue;
						SpellDefinition resultDef = MagicSpellCatalog.Get(recipe.ResultSpellId);
						if (resultDef == null || !resultDef.IsActive) continue;

						SpellBindingOptions opt = SpellBindings.CloneOptions(group[picked[0]].Options);
						// 合成产物使用自己的恢复键，默认由快照重建，不调用原料专用的持久化工厂。
						if (opt.PersistAcrossSave && !string.IsNullOrEmpty(opt.PersistId))
							opt.PersistId = "magic_edition:fusion:" + recipe.Id;
						SpellTarget target = group[picked[0]].Target;

						SpellBindingHandle handle = null;
						if (resultDef.EffectiveActivation == SpellActivationMode.Active)
							handle = SpellBindings.BindActive(board, target, resultDef, opt);
						else
						{
							// 被动产物合并所有参与合成材料绑定的触发器：例如 尸界唤生(Death) + 小鬼闹市(Interval 600t) -> 僵尸闹市(Death | Interval 600t)。
							bool hasInterval = (opt.Triggers & SpellBindingTriggers.Interval) != 0 && opt.IntervalTicks > 0;
							for (int pi = 1; pi < picked.Count; pi++)
							{
								SpellBindingOptions otherOpt = group[picked[pi]].Options;
								if (otherOpt == null) continue;
								if (!hasInterval && (otherOpt.Triggers & SpellBindingTriggers.Interval) != 0 && otherOpt.IntervalTicks > 0)
								{
									opt.IntervalTicks = otherOpt.IntervalTicks;
									hasInterval = true;
								}
								opt.Triggers |= otherOpt.Triggers;
							}
							// 纯被动但原绑定没有任何触发器时，给一个默认 Interval 保证产物能被触发。
							if (opt.Triggers == SpellBindingTriggers.None)
							{
								opt.Triggers = SpellBindingTriggers.Interval; opt.IntervalTicks = 120;
							}
							if (recipe.ProductBindingTweaks != null)
							{
								try { recipe.ProductBindingTweaks(opt); }
								catch (Exception tweakEx) { SpellLogger.Warn("SpellFusion product binding tweaks isolated (" + recipe.Id + "): " + tweakEx.Message); }
							}
							handle = SpellBindings.Bind(board, target, resultDef, opt);
						}
						if (handle == null) continue;
						HashSet<long> removedIds = new HashSet<long>();
						foreach (int idx in picked) { SpellBindings.Remove(board, group[idx].Id); removedIds.Add(group[idx].Id); }
						GrantProduct(resultDef.Id);
						fusedTotal++; localFusions++;
						// 把新绑定也加入当前组快照，支持链式继续合成（受 localFusions 上限保护）。
						SpellBindings.SpellBindingDetail[] after = SpellBindings.GetBindingDetails(board);
						SpellBindings.SpellBindingDetail addedDetail = after.FirstOrDefault(x => x != null && x.Id == handle.BindingId);
						group.RemoveAll(d => removedIds.Contains(d.Id));
						if (addedDetail != null) group.Add(addedDetail);
						changed = true;
						break;
					}
				}
			}
			return fusedTotal;
		}

		private static List<int> PickMaterialSubset(List<SpellBindings.SpellBindingDetail> group, List<string> materials)
		{
			bool[] used = new bool[group.Count];
			List<int> result = new List<int>();
			foreach (string mat in materials)
			{
				int found = -1;
				for (int i = 0; i < group.Count; i++)
				{
					if (used[i] || group[i].Spell == null) continue;
					if (string.Equals(group[i].Spell.Id, mat, StringComparison.OrdinalIgnoreCase)) { found = i; break; }
				}
				if (found < 0) return null;
				used[found] = true;
				result.Add(found);
			}
			return result;
		}
	}
}
