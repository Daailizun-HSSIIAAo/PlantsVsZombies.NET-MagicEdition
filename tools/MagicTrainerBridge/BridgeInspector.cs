using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Lawn;
using Lawn.Modding;
using MagicEdition.Gameplay;
using MagicEdition.Spells;

namespace MagicTrainerBridge
{
	/// <summary>桥接端对象快照/操作实现。全部在游戏主线程调用。</summary>
	internal static class BridgeInspector
	{
		private const BindingFlags AllInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
		private static readonly Dictionary<string, WeakReference> sHandles = new Dictionary<string, WeakReference>(StringComparer.Ordinal);
		private static readonly Assembly sLawnAsm = typeof(ModDebugApi).Assembly;
		private static readonly Type sBoardT = sLawnAsm.GetType("Lawn.Board");
		private static readonly Type sSeedT = sLawnAsm.GetType("Lawn.SeedType");
		private static readonly Type sZombieTypeT = sLawnAsm.GetType("Lawn.ZombieType");
		private static readonly Type sProjectileTypeT = sLawnAsm.GetType("Lawn.ProjectileType");
		private static readonly Type sCoinTypeT = sLawnAsm.GetType("Lawn.CoinType");
		private static readonly Type sGridItemTypeT = sLawnAsm.GetType("Lawn.GridItemType");
		private static readonly Type sHelmTypeT = sLawnAsm.GetType("Lawn.HelmType");
		private static readonly Type sArmorSlotT = typeof(ModArmorSlot);

		private static object Get(object obj, string name)
		{
			if (obj == null) return null;
			FieldInfo f = obj.GetType().GetField(name, AllInst);
			if (f != null) { try { return f.GetValue(obj); } catch { return null; } }
			PropertyInfo p = obj.GetType().GetProperty(name, AllInst);
			if (p != null) { try { return p.GetValue(obj); } catch { return null; } }
			return null;
		}

		private static bool Set(object obj, string name, object value)
		{
			if (obj == null) return false;
			FieldInfo f = obj.GetType().GetField(name, AllInst);
			if (f == null) return false;
			try
			{
				object v = value;
				if (value != null && f.FieldType != value.GetType())
				{
					if (f.FieldType.IsEnum) v = Enum.ToObject(f.FieldType, Convert.ToInt32(value));
					else v = Convert.ChangeType(value, f.FieldType, CultureInfo.InvariantCulture);
				}
				f.SetValue(obj, v);
				return true;
			}
			catch { return false; }
		}

		private static int I(object o, string name, int fallback = 0)
		{
			object v = Get(o, name);
			try { return v == null ? fallback : Convert.ToInt32(v); } catch { return fallback; }
		}

		private static float F(object o, string name, float fallback = 0f)
		{
			object v = Get(o, name);
			try { return v == null ? fallback : Convert.ToSingle(v); } catch { return fallback; }
		}

		private static bool B(object o, string name, bool fallback = false)
		{
			object v = Get(o, name);
			try { return v == null ? fallback : Convert.ToBoolean(v); } catch { return fallback; }
		}

		private static string EnumName(object val, Type enumT)
		{
			if (val == null) return string.Empty;
			try { return Enum.GetName(enumT ?? val.GetType(), val) ?? Convert.ToInt32(val).ToString(); } catch { return Convert.ToString(val) ?? string.Empty; }
		}

		private static object EnumValue(Type enumT, int value) { return enumT != null ? Enum.ToObject(enumT, value) : value; }

		private static string RawKey(string kind, object raw)
		{
			int sid = 0;
			try { sid = ModSaveApi.GetEntitySaveId(raw); } catch { sid = 0; }
			string id = sid > 0 ? sid.ToString(CultureInfo.InvariantCulture) : "h" + RuntimeHelpers.GetHashCode(raw).ToString("x8");
			return kind + ":" + id;
		}

		private static string Register(string kind, object raw)
		{
			if (raw == null) return string.Empty;
			string key = RawKey(kind, raw);
			sHandles[key] = new WeakReference(raw);
			return key;
		}

		private static object Resolve(string handle, out string kind)
		{
			kind = string.Empty;
			if (string.IsNullOrEmpty(handle)) return null;
			int k = handle.IndexOf(':');
			if (k <= 0) return null;
			kind = handle.Substring(0, k);
			WeakReference wr;
			if (!sHandles.TryGetValue(handle, out wr) || wr == null) return null;
			return wr.Target;
		}

		private static string KindFilter(string handle)
		{
			if (string.IsNullOrEmpty(handle)) return string.Empty;
			int k = handle.IndexOf(':');
			return k > 0 ? handle.Substring(0, k) : string.Empty;
		}

