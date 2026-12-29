// ============================================================================
// 内容侧：设计文档「铁桶僵尸」组（本体 + 精英1/2）特性与关联法术
//
// 本文件只位于 MagicEdition 内容层，不修改宿主或其它已有内容文件。
//   本体 ZOMBIE_PAIL：保持原版行为，原版铁桶 1100，无技能。
//   精英1：点数1/权重1000；本体 810（270×3）；速度 ×0.5；移除原版铁桶，
//          改用 Mod 防具系统注册的「矮坚果」头部防具（3000 HP、三态图像 坚果/裂纹1/裂纹2）；
//          全部伤害 -25%（先结算减免再交给宿主护甲/本体）；抽取池 = 代受 + 土壁。
//   精英2：点数2/权重1000；速度 ×4；本体 270、保留原版铁桶 1100；黄色着色；
//          受到的全部伤害 +25%；抽取池 = 闪电传导 + 雷罚。
//   合成：雷电传导 = 闪电传导 + 雷罚（权重1、不手填法强；既有 SpellFusion 公式对 2 个原料按倍率 1 自动推断为 3.5，不进入随机池）。
//
// 用户确认口径/实现约定：
//   1) 精英1 的 25% 减伤在 Behaviour.OnTakeDamage 中处理：正整数伤害 d -> max(1, floor(3d/4))。
//   2) 精英2 的 25% 增伤在 Behaviour.OnTakeDamage 中处理：正整数伤害 d -> ceil(5d/4)。
//   3) 代受必须在所有僵尸的伤害入口生效，因此使用宿主公开的 ModHooks.AddPrefix<ModTakeDamageArgs>
//      （ModHookNames.ZombieTakeDamage，只读使用，不改宿主）。目标原始伤害 d：
//          - 转移基数 = floor(d/2)，目标保留 ceil(d/2)（一半向下取整转出）；
//          - 代受者承担的“转移原始伤害” = ceil(floor(d/2) × 0.75)（代受的 25% 减免）；
//          - 这笔伤害再统一走 ModZombieDamageApi.Damage(→TakeDamage)：精英1 的 25% 本体减伤再乘一次，
//            护甲正常吸收。d=100 时：目标 50；代受者收到原始 38，经自身减免后为 floor(38×0.75)=28
//            （对应 100×0.5×0.75×0.75=28.125 的整数近似）。
//          - 若这笔转移最终足以杀死代受者（按其当前护甲+本体整笔生存性判断），则目标本次伤害置 0，
//            改为把原始全额 d 交给代受者，只吃其自身正常减免（d=100 -> 75），不再叠加代受的 75%。
//          - 同一伤害事件只找一个代受源（同行、存活、仍绑定代受、按实体保存Id最小，其次场景顺序）；
//            嵌套的转移伤害带 ThreadStatic 标记，不会再次被代受或链式转嫁。
//   4) 土壁：使用 ModGridItemApi 自定义格位物品 earth_wall（格内 1100 HP、持久化在 item.Timer）。
//      首次正伤害请求时在受伤精英1 所在行/前方一列（僵尸朝左，即 col-1）及上下相邻行至多 3 格布墙：
//      空格直接放；有存活普通植物先用 ModPlantDamageApi 扣 300，植物仍存活则不放，死亡/移除后放；
//      已有格子物品直接叠放；同格已有土壁不重复。BlocksPlantingAt 拒绝种植。
//      子弹拦截：ModLevelEventApi.ProjectileUpdated 为宿主观测型事件，在其回调中对已飞入土壁格子的
//      植物阵营子弹调用原版 Projectile.Die()（反射公开方法）以消耗子弹并按子弹伤害扣除土壁 HP。
//      该路线不改宿主，但不是移动前取消；宿主若补“可取消的子弹更新前/碰撞”钩子即可无痛替换。
//   5) 闪电传导：入场 600t（首延迟）后每 300t 从自身释放；初始自身受 100（统一伤害）；
//      之后 5 跳、每跳间隔 20t，每跳以当前命中对象为中心、棋盘实际格子换算的行列 ±2（5×5）内，
//      随机选一个“不是当前对象”的存活植物/僵尸（允许重复命中本轮已命中者），造成 100 统一伤害；
//      无其他候选则提前终止。伤害源位置被快照，即使当前对象被这一跳打死，已释放的链仍从该格继续。
//   6) 雷罚：每 1000t 在本行存活且未被魅惑的植物中随机选 1；仅当有目标才先对自身造成 200 统一伤害，
//      随后所选植物仅立即释放一次闪电链（自身起始受100并继续5跳），不成为持续导体、不会每300t自动再放电。
//   7) 雷电传导（合成）：每 1000t 选最多 2 株互不相同、存活且未被魅惑的植物：先在本行随机取 1（若有），
//      再从全场其余植物随机补足到2株；至少选到1株才自伤200（一次），每个所选植物只立即释放一次链且不登记导体。
//   8) 所有绑定都是 Zombie passive / NoneCost；持久化工厂与 BindSpell 参数一致。导体集合与飞行中的
//      链/雷电视觉是棋盘运行态（不写入存档）；绑定倒计时、土壁 HP、精英1 土壁已触发标记随存档保存。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;
using Sexy.TodLib;

namespace MagicEdition.Gameplay
{
	public static class MagicBucketZombieContent
	{
		public const string OwnerId = "magic_edition";

		// ---- 原型 / 防具 / 格位物品 ----
		public const string Elite1Id = "magic_edition:bucket_zombie_elite1";
		public const string Elite2Id = "magic_edition:bucket_zombie_elite2";
		public const string DwarfWallnutArmorId = "magic_edition:dwarf_wallnut";
		public const string DwarfWallnutId = DwarfWallnutArmorId;
		public const string ArmorId = DwarfWallnutArmorId;
		public const string EarthWallId = "magic_edition:earth_wall";
		public const string EarthWallLocalId = "earth_wall";
		public const string DwarfWallnutArmorLocalId = "dwarf_wallnut";
		public const string FxLocalDrawId = "bucket_combat_fx";
		public const string EarthWallDrawId = "bucket_earth_wall";

		// ---- 法术 Id（与既有内容一致：法术用拼音命名，原型用英文命名） ----
		public const string SpellDaiShou = "magic_edition:dai_shou";
		public const string SpellTuBi = "magic_edition:tu_bi";
		public const string SpellLightningConduction = "magic_edition:shandian_chuandao";
		public const string SpellThunderPunishment = "magic_edition:lei_fa";
		public const string SpellThunderConduction = "magic_edition:leidian_chuandao";
		public const string RecipeThunderConduction = "magic_edition:fusion_leidian_chuandao";
		// 可读别名，方便接线/其它内容引用同一稳定 Id。
		public const string SpellShield = SpellDaiShou;
		public const string SpellEarthWall = SpellTuBi;
		public const string SpellShandianChuandao = SpellLightningConduction;
		public const string SpellChainLightning = SpellLightningConduction;
		public const string SpellLeiFa = SpellThunderPunishment;
		public const string SpellLeidianChuandao = SpellThunderConduction;
		public const string RecipeLeidianChuandao = RecipeThunderConduction;

		// ---- 数值（宿主 100 ticks = 1s） ----
		public const int TicksPerSecond = 100;
		public const int Elite1HealthScale = 3;
		public const float Elite1SpeedScale = 0.5f;
		public const float Elite2SpeedScale = 4f;
		public const int Elite1TintR = 255, Elite1TintG = 255, Elite1TintB = 255, Elite1TintA = 255;
		public const int Elite2TintR = 255, Elite2TintG = 230, Elite2TintB = 60, Elite2TintA = 255;
		public const int ElitePoints1 = 1, ElitePoints2 = 2;
		public const int EliteWeight = 1000;
		public const int VanillaPailHelmHealth = 1100;

		public const int DwarfWallnutHealth = 3000;
		// 预烘焙的镜像 50×54 三态 PNG（art/images/armor_wallnut_*.png），直接以原桶尺寸/朝向替换 anim_bucket，不再需要宿主矩阵校正。
		public const string DwarfWallnutImageFull = "armor_wallnut_full";
		public const string DwarfWallnutImageCracked1 = "armor_wallnut_cracked1";
		public const string DwarfWallnutImageCracked2 = "armor_wallnut_cracked2";
		/// <summary>Zombie.reanim 中承载铁桶/替换头饰图像的轨道；ModArmorVisual 把三态图覆盖到该轨道。</summary>
		public const string DwarfWallnutVisualTrack = "anim_bucket";

		public const int EarthWallHealth = 1100;
		public const int EarthWallPlantDamage = 300;
		public const int EarthWallRowSpan = 1;

		public const int ChainInitialDelayTicks = 600; // 入场 6s 后才首次释放
		public const int ChainReleaseIntervalTicks = 300; // 之后每 3s 一次
		public const int ChainHopIntervalTicks = 20; // 每跳 0.2s
		public const int ChainMaxJumps = 5; // 5 跳 + 起点 = 6 个对象
		public const int ChainDamage = 100;
		public const int ChainRangeCells = 2; // 当前格行列 ±2 => 5×5
		public const int ConductorDischargeIntervalTicks = 300;
		public const int ThunderPunishmentIntervalTicks = 1000;
		public const int ThunderConductionIntervalTicks = 1000;
		public const int ThunderSelfDamage = 200;
		public const int ThunderConductionTargetCount = 2;
		public const int DamageLightningFxTicks = 16;
		public const float Elite1DamageMultiplier = 0.75f;
		public const float ShieldTransferMultiplier = 0.75f;
		public const float Elite2DamageMultiplier = 1.25f;

		public const string DwarfWallnutTriggedSaveKey = "magic_edition:bucket.dwarf_wallnut_triggered.v1";
		private const float DefaultCellWidth = 80f;
		private const float DefaultCellHeight = 100f;

		// ===================== 反射字段 / 方法（不依赖宿主内部类型可见性） =====================

