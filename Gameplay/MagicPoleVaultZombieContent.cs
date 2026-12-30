// 撑杆僵尸及其三只精英（设计表「僵尸」A16:E19 与「法术汇总」A7、A12、A27、A28、A30-A33）。
// 本体：成功翻越后啃咬结算速度×4；被翻越的植物受到 max(100, 当前血量×10%) 伤害。
// 精英1：二点/1000，深红，继承本体特性但两次翻越均不造成跳过伤害；首次成功后立即获啃咬×4（仅一次），
//        并由宿主自动恢复持杆快跑、遇下一株植物再翻一次，空中跨度在原版基础上额外+160px（两格）。法术随机池：纵火/点火/喷火。
// 精英2：二点/1000，纯白剪影；固定自带飞跃，随机池：穿梭(仅首次翻越后解锁)/同调/对调。
// 精英3：二点/200，超深绿，生命1500，行走×0.5，不继承本体特性；随机池：绝望瘟疫/毒爆。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;
using Sexy.TodLib;

namespace MagicEdition.Gameplay
{
	public static class MagicPoleVaultZombieContent
	{
		public const string OwnerId = "magic_edition";
		public const string Elite1Id = "magic_edition:pole_vault_zombie_elite1";
		public const string Elite2Id = "magic_edition:pole_vault_zombie_elite2";
		public const string Elite3Id = "magic_edition:pole_vault_zombie_elite3";

		public const string SpellArson = "magic_edition:zonghuo";
		public const string SpellSpray = "magic_edition:penhuo";
		public const string SpellTongdiao = "magic_edition:tongdiao";
		public const string SpellDuidiao = "magic_edition:duidiao";
		public const string SpellFeiyue = "magic_edition:feiyue";
		public const string SpellPlague = "magic_edition:juewang_wenyi";
		public const string SpellPoisonBurst = "magic_edition:dubao";
		// 已有法术只引用，不重复注册/挂接：点火由普通僵尸模块拥有，穿梭由路障僵尸模块拥有。
		public const string SpellIgnite = MagicNormalZombieContent.SpellIgnite;
		public const string SpellChuansuo = MagicRoadblockZombieContent.SpellChuansuo;

		public const string BrandStatusId = "magic_edition:pole_fire_brand";
		public const string FireTokenStatusId = "magic_edition:pole_fire_token";
		public const string FireSmallStatusId = "magic_edition:pole_fire_small";
		public const string FireBigStatusId = "magic_edition:pole_fire_big";
		public const string PlagueMarkStatusId = "magic_edition:pole_plague_mark";
		public const string PoisonMarkStatusId = "magic_edition:pole_poison_mark";
		public const string StateSaveKey = "magic_edition:pole.state.v1";

		public const int TicksPerSecond = 100;
		public const int SprayIntervalTicks = 150;
		public const int SprayDamage = 50;
		public const int SprayRangeCells = 2;
		public const int FireDamageToken = 50, FireDamageSmall = 80, FireDamageBig = 100;
		public const int PoisonSeconds = 10;
		public const int Elite1TintR = 116, Elite1TintG = 8, Elite1TintB = 20; // 非常深的红
		public const int Elite2TintR = 255, Elite2TintG = 255, Elite2TintB = 255;
		// 精英2默认按设计表显示纯白剪影；颜色/强度不再写死在宿主渲染里，可由内容或其它 MOD 通过 ModAnimationRenderApi 覆盖。
		public static byte Elite2OverlayR = 255, Elite2OverlayG = 255, Elite2OverlayB = 255;
		public static float Elite2OverlayStrength = 1f;
		public const int Elite3TintR = 8, Elite3TintG = 64, Elite3TintB = 28; // 超级深的绿
		public const float Elite3SpeedScale = 0.5f;
		public const float Elite3HealthScale = 3f; // 原版撑杆500 -> 1500
		public const float VaultBiteMultiplier = 4f;