		// ===================== 目录 =====================
		public static string Catalog(JsonObject req)
		{
			JsonObject res = new JsonObject { ["ok"] = true };
			JsonArray plants = new JsonArray();
			if (sSeedT != null)
			{
				foreach (object val in Enum.GetValues(sSeedT))
				{
					int id = Convert.ToInt32(val);
					string name = Enum.GetName(sSeedT, val);
					if (id <= 0 || name == "SEED_NONE" || name == "NUM_SEEDS_IN_CHOOSER" || name == "SEED_LAST_PLANT" || name == "SEED_UMBRELLA#" || name.StartsWith("SEED_INVALID")) continue;
					plants.Add(new JsonObject { ["key"] = name, ["id"] = id, ["label"] = name + " (#" + id + ")" });
				}
				foreach (ModPlantDefinition d in ModContentRegistry.GetAllPlantDefinitions())
				{
					int id = ModContentRegistry.GetPlantSeedTypeById(d.Id);
					if (id < 0) id = ModContentRegistry.GetPlantSeedTypeById(d.NamespacedId);
					plants.Add(new JsonObject { ["key"] = d.NamespacedId, ["id"] = id, ["label"] = "[MOD] " + d.Name + " / " + d.NamespacedId + " (#" + id + ")" });
				}
			}
			res["plants"] = plants;
			JsonArray zombies = new JsonArray();
			if (sZombieTypeT != null)
			{
				foreach (object val in Enum.GetValues(sZombieTypeT))
				{
					int id = Convert.ToInt32(val); string name = Enum.GetName(sZombieTypeT, val);
					if (id < 0 || name == "ZOMBIE_INVALID" || name == "ZOMBIE_CACHED_POLEVAULTER_WITH_POLE") continue;
					zombies.Add(new JsonObject { ["key"] = "vanilla:" + name, ["id"] = id, ["label"] = "[原版] " + name + " (#" + id + ")", ["mode"] = "vanilla" });
				}
			}
			foreach (ModZombieArchetypeDefinition d in ModContentRegistry.GetAllZombieDefinitions())
			{
				int id = ModContentRegistry.GetZombieArchetypeId(d.Id);
				zombies.Add(new JsonObject { ["key"] = "arch:" + d.NamespacedId, ["id"] = id, ["label"] = "[MOD/精英] " + d.Name + " / " + d.NamespacedId + " (#" + id + ")", ["mode"] = "archetype" });
			}
			res["zombies"] = zombies;
			JsonArray projectiles = new JsonArray();
			if (sProjectileTypeT != null)
			{
				foreach (object val in Enum.GetValues(sProjectileTypeT))
				{
					int id = Convert.ToInt32(val); string name = Enum.GetName(sProjectileTypeT, val);
					if (name.StartsWith("NUM_PROJECTILES")) continue;
					projectiles.Add(new JsonObject { ["key"] = name, ["id"] = id, ["label"] = "[原版] " + name + " (#" + id + ")" });
				}
			}
			foreach (ModProjectileDefinition d in ModContentRegistry.GetAllProjectileDefinitions())
			{
				int id = ModContentRegistry.GetProjectileTypeById(d.Id);
				projectiles.Add(new JsonObject { ["key"] = d.NamespacedId, ["id"] = id, ["label"] = "[MOD] " + d.Name + " / " + d.NamespacedId + " (#" + id + ")" });
			}
			res["projectiles"] = projectiles;
			JsonArray coins = new JsonArray();
			if (sCoinTypeT != null) foreach (string n in Enum.GetNames(sCoinTypeT)) if (n != "COIN_NONE") coins.Add(new JsonObject { ["key"] = n, ["label"] = "[原版] " + n });
			foreach (string id in ModCoinApi.GetCoinIds()) coins.Add(new JsonObject { ["key"] = id, ["label"] = "[MOD] " + id });
			res["coins"] = coins;
			JsonArray grids = new JsonArray();
			if (sGridItemTypeT != null) foreach (string n in Enum.GetNames(sGridItemTypeT)) if (n != "GRIDITEM_NONE") grids.Add(new JsonObject { ["key"] = n, ["label"] = "[原版] " + n + ((n == "GRIDITEM_GRAVESTONE" || n == "GRIDITEM_LADDER" || n == "GRIDITEM_CRATER") ? "" : "（仅监视，当前放置仅支持墓碑/梯子/坑洞）") });
			foreach (string id in ModGridItemApi.GetGridItemIds()) grids.Add(new JsonObject { ["key"] = id, ["label"] = "[MOD] " + id });
			res["gridItems"] = grids;
			JsonArray spells = new JsonArray();
			foreach (SpellDefinition d in MagicSpellCatalog.All().OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
				spells.Add(new JsonObject { ["key"] = d.Id, ["label"] = d.Name + " / " + d.Id, ["school"] = d.SchoolId, ["power"] = Json.ToNode(d.Power), ["weight"] = Json.ToNode(d.Weight), ["usableBy"] = d.UsableBy.ToString(), ["activation"] = d.Activation.ToString() });
			res["spells"] = spells;
			return res.ToJsonString();
		}

		private static JsonArray BindingArray(object board, object raw)
		{
			JsonArray arr = new JsonArray();
			try
			{
				foreach (SpellBindings.SpellBindingDetail d in SpellBindings.GetBindingDetails(board))
				{
					object targetRaw = d.RawTarget;
					if (!ReferenceEquals(targetRaw, raw)) continue;
					SpellBindingOptions o = d.Options;
					arr.Add(new JsonObject { ["id"] = d.Id, ["spellId"] = d.Spell != null ? d.Spell.Id : "", ["name"] = d.Spell != null ? d.Spell.Name : "", ["triggers"] = o != null ? o.Triggers.ToString() : "", ["interval"] = o != null ? o.IntervalTicks : 0, ["remain"] = 0, ["casts"] = 0, ["owner"] = d.Spell != null ? d.Spell.OwnerId : "", ["source"] = "binding" });
				}
			}
			catch { }
			return arr;
		}

		private static JsonArray HeldArray(object board, object rawZombie)
		{
			JsonArray arr = new JsonArray();
			try
			{
				foreach (SpellDefinition s in ZombieSpellRollModule.GetHeldSpells(board, rawZombie))
					arr.Add(new JsonObject { ["spellId"] = s.Id, ["name"] = s.Name });
			}
			catch { }
			return arr;
		}

		private static JsonArray StrArray(string[] values)
		{
			JsonArray a = new JsonArray();
			if (values != null) foreach (string s in values) a.Add(s);
			return a;
		}

		private static string ContentIdPlant(object raw)
		{
			try { int id = I(raw, "mSeedType", -1); if (!ModContentRegistry.IsCustomPlant(id)) return string.Empty; ModPlantDefinition pd = ModContentRegistry.GetPlantDefinition(id); return pd != null ? pd.NamespacedId : string.Empty; } catch { return string.Empty; }
		}

		private static string TypeName(Type enumT, object val)
		{
			string n = EnumName(val, enumT);
			return string.IsNullOrEmpty(n) ? Convert.ToString(val) ?? "" : n;
		}

		public static JsonObject Snapshot(JsonObject req)
		{
			JsonObject res = new JsonObject { ["ok"] = true, ["pid"] = Environment.ProcessId };
			object board = ModDebugApi.CurrentBoard;
			if (board == null) { res["attached"] = false; res["message"] = "当前没有棋盘（主菜单/未进入关卡）"; return res; }
			res["attached"] = true;
			JsonObject b = new JsonObject
			{
				["sun"] = ModDebugApi.GetSun(board), ["coins"] = ModDebugApi.GetCoins(), ["level"] = ModSceneQuery.Level(board), ["wave"] = ModSceneQuery.Wave(board),
				["gameMode"] = ModSceneQuery.GameMode(board), ["rows"] = ModNativeWorldApi.GetGridRows(board), ["columns"] = ModNativeWorldApi.GetGridColumns(board),
				["speed"] = ModDebugApi.SpeedMultiplier, ["preventPause"] = ModDebugApi.PreventPause
			};
			try { ModNativeWorldApi.GetFieldBounds(board, out int left, out int top, out int right, out int bottom); b["fieldLeft"] = left; b["fieldTop"] = top; b["fieldRight"] = right; b["fieldBottom"] = bottom; } catch { }
			res["board"] = b;
			JsonArray plants = new JsonArray(), zombies = new JsonArray(), projectiles = new JsonArray(), coins = new JsonArray(), grids = new JsonArray(), bindings = new JsonArray();
			try { foreach (SpellBindings.SpellBindingDetail d in SpellBindings.GetBindingDetails(board)) bindings.Add(new JsonObject { ["id"] = d.Id, ["spellId"] = d.Spell != null ? d.Spell.Id : "", ["name"] = d.Spell != null ? d.Spell.Name : "", ["triggers"] = d.Options != null ? d.Options.Triggers.ToString() : "", ["interval"] = d.Options != null ? d.Options.IntervalTicks : 0, ["owner"] = d.Spell != null ? d.Spell.OwnerId : "" }); } catch { }
			res["allBindings"] = bindings;
			foreach (ModPlantView v in ModSceneApi.GetPlants(board, true))
			{
				object r = v.Plant; if (r == null) continue;
				string seedName = TypeName(sSeedT, Get(r, "mSeedType"));
				string content = ContentIdPlant(r);
				plants.Add(new JsonObject
				{
					["handle"] = Register("p", r), ["typeId"] = I(r, "mSeedType"), ["typeName"] = content.Length > 0 ? content : seedName, ["category"] = content.Length > 0 ? "MOD" : "原版",
					["row"] = I(r, "mRow"), ["col"] = I(r, "mPlantCol"), ["x"] = I(r, "mX"), ["y"] = I(r, "mY"), ["width"] = I(r, "mWidth"), ["height"] = I(r, "mHeight"),
					["health"] = I(r, "mPlantHealth"), ["maxHealth"] = I(r, "mPlantMaxHealth"), ["alive"] = !B(r, "mDead"), ["charmed"] = B(r, "mMindControlled"), ["asleep"] = B(r, "mIsAsleep"),
					["dead"] = B(r, "mDead"), ["form"] = I(r, "mModFormIndex"), ["shooting"] = I(r, "mShootingCounter"), ["launchCounter"] = I(r, "mLaunchCounter"), ["invulnerable"] = I(r, "mPlantHealth") > 0 && I(r, "mPlantHealth") > I(r, "mPlantMaxHealth"),
					["statuses"] = StrArray(ModStatusRegistry.GetActiveStatusIds(r)), ["bindings"] = BindingArray(board, r)
				});
			}
			foreach (ModZombieView v in ModSceneApi.GetZombies(board, true))
			{
				object r = v.Zombie; if (r == null) continue;
				string archId = string.Empty; string archName = string.Empty;
				try { if (v.ArchetypeId > 0) { ModZombieArchetypeDefinition ad = ModContentRegistry.GetZombieArchetype(v.ArchetypeId); if (ad != null) { archName = ad.Name; archId = ad.NamespacedId; } } } catch { }
				ModArmorInfo helmObj = null; object armorHead = null;
				try { helmObj = ModArmorApi.GetArmor(r, ModArmorSlot.Head); } catch { }
				zombies.Add(new JsonObject
				{
					["handle"] = Register("z", r), ["typeId"] = I(r, "mZombieType"), ["typeName"] = archId.Length > 0 ? archId : TypeName(sZombieTypeT, Get(r, "mZombieType")), ["archetypeId"] = v.ArchetypeId, ["archetypeName"] = archName,
					["row"] = I(r, "mRow"), ["x"] = Json.ToNode(F(r, "mPosX")), ["y"] = Json.ToNode(F(r, "mPosY")), ["pixelX"] = I(r, "mX"), ["pixelY"] = I(r, "mY"),
					["health"] = I(r, "mBodyHealth"), ["maxHealth"] = I(r, "mBodyMaxHealth"), ["alive"] = !B(r, "mDead") && !B(r, "mDeadOrDying"), ["dead"] = B(r, "mDead"),
					["velocityX"] = Json.ToNode(F(r, "mVelX")), ["velX"] = Json.ToNode(F(r, "mVelX")), ["chilled"] = I(r, "mChilledCounter"), ["buttered"] = I(r, "mButteredCounter"), ["frozen"] = I(r, "mIceTrapCounter"), ["eating"] = B(r, "mIsEating"), ["mindControlled"] = B(r, "mMindControlled"),
					["helmType"] = TypeName(sHelmTypeT, Get(r, "mHelmType")), ["helmHealth"] = I(r, "mHelmHealth"), ["helmMaxHealth"] = I(r, "mHelmMaxHealth"), ["hasHelm"] = B(r, "mHasHelm"),
					["armorHeadName"] = armorHead != null ? Convert.ToString(Get(armorHead, "ArmorId") ?? Get(armorHead, "ArmorDefinitionId") ?? "") : "", ["armorHeadHealth"] = helmObj == null ? -1 : GetArmorHealth(r, ModArmorSlot.Head), ["armorHeadMax"] = helmObj == null ? 0 : GetArmorMaxHealth(r, ModArmorSlot.Head),
					["statuses"] = StrArray(ModStatusRegistry.GetActiveStatusIds(r)), ["bindings"] = BindingArray(board, r), ["heldSpells"] = HeldArray(board, r)
				});
			}
			foreach (ModProjectileView v in ModSceneApi.GetProjectiles(board, true))
			{
				object r = v.Projectile; if (r == null) continue;
				int pt = I(r, "mProjectileType", -1); string ci = ""; string nm = TypeName(sProjectileTypeT, Get(r, "mProjectileType"));
				try { if (ModContentRegistry.IsCustomProjectile(pt)) { ModProjectileDefinition pd = ModContentRegistry.GetProjectileDefinition(pt); if (pd != null) { ci = pd.NamespacedId; nm = pd.Name; } } } catch { }
				projectiles.Add(new JsonObject
				{
					["handle"] = Register("j", r), ["typeId"] = pt, ["typeName"] = ci.Length > 0 ? ci + " / " + nm : nm, ["row"] = I(r, "mRow"), ["x"] = Json.ToNode(F(r, "mPosX")), ["y"] = Json.ToNode(F(r, "mPosY")), ["z"] = Json.ToNode(F(r, "mPosZ")),
					["velocityX"] = Json.ToNode(F(r, "mVelX")), ["velocityY"] = Json.ToNode(F(r, "mVelY")), ["velocityZ"] = Json.ToNode(F(r, "mVelZ")), ["motion"] = TypeName(sLawnAsm.GetType("Lawn.ProjectileMotion"), Get(r, "mMotionType")),
					["age"] = I(r, "mProjectileAge"), ["damageFlags"] = I(r, "mDamageRangeFlags"), ["fromCharmed"] = B(r, "mFromCharmedPlant"), ["dead"] = B(r, "mDead"), ["charmedEffect"] = I(r, "mCharmedEffect")
				});
			}
			IList nativeCoins = Get(board, "mCoins") as IList;
			if (nativeCoins != null) foreach (object r in nativeCoins)
			{
				if (r == null || B(r, "mDead")) continue;
				coins.Add(new JsonObject { ["handle"] = Register("c", r), ["typeId"] = I(r, "mType"), ["typeName"] = TypeName(sCoinTypeT, Get(r, "mType")), ["category"] = "原版", ["x"] = Json.ToNode(F(r, "mPosX")), ["y"] = Json.ToNode(F(r, "mPosY")), ["velocityX"] = Json.ToNode(F(r, "mVelX")), ["velocityY"] = Json.ToNode(F(r, "mVelY")), ["age"] = I(r, "mCoinAge"), ["collecting"] = B(r, "mIsBeingCollected"), ["value"] = CoinValue(TypeName(sCoinTypeT, Get(r, "mType"))) });
			}
			IList customCoins = Get(board, "mModCoins") as IList;
			if (customCoins != null) foreach (object r in customCoins)
			{
				if (r == null || B(r, "IsDead")) continue;
				string cid = ""; try { cid = Convert.ToString(r.GetType().GetProperty("DefinitionId", AllInst)?.GetValue(r)) ?? ""; } catch { }
				coins.Add(new JsonObject { ["handle"] = Register("c", r), ["typeId"] = -1, ["typeName"] = cid, ["category"] = "MOD", ["x"] = Json.ToNode(F(r, "X")), ["y"] = Json.ToNode(F(r, "Y")), ["velocityX"] = Json.ToNode(F(r, "VelocityX")), ["velocityY"] = Json.ToNode(F(r, "VelocityY")), ["age"] = I(r, "Age") });
			}
			IList nativeGrids = Get(board, "mGridItems") as IList;
			if (nativeGrids != null) foreach (object r in nativeGrids)
			{
				if (r == null || B(r, "mDead")) continue;
				grids.Add(new JsonObject { ["handle"] = Register("g", r), ["typeId"] = I(r, "mGridItemType"), ["typeName"] = TypeName(sGridItemTypeT, Get(r, "mGridItemType")), ["category"] = "原版", ["row"] = I(r, "mGridY"), ["col"] = I(r, "mGridX"), ["x"] = Json.ToNode(F(r, "mPosX")), ["y"] = Json.ToNode(F(r, "mPosY")), ["counter"] = I(r, "mGridItemCounter"), ["state"] = I(r, "mGridItemState"), ["transparent"] = I(r, "mTransparentCounter") });
			}
			foreach (ModGridItem r in ModGridItemApi.GetAll(board))
			{
				if (r == null || r.IsDead) continue;
				grids.Add(new JsonObject { ["handle"] = Register("g", r), ["typeId"] = -1, ["typeName"] = r.DefinitionId, ["category"] = "MOD", ["row"] = r.GridY, ["col"] = r.GridX, ["x"] = Json.ToNode(r.X), ["y"] = Json.ToNode(r.Y), ["width"] = r.Width, ["height"] = r.Height, ["counter"] = r.Timer, ["timer2"] = r.Timer2, ["age"] = r.Age });
			}
			res["plants"] = plants; res["zombies"] = zombies; res["projectiles"] = projectiles; res["coins"] = coins; res["gridItems"] = grids;
			res["counts"] = new JsonObject { ["plants"] = plants.Count, ["zombies"] = zombies.Count, ["projectiles"] = projectiles.Count, ["coins"] = coins.Count, ["gridItems"] = grids.Count, ["bindings"] = bindings.Count };
			return res;
		}

		private static int GetArmorHealth(object z, ModArmorSlot slot) { try { return ModArmorApi.GetArmorHealth(z, slot); } catch { return -1; } }
		private static int GetArmorMaxHealth(object z, ModArmorSlot slot)
		{
			try
			{
				object info = ModArmorApi.GetArmor(z, slot);
				if (info == null) return 0;
				object v = Get(info, "MaxHealth"); if (v == null) v = Get(info, "mMaxHealth");
				return v != null ? Convert.ToInt32(v) : 0;
			}
			catch { return 0; }
		}

		private static int CoinValue(string type)
		{
			switch (type)
			{
				case "COIN_SUN": return 25; case "COIN_SMALLSUN": return 15; case "COIN_LARGESUN": return 50;
				case "COIN_SILVER": return 10; case "COIN_GOLD": return 50; case "COIN_DIAMOND": return 1000; default: return 0;
			}
		}

		// ===================== 坐标拾取 =====================
		public static JsonObject DescribePoint(JsonObject req)
		{
			object board = ModDebugApi.CurrentBoard;
			if (board == null) return Fail("当前没有棋盘");
			int rawX = Json.Int(req, "clientX", 0), rawY = Json.Int(req, "clientY", 0);
			// GetCursorPos/ScreenToClient 得到的是窗口实际客户区物理像素；游戏内部棋盘/鼠标使用 800×480 逻辑虚拟屏。
			// 外置程序同时上报 GetClientRect 的客户区宽高，这里按比例映射到逻辑坐标，兼容窗口任意缩放与高 DPI。
			int viewW = 800, viewH = 480;
			try { object app = Get(board, "mApp"); int aw = I(app, "mWidth", 800), ah = I(app, "mHeight", 480); if (aw > 0) viewW = aw; if (ah > 0) viewH = ah; } catch { }
			int physicalW = Json.Int(req, "clientWidth", viewW), physicalH = Json.Int(req, "clientHeight", viewH);
			if (physicalW <= 0) physicalW = viewW;
			if (physicalH <= 0) physicalH = viewH;
			int cx = (int)Math.Round(rawX * (double)viewW / physicalW);
			int cy = (int)Math.Round(rawY * (double)viewH / physicalH);
			int row, col;
			bool picked = ModNativeWorldApi.TryPickCell(board, cx, cy, out row, out col);
			int rows = ModNativeWorldApi.GetGridRows(board), cols = ModNativeWorldApi.GetGridColumns(board);
			bool inside = picked && row >= 0 && row < rows && col >= 0 && col < cols && ModNativeWorldApi.IsCellInBounds(board, row, col);
			int px = ModNativeWorldApi.GridToPixelX(board, Math.Max(0, Math.Min(Math.Max(0, cols - 1), col)), Math.Max(0, Math.Min(Math.Max(0, rows - 1), row)));
			int py = ModNativeWorldApi.GridToPixelY(board, Math.Max(0, Math.Min(Math.Max(0, cols - 1), col)), Math.Max(0, Math.Min(Math.Max(0, rows - 1), row)));
			float dx = cx, dy = cy;
			try { dx = ModNativeWorldApi.ScreenToDesignX(board, cx); dy = ModNativeWorldApi.ScreenToDesignY(board, cy); } catch { }
			return new JsonObject { ["ok"] = true, ["inside"] = inside, ["row"] = row, ["col"] = col, ["pixelX"] = px, ["pixelY"] = py, ["designX"] = Json.ToNode(dx), ["designY"] = Json.ToNode(dy), ["rows"] = rows, ["columns"] = cols, ["clientX"] = rawX, ["clientY"] = rawY, ["logicalX"] = cx, ["logicalY"] = cy, ["viewWidth"] = viewW, ["viewHeight"] = viewH, ["physicalWidth"] = physicalW, ["physicalHeight"] = physicalH };
		}

		private static JsonObject Fail(string msg, string handle = null) { return new JsonObject { ["ok"] = false, ["error"] = msg, ["handle"] = handle }; }

		// ===================== 放置 =====================
		private static object BoardMethod(object board, string name, params object[] args)
		{
			MethodInfo m = sBoardT.GetMethods(AllInst).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length);
			if (m == null) throw new MissingMethodException("Board." + name);
			return m.Invoke(board, args);
		}

