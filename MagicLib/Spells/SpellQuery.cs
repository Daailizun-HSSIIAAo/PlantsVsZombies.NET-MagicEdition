using System;
using System.Collections.Generic;
using System.Linq;
using Lawn.Modding;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Spells
{
	/// <summary>可组合、可 JSON 无损往返的目标查询语言。Resolve 返回稳定顺序快照。</summary>
	public abstract class SpellQuery
	{
		public abstract IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast);
		public abstract JObject ToJson();
		public string ToJsonString(Formatting formatting = Formatting.None) { return this.ToJson().ToString(formatting); }
		public static SpellQuery Parse(string json) { if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Query JSON is empty."); return FromJson(JToken.Parse(json)); }
		public static SpellQuery FromJson(JToken token) { return ParseNode(token); }
		public SpellTargetSelector AsSelector() { return new QuerySelector(this); }
		internal static SpellQuery ParseNode(JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return null;
			JObject o = token as JObject;
			if (o == null) throw new FormatException("Query must be a JSON object.");
			string type = (string)o["type"] ?? (string)o["kind"] ?? (string)o["op"] ?? "entity";
			type = type.Trim().ToLowerInvariant();
			switch (type)
			{
				case "and":
				case "or":
				{
					List<SpellQuery> parts = new List<SpellQuery>();
					JToken arrTok = o["queries"] ?? o["children"] ?? o["of"];
					JArray arr = arrTok as JArray;
					if (arrTok != null && arr == null) throw new FormatException("Composite query '" + type + "' expects a JSON array.");
					if (arr != null) foreach (JToken t in arr) { SpellQuery q = ParseNode(t); if (q != null) parts.Add(q); }
					return type == "and" ? (SpellQuery)new AndQuery(parts.ToArray()) : new OrQuery(parts.ToArray());
				}
				case "not": return new NotQuery(ParseNode(o["query"] ?? o["of"] ?? o["child"]));
				case "all": return new AllQuery();
				case "self": return new SelfQuery();
				case "aim": return new AimQuery();
				case "spatial":
				case "area":
				case "circle":
				case "row":
				case "column":
				case "rect":
				case "rectangle":
				{
					SpatialQuery sq = SpatialQuery.FromObject(o, type == "spatial" || type == "area" ? (string)o["shape"] : type);
					JToken ofTok = o["of"] ?? o["query"] ?? o["source"];
					if (ofTok != null) sq.Of = ParseNode(ofTok);
					return sq;
				}
				case "nearest":
				case "nearestn":
				{
					NearestQuery nq = new NearestQuery((int?)o["count"] ?? 1);
					nq.Of = ParseNode(o["of"] ?? o["query"] ?? o["source"]);
					nq.Ref = (string)o["ref"] ?? "aim";
					nq.MaxDistance = (float?)o["maxDistance"] ?? 0f;
					return nq;
				}
				case "random":
				case "randomn":
				{
					RandomQuery rq = new RandomQuery((int?)o["count"] ?? 1);
					rq.Of = ParseNode(o["of"] ?? o["query"] ?? o["source"]);
					return rq;
				}
				default:
				{
					EntityQuery eq = EntityQuery.FromObject(o);
					// 文档 6.4 紧凑示例：{ "type":"zombie", "withinRadiusOf": { "ref":"aim", "r":80 } }
					JObject within = o["withinRadiusOf"] as JObject;
					if (within != null)
					{
						SpatialQuery sq = SpatialQuery.FromObject(within, "circle");
						sq.Of = eq;
						return sq;
					}
					JToken inRow = o["inRow"];
					if (inRow != null)
					{
						SpatialQuery sq = new SpatialQuery { Shape = SpellAreaShape.Row, Of = eq, Row = (int)inRow };
						if (inRow.Type == JTokenType.String && ((string)inRow).Equals("aim", StringComparison.OrdinalIgnoreCase)) sq.Ref = "aim";
						return sq;
					}
					return eq;
				}
			}
		}
		internal static SpellEntityKind? ParseKind(JToken t)
		{
			if (t == null || t.Type == JTokenType.Null) return null;
			string s = ((string)t ?? string.Empty).Trim().ToLowerInvariant();
			switch (s)
			{
				case "plant": return SpellEntityKind.Plant;
				case "zombie": return SpellEntityKind.Zombie;
				case "projectile": case "bullet": return SpellEntityKind.Projectile;
				case "coin": return SpellEntityKind.Coin;
				case "griditem": case "grid_item": case "obstacle": return SpellEntityKind.GridItem;
				case "lawnmower": case "lawn_mower": case "mower": return SpellEntityKind.LawnMower;
				default: return null;
			}
		}
		internal static string KindName(SpellEntityKind k)
		{
			switch (k)
			{
				case SpellEntityKind.Plant: return "plant";
				case SpellEntityKind.Zombie: return "zombie";
				case SpellEntityKind.Projectile: return "projectile";
				case SpellEntityKind.Coin: return "coin";
				case SpellEntityKind.GridItem: return "gridItem";
				default: return "lawnMower";
			}
		}
	}

	public sealed class QuerySelector : SpellTargetSelector
	{
		public readonly SpellQuery Query;
		public QuerySelector(SpellQuery theQuery) { this.Query = theQuery; }
		public override List<SpellTarget> Resolve(object theBoard, SpellCast theCast)
		{
			SpellBoard b = theBoard as SpellBoard ?? new SpellBoard(theBoard);
			return this.Query != null ? this.Query.Resolve(b, theCast).ToList() : new List<SpellTarget>();
		}
	}

	public sealed class AndQuery : SpellQuery
	{
		public readonly SpellQuery[] Queries;
		public AndQuery(params SpellQuery[] theQueries) { this.Queries = theQueries ?? new SpellQuery[0]; }
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			SpellQuery[] active = this.Queries.Where(q => q != null).ToArray();
			if (active.Length == 0) return new SpellTarget[0];
			HashSet<string> current = new HashSet<string>(active[0].Resolve(board, cast).Select(Targets.Key), StringComparer.Ordinal);
			List<SpellTarget> keep = new List<SpellTarget>();
			for (int i = 1; i < active.Length; i++)
			{
				HashSet<string> next = new HashSet<string>(active[i].Resolve(board, cast).Select(Targets.Key), StringComparer.Ordinal);
				current.IntersectWith(next);
			}
			if (current.Count == 0) return new SpellTarget[0];
			foreach (SpellTarget t in active[0].Resolve(board, cast)) if (current.Contains(Targets.Key(t)) && t.IsValid) keep.Add(t);
			return keep;
		}
		public override JObject ToJson() { JArray a = new JArray(); foreach (SpellQuery q in this.Queries) if (q != null) a.Add(q.ToJson()); return new JObject { ["type"] = "and", ["queries"] = a }; }
	}

	public sealed class OrQuery : SpellQuery
	{
		public readonly SpellQuery[] Queries;
		public OrQuery(params SpellQuery[] theQueries) { this.Queries = theQueries ?? new SpellQuery[0]; }
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			List<SpellTarget> list = new List<SpellTarget>(); HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (SpellQuery q in this.Queries)
			{
				if (q == null) continue;
				foreach (SpellTarget t in q.Resolve(board, cast)) if (t.IsValid && seen.Add(Targets.Key(t))) list.Add(t);
			}
			return list;
		}
		public override JObject ToJson() { JArray a = new JArray(); foreach (SpellQuery q in this.Queries) if (q != null) a.Add(q.ToJson()); return new JObject { ["type"] = "or", ["queries"] = a }; }
	}

	public sealed class NotQuery : SpellQuery
	{
		public readonly SpellQuery Inner;
		public NotQuery(SpellQuery theInner) { this.Inner = theInner; }
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			HashSet<string> exclude = new HashSet<string>((this.Inner != null ? this.Inner.Resolve(board, cast) : Enumerable.Empty<SpellTarget>()).Select(Targets.Key), StringComparer.Ordinal);
			return board.GetAllTargets().Where(t => t.IsValid && !exclude.Contains(Targets.Key(t))).ToArray();
		}
		public override JObject ToJson() { return new JObject { ["type"] = "not", ["query"] = this.Inner != null ? this.Inner.ToJson() : JValue.CreateNull() }; }
	}

	public sealed class AllQuery : SpellQuery
	{
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast) { return board.GetAllTargets(); }
		public override JObject ToJson() { return new JObject { ["type"] = "all" }; }
	}

	public sealed class SelfQuery : SpellQuery
	{
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			List<SpellTarget> list = new List<SpellTarget>();
			if (cast == null) return list;
			foreach (SpellCaster c in cast.Casters) if (c != null) foreach (SpellTarget t in c.Entities) if (t.IsValid) list.Add(t);
			return list;
		}
		public override JObject ToJson() { return new JObject { ["type"] = "self" }; }
	}

	/// <summary>瞄点标记查询：不产出实体目标（用于公式/图/视觉定位），Resolve 返回空。</summary>
	public sealed class AimQuery : SpellQuery
	{
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast) { return new SpellTarget[0]; }
		public override JObject ToJson() { return new JObject { ["type"] = "aim" }; }
	}

	/// <summary>实体过滤查询。</summary>
	public sealed class EntityQuery : SpellQuery
	{
		public SpellEntityKind? Kind;
		public bool? Friendly;
		public SpellFaction? Faction;
		public int? ZombieType;
		public int? SeedType;
		public int? ProjectileType;
		public int? GridItemType;
		public bool? FromZombie;
		public bool? Vanilla;
		public int? MinHealth;
		public int? MaxHealth;
		public float? MinHealthPercent;
		public float? MaxHealthPercent;
		public int? MinSunValue;
		public string StatusId = string.Empty;
		public int? MinStacks;
		public string ContentId = string.Empty;
		public string DefinitionId = string.Empty;
		/// <summary>实体标签过滤（全部匹配）：kind/阵营/状态 Id/内容定义 Id 等派生标签；由 DescribeTags 统一提供。</summary>
		public List<string> Tags = new List<string>();

		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			return board.GetAllTargets().Where(t => t.IsValid && this.Matches(t)).ToArray();
		}

		public static EntityQuery OfKind(SpellEntityKind theKind) { return new EntityQuery { Kind = theKind }; }

		public bool Matches(SpellTarget t)
		{
			if (this.Kind.HasValue && t.Kind != this.Kind.Value) return false;
			if (this.Friendly.HasValue && t.IsFriendly != this.Friendly.Value) return false;
			if (this.Faction.HasValue)
			{
				SpellFaction f = t.IsFriendly ? SpellFaction.Plant : (t.IsHostile ? SpellFaction.Zombie : SpellFaction.Environmental);
				if (f != this.Faction.Value) return false;
			}
			if (this.MinHealth.HasValue || this.MaxHealth.HasValue || this.MinHealthPercent.HasValue || this.MaxHealthPercent.HasValue)
			{
				int hp = t.Health, max = t.MaxHealth;
				if (hp < 0 || max <= 0) return false;
				if (this.MinHealth.HasValue && hp < this.MinHealth.Value) return false;
				if (this.MaxHealth.HasValue && hp > this.MaxHealth.Value) return false;
				float pct = (float)hp / max;
				if (this.MinHealthPercent.HasValue && pct < this.MinHealthPercent.Value) return false;
				if (this.MaxHealthPercent.HasValue && pct > this.MaxHealthPercent.Value) return false;
			}
			if (!string.IsNullOrEmpty(this.StatusId))
			{
				if (!t.IsValid || !t.HasStatus(this.StatusId)) return false;
				if (this.MinStacks.HasValue && t.GetStatusStacks(this.StatusId) < this.MinStacks.Value) return false;
			}
			if (this.Tags != null && this.Tags.Count > 0)
			{
				HashSet<string> have = new HashSet<string>(Targets.DescribeTags(t), StringComparer.OrdinalIgnoreCase);
				for (int i = 0; i < this.Tags.Count; i++) if (!string.IsNullOrWhiteSpace(this.Tags[i]) && !have.Contains(this.Tags[i].Trim())) return false;
			}
			switch (t.Kind)
			{
				case SpellEntityKind.Plant:
					if (this.SeedType.HasValue && t.Plant.SeedType != this.SeedType.Value) return false;
					if (!string.IsNullOrEmpty(this.ContentId) && !string.Equals(t.Plant.ContentId, this.ContentId, StringComparison.OrdinalIgnoreCase)) return false;
					break;
				case SpellEntityKind.Zombie:
					if (this.ZombieType.HasValue && t.Zombie.ZombieType != this.ZombieType.Value) return false;
					if (!string.IsNullOrEmpty(this.ContentId) && !string.Equals(t.Zombie.ArchetypeContentId, this.ContentId, StringComparison.OrdinalIgnoreCase)) return false;
					break;
				case SpellEntityKind.Projectile:
					if (this.ProjectileType.HasValue && t.Projectile.Type != this.ProjectileType.Value) return false;
					if (this.FromZombie.HasValue && t.Projectile.IsFromZombie != this.FromZombie.Value) return false;
					break;
				case SpellEntityKind.GridItem:
					if (this.Vanilla.HasValue && (t.GridItem == null) != this.Vanilla.Value) return false;
					if (this.GridItemType.HasValue)
					{
						int itemType = t.GridItem != null ? t.GridItem.DefinitionNumericId : (t.VanillaItem is ModNativeGridItemHandle ? ((ModNativeGridItemHandle)t.VanillaItem).ItemType : -1);
						if (itemType != this.GridItemType.Value) return false;
					}
					if (!string.IsNullOrEmpty(this.DefinitionId))
					{
						string id = t.GridItem != null ? t.GridItem.DefinitionId : string.Empty;
						if (!string.Equals(id, this.DefinitionId, StringComparison.OrdinalIgnoreCase)) return false;
					}
					break;
				case SpellEntityKind.Coin:
					if (this.Vanilla.HasValue && (t.Coin == null) != this.Vanilla.Value) return false;
					if (this.MinSunValue.HasValue && (t.Coin == null || t.Coin.SunValue < this.MinSunValue.Value)) return false;
					if (!string.IsNullOrEmpty(this.DefinitionId) && (t.Coin == null || !string.Equals(t.Coin.DefinitionId, this.DefinitionId, StringComparison.OrdinalIgnoreCase))) return false;
					break;
			}
			return true;
		}

		public static EntityQuery FromObject(JObject o)
		{
			EntityQuery q = new EntityQuery();
			q.Kind = SpellQuery.ParseKind(o["type"] ?? o["kind"]);
			if (q.Kind == null && o["type"] != null) q.Kind = SpellQuery.ParseKind(o["type"]);
			if (o["friendly"] != null) q.Friendly = (bool)o["friendly"];
			string friendly = (string)(o["faction"] ?? o["team"]);
			if (!string.IsNullOrEmpty(friendly))
			{
				switch (friendly.ToLowerInvariant()) { case "plant": case "plants": case "friendly": q.Friendly = true; break; case "zombie": case "zombies": case "hostile": q.Friendly = false; break; case "environmental": q.Faction = SpellFaction.Environmental; break; }
			}
			if (o["isZombie"] != null) q.Friendly = !(bool)o["isZombie"];
			if (o["minHealth"] != null) q.MinHealth = (int)o["minHealth"];
			if (o["maxHealth"] != null) q.MaxHealth = (int)o["maxHealth"];
			if (o["minHealthPercent"] != null) q.MinHealthPercent = (float)o["minHealthPercent"];
			if (o["maxHealthPercent"] != null) q.MaxHealthPercent = (float)o["maxHealthPercent"];
			if (o["minHpPct"] != null) q.MinHealthPercent = (float)o["minHpPct"];
			if (o["maxHpPct"] != null) q.MaxHealthPercent = (float)o["maxHpPct"];
			if (o["minSunValue"] != null) q.MinSunValue = (int)o["minSunValue"];
			if (o["zombieType"] != null) q.ZombieType = (int)o["zombieType"];
			if (o["seedType"] != null) q.SeedType = (int)o["seedType"];
			if (o["projectileType"] != null) q.ProjectileType = (int)o["projectileType"];
			if (o["gridItemType"] != null) q.GridItemType = (int)o["gridItemType"];
			if (o["fromZombie"] != null) q.FromZombie = (bool)o["fromZombie"];
			if (o["vanilla"] != null) q.Vanilla = (bool)o["vanilla"];
			if (o["statusId"] != null) q.StatusId = (string)o["statusId"];
			if (o["minStacks"] != null) q.MinStacks = (int)o["minStacks"];
			if (o["contentId"] != null) q.ContentId = (string)o["contentId"];
			if (o["definitionId"] != null) q.DefinitionId = (string)o["definitionId"];
			if (o["tags"] != null)
			{
				JArray ta = o["tags"] as JArray;
				if (ta != null) foreach (JToken tt in ta) { if (tt != null) { string tag = tt.ToString().Trim(); if (tag.Length > 0) q.Tags.Add(tag); } }
				else { string tag = o["tags"].ToString().Trim(); if (tag.Length > 0) q.Tags.Add(tag); }
			}
			return q;
		}

		public override JObject ToJson()
		{
			JObject o = new JObject();
			o["type"] = this.Kind.HasValue ? SpellQuery.KindName(this.Kind.Value) : "entity";
			if (this.Friendly.HasValue) o["friendly"] = this.Friendly.Value;
			if (this.Faction.HasValue) o["faction"] = this.Faction.Value.ToString().ToLowerInvariant();
			if (this.ZombieType.HasValue) o["zombieType"] = this.ZombieType.Value;
			if (this.SeedType.HasValue) o["seedType"] = this.SeedType.Value;
			if (this.ProjectileType.HasValue) o["projectileType"] = this.ProjectileType.Value;
			if (this.GridItemType.HasValue) o["gridItemType"] = this.GridItemType.Value;
			if (this.FromZombie.HasValue) o["fromZombie"] = this.FromZombie.Value;
			if (this.Vanilla.HasValue) o["vanilla"] = this.Vanilla.Value;
			if (this.MinHealth.HasValue) o["minHealth"] = this.MinHealth.Value;
			if (this.MaxHealth.HasValue) o["maxHealth"] = this.MaxHealth.Value;
			if (this.MinHealthPercent.HasValue) o["minHealthPercent"] = this.MinHealthPercent.Value;
			if (this.MaxHealthPercent.HasValue) o["maxHealthPercent"] = this.MaxHealthPercent.Value;
			if (this.MinSunValue.HasValue) o["minSunValue"] = this.MinSunValue.Value;
			if (!string.IsNullOrEmpty(this.StatusId)) o["statusId"] = this.StatusId;
			if (this.MinStacks.HasValue) o["minStacks"] = this.MinStacks.Value;
			if (!string.IsNullOrEmpty(this.ContentId)) o["contentId"] = this.ContentId;
			if (!string.IsNullOrEmpty(this.DefinitionId)) o["definitionId"] = this.DefinitionId;
			if (this.Tags != null && this.Tags.Count > 0) o["tags"] = new JArray(this.Tags.ToArray());
			return o;
		}
	}

	public sealed class SpatialQuery : SpellQuery
	{
		public SpellAreaShape Shape = SpellAreaShape.Circle;
		public float Radius;
		public float X, Y;
		public string Ref = "aim";
		public int Row = -1, Col = -1;
		public int MinRow = -1, MinCol = -1, MaxRow = -1, MaxCol = -1;
		public SpellQuery Of;

		public static SpatialQuery FromObject(JObject o, string shape)
		{
			SpatialQuery q = new SpatialQuery();
			string s = string.IsNullOrEmpty(shape) ? ((string)o["shape"] ?? "circle") : shape;
			switch (s.Trim().ToLowerInvariant())
			{
				case "row": q.Shape = SpellAreaShape.Row; break;
				case "column": case "col": q.Shape = SpellAreaShape.Column; break;
				case "rect": case "rectangle": q.Shape = SpellAreaShape.Rectangle; break;
				default: q.Shape = SpellAreaShape.Circle; break;
			}
			q.Radius = (float?)o["r"] ?? (float?)o["radius"] ?? (float?)o["value"] ?? 80f;
			q.Ref = (string)o["ref"] ?? "aim";
			q.X = (float?)o["x"] ?? 0f; q.Y = (float?)o["y"] ?? 0f;
			if (o["row"] != null) q.Row = (int)o["row"];
			if (o["col"] != null) q.Col = (int)o["col"];
			if (o["column"] != null) q.Col = (int)o["column"];
			if (o["minRow"] != null) q.MinRow = (int)o["minRow"];
			if (o["minCol"] != null) q.MinCol = (int)o["minCol"];
			if (o["maxRow"] != null) q.MaxRow = (int)o["maxRow"];
			if (o["maxCol"] != null) q.MaxCol = (int)o["maxCol"];
			JToken ofTok = o["of"] ?? o["query"] ?? o["source"];
			if (ofTok != null) q.Of = SpellQuery.ParseNode(ofTok);
			return q;
		}

		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			List<SpellTarget> candidates = this.Of != null ? this.Of.Resolve(board, cast).Where(t => t.IsValid).ToList() : board.GetAllTargets().Where(t => t.IsValid).ToList();
			float cx = 0f, cy = 0f; int centerRow = -1, centerCol = -1; bool validCenter = true;
			string r = (this.Ref ?? "aim").Trim().ToLowerInvariant();
			if (r == "self")
			{
				SpellTarget self = default(SpellTarget);
				if (cast != null) foreach (SpellCaster c in cast.Casters) { if (c == null) continue; foreach (SpellTarget t in c.Entities) if (t.IsValid) { self = t; break; } if (self.IsValid) break; }
				if (!self.IsValid) return new SpellTarget[0];
				cx = self.VisualCenterX; cy = self.VisualCenterY; centerRow = self.Row; centerCol = self.Col;
			}
			else if (r == "fixed" || r == "point")
			{
				// 数据配置坐标为设计像素；实体/瞄准坐标为逻辑虚拟屏坐标。
				cx = ModNativeWorldApi.DesignToScreenX(board.BoardObject, this.X);
				cy = ModNativeWorldApi.DesignToScreenY(board.BoardObject, this.Y);
				centerRow = this.Row; centerCol = this.Col;
			}
			else
			{
				SpellAimPoint aim = board.NormalizeAim(cast != null ? cast.Aim : default(SpellAimPoint));
				if (this.Shape == SpellAreaShape.Circle && !aim.Valid) validCenter = false;
				cx = aim.X; cy = aim.Y; centerRow = aim.Row; centerCol = aim.Col;
				if (this.Shape == SpellAreaShape.Row && this.Row < 0) centerRow = aim.Row;
				if (this.Shape == SpellAreaShape.Column && this.Col < 0) centerCol = aim.Col;
			}
			if (!validCenter) return new SpellTarget[0];
			List<SpellTarget> result = new List<SpellTarget>();
			float radiusScreen = ModNativeWorldApi.DesignToScreenLength(board.BoardObject, this.Radius);
			for (int i = 0; i < candidates.Count; i++)
			{
				SpellTarget t = candidates[i];
				if (!t.IsValid) continue;
				bool hit;
				switch (this.Shape)
				{
					// 圆形范围施加：以实际图像/原版碰撞箱（视觉包围盒）与范围圆相交判定，不再用锚点 X/Y。
					case SpellAreaShape.Circle: hit = t.IntersectsCircle(cx, cy, radiusScreen); break;
					case SpellAreaShape.Row: { int row = this.Row >= 0 ? this.Row : centerRow; hit = row >= 0 && t.Row == row; break; }
					case SpellAreaShape.Column: { int col = this.Col >= 0 ? this.Col : centerCol; hit = col >= 0 && t.Col == col; break; }
					default:
						hit = t.Row >= Math.Min(this.MinRow, this.MaxRow) && t.Row <= Math.Max(this.MinRow, this.MaxRow) && t.Col >= Math.Min(this.MinCol, this.MaxCol) && t.Col <= Math.Max(this.MinCol, this.MaxCol);
						break;
				}
				if (hit) result.Add(t);
			}
			return result;
		}
		public override JObject ToJson()
		{
			JObject o = new JObject();
			o["type"] = "spatial";
			o["shape"] = this.Shape.ToString().ToLowerInvariant();
			if (this.Shape == SpellAreaShape.Circle) o["r"] = this.Radius;
			o["ref"] = this.Ref ?? "aim";
			if (string.Equals((this.Ref ?? string.Empty).Trim(), "fixed", StringComparison.OrdinalIgnoreCase) || string.Equals((this.Ref ?? string.Empty).Trim(), "point", StringComparison.OrdinalIgnoreCase)) { o["x"] = this.X; o["y"] = this.Y; }
			if (this.Row >= 0) o["row"] = this.Row;
			if (this.Col >= 0) o["col"] = this.Col;
			if (this.MinRow >= 0) o["minRow"] = this.MinRow;
			if (this.MinCol >= 0) o["minCol"] = this.MinCol;
			if (this.MaxRow >= 0) o["maxRow"] = this.MaxRow;
			if (this.MaxCol >= 0) o["maxCol"] = this.MaxCol;
			if (this.Of != null) o["of"] = this.Of.ToJson();
			return o;
		}
	}

	public sealed class NearestQuery : SpellQuery
	{
		public int Count;
		public SpellQuery Of;
		public string Ref = "aim";
		public float MaxDistance;
		public NearestQuery(int theCount) { this.Count = Math.Max(0, theCount); }
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			if (this.Count == 0) return new SpellTarget[0];
			List<SpellTarget> pool = (this.Of != null ? this.Of.Resolve(board, cast) : board.GetAllTargets()).Where(t => t.IsValid).ToList();
			float cx, cy; bool usePixels = false; int rr = -1, cc = -1;
			SpellTarget self = default(SpellTarget);
			if (cast != null) foreach (SpellCaster c in cast.Casters) { if (c == null) continue; foreach (SpellTarget t in c.Entities) if (t.IsValid) { self = t; break; } if (self.IsValid) break; }
			if (string.Equals(this.Ref, "self", StringComparison.OrdinalIgnoreCase) && self.IsValid) { cx = self.VisualCenterX; cy = self.VisualCenterY; rr = self.Row; cc = self.Col; usePixels = true; }
			else { SpellAimPoint aim = board.NormalizeAim(cast != null ? cast.Aim : default(SpellAimPoint)); cx = aim.X; cy = aim.Y; rr = aim.Row; cc = aim.Col; usePixels = aim.Valid && (aim.X != 0f || aim.Y != 0f); }
			List<KeyValuePair<SpellTarget,float>> scored = new List<KeyValuePair<SpellTarget,float>>();
			float maxDistance = this.MaxDistance > 0f ? (usePixels ? ModNativeWorldApi.DesignToScreenLength(board.BoardObject, this.MaxDistance) : this.MaxDistance) : 0f;
			for (int i = 0; i < pool.Count; i++)
			{
				SpellTarget t = pool[i]; float d;
				if (usePixels) d = t.DistanceToPoint(cx, cy);
				else if (rr >= 0) d = Math.Abs(t.Row - rr) * 100f + Math.Abs(t.Col - cc) * 80f;
				else d = t.X;
				if (maxDistance > 0f && d > maxDistance) continue;
				scored.Add(new KeyValuePair<SpellTarget,float>(t, d));
			}
			scored.Sort(delegate(KeyValuePair<SpellTarget,float> a, KeyValuePair<SpellTarget,float> b) { int c = a.Value.CompareTo(b.Value); if (c != 0) return c; return Targets.Key(a.Key).CompareTo(Targets.Key(b.Key)); });
			return scored.Take(this.Count).Select(kv => kv.Key).ToArray();
		}
		public override JObject ToJson()
		{
			JObject o = new JObject { ["type"] = "nearest", ["count"] = this.Count, ["ref"] = this.Ref ?? "aim" };
			if (this.MaxDistance > 0f) o["maxDistance"] = this.MaxDistance;
			if (this.Of != null) o["of"] = this.Of.ToJson();
			return o;
		}
	}

	public sealed class RandomQuery : SpellQuery
	{
		public int Count;
		public SpellQuery Of;
		public RandomQuery(int theCount) { this.Count = Math.Max(0, theCount); }
		public override IEnumerable<SpellTarget> Resolve(SpellBoard board, SpellCast cast)
		{
			if (this.Count == 0) return new SpellTarget[0];
			List<SpellTarget> pool = (this.Of != null ? this.Of.Resolve(board, cast) : board.GetAllTargets()).Where(t => t.IsValid).ToList();
			Random rng = cast != null ? cast.Rng : new Random();
			for (int i = pool.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); SpellTarget tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp; }
			if (pool.Count > this.Count) pool.RemoveRange(this.Count, pool.Count - this.Count);
			return pool;
		}
		public override JObject ToJson()
		{
			JObject o = new JObject { ["type"] = "random", ["count"] = this.Count };
			if (this.Of != null) o["of"] = this.Of.ToJson();
			return o;
		}
	}

	internal static class Targets
	{
		/// <summary>实体可查询标签：实体种类、阵营、来源、当前状态 Id、内容/定义 Id（完整与短 Id）。</summary>
		public static List<string> DescribeTags(SpellTarget t)
		{
			List<string> tags = new List<string>();
			if (!t.IsValid) return tags;
			Action<string> add = delegate(string s) { if (!string.IsNullOrWhiteSpace(s) && !tags.Contains(s.Trim(), StringComparer.OrdinalIgnoreCase)) tags.Add(s.Trim()); };
			switch (t.Kind)
			{
				case SpellEntityKind.Plant:
					add("plant"); add("friendly"); add("faction:plant"); add(t.Plant.ContentId);
					try { foreach (string st in t.Plant.GetActiveStatusIds()) add(st); } catch { }
					break;
				case SpellEntityKind.Zombie:
					add("zombie"); add("hostile"); add("faction:zombie"); add(t.Zombie.ArchetypeContentId);
					try { foreach (string st in t.Zombie.GetActiveStatusIds()) add(st); } catch { }
					break;
				case SpellEntityKind.Projectile:
					add("projectile"); add("bullet"); add(t.Projectile.IsFromZombie ? "zombie_projectile" : "plant_projectile"); add(t.Projectile.IsFromZombie ? "hostile" : "friendly");
					break;
				case SpellEntityKind.Coin:
					add("coin"); add("environmental");
					if (t.Coin != null) { add(t.Coin.DefinitionId); add(t.Coin.DefinitionId != null && t.Coin.DefinitionId.Contains(":") ? t.Coin.DefinitionId.Substring(t.Coin.DefinitionId.LastIndexOf(':') + 1) : null); }
					break;
				case SpellEntityKind.GridItem:
					add("gridItem"); add("grid_item"); add("obstacle");
					if (t.GridItem != null) { add(t.GridItem.DefinitionId); add(t.GridItem.DefinitionId != null && t.GridItem.DefinitionId.Contains(":") ? t.GridItem.DefinitionId.Substring(t.GridItem.DefinitionId.LastIndexOf(':') + 1) : null); }
					break;
				case SpellEntityKind.LawnMower:
					add("lawnMower"); add("mower"); add("friendly");
					break;
			}
			return tags;
		}
		public static string Key(SpellTarget t)
		{
			switch (t.Kind)
			{
				case SpellEntityKind.Plant: return "P:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Plant.Plant);
				case SpellEntityKind.Zombie: return "Z:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Zombie.Zombie);
				case SpellEntityKind.Projectile: return "J:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Projectile.Projectile);
				case SpellEntityKind.Coin: return "C:" + (t.Coin != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.Coin) : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.VanillaItem));
				case SpellEntityKind.GridItem: return "G:" + (t.GridItem != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.GridItem) : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.VanillaItem));
				case SpellEntityKind.LawnMower: return "M:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t.VanillaItem);
				default: return "?";
			}
		}
	}
}