		private static readonly Assembly sLawn = typeof(ModZombieContext).Assembly;
		private static readonly Type sZombieT = sLawn.GetType("Lawn.Zombie");
		private static readonly Type sPlantT = sLawn.GetType("Lawn.Plant");
		private static readonly Type sProjectileT = sLawn.GetType("Lawn.Projectile");
		private static readonly Type sBoardT = sLawn.GetType("Lawn.Board");
		private static readonly Type sFoleyT = sLawn.GetType("Sexy.TodLib.FoleyType");
		private static readonly Type sParticleEffectT = sLawn.GetType("Sexy.TodLib.ParticleEffect");
		private static readonly FieldInfo sZombieRow = ZField("mRow");
		private static readonly FieldInfo sZombiePosX = ZField("mPosX");
		private static readonly FieldInfo sZombiePosY = ZField("mPosY");
		private static readonly FieldInfo sZombieBodyHealth = ZField("mBodyHealth");
		private static readonly FieldInfo sZombieDead = ZField("mDead");
		private static readonly FieldInfo sZombieVelX = ZField("mVelX");
		private static readonly FieldInfo sZombieRenderOrder = ZField("mRenderOrder");
		private static readonly FieldInfo sZombieBoard = sZombieT != null ? sZombieT.GetField("mBoard", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly FieldInfo sZombieModDefId = sZombieT != null ? sZombieT.GetField("mModZombieDefId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly MethodInfo sZombieIsDeadOrDying = sZombieT != null ? sZombieT.GetMethod("IsDeadOrDying", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly FieldInfo sZombieApp = sZombieT != null ? sZombieT.GetField("mApp", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;

		private static readonly FieldInfo sPlantDead = sPlantT != null ? sPlantT.GetField("mDead", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantHealth = sPlantT != null ? sPlantT.GetField("mPlantHealth", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantRow = sPlantT != null ? sPlantT.GetField("mRow", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantCol = sPlantT != null ? sPlantT.GetField("mPlantCol", BindingFlags.Public | BindingFlags.Instance) : null;

		private static readonly FieldInfo sBoardApp = sBoardT != null ? sBoardT.GetField("mApp", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sProjectilePosX = PField("mPosX");
		private static readonly FieldInfo sProjectilePosY = PField("mPosY");
		private static readonly FieldInfo sProjectileWidth = PField("mWidth");
		private static readonly FieldInfo sProjectileHeight = PField("mHeight");
		private static readonly FieldInfo sProjectileRow = PField("mRow");
		private static readonly FieldInfo sProjectileDead = PField("mDead");
		private static readonly FieldInfo sProjectileType = PField("mProjectileType");
		private static readonly FieldInfo sProjectileMotion = PField("mMotionType");
		private static readonly FieldInfo sProjectileFromCharmed = sProjectileT != null ? sProjectileT.GetField("mFromCharmedPlant", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		private static readonly MethodInfo sProjectileDie = sProjectileT != null ? sProjectileT.GetMethod("Die", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly MethodInfo sProjectileGetDef = sProjectileT != null ? sProjectileT.GetMethod("GetProjectileDef", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
		private static readonly MethodInfo sNativePlayFoley = sLawn.GetType("Lawn.LawnApp") != null && sFoleyT != null
			? sLawn.GetType("Lawn.LawnApp").GetMethod("PlayFoley", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { sFoleyT }, null) : null;
		private static readonly MethodInfo sNativeAddParticle = sLawn.GetType("Lawn.LawnApp") != null && sParticleEffectT != null
			? sLawn.GetType("Lawn.LawnApp").GetMethod("AddTodParticle", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(float), typeof(float), typeof(int), sParticleEffectT }, null) : null;

		private static FieldInfo ZField(string name)
		{
			return sZombieT != null ? sZombieT.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		}
		private static FieldInfo PField(string name)
		{
			return sProjectileT != null ? sProjectileT.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
		}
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
		private static int Int(object obj, string field, int fallback = 0)
		{
			if (obj == null) return fallback;
			FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
			if (f == null) return fallback;
			try { return Convert.ToInt32(f.GetValue(obj)); } catch { return fallback; }
		}
		private static float Float(object obj, string field, float fallback = 0f)
		{
			if (obj == null) return fallback;
			FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
			if (f == null) return fallback;
			try { return Convert.ToSingle(f.GetValue(obj)); } catch { return fallback; }
		}

		// ===================== 纯整数结算公式（可供自检直接断言） =====================

		/// <summary>精英1 本体/护甲受到伤害前的 25% 减伤：floor(3d/4)，正整数至少留 1。</summary>
		public static int MitigateElite1Damage(int theDamage)
		{
			if (theDamage <= 0) return theDamage;
			long reduced = (long)theDamage * 3L / 4L;
			if (reduced < 1L) reduced = 1L;
			return reduced > int.MaxValue ? int.MaxValue : (int)reduced;
		}

		/// <summary>精英2 受到伤害时增加 25%：ceil(5d/4)（整数上取整，低伤害也至少 +1）。</summary>
		public static int AmplifyElite2Damage(int theDamage)
		{
			if (theDamage <= 0) return theDamage;
			long amplified = ((long)theDamage * 5L + 3L) / 4L;
			return amplified > int.MaxValue ? int.MaxValue : (int)amplified;
		}

		/// <summary>代受：目标在原始 d 中保留的份额 ceil(d/2)（转出 floor(d/2)）。</summary>
		public static int ComputeShieldTargetDamage(int originalDamage)
		{
			if (originalDamage <= 0) return 0;
			return originalDamage - originalDamage / 2;
		}

		/// <summary>代受者收到的“转移原始伤害” = ceil(floor(d/2) × 0.75)；之后由其自身 OnTakeDamage 再结算本体减免/护甲。</summary>
		public static int ComputeShieldTransferRawDamage(int originalDamage)
		{
			if (originalDamage <= 0) return 0;
			long half = originalDamage / 2L;
			if (half <= 0L) return 0;
			long raw = (half * 3L + 3L) / 4L; // ceil(half*3/4)
			return raw > int.MaxValue ? int.MaxValue : (int)raw;
		}

		// ===================== 运行态（棋盘作用域） =====================

		private sealed class ChainTask
		{
			public object Anchor;
			public bool AnchorIsPlant;
			public float CenterX;
			public float CenterY;
			public int Row;
			public int Col;
			public int HopsRemaining;
			public int NextTick;
		}

		private sealed class ConductorState
		{
			public object Plant;
			public int NextTick;
		}

		private sealed class LightningBoltFx
		{
			public float StartX, StartY, EndX, EndY;
			public int StartTick;
			public int DurationTicks;
			public int Seed;
		}

		private sealed class BucketRuntime
		{
			public readonly List<ChainTask> Chains = new List<ChainTask>();
			public readonly List<ConductorState> Conductors = new List<ConductorState>();
			public readonly List<LightningBoltFx> Bolts = new List<LightningBoltFx>();
		}

		private struct AnchorPos
		{
			public float CenterX, CenterY;
			public int Row, Col;
		}

		private struct ChainTarget
		{
			public object Entity;
			public bool IsPlant;
			public AnchorPos Pos;
		}

		private static readonly object sRuntimeGate = new object();
		private static ConditionalWeakTable<object, BucketRuntime> sRuntimes = new ConditionalWeakTable<object, BucketRuntime>();
		private static int sBoltSeed;
		private static bool sInitialized;
		private static bool sFxSubscribed;
		private static IDisposable sDamagePrefix;
		private static string sFxRegisteredNs = string.Empty;
		private static string sWallRegisteredNs = string.Empty;
		private static int sElite1ArchetypeId;
		private static int sElite2ArchetypeId;
		private static int sFxErrors;
		private static int sTransferErrors;

		[ThreadStatic] private static object sTransferRecipient;

		private static BucketRuntime GetRuntime(object board, bool create)
		{
			if (board == null) return null;
			BucketRuntime rt;
			lock (sRuntimeGate)
			{
				if (sRuntimes.TryGetValue(board, out rt) && rt != null) return rt;
				if (!create) return null;
				rt = new BucketRuntime();
				sRuntimes.Add(board, rt);
				return rt;
			}
		}

		private static BucketRuntime PeekRuntime(object board)
		{
			if (board == null) return null;
			BucketRuntime rt;
			lock (sRuntimeGate) { sRuntimes.TryGetValue(board, out rt); }
			return rt;
		}

		// ===================== 初始化 / 清理 =====================

		public static void Initialize()
		{
			// 可重复调用（宿主全量自检会在其它用例清理/重建部分全局目录后再调各内容 Initialize）：
			// 每次重新确立法术定义、配方、原型、抽取规则与持久化工厂；事件/钩子只挂一次，防重复回调。
			RegisterArmor();
			RegisterSpells();
			RegisterRolledSpellAttachments();
			RegisterRecipes();
			RegisterArchetypes();
			RegisterDefaultZombieSpellRule();
			RegisterRuntimeHooks();
			sInitialized = true;
		}

		public static void Shutdown()
		{
			if (!sInitialized)
			{
				// 即使初始化中途失败也稳妥释放可能已挂接的钩子。
				UnregisterRuntimeHooks();
				return;
			}
			sInitialized = false;
			UnregisterRuntimeHooks();
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_PAIL); } catch { }
			foreach (string id in new string[] { Elite1Id, Elite2Id })
			{
				try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { }
			}
			try { ModArmorRegistry.UnregisterArmor(DwarfWallnutArmorId); } catch { }
			try { ModGridItemApi.UnregisterGridItem(EarthWallId); } catch { }
			try { SpellFusion.UnregisterRecipe(RecipeThunderConduction); } catch { }
			foreach (string id in new string[] { SpellDaiShou, SpellTuBi, SpellLightningConduction, SpellThunderPunishment, SpellThunderConduction })
			{
				try { ZombieSpellRollModule.UnregisterSpellAttachment(id); } catch { }
				try { SpellBindings.UnregisterPersistFactory(BindingPersistId(id)); } catch { }
				try { MagicSpellCatalog.Unregister(id); } catch { }
			}
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
			lock (sRuntimeGate) { sRuntimes = new ConditionalWeakTable<object, BucketRuntime>(); }
			sElite1ArchetypeId = 0; sElite2ArchetypeId = 0; sFxErrors = 0; sTransferErrors = 0;
		}

		private static ModArmorBehaviour sDwarfWallnutBehaviour;

		private static void RegisterArmor()
		{
			sDwarfWallnutBehaviour = new DwarfWallnutArmorBehaviour();
			ModArmorDefinition def = new ModArmorDefinition
			{
				Id = DwarfWallnutArmorLocalId,
				Name = "矮坚果护甲",
				Description = "铁桶精英1 的头部替换防具：3000 点护甲，按 2/3、1/3 血量切换坚果裂纹图像。",
				Slot = ModArmorSlot.Head,
				Health = DwarfWallnutHealth,
				// 使用宿主官方三态曲线 VanillaThreeForm。宿主 CalculateStateIndex 用严格小于 float 阈值×Max：
				// 2f/3f×3000≈2000.00006、1f/3f×3000≈1000.00003，因此整数血量实际分档：
				// [0] 2001..3000 完整坚果；[1] 1001..2000 裂纹1；[2] 1..1000 裂纹2；0 由宿主耗尽移除。
				States = ModArmorStateDefaults.VanillaThreeForm(DwarfWallnutImageFull, DwarfWallnutImageCracked1, DwarfWallnutImageCracked2),
				Visual = new ModArmorVisual
				{
					TrackName = DwarfWallnutVisualTrack,
					RenderGroup = 0, // ZOMBIE_PAIL 的 Zombie.reanim 中 anim_bucket 为默认可见组 0；替换图集贴图后按桶的轨迹运动。
					HideUnderlyingOnEquip = false
				},
				Stealable = true,
				Behaviour = sDwarfWallnutBehaviour
				// BreakParticleId/BreakSoundId 仅接受 MOD 注册表条目；原版坚果啃咬粒子/音效在 ArmorEvents + Behaviour 内直接播放。
			};
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicBucketZombieContent).Assembly)))
				{
					ModArtRegistry.RegisterArt(new ModArtDefinition { Id = DwarfWallnutImageFull, Name = "矮坚果护甲·完整", Path = "armor_wallnut_full.png" });
					ModArtRegistry.RegisterArt(new ModArtDefinition { Id = DwarfWallnutImageCracked1, Name = "矮坚果护甲·裂纹1", Path = "armor_wallnut_cracked1.png" });
					ModArtRegistry.RegisterArt(new ModArtDefinition { Id = DwarfWallnutImageCracked2, Name = "矮坚果护甲·裂纹2", Path = "armor_wallnut_cracked2.png" });
					ModArmorRegistry.RegisterArmor(def);
					ModArmorEvents.ArmorAbsorbed -= OnArmorAbsorbed;
					ModArmorEvents.ArmorStateChanged -= OnArmorStateChanged;
					ModArmorEvents.ArmorBroken -= OnArmorBroken;
					ModArmorEvents.ArmorAbsorbed += OnArmorAbsorbed;
					ModArmorEvents.ArmorStateChanged += OnArmorStateChanged;
					ModArmorEvents.ArmorBroken += OnArmorBroken;
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] register dwarf wallnut armor failed: " + ex.Message); }

			try
			{
				ModGridItemDefinition wall = new ModGridItemDefinition
				{
					Id = EarthWallLocalId,
					Name = "土壁",
					Width = 80,
					Height = 100,
					LayerOrder = 0,
					WorldZOrder = ModWorldRenderLayer.BeforePlants,
					Faction = ModGridFaction.Zombie,
					Destructible = true,
					TargetableByPlants = true,
					BlocksPlantProjectiles = true,
					MaxHealth = EarthWallHealth,
					Behaviour = EarthWallBehaviour.Instance
				};
				ModGridItemApi.RegisterGridItem(wall, OwnerId);
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] register earth wall grid item failed: " + ex.Message); }
		}

		private static void RegisterRuntimeHooks()
		{
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicBucketZombieContent).Assembly)))
				{
					if (sDamagePrefix == null) sDamagePrefix = ModHooks.AddPrefix<ModTakeDamageArgs>(ModHookNames.ZombieTakeDamage, OnZombieTakeDamagePrefix);
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] register damage prefix/projectile hook failed: " + ex.Message); }
			if (!sFxSubscribed)
			{
				ModEvents.UpdateFrame += OnUpdateFrame;
				sFxSubscribed = true;
			}
			try
			{
				sFxRegisteredNs = ModWorldRenderOrderApi.Register(FxLocalDrawId, ModWorldRenderLayer.Top, DrawBucketWorldCallback, false);
				// 土壁本体是场地障碍，应位于植物/僵尸/子弹等实体之前；闪电等战斗特效仍留在 Top。
				sWallRegisteredNs = ModWorldRenderOrderApi.Register(EarthWallDrawId, ModWorldRenderLayer.BeforePlants, DrawEarthWallWorldCallback, false);
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] register world fx failed: " + ex.Message); }
		}

		private static void UnregisterRuntimeHooks()
		{
			if (sDamagePrefix != null) { try { sDamagePrefix.Dispose(); } catch { } sDamagePrefix = null; }
			if (sFxSubscribed) { try { ModEvents.UpdateFrame -= OnUpdateFrame; } catch { } sFxSubscribed = false; }
			try { ModArmorEvents.ArmorAbsorbed -= OnArmorAbsorbed; } catch { }
			try { ModArmorEvents.ArmorStateChanged -= OnArmorStateChanged; } catch { }
			try { ModArmorEvents.ArmorBroken -= OnArmorBroken; } catch { }
			try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sFxRegisteredNs) ? sFxRegisteredNs : FxLocalDrawId); } catch { }
		sFxRegisteredNs = string.Empty;
		try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sWallRegisteredNs) ? sWallRegisteredNs : EarthWallDrawId); } catch { }
		sWallRegisteredNs = string.Empty;
		}

		private static void RegisterSpells()
		{
			// 代受：被动常驻，实际转移在全局伤害 Prefix 中完成；这里注册定义与可被绑定的实体。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellDaiShou, Name = "代受",
				School = SpellSchoolKind.Arcane, SchoolId = "arcane",
				Weight = 1f, Power = 1.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => { /* 常驻护卫；伤害入口按当前绑定检查，无需周期施法。 */ })
			});

			// 土壁：被动常驻，受伤 Behaviour 触发（需仍绑定本法术）；效果由格位物品承载。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellTuBi, Name = "土壁",
				School = SpellSchoolKind.Nature, SchoolId = "earth",
				Weight = 1f, Power = 1.0f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => { /* 首次受击一次性触发，逻辑在 BucketElite1Behaviour.OnTakeDamage。 */ })
			});

			// 闪电传导：入场 600t 首延迟，之后每 300t 从自身释放一次 6 对象链。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellLightningConduction, Name = "闪电传导",
				School = SpellSchoolKind.Storm, SchoolId = "thunder",
				Weight = 1f, Power = 1.0f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastLightningConduction(ctx))
			});

			// 雷罚：每 1000t 对本行随机一个正常植物立即雷击一次；有目标先自伤 200，不产生持续导体。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellThunderPunishment, Name = "雷罚",
				School = SpellSchoolKind.Storm, SchoolId = "thunder",
				Weight = 1f, Power = 2.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastThunderPunishment(ctx))
			});

			// 雷电传导：闪电传导 + 雷罚 的合成产物；不写 Power（SpellFusion 自动推断 (1.0 + 2.5) × 2 原料倍率 1 = 3.5）。
			// 注：SpellFusion 会把产物 SchoolId 规范为 comprehensive（既有框架统一口径），School 枚举保持 Storm、原料皆 thunder。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellThunderConduction, Name = "雷电传导",
				School = SpellSchoolKind.Storm, SchoolId = "thunder",
				Weight = 1f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastThunderConduction(ctx))
			});
		}

		private static void RegisterRolledSpellAttachments()
		{
			// 五个法术都挂接抽中/融合后的动态绑定回调；合成产物不在任何抽取池中，但融合产物绑定走同一 Attach。
			string[] ids = new string[] { SpellDaiShou, SpellTuBi, SpellLightningConduction, SpellThunderPunishment, SpellThunderConduction };
			for (int i = 0; i < ids.Length; i++) ZombieSpellRollModule.RegisterSpellAttachment(ids[i], AttachRolledSpell);
			// 读档恢复：必须在 Initialize 阶段注册，参数与 AttachRolledSpell/BindSpell/CreateBindingOptions 完全一致。
			RegisterZombieBindingPersistFactory(SpellDaiShou, SpellBindingTriggers.None, 0, 0);
			RegisterZombieBindingPersistFactory(SpellTuBi, SpellBindingTriggers.None, 0, 0);
			RegisterZombieBindingPersistFactory(SpellLightningConduction, SpellBindingTriggers.Interval, ChainReleaseIntervalTicks, ChainInitialDelayTicks);
			RegisterZombieBindingPersistFactory(SpellThunderPunishment, SpellBindingTriggers.Interval, ThunderPunishmentIntervalTicks, ThunderPunishmentIntervalTicks);
			RegisterZombieBindingPersistFactory(SpellThunderConduction, SpellBindingTriggers.Interval, ThunderConductionIntervalTicks, ThunderConductionIntervalTicks);
		}

		private static void RegisterRecipes()
		{
			SpellFusion.RegisterRecipe(new SpellFusionRecipe
			{
				Id = RecipeThunderConduction,
				OwnerId = OwnerId,
				Materials = new List<string> { SpellLightningConduction, SpellThunderPunishment },
				ResultSpellId = SpellThunderConduction,
				EnableOnLoadout = true,
				EnableOnBinding = true,
				ProductBindingTweaks = TweakThunderConductionBinding
			});
		}

		private static void TweakThunderConductionBinding(SpellBindingOptions opt)
		{
			if (opt == null) return;
			SpellBindingOptions own = CreateBindingOptions(SpellThunderConduction, SpellBindingTriggers.Interval, ThunderConductionIntervalTicks, ThunderConductionIntervalTicks);
			opt.Triggers = own.Triggers;
			opt.IntervalTicks = own.IntervalTicks;
			opt.InitialDelayTicks = own.InitialDelayTicks;
			opt.JitterTicks = 0;
			opt.MaxCasts = 0;
			opt.CooldownTicks = 0;
			opt.ConditionIntervalTicks = 10;
			opt.PersistId = own.PersistId;
			opt.PersistAcrossSave = true;
			opt.Conditions = new List<Func<SpellBindingContext, bool>>();
			opt.ConditionIds = new List<string>();
			opt.AimFactory = BuildBindingAim;
			opt.CasterFactory = BoundCasterFactory;
			opt.BeforeCast = own.BeforeCast;
			opt.AfterCast = own.AfterCast;
			opt.Selector = null;
		}

		private static void RegisterArchetypes()
		{
			// 本体仅挂空行为，保持原版 ZOMBIE_PAIL 的全部行为与 1100 铁桶；不添加任何减伤/加速。
			BucketZombieBehaviour vanilla = new BucketZombieBehaviour();
			ModVanillaObjectApi.RegisterZombieBehaviour((int)ZombieType.ZOMBIE_PAIL, vanilla);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "bucket_zombie_elite1", Name = "铁桶僵尸精英1",
				BaseZombieType = (int)ZombieType.ZOMBIE_PAIL,
				ZombiePoints = 0, ElitePoints = ElitePoints1, ZombieWeight = EliteWeight,
				HealthScale = Elite1HealthScale, // 原版本体 270 -> 810
				SpeedScale = Elite1SpeedScale, // 原版铁桶速度 ×0.5
				OriginalHelmType = HelmType.HELMTYPE_NONE, OriginalHelmHealth = 0, // 替换掉原版铁桶
				ArmorHeadId = DwarfWallnutArmorId, // 刷出/读档后若槽位为空由宿主装配，我方 OnSpawn 再兜底
				TintR = Elite1TintR, TintG = Elite1TintG, TintB = Elite1TintB, TintA = Elite1TintA,
				Behaviour = new BucketElite1Behaviour()
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "bucket_zombie_elite2", Name = "铁桶僵尸精英2",
				BaseZombieType = (int)ZombieType.ZOMBIE_PAIL,
				ZombiePoints = 0, ElitePoints = ElitePoints2, ZombieWeight = EliteWeight,
				HealthScale = 1f, // 本体 270 正常
				SpeedScale = Elite2SpeedScale, // 相对原版铁桶 ×4
				OriginalHelmType = HelmType.HELMTYPE_PAIL, OriginalHelmHealth = VanillaPailHelmHealth, // 保留原版铁桶 1100
				TintR = Elite2TintR, TintG = Elite2TintG, TintB = Elite2TintB, TintA = Elite2TintA, // 黄色
				Behaviour = new BucketElite2Behaviour()
			}, OwnerId);

			sElite1ArchetypeId = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
			sElite2ArchetypeId = ModContentRegistry.GetZombieArchetypeId(Elite2Id);
			EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id);
		}

		private static void RegisterDefaultZombieSpellRule()
		{
			// 原版铁桶本体不抽取任何法术；两只精英的抽取池互不共用，合成产物雷电传导不在池内。
			ZombieSpellRollRule noRoll = new ZombieSpellRollRule { Spells = new List<ZombieSpellPoolEntry>() };
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_PAIL, noRoll);
			if (sElite1ArchetypeId > 0) ZombieSpellRollModule.SetArchetypeRule(sElite1ArchetypeId, BuildEliteSpellDrawRule(SpellDaiShou, SpellTuBi));
			if (sElite2ArchetypeId > 0) ZombieSpellRollModule.SetArchetypeRule(sElite2ArchetypeId, BuildEliteSpellDrawRule(SpellLightningConduction, SpellThunderPunishment));
		}

		/// <summary>精英候选池：沿用默认概率/不重复/费用倍率，只替换候选条目。有效权重 = SpellDefinition.Weight × 1。</summary>
		private static ZombieSpellRollRule BuildEliteSpellDrawRule(params string[] spellIds)
		{
			ZombieSpellRollRule rule = ZombieSpellRollRule.CreateDefault();
			rule.Spells = new List<ZombieSpellPoolEntry>();
			foreach (string id in spellIds) rule.Spells.Add(new ZombieSpellPoolEntry(id, 1f));
			return rule;
		}

		// ===================== 行为：本体 / 精英1 / 精英2 =====================

		private class BucketZombieBehaviour : ModZombieBehaviour
		{
			// 原版铁桶本体：不改速度/伤害/护甲，全部交回宿主原版管线。
		}

		private sealed class BucketElite1Behaviour : BucketZombieBehaviour
		{
			public override void OnSpawn(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				// 宿主 ApplyZombieArchetype 已按 ArmorHeadId 首次装配；读档恢复的护甲保留当前 HP；仅在槽位为空时兜底补装。
				try
				{
					if (!ModArmorApi.HasArmor(theCtx.Zombie, ModArmorSlot.Head)) ModArmorApi.EquipToSlot(theCtx.Zombie, ModArmorSlot.Head, DwarfWallnutArmorId);
				}
				catch (Exception ex) { SpellLogger.Warn("[bucket] equip dwarf wallnut on spawn failed: " + ex.Message); }
			}

			public override void OnUpdate(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				// 仅首次绑定前重试：成功后置位，之后每帧只做一次整数判断；三态裂纹切换由宿主的防具状态机直接推送。
				if (theCtx.Timer == 1) return;
				try { if (ModArmorApi.RefreshVisual(theCtx.Zombie, ModArmorSlot.Head)) theCtx.Timer = 1; } catch { }
			}

			public override bool OnTakeDamage(ModZombieContext theCtx, ref int theDamage, ref uint theDamageFlags)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return false;
				int incoming = theDamage;
				if (incoming <= 0) return false; // 0 伤害请求不触发土壁、不改变
				// 土壁：技能仍绑定、且这是本体第一次收到正伤害请求（含被代受转移来的正伤害）时尝试布墙并永久消耗。
				TryTriggerEarthWallOnce(theCtx);
				// 减伤：此时数值已是全局 Prefix（含代受）处理后的应交由本僵尸承担的伤害；护甲与本体都吃这一减免。
				theDamage = MitigateElite1Damage(incoming);
				return false;
			}
		}

		private sealed class BucketElite2Behaviour : BucketZombieBehaviour
		{
			public override bool OnTakeDamage(ModZombieContext theCtx, ref int theDamage, ref uint theDamageFlags)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return false;
				if (theDamage <= 0) return false;
				// 受到的伤害提高 25%：原版桶/手臂/本体以及自伤（雷罚/闪电）都经过这里统一放大。
				theDamage = AmplifyElite2Damage(theDamage);
				return false;
			}
		}

		// ===================== 绑定 / 持久化 / 施法者辅助 =====================

		private static string BindingPersistId(string spellId) { return "magic_edition:bucket_zombie:" + spellId; }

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

		private static SpellBindingOptions CreateBindingOptions(string spellId, SpellBindingTriggers triggers, int intervalTicks, int initialDelayTicks)
		{
			return new SpellBindingOptions
			{
				Triggers = triggers,
				IntervalTicks = intervalTicks,
				InitialDelayTicks = initialDelayTicks,
				MaxCasts = 0,
				JitterTicks = 0,
				CooldownTicks = 0,
				PersistId = BindingPersistId(spellId),
				ConditionIntervalTicks = 10,
				PersistAcrossSave = true,
				AimFactory = BuildBindingAim,
				CasterFactory = BoundCasterFactory,
				BeforeCast = c => { },
				AfterCast = (c, ok) => { }
			};
		}

		private static void RegisterZombieBindingPersistFactory(string spellId, SpellBindingTriggers triggers, int intervalTicks, int initialDelayTicks)
		{
			string persistId = BindingPersistId(spellId);
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicBucketZombieContent).Assembly)))
				{
					SpellBindings.RegisterPersistFactory(persistId, rc => CreateBindingOptions(spellId, triggers, intervalTicks, initialDelayTicks));
				}
			}
			catch (Exception ex) { SpellLogger.Warn("magic_edition bucket binding persist factory register failed (" + persistId + "): " + ex.Message); }
		}

		internal static bool AttachRolledSpell(object board, object zombie, SpellDefinition def)
		{
			if (def == null) return false;
			string id = def.Id ?? string.Empty;
			if (string.Equals(id, SpellDaiShou, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellDaiShou, SpellBindingTriggers.None, 0, 0) != null;
			if (string.Equals(id, SpellTuBi, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellTuBi, SpellBindingTriggers.None, 0, 0) != null;
			if (string.Equals(id, SpellLightningConduction, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellLightningConduction, SpellBindingTriggers.Interval, ChainReleaseIntervalTicks, ChainInitialDelayTicks) != null;
			if (string.Equals(id, SpellThunderPunishment, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellThunderPunishment, SpellBindingTriggers.Interval, ThunderPunishmentIntervalTicks, ThunderPunishmentIntervalTicks) != null;
			if (string.Equals(id, SpellThunderConduction, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellThunderConduction, SpellBindingTriggers.Interval, ThunderConductionIntervalTicks, ThunderConductionIntervalTicks) != null;
			return false;
		}

		internal static SpellBindingHandle BindSpell(object board, object zombie, string spellId, SpellBindingTriggers triggers,
			int intervalTicks, int initialDelayTicks)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return null;
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def == null) return null;
			SpellTarget target = FindTarget(board, zombie);
			if (!target.IsValid) return null;
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicBucketZombieContent).Assembly)))
				{
					SpellBindingOptions opts = CreateBindingOptions(spellId, triggers, intervalTicks, initialDelayTicks);
					if ((triggers & SpellBindingTriggers.Interval) != 0 && intervalTicks > 0)
						return SpellBindings.BindInterval(board, target, def, Math.Max(1, intervalTicks), opts);
					// 代受/土壁：常驻被动绑定（Triggers=None，不自动施法），存在性由 HasActiveBinding 检查并随存档持久化。
					return SpellBindings.Bind(board, target, def, opts);
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] BindSpell failed (" + spellId + "): " + ex.Message); return null; }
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

		private static object RawZombieOf(SpellContext ctx)
		{
			if (ctx == null || ctx.Cast == null || ctx.Cast.Casters == null) return null;
			for (int i = 0; i < ctx.Cast.Casters.Count; i++)
			{
				SpellCaster c = ctx.Cast.Casters[i];
				if (c == null) continue;
				foreach (SpellTarget t in c.Entities)
				{
					if (t.Kind == SpellEntityKind.Zombie && t.Zombie.Zombie != null) return t.Zombie.Zombie;
				}
			}
			return null;
		}

		/// <summary>绑定瞄点：僵尸自身所在行列（定时/被动法术 Targeting=None，不依赖玩家指向）。</summary>
		public static SpellAimPoint BuildBindingAim(SpellBindingContext c)
		{
			if (c == null) return SpellAimPoint.None;
			object raw = c.Bound.Kind == SpellEntityKind.Zombie ? c.Bound.Zombie.Zombie : null;
			if (raw == null) return SpellAimPoint.None;
			try
			{
				int rows = Math.Max(1, ModNativeWorldApi.GetGridRows(c.BoardObject));
				int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(c.BoardObject));
				int row = Get(sZombieRow, raw, -1);
				float x = Get(sZombiePosX, raw, 0f);
				int col = ModNativeWorldApi.DesignPixelToGridX(c.BoardObject, x, 0f);
				if (row < 0) row = 0; if (row >= rows) row = rows - 1;
				if (col < 0) col = 0; if (col >= cols) col = cols - 1;
				return SpellAimPoint.FromCell(row, col, 0f, 0f);
			}
			catch { return SpellAimPoint.None; }
		}

		/// <summary>某僵尸当前是否仍持有指定法术的有效绑定（存活由调用方保证）。</summary>
		internal static bool HasActiveBinding(object board, object rawZombie, string spellId)
		{
			if (board == null || rawZombie == null || string.IsNullOrEmpty(spellId)) return false;
			try
			{
				SpellBindings.SpellBindingDetail[] details = SpellBindings.GetBindingDetails(board);
				if (details == null) return false;
				for (int i = 0; i < details.Length; i++)
				{
					SpellBindings.SpellBindingDetail d = details[i];
					if (d == null || d.Spell == null || d.RawTarget == null) continue;
					if (!ReferenceEquals(d.RawTarget, rawZombie)) continue;
					if (string.Equals(d.Spell.Id, spellId, StringComparison.OrdinalIgnoreCase)) return true;
				}
			}
			catch { }
			return false;
		}

		// ===================== 存活 / 几何辅助 =====================

		private static bool IsZombieAlive(object zombie)
		{
			if (zombie == null) return false;
			if (Get(sZombieDead, zombie, true)) return false;
			if (sZombieIsDeadOrDying != null)
			{
				try { if (sZombieIsDeadOrDying.Invoke(zombie, null) is bool && (bool)sZombieIsDeadOrDying.Invoke(zombie, null)) return false; } catch { }
			}
			if (Get(sZombieBodyHealth, zombie, 0) <= 0) return false;
			try { if (ModWaveApi.IsNonGameplayZombie(zombie)) return false; } catch { }
			return true;
		}

		private static bool IsPlantAlive(object plant)
		{
			if (plant == null) return false;
			if (Get(sPlantDead, plant, true)) return false;
			if (Get(sPlantHealth, plant, 0) <= 0) return false;
			try { return ModPlantDamageApi.CanDamage(plant); } catch { return false; }
		}

		private static float CellWidth(object board, int row)
		{
			try
			{
				int cols = ModNativeWorldApi.GetGridColumns(board);
				if (cols >= 2)
				{
					int w = ModNativeWorldApi.GridToDesignX(board, 1, row) - ModNativeWorldApi.GridToDesignX(board, 0, row);
					if (w > 8) return w;
				}
			}
			catch { }
			return DefaultCellWidth;
		}

		private static float CellHeight(object board, int row)
		{
			try
			{
				int rows = ModNativeWorldApi.GetGridRows(board);
				if (rows >= 2)
				{
					int r = Math.Max(0, Math.Min(rows - 2, row));
					int h = ModNativeWorldApi.GridToDesignY(board, 0, r + 1) - ModNativeWorldApi.GridToDesignY(board, 0, r);
					if (h > 8) return h;
				}
			}
			catch { }
			return DefaultCellHeight;
		}

		private static bool TryBoundsDesignCenter(object board, object entity, out float cx, out float cy)
		{
			cx = cy = 0f;
			if (board == null || entity == null) return false;
			// 范围判定统一取宿主动画包围盒正中心 API；植物/无动画测试替身再走通用包围盒回退。
			try { if (ModVisualBoundsApi.TryGetZombieAnimationCenterDesign(entity, out cx, out cy)) return true; } catch { }
			float sx = 0f, sy = 0f, sw = 0f, sh = 0f;
			try { if (!ModVisualBoundsApi.TryGetEntityBounds(board, entity, out sx, out sy, out sw, out sh) || sw <= 0.5f || sh <= 0.5f) return false; }
			catch { return false; }
			try
			{
				float left = ModNativeWorldApi.ScreenToDesignX(board, sx);
				float right = ModNativeWorldApi.ScreenToDesignX(board, sx + sw);
				float top = ModNativeWorldApi.ScreenToDesignY(board, sy);
				float bottom = ModNativeWorldApi.ScreenToDesignY(board, sy + sh);
				cx = (left + right) * 0.5f;
				cy = (top + bottom) * 0.5f;
				return !float.IsNaN(cx) && !float.IsNaN(cy) && !float.IsInfinity(cx) && !float.IsInfinity(cy);
			}
			catch { return false; }
		}

		private static bool TryGetZombieAnchor(object board, object zombie, out AnchorPos pos)
		{
			pos = default(AnchorPos);
			if (board == null || zombie == null) return false;
			int row = Get(sZombieRow, zombie, -1);
			if (row < 0) return false;
			float cx, cy;
			if (!TryBoundsDesignCenter(board, zombie, out cx, out cy))
			{
				float cellW = CellWidth(board, row), cellH = CellHeight(board, row);
				cx = Get(sZombiePosX, zombie, 0f) + cellW * 0.5f;
				cy = Get(sZombiePosY, zombie, 0f) + cellH * 0.5f;
			}
			int col;
			try { col = ModNativeWorldApi.DesignPixelToGridX(board, cx, cy); } catch { col = -1; }
			int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(board));
			if (col < 0) col = 0;
			if (col >= cols) col = cols - 1;
			pos.CenterX = cx; pos.CenterY = cy; pos.Row = row; pos.Col = col;
			return true;
		}

		/// <summary>施法位置：优先当前动画脚底设计坐标（ModVisualBoundsApi）；无动画/无头测试替身回退视觉中心或对象坐标。</summary>
		private static bool TryGetZombieCastFootDesign(object board, object zombie, out float x, out float y)
		{
			x = Get(sZombiePosX, zombie, 0f); y = Get(sZombiePosY, zombie, 0f);
			try
			{
				float ax, ay;
				if (board != null && ModVisualBoundsApi.TryGetZombieAnimationFootDesign(zombie, out ax, out ay)) { x = ax; y = ay; return true; }
			}
			catch { }
			AnchorPos fallback;
			if (!TryGetZombieAnchor(board, zombie, out fallback)) return false;
			x = fallback.CenterX; y = fallback.CenterY;
			return true;
		}

		private static bool TryGetPlantAnchor(object board, object plant, out AnchorPos pos)
		{
			pos = default(AnchorPos);
			if (board == null || plant == null) return false;
			int row = Get(sPlantRow, plant, -1), col = Get(sPlantCol, plant, -1);
			if (row < 0 || col < 0) return false;
			float cx, cy;
			if (!TryBoundsDesignCenter(board, plant, out cx, out cy))
			{
				cx = ModNativeWorldApi.GridToDesignX(board, col, row) + CellWidth(board, row) * 0.5f;
				cy = ModNativeWorldApi.GridToDesignY(board, col, row) + CellHeight(board, row) * 0.5f;
			}
			pos.CenterX = cx; pos.CenterY = cy; pos.Row = row; pos.Col = col;
			return true;
		}

		// ===================== 矮坚果护甲：行为回调 + 原版坚果受击音效/粒子 =====================

		private sealed class ArmorFxState { public int NextAbsorbFxTick; }
		private static readonly ConditionalWeakTable<object, ArmorFxState> sArmorFx = new ConditionalWeakTable<object, ArmorFxState>();

		private sealed class DwarfWallnutArmorBehaviour : ModArmorBehaviour
		{
			public override void OnEquip(ModArmorContext theCtx)
			{
				// 图像替换/轨道显隐由宿主 ApplyEquipVisual 按 States[0] 自动完成；此处不重复覆盖，避免与宿主租约冲突。
			}

			public override void OnStateChange(ModArmorContext theCtx, int theOldState, int theNewState)
			{
				if (theCtx == null || !string.Equals(theCtx.ArmorId, DwarfWallnutArmorId, StringComparison.OrdinalIgnoreCase)) return;
				// 进入裂纹阶段：播放更明显的原版啃坚果声 + 大块坚果碎屑粒子（图像已由宿主切成 CRACKED1/2）。
				PlayArmorNativeFx(theCtx.Zombie, "FOLEY_CHOMP", "PARTICLE_WALLNUT_EAT_LARGE", true);
			}

			public override void OnBreak(ModArmorContext theCtx, ModArmorRemoveReason theReason)
			{
				if (theCtx == null || !string.Equals(theCtx.ArmorId, DwarfWallnutArmorId, StringComparison.OrdinalIgnoreCase)) return;
				if (theReason == ModArmorRemoveReason.Killed || theReason == ModArmorRemoveReason.Replaced) return;
				// 最终阶段耗尽/被移除：一大一小两次碎屑 + 碎裂声。被偷（Stolen）先 OnSteal 再 OnBreak，护甲槽位/轨道由宿主清理，本体减伤仍保留。
				PlayArmorNativeFx(theCtx.Zombie, "FOLEY_SPLAT", "PARTICLE_WALLNUT_EAT_LARGE", false);
			}
		}

		private static bool IsDwarfWallnutEvent(object zombie, string armorId)
		{
			return zombie != null && string.Equals(armorId, DwarfWallnutArmorId, StringComparison.OrdinalIgnoreCase);
		}

		private static void OnArmorAbsorbed(ModArmorDamageEventArgs e)
		{
			try
			{
				if (e == null || e.Absorbed <= 0 || e.Slot != ModArmorSlot.Head || !IsDwarfWallnutEvent(e.Zombie, e.ArmorId)) return;
				object zombie = e.Zombie;
				int now = GetZombieTick(zombie);
				ArmorFxState st = sArmorFx.GetValue(zombie, z => new ArmorFxState());
				if (now >= st.NextAbsorbFxTick)
				{
					st.NextAbsorbFxTick = now + 18; // 同帧/连续多枚子弹时限制音效与粒子密度
					PlayArmorNativeFx(zombie, "FOLEY_CHOMP_SOFT", "PARTICLE_WALLNUT_EAT_SMALL", false);
				}
			}
			catch { }
		}

		private static void OnArmorStateChanged(ModArmorStateEventArgs e)
		{
			try
			{
				if (e == null || e.Slot != ModArmorSlot.Head || !IsDwarfWallnutEvent(e.Zombie, e.ArmorId)) return;
				if (e.NewState <= e.OldState) return;
				PlayArmorNativeFx(e.Zombie, "FOLEY_CHOMP", "PARTICLE_WALLNUT_EAT_LARGE", true);
			}
			catch { }
		}

		private static void OnArmorBroken(ModArmorBrokenEventArgs e)
		{
			try
			{
				if (e == null || e.Slot != ModArmorSlot.Head || !IsDwarfWallnutEvent(e.Zombie, e.ArmorId)) return;
				if (e.Reason == ModArmorRemoveReason.Depleted || e.Reason == ModArmorRemoveReason.Stolen)
					PlayArmorNativeFx(e.Zombie, "FOLEY_SPLAT", "PARTICLE_WALLNUT_EAT_LARGE", false);
			}
			catch { }
		}

		private static int GetZombieTick(object zombie)
		{
			try
			{
				object board = Get<object>(sZombieBoard, zombie, null);
				if (board != null) return SpellSystem.GetCurrentTick(board);
			}
			catch { }
			return 0;
		}

		private static void PlayNativeFoley(object board, object zombie, string foleyName)
		{
			try
			{
				if (sNativePlayFoley == null || sFoleyT == null) return;
				object app = board != null ? Get<object>(sBoardApp, board, null) : null;
				if (app == null && zombie != null) app = Get<object>(sZombieApp, zombie, null);
				if (app == null) return;
				object foley = Enum.Parse(sFoleyT, foleyName, false);
				sNativePlayFoley.Invoke(app, new object[] { foley });
			}
			catch { /* 无头自检/未初始化应用无音频系统：静默忽略 */ }
		}

		private static void SpawnNativeParticle(object board, object zombie, string particleName, float offsetX, float offsetY, int extraRenderOrder)
		{
			try
			{
				if (sNativeAddParticle == null || sParticleEffectT == null || board == null || zombie == null) return;
				object app = Get<object>(sBoardApp, board, null);
				if (app == null) app = Get<object>(sZombieApp, zombie, null);
				if (app == null) return;
				float x = Get(sZombiePosX, zombie, 0f) + offsetX;
				float y = Get(sZombiePosY, zombie, 0f) + offsetY;
				int order = Get(sZombieRenderOrder, zombie, 0) + extraRenderOrder;
				object effect = Enum.Parse(sParticleEffectT, particleName, false);
				sNativeAddParticle.Invoke(app, new object[] { x, y, order, effect });
			}
			catch { }
		}

		private static void PlayArmorNativeFx(object zombie, string foleyName, string particleName, bool large)
		{
			if (zombie == null) return;
			object board = Get<object>(sZombieBoard, zombie, null);
			PlayNativeFoley(board, zombie, foleyName);
			// 头饰位置近似为铁桶僵尸头部：桶轨迹上的坚果图像替换后，啃咬碎屑从头部附近飞出。
			if (string.Equals(particleName, "PARTICLE_WALLNUT_EAT_LARGE", StringComparison.Ordinal))
			{
				SpawnNativeParticle(board, zombie, particleName, 54f, 22f, 1);
				if (!large) SpawnNativeParticle(board, zombie, "PARTICLE_WALLNUT_EAT_SMALL", 64f, 34f, 1);
			}
			else
			{
				SpawnNativeParticle(board, zombie, particleName, 56f, 26f, 1);
			}
		}

		// ===================== 代受：全局伤害入口 Prefix =====================

		/// <summary>
		/// 在 Zombie.TakeDamage 的原版流程之前拦截（此时尚未进入 ModZombieDamageApi 的派发禁递归区，可安全调用统一 Damage）。
		/// 只负责代受的份额拆分/转移；精英1/精英2 的自身减免、增伤仍在各自 Behaviour.OnTakeDamage 中完成。
		/// </summary>
		private static void OnZombieTakeDamagePrefix(ModTakeDamageArgs a)
		{
			if (a == null || a.Canceled || a.Damage <= 0 || a.Zombie == null) return;
			try
			{
				object target = a.Zombie;
				// 转移给自己的那笔伤害不再被任何代受源二次拆分（含自己/其它代受者）。
				if (ReferenceEquals(sTransferRecipient, target)) return;
				object board = Get<object>(sZombieBoard, target, null);
				if (board == null) return;
				object protector = FindDamageProtector(board, target);
				if (protector == null) return;
				int original = a.Damage;
				int half = original / 2;
				if (half <= 0) return; // 1 点伤害拆不出正整数转移份额：目标全额承受，不触发代受。
				int transferRaw = ComputeShieldTransferRawDamage(original);
				if (transferRaw <= 0) return;
				// 预测这笔转移到达代受者后的最终伤害（只套用其自身的已知特性），并按护甲池+本体整笔判断是否致死。
				int predictedFinal = PredictOwnIncomingDamage(protector, transferRaw);
				if (WouldFinalDamageKill(protector, predictedFinal))
				{
					// 致死分支：原目标本次完全不受伤害；原始全额改由代受者承受，仅吃其正常自身减免（不再套代受的 75%）。
					a.Damage = 0;
					DispatchProtectedDamage(protector, target, original);
					return;
				}
				a.Damage = ComputeShieldTargetDamage(original); // 目标保留 ceil(d/2)
				DispatchProtectedDamage(protector, target, transferRaw); // 代受者再经自身 OnTakeDamage -> 护甲/本体
			}
			catch (Exception ex)
			{
				if (sTransferErrors++ < 3) SpellLogger.Warn("[bucket] protection prefix exception isolated: " + ex.Message);
			}
		}

		/// <summary>同行、存活、仍绑定代受的最优先护卫（排除受伤者自身）；按实体保存 Id 最小者，其次场景顺序。</summary>
		private static object FindDamageProtector(object board, object target)
		{
			if (board == null || target == null) return null;
			int row = Get(sZombieRow, target, -1);
			if (row < 0) return null;
			ModZombieView[] views;
			try { views = ModSceneApi.GetZombies(board, false); } catch { return null; }
			object best = null;
			int bestId = int.MaxValue;
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null || ReferenceEquals(z, target) || ReferenceEquals(z, best)) continue;
				if (Get(sZombieRow, z, -1) != row) continue;
				if (!IsZombieAlive(z)) continue;
				if (!HasActiveBinding(board, z, SpellDaiShou)) continue;
				int id;
				try { id = ModSaveApi.GetEntitySaveId(z); } catch { id = int.MaxValue; }
				if (id < 0) id = int.MaxValue;
				if (best == null || id < bestId) { best = z; bestId = id; }
			}
			return best;
		}

		/// <summary>预测进入某僵尸 TakeDamage 后，经其自身特性（精英1 减伤 / 精英2 增伤）处理的本体前最终值。</summary>
		private static int PredictOwnIncomingDamage(object zombie, int incoming)
		{
			if (incoming <= 0 || zombie == null) return Math.Max(0, incoming);
			int defId = Get(sZombieModDefId, zombie, 0);
			if (defId > 0 && defId == sElite1ArchetypeId) return MitigateElite1Damage(incoming);
			if (defId > 0 && defId == sElite2ArchetypeId) return AmplifyElite2Damage(incoming);
			return incoming;
		}

		/// <summary>整笔生存性（护甲吸收后的溢出是否足以杀死本体）：按当前自定义防具头部+手部剩余 HP 与本体 HP 合计判断。</summary>
		private static bool WouldFinalDamageKill(object zombie, int finalDamage)
		{
			if (zombie == null) return false;
			if (finalDamage <= 0) return false;
			long buffer = Math.Max(0, Get(sZombieBodyHealth, zombie, 0));
			try
			{
				int head = ModArmorApi.GetArmorHealth(zombie, ModArmorSlot.Head);
				int hand = ModArmorApi.GetArmorHealth(zombie, ModArmorSlot.Hand);
				if (head > 0) buffer += head;
				if (hand > 0) buffer += hand;
			}
			catch { }
			return finalDamage >= buffer;
		}

		private static void DispatchProtectedDamage(object protector, object originalTarget, int rawAmount)
		{
			if (protector == null || originalTarget == null || rawAmount <= 0) return;
			object previous = sTransferRecipient;
			sTransferRecipient = protector;
			try
			{
				// 统一伤害入口：ModZombieDamageApi -> 原版 TakeDamage -> 代受 Prefix(跳过) -> 自身 Behaviour -> 护甲 -> 本体。
				// 来源标记为原受伤目标，类别 Special；flags=0 让手部/头部防具均按正常规则吸收。
				ModZombieDamageApi.Damage(protector, rawAmount, ModZombieDamageKind.Special, originalTarget, 0u);
			}
			catch (Exception ex)
			{
				// 无头夹具中致死结算进入原版死亡动画（mApp 为空）可能抛 NRE，此时本体已扣至 0，不当作内容异常重复告警。
				if (IsZombieAlive(protector) && sTransferErrors++ < 3) SpellLogger.Warn("[bucket] protected transfer damage failed: " + ex.Message);
			}
			finally { sTransferRecipient = previous; }
		}

		// ===================== 土壁：格位物品行为 / 放置 / 子弹拦截 =====================

		private sealed class EarthWallBehaviour : ModGridItemBehaviour
		{
			public static readonly EarthWallBehaviour Instance = new EarthWallBehaviour();

			public override void OnSpawn(ModGridItem theItem)
			{
				if (theItem == null) return;
				// item.Timer 存档为当前耐久；宿主读档时先 OnSpawn 再回填保存的 Timer/坐标/尺寸，因此新建默认 1100 不会被恢复覆盖丢失。
				if (theItem.Timer <= 0) theItem.Timer = EarthWallHealth;
				if (theItem.Timer > EarthWallHealth) theItem.Timer = EarthWallHealth;
				theItem.Faction = ModGridFaction.Zombie; theItem.Destructible = true; theItem.TargetableByPlants = true;
				theItem.MaxHealth = EarthWallHealth; if (theItem.Health <= 0) theItem.Health = theItem.Timer;
				try
				{
					int row = theItem.GridY;
					theItem.Width = Math.Max(1, (int)Math.Round(CellWidth(theItem.Board, row)));
					theItem.Height = Math.Max(1, (int)Math.Round(CellHeight(theItem.Board, row)));
					theItem.X = ModNativeWorldApi.GridToDesignX(theItem.Board, theItem.GridX, row);
					theItem.Y = ModNativeWorldApi.GridToDesignY(theItem.Board, theItem.GridX, row);
				}
				catch { }
			}

			public override void OnUpdate(ModGridItem theItem)
			{
				if (theItem == null || theItem.IsDead) return;
				if (theItem.Timer <= 0) { theItem.Remove(); return; }
				if (theItem.Timer > EarthWallHealth) theItem.Timer = EarthWallHealth;
				theItem.MaxHealth = EarthWallHealth;
				// 读档恢复顺序为先 OnSpawn 再回填 Timer；只允许把高于当前 Timer 的旧 Health 拉回实际耐久，不覆盖通用伤害已同步的值。
				if (theItem.Health > theItem.Timer) theItem.Health = theItem.Timer;
				if (theItem.Health < 0) theItem.Health = 0;
				if (theItem.Timer2 > 0) theItem.Timer2--;
			}

			/// <summary>
			/// 复用同一定义与绘制/生命值系统生成植物方土壁：阻挡普通步行僵尸啃咬，阻挡僵尸方子弹，不拦截友方植物子弹，也不被植物索敌。
			/// 每实例元数据随 v5 MOD 存档持久化。
			/// </summary>
			public static ModGridItem SpawnPlantWall(object board, int gridX, int gridY)
			{
				ModGridItem item = ModGridItemApi.Spawn(board, EarthWallId, gridX, gridY);
				if (item == null) return null;
				ModGridItemCombatApi.Configure(item, ModGridFaction.Plant, true, targetableByPlants: false, health: EarthWallHealth, maxHealth: EarthWallHealth,
					targetableByZombies: false, blocksZombieMovement: true, blocksPlantProjectiles: false, blocksZombieProjectiles: true,
					zombieInteractions: ModGridZombieInteraction.AllPlantWall);
				item.Timer = EarthWallHealth; item.MaxHealth = EarthWallHealth; item.Health = EarthWallHealth;
				return item;
			}

			public override void OnDamaged(ModGridItem theItem, int theDamage, object theSource)
			{
				if (theItem == null || theItem.IsDead) return;
				theItem.Timer = Math.Max(0, Math.Min(EarthWallHealth, theItem.Health));
				theItem.Timer2 = 12;
			}

			public override bool BlocksPlantingAt(ModGridItem theItem, int theGridX, int theGridY)
			{
				return theItem != null && !theItem.IsDead && theItem.Timer > 0 && theItem.GridX == theGridX && theItem.GridY == theGridY;
			}

			/// <summary>
			/// 宿主 Projectile.CheckForCollision 调用的通用格位物品拦截钩子：仅普通植物阵营投射物；
			/// 命中本格时按投射物基础伤害扣耐久，耗尽立即移除；投射物由本回调调用公开 Die() 消耗（当前宿主返回 true 只短路碰撞，不代为 Die）。
			/// </summary>
			public override bool BlocksProjectile(ModGridItem theItem, object theProjectile)
			{
				return TryEarthWallBlockProjectile(theItem, theProjectile);
			}

			// 土壁为纯自定义形状绘制，由注册的 WorldRender 回调用 ModDrawApi/ModUIPolygon 统一绘制（含裂纹/受击闪白）。
			// 此处保留 OnDraw 空实现：ModDrawContext 仅提供图集 DrawArt，不引入不匹配的原版贴图。
			public override void OnDraw(ModGridItem theItem, ModDrawContext theDraw) { }
		}

		/// <summary>玩家/植物侧召唤土壁入口：同名 earth_wall 定义，植物方阻挡普通僵尸与敌方子弹，可被僵尸啃咬破坏。</summary>
		public static ModGridItem SummonPlantEarthWall(object board, int gridX, int gridY)
		{
			return EarthWallBehaviour.SpawnPlantWall(board, gridX, gridY);
		}

		private static bool IsOurWall(ModGridItem item)
		{
			return item != null && !item.IsDead && string.Equals(item.DefinitionId, EarthWallId, StringComparison.OrdinalIgnoreCase);
		}

		internal static ModGridItem FindEarthWall(object board, int gridX, int gridY)
		{
			if (board == null) return null;
			try
			{
				ModGridItem[] items = ModGridItemApi.GetAll(board);
				for (int i = 0; i < items.Length; i++)
				{
					ModGridItem it = items[i];
					if (IsOurWall(it) && it.GridX == gridX && it.GridY == gridY && it.Timer > 0) return it;
				}
			}
			catch { }
			return null;
		}

		public static int GetEarthWallHealth(object board, int gridX, int gridY)
		{
			ModGridItem it = FindEarthWall(board, gridX, gridY);
			return it != null ? Math.Max(0, it.Timer) : 0;
		}

		/// <summary>一次土壁布防：以施法者为基准，前方一列（col-1）的同行与上下相邻行至多 3 格各尝试放置。返回成功新增的土壁数。</summary>
		public static int PlaceEarthWalls(object board, object caster)
		{
			if (board == null || caster == null) return 0;
			int placed = 0;
			try
			{
				int rows = Math.Max(1, ModNativeWorldApi.GetGridRows(board));
				int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(board));
				int casterRow = Get(sZombieRow, caster, -1);
				if (casterRow < 0 || casterRow >= rows) return 0;
				float x = Get(sZombiePosX, caster, 0f);
				int casterCol = ModNativeWorldApi.DesignPixelToGridX(board, x, 0f);
				if (casterCol < 0) casterCol = 0;
				if (casterCol >= cols) casterCol = cols - 1;
				int wallCol = casterCol - 1; // 僵尸面向左：前方一格为左侧列
				if (wallCol < 0 || wallCol >= cols) return 0;
				for (int dr = -EarthWallRowSpan; dr <= EarthWallRowSpan; dr++)
				{
					int r = casterRow + dr;
					if (r < 0 || r >= rows) continue;
					if (FindEarthWall(board, wallCol, r) != null) continue; // 同格不重复叠土壁
					// 格内已有存活植物：先以统一植物伤害扣 300；仍存活则本格不放墙，死亡/可移除后才放。
					ModPlantView pv = default(ModPlantView);
					try { pv = ModSceneApi.GetPlantAt(board, r, wallCol); } catch { pv = default(ModPlantView); }
					if (pv.IsValid && IsPlantAlive(pv.Plant))
					{
						try { ModPlantDamageApi.Damage(pv.Plant, EarthWallPlantDamage, ModPlantDamageKind.Special, caster); }
						catch (Exception ex) { SpellLogger.Warn("[bucket] earth wall plant damage failed: " + ex.Message); }
						if (IsPlantAlive(pv.Plant)) continue; // 植物未死：该格不放土壁（整次布防已消耗，不重试）
					}
					// 空格 / 植物已死亡 / 格内已有墓碑·梯子·坑等原版或其它自定义格子物品：都直接生成土壁（自定义物品与格子物品可叠放）。
					ModGridItem item;
					try { item = ModGridItemApi.Spawn(board, EarthWallId, wallCol, r); } catch { item = null; }
					if (item != null && IsOurWall(item)) placed++;
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] place earth walls failed: " + ex.Message); }
			return placed;
		}

		private static void TryTriggerEarthWallOnce(ModZombieContext ctx)
		{
			if (ctx == null || ctx.Zombie == null || ctx.Board == null) return;
			object self = ctx.Zombie;
			try
			{
				if (!HasActiveBinding(ctx.Board, self, SpellTuBi)) return;
				string mark = null;
				try { mark = ModSaveApi.GetEntityData(self, DwarfWallnutTriggedSaveKey); } catch { mark = null; }
				if (string.Equals(mark, "1", StringComparison.Ordinal)) return;
				// 先落持久标记再布墙：即便布防中遇到异常/植物全存活，也严格只触发一次，读档后也不再触发。
				try { ModSaveApi.SetEntityData(self, DwarfWallnutTriggedSaveKey, "1"); } catch { }
				PlaceEarthWalls(ctx.Board, self);
			}
			catch (Exception ex) { SpellLogger.Warn("[bucket] earth wall trigger failed: " + ex.Message); }
		}

		private static bool IsHostileProjectileForWall(object projectile, int projectileType)
		{
			// 倒戈植物射出的植物外观系子弹是僵尸阵营的友军火力，不是植物阵营子弹，不能挡。
			if (Get(sProjectileFromCharmed, projectile, false)) return true;
			// 投手抛物弹越过土壁、不触发格位屏障：原版 MOTION_LOBBED=1，或卷心菜/西瓜/冰西瓜/玉米粒/玉米炮/黄油弹种。
			int motion = GetEnumInt(sProjectileMotion, projectile, -1);
			if (motion == 1 || projectileType == 2 || projectileType == 3 || projectileType == 5 || projectileType == 10 || projectileType == 11 || projectileType == 12) return true;
			// 原版僵尸豌豆(13)/篮球(9)（ModProjectileSlopeRules.IsZombieProjectile 的原生集合）；其余到达此处的直射植物弹(豌豆/寒冰/孢子/火球/星星/仙人掌刺)需被土壁阻挡。
			if (projectileType == 13 || projectileType == 9) return true;
			try
			{
				ModProjectileDefinition def = ModContentRegistry.GetProjectileDefinition(projectileType);
				if (def != null && def.FromZombie) return true;
			}
			catch { }
			return false;
		}

		private static int GetProjectileBaseDamage(object projectile, int projectileType)
		{
			try
			{
				ModProjectileDefinition modDef = ModContentRegistry.GetProjectileDefinition(projectileType);
				if (modDef != null) return Math.Max(1, modDef.Damage);
				if (sProjectileGetDef != null)
				{
					object def = sProjectileGetDef.Invoke(projectile, null);
					if (def != null)
					{
						FieldInfo f = def.GetType().GetField("mDamage", BindingFlags.Public | BindingFlags.Instance);
						if (f != null)
						{
							int d = Convert.ToInt32(f.GetValue(def));
							return Math.Max(1, d);
						}
					}
				}
			}
			catch { }
			return 1;
		}

		private static int GetEnumInt(FieldInfo f, object obj, int fallback)
		{
			if (f == null || obj == null) return fallback;
			try { object v = f.GetValue(obj); return v == null ? fallback : Convert.ToInt32(v); } catch { return fallback; }
		}

		private static void ConsumeProjectile(object projectile)
		{
			if (projectile == null) return;
			if (Get(sProjectileDead, projectile, false)) return;
			bool died = false;
			if (sProjectileDie != null)
			{
				try { sProjectileDie.Invoke(projectile, null); died = Get(sProjectileDead, projectile, false); } catch { died = false; }
			}
			if (!died) Set(sProjectileDead, projectile, true);
		}

		/// <summary>通用钩子实现：返回 true 前已完成土壁扣血/可能移除及投射物消耗（公开 Die）。</summary>
		private static bool TryEarthWallBlockProjectile(ModGridItem item, object projectile)
		{
			try
			{
				if (item == null || item.IsDead || item.Timer <= 0 || projectile == null) return false;
				if (!IsOurWall(item)) return false;
				if (Get(sProjectileDead, projectile, false)) return false;
				int type = GetEnumInt(sProjectileType, projectile, -1);
				if (IsHostileProjectileForWall(projectile, type)) return false;
				int prow = Get(sProjectileRow, projectile, item.GridY);
				if (prow != item.GridY) return false; // 只挡飞入本行土壁格子的子弹
				float px = Get(sProjectilePosX, projectile, 0f);
				float pw = Math.Max(1f, Get(sProjectileWidth, projectile, 20f));
				float left = item.X;
				float right = item.X + Math.Max(1, item.Width);
				if (float.IsNaN(px) || float.IsInfinity(px)) return false;
				if (px + pw <= left || px >= right) return false; // 按真实格宽/格位坐标判定水平进入该格（投手弹亦按落点轨迹位置）
				int damage = GetProjectileBaseDamage(projectile, type);
				item.Timer = Math.Max(0, item.Timer - damage);
				item.Health = item.Timer; item.MaxHealth = EarthWallHealth; // 与统一战斗元数据生命值保持同步
				item.Timer2 = 12; // 受击闪白帧
				// 当前宿主 TryBlockProjectile 只透传返回值、不负责致死投射物；这里主动消耗。先扣耐久再 Die，保证即使移除土壁也一定吃掉这枚弹。
				ConsumeProjectile(projectile);
				if (item.Timer <= 0 && !item.IsDead) item.Remove();
				return true;
			}
			catch { return false; }
		}

		// ===================== 法术效果：闪电传导 / 雷罚 / 雷电传导（合成） =====================

		private static void CastLightningConduction(SpellContext ctx)
		{
			if (ctx == null || ctx.TheBoard == null) return;
			object caster = RawZombieOf(ctx);
			if (!IsZombieAlive(caster)) return;
			int now = 0;
			try { now = SpellSystem.GetCurrentTick(ctx.TheBoard); } catch { }
			BeginChain(ctx.TheBoard, caster, false, now);
		}

		private static void CastThunderPunishment(SpellContext ctx)
		{
			if (ctx == null || ctx.TheBoard == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (!IsZombieAlive(caster)) return;
			int row = Get(sZombieRow, caster, -1);
			// 先锁定目标再自伤：即使 200 点自伤击杀了自己，这一道雷罚已经落下，仍会令所选植物释放一次闪电链。
			List<object> rowPlants = GetThunderTargetCandidates(board, row);
			if (rowPlants.Count == 0) return; // 本行无存活正常植物：本轮不扣自身 200、不产生导体。
			object target = rowPlants[Random.Shared.Next(rowPlants.Count)];
			int now = 0;
			try { now = SpellSystem.GetCurrentTick(board); } catch { }
			StrikeSelfForThunder(board, caster, now, true);
			// 雷罚只释放一次：目标不成为持续导体，不会在300t后或其他周期继续自动放电。
			BeginChain(board, target, true, now);
		}

		private static void CastThunderConduction(SpellContext ctx)
		{
			if (ctx == null || ctx.TheBoard == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (!IsZombieAlive(caster)) return;
			int row = Get(sZombieRow, caster, -1);
			List<object> targets = PickThunderConductionTargets(board, row);
			if (targets.Count == 0) return; // 全场无可用植物：不自伤、不产生导体。
			int now = 0;
			try { now = SpellSystem.GetCurrentTick(board); } catch { }
			// 每次施法只自伤一次（200 统一伤害；精英2 的 +25% 在其 OnTakeDamage 生效为 250）。
			StrikeSelfForThunder(board, caster, now, false);
			// 合成雷电传导的每个选中植物同样只立即释放一次闪电链，不登记为持续导体。
			for (int i = 0; i < targets.Count; i++) BeginChain(board, targets[i], true, now);
		}

		private static void StrikeSelfForThunder(object board, object caster, int now, bool punishment)
		{
			if (!IsZombieAlive(caster)) return;
			// 从天而降的雷击视觉：起点在自身头顶上方约 2.6 格，终点为自身中心。
			BucketRuntime rt = GetRuntime(board, true);
			AnchorPos pos = default(AnchorPos);
			float footX, footY;
			if (rt != null && TryGetZombieCastFootDesign(board, caster, out footX, out footY))
			{
				pos.CenterX = footX; pos.CenterY = footY; pos.Row = Get(sZombieRow, caster, -1);
				AddSkyBolt(board, rt, pos, now);
			}
			try { ModZombieDamageApi.Damage(caster, ThunderSelfDamage, ModZombieDamageKind.Special, caster, 0u); }
			catch (Exception ex) { SpellLogger.Warn("[bucket] thunder self damage failed: " + ex.Message); }
		}

		/// <summary>可取雷罚目标的植物：存活、可受伤且未被魅惑（倒戈）。row &lt; 0 表示全场。</summary>
		internal static List<object> GetThunderTargetCandidates(object board, int onlyRow)
		{
			List<object> result = new List<object>();
			if (board == null) return result;
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return result; }
			for (int i = 0; i < plants.Length; i++)
			{
				object p = plants[i].Plant;
				if (!IsPlantAlive(p)) continue;
				int row = Get(sPlantRow, p, plants[i].Row);
				if (onlyRow >= 0 && row != onlyRow) continue;
				bool charmed = false;
				try { charmed = ModPlantCharmApi.IsCharmed(p); } catch { charmed = false; }
				if (charmed) continue;
				result.Add(p);
			}
			return result;
		}

		/// <summary>雷电传导选目标：本行必选1株（若本行有），再从全场其余随机补足到最多2株互不相同；不足则有多少选多少。</summary>
		internal static List<object> PickThunderConductionTargets(object board, int casterRow, Random rng = null)
		{
			if (rng == null) rng = Random.Shared;
			List<object> eligible = GetThunderTargetCandidates(board, -1);
			List<object> picks = new List<object>();
			List<object> rowPlants = new List<object>();
			for (int i = 0; i < eligible.Count; i++)
			{
				int r = Get(sPlantRow, eligible[i], -1);
				if (casterRow >= 0 && r == casterRow) rowPlants.Add(eligible[i]);
			}
			if (rowPlants.Count > 0) picks.Add(rowPlants[rng.Next(rowPlants.Count)]);
			List<object> remaining = new List<object>();
			for (int i = 0; i < eligible.Count; i++)
			{
				bool already = false;
				for (int k = 0; k < picks.Count; k++) if (ReferenceEquals(picks[k], eligible[i])) { already = true; break; }
				if (!already) remaining.Add(eligible[i]);
			}
			// Fisher–Yates 抽签顺序，取前若干株补足到 3。
			for (int i = remaining.Count - 1; i > 0; i--)
			{
				int j = rng.Next(i + 1);
				object tmp = remaining[i]; remaining[i] = remaining[j]; remaining[j] = tmp;
			}
			for (int i = 0; i < remaining.Count && picks.Count < ThunderConductionTargetCount; i++) picks.Add(remaining[i]);
			return picks;
		}

		// ===================== 闪电链与导体：运行时推进 =====================

		private static void OnUpdateFrame(object sender, ModFrameEventArgs e)
		{
			try
			{
				object board = ModSceneQuery.CurrentBoard();
				if (board == null) return;
				BucketRuntime rt = PeekRuntime(board);
				if (rt == null) return;
				if (rt.Chains.Count == 0 && rt.Conductors.Count == 0 && rt.Bolts.Count == 0) return;
				TickRuntime(board, SpellSystem.GetCurrentTick(board));
			}
			catch (Exception ex)
			{
				if (sFxErrors++ < 3) SpellLogger.Warn("[bucket] runtime frame tick failed: " + ex.Message);
			}
		}

		/// <summary>按棋盘逻辑 tick 推进已排队的闪电跳、导体周期放电与雷电视觉寿命。自检/脚本可直接调用。</summary>
		internal static void TickRuntime(object board, int now)
		{
			BucketRuntime rt = PeekRuntime(board);
			if (rt == null) return;
			// 1) 飞行中的链：每 20t 跳一次，最多 5 跳。
			for (int i = 0; i < rt.Chains.Count; )
			{
				ChainTask task = rt.Chains[i];
				if (task == null) { rt.Chains.RemoveAt(i); continue; }
				if (now < task.NextTick) { i++; continue; }
				if (!AdvanceChain(board, rt, task, now)) rt.Chains.RemoveAt(i);
				else i++;
			}
			// 2) 植物导体：每 300t 从植物自身开始一次新的链（初始自己扣 100）。
			for (int i = rt.Conductors.Count - 1; i >= 0; i--)
			{
				ConductorState c = rt.Conductors[i];
				if (c == null || c.Plant == null || !IsPlantPresentAndAlive(board, c.Plant)) { rt.Conductors.RemoveAt(i); continue; }
				if (now < c.NextTick) continue;
				c.NextTick = now + ConductorDischargeIntervalTicks;
				BeginChain(board, c.Plant, true, now);
				if (!IsPlantAlive(c.Plant) && i < rt.Conductors.Count && ReferenceEquals(rt.Conductors[i], c)) rt.Conductors.RemoveAt(i);
			}
			// 3) 清理过期雷电视觉。
			if (rt.Bolts.Count > 0) rt.Bolts.RemoveAll(b => b == null || now - b.StartTick > b.DurationTicks + 1);
		}

		private static bool IsPlantPresentAndAlive(object board, object plant)
		{
			if (board == null || plant == null || !IsPlantAlive(plant)) return false;
			try
			{
				ModPlantView[] plants = ModSceneApi.GetPlants(board, false);
				for (int i = 0; i < plants.Length; i++) if (ReferenceEquals(plants[i].Plant, plant)) return true;
				return false;
			}
			catch { return false; }
		}

		/// <summary>令一株植物成为雷电导体：已在集合中则幂等返回 false（不重置计时、不重复放电、不叠加）；新导体立即放电一次，之后每 300t。</summary>
		internal static bool AddConductor(object board, object plant, int now)
		{
			if (board == null || !IsPlantAlive(plant)) return false;
			BucketRuntime rt = GetRuntime(board, true);
			if (rt == null) return false;
			for (int i = 0; i < rt.Conductors.Count; i++)
			{
				ConductorState old = rt.Conductors[i];
				if (old != null && ReferenceEquals(old.Plant, plant)) return false;
			}
			ConductorState state = new ConductorState { Plant = plant, NextTick = now + ConductorDischargeIntervalTicks };
			rt.Conductors.Add(state);
			// 植物导体没有入场 6s 首延迟：成为导体的当 tick 就释放第一道链（起点即该植物，初始自伤 100）。
			BeginChain(board, plant, true, now);
			if (!IsPlantAlive(plant) && rt.Conductors.Remove(state)) return true;
			return true;
		}

		/// <summary>从起点释放一道链：起点立即受 100 统一伤害；之后 5 跳在运行时 Tick 中每 20t 推进。</summary>
		private static void BeginChain(object board, object source, bool sourceIsPlant, int now)
		{
			if (board == null || source == null) return;
			BucketRuntime rt = GetRuntime(board, true);
			if (rt == null) return;
			AnchorPos pos = default(AnchorPos);
			bool hasPos = sourceIsPlant ? TryGetPlantAnchor(board, source, out pos) : TryGetZombieAnchor(board, source, out pos);
			if (hasPos) AddSkyBolt(board, rt, pos, now);
			// 初始命中：起点对象自身扣 100，走统一伤害入口（僵尸吃减伤/增伤/护甲；植物吃工程减伤等正常规则）。
			try
			{
				if (sourceIsPlant)
				{
					if (IsPlantAlive(source)) ModPlantDamageApi.Damage(source, ChainDamage, ModPlantDamageKind.Special, source, 0u);
				}
				else
				{
					if (IsZombieAlive(source)) ModZombieDamageApi.Damage(source, ChainDamage, ModZombieDamageKind.Special, source, 0u);
				}
			}
			catch (Exception ex)
			{
				bool stillAlive = sourceIsPlant ? IsPlantAlive(source) : IsZombieAlive(source);
				if (stillAlive) SpellLogger.Warn("[bucket] chain initial damage failed: " + ex.Message);
			}
			if (!hasPos) return;
			// 位置/行列在起点仍存活时快照：即使起点被初始 100 击杀，已经释放的闪电仍从该格寻找下一跳。
			rt.Chains.Add(new ChainTask
			{
				Anchor = source, AnchorIsPlant = sourceIsPlant,
				CenterX = pos.CenterX, CenterY = pos.CenterY, Row = pos.Row, Col = pos.Col,
				HopsRemaining = ChainMaxJumps, NextTick = now + ChainHopIntervalTicks
			});
		}

		private static bool AdvanceChain(object board, BucketRuntime rt, ChainTask task, int now)
		{
			ChainTarget target;
			if (!TryPickChainTarget(board, task, out target)) return false; // 范围内没有其它存活对象：链提前终止
			AddBolt(rt, task.CenterX, task.CenterY, target.Pos.CenterX, target.Pos.CenterY, now);
			object previous = task.Anchor;
			try
			{
				if (target.IsPlant) ModPlantDamageApi.Damage(target.Entity, ChainDamage, ModPlantDamageKind.Special, previous, 0u);
				else ModZombieDamageApi.Damage(target.Entity, ChainDamage, ModZombieDamageKind.Special, previous, 0u);
			}
			catch (Exception ex)
			{
				bool stillAlive = target.IsPlant ? IsPlantAlive(target.Entity) : IsZombieAlive(target.Entity);
				if (stillAlive) SpellLogger.Warn("[bucket] chain hop damage failed: " + ex.Message);
			}
			// 可重复命中本轮已命中者，但绝不选“当前对象”自己；允许命中刚被上一跳打死前的同一位置其它对象。
			// 链的下一跳仍以本次命中对象的位置为锚点（即使它被这一跳击杀， Lightning 已经到达并继续跃迁）。
			task.Anchor = target.Entity; task.AnchorIsPlant = target.IsPlant;
			task.CenterX = target.Pos.CenterX; task.CenterY = target.Pos.CenterY;
			task.Row = target.Pos.Row; task.Col = target.Pos.Col;
			task.HopsRemaining--;
			if (task.HopsRemaining <= 0) return false;
			task.NextTick = now + ChainHopIntervalTicks;
			return true;
		}

		private static bool IsWithinChainRange(AnchorPos current, AnchorPos candidate)
		{
			return Math.Abs(candidate.Row - current.Row) <= ChainRangeCells && Math.Abs(candidate.Col - current.Col) <= ChainRangeCells;
		}

		private static bool TryPickChainTarget(object board, ChainTask task, out ChainTarget picked)
		{
			picked = default(ChainTarget);
			if (board == null || task == null) return false;
			AnchorPos current = new AnchorPos { CenterX = task.CenterX, CenterY = task.CenterY, Row = task.Row, Col = task.Col };
			List<ChainTarget> candidates = new List<ChainTarget>();
			// 候选：当前对象所在格行列 ±2（实际棋盘列宽/行高通过世界 API 换算碰撞箱中心所在格）内所有存活的植物与僵尸，排除当前对象自身。
			ModZombieView[] zombies;
			try { zombies = ModSceneApi.GetZombies(board, false); } catch { zombies = new ModZombieView[0]; }
			for (int i = 0; i < zombies.Length; i++)
			{
				object z = zombies[i].Zombie;
				if (z == null || ReferenceEquals(z, task.Anchor)) continue;
				if (!IsZombieAlive(z)) continue;
				AnchorPos p;
				if (!TryGetZombieAnchor(board, z, out p) || !IsWithinChainRange(current, p)) continue;
				candidates.Add(new ChainTarget { Entity = z, IsPlant = false, Pos = p });
			}
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { plants = new ModPlantView[0]; }
			for (int i = 0; i < plants.Length; i++)
			{
				object p0 = plants[i].Plant;
				if (p0 == null || ReferenceEquals(p0, task.Anchor)) continue;
				if (!IsPlantAlive(p0)) continue;
				AnchorPos p;
				if (!TryGetPlantAnchor(board, p0, out p) || !IsWithinChainRange(current, p)) continue;
				candidates.Add(new ChainTarget { Entity = p0, IsPlant = true, Pos = p });
			}
			if (candidates.Count == 0) return false;
			picked = candidates[Random.Shared.Next(candidates.Count)];
			return true;
		}

		// 自检只读观测（不驱动逻辑）。
		internal static int GetConductorCount(object board)
		{
			BucketRuntime rt = PeekRuntime(board);
			if (rt == null) return 0;
			int n = 0;
			for (int i = 0; i < rt.Conductors.Count; i++) if (rt.Conductors[i] != null && IsPlantPresentAndAlive(board, rt.Conductors[i].Plant)) n++;
			return n;
		}

		internal static bool IsConductor(object board, object plant)
		{
			BucketRuntime rt = PeekRuntime(board);
			if (rt == null || plant == null) return false;
			for (int i = 0; i < rt.Conductors.Count; i++) if (rt.Conductors[i] != null && ReferenceEquals(rt.Conductors[i].Plant, plant)) return true;
			return false;
		}

		internal static int GetPendingChainCount(object board)
		{
			BucketRuntime rt = PeekRuntime(board);
			return rt != null ? rt.Chains.Count : 0;
		}

		internal static int GetLightningBoltCount(object board)
		{
			BucketRuntime rt = PeekRuntime(board);
			return rt != null ? rt.Bolts.Count : 0;
		}

		// ===================== 世界绘制：土壁、雷电视觉、导体电弧 =====================

		private static void AddBolt(BucketRuntime rt, float startX, float startY, float endX, float endY, int now)
		{
			if (rt == null) return;
			if (rt.Bolts.Count > 160) rt.Bolts.RemoveRange(0, rt.Bolts.Count - 128);
			int seed;
			unchecked { seed = (int)((uint)(++sBoltSeed) * 2654435761u); }
			if (seed == 0) seed = 0x51A7BEEF;
			rt.Bolts.Add(new LightningBoltFx
			{
				StartX = startX, StartY = startY, EndX = endX, EndY = endY,
				StartTick = now, DurationTicks = DamageLightningFxTicks, Seed = seed
			});
		}

		private static void AddSkyBolt(object board, BucketRuntime rt, AnchorPos pos, int now)
		{
			if (rt == null || board == null) return;
			float cellH = CellHeight(board, pos.Row);
			// 雷击起点在对象头顶上方约 3 格并随所在行略作偏移，形成自天而降的折线；终点为该对象碰撞箱中心。
			float startX = pos.CenterX - (pos.Row - 2) * 10f;
			float startY = pos.CenterY - Math.Max(120f, cellH * 3f);
			AddBolt(rt, startX, startY, pos.CenterX, pos.CenterY, now);
		}

		/// <summary>生成锯齿状雷电折线（逻辑虚拟屏坐标，x/y 交替）；端点严格等于给定起终点。</summary>
		internal static int[] BuildLightningPoints(int x0, int y0, int x1, int y1, int seed, int segments)
		{
			if (segments < 2) segments = 2;
			int[] pts = new int[(segments + 1) * 2];
			pts[0] = x0; pts[1] = y0;
			float dx = x1 - x0, dy = y1 - y0;
			float len = (float)Math.Sqrt(dx * dx + dy * dy);
			if (len < 0.001f) len = 0.001f;
			float perpX = -dy / len, perpY = dx / len;
			float maxOffset = Math.Min(17f, Math.Max(3f, len * 0.10f));
			uint state = unchecked((uint)seed);
			if (state == 0u) state = 0x9E3779B9u;
			for (int i = 1; i < segments; i++)
			{
				// xorshift32：只用于视觉抖动，确定性、无全局随机状态。
				state ^= state << 13; state ^= state >> 17; state ^= state << 5;
				float r = (state & 0xFFFFu) / 65535f;
				float off = (r * 2f - 1f) * maxOffset;
				float t = i / (float)segments;
				float bx = x0 + dx * t + perpX * off;
				float by = y0 + dy * t + perpY * off;
				pts[i * 2] = (int)Math.Round(bx); pts[i * 2 + 1] = (int)Math.Round(by);
			}
			pts[segments * 2] = x1; pts[segments * 2 + 1] = y1;
			return pts;
		}

		private static void DrawBucketWorldCallback(ModDrawContext dc)
		{
			try
			{
				object board = dc != null && dc.Board != null ? dc.Board : ModSceneQuery.CurrentBoard();
				if (board == null) return;
				BucketRuntime rt = PeekRuntime(board);
				if (rt == null) return;
				int tick = SpellSystem.GetCurrentTick(board);
				DrawLightningBolts(board, rt, tick);
				DrawConductorSparks(board, rt, tick);
			}
			catch (Exception ex)
			{
				if (sFxErrors++ < 3) SpellLogger.Warn("[bucket] world fx draw exception: " + ex.Message);
			}
		}

		private static void DrawEarthWallWorldCallback(ModDrawContext dc)
		{
			try
			{
				object board = dc != null && dc.Board != null ? dc.Board : ModSceneQuery.CurrentBoard();
				if (board != null) DrawEarthWalls(board);
			}
			catch (Exception ex)
			{
				if (sFxErrors++ < 3) SpellLogger.Warn("[bucket] earth wall world draw exception: " + ex.Message);
			}
		}

		private static void DrawEarthWalls(object board)
		{
			ModGridItem[] items;
			try { items = ModGridItemApi.GetAll(board); } catch { return; }
			for (int i = 0; i < items.Length; i++)
			{
				ModGridItem it = items[i];
				if (!IsOurWall(it) || it.Timer <= 0) continue;
				try { DrawEarthWall(board, it); } catch { }
			}
		}

		private static void DrawEarthWall(object board, ModGridItem item)
		{
			float sx = ModNativeWorldApi.DesignToScreenX(board, item.X);
			float sy = ModNativeWorldApi.DesignToScreenY(board, item.Y);
			int w = (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board, item.Width));
			int h = (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board, item.Height));
			if (w < 6 || h < 6) return;
			int x = (int)Math.Round(sx), y = (int)Math.Round(sy);
			int left = x + Math.Max(2, w * 5 / 100), right = x + w - Math.Max(2, w * 5 / 100);
			int top = y + Math.Max(3, h * 9 / 100), bottom = y + h - Math.Max(2, h * 3 / 100);
			if (right - left < 4 || bottom - top < 4) return;
			// 投影
			ModDrawApi.FillRect(left + 3, top + 4, right - left, bottom - top, new SexyColor(20, 16, 12, 95));
			// 斜切厚土墙外轮廓 + 主体
			int bevel = Math.Max(2, Math.Min(w, h) / 11);
			int[] body = new int[]
			{
				left + bevel, top, right - bevel, top, right, top + bevel,
				right, bottom - bevel, right - bevel, bottom, left + bevel, bottom,
				left, bottom - bevel, left, top + bevel
			};
			ModUIPolygon.Fill(body, new SexyColor(62, 42, 28, 248));
			int inset = Math.Max(2, Math.Min(w, h) / 22);
			int il = left + inset, it = top + inset, ir = right - inset, ib = bottom - inset;
			ModDrawApi.FillRect(il, it, Math.Max(1, ir - il), Math.Max(1, ib - it), new SexyColor(139, 96, 57, 250));
			// 受光顶面、背光底部
			int capH = Math.Max(2, (ib - it) * 24 / 100);
			ModDrawApi.FillRect(il, it, Math.Max(1, ir - il), capH, new SexyColor(190, 146, 92, 252));
			ModDrawApi.FillRect(il, ib - Math.Max(1, capH * 2 / 3), Math.Max(1, ir - il), Math.Max(1, capH * 2 / 3), new SexyColor(104, 70, 42, 248));
			// 夯土分层/砖缝
			SexyColor seam = new SexyColor(80, 54, 34, 200);
			int bw = Math.Max(6, (ir - il) / 4), bh = Math.Max(5, (ib - it) / 5);
			for (int row = 1; row < 4; row++)
			{
				int ly = it + row * (ib - it) / 4;
				if (ly > it + capH && ly < ib) ModDrawApi.DrawLine(il, ly, ir, ly, 1, new SexyColor(92, 62, 38, 150));
			}
			for (int row = 0; row < 4; row++)
			{
				int ly0 = it + row * (ib - it) / 4, ly1 = it + (row + 1) * (ib - it) / 4;
				int start = il + ((row % 2 == 0) ? bw : bw / 2);
				for (int vx = start; vx < ir - 1; vx += bw)
					if (vx > il + 1) ModDrawApi.DrawLine(vx, Math.Max(it + capH, ly0), vx, ly1, 1, new SexyColor(92, 62, 38, 135));
			}
			// 按耐久比例绘制裂纹（<2/3 出细裂，<1/3 更密、更深）
			float ratio = item.Timer / (float)EarthWallHealth;
			if (ratio < 2f / 3f)
			{
				DrawWallCrack(il, it, ir, ib, 0.24f, 0.26f, -0.58f, 0.31f, 1, new SexyColor(48, 32, 22, 210));
				DrawWallCrack(il, it, ir, ib, 0.72f, 0.37f, 0.60f, 0.29f, 2, new SexyColor(55, 37, 24, 200));
			}
			if (ratio < 1f / 3f)
			{
				DrawWallCrack(il, it, ir, ib, 0.42f, 0.16f, -0.34f, 0.37f, 1, new SexyColor(40, 26, 18, 235));
				DrawWallCrack(il, it, ir, ib, 0.55f, 0.55f, 0.38f, 0.34f, 3, new SexyColor(40, 26, 18, 230));
				DrawWallCrack(il, it, ir, ib, 0.28f, 0.67f, -0.26f, 0.22f, 1, new SexyColor(40, 26, 18, 230));
			}
			if (item.Timer2 > 0) ModDrawApi.FillRect(il, it, Math.Max(1, ir - il), Math.Max(1, ib - it), new SexyColor(255, 246, 200, 72));
		}

		private static void DrawWallCrack(int l, int t, int r, int b, float fx, float fy, float dx, float dy, int segments, SexyColor color)
		{
			float x = l + (r - l) * fx, y = t + (b - t) * fy;
			int w = r - l, h = b - t;
			for (int i = 0; i < segments; i++)
			{
				float nx = x + w * dx * (i == 0 ? 0.55f : 0.48f);
				float ny = y + h * dy * (i == 0 ? 0.62f : 0.55f);
				ModDrawApi.DrawLine((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(nx), (int)Math.Round(ny), 1, color);
				x = nx; y = ny;
				dx = -dx * 0.82f; dy = dy * 0.78f;
			}
		}

		private static void DrawLightningBolts(object board, BucketRuntime rt, int tick)
		{
			for (int i = 0; i < rt.Bolts.Count; i++)
			{
				LightningBoltFx b = rt.Bolts[i];
				if (b == null) continue;
				int age = tick - b.StartTick;
				if (age < 0 || age > b.DurationTicks) continue;
				float fade = 1f - age / (float)Math.Max(1, b.DurationTicks);
				int x0 = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(board, b.StartX));
				int y0 = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(board, b.StartY));
				int x1 = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(board, b.EndX));
				int y1 = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(board, b.EndY));
				int flicker = ((tick + b.Seed) & 1) == 0 ? 0 : 1;
				int[] pts = BuildLightningPoints(x0, y0, x1, y1, b.Seed ^ (tick * 7919), 10);
				byte aOuter = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(105 * fade)));
				byte aMid = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(220 * fade)));
				byte aCore = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(250 * fade)));
				DrawPolyline(pts, flicker == 0 ? 7 : 5, new SexyColor(255, 220, 72, aOuter));
				DrawPolyline(pts, 3, new SexyColor(255, 244, 150, aMid));
				DrawPolyline(pts, 1, new SexyColor(255, 255, 238, aCore));
				// 落点电光
				int glowR = Math.Max(2, (int)Math.Round(5 * fade)) + 1;
				ModUIPaint.Circle(x1, y1, glowR * 2, new SexyColor(255, 230, 90, (byte)(aOuter / 2)));
				ModUIPaint.Circle(x1, y1, glowR, new SexyColor(255, 252, 220, aMid));
				ModUIPaint.Circle(x0, y0, Math.Max(1, glowR - 1), new SexyColor(255, 244, 160, aOuter));
			}
		}

		private static void DrawPolyline(int[] pts, int thickness, SexyColor color)
		{
			if (pts == null) return;
			for (int i = 0; i + 3 < pts.Length; i += 2)
				ModDrawApi.DrawLine(pts[i], pts[i + 1], pts[i + 2], pts[i + 3], thickness, color);
		}

		private static void DrawConductorSparks(object board, BucketRuntime rt, int tick)
		{
			if (rt.Conductors.Count == 0) return;
			for (int ci = 0; ci < rt.Conductors.Count; ci++)
			{
				ConductorState c = rt.Conductors[ci];
				if (c == null || c.Plant == null || !IsPlantAlive(c.Plant)) continue;
				AnchorPos pos;
				if (!TryGetPlantAnchor(board, c.Plant, out pos)) continue;
				int cx = (int)Math.Round(ModNativeWorldApi.DesignToScreenX(board, pos.CenterX));
				int cy = (int)Math.Round(ModNativeWorldApi.DesignToScreenY(board, pos.CenterY));
				float radiusX = Math.Max(10f, ModNativeWorldApi.DesignToScreenLength(board, CellWidth(board, pos.Row) * 0.38f));
				float radiusY = Math.Max(8f, ModNativeWorldApi.DesignToScreenLength(board, CellHeight(board, pos.Row) * 0.24f));
				int seed = RuntimeHelpers.GetHashCode(c.Plant);
				byte alpha = (byte)(145 + (((tick / 4) + seed) % 3) * 28);
				for (int arc = 0; arc < 3; arc++)
				{
					double a0 = tick * 0.29 + arc * 2.094 + (seed & 255) * 0.024;
					int ax = cx + (int)Math.Round(Math.Cos(a0) * radiusX);
					int ay = cy + (int)Math.Round(Math.Sin(a0) * radiusY);
					double a1 = a0 + 0.34;
					int bx = cx + (int)Math.Round(Math.Cos(a1) * radiusX * 1.18);
					int by = cy + (int)Math.Round(Math.Sin(a1) * radiusY * 1.18);
					int mx = (ax + bx) / 2 + ((arc % 2 == 0) ? 3 : -3);
					int my = (ay + by) / 2 - 4;
					ModDrawApi.DrawLine(ax, ay, mx, my, 2, new SexyColor(255, 226, 86, alpha / 2));
					ModDrawApi.DrawLine(mx, my, bx, by, 1, new SexyColor(255, 252, 215, alpha));
				}
				ModUIPaint.Circle(cx, cy, 2, new SexyColor(255, 244, 160, alpha));
			}
		}
	}
}