		private static bool TryResolvePlantType(string type, out int seedId, out object seedEnumVal)
		{
			seedId = -1; seedEnumVal = null;
			if (string.IsNullOrWhiteSpace(type)) return false;
			if (Enum.TryParse(type.StartsWith("SEED_") ? type : type, true, out SeedType st)) seedId = (int)st;
			else if (!int.TryParse(type, out seedId)) { seedId = ModContentRegistry.GetPlantSeedTypeById(type); if (seedId < 0) seedId = ModContentRegistry.GetPlantSeedTypeById("magic_edition:" + type); }
			if (seedId <= 0) return false;
			seedEnumVal = Enum.ToObject(sSeedT, seedId);
			return true;
		}

		private static bool TryResolveProjectileType(string type, out int pid)
		{
			pid = -1;
			if (string.IsNullOrWhiteSpace(type)) return false;
			if (Enum.TryParse(type, true, out ProjectileType pt)) { pid = (int)pt; return pid >= 0; }
			if (int.TryParse(type, out pid)) return pid >= 0;
			pid = ModContentRegistry.GetProjectileTypeById(type); if (pid < 0) pid = ModContentRegistry.GetProjectileTypeById("magic_edition:" + type);
			return pid >= 0;
		}

		public static JsonObject Place(JsonObject req)
		{
			object board = ModDebugApi.CurrentBoard;
			if (board == null) return Fail("当前没有棋盘");
			string kind = Json.Str(req, "kind", "").ToLowerInvariant();
			string type = Json.Str(req, "type", "");
			int row = Json.Int(req, "row", -1), col = Json.Int(req, "col", -1);
			bool useXY = Json.Bool(req, "useXY", false);
			float x = Json.Float(req, "x", float.NaN), y = Json.Float(req, "y", float.NaN);
			int rows = ModNativeWorldApi.GetGridRows(board), cols = ModNativeWorldApi.GetGridColumns(board);
			try
			{
				if (kind == "plant")
				{
					if (!TryResolvePlantType(type, out int seedId, out object seedVal)) return Fail("未知植物类型: " + type);
					if (useXY && !float.IsNaN(x) && !float.IsNaN(y)) { col = ModNativeWorldApi.DesignPixelToGridX(board, x, y); row = ModNativeWorldApi.DesignPixelToGridY(board, x, y); }
					if (row < 0 || row >= rows || col < 0 || col >= cols) return Fail("植物行列超出棋盘: " + col + "," + row);
					object none = Enum.ToObject(sSeedT, 0);
					object p = BoardMethod(board, "AddPlant", col, row, seedVal, none, -1);
					if (p == null) return Fail("AddPlant 返回空（该格可能不可种或被占用）");
					if (useXY && !float.IsNaN(x) && !float.IsNaN(y)) { Set(p, "mX", (int)Math.Round(x)); Set(p, "mY", (int)Math.Round(y)); }
					return new JsonObject { ["ok"] = true, ["handle"] = Register("p", p), ["message"] = "植物已放置" };
				}
				if (kind == "zombie")
				{
					string mode = Json.Str(req, "mode", "");
					if (row < 0 || row >= rows) return Fail("僵尸行超出棋盘: " + row);
					int px;
					if (useXY && !float.IsNaN(x)) px = (int)Math.Round(x);
					else { if (col < 0 || col >= cols) return Fail("僵尸需指定有效列/坐标"); px = ModNativeWorldApi.GridToPixelX(board, col, row); }
					object z;
					bool arch = mode == "archetype" || type.StartsWith("arch:") || type.IndexOf("magic_edition:") >= 0 || (!Enum.TryParse(type.StartsWith("vanilla:") ? type.Substring(8) : type, true, out ZombieType _) && !int.TryParse(type, out _));
					if (arch)
					{
						string id = type.StartsWith("arch:") ? type.Substring(5) : type;
						int aid = ModContentRegistry.GetZombieArchetypeId(id);
						if (aid <= 0) return Fail("未知僵尸原型: " + type);
						// 宿主通用 API 内部按所选原型构造单项原生精英抽怪表并一步生成，不会被默认精英池随机替换。
						z = ModVanillaZombieSummonApi.SpawnEliteArchetypeAt(board, row, px, aid);
					}
					else
					{
						string vt = type.StartsWith("vanilla:") ? type.Substring(8) : type;
						ZombieType zt; if (!Enum.TryParse(vt, true, out zt)) { int zi; if (!int.TryParse(vt, out zi)) return Fail("未知僵尸类型: " + type); zt = (ZombieType)zi; }
						z = ModContentRegistry.SpawnVanillaZombieAt(board, row, px, (int)zt, ModZombieElitePolicy.MustNotBeElite);
					}
					if (z == null) return Fail("生成僵尸返回空");
					if (useXY && !float.IsNaN(y)) { Set(z, "mPosY", y); Set(z, "mY", (int)Math.Round(y)); }
					return new JsonObject { ["ok"] = true, ["handle"] = Register("z", z), ["message"] = "僵尸已生成" };
				}
				if (kind == "projectile")
				{
					if (!TryResolveProjectileType(type, out int pid)) return Fail("未知子弹类型: " + type);
					if (row < 0 || row >= rows) return Fail("子弹行超出棋盘: " + row);
					int bx, by;
					if (useXY && !float.IsNaN(x) && !float.IsNaN(y)) { bx = (int)Math.Round(x); by = (int)Math.Round(y); }
					else if (col >= 0 && col < cols) { bx = ModNativeWorldApi.GridToPixelX(board, col, row) + 20; by = ModNativeWorldApi.GridToPixelY(board, col, row) + 35; }
					else return Fail("子弹需指定格子或坐标");
					object proj = BoardMethod(board, "AddProjectile", bx, by, 3000000 + row * 10000 + 500, row, Enum.ToObject(sProjectileTypeT, pid));
					if (proj == null) return Fail("AddProjectile 返回空（可能无效弹种或触发被取消）");
					if (Json.Has(req, "vx")) Set(proj, "mVelX", Json.Float(req, "vx", 0f));
					if (Json.Has(req, "vy")) Set(proj, "mVelY", Json.Float(req, "vy", 0f));
					if (Json.Has(req, "vz")) Set(proj, "mVelZ", Json.Float(req, "vz", 0f));
					if (Json.Bool(req, "hostileVisual", false)) Set(proj, "mFromCharmedPlant", true);
					return new JsonObject { ["ok"] = true, ["handle"] = Register("j", proj), ["message"] = "子弹已生成", ["x"] = bx, ["y"] = by };
				}
				if (kind == "coin")
				{
					if (useXY && !float.IsNaN(x) && !float.IsNaN(y) && (row < 0 || col < 0)) { col = ModNativeWorldApi.DesignPixelToGridX(board, x, y); row = ModNativeWorldApi.DesignPixelToGridY(board, x, y); }
					if (row < 0 || row >= rows) row = 0;
					float sx = !float.IsNaN(x) ? x : (col >= 0 && col < cols ? ModNativeWorldApi.GridToPixelX(board, col, row) + 20 : 400f);
					float sy = !float.IsNaN(y) ? y : (col >= 0 && col < cols ? ModNativeWorldApi.GridToPixelY(board, col, row) : 200f);
					if (Enum.TryParse(type, true, out CoinType ct))
					{
						object motion = Enum.Parse(sLawnAsm.GetType("Lawn.CoinMotion"), "COIN_MOTION_COIN");
						object coin = BoardMethod(board, "AddCoin", (int)Math.Round(sx), (int)Math.Round(sy), ct, motion);
						if (coin == null) return Fail("AddCoin 返回空");
						return new JsonObject { ["ok"] = true, ["handle"] = Register("c", coin), ["message"] = "原版金币/阳光已生成" };
					}
					ModCoin custom = ModCoinApi.Spawn(board, type, sx, sy, Json.Float(req, "vx", 0f), Json.Float(req, "vy", 0f));
					if (custom == null) return Fail("未知金币/物品类型: " + type);
					return new JsonObject { ["ok"] = true, ["handle"] = Register("c", custom), ["message"] = "MOD 金币物品已生成" };
				}
				if (kind == "grid" || kind == "griditem")
				{
					if (row < 0 || row >= rows || col < 0 || col >= cols) return Fail("格子物品行列超出棋盘");
					object gi = null;
					if (type == "GRIDITEM_GRAVESTONE" || type == "墓碑") gi = BoardMethod(board, "AddAGraveStone", col, row);
					else if (type == "GRIDITEM_LADDER" || type == "梯子") gi = BoardMethod(board, "AddALadder", col, row);
					else if (type == "GRIDITEM_CRATER" || type == "坑洞") gi = BoardMethod(board, "AddACrater", col, row);
					if (gi != null) return new JsonObject { ["ok"] = true, ["handle"] = Register("g", gi), ["message"] = "原版格子物品已放置" };
					ModGridItem custom = ModGridItemApi.Spawn(board, type, col, row);
					if (custom == null) return Fail("未知或当前不支持放置的格子物品: " + type);
					return new JsonObject { ["ok"] = true, ["handle"] = Register("g", custom), ["message"] = "MOD 格子物品已放置" };
				}
				return Fail("未知放置类别: " + kind);
			}
			catch (Exception ex) { return Fail(ex.GetType().Name + ": " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message)); }
		}

