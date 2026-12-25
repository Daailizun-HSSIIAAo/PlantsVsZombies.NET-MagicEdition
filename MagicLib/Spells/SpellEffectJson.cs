using System;
using Lawn.Modding;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Spells
{
	/// <summary>
	/// 延迟效果队列（rt.Pending）效果的（脱）序列化，供运行态存档快照使用。
	/// 只处理纯数据效果子类；ActionEffect/ConditionalEffect/SpellSideEffectAdapter 等委托类效果
	/// 与带 ExtraFilter 的 ZoneEffect 视为不可序列化（返回 null），由调用方计数丢弃，不阻断整份快照。
	/// </summary>
	internal static class SpellEffectJson
	{
		public static JObject ToJson(SpellEffect effect)
		{
			try { return Encode(effect); }
			catch { return null; }
		}

		private static JObject Encode(SpellEffect effect)
		{
			if (effect == null) return null;
			CompositeEffect composite = effect as CompositeEffect;
			if (composite != null)
			{
				JArray list = new JArray();
				foreach (SpellEffect child in composite.Effects)
				{
					JObject cj = Encode(child);
					if (cj == null) return null;
					list.Add(cj);
				}
				JObject jo = new JObject(); jo["t"] = "composite"; jo["list"] = list; return jo;
			}
			DelayedEffect delayed = effect as DelayedEffect;
			if (delayed != null)
			{
				JObject inner = Encode(delayed.Inner);
				if (inner == null) return null;
				JObject jo = new JObject(); jo["t"] = "delayed"; jo["ticks"] = delayed.DelayTicks; jo["inner"] = inner; return jo;
			}
			ModifierEffect modifier = effect as ModifierEffect;
			if (modifier != null)
			{
				JObject inner = Encode(modifier.Inner);
				if (inner == null) return null;
				JObject jo = new JObject(); jo["t"] = "modifier"; jo["mult"] = (double)modifier.Multiplier; jo["inner"] = inner; return jo;
			}
			DamageEffect damage = effect as DamageEffect;
			if (damage != null)
			{
			JObject jo = new JObject(); jo["t"] = "damage"; jo["dmg"] = damage.BaseDamage; return jo;
			}
			HealEffect heal = effect as HealEffect;
			if (heal != null)
			{
				JObject jo = new JObject(); jo["t"] = "heal"; jo["heal"] = heal.BaseHeal; return jo;
			}
			ApplyStatusEffect apply = effect as ApplyStatusEffect;
			if (apply != null)
			{
				JObject jo = new JObject(); jo["t"] = "apply_status"; jo["statusId"] = apply.StatusId; jo["ticks"] = apply.DurationTicks; jo["stacks"] = apply.Stacks; return jo;
			}
			RemoveStatusEffect remove = effect as RemoveStatusEffect;
			if (remove != null)
			{
				JObject jo = new JObject(); jo["t"] = "remove_status"; jo["statusId"] = remove.StatusId; return jo;
			}
			PlacementEffect place = effect as PlacementEffect;
			if (place != null)
			{
				JObject jo = new JObject(); jo["t"] = "place";
				if (!string.IsNullOrEmpty(place.CustomDefinitionId)) jo["custom"] = place.CustomDefinitionId;
				else jo["kind"] = (int)place.Kind;
				return jo;
			}
			ZoneEffect zone = effect as ZoneEffect;
			if (zone != null)
			{
				if (zone.ExtraFilter != null) return null;
				JObject jo = new JObject();
				jo["t"] = "zone"; jo["radius"] = (double)zone.Radius; jo["dpt"] = zone.DamagePerTick;
				jo["statusId"] = zone.StatusId ?? string.Empty; jo["statusTicks"] = zone.StatusTicks; jo["statusStacks"] = zone.StatusStacks;
				jo["zombies"] = zone.AffectZombies; jo["plants"] = zone.AffectPlants; jo["projectiles"] = zone.IncludeProjectiles; jo["coins"] = zone.IncludeCoins; jo["gridItems"] = zone.IncludeGridItems;
				return jo;
			}
			SpawnEffect spawn = effect as SpawnEffect;
			if (spawn != null)
			{
				JObject jo = new JObject(); jo["t"] = "spawn"; jo["archetypeId"] = spawn.ArchetypeId ?? string.Empty; jo["count"] = spawn.Count; jo["atAim"] = spawn.AtAim; jo["row"] = spawn.Row; jo["pxOffset"] = spawn.PixelXOffset; return jo;
			}
			SunRainEffect rain = effect as SunRainEffect;
			if (rain != null)
			{
				JObject jo = new JObject(); jo["t"] = "sun_rain"; jo["coinId"] = rain.CoinDefinitionId ?? string.Empty; jo["drops"] = rain.DropsPerTick; jo["rows"] = rain.InitialRows; return jo;
			}
			PlayVfxEffect vfx = effect as PlayVfxEffect;
			if (vfx != null)
			{
				JObject jo = new JObject(); jo["t"] = "vfx"; jo["vfxId"] = vfx.VfxId ?? string.Empty; return jo;
			}
			ChainDamageEffect chain = effect as ChainDamageEffect;
			if (chain != null)
			{
				JObject jo = new JObject(); jo["t"] = "chain"; jo["jumps"] = chain.Jumps; jo["radius"] = (double)chain.JumpRadius; jo["dmg"] = chain.BaseDamage; jo["statusId"] = chain.StatusId ?? string.Empty; jo["statusTicks"] = chain.StatusTicks; return jo;
			}
			AbsorbProjectilesEffect absorb = effect as AbsorbProjectilesEffect;
			if (absorb != null)
			{
				JObject jo = new JObject(); jo["t"] = "absorb"; jo["coinId"] = absorb.SunCoinId ?? string.Empty; jo["sunPer"] = absorb.SunPerProjectile; jo["zombieOnly"] = absorb.FromZombieOnly; return jo;
			}
			CollectCoinsEffect collect = effect as CollectCoinsEffect;
			if (collect != null)
			{
				JObject jo = new JObject(); jo["t"] = "collect_coins"; jo["bonus"] = collect.BonusSunPerCoin; return jo;
			}
			PurifyObstaclesEffect purify = effect as PurifyObstaclesEffect;
			if (purify != null)
			{
				JObject jo = new JObject(); jo["t"] = "purify"; jo["vanilla"] = purify.RemoveVanilla; jo["custom"] = purify.RemoveCustom; return jo;
			}
			CurseEffect curse = effect as CurseEffect;
			if (curse != null)
			{
				JObject jo = new JObject(); jo["t"] = "curse"; jo["statusId"] = curse.StatusId ?? string.Empty; jo["statusTicks"] = curse.StatusTicks; jo["amplify"] = (double)curse.Amplify; jo["reflectRatio"] = (double)curse.ReflectRatio; jo["reflectRadius"] = (double)curse.ReflectRadius; return jo;
			}
			GraphEffect graph = effect as GraphEffect;
			if (graph != null)
			{
				JObject jo = new JObject(); jo["t"] = "graph"; jo["triggerMode"] = graph.TriggerMode; jo["graph"] = JArray.Parse(graph.Graph.ToJsonString()); return jo;
			}
			return null;
		}

		public static SpellEffect FromJson(JObject jo)
		{
			try { return Decode(jo); }
			catch { return null; }
		}

		private static SpellEffect Decode(JObject jo)
		{
			if (jo == null) return null;
			string t = (string)jo["t"] ?? string.Empty;
			switch (t)
			{
				case "composite":
					{
						CompositeEffect c = new CompositeEffect();
						JArray list = jo["list"] as JArray;
						if (list != null) foreach (JToken lt in list) { SpellEffect child = Decode(lt as JObject); if (child == null) return null; c.Effects.Add(child); }
						return c;
					}
				case "delayed":
					return new DelayedEffect((int?)jo["ticks"] ?? 0, Decode(jo["inner"] as JObject));
				case "modifier":
					return new ModifierEffect((float?)jo["mult"] ?? 1f, Decode(jo["inner"] as JObject));
				case "damage":
			return new DamageEffect((int?)jo["dmg"] ?? 0);
				case "heal":
					return new HealEffect((int?)jo["heal"] ?? 0);
				case "apply_status":
					return new ApplyStatusEffect((string)jo["statusId"] ?? string.Empty, (int?)jo["ticks"] ?? -1, (int?)jo["stacks"] ?? 1);
				case "remove_status":
					return new RemoveStatusEffect((string)jo["statusId"] ?? string.Empty);
				case "place":
					{
						string custom = (string)jo["custom"];
						if (!string.IsNullOrEmpty(custom)) return new PlacementEffect(custom);
						return new PlacementEffect((ObstacleKind)((int?)jo["kind"] ?? 0));
					}
				case "zone":
					{
						ZoneEffect z = new ZoneEffect((float?)jo["radius"] ?? 0f, (int?)jo["dpt"] ?? 0);
						z.StatusId = (string)jo["statusId"] ?? string.Empty;
						z.StatusTicks = (int?)jo["statusTicks"] ?? 0;
						z.StatusStacks = (int?)jo["statusStacks"] ?? 1;
						z.AffectZombies = (bool?)jo["zombies"] ?? true;
						z.AffectPlants = (bool?)jo["plants"] ?? false;
						z.IncludeProjectiles = (bool?)jo["projectiles"] ?? false;
						z.IncludeCoins = (bool?)jo["coins"] ?? false;
						z.IncludeGridItems = (bool?)jo["gridItems"] ?? false;
						return z;
					}
				case "spawn":
					{
						SpawnEffect s = new SpawnEffect((string)jo["archetypeId"] ?? string.Empty, (int?)jo["count"] ?? 1);
						s.AtAim = (bool?)jo["atAim"] ?? true; s.Row = (int?)jo["row"] ?? -1; s.PixelXOffset = (int?)jo["pxOffset"] ?? 0;
						return s;
					}
				case "sun_rain":
					{
						SunRainEffect r = new SunRainEffect((string)jo["coinId"] ?? string.Empty, (int?)jo["drops"] ?? 2);
						r.InitialRows = (int?)jo["rows"] ?? -1;
						return r;
					}
				case "vfx":
					return new PlayVfxEffect((string)jo["vfxId"] ?? string.Empty);
				case "chain":
					{
						ChainDamageEffect c = new ChainDamageEffect((int?)jo["jumps"] ?? 3, (float?)jo["radius"] ?? 300f, (int?)jo["dmg"] ?? 32);
						c.StatusId = (string)jo["statusId"] ?? string.Empty; c.StatusTicks = (int?)jo["statusTicks"] ?? 0;
						return c;
					}
				case "absorb":
					{
						AbsorbProjectilesEffect a = new AbsorbProjectilesEffect((string)jo["coinId"] ?? string.Empty, (int?)jo["sunPer"] ?? 15);
						a.FromZombieOnly = (bool?)jo["zombieOnly"] ?? true;
						return a;
					}
				case "collect_coins":
					return new CollectCoinsEffect((int?)jo["bonus"] ?? 0);
				case "purify":
					{
						PurifyObstaclesEffect p = new PurifyObstaclesEffect();
						p.RemoveVanilla = (bool?)jo["vanilla"] ?? true; p.RemoveCustom = (bool?)jo["custom"] ?? true;
						return p;
					}
				case "curse":
					{
						CurseEffect c = new CurseEffect();
						c.StatusId = (string)jo["statusId"] ?? "cursed"; c.StatusTicks = (int?)jo["statusTicks"] ?? 220;
						c.Amplify = (float?)jo["amplify"] ?? 0.25f; c.ReflectRatio = (float?)jo["reflectRatio"] ?? 0.35f; c.ReflectRadius = (float?)jo["reflectRadius"] ?? 260f;
						return c;
					}
				case "graph":
					{
						JToken g = jo["graph"];
						if (g == null) return null;
						return new GraphEffect(EffectGraph.FromJson(g), (bool?)jo["triggerMode"] ?? false);
					}
				default:
					return null;
			}
		}
	}
}
