using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Lawn.Modding;
using Newtonsoft.Json.Linq;
using MagicEdition.Gameplay;

namespace MagicEdition.Spells
{
	public sealed class MagicLoadReport
	{
		public int SchemaVersion;
		public int Resources;
		public int Coins, GridItems, ZombieArchetypes;
		public int VfxStyles;
		public int Plants, Projectiles;
		public int Statuses;
		public int Reactions;
		public int Spells;
		public readonly List<string> Errors = new List<string>();
		public readonly List<string> Warnings = new List<string>();
		public string Source = string.Empty;
		public bool Success { get { return this.Errors.Count == 0; } }
		/// <summary>统一加载诊断面板文本：错误（未知 op/未知目标/非法定义）与警告（未知字段等）全部列出。</summary>
		public string ToDisplayText()
		{
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.AppendLine("Magic content load report (" + (string.IsNullOrEmpty(this.Source) ? "inline" : this.Source) + "): " + (this.Success ? "OK" : "FAILED"));
			sb.AppendLine("resources=" + this.Resources + " statuses=" + this.Statuses + " reactions=" + this.Reactions + " spells=" + this.Spells + " coins=" + this.Coins + " gridItems=" + this.GridItems + " zombieArchetypes=" + this.ZombieArchetypes + " plants=" + this.Plants + " projectiles=" + this.Projectiles + " vfx=" + this.VfxStyles);
			foreach (string e in this.Errors) sb.AppendLine("ERROR: " + e);
			foreach (string w in this.Warnings) sb.AppendLine("WARN: " + w);
			return sb.ToString();
		}
	}
	/// <summary>声明式内容严格字段校验：已知字段集之外的键写入警告报告（未知 effect op/目标写入错误）。</summary>
	internal static class MagicSchemaAudit
	{
		internal static readonly HashSet<string> RootFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "schemaVersion", "owner", "contentOwner", "locale", "resources", "statuses", "reactions", "spells", "coins", "gridItems", "zombieArchetypes", "vfx", "reactionSettings", "plants", "projectiles", "attachments", "meta", "version" };
		internal static readonly HashSet<string> SpellFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "id", "name", "description", "glyph", "school", "schoolId", "targeting", "activation", "lifecycle", "cost", "unlock", "startsUnlocked", "unlockHint", "hidden", "hiddenFromBook", "exclusivity", "usableBy", "tags", "query", "effectGraph", "effects", "autocast", "autoCast", "release", "preview", "binding", "castTimeTicks", "chargesMax", "chargesInitial", "chargeBankMax", "initialCharges", "cooldownTicks", "castRangeTiles", "cooldown", "castRange", "stacks", "durationTicks", "icon", "image", "schoolRank", "owner", "isDataDriven", "passive", "trigger", "triggerWhen", "condition", "target", "value", "radius", "damage", "heal", "tickIntervalTicks", "power", "fusionOnly", "weight" };
		internal static void AuditFields(JObject o, HashSet<string> known, string context, MagicLoadReport report)
		{
			if (o == null || report == null) return;
			foreach (JProperty p in o.Properties())
				if (!known.Contains(p.Name)) report.Warnings.Add(context + ": unknown field '" + p.Name + "'");
		}
	}

	/// <summary>数据驱动层：加载 spells.json（资源/状态/反应/法术 + 效果图），支持 schemaVersion 迁移；所有异常隔离记录，不阻塞 MOD 加载。</summary>
	public static class MagicContentLoader
	{
		public const int CurrentSchemaVersion = 1;
		[ThreadStatic] private static string sLocOwner;
		private static string Loc(JToken t, string fallback = null)
		{
			string raw = t != null && t.Type != JTokenType.Null ? t.ToString() : fallback;
			if (string.IsNullOrEmpty(raw)) return fallback ?? string.Empty;
			return MagicLoc.Get(raw, raw, sLocOwner);
		}
		private static string Str(JObject o, string key, string fallback = null)
		{
			JToken t = o[key]; return t != null && t.Type != JTokenType.Null ? t.ToString() : fallback;
		}
		private static int Int(JObject o, string key, int fallback = 0)
		{
			JToken t = o[key]; if (t == null || t.Type == JTokenType.Null) return fallback;
			try { return t.Type == JTokenType.Float ? (int)Math.Round((double)t) : int.Parse(t.ToString(), CultureInfo.InvariantCulture); } catch { return fallback; }
		}
		private static float Float(JObject o, string key, float fallback = 0f)
		{
			JToken t = o[key]; if (t == null || t.Type == JTokenType.Null) return fallback;
			try { return float.Parse(t.ToString(), CultureInfo.InvariantCulture); } catch { return fallback; }
		}
		private static bool Bool(JObject o, string key, bool fallback = false)
		{
			JToken t = o[key]; if (t == null || t.Type == JTokenType.Null) return fallback;
			try { return t.Value<bool>(); } catch { return fallback; }
		}

		/// <summary>旧 schema（v0/缺省）到 v1 的兼容迁移。</summary>
		public static JObject Migrate(JObject root, ref int schemaVersion)
		{
			if (schemaVersion <= 0)
			{
				JArray spells = root["spells"] as JArray;
				if (spells != null)
				{
					foreach (JToken st in spells)
					{
						JObject s = st as JObject; if (s == null) continue;
						if (s["effectGraph"] == null && s["effects"] != null) s["effectGraph"] = s["effects"];
						if (s["targeting"] == null && s["targetingMode"] != null) s["targeting"] = s["targetingMode"];
						if (s["castTimeTicks"] == null && s["castTime"] != null) s["castTimeTicks"] = s["castTime"];
						if (s["cooldownTicks"] != null && s["cost"] is JObject cost && cost["cooldownTicks"] == null) cost["cooldownTicks"] = s["cooldownTicks"];
					}
				}
				schemaVersion = 1; root["schemaVersion"] = 1;
			}
			return root;
		}

		public static MagicLoadReport LoadFile(string filePath, string ownerId = null)
		{
			MagicLoadReport report = new MagicLoadReport { Source = filePath };
			if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) { report.Errors.Add("spells.json not found: " + filePath); return report; }
			try { return LoadJson(File.ReadAllText(filePath), filePath, ownerId); }
			catch (Exception ex) { report.Errors.Add("spells.json parse exception: " + ex.Message); return report; }
		}

		public static MagicLoadReport LoadJson(string json, string source = "inline", string ownerId = null)
		{
			MagicLoadReport report = new MagicLoadReport { Source = source };
			string previousLocaleOwner = sLocOwner;
			try
			{
				JObject root = JObject.Parse(json);
				int version = Int(root, "schemaVersion", 0);
				if (version > CurrentSchemaVersion) { report.Errors.Add("Unsupported spells.json schemaVersion " + version + " (max " + CurrentSchemaVersion + ")"); return report; }
  Migrate(root, ref version);
  report.SchemaVersion = version;
  MagicSchemaAudit.AuditFields(root, MagicSchemaAudit.RootFields, "root", report);
				// 归属优先级：显式参数、文件声明、调用者、魔法版。所有下游注册器共享同一作用域。
				string contentOwner = !string.IsNullOrWhiteSpace(ownerId) ? ownerId.Trim() :
					((string)root["owner"] ?? (string)root["contentOwner"] ?? string.Empty).Trim();
				var caller = ModContext.ResolveOwner(System.Reflection.Assembly.GetCallingAssembly());
				if (contentOwner.Length == 0) contentOwner = caller?.Id;
				if (string.IsNullOrWhiteSpace(contentOwner) || contentOwner == "unknown") contentOwner = MagicContent.Owner;
				using var scope = ModContext.Activate(new ModOwner(contentOwner, contentOwner, caller?.Assembly));
				string locOwner = contentOwner;
				sLocOwner = locOwner;
				JObject inlineLocale = root["locale"] as JObject;
				if (inlineLocale != null) { int locAdded = MagicLoc.LoadTableForOwner(inlineLocale, locOwner); if (locAdded == 0) report.Warnings.Add("locale: empty or invalid translation table"); }
				// 1) 资源
				JArray resources = root["resources"] as JArray;
				if (resources != null)
				{
					foreach (JToken t in resources)
					{
						try
						{
							JObject o = t as JObject; if (o == null) continue;
							ModResourceDefinition def = new ModResourceDefinition
							{
								Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), Description = Loc(o["description"], string.Empty), IconGlyph = Str(o, "glyph", "◆"),
								MaxValue = Int(o, "maxValue", 100), InitialValue = Int(o, "initialValue", 100), RegenPerTick = Int(o, "regenPerTick", 0), RegenIntervalTicks = Int(o, "regenIntervalTicks", 1),
								PersistAcrossLevels = Bool(o, "persistAcrossLevels", false)
							};
							ResourceRegistry.Register(def); report.Resources++;
						}
						catch (Exception ex) { report.Errors.Add("resource: " + ex.Message); }
					}
				}
				// 1b) 纯数据内容注册：金币 / 自定义格位物品 / 僵尸原型（行为回调仍由 C# MOD 挂接）
				string regOwner = string.IsNullOrEmpty(contentOwner) ? null : contentOwner;
				JArray plantDefs = root["plants"] as JArray;
				if (plantDefs != null) foreach (JToken t in plantDefs)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						ModPlantDefinition def = new ModPlantDefinition
						{
							Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), VisualSeedType = Int(o, "visualSeedType", 0), Cost = Int(o, "cost", 100), RefreshTime = Int(o, "refreshTime", 750),
							MaxHealth = Int(o, "maxHealth", 300), ProducesSun = Bool(o, "producesSun", false), SunPerCycle = Int(o, "sunPerCycle", 50), SunInterval = Int(o, "sunInterval", 1500),
							AttackInterval = Int(o, "attackInterval", 0), ShotsPerAttack = Int(o, "shotsPerAttack", 1), ProjectileType = Int(o, "projectileType", -1), AlwaysAvailable = Bool(o, "alwaysAvailable", true)
						};
						if (string.IsNullOrWhiteSpace(def.Id)) throw new InvalidOperationException("plant id required");
						if (o["behavior"] is JObject plantBeh) { JsonBehaviourSet script = JsonBehaviourSet.Parse(plantBeh); if (script != null && script.HasAny) def.Behaviour = new JsonPlantBehaviour(script); }
						if (ModContentRegistry.RegisterPlant(def, regOwner) > 0) report.Plants++;
					}
					catch (Exception ex) { report.Errors.Add("plant: " + ex.Message); }
				}
				JArray projectileDefs = root["projectiles"] as JArray;
				if (projectileDefs != null) foreach (JToken t in projectileDefs)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						ModProjectileDefinition def = new ModProjectileDefinition
						{
							Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), VisualType = Int(o, "visualType", 0), VisualArtId = Str(o, "visualArtId", string.Empty), VisualFrameCount = Math.Max(1, Int(o, "visualFrameCount", 1)), VisualFrameTicks = Math.Max(1, Int(o, "visualFrameTicks", 1)),
							Damage = Math.Max(0, Int(o, "damage", 20)), FromZombie = Bool(o, "fromZombie", false), IgnoreZombieRow = Bool(o, "ignoreZombieRow", false), Chill = Bool(o, "chill", false),
							TintR = Int(o, "tintR", 255), TintG = Int(o, "tintG", 255), TintB = Int(o, "tintB", 255)
						};
						if (string.IsNullOrWhiteSpace(def.Id)) throw new InvalidOperationException("projectile id required");
						if (o["behavior"] is JObject projBeh) { JsonBehaviourSet script = JsonBehaviourSet.Parse(projBeh); if (script != null && script.HasAny) def.Behaviour = new JsonProjectileBehaviour(script); }
						if (ModContentRegistry.RegisterProjectile(def, regOwner) > 0) report.Projectiles++;
					}
					catch (Exception ex) { report.Errors.Add("projectile: " + ex.Message); }
				}
				JArray coins = root["coins"] as JArray;
				if (coins != null) foreach (JToken t in coins)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						ModCoinDefinition def = new ModCoinDefinition
						{
							Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), Width = Int(o, "width", 28), Height = Int(o, "height", 28),
							SunValue = Int(o, "sunValue", 0), MoneyValue = Int(o, "moneyValue", 0), LifetimeTicks = Int(o, "lifetimeTicks", 0),
							ApplyVelocity = Bool(o, "applyVelocity", true), Gravity = Float(o, "gravity", 0f), AutoAwardOnCollect = Bool(o, "autoAwardOnCollect", true), LayerOrder = Int(o, "layerOrder", 0),
							WorldZOrder = Int(o, "worldZOrder", ModWorldRenderLayer.Top)
						};
						if (string.IsNullOrWhiteSpace(def.Id)) throw new InvalidOperationException("coin id required");
						ModCoinApi.RegisterCoin(def, regOwner); report.Coins++;
					}
					catch (Exception ex) { report.Errors.Add("coin: " + ex.Message); }
				}
				JArray gridItems = root["gridItems"] as JArray;
				if (gridItems != null) foreach (JToken t in gridItems)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						ModGridItemDefinition def = new ModGridItemDefinition { Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), Width = Int(o, "width", 80), Height = Int(o, "height", 80), LayerOrder = Int(o, "layerOrder", 0), WorldZOrder = Int(o, "worldZOrder", ModWorldRenderLayer.Top) };
						if (string.IsNullOrWhiteSpace(def.Id)) throw new InvalidOperationException("gridItem id required");
						ModGridItemApi.RegisterGridItem(def, regOwner); report.GridItems++;
					}
					catch (Exception ex) { report.Errors.Add("gridItem: " + ex.Message); }
				}
				JArray archetypes = root["zombieArchetypes"] as JArray;
				if (archetypes != null) foreach (JToken t in archetypes)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						ModZombieArchetypeDefinition def = new ModZombieArchetypeDefinition
						{
							Id = Str(o, "id", string.Empty), Name = Loc(o["name"], Str(o, "id", string.Empty)), Description = Loc(o["description"], string.Empty),
							BaseZombieType = Int(o, "baseZombieType", 0), ParentArchetypeId = Str(o, "parentArchetypeId", string.Empty), ElitePoints = Int(o, "elitePoints", 1), ZombiePoints = Int(o, "zombiePoints", 1), ZombieWeight = Int(o, "zombieWeight", 1000),
							HealthScale = Float(o, "healthScale", 1f), BonusHealth = Int(o, "bonusHealth", 0), SpeedScale = Float(o, "speedScale", 1f), ProjectileType = Int(o, "projectileType", -1), ShootInterval = Int(o, "shootInterval", 300),
							TintR = Int(o, "tintR", 255), TintG = Int(o, "tintG", 255), TintB = Int(o, "tintB", 255), ShowInSeedPreview = Bool(o, "showInSeedPreview", true),
							OriginalHelmHealth = Int(o, "originalHelmHealth", 0), OriginalShieldHealth = Int(o, "originalShieldHealth", 0)
						};
						if (string.IsNullOrWhiteSpace(def.Id)) throw new InvalidOperationException("zombieArchetype id required");
						string vis = Str(o, "almanacVisibility", string.Empty); ModAlmanacVisibility av; if (!string.IsNullOrEmpty(vis) && Enum.TryParse<ModAlmanacVisibility>(vis, true, out av)) def.AlmanacVisibility = av;
						string helm = Str(o, "originalHelmType", string.Empty); Lawn.HelmType ht; if (!string.IsNullOrEmpty(helm) && Enum.TryParse<Lawn.HelmType>(helm, true, out ht)) def.OriginalHelmType = ht;
						string shield = Str(o, "originalShieldType", string.Empty); Lawn.ShieldType st; if (!string.IsNullOrEmpty(shield) && Enum.TryParse<Lawn.ShieldType>(shield, true, out st)) def.OriginalShieldType = st;
						if (o["behavior"] is JObject zombieBeh) { JsonBehaviourSet script = JsonBehaviourSet.Parse(zombieBeh); if (script != null && script.HasAny) def.Behaviour = new JsonZombieBehaviour(script); }
						if (ModContentRegistry.RegisterZombieArchetype(def, regOwner) > 0) report.ZombieArchetypes++;
					}
					catch (Exception ex) { report.Errors.Add("zombieArchetype: " + ex.Message); }
				}
				// 2) 状态定义
				JArray vfxList = root["vfx"] as JArray;
				if (vfxList != null) foreach (JToken t in vfxList)
				{
					try
					{
						JObject o = t as JObject; if (o == null) continue;
						SpellVfxStyle st = new SpellVfxStyle { Id = Str(o, "id", string.Empty), Radius = Int(o, "radius", 24), DurationTicks = Int(o, "durationTicks", 30), Shape = Str(o, "shape", "ring") };
						JArray col = o["color"] as JArray;
						if (col != null && col.Count >= 3) st.Color = new Sexy.SexyColor((int)col[0], (int)col[1], (int)col[2], col.Count > 3 ? (int)col[3] : 210);
						if (SpellVfxStyleRegistry.Register(st, regOwner) != null) report.VfxStyles++;
					}
					catch (Exception ex) { report.Errors.Add("vfx: " + ex.Message); }
				}
				JObject reactionCfg = root["reactionSettings"] as JObject;
				if (reactionCfg != null)
				{
					ReactionRegistry.TagLifetimeTicks = Math.Max(0, Int(reactionCfg, "tagLifetimeTicks", ReactionRegistry.TagLifetimeTicks));
					ReactionRegistry.MaxReactionsPerTickPerBoard = Math.Max(1, Int(reactionCfg, "maxPerTick", ReactionRegistry.MaxReactionsPerTickPerBoard));
					ReactionRegistry.MaxReactionDepth = Math.Max(0, Int(reactionCfg, "maxDepth", ReactionRegistry.MaxReactionDepth));
				}
				// 2) 状态定义
				JArray statuses = root["statuses"] as JArray;
				if (statuses != null)
				{
					foreach (JToken t in statuses)
					{
						try
						{
							JObject o = t as JObject; if (o == null) continue;
							ModStatusDefinition def = new ModStatusDefinition();
							def.Id = Str(o, "id", string.Empty); def.Name = Loc(o["name"], def.Id);
							def.DurationTicks = Int(o, "durationTicks", 100); def.MaxStacks = Int(o, "maxStacks", 1);
							string stack = Str(o, "stackMode", "Refresh"); ModStatusStackMode sm; if (Enum.TryParse<ModStatusStackMode>(stack, true, out sm)) def.StackMode = sm;
							string polarity = Str(o, "polarity", "Neutral"); ModStatusPolarity mp; if (Enum.TryParse<ModStatusPolarity>(polarity, true, out mp)) def.Polarity = mp;
							def.SpeedMultiplier = Float(o, "speedMultiplier", 1f); def.DamagePerTick = Int(o, "damagePerTick", 0); def.TickIntervalTicks = Int(o, "tickIntervalTicks", 0);
							if (o["logicUpdateMultiplier"] != null) def.LogicUpdateMultiplier = Float(o, "logicUpdateMultiplier", 1f);
							// MagicEdition 内容侧状态一律只调整实际速度（僵尸行走/植物作用速率），不改变逻辑更新次数。
							def.AffectsSpeed = true; def.AffectsLogicUpdates = false;
							def.ApplyChill = Bool(o, "applyChill", false); def.HealPerTick = Int(o, "healPerTick", 0); def.DamageReduction = Float(o, "damageReduction", 0f);
							def.PersistAcrossSave = Bool(o, "persistAcrossSave", true);
							JArray tint = o["tint"] as JArray; if (tint != null && tint.Count >= 3) { def.TintR = (int)tint[0]; def.TintG = (int)tint[1]; def.TintB = (int)tint[2]; }
							string target = Str(o, "targetEntity", "Both"); ModStatusTarget mt; if (Enum.TryParse<ModStatusTarget>(target, true, out mt)) def.TargetEntity = mt;
							string dmgF = Str(o, "damagePerTickFormula", Str(o, "damageFormula", string.Empty));
							string healF = Str(o, "healPerTickFormula", Str(o, "healFormula", string.Empty));
							string speedF = Str(o, "speedMultiplierFormula", Str(o, "speedFormula", string.Empty));
							if (!string.IsNullOrWhiteSpace(dmgF)) def.DamagePerTickResolver = MakeStatusFormula(dmgF);
							if (!string.IsNullOrWhiteSpace(healF)) def.HealPerTickResolver = MakeStatusFormula(healF);
							if (!string.IsNullOrWhiteSpace(speedF)) def.SpeedMultiplierResolver = MakeStatusFormula(speedF);
							string logicSpeedF = Str(o, "logicUpdateMultiplierFormula", string.Empty);
							if (!string.IsNullOrWhiteSpace(logicSpeedF)) def.LogicUpdateMultiplierResolver = MakeStatusFormula(logicSpeedF);
							JToken applyTok = o["onApply"] ?? o["on_apply"]; JToken expireTok = o["onExpire"] ?? o["on_expire"]; JToken removeTok = o["onRemove"] ?? o["on_remove"];
							if (applyTok != null) def.OnApplyHook = MakeStatusHook(def, applyTok);
							if (expireTok != null) def.OnExpireHook = MakeStatusHook(def, expireTok);
							if (removeTok != null) def.OnRemoveHook = MakeStatusHook(def, removeTok);
							ModStatusRegistry.RegisterStatus(def); report.Statuses++;
						}
						catch (Exception ex) { report.Errors.Add("status: " + ex.Message); }
					}
				}
				// 资源和状态已经就位，先解析全部引用，不把错误定义发布到注册表。
				var invalid = new HashSet<JToken>();
				ValidateCrossReferences(root, report, invalid);
				// 3) 元素反应
				JArray reactions = root["reactions"] as JArray;
				if (reactions != null)
				{
					foreach (JToken t in reactions)
					{
						try
						{
							JObject o = t as JObject; if (o == null) continue;
							ReactionRule rule = new ReactionRule();
							rule.Id = Str(o, "id", string.Empty); rule.TagA = Str(o, "tagA", string.Empty); rule.TagB = Str(o, "tagB", string.Empty); rule.CooldownTicks = Int(o, "cooldownTicks", 20);
							JObject outcome = o["outcome"] as JObject;
							if (outcome != null) rule.Outcome = new ReactionOutcome { Id = Str(outcome, "id", "reaction"), Name = Loc(outcome["name"], "反应"), Description = Loc(outcome["description"], string.Empty), ConsumeTags = Bool(outcome, "consumeTags", true) };
							else rule.Outcome = new ReactionOutcome { Id = "reaction", Name = Loc(o["name"], "元素反应"), Description = Loc(o["description"], string.Empty), ConsumeTags = true };
							JToken sourceGraph = o["effectGraph"] ?? o["effects"];
							if (invalid.Contains(t) || (sourceGraph != null && !EffectGraph.ValidateJson(sourceGraph, report.Errors))) continue;
							EffectGraph graph = EffectGraph.FromJson(sourceGraph);
							rule.Effect = graph.ToEffect();
							ReactionRegistry.RegisterReaction(rule); report.Reactions++;
						}
						catch (Exception ex) { report.Errors.Add("reaction: " + ex.Message); }
					}
				}
				// 4) 法术定义
				JArray spells = root["spells"] as JArray;
				if (spells != null)
				{
					foreach (JToken t in spells)
					{
						try
						{
							if (!(t is JObject o)) { report.Errors.Add(t.Path + ": spell object required"); continue; }
							int before = report.Errors.Count;
							SpellDefinition def = ParseSpell(o, report);
							if (invalid.Contains(t) || def == null || report.Errors.Count != before) continue;
							def.OwnerId = contentOwner;
							MagicSpellCatalog.Register(def);
							report.Spells++;
						}
						catch (Exception ex) { report.Errors.Add(t.Path + ": " + ex.Message); }
					}
				}
				// 5) 形态级法术绑定：每个植物形态最多 1 个主动 + 多个被动；僵尸/子弹/物品等其他对象仅被动。
				JArray attachments = root["attachments"] as JArray;
				if (attachments != null)
				{
					foreach (JToken t in attachments)
					{
						try
						{
							JObject o = t as JObject; if (o == null) continue;
							string targetKey = Str(o, "target", Str(o, "key", string.Empty)).Trim();
							if (targetKey.Length == 0)
							{
								string kind = Str(o, "kind", "plant").Trim().ToLowerInvariant();
								if (kind == "plant")
								{
									string contentId = Str(o, "contentId", Str(o, "plantId", string.Empty)); int seed = Int(o, "seedType", Int(o, "id", 0)); targetKey = SpellAttachments.PlantKey(seed, Int(o, "formIndex", 0), contentId.Length > 0 ? contentId : null);
								}
								else if (kind == "zombie") { string cid = Str(o, "contentId", string.Empty); targetKey = SpellAttachments.ZombieKey(Int(o, "zombieType", Int(o, "id", 0)), cid.Length > 0 ? cid : null); }
								else if (kind == "projectile" || kind == "bullet") { string cid = Str(o, "contentId", string.Empty); targetKey = SpellAttachments.ProjectileKey(Int(o, "projectileType", Int(o, "id", 0)), cid.Length > 0 ? cid : null); }
								else if (kind == "griditem") targetKey = SpellAttachments.GridItemKey(Str(o, "definitionId", Str(o, "id", string.Empty)));
								else if (kind == "coin") targetKey = SpellAttachments.CoinKey(Str(o, "definitionId", Str(o, "id", string.Empty)));
							}
							if (targetKey.Length == 0) throw new InvalidOperationException("attachment target required");
							Action<JToken, bool> bind = delegate(JToken tok, bool active)
							{
								if (tok == null) return;
								JArray arr = tok as JArray; List<string> ids = new List<string>();
								if (arr != null) foreach (JToken idTok in arr) { if (idTok != null) ids.Add(idTok.ToString().Trim()); }
								else { string s = tok.ToString().Trim(); if (s.Length > 0) ids.Add(s); }
								foreach (string rawId in ids)
								{
									if (rawId.Length == 0) continue;
									string spellId = rawId;
									string shortOwner = string.IsNullOrEmpty(regOwner) ? "magic_edition" : regOwner;
									if (spellId.IndexOf(':') < 0) spellId = shortOwner + ":" + spellId;
									string reason;
									bool ok = active ? SpellAttachments.TryBindActive(targetKey, spellId, out reason, shortOwner) : SpellAttachments.TryBindPassive(targetKey, spellId, out reason, shortOwner);
									if (!ok) report.Errors.Add("attachment " + targetKey + ": " + reason);
								}
							};
							bind(o["active"], true); bind(o["passive"], false);
						}
						catch (Exception ex) { report.Errors.Add("attachment: " + ex.Message); }
					}
				}
			}
			catch (Exception ex) { report.Errors.Add("root: " + ex.Message); }
			finally { sLocOwner = previousLocaleOwner; }
			try { SpellFusion.RefreshInferredPowers(); } catch (Exception ex) { SpellLogger.Warn("RefreshInferredPowers after JSON load failed: " + ex.Message); }
			return report;
		}

		/// <summary>状态公式编译：可用 stacks / remainingTicks / durationTicks / maxStacks / target.* / stat() / resource() 等。</summary>
		private static Func<ModStatusContext, float> MakeStatusFormula(string expr)
		{
			return delegate(ModStatusContext sc)
			{
				try
				{
					SpellBoard board = sc.Board != null ? new SpellBoard(sc.Board) : null;
					SpellFormulaContext fc = new SpellFormulaContext { Spell = new SpellContext { Board = board } };
					fc.Variables["stacks"] = sc.Stacks; fc.Variables["remainingTicks"] = sc.RemainingTicks; fc.Variables["durationTicks"] = sc.DurationTicks; fc.Variables["maxStacks"] = sc.Definition != null ? sc.Definition.MaxStacks : 1;
					SpellTarget target = FindStatusTarget(board, sc.Entity);
					if (target.IsValid)
					{
						EffectGraphContext gc = new EffectGraphContext { Spell = new SpellContext { Board = board } };
						gc.BindTarget(target);
						foreach (KeyValuePair<string, float> kv in gc.Variables) fc.Variables[kv.Key] = kv.Value;
						gc.ClearTarget();
						fc.Variables["target.kind.plant"] = target.Kind == SpellEntityKind.Plant ? 1f : 0f; fc.Variables["target.kind.zombie"] = target.Kind == SpellEntityKind.Zombie ? 1f : 0f;
					}
					float v;
					if (SpellFormula.TryEvaluate(expr, fc, out v)) return v;
					return 0f;
				}
				catch (Exception ex) { SpellLogger.Warn("status formula exception (" + expr + "): " + ex.Message); return 0f; }
			};
		}
		private static SpellTarget FindStatusTarget(SpellBoard board, object rawEntity)
		{
			if (board == null || rawEntity == null) return default(SpellTarget);
			foreach (SpellTarget t in board.GetPlants()) if (ReferenceEquals(t.Plant.Plant, rawEntity)) return t;
			foreach (SpellTarget t in board.GetZombies()) if (ReferenceEquals(t.Zombie.Zombie, rawEntity)) return t;
			return default(SpellTarget);
		}
		/// <summary>状态 onApply/onExpire/onRemove 效果图钩子：以状态附着实体为 query_result 目标执行 EffectGraph。</summary>
		private static Action<ModStatusContext> MakeStatusHook(ModStatusDefinition statusDef, JToken effectToken)
		{
			EffectGraph graph;
			try { graph = EffectGraph.FromJson(effectToken); } catch (Exception ex) { SpellLogger.Warn("status hook graph parse failed for " + statusDef.Id + ": " + ex.Message); return null; }
			if (graph == null || graph.Nodes.Count == 0) return null;
			return delegate(ModStatusContext sc)
			{
				try
				{
					if (sc == null || sc.Board == null) return;
					SpellBoard board = new SpellBoard(sc.Board);
					SpellTarget target = FindStatusTarget(board, sc.Entity);
					SpellAimPoint aim = default(SpellAimPoint);
					if (target.IsValid) aim = new SpellAimPoint { Valid = true, Row = Math.Max(0, target.Row), Col = Math.Max(0, target.Col), X = target.X, Y = target.Y };
					SpellDefinition hookSpell = new SpellDefinition { Id = "status_hook:" + (sc.Definition != null ? sc.Definition.Id : "?"), Name = "状态钩子", Description = "状态生命周期效果", School = SpellSchoolKind.Arcane, SchoolId = "arcane", Lifecycle = new SpellLifecycle { Mode = SpellLifecycleMode.Instant, Binding = target.IsValid ? SpellBinding.Target : SpellBinding.Location, PersistAcrossSave = false } };
					SpellCast cast = new SpellCast { Definition = hookSpell, BoardObject = sc.Board, Aim = aim, Binding = target.IsValid ? SpellBinding.Target : SpellBinding.Location };
					if (target.IsValid) cast.Targets.Add(target);
					SpellContext ctx = new SpellContext { Board = board, Cast = cast };
					graph.ToEffect().Apply(ctx);
				}
				catch (Exception ex) { SpellLogger.Warn("status hook exception (" + statusDef.Id + "): " + ex.Message); }
			};
		}

		private static SpellTargetingMode ParseTargeting(string s)
		{
			switch ((s ?? "entity").Trim().ToLowerInvariant().Replace("-", "_"))
			{
				case "none": return SpellTargetingMode.None;
				case "point": return SpellTargetingMode.Point;
				case "point_and_entity": case "pointandentity": case "point_entity": case "area": return SpellTargetingMode.PointAndEntity;
				default: return SpellTargetingMode.Entity;
			}
		}
		private static SpellSchoolKind ParseSchool(string s) { SpellSchoolKind v; return Enum.TryParse<SpellSchoolKind>(s ?? "Arcane", true, out v) ? v : SpellSchoolKind.Arcane; }
		private static SpellBinding ParseBinding(string s) { SpellBinding v; return Enum.TryParse<SpellBinding>(s ?? "Location", true, out v) ? v : SpellBinding.Location; }
		private static SpellLifecycleMode ParseMode(string s)
		{
			switch ((s ?? "instant").Trim().ToLowerInvariant().Replace("-", "_"))
			{
				case "cast_time": case "casttime": case "cast": return SpellLifecycleMode.CastTime;
				case "channelled": case "channeled": case "channel": return SpellLifecycleMode.Channelled;
				case "duration": case "timed": return SpellLifecycleMode.Duration;
				case "permanent": return SpellLifecycleMode.Permanent;
				case "triggered": case "trigger": return SpellLifecycleMode.Triggered;
				case "delayed": case "delay": return SpellLifecycleMode.Delayed;
				case "repeating": case "repeat": case "periodic": return SpellLifecycleMode.Repeating;
				case "charged": case "charge": return SpellLifecycleMode.Charged;
				case "projectile": return SpellLifecycleMode.Projectile;
				default: return SpellLifecycleMode.Instant;
			}
		}

		private static SpellDefinition ParseSpell(JObject o, MagicLoadReport report)
		{
			if (o == null) return null;
  SpellDefinition def = new SpellDefinition();
  def.Id = Str(o, "id", string.Empty); if (string.IsNullOrEmpty(def.Id)) throw new InvalidOperationException("id required");
  MagicSchemaAudit.AuditFields(o, MagicSchemaAudit.SpellFields, "spell " + def.Id, report);
			def.Name = Loc(o["name"], def.Id); def.Description = Loc(o["description"], string.Empty);
			def.School = ParseSchool(Str(o, "school", "Arcane"));
			def.SchoolId = SpellSchoolRegistry.NormalizeId(Str(o, "school", def.School.ToString().ToLowerInvariant()));
			JArray tags = o["tags"] as JArray;
			if (tags != null) def.Tags = tags.Select(x => x.ToString().ToLowerInvariant()).Where(x => x.Length > 0).ToArray();
			def.Targeting = ParseTargeting(Str(o, "targeting", "entity"));
			def.UsableBy = ParseUsageFlags(o["usableBy"]);
			def.Activation = ParseActivation(Str(o, "activation", "active"));
			if (def.IsZombieBound) def.Activation = SpellActivationMode.Passive;
			JToken qt = o["query"]; if (qt != null && qt.Type != JTokenType.Null) def.Query = SpellQuery.FromJson(qt);
			SpellLifecycle lc = new SpellLifecycle();
			JObject lo = o["lifecycle"] as JObject;
			if (lo != null)
			{
				lc.Mode = ParseMode(Str(lo, "mode", "instant")); lc.DurationTicks = Int(lo, "durationTicks", 0); lc.DurationFormula = Str(lo, "durationFormula", string.Empty); lc.TickIntervalTicks = Int(lo, "tickIntervalTicks", 0);
				lc.Repeats = Int(lo, "repeats", 0); lc.DelayedTicks = Int(lo, "delayTicks", 0); lc.ChannelIntervalTicks = Int(lo, "channelIntervalTicks", 20);
				lc.MaxCharges = Int(lo, "maxCharges", 3); lc.ProjectileSpeed = Float(lo, "projectileSpeed", 14f); lc.ProjectileHitRadius = Float(lo, "projectileHitRadius", 28f);
				string lost = Str(lo, "projectileLostTarget", "fizzle"); lc.ProjectileLostTarget = string.Equals(lost, "continueToPoint", StringComparison.OrdinalIgnoreCase) ? ProjectileLostTargetBehavior.ContinueToPoint : ProjectileLostTargetBehavior.Fizzle;
				lc.UpkeepResourceId = Str(lo, "upkeepResourceId", string.Empty); lc.UpkeepAmount = Int(lo, "upkeepAmount", 0);
				lc.PersistAcrossSave = Bool(lo, "persistAcrossSave", true);
				lc.Binding = ParseBinding(Str(lo, "binding", Str(o, "binding", "location")));
				JObject trig = lo["trigger"] as JObject;
				if (trig != null)
				{
					string when = Str(trig, "when", "always");
					string ev = Str(trig, "event", string.Empty); lc.TriggerEvent = string.IsNullOrWhiteSpace(ev) ? string.Empty : NormalizeTriggerEvent(ev);
					// when 也接受引擎事件白名单（或自定义事件名）；zombie_in_cell 继续作为轮询条件。
					if (string.IsNullOrEmpty(ev) && !string.IsNullOrWhiteSpace(when) && !string.Equals(when, "always", StringComparison.OrdinalIgnoreCase) && !string.Equals(when, "zombie_in_cell", StringComparison.OrdinalIgnoreCase))
						lc.TriggerEvent = NormalizeTriggerEvent(when);
					if (string.Equals(when, "zombie_in_cell", StringComparison.OrdinalIgnoreCase))
					{
						lc.TriggerWhen = delegate(SpellContext c)
						{
							if (c.Cast == null || !c.Cast.Aim.Valid) return false;
							SpellAimPoint aim = c.Board.NormalizeAim(c.Cast.Aim);
							List<SpellTarget> inside = new List<SpellTarget>();
							foreach (SpellTarget z in c.Board.GetZombies())
							{
								if (!z.IsValid || z.Kind != SpellEntityKind.Zombie || !z.Zombie.IsAlive) continue;
								// 触发同样以僵尸图像/原版碰撞箱与格子范围相交为准，不再用锚点 X 偏差。
								if (z.Row == aim.Row && z.IntersectsCircle(aim.X, aim.Y, ModNativeWorldApi.DesignToScreenLength(c.Board.BoardObject, 52f))) inside.Add(z);
							}
							if (inside.Count == 0) return false;
							c.Cast.Targets = inside;
							return true;
						};
					}
				}
			}
			else lc.Binding = ParseBinding(Str(o, "binding", "location"));
			if (o["binding"] != null && (lo == null || lo["binding"] == null)) lc.Binding = ParseBinding(Str(o, "binding", "location"));
			lc.DelayedTicks = Math.Max(lc.DelayedTicks, Int(o, "delayTicks", 0));
			def.Lifecycle = lc;
			def.CastTimeTicks = Int(o, "castTimeTicks", lc.Mode == SpellLifecycleMode.CastTime || lc.Mode == SpellLifecycleMode.Channelled ? lc.DelayedTicks : 0);
			if (def.CastTimeTicks <= 0 && lc.Mode == SpellLifecycleMode.CastTime) def.CastTimeTicks = Math.Max(1, lc.DelayedTicks);
			def.CastRangeTiles = Int(o, "castRangeTiles", -1);
			def.CooldownTicks = Int(o, "cooldownTicks", 0);
			def.ChargeBankMax = Int(o, "chargesMax", Int(o, "chargeBankMax", 0));
			def.ChargeInitial = Int(o, "chargesInitial", Int(o, "initialCharges", -1));
			def.DeckCost = Math.Max(1, Int(o, "deckCost", 1)); def.UnlockCost = Math.Max(0, Int(o, "unlockCost", 0));
			def.StartsUnlocked = Bool(o, "startsUnlocked", false); def.UnlockHint = Loc(o["unlockHint"], string.Empty);
			// 只有玩家可用的法术才允许自行设定解锁条件；其他对象绑定的法术忽略任何 unlock 配置，遇到并使用后自动解锁。
			if (def.IsUsableBy(SpellUsageFlags.Player))
			{
				def.UnlockCondition = ParseUnlock(o["unlock"], def.StartsUnlocked);
				if (def.UnlockCondition == null) def.UnlockCondition = MagicUnlockConditions.Always();
				def.UnlockHint = string.IsNullOrEmpty(def.UnlockHint) ? def.UnlockCondition.Description : def.UnlockHint;
			}
			else
			{
				def.UnlockCondition = null; def.StartsUnlocked = false;
				def.UnlockHint = "在游戏内遇到并使用该法术后自动解锁";
			}
			def.IconGlyph = Str(o, "glyph", "✦"); def.VfxId = Str(o, "vfx", string.Empty);
			def.HiddenFromBook = Bool(o, "hidden", false);
			if (o["power"] != null)
			{
				float power = Float(o, "power", 1f);
				def.Power = (float.IsNaN(power) || float.IsInfinity(power) || power < 0f) ? 1f : power; // setter 同时置 HasExplicitPower=true
			}
			else { def.SetInferredPower(1f); def.HasExplicitPower = false; }
			float spellWeight = Float(o, "weight", 1f);
			def.Weight = (float.IsNaN(spellWeight) || float.IsInfinity(spellWeight) || spellWeight < 0f) ? 1f : spellWeight;
			def.FusionOnly = Bool(o, "fusionOnly", def.FusionOnly);
			def.Image = ParseImage(o["image"]);
			if (def.Image == null && o["imageArt"] != null) def.Image = SpellImageDefinition.Art(Str(o, "imageArt", string.Empty));
			if (def.Image == null && o["vanillaImage"] != null) def.Image = SpellImageDefinition.Atlas(Str(o, "vanillaImage", string.Empty));
			def.DetailImage = ParseImage(o["detailImage"]);
			if (def.DetailImage == null && o["detailImageArt"] != null) def.DetailImage = SpellImageDefinition.Art(Str(o, "detailImageArt", string.Empty));
			if (def.DetailImage == null && o["vanillaDetailImage"] != null) def.DetailImage = SpellImageDefinition.Atlas(Str(o, "vanillaDetailImage", string.Empty));
			// 自动施法模板（数据段）：真正绑定到哪个对象由内置宿主或第三方调用 SpellAutoCastApi.RegisterDefinition 完成。
			JObject autoCast = o["autocast"] as JObject;
			if (autoCast != null)
			{
				def.HasAutoCast = true;
				def.AutoCastIntervalTicks = Math.Max(1, Int(autoCast, "intervalTicks", 300));
				def.AutoCastInitialDelayTicks = Int(autoCast, "initialDelayTicks", def.AutoCastIntervalTicks);
				def.AutoCastJitterTicks = Math.Max(0, Int(autoCast, "jitterTicks", 0));
				def.AutoCastMaxCasts = Math.Max(0, Int(autoCast, "maxCasts", 0));
								def.AutoCastCondition = Str(autoCast, "when", Str(autoCast, "condition", string.Empty));
				def.AutoCastPersistId = Str(autoCast, "persistId", string.Empty);
				JToken attach = autoCast["target"] ?? autoCast["attachTo"] ?? autoCast["on"];
				if (attach != null && attach.Type != JTokenType.Null)
				{
					JObject attachObj = attach as JObject;
					if (attachObj != null)
					{
						def.AutoCastTargetKind = Str(attachObj, "kind", "plant").Trim().ToLowerInvariant();
						def.AutoCastTargetId = Str(attachObj, "id", Str(attachObj, "contentId", Str(attachObj, "definitionId", string.Empty))).Trim();
						def.AutoCastTargetForm = Int(attachObj, "formIndex", -1);
					}
					else
					{
						string rawAttach = attach.ToString().Trim();
						int colon = rawAttach.IndexOf(':');
						if (colon > 0) { def.AutoCastTargetKind = rawAttach.Substring(0, colon).Trim().ToLowerInvariant(); def.AutoCastTargetId = rawAttach.Substring(colon + 1).Trim(); }
						else { def.AutoCastTargetKind = "plant"; def.AutoCastTargetId = rawAttach; }
					}
				}
				if (string.IsNullOrEmpty(def.AutoCastTargetId))
				{
					string k = Str(autoCast, "targetKind", Str(o, "autoCastTargetKind", string.Empty)).Trim().ToLowerInvariant();
					string tid = Str(autoCast, "targetId", Str(o, "autoCastTargetId", string.Empty)).Trim();
					if (!string.IsNullOrEmpty(tid)) { def.AutoCastTargetKind = string.IsNullOrEmpty(k) ? "plant" : k; def.AutoCastTargetId = tid; def.AutoCastTargetForm = Int(autoCast, "formIndex", Int(o, "autoCastTargetForm", -1)); }
				}
				if (!string.IsNullOrEmpty(def.AutoCastTargetId)) { string nk = NormalizeAutoCastTargetKind(def.AutoCastTargetKind); if (nk.Length == 0) report.Errors.Add("spell " + def.Id + " unknown autocast.target kind '" + def.AutoCastTargetKind + "'"); else def.AutoCastTargetKind = nk; }
			}
			// 法术自定义释放方式：mode=object/cell/anywhere；predicate 公式（pointer.*/field.in/cell.*/target.*）；未设置由 Targeting 推导默认。
			JObject release = o["release"] as JObject;
			if (release != null)
			{
				SpellReleaseRule rule = new SpellReleaseRule { Mode = ParseReleaseMode(Str(release, "mode", "default")), RejectReason = Str(release, "rejectReason", Loc(release["reject"], "该目标不满足法术释放条件")) };
				string pred = Str(release, "predicate", string.Empty);
				if (!string.IsNullOrWhiteSpace(pred))
				{
					string expr = pred;
					rule.Predicate = delegate(SpellReleaseContext rc)
					{
						float v;
						if (!SpellFormula.TryEvaluate(expr, rc.ToFormulaContext(), out v)) { rc.RejectReason = "释放条件公式无效"; return false; }
						return Math.Abs(v) > 1e-6f;
					};
				}
				JObject rend = release["render"] as JObject;
				if (rend != null)
				{
					string shape = Str(rend, "shape", "default").Trim().ToLowerInvariant(); int rad = Int(rend, "radius", 32), thick = Int(rend, "thickness", 2); bool fill = Bool(rend, "fill", true);
					Sexy.SexyColor color = new Sexy.SexyColor(220, 190, 255, 235); JArray col = rend["color"] as JArray; if (col != null && col.Count >= 3) color = new Sexy.SexyColor((int)col[0], (int)col[1], (int)col[2], col.Count > 3 ? (int)col[3] : 235);
					if (shape != "default")
					{
						rule.Renderer = delegate(SpellReleaseRenderContext rc)
						{
							if (shape == "none") return true;
							if (shape == "cell" || (shape == "default" && rc.Release.HasCell))
							{
								if (!rc.Release.HasCell) return true;
								int x, y, w, h; if (ModNativeWorldApi.GetCellBounds(rc.Release.BoardObject, rc.Release.CellRow, rc.Release.CellCol, out x, out y, out w, out h))
								{
									ModUIRect r = new ModUIRect(x, y, w, h);
									if (fill) ModUIPaint.RoundedRect(r, 3, new Sexy.SexyColor(color.mRed, color.mGreen, color.mBlue, 36));
									ModUIPaint.RoundedOutline(r, 3, color, Math.Max(1, thick));
								}
								return true;
							}
							if (shape == "ring" || shape == "circle") { if (rc.Release.HasTarget) rc.DrawTargetRing(color, Math.Max(8, rad), thick); else rc.DrawCrosshair(color, Math.Max(8, rad)); return true; }
							if (shape == "crosshair" || shape == "cross") { rc.DrawCrosshair(color, Math.Max(8, rad), thick); return true; }
							return false;
						};
					}
				}
				def.ReleaseRule = rule;
			}
			// 释放预览圈：preview.range（范围圈）/ preview.affected（受影响对象圈）样式覆盖
			JObject preview = o["preview"] as JObject;
			if (preview != null)
			{
				SpellPreview pv = new SpellPreview();
				pv.Range = ParsePreviewStyle(preview["range"] as JObject);
				pv.Affected = ParsePreviewStyle(preview["affected"] as JObject);
				def.Preview = pv;
			}
			// 效果图
			JToken eg = o["effectGraph"] ?? o["effects"];
			if (eg == null) throw new InvalidOperationException("effectGraph required");
			if (!EffectGraph.ValidateJson(eg, report.Errors)) return null;
			EffectGraph graph = EffectGraph.FromJson(eg);
			foreach (string badTarget in graph.UnknownTargets()) report.Errors.Add("spell " + def.Id + " unknown effect target '" + badTarget + "'");
			foreach (string badOp in graph.UnknownOps) report.Errors.Add("spell " + def.Id + " unknown effect op '" + badOp + "'");
			bool triggerMode = lc.Mode == SpellLifecycleMode.Triggered;
			def.Effect = new GraphEffect(graph, triggerMode);
			def.IsDataDriven = true;
			def.SourceJson = o.ToString(Newtonsoft.Json.Formatting.None);
			// 消耗
			JToken ct = o["cost"];
			if (ct != null && ct.Type != JTokenType.Null)
			{
				SpellCost cost = ParseCost(ct, def);
				if (cost != null) def.Cost = new DiscountedCost(cost);
			}
			return def;
		}

		private static SpellCost ParseCost(JToken token, SpellDefinition def)
		{
			List<SpellCost> parts = new List<SpellCost>();
			JObject o = token as JObject;
			if (o == null)
			{
				if (token.Type == JTokenType.Integer) { int n = (int)token; if (n > 0) parts.Add(new SunCost(n)); }
			}
			else
			{
				int cooldown = Int(o, "cooldownTicks", 0); if (cooldown > 0) def.CooldownTicks = Math.Max(def.CooldownTicks, cooldown);
				int sun = Int(o, "sun", 0); string sunFormula = Str(o, "sunFormula", string.Empty); if (sun > 0 || !string.IsNullOrEmpty(sunFormula)) parts.Add(new SunCost(sun, sunFormula));
				int healthFlat = Int(o, "healthFlat", 0); if (healthFlat > 0) parts.Add(new HealthCost(healthFlat));
				if (o["healthPercent"] != null) parts.Add(new HealthCost(Float(o, "healthPercent", 0f)));
				int charges = Int(o, "charges", 0); if (charges > 0) parts.Add(new ChargeCost(charges));
				JArray res = o["resources"] as JArray;
				if (res != null)
				{
					foreach (JToken rt in res)
					{
						JObject ro = rt as JObject; if (ro == null) continue;
						string id = Str(ro, "id", string.Empty); int amount = Int(ro, "amount", 0); string formula = Str(ro, "amountFormula", Str(ro, "formula", string.Empty));
						if (amount <= 0 && string.IsNullOrEmpty(formula)) continue;
						if (string.Equals(id, "sun", StringComparison.OrdinalIgnoreCase)) parts.Add(new SunCost(amount, formula));
						else if (string.Equals(id, "charge", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "charges", StringComparison.OrdinalIgnoreCase)) parts.Add(new ChargeCost(amount));
						else if (string.Equals(id, "health", StringComparison.OrdinalIgnoreCase)) parts.Add(new HealthCost(Float(ro, "percent", 0.2f)));
						else parts.Add(new EnergyCost(id, amount, formula));
					}
				}
				if (o["mana"] != null) { int n = Int(o, "mana", 0); if (n > 0) parts.Add(new EnergyCost("mana", n)); }
				if (Bool(o, "cooldownAsCost", false)) parts.Add(new CooldownCost(Int(o, "cooldownTicks", 0)));
			}
			if (parts.Count == 0) return null;
			if (parts.Count == 1) return parts[0];
			return new CompositeCost(parts.ToArray());
		}

		private static SpellUnlockCondition ParseUnlock(JToken token, bool legacyStartsUnlocked)
		{
			if (token == null || token.Type == JTokenType.Null) return legacyStartsUnlocked ? MagicUnlockConditions.Always() : MagicUnlockConditions.Always();
			if (token.Type == JTokenType.String) return MagicUnlockConditions.Always(Loc(token, token.ToString()));
			JObject o = token as JObject; if (o == null) return MagicUnlockConditions.Always();
			string type = (Str(o, "type", "always") ?? "always").Trim().ToLowerInvariant();
			string desc = o["description"] != null ? Loc(o["description"], string.Empty) : null;
			if (string.IsNullOrEmpty(desc)) desc = null;
			switch (type)
			{
				case "kill_zombies": case "kills": case "kill": return MagicUnlockConditions.KillZombies(Int(o, "count", Int(o, "threshold", Int(o, "kills", 1))), desc);
				case "clear_level": case "level_clear": return MagicUnlockConditions.ClearLevel(Int(o, "level", Int(o, "count", 1)), desc);
				case "wins": case "win_count": return MagicUnlockConditions.WinCount(Int(o, "count", 1), desc);
				case "cast_count": case "casts": return MagicUnlockConditions.CastCount(Int(o, "count", 1), desc);
				default: return MagicUnlockConditions.Always(desc);
			}
		}

		private static SpellUsageFlags ParseUsageFlags(JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return SpellUsageFlags.Player;
			SpellUsageFlags flags = SpellUsageFlags.None;
			if (token.Type == JTokenType.String)
			{
				flags = ParseOneUsage(token.ToString()); if (flags == SpellUsageFlags.None) flags = SpellUsageFlags.Player;
				return flags;
			}
			if (token is JArray)
			{
				foreach (JToken item in (JArray)token) flags |= ParseOneUsage(item != null ? item.ToString() : string.Empty);
				return flags == SpellUsageFlags.None ? SpellUsageFlags.Player : flags;
			}
			return SpellUsageFlags.Player;
		}
		private static SpellUsageFlags ParseOneUsage(string text)
		{
			switch ((text ?? string.Empty).Trim().ToLowerInvariant())
			{
				case "plant": case "plants": case "植物": return SpellUsageFlags.Plant;
				case "zombie": case "zombies": case "僵尸": return SpellUsageFlags.Zombie;
				case "player": case "玩家": return SpellUsageFlags.Player;
				case "special": case "projectile": case "bullet": case "特殊": case "子弹": return SpellUsageFlags.Special;
				default: return SpellUsageFlags.None;
			}
		}
		private static SpellActivationMode ParseActivation(string text)
		{
			return string.Equals((text ?? string.Empty).Trim(), "passive", StringComparison.OrdinalIgnoreCase) ? SpellActivationMode.Passive : SpellActivationMode.Active;
		}
		/// <summary>触发器事件名归一化：内置引擎事件白名单 + 第三方自定义事件透传。</summary>
		public static string NormalizeTriggerEvent(string name)
		{
			string s = (name ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
			switch (s)
			{
				case "plant_added": return "plant_planted";
				case "zombie_added": return "zombie_spawned";
				case "zombie_bite": case "plant_bitten": return "plant_eaten";
				case "projectile_hit_zombie": return "projectile_hit";
				case "cast_completed": case "spell_cast": case "spell_complete": return "spell_completed";
				case "griditem_placed": case "obstacle_added": return "obstacle_placed";
				case "griditem_removed": case "obstacle_delete": return "obstacle_removed";
				default: return s;
			}
		}
		private static SpellPreviewStyle ParsePreviewStyle(JObject o)
		{
			if (o == null) return null;
			SpellPreviewStyle st = new SpellPreviewStyle();
			st.Visible = Bool(o, "visible", true);
			switch (Str(o, "shape", "default").Trim().ToLowerInvariant().Replace("-", "_"))
			{
				case "ring": st.Shape = SpellPreviewShape.Ring; break;
				case "disc": case "circle": case "fill": st.Shape = SpellPreviewShape.Disc; break;
				case "crosshair": case "cross": st.Shape = SpellPreviewShape.Crosshair; break;
				case "none": case "hidden": st.Shape = SpellPreviewShape.None; break;
				default: st.Shape = SpellPreviewShape.Default; break;
			}
			JArray col = o["color"] as JArray;
			if (col != null && col.Count >= 3) st.Color = new Sexy.SexyColor((int)col[0], (int)col[1], (int)col[2], col.Count > 3 ? (int)col[3] : 235);
			JArray col2 = o["secondaryColor"] as JArray;
			if (col2 != null && col2.Count >= 3) st.SecondaryColor = new Sexy.SexyColor((int)col2[0], (int)col2[1], (int)col2[2], col2.Count > 3 ? (int)col2[3] : 110);
			if (o["thickness"] != null) st.Thickness = Math.Max(1, Int(o, "thickness", 2));
			if (o["fillAlpha"] != null) st.FillAlpha = Math.Max(0, Math.Min(255, Int(o, "fillAlpha", 0)));
			int radius = Int(o, "radius", int.MinValue);
			if (radius == int.MinValue) radius = Int(o, "minRadius", int.MinValue);
			if (radius != int.MinValue) st.Radius = Math.Max(0, radius);
			if (o["extraRing"] != null) st.ExtraRing = Bool(o, "extraRing", true);
			return st;
		}
		public static SpellReleaseMode ParseReleaseMode(string text)
		{
			switch ((text ?? string.Empty).Trim().ToLowerInvariant().Replace("-", "_"))
			{
				case "object": case "entity": case "target": case "unit": return SpellReleaseMode.Object;
				case "cell": case "tile": case "grid": return SpellReleaseMode.Cell;
				case "anywhere": case "position": case "field": case "free": case "point": return SpellReleaseMode.Anywhere;
				default: return SpellReleaseMode.Default;
			}
		}
		public static string NormalizeAutoCastTargetKind(string kind)
		{
			switch ((kind ?? string.Empty).Trim().ToLowerInvariant())
			{
				case "plant": case "plants": return "plant";
				case "griditem": case "grid_item": case "grid-item": case "item": return "griditem";
				case "coin": case "coins": return "coin";
				case "zombie": case "zombies": return "zombie";
				case "projectile": case "projectiles": case "bullet": return "projectile";
				default: return string.Empty;
			}
		}
		/// <summary>
		/// 第二遍全量交叉校验（所有定义加载完毕之后执行）：
		/// 1) 本文件内资源 Id / 状态 Id 重复定义报告；2) 所有效果/成本/公式里的资源与状态引用必须能在注册表解析。
		/// </summary>
		internal static void ValidateCrossReferences(JObject root, MagicLoadReport report, HashSet<JToken> invalid = null)
		{
			if (root == null || report == null) return;
			int resourceRefs = 0, statusRefs = 0;
			HashSet<string> seenRes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			JArray resDefs = root["resources"] as JArray;
			if (resDefs != null) foreach (JToken t in resDefs) { JObject o = t as JObject; if (o == null) continue; string id = Str(o, "id", string.Empty).Trim(); if (id.Length > 0 && !seenRes.Add(id)) report.Errors.Add("pass2 duplicate resource id '" + id + "'"); }
			HashSet<string> seenStatus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			JArray statusDefs = root["statuses"] as JArray;
			if (statusDefs != null) foreach (JToken t in statusDefs) { JObject o = t as JObject; if (o == null) continue; string id = Str(o, "id", string.Empty).Trim(); if (id.Length > 0 && !seenStatus.Add(id)) report.Errors.Add("pass2 duplicate status id '" + id + "'"); }
			ModStatusDefinition[] allStatuses = ModStatusRegistry.GetStatusDefinitions();
			System.Text.RegularExpressions.Regex resFormula = new System.Text.RegularExpressions.Regex(@"(?:resource|resourceMax|res)\s*\(\s*['""]([^'""]+)['""]\s*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
			foreach (JObject o in root.DescendantsAndSelf().OfType<JObject>())
			{
				int before = report.Errors.Count;
				string context = "pass2 " + o.Path;
				string op = Str(o, "op", Str(o, "type", string.Empty)).Trim().ToLowerInvariant();
				JProperty st = o.Property("statusId", StringComparison.OrdinalIgnoreCase);
				if (st == null && (op == "apply_status" || op == "applystatus" || op == "remove_status" || op == "removestatus"))
				{
					st = o.Property("id", StringComparison.OrdinalIgnoreCase);
					if (st == null || string.IsNullOrWhiteSpace(st.Value.ToString())) report.Errors.Add(context + " status op missing status id");
				}
				if (st != null && st.Value.Type == JTokenType.String)
				{
					string id = st.Value.ToString().Trim();
					if (id.Length > 0)
					{
						statusRefs++;
						bool ok = ModStatusRegistry.GetStatusDefinition(id) != null;
						if (!ok) for (int i = 0; i < allStatuses.Length; i++) if (allStatuses[i] != null && allStatuses[i].Id != null && (allStatuses[i].Id.EndsWith(":" + id, StringComparison.OrdinalIgnoreCase) || id.EndsWith(":" + allStatuses[i].Id, StringComparison.OrdinalIgnoreCase))) { ok = true; break; }
						if (!ok) report.Errors.Add(context + " unresolved status reference '" + id + "'");
					}
				}
				string rid = string.Empty;
				JProperty rp = o.Property("resourceId", StringComparison.OrdinalIgnoreCase);
				if (rp != null && rp.Value.Type == JTokenType.String) rid = rp.Value.ToString().Trim();
				if (o.Parent?.Parent is JProperty group && group.Name == "resources" && group.Parent?.Parent is JProperty section && section.Name == "cost")
				{
					rid = Str(o, "id", string.Empty).Trim();
					if (rid.Length == 0) report.Errors.Add(context + " cost missing resource id");
					if (rid.ToLowerInvariant() is "sun" or "health" or "charge" or "charges") rid = string.Empty;
				}
				if (rid.Length == 0 && (op == "add_resource" || op == "gain_resource" || op == "add_mana" || op == "spend_resource" || op == "consume_resource" || op == "spend_mana"))
				{
					JProperty r2 = o.Property("resource", StringComparison.OrdinalIgnoreCase) ?? o.Property("id", StringComparison.OrdinalIgnoreCase);
					if (r2 != null && r2.Value.Type == JTokenType.String) rid = r2.Value.ToString().Trim();
					if (rid.Length == 0) report.Errors.Add(context + " resource op missing resource id");
				}
				if (rid.Length > 0)
				{
					resourceRefs++;
					if (ResourceRegistry.Get(rid) == null) report.Errors.Add(context + " unresolved resource reference '" + rid + "'");
				}
				foreach (JProperty p in o.Properties())
				{
					if (p.Value.Type != JTokenType.String) continue;
					string text = p.Value.ToString();
					if (text.IndexOf("resource", StringComparison.OrdinalIgnoreCase) < 0 && text.IndexOf("res(", StringComparison.OrdinalIgnoreCase) < 0) continue;
					foreach (System.Text.RegularExpressions.Match m in resFormula.Matches(text))
					{
						string id = m.Groups[1].Value.Trim(); if (id.Length == 0) continue;
						resourceRefs++;
						if (ResourceRegistry.Get(id) == null) report.Errors.Add(context + " unresolved resource formula reference '" + id + "'");
					}
				}
				if (invalid != null && report.Errors.Count != before)
				{
					foreach (JToken ancestor in o.AncestorsAndSelf())
						if (ancestor.Parent == root["spells"] || ancestor.Parent == root["reactions"]) { invalid.Add(ancestor); break; }
				}
			}
			// 两遍校验统计仅进入警告日志，不污染游戏内正常加载。
			if (resourceRefs > 0 || statusRefs > 0) { /* verified: resourceRefs + statusRefs */ }
		}

		private static SpellImageDefinition ParseImage(JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return null;
			if (token.Type == JTokenType.String) { string s = token.ToString(); return string.IsNullOrEmpty(s) ? null : SpellImageDefinition.Art(s); }
			JObject o = token as JObject; if (o == null) return null;
			string art = Str(o, "artId", Str(o, "art", string.Empty));
			string atlas = Str(o, "atlas", Str(o, "vanilla", string.Empty));
			if (!string.IsNullOrEmpty(art)) return SpellImageDefinition.Art(art, Int(o, "frame", 0));
			if (!string.IsNullOrEmpty(atlas)) return SpellImageDefinition.Atlas(atlas);
			return null;
		}
	}
}