		// ===================== 修改 =====================
		public static JsonObject Modify(JsonObject req)
		{
			string handle = Json.Str(req, "handle", "");
			object raw = Resolve(handle, out string kind);
			if (raw == null) return Fail("对象不存在或已被移除: " + handle);
			JsonObject fields = Json.Obj(req, "fields") ?? new JsonObject();
			int changed = 0; JsonArray failed = new JsonArray();
			if (kind == "p")
			{
				foreach (KeyValuePair<string, JsonNode> kv in fields)
				{
					string k = kv.Key; bool ok = false;
					switch (k)
					{
						case "health": ok = Set(raw, "mPlantHealth", Json.Int(fields, k)); break;
						case "maxHealth": ok = Set(raw, "mPlantMaxHealth", Math.Max(1, Json.Int(fields, k))); break;
						case "row": ok = Set(raw, "mRow", Json.Int(fields, k)); break;
						case "col": ok = Set(raw, "mPlantCol", Json.Int(fields, k)); break;
						case "x": ok = Set(raw, "mX", Json.Int(fields, k)); break;
						case "y": ok = Set(raw, "mY", Json.Int(fields, k)); break;
						case "asleep": ok = Set(raw, "mIsAsleep", Json.Bool(fields, k)); break;
						case "charmed": { bool c = Json.Bool(fields, k); ok = c ? ModPlantCharmApi.Charm(raw) : ModPlantCharmApi.Restore(raw); break; }
						case "form": ok = Set(raw, "mModFormIndex", Json.Int(fields, k)); break;
						case "launchCounter": ok = Set(raw, "mLaunchCounter", Json.Int(fields, k)); break;
						default: ok = false; break;
					}
					if (ok) changed++; else failed.Add(k);
				}
			}
			else if (kind == "z")
			{
				foreach (KeyValuePair<string, JsonNode> kv in fields)
				{
					string k = kv.Key; bool ok = false;
					switch (k)
					{
						case "health": ok = Set(raw, "mBodyHealth", Math.Max(1, Json.Int(fields, k))); TryZombieSpeed(raw); break;
						case "maxHealth": ok = Set(raw, "mBodyMaxHealth", Math.Max(1, Json.Int(fields, k))); break;
						case "row": ok = SetZombieRow(raw, Json.Int(fields, k)); break;
						case "x": ok = Set(raw, "mPosX", Json.Float(fields, k)); if (ok) Set(raw, "mX", (int)Math.Round(Json.Float(fields, k))); break;
						case "y": ok = Set(raw, "mPosY", Json.Float(fields, k)); if (ok) Set(raw, "mY", (int)Math.Round(Json.Float(fields, k))); break;
						case "velocityX": ok = Set(raw, "mVelX", Json.Float(fields, k)); TryZombieSpeed(raw); break;
						case "helmHealth": ok = Set(raw, "mHelmHealth", Math.Max(0, Json.Int(fields, k))); break;
						case "helmMaxHealth": ok = Set(raw, "mHelmMaxHealth", Math.Max(0, Json.Int(fields, k))); break;
						case "chilled": ok = Set(raw, "mChilledCounter", Math.Max(0, Json.Int(fields, k))); break;
						case "buttered": ok = Set(raw, "mButteredCounter", Math.Max(0, Json.Int(fields, k))); break;
						case "frozen": ok = Set(raw, "mIceTrapCounter", Math.Max(0, Json.Int(fields, k))); break;
						case "mindControlled": ok = Set(raw, "mMindControlled", Json.Bool(fields, k)); break;
						case "cleanStatuses": { ModStatusRegistry.ClearStatuses(raw); ok = true; break; }
						default: ok = false; break;
					}
					if (ok) changed++; else failed.Add(k);
				}
			}
			else if (kind == "j")
			{
				foreach (KeyValuePair<string, JsonNode> kv in fields)
				{
					string k = kv.Key; bool ok = false;
					switch (k)
					{
						case "x": ok = Set(raw, "mPosX", Json.Float(fields, k)); break;
						case "y": ok = Set(raw, "mPosY", Json.Float(fields, k)); break;
						case "row": ok = Set(raw, "mRow", Json.Int(fields, k)); break;
						case "velocityX": ok = Set(raw, "mVelX", Json.Float(fields, k)); break;
						case "velocityY": ok = Set(raw, "mVelY", Json.Float(fields, k)); break;
						case "velocityZ": ok = Set(raw, "mVelZ", Json.Float(fields, k)); break;
						case "age": ok = Set(raw, "mProjectileAge", Math.Max(0, Json.Int(fields, k))); break;
						case "damageFlags": ok = Set(raw, "mDamageRangeFlags", Json.Int(fields, k)); break;
						case "dead": ok = Set(raw, "mDead", Json.Bool(fields, k)); break;
						default: ok = false; break;
					}
					if (ok) changed++; else failed.Add(k);
				}
			}
			else if (kind == "c")
			{
				foreach (KeyValuePair<string, JsonNode> kv in fields)
				{
					string k = kv.Key; bool ok = false;
					if (raw.GetType().FullName == "Lawn.Coin")
					{
						switch (k) { case "x": ok = Set(raw, "mPosX", Json.Float(fields, k)); break; case "y": ok = Set(raw, "mPosY", Json.Float(fields, k)); break; case "velocityX": ok = Set(raw, "mVelX", Json.Float(fields, k)); break; case "velocityY": ok = Set(raw, "mVelY", Json.Float(fields, k)); break; }
					}
					else
					{
						switch (k) { case "x": ok = Set(raw, "X", Json.Float(fields, k)); break; case "y": ok = Set(raw, "Y", Json.Float(fields, k)); break; default: ok = Set(raw, k, kv.Value.GetValue<object>()); break; }
					}
					if (ok) changed++; else failed.Add(k);
				}
			}
			else if (kind == "g")
			{
				foreach (KeyValuePair<string, JsonNode> kv in fields)
				{
					string k = kv.Key; bool ok = false;
					if (raw is ModGridItem mg)
					{
						if (k == "x") { mg.MoveToPixel(Json.Float(fields, k), mg.Y); ok = true; }
						else if (k == "y") { mg.MoveToPixel(mg.X, Json.Float(fields, k)); ok = true; }
						else if (k == "row" || k == "col") { int rr = k == "row" ? Json.Int(fields, k) : mg.GridY; int cc = k == "col" ? Json.Int(fields, k) : mg.GridX; mg.MoveToCell(cc, rr); ok = true; }
						else if (k == "counter") { mg.Timer = Json.Int(fields, k); ok = true; }
						else if (k == "timer2") { mg.Timer2 = Json.Int(fields, k); ok = true; }
					}
					else
					{
						switch (k) { case "x": ok = Set(raw, "mPosX", Json.Float(fields, k)); break; case "y": ok = Set(raw, "mPosY", Json.Float(fields, k)); break; case "row": ok = Set(raw, "mGridY", Json.Int(fields, k)); break; case "col": ok = Set(raw, "mGridX", Json.Int(fields, k)); break; case "counter": ok = Set(raw, "mGridItemCounter", Json.Int(fields, k)); break; case "transparent": ok = Set(raw, "mTransparentCounter", Json.Int(fields, k)); break; case "state": ok = Set(raw, "mGridItemState", Json.Int(fields, k)); break; }
					}
					if (ok) changed++; else failed.Add(k);
				}
			}
			return new JsonObject { ["ok"] = changed > 0 || failed.Count == 0, ["changed"] = changed, ["failed"] = failed, ["message"] = changed > 0 ? "已应用 " + changed + " 项修改" : "没有可应用字段" };
		}

