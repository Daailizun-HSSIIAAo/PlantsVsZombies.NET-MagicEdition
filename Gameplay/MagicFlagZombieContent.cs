// ============================================================================
// 内容侧：设计文档「旗帜僵尸」组（本体 + 精英1/2）全部特性、9 个被动法术与 2 条合成配方
//
// 本文件全部位于内容工程 MagicEdition.dll，只新增内容，不修改任何宿主/已有内容文件。
// 用户确认口径：
//   * 旗帜本体：不是自定义 archetype；给原版 ZOMBIE_FLAG 行为加：本体 1000、标准原版铁桶 1100、保留旗帜。
//     抽取池 = 混乱/驱使/鼓动。
//   * 精英1：ElitePoints=2、weight=1000、深绿、站立不动(速度系数0，仍可啃咬)、本体 3000、无桶；
//     抽取池 = 酸雨/血雾（两者同时在绑定上时自动合成 血酸雨）。
//   * 精英2：ElitePoints=4、weight=500、黄色光圈、本体 1000、无桶；抽取池 = 圣盾/绝罚。
//   * 三个合成技能也全部实现：心灵操纵 = 混乱+驱使+鼓动；血酸雨 = 酸雨+血雾；合成产物不进入随机池。
//   * 所有法术均为被动，经 ZombieSpellRollModule 随机抽取挂载，注册持久化工厂供读档恢复。
//   * 混乱必须走宿主 MOD 状态 API（ModStatusRegistry），不使用 mModConfused/自建 Plant 字段。
//     宿主通用状态系统已提供 BlocksPlantTargeting / BlocksPlantCasting / BlocksHealing / BlocksBuffs
//     与 ModStatusRegistry.IsPlantTargetingBlocked / IsPlantCastingBlocked / IsHealingBlocked / IsBuffBlocked：
//     混乱=BlocksPlantTargeting；圣光侵蚀=BlocksHealing+BlocksBuffs；绝罚=BlocksPlantCasting+BlocksHealing+BlocksBuffs。
//     本文件不写任何 Plant 私有字段、不建自建植物标记，全部走状态系统。
// ============================================================================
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
	public static class MagicFlagZombieContent
	{
		public const string OwnerId = "magic_edition";

		// ---------------- 自定义 archetype（仅两只精英；旗帜本体是 vanilla 行为增强） ----------------
		public const string Elite1Id = "magic_edition:flag_zombie_elite1";
		public const string Elite2Id = "magic_edition:flag_zombie_elite2";

		// ---------------- 法术 Id（基础 7 + 合成 2） ----------------
		public const string SpellConfusion = "magic_edition:hunluan";
		public const string SpellDrive = "magic_edition:qushi";
		public const string SpellDrum = "magic_edition:gudong";
		public const string SpellAcidRain = "magic_edition:suanyu";
		public const string SpellBloodMist = "magic_edition:xuewu";
		public const string SpellHolyShield = "magic_edition:shengdun";
		public const string SpellExcommunication = "magic_edition:juefa";
		public const string SpellMindManipulation = "magic_edition:xinling_caozong";
		public const string SpellBloodAcidRain = "magic_edition:xuesuanyu";

		public const string RecipeMindManipulation = "magic_edition:fusion_xinling_caozong";
		public const string RecipeBloodAcidRain = "magic_edition:fusion_xuesuanyu";

		// ---------------- MOD 状态 Id（禁疗/禁增益等全部用这些 Id 的 HasStatus 查询） ----------------
		public const string ConfusionStatusId = "magic_edition:confusion";
		public const string AcidifiedStatusId = "magic_edition:flag_acidified";
		public const string BloodMistHealStatusId = "magic_edition:flag_bloodmist_heal";
		public const string HolyShieldStatusId = "magic_edition:flag_holy_shield";
		public const string StrongLightErosionStatusId = "magic_edition:flag_stronglight_erosion";
		public const string ExcommunicationStatusId = "magic_edition:flag_excommunication";
		public const string DrumSpeedStatusId = "magic_edition:flag_drum_speed";
		public const string DrumSelfSlowStatusId = "magic_edition:flag_drum_self_slow";

		public const string FlagFxLocalDrawId = "flag_zombie_world_fx";
		public const string FlagFxWorldDrawId = OwnerId + ":" + FlagFxLocalDrawId;

		// ---------------- 数值/时序（TodLibConstants.TICKS_PER_SECOND = 100） ----------------
		public const int TicksPerSecond = 100;
		public const int VanillaFlagBaseHealth = 270;
		public const int VanillaFlagBodyHealth = 1000;
		public const int VanillaFlagPailHealth = 1100;
		public const int Elite1BodyHealth = 3000;
		public const int Elite2BodyHealth = 1000;
		public const int Elite1BonusHealth = Elite1BodyHealth - VanillaFlagBaseHealth; // 2730
		public const int Elite2BonusHealth = Elite2BodyHealth - VanillaFlagBaseHealth; // 730
		public const int Elite1TintR = 48, Elite1TintG = 128, Elite1TintB = 64; // 深绿色

		public const int ConfusionIntervalTicks = 500;
		public const int ConfusionDurationTicks = 500;

		public const int DriveIntervalTicks = 500;
		public const int DriveRandomMovePercent = 25;
		public const int DriveStayPercent = 25;
		public const int DriveSelectivePercent = 50;
		public const int JalapenoThreatCooldownThresholdTicks = 2000;
		public const int RowScoreMowerBonus = 1000;
		public const int RowScoreWallnutBonus = 200;
		public const int RowScoreTallnutBonus = 400;
		public const int RowScorePumpkinBonus = 300;

		public const int DrumAuraIntervalTicks = 100;
		public const int DrumAuraContributionTicks = 180;
		public const int DrumAuraGraceTicks = 40;
		public const int DrumSelfSlowDurationTicks = 1000000000;
		public const float DrumZombieMultiplier = 2f;
		public const float DrumSelfMultiplier = 0.5f;
		private const string DrumSelfSlowMarkKey = "magic_edition:flag_zombie.drum_self_slow.v1";

		public const int AcidAuraIntervalTicks = 20;
		public const int AcidifiedDurationTicks = 120; // 约 1s，周期刷新避免临界过期
		public const int AcidDoTTickIntervalTicks = 10;
		public const float AcidZombieSpeedMultiplier = 0.75f;
		public const int AcidAuraContributionTicks = 160;

		public const int BloodMistIntervalTicks = 100;
		public const int BloodMistHealEveryCasts = 2; // 每 2 次 100tick 施法即 200ticks 治疗一次
		public const float BloodMistHealFraction = 0.15f;
		public const float BloodMistCostPercentPerSecond = 0.5f; // 每只实际被治疗的僵尸，每秒消耗施法者当前血量的 0.5%
		public const int BloodMistHealStatusDurationTicks = 320;
		public const int BloodSourceContributionTicks = 260;

		public const int HolyShieldIntervalTicks = 400;
		public const int HolyShieldDurationTicks = 300;
		public const float HolyShieldDamageFactor = 0.5f; // 最终伤害向上取整（至少1）

		public const int ExcommunicationIntervalTicks = 100;
		public const int ExcommunicationDurationTicks = 3000;
		public const int ExcommunicationSmiteDamage = 250;
		public const int ExcommunicationSourceContributionTicks = 280;
		public const int SmiteFxDurationTicks = 70;
		public const int ErosionStatusDurationTicks = 1000000000;

		public const int MindIntervalTicks = 200;
		public const int MindSelectionEveryCasts = 5; // 5 * 200 = 1000 ticks
		public const int MindDrivePeriodTicks = 200;
		public const int MindEffect2CooldownTicks = 3000;
		private const int GarlicYuckyHoldTimeTicks = 168; // 原版 GameConstants.YUCKI_HOLD_TIME（69+99）：大蒜反应到此时换行
		public const float MindSpeedMultiplier = 4f;
		public const int MindRoundTicks = 1000;
		public const int MindSpeedContributionTicks = MindRoundTicks;

		public const int BloodAcidIntervalTicks = 100;
		public const int BloodAcidSourceContributionTicks = 260;

		private const string VanillaFlagInitKey = "magic_edition:flag_zombie.vanilla_init.v1";
		private const string BloodDecaySourceTag = "magic_edition:flag_zombie.blood_mist_self_decay";
		private static readonly int[] EmptyInts = new int[0];

		// ===================== 反射缓存（公开行为 API 不足的宿主私有实现细节） =====================
		private static readonly Type sZombieT = typeof(ModZombieContext).Assembly.GetType("Lawn.Zombie");
		private static readonly Type sPlantT = typeof(ModPlantView).Assembly.GetType("Lawn.Plant");
		private static readonly Type sBoardT = typeof(ModBoardEventArgs).Assembly.GetType("Lawn.Board");
		private static readonly FieldInfo sZBodyHealth = ZField("mBodyHealth");
		private static readonly FieldInfo sZBodyMaxHealth = ZField("mBodyMaxHealth");
		private static readonly FieldInfo sZHelmType = ZField("mHelmType");
		private static readonly FieldInfo sZHelmHealth = ZField("mHelmHealth");
		private static readonly FieldInfo sZHelmMaxHealth = ZField("mHelmMaxHealth");
		private static readonly FieldInfo sZHasHelm = ZField("mHasHelm");
		private static readonly FieldInfo sZIsEating = ZField("mIsEating");
		private static readonly FieldInfo sZVelX = ZField("mVelX");
		private static readonly FieldInfo sZRow = ZField("mRow");
		private static readonly FieldInfo sZPosX = ZField("mPosX");
		private static readonly FieldInfo sZPosY = ZField("mPosY");
		private static readonly FieldInfo sZY = ZField("mY");
		private static readonly FieldInfo sZX = ZField("mX");
		private static readonly FieldInfo sZDead = ZField("mDead");
		private static readonly FieldInfo sZTargetPlant = ZField("mTargetPlantID");
		private static readonly FieldInfo sZYuckyFace = ZField("mYuckyFace");
		private static readonly FieldInfo sZYuckyFaceCounter = ZField("mYuckyFaceCounter");
		private static readonly FieldInfo sZYuckyToRow = ZField("mYuckyToRow");
		private static readonly FieldInfo sZYuckySwitchRowsLate = ZField("mYuckySwitchRowsLate");

		private static readonly FieldInfo sPHealth = PField("mPlantHealth");
		private static readonly FieldInfo sPMaxHealth = PField("mPlantMaxHealth");
		private static readonly FieldInfo sPDead = PField("mDead");
		private static readonly FieldInfo sPRow = PField("mRow");
		private static readonly FieldInfo sPCol = PField("mPlantCol");
		private static readonly FieldInfo sPSeedType = PField("mSeedType");
		private static readonly FieldInfo sPImitaterType = PField("mImitaterType");
		private static readonly FieldInfo sPState = PField("mState");
		private static readonly FieldInfo sPStateCountdown = PField("mStateCountdown");

		private static readonly MethodInfo sZIsDeadOrDying = sZombieT != null ? sZombieT.GetMethod("IsDeadOrDying", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly MethodInfo sZStopEating = sZombieT != null ? sZombieT.GetMethod("StopEating", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly MethodInfo sZStartWalkAnim = sZombieT != null ? sZombieT.GetMethod("StartWalkAnim", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(byte) }, null) : null;
		private static readonly MethodInfo sZUpdateAnimSpeed = sZombieT != null ? sZombieT.GetMethod("UpdateAnimSpeed", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly MethodInfo sZSetRow = sZombieT != null ? sZombieT.GetMethod("SetRow", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(int) }, null) : null;
		private static readonly MethodInfo sZGetPosYForRow = sZombieT != null ? sZombieT.GetMethod("GetPosYBasedOnRow", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(int) }, null) : null;
		private static readonly MethodInfo sZReanimShowPrefix = sZombieT != null ? sZombieT.GetMethod("ReanimShowPrefix", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(string), typeof(int) }, null) : null;
		private static readonly FieldInfo sZBodyReanim = ZField("mBodyReanimID");
		private static readonly MethodInfo sPPlayBodyReanim = sPlantT != null ? sPlantT.GetMethod("PlayBodyReanim", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(string), typeof(ReanimLoopType), typeof(byte), typeof(float) }, null) : null;
		private static readonly MethodInfo sPGetCost = sPlantT != null ? sPlantT.GetMethod("GetCost", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(SeedType), typeof(SeedType) }, null) : null;
		private static readonly object sPStateUmbrellaTriggered = sPState != null && sPState.FieldType.IsEnum ? Enum.Parse(sPState.FieldType, "STATE_UMBRELLA_TRIGGERED") : null;
		private static readonly object sPStateUmbrellaReflecting = sPState != null && sPState.FieldType.IsEnum ? Enum.Parse(sPState.FieldType, "STATE_UMBRELLA_REFLECTING") : null;

		private static readonly MethodInfo sBoardSwitchRow = sBoardT != null ? sBoardT.GetMethod("ZombieSwitchRow", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { sZombieT ?? typeof(object), typeof(int) }, null) : null;
		private static readonly MethodInfo sBoardRowCanHaveZombies = sBoardT != null ? sBoardT.GetMethod("RowCanHaveZombies", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(int) }, null) : null;
		private static readonly PropertyInfo sBoardActiveGridRows = sBoardT != null ? sBoardT.GetProperty("ActiveGridRows", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sBoardPlantRow = sBoardT != null ? sBoardT.GetField("mPlantRow", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sBoardSeedBank = sBoardT != null ? sBoardT.GetField("mSeedBank", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sBoardZombies = sBoardT != null ? sBoardT.GetField("mZombies", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly Type sSeedBankT = sBoardSeedBank != null ? sBoardSeedBank.FieldType : null;
		private static readonly FieldInfo sSeedBankPackets = sSeedBankT != null ? sSeedBankT.GetField("mSeedPackets", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly Type sSeedPacketT = sSeedBankPackets != null ? sSeedBankPackets.FieldType.GetElementType() : null;
		private static readonly FieldInfo sPacketType = sSeedPacketT != null ? sSeedPacketT.GetField("mPacketType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPacketImitaterType = sSeedPacketT != null ? sSeedPacketT.GetField("mImitaterType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPacketActive = sSeedPacketT != null ? sSeedPacketT.GetField("mActive", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPacketRefreshing = sSeedPacketT != null ? sSeedPacketT.GetField("mRefreshing", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPacketRefreshCounter = sSeedPacketT != null ? sSeedPacketT.GetField("mRefreshCounter", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPacketRefreshTime = sSeedPacketT != null ? sSeedPacketT.GetField("mRefreshTime", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;

		private static FieldInfo ZField(string name) { return sZombieT != null ? sZombieT.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null; }
		private static FieldInfo PField(string name) { return sPlantT != null ? sPlantT.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null; }

		private static T Get<T>(FieldInfo f, object obj, T fallback)
		{
			if (f == null || obj == null) return fallback;
			try { object v = f.GetValue(obj); return v is T ? (T)v : fallback; }
			catch { return fallback; }
		}

		private static void Set(FieldInfo f, object obj, object value)
		{
			if (f == null || obj == null) return;
			try { f.SetValue(obj, value); } catch { }
		}

		/// <summary>读取整型/枚举字段并统一转为 int（Get&lt;int&gt; 对装箱的枚举字段会误判类型而回退）。</summary>
		private static int GetInt(FieldInfo f, object obj, int fallback)
		{
			if (f == null || obj == null) return fallback;
			try
			{
				object v = f.GetValue(obj);
				return v == null ? fallback : Convert.ToInt32(v, CultureInfo.InvariantCulture);
			}
			catch { return fallback; }
		}

		private static object Invoke(object obj, MethodInfo m, params object[] args)
		{
			if (obj == null || m == null) return null;
			try { return m.Invoke(obj, args); }
			catch { return null; }
		}

		// ===================== 基础实体读取辅助 =====================
		private static int GetHealth(object zombie) { return Get(sZBodyHealth, zombie, 0); }
		private static int GetMaxHealth(object zombie) { return Get(sZBodyMaxHealth, zombie, 0); }
		private static float GetPosX(object zombie) { return Get(sZPosX, zombie, 0f); }
		private static bool IsZombieDeadFlag(object zombie) { return zombie == null || Get(sZDead, zombie, true); }

		private static bool IsDeadOrDying(object zombie)
		{
			if (zombie == null) return true;
			object r = Invoke(zombie, sZIsDeadOrDying);
			if (r is bool) return (bool)r;
			return Get(sZDead, zombie, true);
		}

		private static bool IsLivingZombie(object zombie)
		{
			if (zombie == null) return false;
			try { if (ModWaveApi.IsNonGameplayZombie(zombie)) return false; } catch { return false; }
			if (IsDeadOrDying(zombie)) return false;
			return GetHealth(zombie) > 0;
		}

		private static bool IsPlantDead(object plant) { return plant == null || Get(sPDead, plant, true); }
		private static int GetPlantHealth(object plant) { return plant == null ? 0 : Get(sPHealth, plant, 0); }
		private static int GetPlantMaxHealth(object plant) { return plant == null ? 0 : Get(sPMaxHealth, plant, 0); }
		private static int GetPlantRow(object plant) { return plant == null ? -1 : Get(sPRow, plant, -1); }
		private static int GetPlantCol(object plant) { return plant == null ? -1 : Get(sPCol, plant, -1); }

		private static string GetEntityString(object entity, string key)
		{
			try { return ModSaveApi.GetEntityData(entity, key); }
			catch { return null; }
		}

		private static void SetEntityString(object entity, string key, string value)
		{
			try { ModSaveApi.SetEntityData(entity, key, value); } catch { }
		}

		private static int SafeSaveId(object raw)
		{
			try { return ModSaveApi.GetEntitySaveId(raw); } catch { return -1; }
		}

		/// <summary>是否带有“禁增益/禁疗”类负面标记（本内容所有治疗/增益施加前统一查询）。</summary>
		private static bool IsBenefitBlocked(object entity)
		{
			if (entity == null) return true;
			try
			{
				if (ModStatusRegistry.IsBuffBlocked(entity)) return true;
				if (ModStatusRegistry.IsHealingBlocked(entity)) return true;
				if (ModStatusRegistry.HasStatus(entity, StrongLightErosionStatusId)) return true;
				if (ModStatusRegistry.HasStatus(entity, ExcommunicationStatusId)) return true;
			}
			catch { }
			return false;
		}

		private static int EffectiveSeedType(object plant)
		{
			int seed = GetInt(sPSeedType, plant, -1);
			if (seed == (int)SeedType.SEED_IMITATER)
			{
				int imit = GetInt(sPImitaterType, plant, (int)SeedType.SEED_NONE);
				if (imit != (int)SeedType.SEED_NONE) return imit;
			}
			return seed;
		}

		/// <summary>正常（未被魅惑）存活植物。绝罚/混乱/魅惑优先级的“正常植物”统一口径。</summary>
		private static bool IsNormalPlant(object plant)
		{
			if (IsPlantDead(plant) || GetPlantHealth(plant) <= 0) return false;
			try { if (ModPlantCharmApi.IsCharmed(plant)) return false; }
			catch { }
			return true;
		}

		private static bool IsUmbrellaPlant(object plant)
		{
			return plant != null && EffectiveSeedType(plant) == (int)SeedType.SEED_UMBRELLA;
		}

		internal static bool IsNutPrioritySeed(int seed)
		{
			return seed == (int)SeedType.SEED_WALLNUT
				|| seed == (int)SeedType.SEED_TALLNUT
				|| seed == (int)SeedType.SEED_PUMPKINSHELL
				|| seed == (int)SeedType.SEED_EXPLODE_O_NUT
				|| seed == (int)SeedType.SEED_GIANT_WALLNUT;
		}

		private static readonly Dictionary<int, int> sVanillaCostFallback = new Dictionary<int, int>
		{
			{ (int)SeedType.SEED_SUNFLOWER, 50 }, { (int)SeedType.SEED_PEASHOOTER, 100 }, { (int)SeedType.SEED_CHERRYBOMB, 150 },
			{ (int)SeedType.SEED_WALLNUT, 50 }, { (int)SeedType.SEED_POTATOMINE, 25 }, { (int)SeedType.SEED_SNOWPEA, 175 },
			{ (int)SeedType.SEED_CHOMPER, 150 }, { (int)SeedType.SEED_REPEATER, 200 }, { (int)SeedType.SEED_PUFFSHROOM, 0 },
			{ (int)SeedType.SEED_SUNSHROOM, 25 }, { (int)SeedType.SEED_FUMESHROOM, 75 }, { (int)SeedType.SEED_GRAVEBUSTER, 75 },
			{ (int)SeedType.SEED_HYPNOSHROOM, 75 }, { (int)SeedType.SEED_SCAREDYSHROOM, 25 }, { (int)SeedType.SEED_ICESHROOM, 75 },
			{ (int)SeedType.SEED_DOOMSHROOM, 125 }, { (int)SeedType.SEED_LILYPAD, 25 }, { (int)SeedType.SEED_SQUASH, 50 },
			{ (int)SeedType.SEED_THREEPEATER, 325 }, { (int)SeedType.SEED_TANGLEKELP, 25 }, { (int)SeedType.SEED_JALAPENO, 125 },
			{ (int)SeedType.SEED_SPIKEWEED, 100 }, { (int)SeedType.SEED_TORCHWOOD, 175 }, { (int)SeedType.SEED_TALLNUT, 125 },
			{ (int)SeedType.SEED_SEASHROOM, 0 }, { (int)SeedType.SEED_PLANTERN, 25 }, { (int)SeedType.SEED_CACTUS, 125 },
			{ (int)SeedType.SEED_BLOVER, 100 }, { (int)SeedType.SEED_SPLITPEA, 125 }, { (int)SeedType.SEED_STARFRUIT, 125 },
			{ (int)SeedType.SEED_PUMPKINSHELL, 125 }, { (int)SeedType.SEED_MAGNETSHROOM, 100 }, { (int)SeedType.SEED_CABBAGEPULT, 100 },
			{ (int)SeedType.SEED_FLOWERPOT, 25 }, { (int)SeedType.SEED_KERNELPULT, 100 }, { (int)SeedType.SEED_INSTANT_COFFEE, 75 },
			{ (int)SeedType.SEED_GARLIC, 50 }, { (int)SeedType.SEED_UMBRELLA, 100 }, { (int)SeedType.SEED_MARIGOLD, 50 },
			{ (int)SeedType.SEED_MELONPULT, 300 }, { (int)SeedType.SEED_GATLINGPEA, 250 }, { (int)SeedType.SEED_TWINSUNFLOWER, 150 },
			{ (int)SeedType.SEED_GLOOMSHROOM, 150 }, { (int)SeedType.SEED_CATTAIL, 225 }, { (int)SeedType.SEED_WINTERMELON, 200 },
			{ (int)SeedType.SEED_GOLD_MAGNET, 50 }, { (int)SeedType.SEED_SPIKEROCK, 125 }, { (int)SeedType.SEED_COBCANNON, 500 },
			{ (int)SeedType.SEED_IMITATER, 0 }
		};

		/// <summary>取植物阳光消耗：自定义植物读定义 Cost；原版优先走原版 Plant.GetCost（受游戏模式影响），失败用静态成本表兜底。</summary>
		internal static int GetPlantSunCost(object plant)
		{
			if (plant == null) return 0;
			int seed = GetInt(sPSeedType, plant, -1);
			if (seed < 0) return 0;
			try
			{
				if (ModContentRegistry.IsCustomPlant(seed))
				{
					ModPlantDefinition cd = ModContentRegistry.GetPlantDefinition(seed);
					if (cd != null) return Math.Max(0, cd.Cost);
				}
			}
			catch { }
			try
			{
				if (sPGetCost != null)
				{
					int imit = GetInt(sPImitaterType, plant, (int)SeedType.SEED_NONE);
					object seedEnum = seed == (int)SeedType.SEED_IMITATER && imit != (int)SeedType.SEED_NONE ? (object)Enum.ToObject(typeof(SeedType), imit) : Enum.ToObject(typeof(SeedType), seed);
					object r = sPGetCost.Invoke(null, new object[] { seedEnum, Enum.ToObject(typeof(SeedType), imit == (int)SeedType.SEED_NONE ? (int)SeedType.SEED_NONE : imit) });
					if (r is int && (int)r >= 0) return (int)r;
				}
			}
			catch { }
			int eff = EffectiveSeedType(plant);
			int cost;
			return sVanillaCostFallback.TryGetValue(eff, out cost) ? cost : 0;
		}

		// ===================== 运行时状态（按 raw 对象 + 存档 Id 区分对象池复用） =====================
		private sealed class RefComparer : IEqualityComparer<object>
		{
			public static readonly RefComparer Instance = new RefComparer();
			public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
			public int GetHashCode(object obj) { return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj); }
		}

		private sealed class CasterState
		{
			public object Board;
			public int EntityId = -1;
			public int BloodMistCasts;
			public int BloodAcidCasts;
			public int BloodMistHealCostExpireTick = -1;
			public readonly Dictionary<object, double> BloodMistHealCostRates = new Dictionary<object, double>(RefComparer.Instance);
			public int MindCastIndex; // 0..4；0 的这次施法为掷骰选择轮
			public int MindMode; // 0=无，1=效果1（高频驱使）持续到下次选择
			public int MindModeExpireTick;
			public int MindEffect2ReadyTick;
			public int MindFxMode; // 1=驱使脉冲，3=全屏4倍加速
			public int MindFxStartTick;
			public int MindFxExpireTick;
			public int MindCharmFxTick = -100000;
			public object MindCharmTarget;
			public int DriveFxTick = -100000;
			public readonly HashSet<object> ConfusedPlants = new HashSet<object>(RefComparer.Instance);

			public void ResetMembers(object board, int entityId)
			{
				Board = board; EntityId = entityId;
				BloodMistCasts = 0; BloodAcidCasts = 0;
				BloodMistHealCostExpireTick = -1; BloodMistHealCostRates.Clear();
				MindCastIndex = 0; MindMode = 0; MindModeExpireTick = 0; MindEffect2ReadyTick = 0;
				MindFxMode = 0; MindFxStartTick = 0; MindFxExpireTick = 0; MindCharmFxTick = -100000; MindCharmTarget = null;
				DriveFxTick = -100000;
				ConfusedPlants.Clear();
			}
		}

		private sealed class SpeedContribution
		{
			public object Source;
			public int SourceId;
			public float Multiplier;
			public int ExpireTick;
		}

		private sealed class SpeedRuntime
		{
			public object Board;
			public int EntityId = -1;
			public readonly Dictionary<object, SpeedContribution> Contributions = new Dictionary<object, SpeedContribution>(RefComparer.Instance);
			public void Reset(object board, int id) { Board = board; EntityId = id; Contributions.Clear(); }
		}

		private sealed class AuraSource
		{
			public object Board;
			public object Caster;
			public int EntityId;
			public int AcidExpireTick;
			public int BloodExpireTick;
			// 血酸雨合成法术专属标记：仅在有效期内绘制红雨并禁止该施法者血雾表现；与单独叠加的酸雨/血雾区分。
			public int BloodAcidExpireTick;
			public int JueFaExpireTick;
		}

		private sealed class SmiteFx
		{
			public object Board;
			public float DesignX;
			public float DesignY;
			public int StartTick;
			public int DurationTicks;
			public object TargetPlant;
		}

		/// <summary>一次由 MOD 驱使触发的原版大蒜反应：由原生 Zombie.Animate/UpdateYuckyFace 播放面部表情与行走换行，这里只校正目标方向。</summary>
		private sealed class GarlicDriveAnim
		{
			public object Board;
			public int DesiredRow;
			public int ElapsedTicks;
			public float OriginalVelocityX;
		}

		private static ConditionalWeakTable<object, CasterState> sStates = new ConditionalWeakTable<object, CasterState>();
		private static ConditionalWeakTable<object, GarlicDriveAnim> sDriveAnims = new ConditionalWeakTable<object, GarlicDriveAnim>();
		// 驱使是低频动作：仅在有进行中的换行动画时订阅 ZombieUpdated，最后一个动画结束立即退订，
		// 避免无驱使时为每只僵尸每帧走强类型事件桥接（事件参数/所有权激活等只是为了让回调立即 return）。
		private static int sDriveAnimCount;
		private static bool sDriveUpdateSubscribed;
		private static ConditionalWeakTable<object, SpeedRuntime> sSpeedRuntimes = new ConditionalWeakTable<object, SpeedRuntime>();
		private static readonly Dictionary<object, int> sConfusionRefCounts = new Dictionary<object, int>(RefComparer.Instance);
		private static readonly object sAuraGate = new object();
		private static readonly List<AuraSource> sAuraSources = new List<AuraSource>();
		private static readonly object sFxGate = new object();
		private static readonly List<SmiteFx> sSmiteFx = new List<SmiteFx>();

		[ThreadStatic] private static SpellBindingTriggers sLastBindingTrigger;

		private static bool sInitialized;
		private static bool sHooksBound;
		private static string sFxRegisteredNs = string.Empty;
		private static int sElite2ArchetypeId = -1;
		private static IDisposable sCastInterceptor;

		// 酸雨/血酸雨循环雨声：复用原版 FOLEY_RAIN（SOUND_RAIN 原始采样，非雷声）；仅由本内容持有一份实例并在天气结束时释放。
		private static readonly object sRainAudioGate = new object();
		private static bool sRainFoleyOwned;
		private static object sRainFoleyBoard;
		private static readonly Type sLawnAppType = typeof(ModDebugApi).Assembly.GetType("Lawn.LawnApp");
		private static readonly Type sFoleyType = typeof(ModDebugApi).Assembly.GetType("Sexy.TodLib.FoleyType");
		private static readonly object sRainFoleyValue = sFoleyType != null ? Enum.Parse(sFoleyType, "FOLEY_RAIN", false) : null;
		private static readonly FieldInfo sBoardAppField = sBoardT != null ? sBoardT.GetField("mApp", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sAppSoundSystemField = sLawnAppType != null ? sLawnAppType.GetField("mSoundSystem", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sAppBoardField = sLawnAppType != null ? sLawnAppType.GetField("mBoard", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly MethodInfo sAppPlayFoley = sLawnAppType != null && sFoleyType != null ? sLawnAppType.GetMethod("PlayFoley", BindingFlags.Public | BindingFlags.Instance, null, new[] { sFoleyType }, null) : null;
		private static readonly MethodInfo sSoundStopFoley = sAppSoundSystemField != null && sFoleyType != null ? sAppSoundSystemField.FieldType.GetMethod("StopFoley", BindingFlags.Public | BindingFlags.Instance, null, new[] { sFoleyType }, null) : null;
		private static readonly MethodInfo sSoundIsFoleyPlaying = sAppSoundSystemField != null && sFoleyType != null ? sAppSoundSystemField.FieldType.GetMethod("IsFoleyPlaying", BindingFlags.Public | BindingFlags.Instance, null, new[] { sFoleyType }, null) : null;

		// ===================== 初始化 / 清理 =====================
		public static void Initialize()
		{
			// 注册表可被其它套件/热重载清理：照常幂等重注册定义（与普通/路障内容一致），仅首次清空运行态。
			// 事件/拦截器只在未绑定（首次或 Shutdown 后）时订阅，避免重复 Initialize 叠加回调。
			if (!sInitialized)
			{
				lock (sAuraGate) sAuraSources.Clear();
				lock (sRainAudioGate) { sRainFoleyOwned = false; sRainFoleyBoard = null; }
				lock (sFxGate) sSmiteFx.Clear();
				sConfusionRefCounts.Clear();
				sStates = new ConditionalWeakTable<object, CasterState>();
				sDriveAnims = new ConditionalWeakTable<object, GarlicDriveAnim>();
				sSpeedRuntimes = new ConditionalWeakTable<object, SpeedRuntime>();
				sDriveAnimCount = 0;
			}
			RegisterStatuses();
			RegisterSpells();
			RegisterRolledSpellAttachments();
			RegisterRecipes();
			RegisterArchetypes();
			RegisterDefaultZombieSpellRule();
			if (!sHooksBound)
			{
				try
				{
					using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
					{
						ModLevelEventApi.ZombieDied += OnZombieDied;
						ModZombieDamageApi.ZombieTakingDamage += OnZombieTakingDamage;
						ModLevelEventApi.LevelWon += OnFlagLevelEnded;
						ModLevelEventApi.LevelLost += OnFlagLevelEnded;
						sCastInterceptor = SpellInterceptorPipeline.Register(SpellInterceptorStage.PreCast, OnPlantSpellPreCast, 0);
					}
					sHooksBound = true;
				}
				catch (Exception ex) { SpellLogger.Warn("[flag-zombie] event/interceptor subscribe failed: " + ex.Message); }
			}
			sInitialized = true;
		}

		private static readonly string[] sAllBaseSpellIds = new string[]
		{
			SpellConfusion, SpellDrive, SpellDrum, SpellAcidRain, SpellBloodMist, SpellHolyShield, SpellExcommunication
		};
		private static readonly string[] sAllProductSpellIds = new string[] { SpellMindManipulation, SpellBloodAcidRain };
		private static readonly string[] sAllSpellIds = new string[]
		{
			SpellConfusion, SpellDrive, SpellDrum, SpellAcidRain, SpellBloodMist, SpellHolyShield, SpellExcommunication, SpellMindManipulation, SpellBloodAcidRain
		};
		private static readonly string[] sAllStatusIds = new string[]
		{
			ConfusionStatusId, AcidifiedStatusId, BloodMistHealStatusId, HolyShieldStatusId, StrongLightErosionStatusId,
			ExcommunicationStatusId, DrumSpeedStatusId, DrumSelfSlowStatusId
		};

		public static void Shutdown()
		{
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_FLAG); } catch { }
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
				{
					ModLevelEventApi.ZombieDied -= OnZombieDied;
					ModLevelEventApi.ZombieUpdated -= OnZombieUpdated;
					ModZombieDamageApi.ZombieTakingDamage -= OnZombieTakingDamage;
					ModLevelEventApi.LevelWon -= OnFlagLevelEnded;
					ModLevelEventApi.LevelLost -= OnFlagLevelEnded;
				}
			}
			catch { }
			// 卸载/热重载/整局退出：立刻停掉由本内容启动的雨声，不能等到下一次绘制。
			StopOwnedRainFoley();
			sDriveUpdateSubscribed = false;
			sDriveAnimCount = 0;
			try { if (sCastInterceptor != null) sCastInterceptor.Dispose(); } catch { }
			sCastInterceptor = null;
			sHooksBound = false;
			foreach (string id in new string[] { Elite1Id, Elite2Id })
			{
				try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { }
			}
			foreach (string id in new string[] { RecipeMindManipulation, RecipeBloodAcidRain })
			{
				try { SpellFusion.UnregisterRecipe(id); } catch { }
			}
			foreach (string id in sAllSpellIds)
			{
				try { ZombieSpellRollModule.UnregisterSpellAttachment(id); } catch { }
				try { MagicSpellCatalog.Unregister(id); } catch { }
				try { SpellBindings.UnregisterPersistFactory(BindingPersistId(id)); } catch { }
			}
			try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sFxRegisteredNs) ? sFxRegisteredNs : FlagFxWorldDrawId); } catch { }
			sFxRegisteredNs = string.Empty;
			foreach (string id in sAllStatusIds)
			{
				try { ModStatusRegistry.UnregisterStatus(id); } catch { }
			}
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
			lock (sAuraGate) sAuraSources.Clear();
			lock (sFxGate) sSmiteFx.Clear();
			sConfusionRefCounts.Clear();
			sStates = new ConditionalWeakTable<object, CasterState>();
			sSpeedRuntimes = new ConditionalWeakTable<object, SpeedRuntime>();
			sElite2ArchetypeId = -1;
			sInitialized = false;
		}

		// ===================== 状态注册（全部效果通过宿主通用状态系统） =====================
		private static void RegisterStatuses()
		{
			using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
			{
				// 混乱：只注册 ModStatusDefinition，BlocksPlantTargeting=true 由宿主索敌/开火管线读取；不写 Plant 私有字段、不建自建植物标记。
				ModStatusDefinition confusion = new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = ConfusionStatusId, Name = "混乱（失去索敌）",
					TargetEntity = ModStatusTarget.Plant, Polarity = ModStatusPolarity.Debuff,
					DurationTicks = ConfusionDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, TintR = 214, TintG = 156, TintB = 242, PersistAcrossSave = false,
					BlocksPlantTargeting = true
				};
				ModStatusRegistry.RegisterStatus(confusion);

				// 酸化（仅酸雨使用；血酸雨的僵尸不酸化）：每 10ticks 扣 1 HP；植物与僵尸的作用速度均 ×0.75；不叠加。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = AcidifiedStatusId, Name = "酸化（酸雨）",
					TargetEntity = ModStatusTarget.Both, Polarity = ModStatusPolarity.Debuff,
					DurationTicks = AcidifiedDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					TickIntervalTicks = AcidDoTTickIntervalTicks,
					DamagePerTickResolver = ctx => 1f,
					SpeedMultiplier = 1f, SpeedMultiplierResolver = ResolveAcidifiedSpeed,
					AffectsSpeed = true, AffectsLogicUpdates = false,
					TintR = 190, TintG = 232, TintB = 128, PersistAcrossSave = false
				});

				// 血雾治疗（表现/增益标记）：实际 15% 当前生命恢复由法术每 200ticks 手动计算，避免多来源同状态重复治疗。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = BloodMistHealStatusId, Name = "血雾治疗",
					TargetEntity = ModStatusTarget.Zombie, Polarity = ModStatusPolarity.Buff,
					DurationTicks = BloodMistHealStatusDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, TintR = 255, TintG = 182, TintB = 196, PersistAcrossSave = false
				});

				// 圣盾：减伤在 ModZombieDamageApi.ZombieTakingDamage 事件中按“拥有该状态”结算。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = HolyShieldStatusId, Name = "圣盾",
					TargetEntity = ModStatusTarget.Zombie, Polarity = ModStatusPolarity.Buff,
					DurationTicks = HolyShieldDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, PersistAcrossSave = false
				});

				// 圣光侵蚀：施法者自身禁疗/禁增益（宿主 ApplyStatus 自动拒绝 IsBuff 状态，周期治疗自动跳过）；存活期间刷新，死亡由行为清理。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = StrongLightErosionStatusId, Name = "圣光侵蚀",
					TargetEntity = ModStatusTarget.Zombie, Polarity = ModStatusPolarity.Debuff,
					DurationTicks = ErosionStatusDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, PersistAcrossSave = true,
					BlocksHealing = true, BlocksBuffs = true
				});

				// 绝罚（植物）：30s 内禁疗/禁增益/禁施法（BlocksPlantCasting 为主；另在 MagicLib PreCast 拦截器二次保险）。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = ExcommunicationStatusId, Name = "绝罚",
					TargetEntity = ModStatusTarget.Plant, Polarity = ModStatusPolarity.Debuff,
					DurationTicks = ExcommunicationDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, TintR = 168, TintG = 132, TintB = 180, PersistAcrossSave = true,
					BlocksPlantCasting = true, BlocksHealing = true, BlocksBuffs = true
				});

				// 鼓动/心灵效果3 共用的加速光环状态：解析器取该僵尸所有活跃来源中的最高倍率（2x 或 4x），多来源不叠乘。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = DrumSpeedStatusId, Name = "鼓动加速",
					TargetEntity = ModStatusTarget.Zombie, Polarity = ModStatusPolarity.Buff,
					DurationTicks = DrumAuraContributionTicks + DrumAuraGraceTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = 1f, SpeedMultiplierResolver = ResolveDrumSpeed, PersistAcrossSave = false
					, AffectsSpeed = true, AffectsLogicUpdates = false
				});

				// 鼓动反噬：自身速度 ×0.5，只施加一次（实体 KV 标记 + 持久状态），与其它倍率乘算。
				ModStatusRegistry.RegisterStatus(new ModStatusDefinition
				{
					OwnerId = OwnerId, Id = DrumSelfSlowStatusId, Name = "鼓动·自身迟缓",
					TargetEntity = ModStatusTarget.Zombie, Polarity = ModStatusPolarity.Debuff,
					DurationTicks = DrumSelfSlowDurationTicks, MaxStacks = 1, StackMode = ModStatusStackMode.Refresh,
					SpeedMultiplier = DrumSelfMultiplier, PersistAcrossSave = true
					, AffectsSpeed = true, AffectsLogicUpdates = false
				});
			}
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
				{
					sFxRegisteredNs = ModWorldRenderOrderApi.Register(FlagFxLocalDrawId, ModWorldRenderLayer.Top, DrawFlagWorldCallback, false);
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] world fx register failed: " + ex.Message); }
		}

		private static float ResolveAcidifiedSpeed(ModStatusContext ctx)
		{
			if (ctx == null) return 1f;
			// 酸化对植物的行动/攻击/生产速率与僵尸移速同等削弱 25%；宿主植物 BeforePlantUpdate 与僵尸 BeforeZombieUpdate 共用状态速度解析。
			return AcidZombieSpeedMultiplier;
		}

		private static void SafeCast(string spellId, SpellContext ctx, Action<SpellContext> body)
		{
			try { if (ctx != null && body != null) body(ctx); }
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] cast " + spellId + " failed: " + ex.Message); }
		}

		private static SpellDefinition NewPassiveSpell(string id, string name, SpellSchoolKind school, string schoolId, Action<SpellContext> action)
		{
			return new SpellDefinition
			{
				OwnerId = OwnerId, Id = id, Name = name,
				School = school, SchoolId = schoolId,
				Weight = 1f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => SafeCast(id, ctx, action))
			};
		}

		private static void RegisterSpells()
		{
			// 基础 7 个：权重均为 1；法强按设计表显式设置。
			SpellDefinition confusion = NewPassiveSpell(SpellConfusion, "混乱", SpellSchoolKind.Spirit, "mind", CastConfusion);
			confusion.Power = 1.5f;
			MagicSpellCatalog.Register(confusion);

			SpellDefinition drive = NewPassiveSpell(SpellDrive, "驱使", SpellSchoolKind.Spirit, "mind", CastDrive);
			drive.Power = 1.5f;
			MagicSpellCatalog.Register(drive);

			SpellDefinition drum = NewPassiveSpell(SpellDrum, "鼓动", SpellSchoolKind.Spirit, "mind", CastDrumAura);
			drum.Power = 1.5f;
			MagicSpellCatalog.Register(drum);

			// 设计稿派系“天气/weather”：MagicSchools 内置注册独立天气派系（不再借用 water）。
			SpellDefinition acid = NewPassiveSpell(SpellAcidRain, "酸雨", SpellSchoolKind.Nature, "weather", CastAcidRain);
			acid.Power = 1.2f;
			MagicSpellCatalog.Register(acid);

			// 设计稿“血雾”：映射到已注册的 flesh（血肉）。
			SpellDefinition blood = NewPassiveSpell(SpellBloodMist, "血雾", SpellSchoolKind.Curse, "flesh", CastBloodMist);
			blood.Power = 1.5f;
			MagicSpellCatalog.Register(blood);

			// 圣盾/绝罚：映射到已注册的 holy_light（圣光）。
			SpellDefinition shield = NewPassiveSpell(SpellHolyShield, "圣盾", SpellSchoolKind.Light, "holy_light", CastHolyShield);
			shield.Power = 2f;
			MagicSpellCatalog.Register(shield);

			SpellDefinition juefa = NewPassiveSpell(SpellExcommunication, "绝罚", SpellSchoolKind.Light, "holy_light", CastExcommunicationMaintenance);
			juefa.Power = 4f;
			MagicSpellCatalog.Register(juefa);

			// 合成产物：不设置 Power（由 SpellFusion 按原料自动推断）；Weight=1；不进入任何随机抽取池。
			// SpellFusion.RegisterRecipe 会把产物派系转为 comprehensive/FusionOnly，这里只作注册占位。
			MagicSpellCatalog.Register(NewPassiveSpell(SpellMindManipulation, "心灵操纵", SpellSchoolKind.Spirit, "mind", CastMindManipulation));
			MagicSpellCatalog.Register(NewPassiveSpell(SpellBloodAcidRain, "血酸雨", SpellSchoolKind.Curse, "flesh", CastBloodAcidRain));
		}

		private static void RegisterRecipes()
		{
			SpellFusion.RegisterRecipe(new SpellFusionRecipe
			{
				Id = RecipeMindManipulation, OwnerId = OwnerId,
				Materials = new List<string> { SpellConfusion, SpellDrive, SpellDrum },
				ResultSpellId = SpellMindManipulation,
				EnableOnLoadout = true,
				EnableOnBinding = true,
				// 同一僵尸同时拥有混乱+驱使+鼓动（如旗帜本体抽中三者）时合成；产物固定每 200ticks 运行一次内部状态机（5 次 = 1000ticks 一轮）。
				ProductBindingTweaks = opt => TweakProductBinding(opt, SpellMindManipulation, MindIntervalTicks)
			});
			SpellFusion.RegisterRecipe(new SpellFusionRecipe
			{
				Id = RecipeBloodAcidRain, OwnerId = OwnerId,
				Materials = new List<string> { SpellAcidRain, SpellBloodMist },
				ResultSpellId = SpellBloodAcidRain,
				EnableOnLoadout = true,
				EnableOnBinding = true,
				// 精英1 同时持有酸雨+血雾时合成；产物固定每 100ticks 运行（奇数/偶数分频自伤与治疗）。
				ProductBindingTweaks = opt => TweakProductBinding(opt, SpellBloodAcidRain, BloodAcidIntervalTicks)
			});
		}

		private static void TweakProductBinding(SpellBindingOptions opt, string productSpellId, int intervalTicks)
		{
			if (opt == null) return;
			opt.Triggers = SpellBindingTriggers.Interval;
			opt.IntervalTicks = intervalTicks;
			opt.InitialDelayTicks = 0;
			opt.JitterTicks = 0;
			opt.MaxCasts = 0;
			opt.CooldownTicks = 0;
			opt.ConditionIntervalTicks = 10;
			opt.PersistId = BindingPersistId(productSpellId);
			opt.PersistAcrossSave = true;
			opt.Conditions = new List<Func<SpellBindingContext, bool>>();
			opt.ConditionIds = new List<string>();
			opt.AimFactory = BuildBindingAim;
			opt.CasterFactory = BoundCasterFactory;
			opt.BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; };
			opt.AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; };
			opt.Selector = null;
		}

		private static void RegisterArchetypes()
		{
			FlagZombieBehaviour vanillaFlag = new FlagZombieBehaviour(FlagZombieKind.VanillaFlag);
			ModVanillaObjectApi.RegisterZombieBehaviour((int)ZombieType.ZOMBIE_FLAG, vanillaFlag);

			// 精英1：基础类型 ZOMBIE_FLAG、无原生头盔、深绿着色、3000 本体；速度在行为内固定为 0（保留啃咬）。
			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "flag_zombie_elite1", Name = "旗帜僵尸精英1",
				BaseZombieType = (int)ZombieType.ZOMBIE_FLAG,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 1000,
				BonusHealth = Elite1BonusHealth,
				OriginalHelmType = HelmType.HELMTYPE_NONE, OriginalHelmHealth = 0,
				TintR = Elite1TintR, TintG = Elite1TintG, TintB = Elite1TintB, TintA = 255,
				Behaviour = new FlagZombieBehaviour(FlagZombieKind.Elite1)
			}, OwnerId);

			// 精英2：基础类型 ZOMBIE_FLAG、无原生头盔、本体 1000、默认着色；黄色光圈由世界绘制回调实时渲染。
			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "flag_zombie_elite2", Name = "旗帜僵尸精英2",
				BaseZombieType = (int)ZombieType.ZOMBIE_FLAG,
				ZombiePoints = 0, ElitePoints = 4, ZombieWeight = 500,
				BonusHealth = Elite2BonusHealth,
				OriginalHelmType = HelmType.HELMTYPE_NONE, OriginalHelmHealth = 0,
				TintR = 255, TintG = 255, TintB = 255, TintA = 255,
				Behaviour = new FlagZombieBehaviour(FlagZombieKind.Elite2)
			}, OwnerId);

			try { sElite2ArchetypeId = ModContentRegistry.GetZombieArchetypeId(Elite2Id); } catch { sElite2ArchetypeId = -1; }
			EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id);
		}

		private static void RegisterDefaultZombieSpellRule()
		{
			// 旗帜本体（vanilla ZOMBIE_FLAG）随机抽取池：混乱、驱使、鼓动；合成产物 心灵操纵 不进入抽取池。
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_FLAG, BuildDrawRule(SpellConfusion, SpellDrive, SpellDrum));
			int elite1Arch = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
			if (elite1Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite1Arch, BuildDrawRule(SpellAcidRain, SpellBloodMist));
			int elite2Arch = ModContentRegistry.GetZombieArchetypeId(Elite2Id);
			if (elite2Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite2Arch, BuildDrawRule(SpellHolyShield, SpellExcommunication));
		}

		/// <summary>候选池完全沿用 ZombieSpellRollModule.CreateDefault 的链式概率/权重/默认费用规则，只替换候选法术列表。</summary>
		private static ZombieSpellRollRule BuildDrawRule(params string[] spellIds)
		{
			ZombieSpellRollRule rule = ZombieSpellRollRule.CreateDefault();
			rule.Spells = new List<ZombieSpellPoolEntry>();
			if (spellIds != null)
			{
				for (int i = 0; i < spellIds.Length; i++) rule.Spells.Add(new ZombieSpellPoolEntry(spellIds[i], 1f));
			}
			return rule;
		}

		// ===================== 抽中挂载 / 持久化工厂 / 绑定 =====================
		private static int IntervalForSpell(string spellId)
		{
			switch (spellId)
			{
				case SpellConfusion: return ConfusionIntervalTicks;
				case SpellDrive: return DriveIntervalTicks;
				case SpellDrum: return DrumAuraIntervalTicks;
				case SpellAcidRain: return AcidAuraIntervalTicks;
				case SpellBloodMist: return BloodMistIntervalTicks;
				case SpellHolyShield: return HolyShieldIntervalTicks;
				case SpellExcommunication: return ExcommunicationIntervalTicks;
				case SpellMindManipulation: return MindIntervalTicks;
				case SpellBloodAcidRain: return BloodAcidIntervalTicks;
				default: return 0;
			}
		}

		private static bool IsOurSpell(string spellId)
		{
			for (int i = 0; i < sAllSpellIds.Length; i++)
				if (string.Equals(sAllSpellIds[i], spellId, StringComparison.OrdinalIgnoreCase)) return true;
			return false;
		}

		private static void RegisterRolledSpellAttachments()
		{
			// 所有基础与合成法术都注册抽取附加器（合成产物本身不在任何候选池内，仅用于绑定成品/读档恢复/直接授予）。
			for (int i = 0; i < sAllSpellIds.Length; i++)
				ZombieSpellRollModule.RegisterSpellAttachment(sAllSpellIds[i], AttachRolledSpell);
			// 读档恢复：内容初始化即注册每个法术的持久化工厂，参数与运行期 CreateBindingOptions 完全一致。
			for (int i = 0; i < sAllSpellIds.Length; i++)
			{
				string id = sAllSpellIds[i];
				RegisterZombieBindingPersistFactory(id, IntervalForSpell(id));
			}
		}

		private static string BindingPersistId(string spellId) { return "magic_edition:flag_zombie:" + spellId; }

		private sealed class BoundRawCaster : SpellCaster
		{
			public SpellTarget Target;
			public override bool IsAlive { get { return this.Target.IsValid; } }
			public override SpellTarget Entity { get { return this.Target; } }
			public override SpellFaction Faction { get { return SpellFaction.Zombie; } }
			public override IEnumerable<SpellTarget> Entities { get { yield return this.Target; } }
		}

		private static SpellCaster BoundCasterFactory(SpellBindingContext c)
		{
			if (c == null || c.Bound.Kind != SpellEntityKind.Zombie || c.Bound.Zombie.Zombie == null) return null;
			return new BoundRawCaster { Target = c.Bound };
		}

		private static SpellBindingOptions CreateBindingOptions(string spellId, int intervalTicks, int initialDelayTicks)
		{
			SpellBindingOptions opts = new SpellBindingOptions
			{
				Triggers = SpellBindingTriggers.Interval,
				IntervalTicks = intervalTicks,
				InitialDelayTicks = initialDelayTicks,
				MaxCasts = 0,
				PersistId = BindingPersistId(spellId),
				ConditionIntervalTicks = 10,
				PersistAcrossSave = true,
				AimFactory = BuildBindingAim,
				CasterFactory = BoundCasterFactory,
				BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
				AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; }
			};
			return opts;
		}

		private static void RegisterZombieBindingPersistFactory(string spellId, int intervalTicks)
		{
			string persistId = BindingPersistId(spellId);
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
				{
					SpellBindings.RegisterPersistFactory(persistId, rc => CreateBindingOptions(spellId, intervalTicks, 0));
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] binding persist factory register failed (" + persistId + "): " + ex.Message); }
		}

		private static bool AttachRolledSpell(object board, object zombie, SpellDefinition def)
		{
			if (def == null || !IsOurSpell(def.Id)) return false;
			int interval = IntervalForSpell(def.Id);
			if (interval <= 0) return false;
			return BindSpell(board, zombie, def.Id, SpellBindingTriggers.Interval, interval, 0) != null;
		}

		private static SpellBindingHandle BindSpell(object board, object zombie, string spellId, SpellBindingTriggers triggers,
			int intervalTicks, int initialDelayTicks)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return null;
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def == null) return null;
			SpellTarget target = FindTarget(board, zombie);
			if (!target.IsValid) return null;
			using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
			{
				SpellBindingOptions opts = CreateBindingOptions(spellId, intervalTicks, initialDelayTicks);
				if ((triggers & SpellBindingTriggers.Interval) != 0)
					return SpellBindings.BindInterval(board, target, def, Math.Max(1, intervalTicks), opts);
				return SpellBindings.Bind(board, target, def, opts);
			}
		}

		private static SpellTarget FindTarget(object board, object rawZombie)
		{
			if (board == null || rawZombie == null) return default(SpellTarget);
			ModZombieView[] views = ModSceneApi.GetZombies(board, true);
			for (int i = 0; i < views.Length; i++)
			{
				if (ReferenceEquals(views[i].Zombie, rawZombie)) return SpellTarget.FromZombie(views[i]);
			}
			return default(SpellTarget);
		}

		private static object FindRawZombie(SpellTarget target, object board)
		{
			if (target.Kind == SpellEntityKind.Zombie && target.Zombie.Zombie != null) return target.Zombie.Zombie;
			return null;
		}

		private static object RawZombieOf(SpellContext ctx)
		{
			if (ctx == null || ctx.Cast == null || ctx.Cast.Casters == null) return null;
			for (int i = 0; i < ctx.Cast.Casters.Count; i++)
			{
				SpellCaster c = ctx.Cast.Casters[i];
				if (c == null) continue;
				foreach (SpellTarget t in c.Entities)
				{
					object raw = FindRawZombie(t, ctx.TheBoard);
					if (raw != null) return raw;
				}
			}
			return null;
		}

		/// <summary>绑定瞄点工厂：从 Bound 持有的原始僵尸取行列；与持久化工厂、产物绑定调整保持同一套参数。</summary>
		public static SpellAimPoint BuildBindingAim(SpellBindingContext c)
		{
			if (c == null) return SpellAimPoint.None;
			sLastBindingTrigger = c.Trigger;
			object raw = FindRawZombie(c.Bound, c.BoardObject);
			if (raw == null) return SpellAimPoint.None;
			try
			{
				int rows = Math.Max(1, ModNativeWorldApi.GetGridRows(c.BoardObject));
				int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(c.BoardObject));
				int row = Get(sZRow, raw, -1);
				float x = GetPosX(raw);
				int col = ModNativeWorldApi.DesignPixelToGridX(c.BoardObject, x, 0f);
				if (row < 0) row = 0;
				if (row >= rows) row = rows - 1;
				if (col < 0) col = 0;
				if (col >= cols) col = cols - 1;
				return SpellAimPoint.FromCell(row, col, 0f, 0f);
			}
			catch { return SpellAimPoint.None; }
		}

		// ===================== 行为：旗帜本体增强 + 精英1/2 =====================
		private enum FlagZombieKind { VanillaFlag, Elite1, Elite2 }

		private sealed class FlagZombieBehaviour : ModZombieBehaviour
		{
			private readonly FlagZombieKind mKind;
			public FlagZombieBehaviour(FlagZombieKind kind) { mKind = kind; }

			public override void OnSpawn(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				object z = theCtx.Zombie;
				if (mKind == FlagZombieKind.VanillaFlag)
				{
					// 仅纯原版旗帜（未转精英原型）走这里：本体 1000 + 标准原版铁桶 1100，保留旗帜本体/旗杆附件不替换。
					bool restored = string.Equals(GetEntityString(z, VanillaFlagInitKey), "1", StringComparison.Ordinal);
					if (!restored)
					{
						Set(sZBodyMaxHealth, z, VanillaFlagBodyHealth);
						Set(sZBodyHealth, z, VanillaFlagBodyHealth);
						Set(sZHelmType, z, Enum.ToObject(sZHelmType.FieldType, (int)HelmType.HELMTYPE_PAIL));
						Set(sZHelmHealth, z, VanillaFlagPailHealth);
						Set(sZHelmMaxHealth, z, VanillaFlagPailHealth);
						Set(sZHasHelm, z, true);
						SetEntityString(z, VanillaFlagInitKey, "1");
					}
					else
					{
						// 读档/热重载重建：只补上限与外观，不回满已受伤的生命/铁桶耐久。
						Set(sZBodyMaxHealth, z, VanillaFlagBodyHealth);
						int body = GetHealth(z);
						if (body > VanillaFlagBodyHealth) Set(sZBodyHealth, z, VanillaFlagBodyHealth);
						try
						{
							if (sZHelmType != null && Equals(sZHelmType.GetValue(z), Enum.ToObject(sZHelmType.FieldType, (int)HelmType.HELMTYPE_PAIL)))
							{
								Set(sZHelmMaxHealth, z, VanillaFlagPailHealth);
								if (Get(sZHasHelm, z, false) && Get(sZHelmHealth, z, 0) > 0) ApplyVanillaFlagPailVisual(z);
							}
						}
						catch { }
					}
					ApplyVanillaFlagPailVisual(z);
				}
				else if (mKind == FlagZombieKind.Elite1)
				{
					// 站立不动：基础移速固定 0（仍保留原版啃咬判定/动画）；血量由原型 BonusHealth=3000-270 提供。
					Set(sZVelX, z, 0f);
					Invoke(z, sZUpdateAnimSpeed);
				}
			}

			public override void OnUpdate(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				if (theCtx.IsDead || IsDeadOrDying(theCtx.Zombie)) return;
				object z = theCtx.Zombie;
				if (mKind == FlagZombieKind.VanillaFlag)
				{
					// 原版绘制/SetupReanimLayers 可能重置轨道可见性；铁桶存在时每帧重申标准原版桶外观。
					if (Get(sZHasHelm, z, false) && Get(sZHelmHealth, z, 0) > 0)
					{
						try
						{
							if (sZHelmType != null && Equals(sZHelmType.GetValue(z), Enum.ToObject(sZHelmType.FieldType, (int)HelmType.HELMTYPE_PAIL)))
								ApplyVanillaFlagPailVisual(z);
						}
						catch { }
					}
				}
				else if (mKind == FlagZombieKind.Elite1)
				{
					Set(sZVelX, z, 0f);
				}
			}

			public override void OnDeath(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null) return;
				CleanupCasterOnDeath(theCtx.Zombie);
			}
		}

		/// <summary>让原版桶轨道可见并隐藏头发，保持旗帜手持附件不变；桶的耐久三段外观由原版受伤流程/同路径轨道控制。</summary>
		private static void ApplyVanillaFlagPailVisual(object zombie)
		{
			if (zombie == null || sZReanimShowPrefix == null) return;
			try
			{
				sZReanimShowPrefix.Invoke(zombie, new object[] { "anim_bucket", 0 });
				sZReanimShowPrefix.Invoke(zombie, new object[] { "anim_hair", -1 });
			}
			catch { }
		}

		// ===================== 运行时状态辅助 =====================
		private static CasterState GetCasterState(object zombie, object board)
		{
			int id = SafeSaveId(zombie);
			CasterState st = sStates.GetOrCreateValue(zombie);
			if (st.Board == null) { st.Board = board; st.EntityId = id; return st; }
			if (!ReferenceEquals(st.Board, board) || st.EntityId != id)
			{
				ReleaseConfusion(st);
				st.ResetMembers(board, id);
			}
			return st;
		}

		/// <summary>施法者死亡（由旗帜僵尸行为 OnDeath 调用）：立即撤回混乱、绝罚光环源、圣光侵蚀并停用加速贡献。</summary>
		private static void CleanupCasterOnDeath(object zombie)
		{
			if (zombie == null) return;
			try
			{
				CasterState st;
				if (sStates.TryGetValue(zombie, out st) && st != null)
				{
					ReleaseConfusion(st);
					st.ResetMembers(st.Board, -2);
				}
				DeactivateAurasOf(zombie);
				try { if (ModStatusRegistry.HasStatus(zombie, StrongLightErosionStatusId)) ModStatusRegistry.RemoveStatus(zombie, StrongLightErosionStatusId); } catch { }
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] caster death cleanup failed: " + ex.Message); }
		}

		private static void ReleaseConfusion(CasterState st)
		{
			if (st == null || st.ConfusedPlants.Count == 0) return;
			foreach (object plant in st.ConfusedPlants)
			{
				if (plant == null) continue;
				int count;
				if (!sConfusionRefCounts.TryGetValue(plant, out count)) continue;
				if (count <= 1)
				{
					sConfusionRefCounts.Remove(plant);
					try { ModStatusRegistry.RemoveStatus(plant, ConfusionStatusId); } catch { }
				}
				else
				{
					sConfusionRefCounts[plant] = count - 1;
				}
			}
			st.ConfusedPlants.Clear();
		}

		private static void AddConfusedPlant(CasterState st, object plant, object caster, int durationTicks)
		{
			if (st == null || plant == null) return;
			if (st.ConfusedPlants.Add(plant))
			{
				int count;
				sConfusionRefCounts.TryGetValue(plant, out count);
				sConfusionRefCounts[plant] = count + 1;
			}
			try { ModStatusRegistry.ApplyStatus(plant, ConfusionStatusId, durationTicks, 1, caster); } catch { }
		}

		private static SpeedRuntime GetSpeedRuntime(object zombie, object board)
		{
			int id = SafeSaveId(zombie);
			SpeedRuntime rt = sSpeedRuntimes.GetOrCreateValue(zombie);
			if (rt.Board == null) { rt.Board = board; rt.EntityId = id; return rt; }
			if (!ReferenceEquals(rt.Board, board) || rt.EntityId != id) rt.Reset(board, id);
			return rt;
		}

		private static bool IsSpeedSourceAlive(object source, int sourceId)
		{
			if (source == null) return false;
			if (ModWaveApi.IsNonGameplayZombie(source)) return false;
			if (IsDeadOrDying(source)) return false;
			if (GetHealth(source) <= 0) return false;
			if (sourceId >= 0 && SafeSaveId(source) != sourceId) return false;
			return true;
		}

		private static void PruneSpeedContributions(SpeedRuntime rt, int now)
		{
			if (rt == null || rt.Contributions.Count == 0) return;
			List<object> dead = null;
			foreach (KeyValuePair<object, SpeedContribution> kv in rt.Contributions)
			{
				SpeedContribution c = kv.Value;
				if (c == null || c.ExpireTick <= now || !IsSpeedSourceAlive(c.Source, c.SourceId))
				{
					if (dead == null) dead = new List<object>();
					dead.Add(kv.Key);
				}
			}
			if (dead != null) for (int i = 0; i < dead.Count; i++) rt.Contributions.Remove(dead[i]);
		}

		private static float EvaluateDrumSpeedRuntime(SpeedRuntime rt, int now)
		{
			if (rt == null) return 1f;
			PruneSpeedContributions(rt, now);
			float best = 1f;
			foreach (KeyValuePair<object, SpeedContribution> kv in rt.Contributions)
			{
				SpeedContribution c = kv.Value;
				if (c != null && c.Multiplier > best) best = c.Multiplier;
			}
			if (best < 1f) best = 1f;
			if (best > 4f) best = 4f;
			if (float.IsNaN(best) || float.IsInfinity(best)) return 1f;
			return best;
		}

		/// <summary>鼓动加速状态的速度解析器：同一僵尸多个鼓动来源只取最高（2x）；心灵操纵效果3为 4x；不叠乘。</summary>
		private static float ResolveDrumSpeed(ModStatusContext ctx)
		{
			if (ctx == null || ctx.Entity == null) return 1f;
			SpeedRuntime rt;
			if (!sSpeedRuntimes.TryGetValue(ctx.Entity, out rt) || rt == null) return 1f;
			if (ctx.Board != null && rt.Board != null && !ReferenceEquals(ctx.Board, rt.Board)) return 1f;
			int now = ctx.Board != null ? SpellSystem.GetCurrentTick(ctx.Board) : 0;
			return EvaluateDrumSpeedRuntime(rt, now);
		}

		/// <summary>查询僵尸当前由“鼓动/心灵操纵效果3”贡献的净倍率（不含其它状态，如自身迟缓 0.5x 由独立状态乘算）。</summary>
		public static float GetDrumSpeedMultiplier(object board, object zombie)
		{
			if (zombie == null) return 1f;
			SpeedRuntime rt;
			if (!sSpeedRuntimes.TryGetValue(zombie, out rt) || rt == null) return 1f;
			if (board != null && rt.Board != null && !ReferenceEquals(board, rt.Board)) return 1f;
			int now = board != null ? SpellSystem.GetCurrentTick(board) : 0;
			return EvaluateDrumSpeedRuntime(rt, now);
		}

		/// <summary>给目标登记/刷新一个加速贡献；目标带圣光侵蚀/绝罚（禁增益）时跳过。</summary>
		private static bool AddSpeedContribution(object board, object target, object source, float multiplier, int expireTick, int now)
		{
			if (board == null || target == null || source == null) return false;
			if (!IsLivingZombie(target)) return false;
			if (multiplier <= 1f || expireTick <= now) return false;
			if (IsBenefitBlocked(target)) return false;
			SpeedRuntime rt = GetSpeedRuntime(target, board);
			if (rt == null) return false;
			PruneSpeedContributions(rt, now);
			int sourceId = SafeSaveId(source);
			SpeedContribution c;
			if (!rt.Contributions.TryGetValue(source, out c) || c == null)
			{
				c = new SpeedContribution();
				rt.Contributions[source] = c;
			}
			c.Source = source; c.SourceId = sourceId; c.Multiplier = multiplier; c.ExpireTick = expireTick;
			int maxExpire = expireTick;
			foreach (KeyValuePair<object, SpeedContribution> kv in rt.Contributions)
			{
				SpeedContribution other = kv.Value;
				if (other != null && other.ExpireTick > maxExpire) maxExpire = other.ExpireTick;
			}
			int duration = Math.Max(1, maxExpire - now + DrumAuraGraceTicks);
			try { ModStatusRegistry.ApplyStatus(target, DrumSpeedStatusId, duration, 1, source); }
			catch { return false; }
			return true;
		}

		private static bool CanReceiveBenefit(object target)
		{
			if (target == null) return false;
			if (IsBenefitBlocked(target)) return false;
			return true;
		}

		private static bool ApplyBeneficialStatus(object target, string statusId, int durationTicks, object source)
		{
			if (!CanReceiveBenefit(target)) return false;
			try { return ModStatusRegistry.ApplyStatus(target, statusId, durationTicks, 1, source); }
			catch { return false; }
		}

		/// <summary>圣盾/绝罚施法者自身获得圣光侵蚀：禁止其受到本内容任何增益/治疗，并立刻剥除已附着于它的本内容增益。</summary>
		private static void EnsureStrongLightErosion(object caster)
		{
			if (caster == null || IsDeadOrDying(caster) || GetHealth(caster) <= 0) return;
			try { ModStatusRegistry.ApplyStatus(caster, StrongLightErosionStatusId, ErosionStatusDurationTicks, 1, caster); } catch { }
			try { ModStatusRegistry.RemoveStatus(caster, HolyShieldStatusId); } catch { }
			try { ModStatusRegistry.RemoveStatus(caster, BloodMistHealStatusId); } catch { }
			try { ModStatusRegistry.RemoveStatus(caster, DrumSpeedStatusId); } catch { }
		}

		private static AuraSource MarkAuraSource(object board, object caster, int now, int acidExpireTick, int bloodExpireTick, int jueFaExpireTick, int bloodAcidExpireTick = 0)
		{
			if (board == null || caster == null) return null;
			int id = SafeSaveId(caster);
			lock (sAuraGate)
			{
				AuraSource found = null;
				for (int i = 0; i < sAuraSources.Count; i++)
				{
					AuraSource s = sAuraSources[i];
					if (s != null && ReferenceEquals(s.Board, board) && ReferenceEquals(s.Caster, caster)) { found = s; break; }
				}
				if (found != null && found.EntityId != id)
				{
					found.EntityId = id; found.AcidExpireTick = 0; found.BloodExpireTick = 0; found.BloodAcidExpireTick = 0; found.JueFaExpireTick = 0;
				}
				if (found == null)
				{
					found = new AuraSource { Board = board, Caster = caster, EntityId = id };
					sAuraSources.Add(found);
				}
				if (acidExpireTick > found.AcidExpireTick) found.AcidExpireTick = acidExpireTick;
				if (bloodExpireTick > found.BloodExpireTick) found.BloodExpireTick = bloodExpireTick;
				if (bloodAcidExpireTick > found.BloodAcidExpireTick) found.BloodAcidExpireTick = bloodAcidExpireTick;
				if (jueFaExpireTick > found.JueFaExpireTick) found.JueFaExpireTick = jueFaExpireTick;
				for (int i = sAuraSources.Count - 1; i >= 0; i--)
				{
					AuraSource s = sAuraSources[i];
					if (s == null || (s.AcidExpireTick <= now && s.BloodExpireTick <= now && s.BloodAcidExpireTick <= now && s.JueFaExpireTick <= now) || IsDeadOrDying(s.Caster)) sAuraSources.RemoveAt(i);
				}
				return found;
			}
		}

		private static void DeactivateAurasOf(object caster)
		{
			if (caster == null) return;
			lock (sAuraGate)
			{
				for (int i = sAuraSources.Count - 1; i >= 0; i--)
				{
					AuraSource s = sAuraSources[i];
					if (s == null) { sAuraSources.RemoveAt(i); continue; }
					if (ReferenceEquals(s.Caster, caster)) { s.AcidExpireTick = 0; s.BloodExpireTick = 0; s.BloodAcidExpireTick = 0; s.JueFaExpireTick = 0; sAuraSources.RemoveAt(i); }
				}
			}
		}

		// ===================== 法术效果：混乱 / 驱使 / 鼓动 =====================
		private static void CastConfusion(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || IsDeadOrDying(caster) || ModWaveApi.IsNonGameplayZombie(caster)) return;
			CasterState st = GetCasterState(caster, board);
			// 先清掉上一轮该施法者的混乱成员关系（其他施法者仍覆盖的植物计数>0，状态保留），再对当前全屏重新随机抽 floor(N/2)。
			ReleaseConfusion(st);
			ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
			List<object> normal = new List<object>();
			for (int i = 0; i < plants.Length; i++)
			{
				object raw = plants[i].Plant;
				if (raw != null && IsNormalPlant(raw)) normal.Add(raw);
			}
			int n = normal.Count;
			int k = n / 2; // 向下取整；随机抽取而非逐株独立 50% 概率
			if (k <= 0) return;
			Random rng = ctx.Rng;
			for (int i = n - 1; i > 0; i--)
			{
				int j = rng.Next(i + 1);
				object tmp = normal[i]; normal[i] = normal[j]; normal[j] = tmp;
			}
			for (int i = 0; i < k; i++) AddConfusedPlant(st, normal[i], caster, ConfusionDurationTicks);
		}

		private static void CastDrive(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			try { GetCasterState(caster, board).DriveFxTick = SpellSystem.GetCurrentTick(board); } catch { }
			ExecuteDrive(board, caster, ctx.Rng);
		}

		private static void CastDrumAura(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			// 自身速度 ×0.5 仅生效一次：实体 KV 持久标记 + 独立的持久 Debuff 状态；读档/多只鼓动都不会重复叠加。
			string mark = GetEntityString(caster, DrumSelfSlowMarkKey);
			if (!string.Equals(mark, "1", StringComparison.Ordinal))
			{
				SetEntityString(caster, DrumSelfSlowMarkKey, "1");
				try { ModStatusRegistry.ApplyStatus(caster, DrumSelfSlowStatusId, DrumSelfSlowDurationTicks, 1, caster); } catch { }
			}
			int expire = now + DrumAuraContributionTicks;
			ModZombieView[] views = ModSceneApi.GetZombies(board, false);
			for (int i = 0; i < views.Length; i++)
			{
				object target = views[i].Zombie;
				if (target == null || ReferenceEquals(target, caster)) continue; // 自身不吃自己的鼓动光环
				if (!IsLivingZombie(target)) continue;
				AddSpeedContribution(board, target, caster, DrumZombieMultiplier, expire, now);
			}
		}

		// ===================== 伤害/死亡裁决事件 =====================
		/// <summary>圣盾减伤：在统一僵尸受伤事件中（护甲/本体结算前）把拥有圣盾状态的僵尸所受全部伤害向上取整折半（至少1）。</summary>
		private static void OnZombieTakingDamage(ModZombieDamageContext ctx)
		{
			try
			{
				if (ctx == null || ctx.Zombie == null || ctx.Amount <= 0) return;
				if (IsBenefitBlocked(ctx.Zombie)) return;
				if (!ModStatusRegistry.HasStatus(ctx.Zombie, HolyShieldStatusId)) return;
				long half = ((long)ctx.Amount + 1L) / 2L;
				ctx.Amount = (int)Math.Max(1L, Math.Min((long)int.MaxValue, half));
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] shield damage hook failed: " + ex.Message); }
		}

		// ===================== 驱使：行评分与可靠换行 =====================
		private static int GetActiveRows(object board)
		{
			if (board == null) return 0;
			try
			{
				if (sBoardActiveGridRows != null) return Convert.ToInt32(sBoardActiveGridRows.GetValue(board, null));
			}
			catch { }
			try { return ModNativeWorldApi.GetGridRows(board); }
			catch { return 0; }
		}

		private static bool IsPoolRow(object board, int row)
		{
			if (board == null || sBoardPlantRow == null || row < 0) return false;
			try
			{
				Array rows = sBoardPlantRow.GetValue(board) as Array;
				if (rows == null || row >= rows.Length) return false;
				object v = rows.GetValue(row);
				return v != null && string.Equals(v.ToString(), "PLANTROW_POOL", StringComparison.Ordinal);
			}
			catch { return false; }
		}

		/// <summary>换行目标：必须在 0..ActiveRows-1、不是水池行、且原版允许该行存在僵尸（非泥地等）。</summary>
		private static bool IsValidRowSwitchTarget(object board, int row)
		{
			if (board == null) return false;
			int rows = GetActiveRows(board);
			if (rows <= 0 || row < 0 || row >= rows) return false;
			if (IsPoolRow(board, row)) return false;
			if (sBoardRowCanHaveZombies != null)
			{
				try
				{
					object r = sBoardRowCanHaveZombies.Invoke(board, new object[] { row });
					if (r is bool && !(bool)r) return false;
				}
				catch { }
			}
			return true;
		}

		/// <summary>行评分：小推车仍存在 +1000；所有未被魅惑存活植物的阳光消耗之和；该行非魅惑坚果类额外 +200/+400/+300。</summary>
		internal static long GetRowDriveScore(object board, int row, Dictionary<int, long> cache)
		{
			if (board == null || row < 0) return 0;
			if (cache != null)
			{
				long hit;
				if (cache.TryGetValue(row, out hit)) return hit;
			}
			long score = 0;
			try
			{
				ModNativeMowerHandle[] mowers = ModNativeWorldApi.GetLawnMowers(board);
				if (mowers != null)
				{
					for (int i = 0; i < mowers.Length; i++)
					{
						ModNativeMowerHandle m = mowers[i];
						// IsValid = 仍存在于棋盘上（未消失）；已被触发但尚未离场的小推车仍具备清场威胁，同样计入。
						if (m != null && m.IsValid && m.Row == row) { score += RowScoreMowerBonus; break; }
					}
				}
			}
			catch { }
			try
			{
				ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
				for (int i = 0; i < plants.Length; i++)
				{
					object raw = plants[i].Plant;
					if (raw == null || GetPlantRow(raw) != row) continue;
					if (!IsNormalPlant(raw)) continue; // 只统计未被魅惑的正常存活植物
					int cost = GetPlantSunCost(raw);
					if (cost > 0) score += cost;
					int seed = EffectiveSeedType(raw);
					if (seed == (int)SeedType.SEED_WALLNUT) score += RowScoreWallnutBonus;
					else if (seed == (int)SeedType.SEED_TALLNUT) score += RowScoreTallnutBonus;
					else if (seed == (int)SeedType.SEED_PUMPKINSHELL) score += RowScorePumpkinBonus;
				}
			}
			catch { }
			if (cache != null) cache[row] = score;
			return score;
		}

		/// <summary>
		/// 玩家卡槽存在火爆辣椒（含模仿者）且其剩余冷却 &lt; 20s(2000ticks) 时返回 true：有选择换行作废。
		/// 宿主暂无卡槽查询 API，此处按原版 Board.mSeedBank.mSeedPackets 只读反射判断。
		/// </summary>
		internal static bool IsJalapenoThreatActive(object board)
		{
			if (board == null || sBoardSeedBank == null || sSeedBankPackets == null || sPacketType == null) return false;
			try
			{
				object bank = sBoardSeedBank.GetValue(board);
				if (bank == null) return false;
				Array packets = sSeedBankPackets.GetValue(bank) as Array;
				if (packets == null) return false;
				for (int i = 0; i < packets.Length; i++)
				{
					object packet = packets.GetValue(i);
					if (packet == null) continue;
					int type = Convert.ToInt32(sPacketType.GetValue(packet));
					int imit = sPacketImitaterType != null ? Convert.ToInt32(sPacketImitaterType.GetValue(packet)) : (int)SeedType.SEED_NONE;
					bool isJalapeno = type == (int)SeedType.SEED_JALAPENO || (type == (int)SeedType.SEED_IMITATER && imit == (int)SeedType.SEED_JALAPENO);
					if (!isJalapeno) continue;
					bool active = sPacketActive != null ? Get<bool>(sPacketActive, packet, true) : true;
					if (!active) continue;
					bool refreshing = sPacketRefreshing != null && Get<bool>(sPacketRefreshing, packet, false);
					int remaining = 0;
					if (refreshing)
					{
						int total = sPacketRefreshTime != null ? Convert.ToInt32(sPacketRefreshTime.GetValue(packet)) : 0;
						int elapsed = sPacketRefreshCounter != null ? Convert.ToInt32(sPacketRefreshCounter.GetValue(packet)) : 0;
						remaining = Math.Max(0, total - elapsed);
					}
					if (remaining < JalapenoThreatCooldownThresholdTicks) return true;
				}
			}
			catch { }
			return false;
		}

		private static int[] GetAdjacentSwitchRows(object board, int row)
		{
			int a = row - 1, b = row + 1;
			bool okA = IsValidRowSwitchTarget(board, a);
			bool okB = IsValidRowSwitchTarget(board, b);
			if (okA && okB) return new int[] { a, b };
			if (okA) return new int[] { a };
			if (okB) return new int[] { b };
			return EmptyInts;
		}

		/// <summary>驱使一次：全屏所有存活僵尸（施法者自身除外）各自独立掷骰。</summary>
		private static void ExecuteDrive(object board, object caster, Random rng)
		{
			if (board == null || rng == null) return;
			ModZombieView[] views = ModSceneApi.GetZombies(board, false);
			Dictionary<int, long> scoreCache = new Dictionary<int, long>();
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null || ReferenceEquals(z, caster)) continue;
				if (!IsLivingZombie(z)) continue;
				try { TryDriveZombie(board, z, rng, scoreCache); }
				catch (Exception ex) { SpellLogger.Warn("[flag-zombie] drive one zombie failed: " + ex.Message); }
			}
		}

		/// <summary>
		/// 单只僵尸的独立规则：25% 相邻行随机换；25% 不换；50% 有选择换到评分最低的相邻行。
		/// 有选择分支在卡槽火爆辣椒剩余冷却 &lt; 2000ticks 时作废（本轮不换）。返回是否实际换行。
		/// </summary>
		internal static bool TryDriveZombie(object board, object zombie, Random rng, Dictionary<int, long> scoreCache)
		{
			if (board == null || zombie == null || rng == null) return false;
			int row = Get(sZRow, zombie, -1);
			if (row < 0) return false;
			int[] candidates = GetAdjacentSwitchRows(board, row);
			if (candidates.Length == 0) return false;
			int roll = rng.Next(100);
			int target = row;
			if (roll < DriveRandomMovePercent)
			{
				target = candidates[rng.Next(candidates.Length)];
			}
			else if (roll < DriveRandomMovePercent + DriveStayPercent)
			{
				return false;
			}
			else
			{
				if (IsJalapenoThreatActive(board)) return false;
				long bestScore = long.MaxValue;
				for (int i = 0; i < candidates.Length; i++)
				{
					long score = GetRowDriveScore(board, candidates[i], scoreCache);
					if (score < bestScore) { bestScore = score; target = candidates[i]; }
				}
			}
			if (target == row) return false;
			return TryStartGarlicDrive(board, zombie, target);
		}

		/// <summary>
		/// 驱使不再瞬移换行：启动原版大蒜反应字段，由原版 Zombie.Animate→UpdateYuckyFace 播放嫌弃脸/摇头停顿/走回路线。
		/// 原版到第168tick会随机选一个合法相邻方向；ZombieUpdated 回调在目标与原策略不一致时立即校正。
		/// </summary>
		private static bool TryStartGarlicDrive(object board, object zombie, int targetRow)
		{
			if (board == null || zombie == null || !IsLivingZombie(zombie)) return false;
			if (!IsValidRowSwitchTarget(board, targetRow)) return false;
			int row = Get(sZRow, zombie, -1);
			if (row < 0 || row == targetRow || Math.Abs(targetRow - row) != 1) return false;
			if (sZYuckyFace == null || sZSetRow == null || sBoardSwitchRow == null) return TryChangeZombieRow(board, zombie, targetRow);
			// 已处于原版大蒜/上一次驱使反应中则不重叠启动；下一次周期再尝试。
			if (Get(sZYuckyFace, zombie, false)) return false;
			try
			{
				float originalVel = Get(sZVelX, zombie, 0f);
				Invoke(zombie, sZStopEating);
				Set(sZTargetPlant, zombie, null);
				// 仅借用原版 yuckyFace 对行走动画的静音冻结与禁止啃食语义；每次事件立即把计数器清零，绝不达到原版嫌弃脸/音效阈值。
				Set(sZYuckyFace, zombie, true);
				Set(sZYuckyFaceCounter, zombie, 0);
				Set(sZYuckyToRow, zombie, targetRow);
				Set(sZYuckySwitchRowsLate, zombie, false);
				Set(sZVelX, zombie, 0f); // 静默原地停顿，不播放嫌弃脸/FOLEY_YUCK
				if (sDriveAnims.Remove(zombie) && sDriveAnimCount > 0) sDriveAnimCount--;
				sDriveAnims.Add(zombie, new GarlicDriveAnim { Board = board, DesiredRow = targetRow, OriginalVelocityX = originalVel });
				sDriveAnimCount++;
				EnsureDriveUpdateSubscription();
				return true;
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] garlic drive start failed: " + ex.Message); return false; }
		}

		private static void EnsureDriveUpdateSubscription()
		{
			if (sDriveUpdateSubscribed) return;
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
					ModLevelEventApi.ZombieUpdated += OnZombieUpdated;
				sDriveUpdateSubscribed = true;
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] drive update subscribe failed: " + ex.Message); }
		}

		private static void RemoveDriveAnim(object zombie)
		{
			if (!sDriveAnims.Remove(zombie)) return;
			if (sDriveAnimCount > 0) sDriveAnimCount--;
			if (sDriveAnimCount != 0 || !sDriveUpdateSubscribed) return;
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicFlagZombieContent).Assembly)))
					ModLevelEventApi.ZombieUpdated -= OnZombieUpdated;
				sDriveUpdateSubscribed = false;
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] drive update unsubscribe failed: " + ex.Message); }
		}

		/// <summary>
		/// 每只僵尸 Update 后：清空借用的 yucky 计数器，阻止原版 ShowYuckyFace/FOLEY_YUCK 分支；
		/// MOD 自己累计与原版换行时点相同的168tick静默停顿，随后恢复行走动画并切换行列表，由原版 UpdateZombiePosition 平滑移动到新行。
		/// </summary>
		private static void OnZombieUpdated(object sender, ModZombieEventArgs e)
		{
			try
			{
				object zombie = e != null ? e.Zombie : null;
				if (zombie == null) return;
				GarlicDriveAnim anim;
				if (!sDriveAnims.TryGetValue(zombie, out anim) || anim == null) return;
				if (IsDeadOrDying(zombie)) { RemoveDriveAnim(zombie); return; }
				if (!Get(sZYuckyFace, zombie, false))
				{
					// 被其它原版逻辑/伤害强制清掉反应标志时安全中止，不留下零速度。
					RemoveDriveAnim(zombie);
					if (Get(sZVelX, zombie, 0f) == 0f && anim.OriginalVelocityX != 0f) Set(sZVelX, zombie, anim.OriginalVelocityX);
					return;
				}
				// 压制原版阈值：计数器每帧被重置为0，69tick表情与音效永不触发。
				Set(sZYuckyFaceCounter, zombie, 0);
				Set(sZYuckySwitchRowsLate, zombie, false);
				Set(sZYuckyToRow, zombie, anim.DesiredRow);
				anim.ElapsedTicks++;
				if (anim.ElapsedTicks < GarlicYuckyHoldTimeTicks) return;
				object board = anim.Board;
				int current = Get(sZRow, zombie, -1);
				int desired = anim.DesiredRow;
				RemoveDriveAnim(zombie);
				Set(sZYuckyFace, zombie, false);
				Set(sZYuckyFaceCounter, zombie, 0);
				Set(sZYuckySwitchRowsLate, zombie, false);
				if (board == null || current < 0 || !IsValidRowSwitchTarget(board, desired))
				{
					if (anim.OriginalVelocityX != 0f) Set(sZVelX, zombie, anim.OriginalVelocityX);
					return;
				}
				// 与原版第168tick相同：先恢复行走动画/速度，再将行列表与 mRow 切到目标相邻行；不直接改 mPosY，让原版行走逐帧平滑过道。
				if (sZStartWalkAnim != null) sZStartWalkAnim.Invoke(zombie, new object[] { (byte)20 });
				else Set(sZVelX, zombie, anim.OriginalVelocityX);
				if (current != desired)
				{
					sBoardSwitchRow.Invoke(board, new object[] { zombie, desired });
					sZSetRow.Invoke(zombie, new object[] { desired });
				}
				Invoke(zombie, sZUpdateAnimSpeed);
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] silent drive update failed: " + ex.Message); }
		}

		/// <summary>
		/// 原版安全换行：先停止啃食并清除旧目标，再调用 Board.ZombieSwitchRow 维护行僵尸列表、Zombie.SetRow 更新 mRow/mRenderOrder，
		/// 随后按新行同步 mPosY/mY、mX 与动画速度（与读档重建路径一致），避免仅改 mRow 造成渲染层/目标/坐标错位。
		/// 不触碰任何 SpellBinding；绑定在该僵尸上的其它法术保持。
		/// </summary>
		private static bool TryChangeZombieRow(object board, object zombie, int newRow)
		{
			if (board == null || zombie == null) return false;
			if (!IsValidRowSwitchTarget(board, newRow)) return false;
			int oldRow = Get(sZRow, zombie, -1);
			if (oldRow < 0 || oldRow == newRow) return false;
			if (sBoardSwitchRow == null || sZSetRow == null) return false;
			try
			{
				Invoke(zombie, sZStopEating);
				Set(sZTargetPlant, zombie, null);
				sBoardSwitchRow.Invoke(board, new object[] { zombie, newRow });
				sZSetRow.Invoke(zombie, new object[] { newRow });
				float posY = Get(sZPosY, zombie, 0f);
				object py = sZGetPosYForRow != null ? sZGetPosYForRow.Invoke(zombie, new object[] { newRow }) : null;
				if (py is float)
				{
					posY = (float)py;
					Set(sZPosY, zombie, posY);
					Set(sZY, zombie, (int)posY);
				}
				Set(sZX, zombie, (int)GetPosX(zombie));
				Invoke(zombie, sZUpdateAnimSpeed);
				return Get(sZRow, zombie, -1) == newRow;
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] row change failed: " + ex.Message); return false; }
		}

		// ===================== 酸雨 / 血雾 / 血酸雨 =====================
		/// <summary>叶子保护伞自动张开表现：复用原版植物触发张开的状态机与 anim_block 动画；仅影响正常存活保护伞。</summary>
		private static void AutoOpenUmbrella(object plant)
		{
			if (plant == null || sPState == null || sPStateUmbrellaTriggered == null) return;
			try
			{
				object state = sPState.GetValue(plant);
				if (Equals(state, sPStateUmbrellaTriggered) || (sPStateUmbrellaReflecting != null && Equals(state, sPStateUmbrellaReflecting))) return;
				sPState.SetValue(plant, sPStateUmbrellaTriggered);
				if (sPStateCountdown != null) sPStateCountdown.SetValue(plant, 5);
				if (sPPlayBodyReanim != null) sPPlayBodyReanim.Invoke(plant, new object[] { "anim_block", ReanimLoopType.REANIM_PLAY_ONCE_AND_HOLD, (byte)0, 22f });
			}
			catch { }
		}

		/// <summary>周围 3×3（行列各 ±1，含斜向；不含保护伞自己给自己免伤）存在正常未魅惑叶子保护伞时保护该目标；保护伞自身永远受影响。</summary>
		private static bool IsProtectedByUmbrella(object targetPlant, ModPlantView[] plants)
		{
			if (targetPlant == null || plants == null) return false;
			if (IsUmbrellaPlant(targetPlant)) return false;
			int row = GetPlantRow(targetPlant);
			int col = GetPlantCol(targetPlant);
			if (row < 0 || col < 0) return false;
			for (int i = 0; i < plants.Length; i++)
			{
				object candidate = plants[i].Plant;
				if (candidate == null || ReferenceEquals(candidate, targetPlant)) continue;
				if (!IsUmbrellaPlant(candidate)) continue;
				if (!IsNormalPlant(candidate)) continue; // 保护伞必须正常（未被魅惑）
				int r = GetPlantRow(candidate);
				int c = GetPlantCol(candidate);
				if (Math.Abs(r - row) <= 1 && Math.Abs(c - col) <= 1) return true;
			}
			return false;
		}

		/// <summary>酸雨目标刷新：所有存活植物（保护伞规则）；includeZombies=true 时另给除施法者外全部存活僵尸施加减速酸化。血酸雨只酸化植物，不酸化僵尸。</summary>
		internal static void RefreshAcidRainTargets(object board, object caster, bool includeZombies = true)
		{
			ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
			for (int i = 0; i < plants.Length; i++)
			{
				object raw = plants[i].Plant;
				if (raw == null || IsPlantDead(raw) || GetPlantHealth(raw) <= 0) continue;
				if (IsUmbrellaPlant(raw) && IsNormalPlant(raw)) AutoOpenUmbrella(raw);
				if (IsProtectedByUmbrella(raw, plants)) continue;
				try { ModStatusRegistry.ApplyStatus(raw, AcidifiedStatusId, AcidifiedDurationTicks, 1, caster); } catch { }
			}
			if (!includeZombies) return;
			ModZombieView[] zombies = ModSceneApi.GetZombies(board, false);
			for (int i = 0; i < zombies.Length; i++)
			{
				object raw = zombies[i].Zombie;
				if (raw == null || ReferenceEquals(raw, caster)) continue;
				if (!IsLivingZombie(raw)) continue;
				try { ModStatusRegistry.ApplyStatus(raw, AcidifiedStatusId, AcidifiedDurationTicks, 1, caster); } catch { }
			}
		}

		private static void CastAcidRain(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			MarkAuraSource(board, caster, now, now + AcidAuraContributionTicks, 0, 0);
			RefreshAcidRainTargets(board, caster);
		}

		/// <summary>
		/// 每只实际被血雾治疗的僵尸每秒让施法者付出的当前生命百分比：
		/// 通常为 0.5%；若该僵尸恢复的 15% 当前血量大于其损失血量，则按实际可恢复比例缩放为
		/// 0.5 * (maxhp - nowhp) / (hp * 15%)。满血目标返回 0。
		/// </summary>
		internal static double GetBloodMistHealCostPercent(int hp, int maxHp)
		{
			if (hp <= 0 || maxHp <= hp) return 0.0;
			double missing = maxHp - hp;
			double intended = hp * (double)BloodMistHealFraction;
			if (intended > missing) return BloodMistCostPercentPerSecond * missing / intended;
			return BloodMistCostPercentPerSecond;
		}

		/// <summary>血雾消耗结算：按当前生命百分比对施法者造成 StatusEffect 伤害；向下取整至少 1，不超过当前生命，可致死。</summary>
		private static void ApplyBloodMistCost(object caster, double totalCostPercent)
		{
			if (caster == null || totalCostPercent <= 0.0) return;
			int hp = GetHealth(caster);
			if (hp <= 0) return;
			int amount = (int)Math.Floor(hp * totalCostPercent / 100.0);
			if (amount < 1) amount = 1;
			if (amount > hp) amount = hp;
			try { ModZombieDamageApi.Damage(caster, amount, ModZombieDamageKind.StatusEffect, BloodDecaySourceTag, 0U); }
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] blood mist cost failed: " + ex.Message); }
		}

		/// <summary>
		/// 血雾每秒结算：治疗秒（每 2 次施法=200ticks）实际治疗同行其他僵尸并记录每只的每秒消耗比例；
		/// 非治疗秒对上一治疗秒内仍存活、仍在同行、仍可受疗且未满血的目标续扣一次，从而实现每只被治疗僵尸 0.5%/s。
		/// 满血目标不算被治疗，不产生消耗；治疗标记仍按原逻辑刷新。
		/// </summary>
		private static void RunBloodMistSecond(object board, object caster, CasterState st, bool healTick)
		{
			int now = SpellSystem.GetCurrentTick(board);
			double totalCostPercent = 0.0;
			int row = Get(sZRow, caster, -1);
			if (healTick)
			{
				st.BloodMistHealCostRates.Clear();
				st.BloodMistHealCostExpireTick = now + BloodMistIntervalTicks * BloodMistHealEveryCasts;
				RefreshBloodMistRow(board, caster, true, st.BloodMistHealCostRates);
				foreach (double rate in st.BloodMistHealCostRates.Values) totalCostPercent += rate;
			}
			else
			{
				RefreshBloodMistRow(board, caster, false, null);
				if (row >= 0 && now < st.BloodMistHealCostExpireTick)
				{
					foreach (KeyValuePair<object, double> entry in st.BloodMistHealCostRates)
					{
						object target = entry.Key;
						if (target == null || ReferenceEquals(target, caster) || !IsLivingZombie(target)) continue;
						if (Get(sZRow, target, -1) != row) continue;
						if (!CanReceiveBenefit(target) || !ModStatusRegistry.HasStatus(target, BloodMistHealStatusId)) continue;
						int hp = GetHealth(target), max = GetMaxHealth(target);
						if (hp > 0 && hp < max) totalCostPercent += entry.Value; // 满血不算
					}
				}
			}
			if (totalCostPercent > 0.0) ApplyBloodMistCost(caster, totalCostPercent);
		}

		/// <summary>
		/// 血雾对施法者所在行的其他存活僵尸：每次刷新治疗标记；healTick=true（每 2 次=200ticks）恢复其当前生命 15%（四舍五入至少1，不超过上限）。
		/// 对自身无效；带圣光侵蚀/绝罚等禁疗/禁增益标记的目标跳过。
		/// </summary>
		private static void RefreshBloodMistRow(object board, object caster, bool healTick, Dictionary<object, double> healedCostRates)
		{
			int row = Get(sZRow, caster, -1);
			if (row < 0) return;
			ModZombieView[] views = ModSceneApi.GetZombies(board, false);
			for (int i = 0; i < views.Length; i++)
			{
				object raw = views[i].Zombie;
				if (raw == null || ReferenceEquals(raw, caster)) continue; // 自身不进入血雾治疗
				if (!IsLivingZombie(raw)) continue;
				if (Get(sZRow, raw, -1) != row) continue;
				if (!CanReceiveBenefit(raw)) continue;
				if (healTick)
				{
					int hp = GetHealth(raw);
					int max = GetMaxHealth(raw);
					if (hp > 0 && max > hp)
					{
						int amount = (int)Math.Round(hp * (double)BloodMistHealFraction, MidpointRounding.AwayFromZero);
						if (amount < 1) amount = 1;
						if (amount > max - hp) amount = max - hp;
						if (amount > 0)
						{
							int applied = views[i].Heal(amount);
							if (applied > 0 && healedCostRates != null) healedCostRates[raw] = GetBloodMistHealCostPercent(hp, max);
						}
					}
				}
				try { ModStatusRegistry.ApplyStatus(raw, BloodMistHealStatusId, BloodMistHealStatusDurationTicks, 1, caster); } catch { }
			}
		}

		private static void CastBloodMist(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			CasterState st = GetCasterState(caster, board);
			bool healTick = (st.BloodMistCasts % BloodMistHealEveryCasts) == 0;
			st.BloodMistCasts = st.BloodMistCasts == int.MaxValue ? 0 : st.BloodMistCasts + 1;
			MarkAuraSource(board, caster, now, 0, now + BloodSourceContributionTicks, 0);
			RunBloodMistSecond(board, caster, st, healTick);
		}

		/// <summary>自检/真机探针入口：用真实施法上下文对指定施法者执行一次血雾（不经过随机抽取/自动施法绑定）。</summary>
		internal static bool CastBloodMistForTest(object board, object caster)
		{
			if (board == null || caster == null) return false;
			SpellTarget casterTarget = default(SpellTarget);
			foreach (ModZombieView view in ModSceneApi.GetZombies(board, false))
			{
				if (ReferenceEquals(view.Zombie, caster)) { casterTarget = SpellTarget.FromZombie(view); break; }
			}
			if (!casterTarget.IsValid) return false;
			SpellCast cast = new SpellCast
			{
				BoardObject = board, Definition = MagicSpellCatalog.Get(SpellBloodMist),
				Casters = new List<SpellCaster> { new EntityCaster { Target = casterTarget } }
			};
			CastBloodMist(new SpellContext { Board = new SpellBoard(board), Cast = cast });
			return true;
		}

		private static void CastBloodAcidRain(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			CasterState st = GetCasterState(caster, board);
			bool healTick = (st.BloodAcidCasts % BloodMistHealEveryCasts) == 0;
			st.BloodAcidCasts = st.BloodAcidCasts == int.MaxValue ? 0 : st.BloodAcidCasts + 1;
			int bloodAcidExpire = now + BloodAcidSourceContributionTicks;
			MarkAuraSource(board, caster, now, bloodAcidExpire, bloodAcidExpire, 0, bloodAcidExpire);
			RefreshAcidRainTargets(board, caster, false); // 血酸雨：酸雨仅作用于所有植物；僵尸不受酸化，只吃血雾治疗
			RunBloodMistSecond(board, caster, st, healTick); // 血雾部分：同行其他僵尸治疗与按实际治疗量计费
		}

		// ===================== 圣盾 / 绝罚 / 心灵操纵 =====================
		private static void CastHolyShield(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			// 圣盾施法者自身圣光侵蚀优先：自身不获得圣盾，只给其他可接受增益的僵尸。
			EnsureStrongLightErosion(caster);
			ModZombieView[] views = ModSceneApi.GetZombies(board, false);
			for (int i = 0; i < views.Length; i++)
			{
				object target = views[i].Zombie;
				if (target == null || ReferenceEquals(target, caster)) continue;
				if (!IsLivingZombie(target)) continue;
				ApplyBeneficialStatus(target, HolyShieldStatusId, HolyShieldDurationTicks, caster);
			}
		}

		private static void CastExcommunicationMaintenance(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			// 绝罚与圣盾共用同一自身圣光侵蚀状态 Id：同一施法者同时持有时只会刷新同一条状态，不重复、不叠层。
			EnsureStrongLightErosion(caster);
			int now = SpellSystem.GetCurrentTick(board);
			MarkAuraSource(board, caster, now, 0, 0, now + ExcommunicationSourceContributionTicks);
		}

		/// <summary>任意实战僵尸死亡事件：每个仍存活的绝罚光环来源对该僵尸所在行执行一次圣光裁决。</summary>
		private static void OnZombieDied(object sender, ModZombieEventArgs e)
		{
			try
			{
				if (e == null || e.Board == null || e.Zombie == null) return;
				if (ModWaveApi.IsNonGameplayZombie(e.Zombie)) return;
				object board = e.Board;
				int now = SpellSystem.GetCurrentTick(board);
				int row = e.Row;
				if (row < 0) row = Get(sZRow, e.Zombie, -1);
				if (row < 0) return;
				List<AuraSource> due = null;
				lock (sAuraGate)
				{
					for (int i = 0; i < sAuraSources.Count; i++)
					{
						AuraSource s = sAuraSources[i];
						if (s == null || !ReferenceEquals(s.Board, board) || s.JueFaExpireTick <= now) continue;
						if (!IsLivingZombie(s.Caster)) continue;
						if (due == null) due = new List<AuraSource>();
						due.Add(s);
					}
				}
				if (due == null) return;
				for (int i = 0; i < due.Count; i++)
				{
					try { SmiteRow(board, due[i], row, now); }
					catch (Exception ex) { SpellLogger.Warn("[flag-zombie] excommunication smite failed: " + ex.Message); }
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] zombie died hook failed: " + ex.Message); }
		}

		/// <summary>
		/// 对指定行按列升序第一个“正常（未被魅惑）且当前没有绝罚状态”的存活植物降下圣光：
		/// 250 伤害但保留至少 1 HP（伤害量 = min(250, HP-1)，StatusEffect 种类穿透状态减伤，仍经过统一植物受伤 API 事件）；
		/// 随后附加 3000ticks 绝罚状态。HP&lt;=1 时不造成伤害但仍赋予状态。没有合格目标则该次死亡不触发任何效果。
		/// </summary>
		internal static object FindExcommunicationTarget(object board, int row)
		{
			if (board == null || row < 0) return null;
			ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
			object target = null;
			int bestCol = int.MaxValue;
			for (int i = 0; i < plants.Length; i++)
			{
				object raw = plants[i].Plant;
				if (raw == null || IsPlantDead(raw) || GetPlantHealth(raw) <= 0) continue;
				if (GetPlantRow(raw) != row) continue;
				bool charmed = false;
				try { charmed = ModPlantCharmApi.IsCharmed(raw); } catch { }
				if (charmed) continue;
				try { if (ModStatusRegistry.HasStatus(raw, ExcommunicationStatusId)) continue; } catch { }
				int col = GetPlantCol(raw);
				if (col < 0) col = int.MaxValue;
				if (target == null || col < bestCol) { target = raw; bestCol = col; }
			}
			return target;
		}

		private static bool SmiteRow(object board, AuraSource source, int row, int now)
		{
			object target = FindExcommunicationTarget(board, row);
			if (target == null) return false;
			object caster = source != null ? source.Caster : null;
			int hp = GetPlantHealth(target);
			int damage = Math.Min(ExcommunicationSmiteDamage, Math.Max(0, hp - 1));
			if (damage > 0)
			{
				try { ModPlantDamageApi.Damage(target, damage, ModPlantDamageKind.StatusEffect, caster, 0U); }
				catch (Exception ex) { SpellLogger.Warn("[flag-zombie] smite damage failed: " + ex.Message); }
			}
			// 非致死保险：无论伤害事件如何改写，正常流程下不会低于 1；若外部意外把血量压到 0 以下，这里钳回 1（尚未来得及 Update 判死）。
			try
			{
				if (!IsPlantDead(target) && sPHealth != null)
				{
					int after = GetPlantHealth(target);
					if (after < 1) sPHealth.SetValue(target, 1);
				}
			}
			catch { }
			try { ModStatusRegistry.ApplyStatus(target, ExcommunicationStatusId, ExcommunicationDurationTicks, 1, caster); } catch { }
			AddSmiteFx(board, target, now);
			return true;
		}

		/// <summary>MagicLib 六阶段拦截器 PreCast：植物施法者若带绝罚状态则取消本次施法（含植物自动施法/主动技能）；不拦截玩家与僵尸施法。</summary>
		private static void OnPlantSpellPreCast(SpellPipelineContext p)
		{
			try
			{
				if (p == null || p.Cast == null || p.Cast.Casters == null) return;
				for (int i = 0; i < p.Cast.Casters.Count; i++)
				{
					SpellCaster caster = p.Cast.Casters[i];
					if (caster == null) continue;
					IEnumerable<SpellTarget> entities = null;
					try { entities = caster.Entities; } catch { entities = null; }
					if (entities == null) continue;
					foreach (SpellTarget t in entities)
					{
						if (t.Kind != SpellEntityKind.Plant) continue;
						object raw = null;
						try { raw = t.Plant.Plant; } catch { raw = null; }
						if (raw == null) continue;
						bool blocked = false;
						try { blocked = ModStatusRegistry.IsPlantCastingBlocked(raw) || ModStatusRegistry.HasStatus(raw, ExcommunicationStatusId); } catch { }
						if (blocked)
						{
							p.Cancel("magic_edition:excommunication");
							return;
						}
					}
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[flag-zombie] excommunication cast interceptor failed: " + ex.Message); }
		}

		/// <summary>魅惑目标优先级：未魅惑正常存活植物中，先坚果类（含高坚果/南瓜头/爆炸坚果/巨型坚果），同类按阳光消耗从高到低，再按行列稳定排序。</summary>
		internal static object PickMindCharmTarget(object board)
		{
			if (board == null) return null;
			ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
			object best = null;
			int bestNut = 0, bestCost = -1, bestRow = int.MaxValue, bestCol = int.MaxValue;
			for (int i = 0; i < plants.Length; i++)
			{
				object raw = plants[i].Plant;
				if (raw == null || !IsNormalPlant(raw)) continue; // IsNormalPlant 已排除已魅惑
				int seed = EffectiveSeedType(raw);
				int nut = IsNutPrioritySeed(seed) ? 1 : 0;
				int cost = GetPlantSunCost(raw);
				int row = GetPlantRow(raw);
				int col = GetPlantCol(raw);
				bool better = false;
				if (best == null) better = true;
				else if (nut != bestNut) better = nut > bestNut;
				else if (cost != bestCost) better = cost > bestCost;
				else if (row != bestRow) better = row < bestRow;
				else if (col != bestCol) better = col < bestCol;
				if (better) { best = raw; bestNut = nut; bestCost = cost; bestRow = row; bestCol = col; }
			}
			return best;
		}

		/// <summary>
		/// 心灵操纵状态机（绑定间隔 200ticks，5 次为一轮 1000ticks）：
		///   每次逢 1000ticks 的轮首施法先清除上一轮效果（停止效果1子模式；效果3的 4x 贡献固定在本轮 1000ticks 到期），再独立掷骰：
		///    25% 效果1：驱使规则（自身除外），本轮内立即执行一次并在之后每 200ticks 执行一次，直到下一轮轮首；
		///    25% 效果2：立即魅惑一个未魅惑植物（优先坚果，其次阳光消耗最高）；无论是否有合格目标，都从本次抽取起 3000ticks 内不再抽到效果2；
		///               若掷到效果2时仍在 3000ticks 冷却中，则本轮空过（不延长冷却、不转投其它效果）；
		///    50% 效果3：全屏所有存活僵尸（含自身，除非其带禁增益标记）获得 4x 加速，持续到下一次 1000ticks 轮首选择（本轮 10s）。
		/// 效果1为持续子模式；效果2即时；效果3为固定 1000ticks 的光环贡献。多个心灵操纵来源的加速与鼓动共用解析器取最高 4x，不叠乘。
		/// </summary>
		private static void CastMindManipulation(SpellContext ctx)
		{
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null || !IsLivingZombie(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			CasterState st = GetCasterState(caster, board);
			Random rng = ctx.Rng;
			bool selecting = (st.MindCastIndex % MindSelectionEveryCasts) == 0;
			st.MindCastIndex = (st.MindCastIndex + 1) % MindSelectionEveryCasts;
			if (selecting)
			{
				// 轮首：先撤销上一轮的效果1子模式；效果3的贡献带绝对过期 tick=上一轮 now，这里 now 已到期，解析器会丢弃。
				st.MindMode = 0;
				st.MindModeExpireTick = 0;
				st.MindFxMode = 0; st.MindFxExpireTick = 0; st.MindCharmTarget = null;
				int roll = rng.Next(100);
				if (roll < 25)
				{
					st.MindMode = 1;
					st.MindModeExpireTick = now + MindRoundTicks;
					st.MindFxMode = 1; st.MindFxStartTick = now; st.MindFxExpireTick = now + MindRoundTicks;
					ExecuteDrive(board, caster, rng);
				}
				else if (roll < 50)
				{
					if (now >= st.MindEffect2ReadyTick)
					{
						st.MindEffect2ReadyTick = now + MindEffect2CooldownTicks;
						object target = PickMindCharmTarget(board);
						if (target != null)
						{
							try { ModPlantCharmApi.Charm(target); } catch (Exception ex) { SpellLogger.Warn("[flag-zombie] mind charm failed: " + ex.Message); }
							st.MindCharmTarget = target; st.MindCharmFxTick = now;
						}
					}
					// 冷却中：本轮空过。
				}
				else
				{
					int expire = now + MindRoundTicks;
					st.MindFxMode = 3; st.MindFxStartTick = now; st.MindFxExpireTick = expire;
					ModZombieView[] views = ModSceneApi.GetZombies(board, false);
					for (int i = 0; i < views.Length; i++)
					{
						object target = views[i].Zombie;
						if (target == null || !IsLivingZombie(target)) continue;
						// 效果3含施法者自身；若其自身带圣光侵蚀（禁增益）则由 AddSpeedContribution 跳过。
						AddSpeedContribution(board, target, caster, MindSpeedMultiplier, expire, now);
					}
				}
				return;
			}
			// 非轮首：仅效果1子模式在有效期内继续每 200ticks 执行一次完整驱使。
			if (st.MindMode == 1)
			{
				if (now >= st.MindModeExpireTick) { st.MindMode = 0; return; }
				ExecuteDrive(board, caster, rng);
			}
		}

		// ===================== 世界绘制（纯内容侧：ModWorldRenderOrderApi + ModDrawApi/ModUIPaint） =====================
		private static int sFxDrawErrors;

		private static bool TryGetBounds(object board, object entity, out float x, out float y, out float w, out float h)
		{
			x = y = w = h = 0f;
			if (board == null || entity == null) return false;
			try
			{
				if (!ModVisualBoundsApi.TryGetEntityBounds(board, entity, out x, out y, out w, out h)) return false;
				return w > 1f && h > 1f;
			}
			catch { return false; }
		}

		private static void AddSmiteFx(object board, object targetPlant, int now)
		{
			if (board == null || targetPlant == null) return;
			float dx = 0f, dy = 0f;
			bool ok = false;
			try
			{
				ModVisualBounds b = ModVisualBoundsApi.GetEntityBounds(board, targetPlant);
				if (b.IsValid && b.Width > 1f && b.Height > 1f)
				{
					dx = ModNativeWorldApi.ScreenToDesignX(board, b.CenterX);
					dy = ModNativeWorldApi.ScreenToDesignY(board, b.Bottom - b.Height * 0.12f);
					ok = true;
				}
			}
			catch { ok = false; }
			if (!ok)
			{
				try
				{
					int col = GetPlantCol(targetPlant);
					int row = GetPlantRow(targetPlant);
					dx = ModNativeWorldApi.GridToDesignX(board, Math.Max(0, col), Math.Max(0, row)) + 40f;
					dy = ModNativeWorldApi.GridToDesignY(board, Math.Max(0, col), Math.Max(0, row)) + 75f;
					ok = true;
				}
				catch { ok = false; }
			}
			if (!ok) return;
			lock (sFxGate)
			{
				sSmiteFx.RemoveAll(f => f == null || now - f.StartTick > f.DurationTicks || now < f.StartTick - 1000);
				if (sSmiteFx.Count >= 64) sSmiteFx.RemoveAt(0);
				sSmiteFx.Add(new SmiteFx { Board = board, DesignX = dx, DesignY = dy, StartTick = now, DurationTicks = SmiteFxDurationTicks, TargetPlant = targetPlant });
			}
		}

		private static List<AuraSource> GetActiveAuraSnapshot(object board, int now)
		{
			List<AuraSource> list = new List<AuraSource>();
			lock (sAuraGate)
			{
				for (int i = 0; i < sAuraSources.Count; i++)
				{
					AuraSource s = sAuraSources[i];
					if (s == null || !ReferenceEquals(s.Board, board)) continue;
					if (s.AcidExpireTick <= now && s.BloodExpireTick <= now && s.BloodAcidExpireTick <= now && s.JueFaExpireTick <= now) continue;
					if (!IsLivingZombie(s.Caster)) continue;
					list.Add(s);
				}
			}
			return list;
		}

		private static void OnFlagLevelEnded(object sender, ModBoardEventArgs theArgs)
		{
			StopOwnedRainFoley();
		}

		/// <summary>
		/// 同步原版循环雨声与原版雨幕天气是否处于活动状态。只在边沿启停：多个酸雨/血酸雨施法者共享同一场雨，不重复叠加。
		/// 原版雷暴/种子雨已在播放时直接复用它的雨声，不额外创建；普通血雾不会触发雨声。
		/// </summary>
		private static void SyncRainFoley(object board, bool rainActive)
		{
			lock (sRainAudioGate)
			{
				try
				{
					// Board 已切换/销毁：旧 Board.Dispose 已释放它启动的雨声，只需丢弃本地所有权，避免误停下一关的原版雨声。
					if (sRainFoleyOwned && !ReferenceEquals(sRainFoleyBoard, board))
					{
						object oldApp = sRainFoleyBoard != null && sBoardAppField != null ? sBoardAppField.GetValue(sRainFoleyBoard) : null;
						bool oldStillCurrent = oldApp != null && sAppBoardField != null && ReferenceEquals(sAppBoardField.GetValue(oldApp), sRainFoleyBoard);
						if (oldStillCurrent) StopOwnedRainFoleyLocked(oldApp);
						else { sRainFoleyOwned = false; sRainFoleyBoard = null; }
					}
					object app = board != null && sBoardAppField != null ? sBoardAppField.GetValue(board) : null;
					if (!rainActive)
					{
						if (sRainFoleyOwned) StopOwnedRainFoleyLocked(app);
						return;
					}
					if (sRainFoleyOwned || board == null) return;
					object sound = app != null && sAppSoundSystemField != null ? sAppSoundSystemField.GetValue(app) : null;
					if (app == null || sound == null || sAppPlayFoley == null || sRainFoleyValue == null) return;
					// 原版暴雨/种子雨挑战已持有 FOLEY_RAIN：复用原版声音，不另起叠加，也不在天气结束时误停原版循环。
					if (sSoundIsFoleyPlaying != null && (bool)sSoundIsFoleyPlaying.Invoke(sound, new[] { sRainFoleyValue })) return;
					sAppPlayFoley.Invoke(app, new[] { sRainFoleyValue });
					sRainFoleyOwned = true; sRainFoleyBoard = board;
					SpellLogger.Info("[flag-zombie] 酸雨/血酸雨：开始循环原版雨声 FOLEY_RAIN");
				}
				catch (Exception ex) { SpellLogger.Warn("[flag-zombie] rain foley start failed: " + ex.Message); }
			}
		}

		private static void StopOwnedRainFoley()
		{
			lock (sRainAudioGate)
			{
				if (!sRainFoleyOwned) return;
				try
				{
					object oldBoard = sRainFoleyBoard;
					object app = oldBoard != null && sBoardAppField != null ? sBoardAppField.GetValue(oldBoard) : null;
					bool stillCurrent = app != null && sAppBoardField != null && ReferenceEquals(sAppBoardField.GetValue(app), oldBoard);
					if (stillCurrent) StopOwnedRainFoleyLocked(app);
					else { sRainFoleyOwned = false; sRainFoleyBoard = null; }
				}
				catch (Exception ex) { SpellLogger.Warn("[flag-zombie] rain foley stop failed: " + ex.Message); }
			}
		}

		private static void StopOwnedRainFoleyLocked(object app)
		{
			try
			{
				object sound = app != null && sAppSoundSystemField != null ? sAppSoundSystemField.GetValue(app) : null;
				if (sound != null && sSoundStopFoley != null && sRainFoleyValue != null) sSoundStopFoley.Invoke(sound, new[] { sRainFoleyValue });
			}
			finally { sRainFoleyOwned = false; sRainFoleyBoard = null; }
			SpellLogger.Info("[flag-zombie] 酸雨/血酸雨：停止循环原版雨声 FOLEY_RAIN");
		}

		private static void DrawFlagWorldCallback(ModDrawContext dc)
		{
			try
			{
				object board = dc != null && dc.Board != null ? dc.Board : ModSceneQuery.CurrentBoard();
				if (board == null) return;
				int tick = SpellSystem.GetCurrentTick(board);
				ModZombieView[] zombies = ModSceneApi.GetZombies(board, false);
				for (int i = 0; i < zombies.Length; i++)
				{
					object raw = zombies[i].Zombie;
					if (raw == null) continue;
					if (ModWaveApi.IsNonGameplayZombie(raw) || IsDeadOrDying(raw)) continue;
					bool isElite2 = sElite2ArchetypeId > 0 ? zombies[i].ArchetypeId == sElite2ArchetypeId : string.Equals(zombies[i].ArchetypeContentId, Elite2Id, StringComparison.OrdinalIgnoreCase);
					if (isElite2) DrawElite2YellowHalo(board, raw, tick);
					if (HasStatusSafe(raw, HolyShieldStatusId)) DrawHolyShieldRing(board, raw, tick);
					if (HasStatusSafe(raw, StrongLightErosionStatusId)) DrawErosionMark(board, raw, tick);
					if (HasStatusSafe(raw, BloodMistHealStatusId)) DrawBloodHealPlus(board, raw, tick);
					if (HasStatusSafe(raw, AcidifiedStatusId)) DrawAcidifiedDroplets(board, raw, tick);
					float drumMult = GetDrumSpeedMultiplier(board, raw);
					if (drumMult >= 1.5f && drumMult < 3.5f) DrawDrumSpeedFx(board, raw, tick);
					if (HasStatusSafe(raw, DrumSelfSlowStatusId)) DrawDrumSelfSlowFx(board, raw, tick);
				}
				DrawMindControlFx(board, zombies, tick);
				ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
				for (int i = 0; i < plants.Length; i++)
				{
					object raw = plants[i].Plant;
					if (raw == null || IsPlantDead(raw)) continue;
					if (HasStatusSafe(raw, ExcommunicationStatusId)) DrawExcommunicationMark(board, raw, tick);
					if (HasStatusSafe(raw, ConfusionStatusId)) DrawConfusionFx(board, raw, tick);
				}
				List<AuraSource> auras = GetActiveAuraSnapshot(board, tick);
				bool rainAudioActive = false;
				if (auras.Count > 0)
				{
					// 三种表现互斥归类：普通酸雨=绿色雨幕；血雾单独=体积雾带（无雨）；
					// 血酸雨=仅红色雨幕（即使内部同时累积酸/血持续时间也不绘制雾气）。
					bool greenAcidRain = false, redBloodAcidRain = false;
					for (int i = 0; i < auras.Count; i++)
					{
						AuraSource aura = auras[i];
						if (aura.BloodAcidExpireTick > tick) { redBloodAcidRain = true; continue; }
						if (aura.AcidExpireTick > tick) greenAcidRain = true;
						if (aura.BloodExpireTick > tick) DrawBloodMistRow(board, aura.Caster, tick);
					}
					// 下雨时整屏压暗：先铺低透明度阴沉色调，再在其上绘制雨幕，让雨丝保持明亮、世界明显暗沉。
					if (greenAcidRain || redBloodAcidRain) DrawRainOvercast(tick, greenAcidRain, redBloodAcidRain);
					if (greenAcidRain) DrawVanillaStyleRain(board, tick, false);
					if (redBloodAcidRain) DrawVanillaStyleRain(board, tick, true);
					rainAudioActive = greenAcidRain || redBloodAcidRain;
				}
				// 与视觉同一归类：酸雨/血酸雨有雨声，普通血雾保持安静；天气消失或施法者死亡后的下一次绘制即停止。
				SyncRainFoley(board, rainAudioActive);
				DrawSmiteBeams(board, tick);
			}
			catch (Exception ex)
			{
				if (sFxDrawErrors++ < 3) SpellLogger.Warn("[flag-zombie] world fx draw exception: " + ex.Message);
			}
		}

		private static bool HasStatusSafe(object entity, string statusId)
		{
			try { return ModStatusRegistry.HasStatus(entity, statusId); }
			catch { return false; }
		}

		/// <summary>混乱：受影响植物头顶紫蓝色旋转眩晕星环 + 双向打转的虚线弧，明确区别于永久魅惑的紫色染色。</summary>
		private static void DrawConfusionFx(object board, object plant, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, plant, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + Math.Max(2f, h * 0.16f));
			float rx = Math.Max(14f, w * 0.34f);
			float ry = Math.Max(4f, rx * 0.32f);
			float a = tick * 0.13f;
			byte pulse = (byte)(185 + (int)(Math.Sin(tick * 0.17f) * 45f));
			DrawEllipseArc(cx, cy, rx + 5f, ry + 3f, a, 4.9f, 12, 1, new SexyColor(116, 104, 255, (byte)(pulse / 2)));
			for (int i = 0; i < 3; i++)
			{
				float ang = a + i * 2.094f;
				int sx = cx + (int)Math.Round(Math.Cos(ang) * rx);
				int sy = cy + (int)Math.Round(Math.Sin(ang) * ry);
				// 小星形：中心亮点 + 十字星芒
				ModUIPaint.Circle(sx, sy, 3, new SexyColor(132, 120, 255, pulse));
				ModDrawApi.DrawLine(sx - 4, sy, sx + 4, sy, 1, new SexyColor(235, 225, 255, pulse));
				ModDrawApi.DrawLine(sx, sy - 4, sx, sy + 4, 1, new SexyColor(235, 225, 255, pulse));
			}
			// 打转小螺旋，强化“晕头转向”反馈
			int prevX = cx, prevY = cy + 1;
			for (int seg = 1; seg <= 8; seg++)
			{
				float ang = tick * 0.17f - seg * 0.5f;
				float rad = seg * 1.25f;
				int nx = cx + (int)(Math.Cos(ang) * rad);
				int ny = cy + (int)(Math.Sin(ang) * rad * 0.55f);
				ModDrawApi.DrawLine(prevX, prevY, nx, ny, 1, new SexyColor(170, 150, 255, (byte)(210 - seg * 14)));
				prevX = nx; prevY = ny;
			}
		}

		/// <summary>鼓动加速（2x）：受激励僵尸身后橙金色扩散鼓点声波弧 + 身周向上跃动的金色节拍粒子。</summary>
		private static void DrawDrumSpeedFx(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.48f);
			float rx = Math.Max(20f, w * 0.58f);
			float ry = Math.Max(9f, h * 0.25f);
			float beat = (tick % 50) / 50f;
			for (int side = 0; side < 2; side++)
			{
				int dir = side == 0 ? -1 : 1;
				for (int wave = 0; wave < 3; wave++)
				{
					float p = (beat + wave * 0.33f) % 1f;
					byte alpha = (byte)Math.Max(0, 225 * (1f - p));
					int centerX = cx + dir * (int)(rx + p * 26f);
					DrawEllipseArc(centerX, cy, 10f + p * 8f, ry + p * 5f, dir > 0 ? -0.95f : (float)Math.PI - 0.95f, 1.9f, 6, 2, new SexyColor(255, 176, 54, alpha));
				}
			}
			// 头顶上冲的三枚节拍箭头（暖橙金，区别于心灵操纵的紫色电弧）
			int baseY = (int)Math.Round(y + h * 0.12f);
			for (int k = 0; k < 3; k++)
			{
				int ph = (tick + k * 17) % 50;
				float lift = ph / 50f;
				int px = cx - 26 + k * 26;
				int py = baseY - (int)(lift * 22f) - k % 2 * 5;
				byte a = (byte)Math.Max(0, 220 * (1f - lift));
				SexyColor c = k == 1 ? new SexyColor(255, 218, 98, a) : new SexyColor(255, 138, 48, a);
				ModUIPaint.Circle(px, py, 3, c);
				ModDrawApi.DrawLine(px, py + 5, px + 4, py + 9, 2, c);
				ModDrawApi.DrawLine(px, py + 5, px - 4, py + 9, 2, c);
			}
			DrawEllipseArc(cx, cy + 4, rx, ry, tick * 0.06f, 2.0f, 8, 2, new SexyColor(255, 190, 72, (byte)(160 + (int)(55 * Math.Sin(tick * 0.25f)))));
		}

		/// <summary>鼓动自身反噬：施法者头顶下落的重压箭头与脚下暗橙灰色迟滞环。</summary>
		private static void DrawDrumSelfSlowFx(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.48f);
			float rx = Math.Max(20f, w * 0.58f);
			float ry = Math.Max(8f, h * 0.25f);
			byte a = (byte)(170 + (int)(40f * Math.Sin(tick * 0.15f)));
			DrawEllipseArc(cx, cy + 8, rx, ry, -tick * 0.025f, 5.2f, 12, 2, new SexyColor(168, 122, 106, a));
			int bob = (int)(Math.Sin(tick * 0.18f) * 3f);
			int ay = (int)Math.Round(y + h * 0.10f) + bob;
			for (int k = 0; k < 2; k++)
			{
				SexyColor c = new SexyColor(206, 142, 116, (byte)(210 - k * 65));
				int top = ay - 10 - k * 9;
				ModDrawApi.DrawLine(cx, top, cx - 7, top + 8, 2, c);
				ModDrawApi.DrawLine(cx, top, cx + 7, top + 8, 2, c);
			}
			ModDrawApi.DrawLine(cx, ay - 8, cx, ay + 5, 2, new SexyColor(206, 142, 116, 205));
		}

		/// <summary>酸化状态个体反馈：受影响植物/僵尸头顶缓慢滴落的黄绿色酸液珠。</summary>
		private static void DrawAcidifiedDroplets(object board, object entity, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, entity, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int top = (int)Math.Round(y);
			for (int k = 0; k < 3; k++)
			{
				int phase = (tick + k * 23) % 70;
				float p = phase / 70f;
				byte a = (byte)Math.Max(0, 210 * (1f - p));
				int spacing = Math.Max(8, (int)(w / 5f));
				int px = cx + (k - 1) * spacing;
				int py = top - 6 + (int)(p * 24f);
				ModUIPaint.Circle(px, py, 2, new SexyColor(168, 230, 92, a));
				ModDrawApi.DrawLine(px, py - 4, px, py - 1, 1, new SexyColor(196, 244, 120, a));
			}
		}

		/// <summary>
		/// 心灵操纵专属表现：
		/// 效果1·驱使：施法者脚下/身周洋红色旋转命令光环与颅内脉冲线；
		/// 效果2·魅惑：被选中的植物身上扩散桃红色心环与上升光点（植物本体同时由宿主原生紫色魅惑染色）；
		/// 效果3·全屏加速：施法者紫金光环，所有实际获得 4x 加速的僵尸两侧出现紫白速度电弧。
		/// 纯内容层绘制，不修改原版实体颜色字段。
		/// </summary>
		private static void DrawMindControlFx(object board, ModZombieView[] zombies, int tick)
		{
			if (board == null || zombies == null) return;
			bool anyMindSpeedAura = false;
			for (int i = 0; i < zombies.Length; i++)
			{
				object raw = zombies[i].Zombie;
				if (raw == null || ModWaveApi.IsNonGameplayZombie(raw) || IsDeadOrDying(raw)) continue;
				CasterState st;
				if (!sStates.TryGetValue(raw, out st) || st == null) continue;
				float x, y, w, h;
				if (TryGetBounds(board, raw, out x, out y, out w, out h))
				{
					int cx = (int)Math.Round(x + w * 0.5f);
					int cy = (int)Math.Round(y + h * 0.48f);
					float rx = Math.Max(22f, w * 0.68f);
					float ry = Math.Max(10f, h * 0.28f);
					// 普通“驱使”被动每次释放：施法者身周扩散洋红命令波，与持续10s的心灵操纵·驱使子模式可叠加。
					int driveAge = tick - st.DriveFxTick;
					if (driveAge >= 0 && driveAge <= 120)
					{
						float dp = driveAge / 120f;
						float dFade = 1f - dp;
						byte da = (byte)Math.Max(0, 235 * dFade);
						float drx = rx + dp * 34f, dry = ry + dp * 17f;
						DrawEllipseArc(cx, cy, drx, dry, tick * 0.10f, 5.4f, 14, 2, new SexyColor(226, 90, 255, da));
						DrawEllipseArc(cx, cy, drx * 0.72f, dry * 0.72f, -tick * 0.14f, 4.0f, 10, 1, new SexyColor(255, 184, 250, da));
						// 向外发出的三枚命令信号箭头
						for (int k = 0; k < 3; k++)
						{
							int dx = cx + (int)Math.Cos(k * 2.094f - 0.52f) * (int)(drx + 8f);
							int dy = cy + (int)Math.Sin(k * 2.094f - 0.52f) * (int)(dry + 4f);
							ModUIPaint.Circle(dx, dy, 3, new SexyColor(255, 150, 235, da));
							ModDrawApi.DrawLine(dx - 4, dy, dx + 4, dy, 1, new SexyColor(255, 225, 250, da));
							ModDrawApi.DrawLine(dx, dy - 4, dx, dy + 4, 1, new SexyColor(255, 225, 250, da));
						}
					}
					if (st.MindFxMode == 1 && tick >= st.MindFxStartTick && tick < st.MindFxExpireTick)
					{
						float angle = tick * 0.11f;
						for (int arc = 0; arc < 3; arc++)
							DrawEllipseArc(cx, cy, rx + arc * 3f, ry + arc * 2f, angle * (arc % 2 == 0 ? 1f : -1.2f) + arc * 2.094f, 1.2f, 9, arc == 0 ? 2 : 1, new SexyColor(224, 86, 255, (byte)(220 - arc * 35)));
						// 每 200t 一次向外扩散的命令波纹
						int phase = (tick - st.MindFxStartTick) % 200;
						if (phase < 44)
						{
							float p = phase / 44f;
							byte a = (byte)(190 * (1f - p));
							DrawEllipseArc(cx, cy, rx + p * 22f, ry + p * 11f, tick * 0.05f, 4.8f, 12, 2, new SexyColor(255, 164, 255, a));
							for (int k = 0; k < 3; k++)
							{
								int dx = (int)(Math.Cos(k * 2.094f + 0.5f) * (rx + p * 16f));
								int dy = (int)(Math.Sin(k * 2.094f + 0.5f) * (ry + p * 8f));
								ModUIPaint.Circle(cx + dx, cy + dy, 2, new SexyColor(255, 195, 250, a));
							}
						}
					}
					else if (st.MindFxMode == 3 && tick >= st.MindFxStartTick && tick < st.MindFxExpireTick)
					{
						anyMindSpeedAura = true;
						float angle = tick * 0.075f;
						DrawEllipseArc(cx, cy, rx, ry, angle, 4.6f, 12, 2, new SexyColor(255, 206, 96, 215));
						DrawEllipseArc(cx, cy, rx * 1.13f, ry * 1.13f, -angle * 1.5f, 3.0f, 10, 1, new SexyColor(190, 120, 255, 210));
					}
				}
				// 魅惑命中瞬间：桃红光环从目标植物向外扩散约 1.2s
				int charmAge = tick - st.MindCharmFxTick;
				if (st.MindCharmTarget != null && charmAge >= 0 && charmAge <= 120)
				{
					float px, py, pw, ph;
					if (TryGetBounds(board, st.MindCharmTarget, out px, out py, out pw, out ph))
					{
						float cp = charmAge / 120f;
						byte ca = (byte)Math.Max(0, 235 * (1f - cp));
						int ccx = (int)Math.Round(px + pw * 0.5f);
						int ccy = (int)Math.Round(py + ph * 0.45f);
						float crx = Math.Max(16f, pw * 0.48f) + cp * 26f;
						float cry = Math.Max(8f, ph * 0.20f) + cp * 13f;
						DrawEllipseArc(ccx, ccy, crx, cry, tick * 0.14f, 5.4f, 14, 2, new SexyColor(255, 102, 188, ca));
						DrawEllipseArc(ccx, ccy, crx * 0.68f, cry * 0.68f, -tick * 0.18f, 4.2f, 10, 1, new SexyColor(255, 196, 228, ca));
						for (int k = 0; k < 5; k++)
						{
							float a = k * 1.2566f + tick * 0.06f;
							int sx = ccx + (int)(Math.Cos(a) * crx * 0.85f);
							int sy = ccy + (int)(Math.Sin(a) * cry * 0.85f) - (int)(cp * 18f);
							ModUIPaint.Circle(sx, sy, 2, new SexyColor(255, 150, 214, ca));
						}
					}
				}
			}
			if (!anyMindSpeedAura) return;
			// 对每个真正吃到 4x 心灵加速的僵尸绘制随行进方向后掠的紫白速度电弧。
			for (int i = 0; i < zombies.Length; i++)
			{
				object raw = zombies[i].Zombie;
				if (raw == null || IsDeadOrDying(raw)) continue;
				float mult = GetDrumSpeedMultiplier(board, raw);
				if (mult < 3.5f) continue;
				float x, y, w, h;
				if (!TryGetBounds(board, raw, out x, out y, out w, out h)) continue;
				int cy = (int)Math.Round(y + h * 0.5f);
				int left = (int)Math.Round(x - 5f);
				int right = (int)Math.Round(x + w + 5f);
				int phase = tick % 24;
				for (int side = 0; side < 2; side++)
				{
					int bx = side == 0 ? left : right;
					int y0 = cy - (int)(h * 0.26f) + (phase * 2) % 14;
					for (int seg = 0; seg < 4; seg++)
					{
						int x1 = bx + (side == 0 ? -1 : 1) * (seg * 3 + (int)(Math.Sin(tick * 0.41f + seg + i) * 4f));
						int y1 = y0 + seg * 11;
						int x2 = bx + (side == 0 ? -1 : 1) * ((seg + 1) * 3 + (int)(Math.Sin(tick * 0.47f + seg + 1 + i) * 4f));
						int y2 = y0 + (seg + 1) * 11;
						byte a = (byte)(205 - seg * 35);
						ModDrawApi.DrawLine(x1, y1, x2, y2, 2, new SexyColor(196, 132, 255, a));
						ModDrawApi.DrawLine(x1 + (side == 0 ? 1 : -1), y1, x2 + (side == 0 ? 1 : -1), y2, 1, new SexyColor(250, 232, 255, a));
					}
				}
			}
		}

		private static void DrawEllipseArc(int cx, int cy, float rx, float ry, float startRad, float sweepRad, int segments, int thickness, SexyColor color)
		{
			if (segments < 1) return;
			int prevX = cx + (int)Math.Round(Math.Cos(startRad) * rx);
			int prevY = cy + (int)Math.Round(Math.Sin(startRad) * ry);
			for (int i = 1; i <= segments; i++)
			{
				float a = startRad + sweepRad * i / segments;
				int x = cx + (int)Math.Round(Math.Cos(a) * rx);
				int y = cy + (int)Math.Round(Math.Sin(a) * ry);
				ModDrawApi.DrawLine(prevX, prevY, x, y, thickness, color);
				prevX = x; prevY = y;
			}
		}

		/// <summary>精英2 周围黄色光圈：随 tick 旋转的两层金色弧环 + 低透明度脚下辉光。</summary>
		private static void DrawElite2YellowHalo(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.60f);
			float rx = Math.Max(20f, w * 0.68f + 6f);
			float ry = Math.Max(10f, h * 0.25f);
			int pulse = (int)(Math.Sin(tick * 0.09f) * 18f);
			ModUIPaint.Circle(cx, cy, (int)(rx * 0.62f), new SexyColor(255, 208, 48, (byte)Math.Max(0, Math.Min(255, 24 + pulse / 2))));
			float baseAngle = tick * 0.055f;
			for (int arc = 0; arc < 3; arc++)
			{
				DrawEllipseArc(cx, cy, rx, ry, baseAngle + arc * 2.094f, 1.75f, 10, 2, new SexyColor(255, 216, 64, (byte)Math.Max(0, Math.Min(255, 210 + pulse))));
				DrawEllipseArc(cx, cy, rx * 0.78f, ry * 0.78f, -baseAngle * 1.3f + arc * 2.094f, 1.25f, 8, 1, new SexyColor(255, 242, 168, (byte)Math.Max(0, Math.Min(255, 185 + pulse))));
			}
		}

		/// <summary>圣盾环绕：受圣盾状态保护的僵尸周围显示旋转的金白色弧环。</summary>
		private static void DrawHolyShieldRing(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.48f);
			float rx = Math.Max(18f, w * 0.62f + 4f);
			float ry = Math.Max(9f, h * 0.29f);
			float angle = tick * 0.09f;
			for (int arc = 0; arc < 3; arc++)
			{
				DrawEllipseArc(cx, cy, rx, ry, angle + arc * 2.094f, 1.35f, 10, 2, new SexyColor(255, 236, 156, 225));
				DrawEllipseArc(cx, cy, rx * 1.12f, ry * 1.12f, -angle + arc * 2.094f + 0.6f, 0.8f, 8, 1, new SexyColor(255, 250, 220, 185));
			}
			for (int dot = 0; dot < 4; dot++)
			{
				float a = tick * 0.07f + dot * 1.5708f;
				int px = cx + (int)Math.Round(Math.Cos(a) * rx);
				int py = cy + (int)Math.Round(Math.Sin(a) * ry);
				ModUIPaint.Circle(px, py, 2, new SexyColor(255, 248, 206, 220));
			}
		}

		/// <summary>圣光侵蚀标记：施法者自身周围的灰金色缺口环，表示其正被圣光灼蚀（禁疗/禁增益）。</summary>
		private static void DrawErosionMark(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.40f);
			float rx = Math.Max(15f, w * 0.50f);
			float ry = Math.Max(8f, h * 0.22f);
			float angle = -tick * 0.035f;
			byte alpha = (byte)(150 + (int)(Math.Sin(tick * 0.14f) * 35f));
			for (int arc = 0; arc < 2; arc++)
				DrawEllipseArc(cx, cy, rx, ry, angle + arc * 3.1416f, 2.15f, 8, 1, new SexyColor(226, 204, 142, alpha));
		}

		private static void DrawBloodHealPlus(object board, object zombie, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, zombie, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int bob = (int)(Math.Sin(tick * 0.12f) * 2f);
			int cy = (int)Math.Round(y - 2f) + bob;
			int pulse = (int)(Math.Sin(tick * 0.16f) * 22f);
			byte alpha = (byte)Math.Max(0, Math.Min(255, 200 + pulse));
			SexyColor color = new SexyColor(255, 142, 168, alpha);
			ModUIPaint.Circle(cx, cy, 7, new SexyColor(220, 48, 84, (byte)Math.Max(0, (alpha - 100) / 2)));
			ModDrawApi.DrawLine(cx - 4, cy, cx + 4, cy, 2, color);
			ModDrawApi.DrawLine(cx, cy - 4, cx, cy + 4, 2, color);
		}

		private static void DrawExcommunicationMark(object board, object plant, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, plant, out x, out y, out w, out h)) return;
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.55f);
			float rx = Math.Max(16f, w * 0.60f);
			float ry = Math.Max(8f, h * 0.36f);
			float angle = tick * 0.04f;
			int pulse = (int)(Math.Sin(tick * 0.11f) * 30f);
			for (int arc = 0; arc < 2; arc++)
			{
				DrawEllipseArc(cx, cy, rx, ry, angle + arc * 3.1416f, 2.0f, 9, 2, new SexyColor(196, 70, 104, (byte)Math.Max(0, Math.Min(255, 190 + pulse))));
				DrawEllipseArc(cx, cy, rx + 4f, ry + 3f, -angle + arc * 3.1416f + 0.45f, 0.9f, 6, 1, new SexyColor(244, 214, 138, (byte)Math.Max(0, Math.Min(255, 170 + pulse))));
			}
			// 上方垂落的细小禁令印
			int py = (int)Math.Round(y + 2f);
			ModDrawApi.DrawLine(cx - 5, py - 4, cx + 5, py + 4, 1, new SexyColor(255, 224, 150, 210));
			ModDrawApi.DrawLine(cx + 5, py - 4, cx - 5, py + 4, 1, new SexyColor(255, 224, 150, 210));
		}

		/// <summary>
		/// 雨天阴沉滤镜：不替换原图，只在整个逻辑屏幕上叠一层低透明度冷/暗色遮罩，压暗草坪与角色并降低色彩明度。
		/// 酸雨偏冷青灰，血酸雨偏暗酒红；极缓慢的云层呼吸让压抑感不呆板。血雾单独出现时不调用（雾天不压暗）。
		/// </summary>
		private static void DrawRainOvercast(int tick, bool greenAcidRain, bool redBloodAcidRain)
		{
			int width = ModDrawApi.ScreenWidth, height = ModDrawApi.ScreenHeight;
			if (width <= 0) width = 800;
			if (height <= 0) height = 480;
			// 两层不同频率的缓慢起伏模拟雨云厚度变化，幅度小，不会闪烁；雨幕绘制在其后所以仍清晰可读。
			float cloud = 0.955f + 0.045f * (float)(Math.Sin(tick * 0.043f) * 0.68f + Math.Sin(tick * 0.019f + 1.3f) * 0.32f);
			int r, g, b;
			float baseAlpha;
			if (redBloodAcidRain && !greenAcidRain)
			{
				// 血酸雨：暗酒红/紫褐阴云，带不安与压迫感。
				r = 68; g = 6; b = 22; baseAlpha = 86f;
			}
			else if (greenAcidRain && !redBloodAcidRain)
			{
				// 酸雨：冷青灰阴空，压暗暖色草坪并保持酸性冷调。
				r = 16; g = 32; b = 42; baseAlpha = 82f;
			}
			else
			{
				// 不同施法者同时带来酸雨与血酸雨：暗紫褐混合阴云。
				r = 46; g = 14; b = 28; baseAlpha = 82f;
			}
			int alpha = (int)Math.Round(baseAlpha * cloud);
			if (alpha <= 0) return;
			ModDrawApi.FillRect(0, 0, width, height, new SexyColor(r, g, b, Math.Max(0, Math.Min(255, alpha))));
		}

		/// <summary>
		/// 仿原版雷暴天气的下雨表现（不包含闪电/雷声/原版雨滴粒子逻辑）：直接使用原版 IMAGE_RAIN 图集做两层错位斜向循环滚动。
		/// 第一层保持 100×100 原速原密度(5×4 块)，第二层按原版放大 1.7 倍并用 161/33 两个互质周期形成更密的前景雨幕；仅改变色调。
		/// 酸雨=荧光酸绿，血酸雨=血红；纯表现，不参与伤害判定。
		/// </summary>
		private static void DrawVanillaStyleRain(object board, int tick, bool blood)
		{
			if (board == null) return;
			int boardX = 0;
			try
			{
				FieldInfo mx = board.GetType().GetField("mX", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (mx != null) boardX = Convert.ToInt32(mx.GetValue(board), CultureInfo.InvariantCulture);
			}
			catch { boardX = 0; }
			int alignment = boardX > 0 ? ((boardX + 100) / 100) * -100 : (boardX / 100) * -100;
			int t = tick < 0 ? 0 : tick;
			// 与原版 Challenge.DrawRain 完全相同的阶段：x 从 0 匀速滑到 -100，同时 y 从 -100 落到 0，利用同图重复形成无缝循环。
			int backX = -((t % 100) * 100 / 100);
			int backY = -100 + ((t % 20) * 100 / 20);
			SexyColor tint = blood ? new SexyColor(255, 58, 78, 236) : new SexyColor(174, 255, 126, 228);
			const string rainImage = "IMAGE_RAIN";
			for (int i = 0; i < 5; i++)
				for (int j = 0; j < 4; j++)
				{
					int x = alignment + backX + i * 100;
					int y = backY + j * 100;
					ModDrawApi.DrawAtlasImageStretched(rainImage, x, y, 100, 100, tint);
				}
			int frontX = -((t % 161) * 100 / 161);
			int frontY = -100 + ((t % 33) * 100 / 33);
			for (int k = 0; k < 5; k++)
				for (int l = 0; l < 4; l++)
				{
					int x = (int)Math.Round((alignment + frontX + k * 100) * 1.7f);
					int y = (int)Math.Round((frontY + l * 100) * 1.7f);
					ModDrawApi.DrawAtlasImageStretched(rainImage, x, y, 170, 170, tint);
				}
		}

		/// <summary>
		/// 血雾：沿施法者所在行铺设真正的体积雾气——多层程序化 fBm 非圆形雾团（深红底雾/猩红主雾/浅玫瑰高光雾），
		/// 各自以不同振幅、相位漂移、缓慢呼吸放大缩小并轻微旋转，边缘 alpha 自然衰减到 0，重叠成连续云带而非硬边圆圈。
		/// </summary>
		private static void DrawBloodMistRow(object board, object caster, int tick)
		{
			float x, y, w, h;
			if (!TryGetBounds(board, caster, out x, out y, out w, out h)) return;
			int left, top, right, bottom;
			try
			{
				if (!ModNativeWorldApi.GetFieldBounds(board, out left, out top, out right, out bottom)) { left = (int)(x - w * 5f); right = (int)(x + w * 5f); }
			}
			catch { left = (int)(x - w * 5f); right = (int)(x + w * 5f); }
			float unit = Math.Max(76f, w);
			float rowY = y + h * 0.56f;
			float halfSpan = Math.Max(unit * 3.1f, (right - left) * 0.39f);
			float startX = Math.Max(left - unit * 0.25f, x + w * 0.5f - halfSpan);
			float endX = Math.Min(right + unit * 0.25f, x + w * 0.5f + halfSpan);
			float span = endX - startX;
			if (span < 16f) return;
			// 三层在同一行带内错位叠加：后层宽而暗、主层饱和、前层小且偏亮，避免任何单团被看成几何圆。
			for (int layer = 0; layer < 3; layer++)
			{
				int count = layer == 0 ? 8 : (layer == 1 ? 10 : 8);
				float widthBase = unit * (layer == 0 ? 2.9f : (layer == 1 ? 2.35f : 1.7f));
				// 血雾需在草坪/泥地上清晰可辨：比早期版本显著提高每层浓度与红色饱和度，同时保留局部空隙与柔软边缘，不做成实心红墙。
				float alphaBase = layer == 0 ? 152f : (layer == 1 ? 124f : 76f);
				int r = layer == 0 ? 174 : (layer == 1 ? 250 : 255);
				int g = layer == 0 ? 14 : (layer == 1 ? 30 : 140);
				int b = layer == 0 ? 46 : (layer == 1 ? 60 : 158);
				for (int i = 0; i < count; i++)
				{
					float norm = (i + 0.5f) / count;
					float phase = i * 2.17f + layer * 0.93f;
					float driftAmp = layer == 0 ? 24f : (layer == 1 ? 34f : 46f);
					float drift = (float)(Math.Sin(tick * 0.011f + phase) * driftAmp + Math.Sin(tick * 0.026f + phase * 1.71f) * driftAmp * 0.34f);
					float cx = startX + norm * span + drift;
					// 每团在行带上下有独立偏移并随相位起伏，前后层交错成不规则云雾轮廓，而非同轴椭圆。
					float lobeY = unit * (layer == 0 ? 0.24f : (layer == 1 ? 0.34f : 0.46f));
					float cy = rowY + (layer - 1) * h * (layer == 0 ? 0.05f : 0.10f)
						+ (float)(Math.Sin(phase * 2.73f + layer * 1.17f) * lobeY)
						+ (float)(Math.Sin(tick * 0.019f + phase * 1.37f) * lobeY * 0.36f
						+ Math.Cos(tick * 0.034f + phase * 0.77f) * (layer == 2 ? 9f : 5f));
					float breath = 0.86f + 0.14f * (float)Math.Sin(tick * 0.029f + phase * 0.83f);
					float sizeVar = 0.68f + 0.52f * (float)(0.5 + 0.5 * Math.Sin(phase * 2.31f + layer * 1.2f));
					float width = widthBase * breath * sizeVar;
					float height = width * (layer == 0 ? 0.58f : (layer == 1 ? 0.50f : 0.43f));
					float rotation = (float)(Math.Sin(tick * 0.012f + phase * 1.63f) * (layer == 2 ? 0.38f : 0.24f) + Math.Cos(phase * 1.91f) * 0.13f);
					// 施法者附近更浓，向雾带两端平滑变淡；各团自身相位呼吸，整体不出现硬边界。
					float edgeFade = 0.30f + 0.70f * (float)Math.Pow(Math.Sin(Math.PI * norm), 0.85);
					float centerBias = 0.68f + 0.32f / (1f + Math.Abs(norm - 0.5f) * 3.1f);
					// 沿雾带滚动的密度波：局部浓淡起伏，部分团块淡出留出空隙，避免形成规则均匀的红色椭圆。
					float bankWave = 0.50f + 0.50f * (float)Math.Sin(norm * 9.7f + layer * 2.13f + tick * 0.007f + (float)Math.Sin(phase * 1.33f) * 0.9f);
					float pulse = 0.66f + 0.34f * (float)Math.Sin(tick * 0.036f + phase * 0.91f);
					int alpha = (int)Math.Round(alphaBase * edgeFade * centerBias * bankWave * pulse);
					if (alpha <= 1) continue;
					ModDrawApi.DrawSoftFog(cx, cy, width, height, rotation, new SexyColor(r, g, b, Math.Max(0, Math.Min(255, alpha))), (i + layer * 2) & 3);
				}
			}
		}

		/// <summary>圣光裁决：对该行植物劈下的金色光柱、落点光环与飞散光尘，约 0.7s 淡出。</summary>
		private static void DrawSmiteBeams(object board, int tick)
		{
			SmiteFx[] snapshot;
			lock (sFxGate)
			{
				sSmiteFx.RemoveAll(f => f == null || tick - f.StartTick > f.DurationTicks || tick < f.StartTick - 1000);
				if (sSmiteFx.Count == 0) return;
				snapshot = sSmiteFx.ToArray();
			}
			for (int i = 0; i < snapshot.Length; i++)
			{
				SmiteFx fx = snapshot[i];
				if (fx == null || !ReferenceEquals(fx.Board, board)) continue;
				int age = tick - fx.StartTick;
				if (age < 0 || age > fx.DurationTicks) continue;
				float p = Math.Max(0f, Math.Min(1f, age / (float)Math.Max(1, fx.DurationTicks)));
				float fade = 1f - p;
				float px, py;
				try
				{
					px = ModNativeWorldApi.DesignToScreenX(board, fx.DesignX);
					py = ModNativeWorldApi.DesignToScreenY(board, fx.DesignY);
				}
				catch { continue; }
				int cx = (int)Math.Round(px);
				int by = (int)Math.Round(py);
				// 光柱从高空落下，前 25% 时间快速变亮，随后淡出并收窄
				float punch = p < 0.25f ? p / 0.25f : 1f;
				byte alphaOuter = (byte)Math.Max(0, Math.Min(255, (int)(150 * fade * punch)));
				byte alphaCore = (byte)Math.Max(0, Math.Min(255, (int)(245 * fade)));
				int topY = by - 300;
				int halfOuter = Math.Max(1, (int)(11f * fade + 2f));
				int halfCore = Math.Max(1, (int)(4f * fade + 1f));
				if (alphaOuter > 2)
				{
					for (int off = -halfOuter; off <= halfOuter; off++)
						ModDrawApi.DrawLine(cx + off, topY, cx + (int)(off * 0.55f), by + 3, 1, new SexyColor(255, 208, 96, (byte)Math.Max(0, alphaOuter - Math.Abs(off) * 9)));
				}
				if (alphaCore > 2)
				{
					for (int off = -halfCore; off <= halfCore; off++)
						ModDrawApi.DrawLine(cx + off, topY, cx + (int)(off * 0.6f), by + 3, 1, new SexyColor(255, 250, 226, alphaCore));
				}
				// 落点冲击光环与光尘
				int ringR = (int)(12f + 38f * p);
				int ringAlpha = (byte)Math.Max(0, Math.Min(255, (int)(220 * fade)));
				if (ringAlpha > 2)
				{
					for (int arc = 0; arc < 2; arc++)
						DrawEllipseArc(cx, by, ringR + arc * 5, (ringR + arc * 5) * 0.42f, arc * 1.6f + tick * 0.05f, 4.6f, 12, arc == 0 ? 2 : 1, new SexyColor(255, 226, 140, ringAlpha));
					ModUIPaint.Circle(cx, by - 2, Math.Max(2, (int)(8f * fade) + 2), new SexyColor(255, 252, 232, (byte)Math.Max(0, Math.Min(255, (int)(210 * fade)))));
					for (int s = 0; s < 6; s++)
					{
						float a = s * 1.047f + tick * 0.04f;
						int sx = cx + (int)(Math.Cos(a) * (ringR + 8));
						int sy = by - 8 + (int)(Math.Sin(a) * (ringR * 0.5f + 4)) - (int)(p * 22f);
						ModUIPaint.Circle(sx, sy, Math.Max(1, (int)(3f * fade)), new SexyColor(255, 228, 128, ringAlpha));
					}
				}
			}
		}
	}
}