		// 测试可替换随机源，参数为100，返回0..99；生产直接 System.Random.Shared。
		internal static Func<int, int> RollPercent = n => System.Random.Shared.Next(n);
		private static readonly Type sZombieT = typeof(ModZombieContext).Assembly.GetType("Lawn.Zombie");
		private static readonly Type sPlantT = typeof(ModZombieContext).Assembly.GetType("Lawn.Plant");
		private static readonly Type sBoardT = typeof(ModZombieContext).Assembly.GetType("Lawn.Board");
		private static readonly FieldInfo sRow = ZField("mRow"), sPosX = ZField("mPosX"), sMx = ZField("mX"),
			sBodyHealth = ZField("mBodyHealth"), sBodyMax = ZField("mBodyMaxHealth"), sDead = ZField("mDead"),
			sCompleted = ZField("mModPoleVaultCompletedCount"), sLastPlant = ZField("mModLastPoleVaultedPlant"),
			sExtraRemain = ZField("mModExtraPoleVaultsRemaining"), sBiteMul = ZField("mModBiteRateMultiplier"),
			sPhase = ZField("mZombiePhase"), sHeight = ZField("mZombieHeight"),
			sVelX = ZField("mVelX"), sIsEating = ZField("mIsEating"), sStandStill = ZField("mModStandStill");
		private static readonly object sPostVaultPhase = sPhase != null && sPhase.FieldType.IsEnum
			? Enum.Parse(sPhase.FieldType, "PHASE_POLEVAULTER_POST_VAULT") : null;
		private static readonly object sReanimLoop = Enum.Parse(typeof(ReanimLoopType), "REANIM_LOOP");
		private static readonly MethodInfo sPlayZombieReanim = sZombieT != null
			? sZombieT.GetMethod("PlayZombieReanim", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string).MakeByRefType(), typeof(ReanimLoopType), typeof(byte), typeof(float) }, null) : null;
		private static readonly MethodInfo sArmExtra = sZombieT.GetMethod("ModArmExtraPoleVault", BindingFlags.Instance | BindingFlags.Public);
		private static readonly MethodInfo sFindPlantTarget = sZombieT.GetMethod("FindPlantTarget", BindingFlags.Instance | BindingFlags.Public);
		private static readonly object sAttackChew = Enum.Parse(sZombieT.GetNestedType("ZombieAttackType", BindingFlags.Public | BindingFlags.NonPublic), "ATTACKTYPE_CHEW");
		private static readonly MethodInfo sStopEating = sZombieT.GetMethod("StopEating", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
		private static readonly MethodInfo sStartWalkAnim = sZombieT.GetMethod("StartWalkAnim", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(byte) }, null);
		private static readonly FieldInfo sPlantRow = sPlantT != null ? sPlantT.GetField("mRow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sPlantCol = sPlantT != null ? sPlantT.GetField("mPlantCol", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sPlantHealth = sPlantT != null ? sPlantT.GetField("mPlantHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sPlantMaxHealth = sPlantT != null ? sPlantT.GetField("mPlantMaxHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sPlantDead = sPlantT != null ? sPlantT.GetField("mDead", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sPosY = ZField("mPosY");
		private static readonly Type sLawnAppT = typeof(ModZombieContext).Assembly.GetType("Lawn.LawnApp");
		private static readonly Type sReanimationT = typeof(ModZombieContext).Assembly.GetType("Sexy.TodLib.Reanimation");
		private static readonly Type sReanimationTypeT = typeof(ModZombieContext).Assembly.GetType("Sexy.TodLib.ReanimationType");
		private static readonly object sJalapenoFire = sReanimationTypeT != null ? Enum.Parse(sReanimationTypeT, "REANIM_JALAPENO_FIRE", false) : null;
		private static readonly MethodInfo sAddReanimation = sLawnAppT != null && sReanimationTypeT != null
			? sLawnAppT.GetMethod("AddReanimation", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float), typeof(float), typeof(int), sReanimationTypeT }, null) : null;
		private static readonly MethodInfo sReanimSetFrames = sReanimationT != null ? sReanimationT.GetMethod("SetFramesForLayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string) }, null) : null;
		private static readonly MethodInfo sReanimOverrideScale = sReanimationT != null ? sReanimationT.GetMethod("OverrideScale", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float), typeof(float) }, null) : null;
		private static readonly MethodInfo sBoardGetPosYForRow = sBoardT != null ? sBoardT.GetMethod("GetPosYBasedOnRow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float), typeof(int) }, null) : null;
		private static readonly MethodInfo sZombieGetTrackPosition = sZombieT != null
			? sZombieT.GetMethod("GetTrackPosition", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string).MakeByRefType(), typeof(float).MakeByRefType(), typeof(float).MakeByRefType() }, null) : null;
		private static readonly FieldInfo sReanimAnimTime = sReanimationT != null ? sReanimationT.GetField("mAnimTime", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sReanimAnimRate = sReanimationT != null ? sReanimationT.GetField("mAnimRate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly FieldInfo sReanimLoopType = sReanimationT != null ? sReanimationT.GetField("mLoopType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly object sPlayOnceFullLast = Enum.Parse(typeof(ReanimLoopType), "REANIM_PLAY_ONCE_FULL_LAST_FRAME");

		private static int sElite1Arch, sElite2Arch, sElite3Arch;
		private static IDisposable sTickHook;
		private static bool sInitialized;

		private static FieldInfo ZField(string n) { return sZombieT != null ? sZombieT.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null; }
		private static object GetZ(object z, FieldInfo f) { try { return f != null && z != null ? f.GetValue(z) : null; } catch { return null; } }
		private static int GetI(object z, FieldInfo f, int fb = 0) { object v = GetZ(z, f); return v is int ? (int)v : fb; }
		private static bool GetB(object z, FieldInfo f, bool fb = false) { object v = GetZ(z, f); return v is bool ? (bool)v : fb; }
		private static float GetF(object z, FieldInfo f, float fb = 0f) { object v = GetZ(z, f); return v is float ? (float)v : fb; }
		private static void SetZ(object z, FieldInfo f, object v) { try { if (f != null && z != null) f.SetValue(z, v); } catch { } }
		internal static int PlantRow(object p) { return GetI(p, sPlantRow, -1); }
		internal static int PlantCol(object p) { return GetI(p, sPlantCol, -1); }
		internal static int PlantHp(object p) { return GetI(p, sPlantHealth, 0); }
		private static bool PlantAlive(object p) { return p != null && !GetB(p, sPlantDead, true) && PlantHp(p) > 0; }
		private static bool ZombieAlive(object z) { return z != null && !GetB(z, sDead, true) && GetI(z, sBodyHealth, 0) > 0; }
		private static int Now(object board) { return board != null ? GetBoardRt(board).Now : 0; }
		private static float CellWidth(object board, int row)
		{
			try { int x, y, w, h; if (ModNativeWorldApi.GetCellBounds(board, row, 0, out x, out y, out w, out h) && w > 1) return w; } catch { }
			return 80f;
		}
		private static float CellLeft(object board, int col, int row)
		{
			try { return ModNativeWorldApi.GridToDesignX(board, col, row); } catch { }
			return 40f + col * 80f;
		}
		private static float CellTop(object board, int row)
		{
			try { return ModNativeWorldApi.GridToDesignY(board, 0, row); } catch { }
			return 80f + row * 100f;
		}

		// ===================== 运行态 =====================
		internal sealed class PoleState
		{
			public int Role; public int HostObserved; public int VaultCount;
			public bool FlagsSynced, HasArson, HasSpray, HasTongdiao, HasDuidiao, HasFeiyue, HasPlague, HasPoisonBurst, HasChuansuo, HasIgnite;
			public bool FeiyueApplied, FeiyuePending, DuidiaoUsed, TongdiaoUsed, SelfPlagueStarted, PoisonBurstDone;
			public bool SprayStanding;
			public int NextSprayTick, SelfPlagueNextTick, SelfPlagueSeconds;
			public BoardEffects BoardRt;
		}
		internal sealed class FireState { public int Stage; public int NextSecond; }
		internal sealed class PlagueState { public bool IsZombie; public int Seconds; public int NextSecond; }
		internal sealed class PoisonState { public int RemainingSeconds; public int NextSecond; }
		internal sealed class BoardEffects
		{
			public object Board; public int Now;
			public readonly Dictionary<object, FireState> Fires = new Dictionary<object, FireState>(ReferenceEqualityComparer.Instance);
			public readonly Dictionary<object, PlagueState> Plagues = new Dictionary<object, PlagueState>(ReferenceEqualityComparer.Instance);
			public readonly Dictionary<object, PoisonState> Poisons = new Dictionary<object, PoisonState>(ReferenceEqualityComparer.Instance);
		}
		private static readonly ConditionalWeakTable<object, PoleState> sStates = new ConditionalWeakTable<object, PoleState>();
		private static readonly ConditionalWeakTable<object, BoardEffects> sBoards = new ConditionalWeakTable<object, BoardEffects>();
		internal static PoleState StateOf(object z) { return z == null ? null : sStates.GetValue(z, _ => new PoleState()); }
		private static BoardEffects GetBoardRt(object board) { return board == null ? null : sBoards.GetValue(board, b => new BoardEffects { Board = b }); }

		public static void Initialize()
		{
			RegisterStatuses();
			RegisterSpells();
			RegisterArchetypes();
			RegisterRollRules();
			if (!sInitialized)
			{
				sInitialized = true;
				sTickHook = ModHooks.AddPostfix<ModUpdateGameObjectsArgs>(ModHookNames.UpdateGameObjects, OnBoardUpdatePostfix);
			}
		}

		public static void Shutdown()
		{
			if (!sInitialized) return;
			sInitialized = false;
			try { sTickHook?.Dispose(); } catch { } sTickHook = null;
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_POLEVAULTER); } catch { }
			foreach (string id in new[] { Elite1Id, Elite2Id, Elite3Id }) { try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { } }
			foreach (string id in new[] { SpellArson, SpellSpray, SpellTongdiao, SpellDuidiao, SpellFeiyue, SpellPlague, SpellPoisonBurst }) { try { MagicSpellCatalog.Unregister(id); } catch { } }
			foreach (string id in new[] { BrandStatusId, FireTokenStatusId, FireSmallStatusId, FireBigStatusId, PlagueMarkStatusId, PoisonMarkStatusId }) { try { ModStatusRegistry.UnregisterStatus(id); } catch { } }
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
			sStates.Clear(); sBoards.Clear();
		}

		private static void RegisterStatuses()
		{
			ModStatusRegistry.RegisterStatus(new ModStatusDefinition
			{
				OwnerId = OwnerId, Id = BrandStatusId, Name = "火焚（撑杆纵火）", TargetEntity = ModStatusTarget.Zombie,
				Polarity = ModStatusPolarity.Debuff, DurationTicks = 30, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
				TickIntervalTicks = 20, DamagePerTickResolver = ctx => 2,
				AffectsSpeed = true, AffectsLogicUpdates = false, SpeedMultiplierResolver = ctx => 2f,
				TintR = 255, TintG = 116, TintB = 52, PersistAcrossSave = true
			});
			RegisterPlantMarker(FireTokenStatusId, "火苗", 255, 176, 72);
			RegisterPlantMarker(FireSmallStatusId, "小火", 255, 112, 36);
			RegisterPlantMarker(FireBigStatusId, "大火", 244, 54, 20);
			RegisterPlantMarker(PlagueMarkStatusId, "绝望瘟疫", 164, 72, 196);
			RegisterPlantMarker(PoisonMarkStatusId, "毒爆病毒", 96, 204, 72);
		}
		private static void RegisterPlantMarker(string id, string name, int r, int g, int b)
		{
			ModStatusRegistry.RegisterStatus(new ModStatusDefinition
			{
				OwnerId = OwnerId, Id = id, Name = name, TargetEntity = ModStatusTarget.Plant, Polarity = ModStatusPolarity.Debuff,
				DurationTicks = 1000000000, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh, TickIntervalTicks = 1,
				DamagePerTick = 0, TintR = r, TintG = g, TintB = b, PersistAcrossSave = true
			});
		}

		private static void RegisterSpell(string id, string name, SpellSchoolKind school, string schoolId, float weight, float power, Action<SpellContext> action)
		{
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = id, Name = name, School = school, SchoolId = schoolId, Weight = weight, Power = power,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive, Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(), Effect = new ActionEffect(ctx => { try { action(ctx); } catch (Exception ex) { SpellLogger.Warn("[pole] " + id + " failed: " + ex.Message); } })
			});
		}

		private static void RegisterSpells()
		{
			RegisterSpell(SpellArson, "纵火", SpellSchoolKind.Fire, "fire", 1f, 2.5f, ctx => ArsonPulse(ctx));
			RegisterSpell(SpellSpray, "喷火", SpellSchoolKind.Fire, "fire", 1f, 1.5f, ctx => SprayPulse(ctx));
			RegisterSpell(SpellTongdiao, "同调", SpellSchoolKind.Arcane, "arcane", 1f, 5f, ctx => MarkFlag(RawZombie(ctx), s => s.HasTongdiao = true));
			RegisterSpell(SpellDuidiao, "对调", SpellSchoolKind.Arcane, "space", 1f, 2.5f, ctx => MarkFlag(RawZombie(ctx), s => s.HasDuidiao = true));
			RegisterSpell(SpellFeiyue, "飞跃", SpellSchoolKind.Arcane, "space", 1f, 2f, ctx => { object z = RawZombie(ctx); MarkFlag(z, s => s.HasFeiyue = true); });
			RegisterSpell(SpellPlague, "绝望瘟疫", SpellSchoolKind.Curse, "plague", 1f, 2f, ctx => { object z = RawZombie(ctx); MarkFlag(z, s => s.HasPlague = true); StartSelfPlague(z); });
			RegisterSpell(SpellPoisonBurst, "毒爆", SpellSchoolKind.Curse, "plague", 1f, 1f, ctx => MarkFlag(RawZombie(ctx), s => s.HasPoisonBurst = true));
		}
		private static void MarkFlag(object z, Action<PoleState> set) { if (z == null) return; set(StateOf(z)); }
		private static object RawZombie(SpellContext ctx)
		{
			if (ctx == null || ctx.Cast == null || ctx.Cast.Casters == null) return null;
			for (int i = 0; i < ctx.Cast.Casters.Count; i++)
			{
				SpellCaster c = ctx.Cast.Casters[i]; if (c == null) continue;
				foreach (SpellTarget t in c.Entities)
					if (t.Kind == SpellEntityKind.Zombie && t.Zombie.Zombie != null) return t.Zombie.Zombie;
			}
			return null;
		}

		private static void RegisterArchetypes()
		{
			var baseBehaviour = new PoleZombieBehaviour(0);
			ModVanillaObjectApi.RegisterZombieBehaviour((int)ZombieType.ZOMBIE_POLEVAULTER, baseBehaviour);
			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "pole_vault_zombie_elite1", Name = "撑杆僵尸精英1", BaseZombieType = (int)ZombieType.ZOMBIE_POLEVAULTER,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 1000,
				TintR = Elite1TintR, TintG = Elite1TintG, TintB = Elite1TintB,
				Behaviour = new PoleZombieBehaviour(1)
			}, OwnerId);
			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "pole_vault_zombie_elite2", Name = "撑杆僵尸精英2", BaseZombieType = (int)ZombieType.ZOMBIE_POLEVAULTER,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 1000,
				TintR = Elite2TintR, TintG = Elite2TintG, TintB = Elite2TintB,
				Behaviour = new PoleZombieBehaviour(2)
			}, OwnerId);
			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "pole_vault_zombie_elite3", Name = "撑杆僵尸精英3", BaseZombieType = (int)ZombieType.ZOMBIE_POLEVAULTER,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 200,
				HealthScale = Elite3HealthScale, SpeedScale = Elite3SpeedScale,
				TintR = Elite3TintR, TintG = Elite3TintG, TintB = Elite3TintB,
				Behaviour = new PoleZombieBehaviour(3)
			}, OwnerId);
			sElite1Arch = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
			sElite2Arch = ModContentRegistry.GetZombieArchetypeId(Elite2Id);
			sElite3Arch = ModContentRegistry.GetZombieArchetypeId(Elite3Id);
			EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id, Elite3Id);
		}

		private static ZombieSpellRollRule BuildRule(params string[] ids)
		{
			ZombieSpellRollRule rule = ZombieSpellRollRule.CreateDefault();
			rule.Spells = new List<ZombieSpellPoolEntry>();
			foreach (string id in ids) rule.Spells.Add(new ZombieSpellPoolEntry(id, 1f));
			// 默认抽取概率/费用/不重复规则不改；只给自驱被动一个轻量周期脉冲（纵火每20tick刷新火焚；喷火内部仍有150tick冷却）。
			rule.CastIntervalTicks = 20;
			return rule;
		}
		private static void RegisterRollRules()
		{
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_POLEVAULTER, new ZombieSpellRollRule { Spells = new List<ZombieSpellPoolEntry>() });
			if (sElite1Arch > 0) ZombieSpellRollModule.SetArchetypeRule(sElite1Arch, BuildRule(SpellArson, SpellIgnite, SpellSpray));
			if (sElite2Arch > 0) ZombieSpellRollModule.SetArchetypeRule(sElite2Arch, BuildRule(SpellChuansuo, SpellTongdiao, SpellDuidiao));
			if (sElite3Arch > 0) ZombieSpellRollModule.SetArchetypeRule(sElite3Arch, BuildRule(SpellPlague, SpellPoisonBurst));
		}

		// ===================== 道具/状态辅助 =====================
		private static void ApplyPlantMarker(object plant, string id)
		{
			if (!PlantAlive(plant)) return;
			try { ModStatusRegistry.ApplyStatus(plant, id, 1000000000, 1, null); } catch { }
		}
		private static void RemovePlantMarker(object plant, string id) { try { ModStatusRegistry.RemoveStatus(plant, id); } catch { } }
		private static void ApplyBrand(object zombie)
		{
			if (!ZombieAlive(zombie)) return;
			try { ModStatusRegistry.ApplyStatus(zombie, BrandStatusId, 30, 1, zombie); } catch { }
		}
		private static void ArsonPulse(SpellContext ctx) { object z = RawZombie(ctx); if (z == null) return; StateOf(z).HasArson = true; ApplyBrand(z); }
		private static void SprayPulse(SpellContext ctx)
		{
			object board = ctx != null ? ctx.TheBoard : null; object z = RawZombie(ctx);
			if (board == null || z == null || ModWaveApi.IsNonGameplayZombie(z)) return;
			PoleState st = StateOf(z); st.HasSpray = true;
			// 默认施法槽的周期脉冲与 Behavior 共用同一门槛：首次翻越前、腾空中、精英1二跳武装阶段都不得喷火。
			if (!CanSprayNow(z, st)) return;
			int now = Now(board);
			if (now < st.NextSprayTick) return;
			List<object> targets = SprayTargets(board, z);
			if (targets.Count == 0) return;
			st.NextSprayTick = now + SprayIntervalTicks;
			foreach (object plant in targets) { if (PlantAlive(plant)) ModPlantDamageApi.Damage(plant, SprayDamage, ModPlantDamageKind.Special, z); }
			PlaySprayFx(board, z);
		}
		/// <summary>喷火资格：已持有喷火、至少成功完成一次翻越，且已结束全部翻越（POST_VAULT）。
		/// 精英1首次落地后会立刻被宿主重新武装为 PRE_VAULT，因此二跳前/二跳中也不会喷火。</summary>
		internal static bool CanSprayNow(object z, PoleState st)
		{
			if (z == null || st == null || !st.HasSpray || st.VaultCount < 1) return false;
			object phase = GetZ(z, sPhase);
			return phase != null && sPostVaultPhase != null && phase.Equals(sPostVaultPhase);
		}
		/// <summary>进入站定喷火：锁定行走位移、清掉进食、切待机动画并保持 mVelX=0。只在开始喷火时切一次动画。</summary>
		private static void EnterSprayStance(object z, PoleState st)
		{
			SetZ(z, sStandStill, true);
			SetZ(z, sVelX, 0f);
			if (st == null || st.SprayStanding) return;
			st.SprayStanding = true;
			if (GetB(z, sIsEating, false)) StopEatingNative(z);
			try
			{
				if (sPlayZombieReanim != null)
				{
					object[] args = new object[] { "anim_idle", sReanimLoop, (byte)20, 0f };
					sPlayZombieReanim.Invoke(z, args);
				}
			}
			catch { }
			SetZ(z, sVelX, 0f);
		}
		/// <summary>退出站定喷火：解除行走锁定并恢复行走动画（若宿主已切到别的阶段则尊重宿主动画）。</summary>
		private static void ExitSprayStance(object z, PoleState st)
		{
			if (st == null || !st.SprayStanding) return;
			st.SprayStanding = false;
			SetZ(z, sStandStill, false);
			object phase = GetZ(z, sPhase);
			if (phase == null || sPostVaultPhase == null || !phase.Equals(sPostVaultPhase)) return;
			try { if (sStartWalkAnim != null) sStartWalkAnim.Invoke(z, new object[] { (byte)20 }); } catch { }
		}
		internal static void PlaySprayFx(object board, object z)
		{
			try
			{
				int row = GetI(z, sRow, -1); if (row < 0) return;
				object app = GetZ(board, sBoardT.GetField("mApp", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
				if (app != null)
				{
					// 不再调用 Board.DoFwoosh(整行12组火爆辣椒火柱)：改为在僵尸嘴部至喷射目标之间，用原版 REANIM_JALAPENO_FIRE
					// 火苗帧图（IMAGE_REANIM_FIRE1..8）生成一束短距离、由小到大的定向喷火。火苗自身一次性播放完自动回收。
					SpawnLocalizedSprayFire(board, z, app, row);
					MethodInfo foley = app.GetType().GetMethod("PlayFoley", BindingFlags.Instance | BindingFlags.Public);
					Type ft = typeof(ModZombieContext).Assembly.GetType("Lawn.FoleyType");
					if (foley != null && ft != null) foley.Invoke(app, new[] { Enum.Parse(ft, "FOLEY_JALAPENO_IGNITE") });
				}
			}
			catch { }
		}

		private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
		/// <summary>读取僵尸本体重动画轨道在设计像素坐标系中的实际位置（随待机/行走/跳跃姿态变化）。</summary>
		private static bool TryZombieTrackPosition(object z, string track, out float x, out float y)
		{
			x = 0f; y = 0f;
			try
			{
				if (z == null || sZombieGetTrackPosition == null) return false;
				object[] args = new object[] { track, 0f, 0f };
				sZombieGetTrackPosition.Invoke(z, args);
				x = Convert.ToSingle(args[1], CultureInfo.InvariantCulture);
				y = Convert.ToSingle(args[2], CultureInfo.InvariantCulture);
				return !float.IsNaN(x) && !float.IsNaN(y) && !float.IsInfinity(x) && !float.IsInfinity(y);
			}
			catch { return false; }
		}

		/// <summary>
		/// 火爆辣椒同款火苗（REANIM_JALAPENO_FIRE / IMAGE_REANIM_FIRE1..8）局部喷射：
		/// 从施法僵尸躯干中线实际轨道位置（接近嘴部/胸口）发源，只覆盖前方最多2格内的喷射目标，近身小而窄、远端大而散并落回地面，形成锥形火舌。
		/// 每组复用原版 anim_flame 逐帧动画、不同缩放/镜像/相位，REANIM_PLAY_ONCE_FULL_LAST_FRAME 播放结束自动死亡，不占整行且无需额外清理表。
		/// </summary>
		private static void SpawnLocalizedSprayFire(object board, object z, object app, int row)
		{
			try
			{
				if (board == null || z == null || app == null || sAddReanimation == null || sJalapenoFire == null || sReanimSetFrames == null) return;
				float cw = CellWidth(board, row);
				float zx = GetF(z, sPosX, 0f);
				// 出火点取自身重动画躯干轨道的实际设计坐标：随待机/行走姿态变化，且不会被长撑杆/背部物体把视觉包围盒带偏。
				float originX = zx, originY = GetF(z, sPosY, 0f) - 30f;
				float trackX, trackY;
				if (TryZombieTrackPosition(z, "zombie_polevaulter_body1", out trackX, out trackY))
				{
					originX = trackX; originY = trackY;
				}
				else if (TryZombieTrackPosition(z, "anim_head1", out trackX, out trackY))
				{
					originX = trackX; originY = trackY;
				}
				// 依据实际可喷到的植物决定射程终点；没有目标时回退到前方2格，绝不延伸到整行。
				float targetLeft = zx - SprayRangeCells * cw;
				try
				{
					foreach (ModPlantView view in ModSceneApi.GetPlants(board, false))
					{
						object plant = view.Plant;
						if (plant == null || !PlantAlive(plant) || PlantRow(plant) != row) continue;
						int col = PlantCol(plant); if (col < 0) continue;
						float left = CellLeft(board, col, row), right = left + cw;
						if (right <= zx + 12f && zx - right <= SprayRangeCells * cw + 0.5f) targetLeft = Math.Min(targetLeft, left);
					}
				}
				catch { }
				float targetX = targetLeft + cw * 0.10f;
				float minTravel = cw * 0.45f, maxTravel = SprayRangeCells * cw + cw * 0.30f;
				if (originX - targetX < minTravel) targetX = originX - minTravel;
				if (originX - targetX > maxTravel) targetX = originX - maxTravel;
				float rowBaseY = originY + 28f;
				try { if (sBoardGetPosYForRow != null) rowBaseY = Convert.ToSingle(sBoardGetPosYForRow.Invoke(board, new object[] { originX, row }), CultureInfo.InvariantCulture) - 10f; } catch { }
				int renderOrder = 307000 + row * 10000 + 1; // Board.MakeRenderOrder(RENDER_LAYER_PARTICLE,row,1)
				const int copies = 5;
				for (int i = 0; i < copies; i++)
				{
					float t = copies <= 1 ? 1f : i / (float)(copies - 1);
					// 锥形：小火舌贴住身体中线/嘴部起点，越飞向目标越大并稍向上下张开；落点回到植物根部高度。
					float x = Lerp(originX - cw * 0.06f, targetX, t);
					float lane = (i == 0 || i == 3) ? 1f : ((i == 1 || i == 4) ? -1f : 0.25f);
					float y = Lerp(originY, rowBaseY, t) + lane * (4f + 15f * t);
					float size = 0.50f + 0.43f * t;
					float mirror = (i & 1) == 0 ? 1f : -1f;
					float rate = 12.5f + (i % 3) * 1.2f;
					object reanim = sAddReanimation.Invoke(app, new object[] { x, y, renderOrder + (i % 2), sJalapenoFire });
					if (reanim == null) continue;
					try { sReanimSetFrames.Invoke(reanim, new object[] { "anim_flame" }); } catch { }
					if (sReanimLoopType != null) sReanimLoopType.SetValue(reanim, sPlayOnceFullLast);
					if (sReanimAnimRate != null) sReanimAnimRate.SetValue(reanim, rate);
					if (sReanimAnimTime != null) sReanimAnimTime.SetValue(reanim, 0.03f * (copies - 1 - i));
					if (sReanimOverrideScale != null) sReanimOverrideScale.Invoke(reanim, new object[] { size * mirror, size * (0.92f + 0.05f * (i % 2)) });
				}
			}
			catch { }
		}
		internal static bool IsPoleElite2(object raw) { return raw != null && sElite2Arch > 0 && GetI(raw, sBodyMax, 0) >= 0 && StateOf(raw).Role == 2; }
		internal static bool HasCompletedFirstVault(object raw) { return raw != null && StateOf(raw).VaultCount >= 1; }
		internal static bool CanUseChuansuo(object raw) { return raw == null || StateOf(raw).Role != 2 || StateOf(raw).VaultCount >= 1; }
		private static void ApplyElite2Overlay(object z)
		{
			ModAnimationRenderApi.SetColorOverlay(z, Elite2OverlayR, Elite2OverlayG, Elite2OverlayB, Elite2OverlayStrength);
		}
		/// <summary>外部/其它 MOD 可在运行时调整精英2的着色目标与混合强度；0强度=原贴图，1=纯目标色。</summary>
		public static void SetElite2OverlayStyle(byte r, byte g, byte b, float strength = 1f)
		{
			Elite2OverlayR = r; Elite2OverlayG = g; Elite2OverlayB = b; Elite2OverlayStrength = Math.Max(0f, Math.Min(1f, strength));
		}

		// ===================== 植物/僵尸逐tick效果 =====================
		private static void OnBoardUpdatePostfix(ModUpdateGameObjectsArgs args)
		{
			try
			{
				object board = args != null ? args.Instance : null;
				if (board == null || !sBoardT.IsInstanceOfType(board)) return;
				BoardEffects br = GetBoardRt(board);
				br.Now++;
				ProcessFires(board, br);
				ProcessPlagues(board, br);
				ProcessPoisons(board, br);
			}
			catch (Exception ex) { SpellLogger.Warn("[pole] tick effects failed: " + ex.Message); }
		}
		private static Dictionary<long, object> BuildPlantGrid(object board)
		{
			var grid = new Dictionary<long, object>();
			try
			{
				ModPlantView[] views = ModSceneApi.GetPlants(board, true);
				for (int i = 0; i < views.Length; i++)
				{
					object p = views[i].Plant; if (p == null) continue;
					int r = PlantRow(p), c = PlantCol(p);
					if (r >= 0 && c >= 0) grid[((long)r << 32) | (uint)c] = p;
				}
			}
			catch { }
			return grid;
		}
		private static object PlantAt(Dictionary<long, object> grid, int row, int col)
		{
			if (row < 0 || col < 0) return null;
			object p; return grid.TryGetValue(((long)row << 32) | (uint)col, out p) ? p : null;
		}
		private static int Roll(int percent) { int r; try { r = RollPercent(100); } catch { r = 99; } return r < 0 ? 0 : (r >= 100 ? 99 : r); }

		internal static void ApplyFire(object board, object plant, object source = null)
		{
			if (board == null || !PlantAlive(plant)) return;
			BoardEffects br = GetBoardRt(board);
			if (br.Fires.ContainsKey(plant)) return;
			br.Fires[plant] = new FireState { Stage = 0, NextSecond = br.Now + TicksPerSecond };
			ApplyPlantMarker(plant, FireTokenStatusId);
		}
		private static string FireStatus(int stage) { return stage <= 0 ? FireTokenStatusId : (stage == 1 ? FireSmallStatusId : FireBigStatusId); }
		private static void ProcessFires(object board, BoardEffects br, Dictionary<long, object> grid = null)
		{
			if (br.Fires.Count == 0) return;
			if (grid == null) grid = BuildPlantGrid(board);
			List<object> keys = new List<object>(br.Fires.Keys);
			foreach (object plant in keys)
			{
				FireState fs;
				if (!br.Fires.TryGetValue(plant, out fs)) continue;
				if (!PlantAlive(plant)) { br.Fires.Remove(plant); grid.Remove(((long)PlantRow(plant) << 32) | (uint)PlantCol(plant)); continue; }
				while (br.Now >= fs.NextSecond)
				{
					fs.NextSecond += TicksPerSecond;
					int oldStage = fs.Stage;
					if (oldStage == 0 && Roll(100) < 30) fs.Stage = 1;
					else if (oldStage == 1 && Roll(100) < 50) fs.Stage = 2;
					if (fs.Stage != oldStage) { RemovePlantMarker(plant, FireStatus(oldStage)); ApplyPlantMarker(plant, FireStatus(fs.Stage)); }
					int dmg = fs.Stage == 0 ? FireDamageToken : (fs.Stage == 1 ? FireDamageSmall : FireDamageBig);
					ModPlantDamageApi.Damage(plant, dmg, ModPlantDamageKind.StatusEffect, null);
					if (!PlantAlive(plant)) { br.Fires.Remove(plant); grid.Remove(((long)PlantRow(plant) << 32) | (uint)PlantCol(plant)); break; }
					int[] odds = fs.Stage == 0 ? new[] { 10 } : (fs.Stage == 1 ? new[] { 30 } : new[] { 50 });
					int chance = odds[0];
					int r0 = PlantRow(plant), c0 = PlantCol(plant);
					int[] dr = { -1, 1, 0, 0 }, dc = { 0, 0, -1, 1 };
					for (int k = 0; k < 4; k++)
					{
						object nb = PlantAt(grid, r0 + dr[k], c0 + dc[k]);
						if (nb == null || !PlantAlive(nb) || br.Fires.ContainsKey(nb)) continue;
						if (Roll(100) < chance)
						{
							br.Fires[nb] = new FireState { Stage = 0, NextSecond = br.Now + TicksPerSecond };
							ApplyPlantMarker(nb, FireTokenStatusId);
						}
					}
				}
			}
		}

		internal static void ApplyPlagueToPlant(object board, object plant)
		{
			if (board == null || !PlantAlive(plant)) return;
			BoardEffects br = GetBoardRt(board);
			if (br.Plagues.ContainsKey(plant)) return;
			br.Plagues[plant] = new PlagueState { IsZombie = false, NextSecond = br.Now + TicksPerSecond };
			ApplyPlantMarker(plant, PlagueMarkStatusId);
		}
		private static void StartSelfPlague(object zombie)
		{
			if (zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return;
			object board = GetZ(zombie, sZombieT.GetField("mBoard", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
			if (board == null) return;
			BoardEffects br = GetBoardRt(board); PoleState st = StateOf(zombie_defensive(zombie));
			if (st.SelfPlagueStarted) return;
			st.SelfPlagueStarted = true;
			if (!br.Plagues.ContainsKey(zombie)) br.Plagues[zombie] = new PlagueState { IsZombie = true, NextSecond = br.Now + TicksPerSecond };
		}
		private static object zombie_defensive(object z) { return z; }
		private static void ProcessPlagues(object board, BoardEffects br)
		{
			if (br.Plagues.Count == 0) return;
			Dictionary<long, object> grid = null;
			List<object> keys = new List<object>(br.Plagues.Keys);
			foreach (object raw in keys)
			{
				PlagueState ps;
				if (!br.Plagues.TryGetValue(raw, out ps)) continue;
				bool alive = ps.IsZombie ? ZombieAlive(raw) : PlantAlive(raw);
				if (!alive) { br.Plagues.Remove(raw); if (ps.IsZombie) { PoleState zs = StateOf(raw); zs.SelfPlagueStarted = false; } continue; }
				if (grid == null) grid = BuildPlantGrid(board);
				while (br.Now >= ps.NextSecond)
				{
					ps.NextSecond += TicksPerSecond; ps.Seconds++;
					int percent = ps.Seconds < 5 ? 5 : 10 * (ps.Seconds - 4) / 2;
					int hp = ps.IsZombie ? GetI(raw, sBodyHealth, 0) : PlantHp(raw);
					int dmg = hp > 0 ? Math.Max(1, (int)((long)hp * percent / 100L)) : 0;
					if (dmg > 0)
					{
						if (ps.IsZombie) ModZombieDamageApi.Damage(raw, dmg, ModZombieDamageKind.StatusEffect, raw);
						else ModPlantDamageApi.Damage(raw, dmg, ModPlantDamageKind.StatusEffect, null);
					}
					if (!(ps.IsZombie ? ZombieAlive(raw) : PlantAlive(raw))) { br.Plagues.Remove(raw); if (ps.IsZombie) StateOf(raw).SelfPlagueStarted = false; break; }
					int r0 = ps.IsZombie ? GetI(raw, sRow, -1) : PlantRow(raw);
					int c0;
					if (ps.IsZombie)
					{
						float px = GetF(raw, sPosX, 0f), left0 = CellLeft(board, 0, r0), cw = CellWidth(board, r0);
						c0 = cw > 1f ? (int)Math.Floor((px - left0) / cw) : 0;
					}
					else c0 = PlantCol(raw);
					if (r0 < 0 || c0 < 0) continue;
					for (int dr = -1; dr <= 1; dr++) for (int dc = -1; dc <= 1; dc++)
					{
						if (dr == 0 && dc == 0 && !ps.IsZombie) continue;
						object nb = PlantAt(grid, r0 + dr, c0 + dc);
						if (nb == null || !PlantAlive(nb) || br.Plagues.ContainsKey(nb)) continue;
						br.Plagues[nb] = new PlagueState { IsZombie = false, NextSecond = br.Now + TicksPerSecond };
						ApplyPlantMarker(nb, PlagueMarkStatusId);
					}
				}
			}
		}

		private static void ApplyPoison(object board, object plant, BoardEffects br)
		{
			if (!PlantAlive(plant) || br.Poisons.ContainsKey(plant)) return;
			br.Poisons[plant] = new PoisonState { RemainingSeconds = PoisonSeconds, NextSecond = br.Now + TicksPerSecond };
			ApplyPlantMarker(plant, PoisonMarkStatusId);
		}
		private static void ProcessPoisons(object board, BoardEffects br)
		{
			if (br.Poisons.Count == 0) return;
			List<object> keys = new List<object>(br.Poisons.Keys);
			foreach (object plant in keys)
			{
				PoisonState ps;
				if (!br.Poisons.TryGetValue(plant, out ps)) continue;
				if (!PlantAlive(plant)) { br.Poisons.Remove(plant); continue; }
				while (br.Now >= ps.NextSecond && ps.RemainingSeconds > 0)
				{
					ps.NextSecond += TicksPerSecond; ps.RemainingSeconds--;
					int hp = PlantHp(plant);
					int pct = Math.Max(10, hp * 5 / 100);
					ModPlantDamageApi.Damage(plant, pct, ModPlantDamageKind.StatusEffect, null);
					if (!PlantAlive(plant)) break;
				}
				if (ps.RemainingSeconds <= 0 || !PlantAlive(plant)) { br.Poisons.Remove(plant); RemovePlantMarker(plant, PoisonMarkStatusId); }
			}
		}

		private static void ApplyPoisonBurst(object board, object zombie, BoardEffects br)
		{
			if (board == null || br == null) return;
			int row = GetI(zombie, sRow, -1); if (row < 0) return;
			float px = GetF(zombie, sPosX, 0f), left0 = CellLeft(board, 0, row), cw = CellWidth(board, row);
			int col = cw > 1f ? (int)Math.Floor((px - left0) / cw) : 0;
			Dictionary<long, object> grid = BuildPlantGrid(board);
			List<object> direct = new List<object>();
			for (int dr = -1; dr <= 1; dr++) for (int dc = -1; dc <= 1; dc++)
			{
				object p = PlantAt(grid, row + dr, col + dc);
				if (p != null && PlantAlive(p) && !br.Poisons.ContainsKey(p)) direct.Add(p);
			}
			foreach (object p in direct) ApplyPoison(board, p, br);
		}

		// ===================== 空间/位移辅助 =====================
		private static object GetBoardOf(object z) { return z == null ? null : GetZ(z, sZombieT.GetField("mBoard", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)); }
		private static void SetPositionX(object z, float posX)
		{
			if (z == null) return;
			posX = Math.Max(-160f, posX);
			SetZ(z, sPosX, posX); SetZ(z, sMx, (int)posX);
		}
		private static void StopEatingNative(object z)
		{
			try { if (sStopEating != null) sStopEating.Invoke(z, null); } catch { }
			SetZ(z, sZombieT.GetField("mIsEating"), false);
		}

		/// <summary>入场飞跃：去该行最右侧（离房子最远）存活植物右侧；最多前进到内部col3（界面第4列）的右缘。</summary>
		internal static bool ApplyFeiYueToZombie(object board, object z)
		{
			if (board == null || z == null || ModWaveApi.IsNonGameplayZombie(z) || !ZombieAlive(z)) return false;
			int row = GetI(z, sRow, -1); if (row < 0) return false;
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return false; }
			int rightmostCol = -1;
			for (int i = 0; i < plants.Length; i++)
			{
				object p = plants[i].Plant; if (p == null || !PlantAlive(p)) continue;
				if (PlantRow(p) == row && PlantCol(p) > rightmostCol) rightmostCol = PlantCol(p);
			}
			if (rightmostCol < 0) return false;
			int landingCol = Math.Min(rightmostCol, 3);
			float cw = CellWidth(board, row);
			float targetX = CellLeft(board, landingCol, row) + cw + 8f;
			float oldX = GetF(z, sPosX, 0f);
			if (oldX <= targetX + 1f) return false; // 已在前方，无需反向传送。
			SetPositionX(z, targetX);
			StopEatingNative(z);
			SpawnPortalParticles(board, oldX, GetF(z, sZombieT.GetField("mPosY", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), 0f), row);
			SpawnPortalParticles(board, targetX, GetF(z, sZombieT.GetField("mPosY", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), 0f), row);
			return true;
		}
		private static void SpawnPortalParticles(object board, float x, float y, int row)
		{
			try
			{
				object app = GetZ(board, sBoardT.GetField("mApp", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)); if (app == null) return;
				MethodInfo add = app.GetType().GetMethod("AddTodParticle", BindingFlags.Instance | BindingFlags.Public);
				Type pet = typeof(ModZombieContext).Assembly.GetType("Sexy.TodLib.ParticleEffect");
				if (add != null && pet != null) add.Invoke(app, new object[] { x, y, 0, Enum.Parse(pet, "PARTICLE_PORTAL_CIRCLE") });
			}
			catch { }
		}
		/// <summary>飞越目标植物（穿梭/同调复制通用）：把僵尸移到最靠左接触植物格的左侧，保留原版一套触地几何近似。</summary>
		internal static bool ApplyShuttleGrant(object board, object z)
		{
			if (board == null || z == null || ModWaveApi.IsNonGameplayZombie(z) || !ZombieAlive(z)) return false;
			int row = GetI(z, sRow, -1); if (row < 0) return false;
			float cw = CellWidth(board, row), zx = GetF(z, sPosX, 0f);
			float bestLeft = float.MaxValue; int bestCol = -1;
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return false; }
			for (int i = 0; i < plants.Length; i++)
			{
				object p = plants[i].Plant; if (p == null || !PlantAlive(p) || PlantRow(p) != row) continue;
				float left = CellLeft(board, PlantCol(p), row);
				if (zx >= left - 30f && zx <= left + cw + 10f && left < bestLeft) { bestLeft = left; bestCol = PlantCol(p); }
			}
			if (bestCol < 0) return false;
			SetPositionX(z, bestLeft - Math.Max(1f, cw * 0.125f));
			StopEatingNative(z);
			PoleState st = StateOf(z); st.NextSprayTick = Math.Max(st.NextSprayTick, 0);
			return true;
		}
		/// <summary>由穿梭施法者在真正位移前调用：撑杆精英2必须已完成首次翻越才解锁；若持有同调未用则把穿梭赐予全场其他存活僵尸。</summary>
		internal static bool AllowOrFanoutChuansuo(object board, object caster)
		{
			if (caster == null || StateOf(caster).Role != 2) return true;
			PoleState cs = StateOf(caster);
			if (cs.VaultCount < 1) return false;
			if (cs.HasTongdiao && !cs.TongdiaoUsed)
			{
				cs.TongdiaoUsed = true;
				try
				{
					ModZombieView[] zs = ModSceneApi.GetZombies(board, false);
					for (int i = 0; i < zs.Length; i++) { object o = zs[i].Zombie; if (o != null && !ReferenceEquals(o, caster) && ZombieAlive(o)) ApplyShuttleGrant(board, o); }
				}
				catch { }
			}
			return true;
		}

		private static bool IsEntered(object board, object z, int row)
		{
			float px = GetF(z, sPosX, -9999f), cw = CellWidth(board, row), right = CellLeft(board, 0, row) + 9f * cw + 40f;
			return px <= right && px >= -160f;
		}
		/// <summary>对调：携带者首次遇到植物且本行有另一只更靠后、已入场的僵尸时，把该植物与那只僵尸换位；携带者不动。每只一次。</summary>
		internal static bool TryDuiDiao(object board, object caster, PoleState st)
		{
			if (board == null || caster == null || st == null || st.DuidiaoUsed) return false;
			int row = GetI(caster, sRow, -1); if (row < 0) return false;
			float cw = CellWidth(board, row), cx = GetF(caster, sPosX, 0f);
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return false; }
			object firstPlant = null; float firstLeft = float.MinValue; int firstCol = -1;
			for (int i = 0; i < plants.Length; i++)
			{
				object p = plants[i].Plant; if (p == null || !PlantAlive(p) || PlantRow(p) != row) continue;
				float left = CellLeft(board, PlantCol(p), row);
				if (cx >= left - 30f && cx <= left + cw + 10f && left > firstLeft) { firstLeft = left; firstPlant = p; firstCol = PlantCol(p); }
			}
			if (firstPlant == null) return false;
			// 换位前先确认存在另一只满足“同排、已入场、位置最靠后”的僵尸；携带者本人不参与目标选择(A情况不触发)。
			List<object> rowZombies = new List<object>();
			try
			{
				ModZombieView[] zs = ModSceneApi.GetZombies(board, false);
				for (int i = 0; i < zs.Length; i++)
				{
					object o = zs[i].Zombie; if (o == null || ReferenceEquals(o, caster) || !ZombieAlive(o) || ModWaveApi.IsNonGameplayZombie(o)) continue;
					if (GetI(o, sRow, -1) == row && IsEntered(board, o, row)) rowZombies.Add(o);
				}
			}
			catch { }
			if (rowZombies.Count == 0) return false;
			// “位置最靠后”= 同行存活僵尸中 mPosX 最大（离房子最远）。
			object target = rowZombies[0]; float backmost = GetF(target, sPosX, float.MinValue);
			for (int i = 1; i < rowZombies.Count; i++) { float x = GetF(rowZombies[i], sPosX, float.MinValue); if (x > backmost) { backmost = x; target = rowZombies[i]; } }
			float zombieX = GetF(target, sPosX, 0f), plantOldPos = CellLeft(board, firstCol, row);
			// 植物位置直接写回格位/像素坐标，使植物整体移动到僵尸原来占用的格位；僵尸移到植物原位置。
			int destRow = GetI(target, sRow, row); float cwZ = CellWidth(board, destRow);
			int zombieCellCol = cwZ > 1f ? (int)Math.Floor((zombieX - CellLeft(board, 0, destRow)) / cwZ) : firstCol;
			zombieCellCol = Math.Max(0, Math.Min(8, zombieCellCol));
			SetZ(firstPlant, sPlantCol, zombieCellCol);
			try { SetZ(firstPlant, sPlantRow, destRow); } catch { }
			try
			{
				SetZ(firstPlant, sPlantT.GetField("mX", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), (int)Math.Round(zombieX));
				SetZ(firstPlant, sPlantT.GetField("mY", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), (int)Math.Round(CellTop(board, destRow)));
				SetZ(firstPlant, sPlantT.GetField("mPlantCol", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic), zombieCellCol);
			}
			catch { }
			StopEatingNative(target);
			SetPositionX(target, plantOldPos + 8f);
			st.DuidiaoUsed = true;
			return true;
		}

		// ===================== 撑杆行为 =====================
		internal sealed class PoleZombieBehaviour : ModZombieBehaviour
		{
			private readonly int mRole;
			public PoleZombieBehaviour(int theRole) { mRole = theRole; }

			public override void OnSpawn(ModZombieContext ctx)
			{
				if (ctx == null || ModWaveApi.IsNonGameplayZombie(ctx.Zombie)) return;
				object z = ctx.Zombie;
				sStates.Remove(z);
				PoleState st = StateOf(z);
				int role = mRole;
				if (role == 0 && sElite1Arch > 0 && ctx.ArchetypeId == sElite1Arch) role = 1;
				if (role == 0 && sElite2Arch > 0 && ctx.ArchetypeId == sElite2Arch) role = 2;
				if (role == 0 && sElite3Arch > 0 && ctx.ArchetypeId == sElite3Arch) role = 3;
				st.Role = role; st.HostObserved = 0; st.FlagsSynced = false; st.FeiyuePending = role == 2;
				LoadState(z, st);
				if (role == 2) ApplyElite2Overlay(z);
				if (role == 1 && st.VaultCount == 0) SetZ(z, sExtraRemain, 1);
				if (role == 1 && st.VaultCount == 1 && !st.SelfPlagueStarted)
				{
					// 读档后恢复“第二次翻越”机会：宿主运行态不持久化，由内容侧实体KV重建。
					SetZ(z, sExtraRemain, 1);
					try { if (sArmExtra != null) sArmExtra.Invoke(z, null); } catch { }
				}
			}

			public override void OnUpdate(ModZombieContext ctx)
			{
				if (ctx == null || ctx.IsDead || ModWaveApi.IsNonGameplayZombie(ctx.Zombie)) return;
				object z = ctx.Zombie, board = ctx.Board; if (board == null) return;
				PoleState st = StateOf(z); int role = st.Role != 0 ? st.Role : mRole;
				if (!st.FlagsSynced) SyncFlags(board, z, st);
				BoardEffects br = GetBoardRt(board); st.BoardRt = br;
				int now = br.Now;

				// 1) 宿主成功落地计数 → 结算跳过伤害/纵火，并设置啃咬倍率。
				int hostDone = GetI(z, sCompleted, 0);
				while (hostDone > st.HostObserved)
				{
					st.HostObserved++;
					OnVaultSucceeded(board, z, st, role);
				}
				if (st.VaultCount >= 1 && role != 3) SetZ(z, sBiteMul, VaultBiteMultiplier);
				if (role == 1 && st.VaultCount >= 1) SetZ(z, sExtraRemain, 0);

				// 2) 纵火：自身火焚。周期脉冲由默认施法槽每20tick调用，Behavior再兜底保证首帧立刻生效。
				if (st.HasArson) ApplyBrand(z);

				// 3) 喷火：完成全部翻越并处于POST_VAULT后，前方2格有植物才站定喷火；每150tick结算伤害。
				//    PRE_VAULT（首跳前/精英1二跳武装）与IN_VAULT（腾空中）一律不喷，也不锁定移动。
				List<object> sprayTargets = CanSprayNow(z, st) ? SprayTargets(board, z) : null;
				if (sprayTargets != null && sprayTargets.Count > 0)
				{
					SetZ(z, sBiteMul, 1f); // 站定喷火而不是继续啃咬。
					EnterSprayStance(z, st);
					if (now >= st.NextSprayTick || st.NextSprayTick == 0)
					{
						// 不依赖默认施法槽的相位：Behavior直接执行同一套150tick喷火，槽位仍提供持有/星级/持久化。
						st.NextSprayTick = now + SprayIntervalTicks;
						foreach (object plant in sprayTargets) { if (PlantAlive(plant)) ModPlantDamageApi.Damage(plant, SprayDamage, ModPlantDamageKind.Special, z); }
						PlaySprayFx(board, z);
					}
				}
				else
				{
					ExitSprayStance(z, st);
					if (st.VaultCount >= 1 && role != 3) SetZ(z, sBiteMul, VaultBiteMultiplier);
				}

				// 4) 入场飞跃：等精英随机抽签/读档恢复完成后在首个OnUpdate执行；若同调已抽到则一起给全场。
				if (st.FeiyuePending && !st.FeiyueApplied)
				{
					if (!st.HasFeiyue) st.HasFeiyue = true; // 精英2固定自带
					ExecuteFeiYue(board, z, st);
				}

				// 5) 对调：每只携带者遇到的第一株植物触发一次；自己和最靠后的已入场僵尸不参与目标。
				if (st.HasDuidiao && !st.DuidiaoUsed) TryDuiDiao(board, z, st);

				// 6) 绝望瘟疫：自身也立即感染，同一套每秒公式/八向传播由全局tick处理。
				if (st.HasPlague) StartSelfPlague(z);
			}

			private static void SyncFlags(object board, object z, PoleState st)
			{
				st.FlagsSynced = true;
				try
				{
					List<SpellDefinition> held = ZombieSpellRollModule.GetHeldSpells(board, z);
					for (int i = 0; i < held.Count; i++)
					{
						SpellDefinition d = held[i]; if (d == null) continue;
						switch (d.Id.ToLowerInvariant())
						{
							case SpellArson: st.HasArson = true; break;
							case SpellSpray: st.HasSpray = true; break;
							case SpellTongdiao: st.HasTongdiao = true; break;
							case SpellDuidiao: st.HasDuidiao = true; break;
							case SpellFeiyue: st.HasFeiyue = true; break;
							case SpellPlague: st.HasPlague = true; break;
							case SpellPoisonBurst: st.HasPoisonBurst = true; break;
							case SpellChuansuo: st.HasChuansuo = true; break;
							case SpellIgnite: st.HasIgnite = true; break;
						}
					}
				}
				catch { }
			}

			private static void OnVaultSucceeded(object board, object z, PoleState st, int role)
			{
				st.VaultCount++;
				object plant = GetZ(z, sLastPlant);
				if (role != 3 && role != 1 && PlantAlive(plant))
				{
					int hp = PlantHp(plant);
					int amount = Math.Max(100, (int)Math.Round(hp * 0.10f));
					ModPlantDamageApi.Damage(plant, amount, ModPlantDamageKind.Special, z);
				}
				if (st.HasArson && PlantAlive(plant)) ApplyFire(board, plant, z);
				if (role != 3) SetZ(z, sBiteMul, VaultBiteMultiplier);
				SaveState(z, st);
			}

			private static void ExecuteFeiYue(object board, object z, PoleState st)
			{
				st.FeiyuePending = false;
				if (st.Role != 2 || st.FeiyueApplied) return;
				st.FeiyueApplied = true;
				st.HasFeiyue = true;
				if (st.HasTongdiao && !st.TongdiaoUsed)
				{
					st.TongdiaoUsed = true;
					try
					{
						ModZombieView[] zs = ModSceneApi.GetZombies(board, false);
						// 先处理携带者以外，再处理携带者，避免其位置变化影响集合。
						for (int i = 0; i < zs.Length; i++) { object o = zs[i].Zombie; if (o != null && !ReferenceEquals(o, z) && ZombieAlive(o) && !ModWaveApi.IsNonGameplayZombie(o)) ApplyFeiYueToZombie(board, o); }
					}
					catch { }
				}
				ApplyFeiYueToZombie(board, z);
				SaveState(z, st);
			}

			public override void OnDeath(ModZombieContext ctx)
			{
				if (ctx == null) return;
				object z = ctx.Zombie, board = ctx.Board; PoleState st = StateOf(z);
				if (board != null)
				{
					if (!st.FlagsSynced) SyncFlags(board, z, st);
					BoardEffects br = GetBoardRt(board);
					if (st.HasPoisonBurst && !st.PoisonBurstDone) { st.PoisonBurstDone = true; ApplyPoisonBurst(board, z, br); }
					br.Plagues.Remove(z); st.SelfPlagueStarted = false;
				}
				SetZ(z, sBiteMul, 1f); ModAnimationRenderApi.ClearColorOverlay(z);
			}
		}
		internal static List<object> SprayTargets(object board, object zombie)
		{
			var result = new List<object>();
			if (board == null || zombie == null || !ZombieAlive(zombie)) return result;
			int row = GetI(zombie, sRow, -1); if (row < 0) return result;
			float cw = CellWidth(board, row), zx = GetF(zombie, sPosX, 0f);
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return result; }
			for (int i = 0; i < plants.Length; i++)
			{
				object p = plants[i].Plant; if (p == null || !PlantAlive(p) || PlantRow(p) != row) continue;
				int col = PlantCol(p); if (col < 0) continue;
				float left = CellLeft(board, col, row), right = left + cw;
				// 同行、僵尸前方（植物右缘在僵尸左侧或横跨其前缘），且最近距离不超过前方2格。
				if (right <= zx + 12f && zx - right <= SprayRangeCells * cw + 0.5f) result.Add(p);
			}
			result.Sort((a, b) => CellLeft(board, PlantCol(a), row).CompareTo(CellLeft(board, PlantCol(b), row)));
			return result;
		}

		private static void SaveState(object z, PoleState st)
		{
			try
			{
				if (ModSaveApi.GetEntitySaveId(z) < 0) return;
				ModSaveApi.SetEntityData(z, StateSaveKey, st.VaultCount.ToString(CultureInfo.InvariantCulture) + ";" + (st.FeiyueApplied ? "1" : "0") + ";" + (st.DuidiaoUsed ? "1" : "0") + ";" + (st.TongdiaoUsed ? "1" : "0"));
			}
			catch { }
		}
		private static void LoadState(object z, PoleState st)
		{
			try
			{
				if (ModSaveApi.GetEntitySaveId(z) < 0) return;
				string s = ModSaveApi.GetEntityData(z, StateSaveKey); if (string.IsNullOrEmpty(s)) return;
				string[] parts = s.Split(';'); int v;
				if (parts.Length >= 1 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) st.VaultCount = Math.Max(0, v);
				if (parts.Length >= 2) st.FeiyueApplied = parts[1] == "1";
				if (parts.Length >= 3) st.DuidiaoUsed = parts[2] == "1";
				if (parts.Length >= 4) st.TongdiaoUsed = parts[3] == "1";
				st.FeiyuePending = st.Role == 2 && !st.FeiyueApplied;
			}
			catch { }
		}

		// ===================== 测试/诊断纯查询 =====================
		internal static int GetVaultDamage(int currentHealth) { return Math.Max(100, (int)Math.Round(currentHealth * 0.10f)); }
		internal static int GetPlagueDamage(int currentHealth, int infectedSeconds) { int percent = infectedSeconds < 5 ? 5 : 10 * (infectedSeconds - 4) / 2; return Math.Max(1, (int)((long)currentHealth * percent / 100L)); }
		internal static int GetPoisonDamage(int currentHealth) { return Math.Max(10, currentHealth * 5 / 100); }
		internal static int FireDamage(int stage) { return stage <= 0 ? FireDamageToken : (stage == 1 ? FireDamageSmall : FireDamageBig); }
		internal static int FireSpreadChance(int stage) { return stage <= 0 ? 10 : (stage == 1 ? 30 : 50); }
		internal static int FireUpgradeChance(int stage) { return stage == 0 ? 30 : (stage == 1 ? 50 : 0); }
		internal static BoardEffects EffectsOf(object board) { return board != null && sBoards.TryGetValue(board, out BoardEffects b) ? b : null; }
		internal static void AdvanceTickForTest(object board, int count = 1) { for (int i = 0; i < count; i++) OnBoardUpdatePostfix(new ModUpdateGameObjectsArgs { Instance = board }); }
		internal static void ForceApplyFire(object board, object plant) { ApplyFire(board, plant, null); }
		internal static void ForceApplyPlague(object board, object plant) { ApplyPlagueToPlant(board, plant); }
		internal static void ForceProcess(object board) { BoardEffects br = EffectsOf(board); if (br == null) return; ProcessFires(board, br); ProcessPlagues(board, br); ProcessPoisons(board, br); }
	}
}