		private static void TryZombieSpeed(object z) { try { z.GetType().GetMethod("UpdateAnimSpeed", AllInst)?.Invoke(z, null); } catch { } }

		private static bool SetZombieRow(object z, int newRow)
		{
			int oldRow = I(z, "mRow", -1);
			MethodInfo setRow = z.GetType().GetMethod("SetRow", AllInst);
			if (setRow != null)
			{
				try { setRow.Invoke(z, new object[] { newRow }); float py = F(z, "mPosY"); Set(z, "mY", (int)Math.Round(py)); return I(z, "mRow", -1) == newRow; } catch { }
			}
			if (!Set(z, "mRow", newRow)) return false;
			try { int pixelY = ModNativeWorldApi.GridToPixelY(ModDebugApi.CurrentBoard, ModNativeWorldApi.DesignPixelToGridX(ModDebugApi.CurrentBoard, F(z, "mPosX"), F(z, "mPosY")), newRow); Set(z, "mPosY", (float)pixelY); Set(z, "mY", pixelY); } catch { }
			return true;
		}

		public static JsonObject Remove(JsonObject req)
		{
			string handle = Json.Str(req, "handle", "");
			object raw = Resolve(handle, out string kind);
			if (raw == null) return Fail("对象不存在或已移除");
			try
			{
				switch (kind)
				{
					case "p": raw.GetType().GetMethod("Die", AllInst)?.Invoke(raw, null); break;
					case "z": raw.GetType().GetMethod("DieNoLoot", AllInst)?.Invoke(raw, new object[] { false }); break;
					case "j": raw.GetType().GetMethod("Die", AllInst)?.Invoke(raw, null); break;
					case "c":
						if (raw.GetType().FullName == "Lawn.Coin") Set(raw, "mDead", true); else { object c = raw.GetType().GetMethod("Remove", AllInst); if (c != null) raw.GetType().GetMethod("Remove").Invoke(raw, null); else Set(raw, "IsDead", true); }
						break;
					case "g":
						if (raw is ModGridItem mg) mg.Remove(); else raw.GetType().GetMethod("GridItemDie", AllInst)?.Invoke(raw, null);
						break;
					default: return Fail("不支持移除该类型");
				}
				return new JsonObject { ["ok"] = true, ["message"] = "已请求移除 " + handle };
			}
			catch (Exception ex) { return Fail(ex.Message); }
		}

		// ===================== 法术绑定 =====================
		public static JsonObject Bind(JsonObject req)
		{
			object board = ModDebugApi.CurrentBoard; if (board == null) return Fail("当前没有棋盘");
			string handle = Json.Str(req, "handle", ""); object raw = Resolve(handle, out string kind); if (raw == null) return Fail("目标对象不存在: " + handle);
			string spellId = Json.Str(req, "spell", ""); SpellDefinition def = MagicSpellCatalog.Get(spellId); if (def == null) return Fail("未知法术: " + spellId);
			int interval = Math.Max(1, Json.Int(req, "interval", 180));
			try
			{
				using (ModContext.Activate(new ModOwner(MagicTrainerBridgeMod.OwnerId, "外置调试桥", typeof(MagicTrainerBridgeMod).Assembly)))
				{
					if (kind == "z")
					{
						ZombieSpellRollModule.AttachSpellsToZombie(board, raw, new List<SpellDefinition> { def }, Math.Max(30, interval));
						return new JsonObject { ["ok"] = true, ["message"] = "已按僵尸抽取附件语义绑定 " + def.Name + "（已持有则不会重复）" };
					}
					SpellEntityKind ek;
					if (!Enum.TryParse(kind == "p" ? "Plant" : kind == "j" ? "Projectile" : kind == "c" ? "Coin" : kind == "g" ? "GridItem" : "", true, out ek)) return Fail("该对象类型不支持绑定");
					SpellTarget target = SpellBindings.FindRawTarget(board, ek, raw);
					if (!target.IsValid) return Fail("无法构造有效绑定目标");
					SpellBindingOptions opt = new SpellBindingOptions { Triggers = SpellBindingTriggers.Interval, IntervalTicks = interval, InitialDelayTicks = interval, PersistAcrossSave = false };
					SpellBindingHandle h = SpellBindings.BindInterval(board, target, def, interval, opt);
					if (h == null) return Fail("绑定返回空（法术可能拒绝该目标）");
					return new JsonObject { ["ok"] = true, ["bindingId"] = h.BindingId, ["message"] = "已绑定 " + def.Name + "，周期 " + interval + " tick" };
				}
			}
			catch (Exception ex) { return Fail(ex.GetType().Name + ": " + ex.Message); }
		}

		public static JsonObject Unbind(JsonObject req)
		{
			object board = ModDebugApi.CurrentBoard; if (board == null) return Fail("当前没有棋盘");
			string handle = Json.Str(req, "handle", ""); object raw = Resolve(handle, out string kind); if (raw == null) return Fail("目标对象不存在: " + handle);
			try
			{
				using (ModContext.Activate(new ModOwner(MagicTrainerBridgeMod.OwnerId, "外置调试桥", typeof(MagicTrainerBridgeMod).Assembly)))
				{
					int removed = 0;
					if (kind == "z") { try { removed += ZombieSpellRollModule.ClearSpellsForZombie(board, raw) ? 1 : 0; } catch { } }
					SpellEntityKind ek;
					if (Enum.TryParse(kind == "p" ? "Plant" : kind == "z" ? "Zombie" : kind == "j" ? "Projectile" : kind == "c" ? "Coin" : kind == "g" ? "GridItem" : "", true, out ek))
					{
						SpellTarget target = SpellBindings.FindRawTarget(board, ek, raw); if (target.IsValid) removed += SpellBindings.Unregister(target);
					}
					return new JsonObject { ["ok"] = true, ["removed"] = removed, ["message"] = removed > 0 ? "已解除 " + removed + " 个法术/槽位" : "该对象当前没有可解除的法术" };
				}
			}
			catch (Exception ex) { return Fail(ex.Message); }
		}

		// ===================== Board 操作 =====================
		public static JsonObject BoardOperation(JsonObject req)
		{
			object board = ModDebugApi.CurrentBoard;
			string action = Json.Str(req, "action", "set").ToLowerInvariant();
			if (action == "killzombies" || action == "clearzombies")
			{
				if (board == null) return Fail("当前没有棋盘");
				int n = ModDebugApi.KillAllZombies(board);
				return new JsonObject { ["ok"] = true, ["message"] = "已清除 " + n + " 只僵尸" };
			}
			if (Json.Has(req, "coins")) ModDebugApi.SetCoins(Json.Int(req, "coins", ModDebugApi.GetCoins()));
			if (Json.Has(req, "speed")) ModDebugApi.SpeedMultiplier = Json.Int(req, "speed", 1);
			if (Json.Has(req, "preventPause")) ModDebugApi.SetPreventPause(Json.Bool(req, "preventPause"));
			if (board != null && Json.Has(req, "sun")) ModDebugApi.SetSun(board, Json.Int(req, "sun", ModDebugApi.GetSun(board)));
			return new JsonObject { ["ok"] = true, ["message"] = "Board 设置已应用" };
		}
	}
}
