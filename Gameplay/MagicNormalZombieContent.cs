// ============================================================================
// 内容侧：设计文档「普通僵尸」组（本体 + 精英怪1/2）特性与关联法术
//
// 本文件全部位于内容工程 MagicEdition.dll，不修改宿主 MOD 系统与魔法版支持库 API。
// 依据《植物大战僵尸改版设计文档.xlsx》「僵尸」A4:E7 与「法术汇总」A4:J7：
//   本体：到达 1/3 临界值后不进入原版死亡动画，锁血为 1/3、保持 idle 不啃食不前进 3s，
//         3s 后交回原版伤害管线进入死亡动画（原版临界值 = 本体血量 < 1/3 最大血量）
//   精英怪1：点数1，淡紫色渲染，血量提升为370，保留本体特性
//            法术：尸界唤生、小鬼闹市参与随机抽取（抽取池排除僵尸闹市）
//   精英怪2：点数2，深橙色渲染，断手后速度加快4倍
//            法术：点火参与随机抽取（抽取池排除僵尸闹市）
// 用户追加口径：精英法术改由 ZombieSpellRollModule 随机抽取（不再 OnSpawn 固定绑定），僵尸闹市不参与抽取；
//              两种精英的抽取池不共用：精英1 = 尸界唤生 + 小鬼闹市，精英2 = 点火；
//              抽取行为（链式概率/权重/不重复/费用）完全走 lib 抽取 API 默认规则，内容侧只注册候选池。
//              定时召唤间隔改为 600 ticks；法术召唤物统一做原版墓碑/地面出土动画（RiseFromGrave）；
//              植物着火状态绘制动态多层火苗与火星特效。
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
	public static class MagicNormalZombieContent
	{
		public const string OwnerId = "magic_edition";

		// 内容 Id（召唤专用原型的 ZombieWeight=0，只由法术召唤，不进入出怪随机池）
		public const string SummonedNormalId = "magic_edition:normal_zombie_summoned";
		public const string Elite1Id = "magic_edition:normal_zombie_elite1";
		public const string Elite2Id = "magic_edition:normal_zombie_elite2";
		public const string SummonedEliteId = "magic_edition:normal_zombie_elite_summoned";

		public const string SpellSummonNormal = "magic_edition:shijie_huansheng";
		public const string SpellImpMarket = "magic_edition:xiaogui_naoshi";
		public const string SpellZombieMarket = "magic_edition:jiangshi_naoshi";
		public const string SpellIgnite = "magic_edition:dianhuo";
		public const string BurnStatusId = "magic_edition:ignite_burn";
		public const string RecipeZombieMarket = "magic_edition:fusion_jiangshi_naoshi";
		public const string BurnFxLocalDrawId = "plant_burn_fx";
		public const string BurnFxWorldDrawId = OwnerId + ":" + BurnFxLocalDrawId;

		// 宿主逻辑频率 TodLibConstants.TICKS_PER_SECOND = 100（1s = 100 ticks）
		public const int TicksPerSecond = 100;
		public const int CriticalStunTicks = 3 * TicksPerSecond; // 发呆 3s = 300 ticks
		public const int BurnDurationTicks = 3 * TicksPerSecond; // 着火持续 3s = 300 ticks
		public const int BurnTickIntervalTicks = 100; // 文档直接指定每 100 ticks 扣血
		public const float BurnHealthPercent = 0.15f;
		public const int ImpSummonIntervalTicks = 600; // 用户指定：法术定时召唤间隔由 300 改为 600 ticks（首次也在 600 ticks 后触发）
		private const string CriticalStunSaveKey = "magic_edition:critical_stun.v1";
		public const int IgniteMaxCasts = 3;
		public const float SummonHealthCostPercent = 0.10f;
		public const float ArmlessSpeedMultiplier = 4f;
		public const int Elite1BonusHealth = 100; // 原版普通僵尸基础血量 270 -> 370
		public const float CriticalHealthFraction = 1f / 3f;

		private static readonly Type sZombieT = typeof(ModZombieContext).Assembly.GetType("Lawn.Zombie");
		private static readonly FieldInfo sHasHead = Field("mHasHead");
		private static readonly FieldInfo sHasArm = Field("mHasArm");
		private static readonly FieldInfo sIsEating = Field("mIsEating");
		private static readonly FieldInfo sVelX = Field("mVelX");
		private static readonly FieldInfo sBodyHealth = Field("mBodyHealth");
		private static readonly FieldInfo sBodyMaxHealth = Field("mBodyMaxHealth");
		private static readonly FieldInfo sTargetPlant = Field("mTargetPlantID");
		private static readonly FieldInfo sZombiePhase = Field("mZombiePhase");
		private static readonly FieldInfo sRow = Field("mRow");
		private static readonly FieldInfo sPosX = Field("mPosX");
		private static readonly FieldInfo sPixelX = Field("mX");
		private static readonly FieldInfo sPhaseCounter = Field("mPhaseCounter");
		private static readonly object sPhaseDying = sZombieT != null && sZombieT.Assembly.GetType("Lawn.ZombiePhase") != null
			? Enum.Parse(sZombieT.Assembly.GetType("Lawn.ZombiePhase"), "PHASE_ZOMBIE_DYING") : null;
		private static readonly object sPhaseNormal = sZombieT != null && sZombieT.Assembly.GetType("Lawn.ZombiePhase") != null
			? Enum.Parse(sZombieT.Assembly.GetType("Lawn.ZombiePhase"), "PHASE_ZOMBIE_NORMAL") : null;
		private static readonly object sPhaseRisingFromGrave = sZombieT != null && sZombieT.Assembly.GetType("Lawn.ZombiePhase") != null
			? Enum.Parse(sZombieT.Assembly.GetType("Lawn.ZombiePhase"), "PHASE_RISING_FROM_GRAVE") : null;
		private static readonly MethodInfo sRiseFromGrave = sZombieT != null
			? sZombieT.GetMethod("RiseFromGrave", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(int), typeof(int) }, null)
			: null;
		private static readonly MethodInfo sUpdateAnimSpeed = sZombieT != null
			? sZombieT.GetMethod("UpdateAnimSpeed", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sPlayZombieReanim = sZombieT != null
			? sZombieT.GetMethod("PlayZombieReanim", BindingFlags.Public | BindingFlags.Instance, null,
				new Type[] { typeof(string).MakeByRefType(), typeof(ReanimLoopType), typeof(byte), typeof(float) }, null)
			: null;
		private static readonly MethodInfo sStopEating = sZombieT != null
			? sZombieT.GetMethod("StopEating", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sIsDeadOrDying = sZombieT != null
			? sZombieT.GetMethod("IsDeadOrDying", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sPlayDeathAnim = sZombieT != null
			? sZombieT.GetMethod("PlayDeathAnim", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(uint) }, null)
			: null;
		private static readonly Type sZombieAttackType = sZombieT != null ? sZombieT.GetNestedType("ZombieAttackType", BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly MethodInfo sFindPlantTarget = sZombieT != null && sZombieAttackType != null
			? sZombieT.GetMethod("FindPlantTarget", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { sZombieAttackType }, null)
			: null;
		private static readonly object sAttackTypeChew = sZombieAttackType != null ? Enum.Parse(sZombieAttackType, "ATTACKTYPE_CHEW") : null;

		[ThreadStatic] private static SpellBindingTriggers sLastBindingTrigger;
		// 僵尸闹市召唤选项：精英库只含精英怪2、权重1、精英概率100%（必召唤精英2）。
		private static readonly ModVanillaZombieSpawnOptions ZombieMarketEliteOptions = new ModVanillaZombieSpawnOptions { EliteChance = 1f }.AddElite(Elite2Id, 1f);
		// 最近一次存活时按重动画可见贴图包围盒算出的脚底位置（设计像素坐标）；亡语时重动画已移除，用这里缓存的动画脚位置。
		private sealed class FootSnapshot { public float DesignX; public float DesignY; }
		private static readonly ConditionalWeakTable<object, FootSnapshot> sLastFoot = new ConditionalWeakTable<object, FootSnapshot>();
		// 小鬼游泳动画：复制原版 Zombie_imp 并新增 anim_swim(104..136 帧)/duckytube/whitewave，_ground 也补齐第二段游泳位移。
		private const string ImpSwimReanimId = "magic_edition:zombie_imp_swim";
		private sealed class ImpSwimState { public bool Applied; public bool Water; public bool RingWorn; }
		private static readonly ConditionalWeakTable<object, ImpSwimState> sSummonedImps = new ConditionalWeakTable<object, ImpSwimState>();
		private static bool sImpSwimAvailable;
		private static string sImpSwimReanimId = string.Empty;
		private static readonly FieldInfo sInPool = Field("mInPool");
		private static readonly FieldInfo sZombieHeight = Field("mZombieHeight");
		private const string SummonedImpMarkKey = "magic_edition:summoned_imp.v1";
		private const string SummonedImpRingKey = "magic_edition:summoned_imp.ring.v1";

		private static FieldInfo Field(string name)
		{
			return sZombieT != null ? sZombieT.GetField(name, BindingFlags.Public | BindingFlags.Instance) : null;
		}

		// ===================== ModMenu 调试动作 =====================

		/// <summary>ModMenu：在当前实战棋盘的第三路（行索引2，泳池关即水路）召唤一只必为路障精英1、并固定持有小鬼闹市（每600tick定时召唤小鬼）的僵尸。</summary>
		public static void DebugSummonImpMarketElite1()
		{
			try
			{
				object board = ModSceneQuery.CurrentBoard();
				if (board == null) return;
				// 只在真正实战场景生效：GameScenes.SCENE_PLAYING == 3，避免在主菜单/读盘预览棋盘误生成。
				object app = board.GetType().GetField("mApp", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board);
				if (app == null || Convert.ToInt32(app.GetType().GetField("mGameScene", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(app)) != 3) return;
				int arch = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
				if (arch <= 0) { SpellLogger.Warn("[menu] summon failed: elite1 archetype not registered"); return; }
				int row = 2; // 第三路（0-based）
				int px = 720; // 右侧场边，正常朝左行走
				object zombie = ModContentRegistry.SpawnZombieAt(board, row, px, arch, ModZombieElitePolicy.MustBeElite);
				if (zombie == null) { SpellLogger.Warn("[menu] summon failed: SpawnZombieAt returned null"); return; }
				SpellBindingHandle handle = BindSpell(board, zombie, SpellImpMarket, SpellBindingTriggers.Interval, ImpSummonIntervalTicks);
				if (handle == null) SpellLogger.Warn("[menu] summoned elite1 but failed to bind imp market");
			}
			catch (Exception ex) { SpellLogger.Warn("[menu] summon exception: " + ex.Message); }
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

		private static object Invoke(object obj, MethodInfo m, params object[] args)
		{
			if (obj == null || m == null) return null;
			try { return m.Invoke(obj, args); } catch { return null; }
		}

		public static bool HasHead(object zombie) { return Get(sHasHead, zombie, true); }
		public static bool HasArm(object zombie) { return Get(sHasArm, zombie, true); }
		public static bool IsEating(object zombie) { return Get(sIsEating, zombie, false); }
		public static float GetVelX(object zombie) { return Get(sVelX, zombie, 0f); }
		public static void SetVelX(object zombie, float v) { Set(sVelX, zombie, v); }
		public static int GetHealth(object zombie) { return Get(sBodyHealth, zombie, 0); }
		public static int GetMaxHealth(object zombie) { return Get(sBodyMaxHealth, zombie, 0); }
		public static void SetHealth(object zombie, int hp, int maxHp)
		{
			Set(sBodyHealth, zombie, hp);
			if (maxHp > 0) Set(sBodyMaxHealth, zombie, maxHp);
		}
		/// <summary>
		/// 取僵尸当前正在啃咬的植物。原版普通啃咬不会写 mTargetPlantID（该字段仅蹦极等特殊僵尸使用），
		/// 因此优先 mTargetPlantID，空时调用原版 Zombie.FindPlantTarget(ATTACKTYPE_CHEW) 按僵尸啃咬攻击框找当前目标植物。
		/// </summary>
		public static object GetEatingPlant(object zombie)
		{
			if (zombie == null) return null;
			object bound = sTargetPlant != null ? sTargetPlant.GetValue(zombie) : null;
			if (bound != null) return bound;
			if (sFindPlantTarget != null && sAttackTypeChew != null)
			{
				try { return sFindPlantTarget.Invoke(zombie, new object[] { sAttackTypeChew }); } catch { return null; }
			}
			return null;
		}

		/// <summary>原版 1/3 临界阈值（整数除法，与 Zombie.UpdateDamageStates 一致）。</summary>
		public static int CriticalThreshold(int maxHealth) { return maxHealth / 3; }

		/// <summary>本体血量已低于 1/3 最大血量（尚未锁血时的兜底判定）。</summary>
		public static bool IsAtCritical(object zombie)
		{
			if (zombie == null) return false;
			int max = GetMaxHealth(zombie);
			int hp = GetHealth(zombie);
			return max > 0 && hp > 0 && hp < CriticalThreshold(max);
		}

		public static bool IsDeadOrDying(object zombie)
		{
			if (zombie == null) return true;
			object r = Invoke(zombie, sIsDeadOrDying);
			return r is bool ? (bool)r : false;
		}

		/// <summary>读取植物当前血量（用于百分比周期伤害）。</summary>
		public static int GetPlantHealth(object plant)
		{
			if (plant == null) return 0;
			try
			{
				FieldInfo f = plant.GetType().GetField("mPlantHealth", BindingFlags.Public | BindingFlags.Instance);
				return f != null ? Convert.ToInt32(f.GetValue(plant)) : 0;
			}
			catch { return 0; }
		}

		// ===================== 动画脚底位置（召唤落点） =====================

		/// <summary>取当前重动画的脚底设计坐标：可见轨道贴图包围盒的底部中心（Bottom, CenterX）→ 逻辑屏 → 设计像素。失败返回 false。</summary>
		private static bool TryGetCurrentAnimationFootDesign(object board, object rawZombie, out float designX, out float designY)
		{
			designX = 0f; designY = 0f;
			if (rawZombie == null || board == null) return false;
			float screenX, screenY;
			if (!ModVisualBoundsApi.TryGetZombieAnimationFoot(rawZombie, out screenX, out screenY)) return false;
			designX = ModNativeWorldApi.ScreenToDesignX(board, screenX);
			designY = ModNativeWorldApi.ScreenToDesignY(board, screenY);
			return true;
		}

		/// <summary>存活期间缓存动画脚底位置（每次正常 Update 刷新）；不读取实体 mPosX/mPosY 作为落点。</summary>
		private static void CaptureAnimationFoot(object board, object rawZombie)
		{
			float dx, dy;
			if (!TryGetCurrentAnimationFootDesign(board, rawZombie, out dx, out dy)) return;
			FootSnapshot snap = sLastFoot.GetOrCreateValue(rawZombie);
			snap.DesignX = dx; snap.DesignY = dy;
		}

		/// <summary>优先当前动画脚底；亡语/死亡动画已移除时回退到最近一次存活缓存。不使用 mPosX/mPosY/mRow。</summary>
		private static bool TryGetAnimationFootDesign(object board, object rawZombie, out float designX, out float designY)
		{
			designX = 0f; designY = 0f;
			if (rawZombie == null) return false;
			if (TryGetCurrentAnimationFootDesign(board, rawZombie, out designX, out designY))
			{
				FootSnapshot live = sLastFoot.GetOrCreateValue(rawZombie);
				live.DesignX = designX; live.DesignY = designY;
				return true;
			}
			FootSnapshot cached;
			if (sLastFoot.TryGetValue(rawZombie, out cached) && cached != null)
			{
				designX = cached.DesignX; designY = cached.DesignY;
				return true;
			}
			return false;
		}

		// ===================== 小鬼游泳动画（MOD 扩展重动画） =====================

		/// <summary>注册扩展版小鬼重动画（art/reanim/zombie_imp_swim.reanim：原版全部轨道 + anim_swim/duckytube/whitewave + _ground 第二段游泳位移），
		/// 并挂一个只处理本 MOD 法术召唤小鬼的 ZOMBIE_IMP 行为。普通原版小鬼不受影响。</summary>
		private static void RegisterImpSwimSupport()
		{
			sImpSwimAvailable = false; sImpSwimReanimId = string.Empty;
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicNormalZombieContent).Assembly)))
				{
					ModReanimDefinition def = ModReanimRegistry.RegisterReanimFromFile("zombie_imp_swim.reanim");
					if (def != null)
					{
						sImpSwimReanimId = !string.IsNullOrEmpty(def.NamespacedId) ? def.NamespacedId : def.Id;
						sImpSwimAvailable = !string.IsNullOrEmpty(sImpSwimReanimId);
					}
				}
				if (sImpSwimAvailable && !sImpSwimSubscribed)
				{
					ModEvents.UpdateFrame += OnImpSwimFrame;
					sImpSwimSubscribed = true;
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[imp_swim] register failed: " + ex.Message); }
		}

		/// <summary>以原版实际水域状态 mInPool 为准（挂载在数组上的行属性不是实时状态：出水时 mInPool 会保持到离水高度过渡结束，上岸后为 false）。</summary>
		private static bool IsImpInWater(object zombie) { return zombie != null && Get(sInPool, zombie, false); }

		private static bool ApplyImpSwimAnimation(object zombie, bool water, bool wearRing)
		{
			if (!sImpSwimAvailable || zombie == null || string.IsNullOrEmpty(sImpSwimReanimId)) return false;
			try
			{
				// 水路：anim_swim（帧104..136；新版素材 duckytube/whitewave 覆盖全时间线，含啃食段33..59，_ground 第二段提供同速位移）；
				// 陆地：同一扩展定义的 anim_walk（帧0..32，_ground 第一段），保证离开水后完全恢复原版行走。
				bool applied = ModEntityAnimationApi.SetBodyAnimation(zombie, sImpSwimReanimId, water ? "anim_swim" : "anim_walk", ReanimLoopType.REANIM_LOOP, 0f);
				if (applied) ApplyImpSwimVisuals(zombie, water, wearRing);
				return applied;
			}
			catch (Exception ex) { SpellLogger.Warn("[imp_swim] SetBodyAnimation failed: " + ex.Message); return false; }
		}

		// 小鬼身高矮，泳池水面线固定；水中整体上移一点让小部分身体与游泳圈露出水面。设计像素，负 Y 为向上。
		public const float ImpSwimRenderLift = 32f;
		private static readonly string[] ImpSwimBodyTracks = new string[]
		{
			"zombie_imp_body1", "zombie_imp_innerarm_upper", "zombie_imp_innerarm_lower", "zombie_imp_outerarm_upper", "zombie_outerarm_lower",
			"anim_head1", "anim_head2", "zombie_duckytube", "zombie_whitewave"
		};
		/// <summary>水中渲染上移：对游泳段可见的身体/头部/游泳圈/水面波纹 zombie_whitewave 轨道统一加负 Y 偏移；上岸恢复 0。</summary>
		private static void ApplyImpSwimRenderLift(object zombie, bool water)
		{
			float offsetY = water ? -ImpSwimRenderLift : 0f;
			for (int i = 0; i < ImpSwimBodyTracks.Length; i++)
				ModAnimTrackApi.SetPrimaryTrackTransform(zombie, ImpSwimBodyTracks[i], 0f, offsetY);
		}

		/// <summary>每帧可重复调用的幂等视觉维护：水中整体抬升并显示泳圈/白浪；陆地清零抬升、隐藏白浪，下过水的小鬼继续显示泳圈。
		/// 原版 SetupReanimLayers/离池 CheckForPool 可能隐藏泳圈，读档/啃食切换动画也会重建可见性，因此必须持续重申。</summary>
		private static void ApplyImpSwimVisuals(object zombie, bool inPool, bool ringWorn)
		{
			ApplyImpSwimRenderLift(zombie, inPool);
			if (inPool)
			{
				// 从泳池墓碑/水面钻出的上升阶段（PHASE_RISING_FROM_GRAVE）小鬼身体尚在水下，此时不能先画出泳圈/白浪。
				// 等原版起水阶段结束、进入普通姿态后再显示；否则泳圈会忽略裁剪提前漂在水面上。
				bool risingFromWater = false;
				try { risingFromWater = Equals(Get<object>(sZombiePhase, zombie, null), sPhaseRisingFromGrave); } catch { }
				if (risingFromWater)
				{
					ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_duckytube", false);
					ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_whitewave", false);
					ModAnimTrackApi.HideTrackPrefix(zombie, "zombie_duckytube");
					ModAnimTrackApi.HideTrackPrefix(zombie, "zombie_whitewave");
					return;
				}
				// 原版泳池僵尸的救生圈忽略水面裁剪，始终盖在泳池绘制之上；抬升只改位置，吃食等低姿态时仍需跳过裁剪才不会只露出半圈。
				ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_duckytube", true);
				ModAnimTrackApi.ShowTrackPrefix(zombie, "zombie_duckytube");
				// mInPool 在离池上浮（OUT_OF_POOL）期间仍保持 true，直到 mAltitude 回到 0 才清零；
				// 白浪属于水面本体，必须在开始上岸时立刻消失，而不是继续跟着整段出水动作绘制。入水下沉（IN_TO_POOL）同理等稳定在水面再显示。
				int poolHeight = Get(sZombieHeight, zombie, 0); // 0 NORMAL, 1 IN_TO_POOL, 2 OUT_OF_POOL
				if (poolHeight == 1 || poolHeight == 2)
				{
					ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_whitewave", false);
					ModAnimTrackApi.HideTrackPrefix(zombie, "zombie_whitewave");
				}
				else
				{
					ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_whitewave", true);
					ModAnimTrackApi.ShowTrackPrefix(zombie, "zombie_whitewave");
				}
			}
			else
			{
				ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_duckytube", false);
				ModAnimTrackApi.SetTrackIgnoreClipRect(zombie, "zombie_whitewave", false);
				if (ringWorn) ModAnimTrackApi.ShowTrackPrefix(zombie, "zombie_duckytube");
				else ModAnimTrackApi.HideTrackPrefix(zombie, "zombie_duckytube");
				ModAnimTrackApi.HideTrackPrefix(zombie, "zombie_whitewave");
			}
		}

		/// <summary>法术召唤出小鬼后调用：切换为扩展重动画并按当前是否在水中选择游泳/行走；只有登记在此表的小鬼才由行为持续维护。</summary>
		private static void PrepareSummonedImpAnimation(object zombie, object board, int row)
		{
			if (!sImpSwimAvailable || zombie == null) return;
			try
			{
				ImpSwimState st = sSummonedImps.GetOrCreateValue(zombie);
				// 持久化标记：读档/重新进入游戏后新僵尸对象不在 ConditionalWeakTable 里，帧更新凭该标记重新接管动画与抬升。
				try { ModSaveApi.SetEntityData(zombie, SummonedImpMarkKey, "1"); } catch { }
				bool water = IsImpInWater(zombie);
				st.Water = water; st.RingWorn = water;
				if (water) { try { ModSaveApi.SetEntityData(zombie, SummonedImpRingKey, "1"); } catch { } }
				st.Applied = ApplyImpSwimAnimation(zombie, water, st.RingWorn);
			}
			catch (Exception ex) { SpellLogger.Warn("[imp_swim] prepare failed: " + ex.Message); }
		}

		private static bool sImpSwimSubscribed;
		private static void OnImpSwimFrame(object sender, ModFrameEventArgs e)
		{
			try
			{
				object board = ModSceneQuery.CurrentBoard();
				if (board == null || !sImpSwimAvailable) return;
				ModZombieView[] views = ModSceneApi.GetZombies(board, false);
				for (int i = 0; i < views.Length; i++)
				{
					object z = views[i].Zombie;
					if (z == null) continue;
					ImpSwimState st;
					// Zombie 对象会被对象池复用：旧召唤小鬼死亡后，同一个 raw 对象可能被重新初始化为普通/植物僵尸，
					// ConditionalWeakTable 的旧条目不会自动按 Reset 清理。必须每帧以实体持久化标记为准校验当前身份；
					// 不是带标记的召唤小鬼时立即移除旧条目，绝不把扩展重动画/抬升施加到复用该对象的新僵尸上。
					string mark;
					try { mark = ModSaveApi.GetEntityData(z, SummonedImpMarkKey); } catch { mark = null; }
					if (!string.Equals(mark, "1", StringComparison.Ordinal))
					{
						sSummonedImps.Remove(z);
						continue;
					}
					if (!sSummonedImps.TryGetValue(z, out st) || st == null)
					{
						st = sSummonedImps.GetOrCreateValue(z);
						st.Applied = false; st.Water = false; st.RingWorn = false;
					}
					bool inPool = IsImpInWater(z);
					int height = Get(sZombieHeight, z, 0); // ZombieHeight: 0 NORMAL, 1 IN_TO_POOL, 2 OUT_OF_POOL
					if (inPool && !st.RingWorn)
					{
						st.RingWorn = true;
						try { ModSaveApi.SetEntityData(z, SummonedImpRingKey, "1"); } catch { }
					}
					bool hasCustomBody = false;
					try { hasCustomBody = st.Applied && ModAnimTrackApi.TrackExists(z, "anim_swim"); } catch { hasCustomBody = false; }
					if (!hasCustomBody)
					{
						// 读档恢复/重进游戏（或主体被原版流程重新初始化）：恢复泳圈标记并重新挂载扩展重动画；运行时的轨道变换覆盖不入存档，必须重建。
						if (!st.RingWorn)
						{
							string ringMark;
							try { ringMark = ModSaveApi.GetEntityData(z, SummonedImpRingKey); } catch { ringMark = null; }
							st.RingWorn = string.Equals(ringMark, "1", StringComparison.Ordinal);
						}
						st.Water = inPool;
						st.Applied = ApplyImpSwimAnimation(z, inPool && height == 0, st.RingWorn);
						if (inPool && height == 0 && IsEating(z))
						{
							// 读档时正在啃食：仅把刚挂载的默认游泳层切回原版 anim_eat；结束仍交给原版 StopEating 自然混合回 anim_swim。
							ModAnimTrackApi.PlayTrackAnimation(z, "anim_eat", ReanimLoopType.REANIM_LOOP, 0, 0f);
							Invoke(z, sUpdateAnimSpeed);
						}
						continue;
					}
					st.Water = inPool;
					// 不依赖“只在状态切换时设置一次”：读档后的首帧、原版检查泳池/SetupReanimLayers、啃食切 anim_eat 都可能覆盖渲染组或轨道实例。
					// 每帧重申整体抬升 + 泳圈/白浪显隐，保证水中（含啃食/入水/离水过渡）泳圈始终盖在泳池之上，上岸后抬升归零而泳圈保留。
					ApplyImpSwimVisuals(z, inPool, st.RingWorn);
					// 动画播放切换完全交给原版：StartEating 播 anim_eat，StopEating→StartWalkAnim 在泳池中自动以原版混合过渡到 anim_swim。
					// MOD 绝不在啃食结束/恢复时重播或替换主体动画，只维护上面的抬升与渲染层显隐，避免重置动画时间线造成姿态跳变。
				}
			}
			catch (Exception ex) { SpellLogger.Warn("[imp_swim] frame update failed: " + ex.Message); }
		}

		public static void Initialize()
		{
			RegisterStatuses();
			RegisterSpells();
			RegisterRolledSpellAttachments();
			RegisterRecipes();
			RegisterArchetypes();
			RegisterDefaultZombieSpellRule();
			RegisterImpSwimSupport();
		}

		/// <summary>
		/// 默认抽取策略：普通僵尸、小鬼与召唤专用普通原型也抽取法术，候选池 = 尸界唤生 + 小鬼闹市 + 点火；
		/// 精英1 抽取池 = 尸界唤生 + 小鬼闹市，精英2 抽取池 = 点火（两池不共用），
		/// 明确排除 `僵尸闹市`（不参与抽取，只能通过选择页合成获取）。
		/// 内容侧只注册候选池，抽取行为（链式概率、权重、不重复、按法强累计的预算费用）完全由 ZombieSpellRollModule 默认规则决定，不自定义抽取参数。
		/// 召唤专用精英原型仍保持空池；不注册跨内容的全局默认池。
		/// </summary>
		private static void RegisterDefaultZombieSpellRule()
		{
			// 普通/小鬼等非精英也可抽取法术：候选为三种可直接抽取的亡灵/火系法术；合成产物僵尸闹市仍不进入抽取池。
			ZombieSpellRollRule normalDraw = BuildSpellDrawRule(SpellSummonNormal, SpellImpMarket, SpellIgnite);
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_NORMAL, normalDraw);
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_IMP, normalDraw);
			foreach (string id in new string[] { SummonedNormalId })
			{
				int archetypeId = ModContentRegistry.GetZombieArchetypeId(id);
				if (archetypeId > 0) ZombieSpellRollModule.SetArchetypeRule(archetypeId, normalDraw);
			}
			// 召唤专用精英形态保持不随机附法（其普通形态/原版普通仍按上面规则抽取）。
			ZombieSpellRollRule noRoll = new ZombieSpellRollRule { Spells = new List<ZombieSpellPoolEntry>() };
			int summonedEliteArch = ModContentRegistry.GetZombieArchetypeId(SummonedEliteId);
			if (summonedEliteArch > 0) ZombieSpellRollModule.SetArchetypeRule(summonedEliteArch, noRoll);
			int elite1Arch = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
			if (elite1Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite1Arch, BuildSpellDrawRule(SpellSummonNormal, SpellImpMarket));
			int elite2Arch = ModContentRegistry.GetZombieArchetypeId(Elite2Id);
			if (elite2Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite2Arch, BuildSpellDrawRule(SpellIgnite));
		}

		/// <summary>
		/// 普通/精英通用候选池规则：基于 ZombieSpellRollModule 默认抽取规则（CreateDefault：链式概率/权重/不重复/费用倍率）只替换候选法术池，
		/// 不自定义抽取参数。费用由 lib 按「基础点数 × 该法术法强 × 当次抽取倍率，逐次累计」计算：
		/// 非精英使用僵尸点数，已转化精英使用精英点数；系统 2 不校验预算。
		/// </summary>
		private static ZombieSpellRollRule BuildSpellDrawRule(params string[] spellIds)
		{
			ZombieSpellRollRule rule = ZombieSpellRollRule.CreateDefault();
			rule.Spells = new List<ZombieSpellPoolEntry>();
			foreach (string id in spellIds) rule.Spells.Add(new ZombieSpellPoolEntry(id, 1f));
			rule.CastIntervalTicks = ImpSummonIntervalTicks;
			return rule;
		}

		/// <summary>抽中法术按各自语义建立触发绑定（亡语/定时/条件轮询），而非固定预先绑定。</summary>
		private static void RegisterRolledSpellAttachments()
		{
			ZombieSpellRollModule.RegisterSpellAttachment(SpellSummonNormal, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellImpMarket, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellZombieMarket, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellIgnite, AttachRolledSpell);
			// 关键：读档恢复绑定发生在新的进程里，此时可能还没有任何新抽中法术去调用 BindSpell。
			// 必须在内容初始化时就为 4 个法术注册持久化工厂，否则 RestoreSnapshots 找不到工厂会回退成无条件选项：
			// 点火会每 10 ticks 无条件施放（啃咬条件/施法者/Aim 工厂全部丢失），3 次 MaxCasts 后绑定被移除，植物永远不会着火；
			// 尸界唤生/僵尸闹市恢复后也会丢失 BoundRawCaster 与 Death/Interval 语义。这里的工厂参数必须与 AttachRolledSpell/BindSpell 完全一致。
			RegisterZombieBindingPersistFactory(SpellSummonNormal, SpellBindingTriggers.Death, 0, null, 0);
			RegisterZombieBindingPersistFactory(SpellImpMarket, SpellBindingTriggers.Interval, ImpSummonIntervalTicks, null, 0);
			RegisterZombieBindingPersistFactory(SpellZombieMarket, SpellBindingTriggers.Death | SpellBindingTriggers.Interval, ImpSummonIntervalTicks, null, 0);
			RegisterZombieBindingPersistFactory(SpellIgnite, SpellBindingTriggers.ConditionPoll, 0, IgniteCondition, IgniteMaxCasts);
		}

		/// <summary>注册抽中法术绑定的持久化工厂（读档重建完整 SpellBindingOptions：触发器/条件/MaxCasts/AimFactory/BeforeCast/BoundRawCaster）。</summary>
		private static void RegisterZombieBindingPersistFactory(string spellId, SpellBindingTriggers triggers, int intervalTicks,
			Func<SpellBindingContext, bool> condition, int maxCasts)
		{
			string persistId = BindingPersistId(spellId);
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicNormalZombieContent).Assembly)))
				{
					SpellBindings.RegisterPersistFactory(persistId, rc => new SpellBindingOptions
					{
						Triggers = triggers,
						IntervalTicks = intervalTicks,
						MaxCasts = maxCasts,
						PersistId = persistId,
						ConditionIntervalTicks = 10,
						PersistAcrossSave = true,
						AimFactory = BuildBindingAim,
						CasterFactory = BoundCasterFactory,
						BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
						Conditions = condition != null ? new List<Func<SpellBindingContext, bool>> { condition } : new List<Func<SpellBindingContext, bool>>()
					});
				}
			}
			catch (Exception ex) { SpellLogger.Warn("magic_edition binding persist factory register failed (" + persistId + "): " + ex.Message); }
		}

		private static bool AttachRolledSpell(object board, object zombie, SpellDefinition def)
		{
			if (def == null) return false;
			if (string.Equals(def.Id, SpellSummonNormal, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellSummonNormal, SpellBindingTriggers.Death) != null;
			if (string.Equals(def.Id, SpellImpMarket, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellImpMarket, SpellBindingTriggers.Interval, ImpSummonIntervalTicks) != null;
			if (string.Equals(def.Id, SpellZombieMarket, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellZombieMarket, SpellBindingTriggers.Death | SpellBindingTriggers.Interval, ImpSummonIntervalTicks) != null;
			if (string.Equals(def.Id, SpellIgnite, StringComparison.OrdinalIgnoreCase))
			{
				return BindSpell(board, zombie, SpellIgnite, SpellBindingTriggers.ConditionPoll, condition: IgniteCondition, maxCasts: IgniteMaxCasts) != null;
			}
			return false;
		}

		public static void Shutdown()
		{
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_NORMAL); } catch { }
			if (sImpSwimSubscribed) { try { ModEvents.UpdateFrame -= OnImpSwimFrame; } catch { } sImpSwimSubscribed = false; }
			try { if (!string.IsNullOrEmpty(sImpSwimReanimId)) ModReanimRegistry.UnregisterReanim(sImpSwimReanimId); } catch { }
			sImpSwimAvailable = false; sImpSwimReanimId = string.Empty;
			foreach (string id in new string[] { Elite1Id, Elite2Id, SummonedNormalId, SummonedEliteId })
			{
				try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { }
			}
			try { SpellFusion.UnregisterRecipe(RecipeZombieMarket); } catch { }
			foreach (string id in new string[] { SpellSummonNormal, SpellImpMarket, SpellZombieMarket, SpellIgnite })
			{
				try { ZombieSpellRollModule.UnregisterSpellAttachment(id); } catch { }
				try { MagicSpellCatalog.Unregister(id); } catch { }
			}
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellSummonNormal)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellImpMarket)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellZombieMarket)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellIgnite)); } catch { }
			try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sBurnFxRegisteredNs) ? sBurnFxRegisteredNs : BurnFxWorldDrawId); } catch { }
			sBurnFxRegisteredNs = string.Empty;
			try { ModStatusRegistry.UnregisterStatus(BurnStatusId); } catch { }
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
		}

		private static string sBurnFxRegisteredNs = string.Empty;

		private static void RegisterStatuses()
		{
			ModStatusRegistry.RegisterStatus(new ModStatusDefinition
			{
				OwnerId = OwnerId, Id = BurnStatusId, Name = "着火（植物）",
				TargetEntity = ModStatusTarget.Plant,
				DurationTicks = BurnDurationTicks,
				MaxStacks = 1,
				StackMode = ModStatusStackMode.Refresh,
				TickIntervalTicks = BurnTickIntervalTicks,
				DamagePerTickResolver = ctx => GetPlantHealth(ctx.Entity) * BurnHealthPercent,
				TintR = 255, TintG = 130, TintB = 60,
				PersistAcrossSave = true
			});
			try { sBurnFxRegisteredNs = ModWorldRenderOrderApi.Register(BurnFxLocalDrawId, ModWorldRenderLayer.Top, DrawBurnWorldCallback, false); }
			catch (Exception ex) { SpellLogger.Warn("[ignite] burn fx register failed: " + ex.Message); }
		}

		private static void RegisterSpells()
		{
			// 尸界唤生：亡语召唤原版非精英普通僵尸（与僵尸闹市亡语同款直接生成，不套自定义原型），特效模仿墓碑钻出僵尸
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellSummonNormal, Name = "尸界唤生",
				School = SpellSchoolKind.Spirit, SchoolId = "undead",
				Weight = 1f, Power = 1f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx =>
				{
					if (sLastBindingTrigger != SpellBindingTriggers.Death) return;
					ZombieOrigin origin = OriginOf(ctx);
					SummonVanillaAt(ctx, (int)ZombieType.ZOMBIE_NORMAL, origin, false, 0f, ModZombieElitePolicy.MustNotBeElite);
				})
			});

			// 小鬼闹市：每 600 ticks 召唤非精英小鬼僵尸（血量百分比跟随召唤者，墓碑出土），消耗自身 10% 当前血量
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellImpMarket, Name = "小鬼闹市",
				School = SpellSchoolKind.Spirit, SchoolId = "undead",
				Weight = 1f, Power = 1.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new CurrentHealthPercentCost(SummonHealthCostPercent),
				Effect = new ActionEffect(ctx =>
				{
					ZombieOrigin origin = OriginOf(ctx);
					SummonVanillaAt(ctx, (int)ZombieType.ZOMBIE_IMP, origin, true, 1f, ModZombieElitePolicy.MustNotBeElite);
				})
			});

			// 僵尸闹市：尸界唤生+小鬼闹市合成；不显式设置法强，由合成系统按原料推断（1.0 × 1.5 × 2原料倍率1.5 = 2.25）。
			// 效果：亡语触发时必召唤精英怪2（原版普通僵尸基底 + 指定精英2原型，满血、墓碑出土）；
			// 每 600 ticks 定时触发时必召唤非精英的原版普通僵尸（MustNotBeElite，满血、墓碑出土）。
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellZombieMarket, Name = "僵尸闹市",
				School = SpellSchoolKind.Spirit, SchoolId = "undead",
				Weight = 0.2f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new CurrentHealthPercentCost(SummonHealthCostPercent),
				Effect = new ActionEffect(ctx =>
				{
					ZombieOrigin origin = OriginOf(ctx);
					object casterRaw = RawZombieOf(ctx);
					if (IsZombieMarketDeathTrigger(sLastBindingTrigger, casterRaw))
					{
						// 亡语：必召唤精英怪2
						SummonVanillaAt(ctx, (int)ZombieType.ZOMBIE_NORMAL, origin, false, 0f, ZombieMarketEliteOptions);
					}
					else
					{
						// 每 600 ticks 定时：只召唤非精英的原版普通僵尸，绝不精英化
						SummonVanillaAt(ctx, (int)ZombieType.ZOMBIE_NORMAL, origin, false, 0f, ModZombieElitePolicy.MustNotBeElite);
					}
				})
			});

			// 点火：啃咬中的植物着火，最多 3 次（触发条件与上限由绑定条件/MaxCasts 控制）
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellIgnite, Name = "点火",
				School = SpellSchoolKind.Fire, SchoolId = "fire",
				Weight = 1f, Power = 1.2f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx =>
				{
					object raw = RawZombieOf(ctx);
					object plant = GetEatingPlant(raw);
					if (plant == null || ModStatusRegistry.HasStatus(plant, BurnStatusId)) return;
					ModStatusRegistry.ApplyStatus(plant, BurnStatusId, BurnDurationTicks, 1, raw);
				})
			});
		}

		private static void RegisterRecipes()
		{
			SpellFusion.RegisterRecipe(new SpellFusionRecipe
			{
				Id = RecipeZombieMarket,
				OwnerId = OwnerId,
				Materials = new List<string> { SpellSummonNormal, SpellImpMarket },
				ResultSpellId = SpellZombieMarket,
				EnableOnLoadout = true,
				// 同一僵尸同时持有尸界唤生 + 小鬼闹市（精英1 抽中两个材料，或其它 MOD 绑定）时立即合成为僵尸闹市：
				// 合并两材料绑定的触发器（Death | Interval 600t）后绑定产物，移除两个原料绑定。
				EnableOnBinding = true,
				// Restore the product with its registered death and interval callbacks.
				ProductBindingTweaks = opt => opt.PersistId = BindingPersistId(SpellZombieMarket)
			});
		}

		private static void RegisterArchetypes()
		{
			NormalZombieBehaviour normalBehaviour = new NormalZombieBehaviour();
			ModVanillaObjectApi.RegisterZombieBehaviour((int)ZombieType.ZOMBIE_NORMAL, normalBehaviour);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "normal_zombie_summoned", Name = "普通僵尸（召唤）",
				BaseZombieType = (int)ZombieType.ZOMBIE_NORMAL,
				ZombiePoints = 0, ElitePoints = 0, ZombieWeight = 0,
				Behaviour = normalBehaviour
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "normal_zombie_elite1", Name = "普通僵尸精英1",
				BaseZombieType = (int)ZombieType.ZOMBIE_NORMAL,
				ZombiePoints = 0, ElitePoints = 1, ZombieWeight = 1000,
				BonusHealth = Elite1BonusHealth,
				TintR = 206, TintG = 166, TintB = 255, // 淡紫色
				Behaviour = new NormalZombieElite1Behaviour(normalBehaviour)
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "normal_zombie_elite2", Name = "普通僵尸精英2",
				BaseZombieType = (int)ZombieType.ZOMBIE_NORMAL,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 1000,
				TintR = 232, TintG = 118, TintB = 42, // 深橙色
				Behaviour = new NormalZombieElite2Behaviour(normalBehaviour)
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "normal_zombie_elite_summoned", Name = "普通僵尸精英（召唤）",
				BaseZombieType = (int)ZombieType.ZOMBIE_NORMAL,
				ZombiePoints = 0, ElitePoints = 1, ZombieWeight = 0,
				Behaviour = new NormalZombieElite1Behaviour(normalBehaviour)
			}, OwnerId);

			// 全局兜底允许池：无任何关卡/模式规则命中时，两种精英怪在所有关卡均可进入 elite_waves 允许池
			EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id);
		}

		// ===================== 行为类（本体 + 精英继承） =====================

		private sealed class CriticalStunState
		{
			public int RemainingTicks;
			public float FrozenX;
		}

		private class NormalZombieBehaviour : ModZombieBehaviour
		{
			public override void OnSpawn(ModZombieContext theCtx)
			{
				if (theCtx == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				// 读档重建僵尸实例时 OnSpawn 会重新触发，从实体 KV 恢复临界发呆状态
				theCtx.Data = LoadCriticalStun(theCtx);
				theCtx.CustomFloat = GetVelX(theCtx.Zombie);
				CaptureAnimationFoot(theCtx.Board, theCtx.Zombie);
			}

			public override void OnDeath(ModZombieContext theCtx)
			{
				ClearCriticalStun(theCtx);
			}

			public override bool OnTakeDamage(ModZombieContext theCtx, ref int theDamage, ref uint theDamageFlags)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return false;
				CriticalStunState st = theCtx.Data as CriticalStunState;
				if (st != null && st.RemainingTicks > 0) return true; // 锁血为 1/3：发呆期间取消全部伤害
				int max = GetMaxHealth(theCtx.Zombie);
				int hp = GetHealth(theCtx.Zombie);
				int threshold = CriticalThreshold(max);
				if (theDamage > 0 && threshold > 0 && hp > threshold && hp - theDamage <= threshold)
				{
					// 即将跌破 1/3 临界值：截断伤害并锁血为 1/3，不进入原版断头/死亡动画
					EnterCriticalStun(theCtx, threshold);
					return true;
				}
				return false;
			}

			public override void OnUpdate(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				// 每帧记录当前重动画脚底位置：亡语时身体重动画已被移除，仍可用最后存活帧的动画脚底位置召唤。
				if (!theCtx.IsDead && !IsDeadOrDying(theCtx.Zombie)) CaptureAnimationFoot(theCtx.Board, theCtx.Zombie);
				if (theCtx.IsDead || IsDeadOrDying(theCtx.Zombie)) return;
				int max = GetMaxHealth(theCtx.Zombie);
				int threshold = CriticalThreshold(max);
				int hp = GetHealth(theCtx.Zombie);
				CriticalStunState st = theCtx.Data as CriticalStunState;
				if (st == null)
				{
					st = LoadCriticalStun(theCtx);
					if (st != null) theCtx.Data = st;
				}
				if (st == null)
				{
					// 兜底：绕过 OnTakeDamage 的伤害使血量跌破 1/3 时，同样钳回 1/3 并发呆
					if (threshold <= 0 || hp <= 0 || hp > threshold) return;
					EnterCriticalStun(theCtx, threshold);
					st = theCtx.Data as CriticalStunState;
					if (st == null) return;
				}
				// 保持 idle、不啃食、不前进、血量锁定为 1/3
				SetVelX(theCtx.Zombie, 0f);
				Set(sIsEating, theCtx.Zombie, false);
				theCtx.X = st.FrozenX;
				Set(sBodyHealth, theCtx.Zombie, threshold);
				st.RemainingTicks--;
				if (st.RemainingTicks > 0)
				{
					if (st.RemainingTicks == CriticalStunTicks - 1) TryPlayIdle(theCtx.Zombie);
					SaveCriticalStun(theCtx, st);
					return;
				}
				// 3s 后解除锁血，交回原版伤害管线（扣至 0 -> 原版断头/PlayDeathAnim/掉战利品）
				theCtx.Data = null;
				ClearCriticalStun(theCtx);
				Set(sBodyHealth, theCtx.Zombie, threshold);
				bool enteredDeath = false;
				try
				{
					ModZombieDamageApi.Damage(theCtx.Zombie, Math.Max(1, threshold), ModZombieDamageKind.StatusEffect, "magic_edition:critical_death");
					enteredDeath = IsDeadOrDying(theCtx.Zombie);
				}
				catch { }
				if (!enteredDeath)
				{
					Set(sBodyHealth, theCtx.Zombie, 0);
					Invoke(theCtx.Zombie, sPlayDeathAnim, 0U);
					enteredDeath = IsDeadOrDying(theCtx.Zombie);
					if (!enteredDeath) Set(sZombiePhase, theCtx.Zombie, sPhaseDying);
				}
			}

			protected static bool IsStunned(ModZombieContext theCtx)
			{
				CriticalStunState st = theCtx != null ? theCtx.Data as CriticalStunState : null;
				return st != null && st.RemainingTicks > 0;
			}
		}

		private static void EnterCriticalStun(ModZombieContext theCtx, int threshold)
		{
			if (theCtx == null || theCtx.Zombie == null || threshold <= 0) return;
			Set(sBodyHealth, theCtx.Zombie, threshold);
			Invoke(theCtx.Zombie, sStopEating);
			SetVelX(theCtx.Zombie, 0f);
			Set(sIsEating, theCtx.Zombie, false);
			CriticalStunState st = new CriticalStunState { RemainingTicks = CriticalStunTicks, FrozenX = theCtx.X };
			theCtx.Data = st;
			SaveCriticalStun(theCtx, st);
			TryPlayIdle(theCtx.Zombie);
		}

		/// <summary>临界发呆状态经实体 KV（ModSaveApi）随关卡存档保存，按僵尸 ModSaveId 还原。</summary>
		private static void SaveCriticalStun(ModZombieContext theCtx, CriticalStunState st)
		{
			if (theCtx == null || theCtx.Zombie == null || st == null) return;
			string value = st.RemainingTicks.ToString(CultureInfo.InvariantCulture) + ";"
				+ st.FrozenX.ToString("R", CultureInfo.InvariantCulture);
			ModSaveApi.SetEntityData(theCtx.Zombie, CriticalStunSaveKey, value);
		}

		private static CriticalStunState LoadCriticalStun(ModZombieContext theCtx)
		{
			if (theCtx == null || theCtx.Zombie == null) return null;
			string raw = ModSaveApi.GetEntityData(theCtx.Zombie, CriticalStunSaveKey);
			if (string.IsNullOrEmpty(raw)) return null;
			string[] parts = raw.Split(';');
			int ticks;
			float frozenX;
			if (parts.Length != 2
				|| !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) || ticks <= 0
				|| !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out frozenX)) return null;
			return new CriticalStunState { RemainingTicks = ticks, FrozenX = frozenX };
		}

		private static void ClearCriticalStun(ModZombieContext theCtx)
		{
			if (theCtx == null || theCtx.Zombie == null) return;
			ModSaveApi.RemoveEntityData(theCtx.Zombie, CriticalStunSaveKey);
		}

		private sealed class NormalZombieElite1Behaviour : NormalZombieBehaviour
		{
			public NormalZombieElite1Behaviour(ModZombieBehaviour baseBehaviour) { }
			// 法术由 ZombieSpellRollModule 随机抽取并在抽中后按语义动态绑定，OnSpawn 不再固定绑定。
		}

		private sealed class NormalZombieElite2Behaviour : NormalZombieBehaviour
		{
			public NormalZombieElite2Behaviour(ModZombieBehaviour baseBehaviour) { }
			// 法术由 ZombieSpellRollModule 随机抽取并在抽中后按语义动态绑定，OnSpawn 不再固定绑定。

			public override void OnUpdate(ModZombieContext theCtx)
			{
				base.OnUpdate(theCtx);
				if (theCtx == null || IsStunned(theCtx)) return;
				if (!HasArm(theCtx.Zombie))
				{
					float baseSpeed = theCtx.CustomFloat > 0f ? theCtx.CustomFloat : 0.3f;
					SetVelX(theCtx.Zombie, baseSpeed * ArmlessSpeedMultiplier);
					Invoke(theCtx.Zombie, sUpdateAnimSpeed);
				}
			}
		}

		private static bool IgniteCondition(SpellBindingContext ctx)
		{
			object raw = ctx != null && ctx.Bound.IsValid ? FindRawZombie(ctx.Bound, ctx.BoardObject) : null;
			if (raw == null) return false;
			object plant = GetEatingPlant(raw);
			bool eating = IsEating(raw);
			bool burning = plant != null && ModStatusRegistry.HasStatus(plant, BurnStatusId);
			return eating && plant != null && !burning;
		}

		// ===================== 绑定 / 召唤辅助 =====================

		private static string BindingPersistId(string spellId) { return "magic_edition:normal_zombie:" + spellId; }

		/// <summary>
		/// 绑定法术的施法者：即使绑定目标已死亡（亡语触发时 SpellTarget.IsValid=false），Entities 仍返回原始目标，
		/// 供 <see cref="OriginOf"/> 的 RawZombieOf 从死亡僵尸本体读出 mRow/mPosX 计算召唤位置。
		/// 普通 EntityCaster 的 Entities 只产出 IsValid 的目标，目标一死就退化为空，导致 Targeting=None 法术（瞄点被 ValidateLocation 清空后）找不到行列。
		/// </summary>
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

		private static SpellBindingHandle BindSpell(ModZombieContext ctx, string spellId, SpellBindingTriggers triggers,
			int intervalTicks = 0, Func<SpellBindingContext, bool> condition = null, int maxCasts = 0)
		{
			if (ctx == null) return null;
			return BindSpell(ctx.Board, ctx.Zombie, spellId, triggers, intervalTicks, condition, maxCasts);
		}

		private static SpellBindingHandle BindSpell(object board, object zombie, string spellId, SpellBindingTriggers triggers,
			int intervalTicks = 0, Func<SpellBindingContext, bool> condition = null, int maxCasts = 0)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return null;
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def == null) return null;
			SpellTarget target = FindTarget(board, zombie);
			if (!target.IsValid) return null;
			// 行为可能在精英系统/其它 MOD 的事件回调上下文内触发；绑定归属必须固定为魔法版自身，避免按当前上下文误记为其它 MOD 导致持久化工厂冲突。
			using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicNormalZombieContent).Assembly)))
			{
				string persistId = BindingPersistId(spellId);
				SpellBindingOptions opts = new SpellBindingOptions
				{
					Triggers = triggers,
					IntervalTicks = intervalTicks,
					MaxCasts = maxCasts,
					PersistId = persistId,
					ConditionIntervalTicks = 10,
					PersistAcrossSave = true,
					AimFactory = BuildBindingAim,
					CasterFactory = BoundCasterFactory,
					BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
					AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; }
				};
				if (condition != null) opts.Conditions.Add(condition);
				SpellBindings.RegisterPersistFactory(persistId, rc => new SpellBindingOptions
				{
					Triggers = triggers,
					IntervalTicks = intervalTicks,
					MaxCasts = maxCasts,
					PersistId = persistId,
					ConditionIntervalTicks = 10,
					PersistAcrossSave = true,
					AimFactory = BuildBindingAim,
					CasterFactory = BoundCasterFactory,
					BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
					AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; },
					Conditions = condition != null ? new List<Func<SpellBindingContext, bool>> { condition } : new List<Func<SpellBindingContext, bool>>()
				});
				if ((triggers & SpellBindingTriggers.Death) != 0) return SpellBindings.BindOnDeath(board, target, def, opts);
				if ((triggers & SpellBindingTriggers.Interval) != 0) return SpellBindings.BindInterval(board, target, def, Math.Max(1, intervalTicks), opts);
				if ((triggers & SpellBindingTriggers.ConditionPoll) != 0) return SpellBindings.BindWhen(board, target, def, condition, 10, opts);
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

		/// <summary>取 SpellTarget 内部持有的原始僵尸引用（不要求 IsValid；亡语死亡后 IsValid=false 但仍需读取行列）。需要存活性判断的调用方自行检查 IsValid。</summary>
		private static object FindRawZombie(SpellTarget target, object board)
		{
			if (target.Kind == SpellEntityKind.Zombie && target.Zombie.Zombie != null) return target.Zombie.Zombie;
			return null;
		}

		private static object RawZombieOf(SpellContext ctx)
		{
			object board = ctx != null ? ctx.TheBoard : null;
			if (ctx == null || ctx.Cast == null || ctx.Cast.Casters == null) return null;
			for (int i = 0; i < ctx.Cast.Casters.Count; i++)
			{
				SpellCaster c = ctx.Cast.Casters[i];
				if (c == null) continue;
				foreach (SpellTarget t in c.Entities)
				{
					object raw = FindRawZombie(t, board);
					if (raw != null) return raw;
				}
			}
			return null;
		}

		public struct ZombieOrigin
		{
			public int Row;
			public int Col;
			public float Health;
			public int MaxHealth;
			/// <summary>召唤落点（设计像素）：取重动画可见贴图的脚底 Bottom/CenterX（死亡时取最后存活帧缓存），不是实体 mPosX/mPosY。</summary>
			public float FootX;
			public float FootY;
			public bool HasFoot;
			public bool Valid;
		}

		/// <summary>
		/// 绑定瞄点工厂：即使僵尸已死亡（SpellTarget.IsValid=false、caster 退化为 NullCaster），
		/// 也从 Bound 里持有的原始僵尸对象取「动画脚底位置」换算行列；无动画时（无头自检/刚生成）才回退 mRow/mPosX。
		/// </summary>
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
				int row, col;
				float footX, footY;
				if (TryGetAnimationFootDesign(c.BoardObject, raw, out footX, out footY))
				{
					// 行归属用施法者实际所在行：动画为可见贴图包围盒，底部含透明留白，在泳池/自定义行高下用 bottom 反查行会掉到下一行；
					// 水平列/落点仍由动画脚底 X 决定（脚底真实位置，而非 mPosX 实体锚点）。
					row = Get(sRow, raw, -1);
					col = ModNativeWorldApi.DesignPixelToGridX(c.BoardObject, footX, footY);
				}
				else
				{
					row = Get(sRow, raw, -1);
					float x = Get(sPosX, raw, 0f);
					col = ModNativeWorldApi.DesignPixelToGridX(c.BoardObject, x, 0f);
				}
				if (row < 0) row = 0;
				if (row >= rows) row = rows - 1;
				if (col < 0) col = 0;
				if (col >= cols) col = cols - 1;
				return SpellAimPoint.FromCell(row, col, 0f, 0f);
			}
			catch { return SpellAimPoint.None; }
		}

		/// <summary>
		/// 僵尸闹市本次施法是否走亡语分支：触发器严格按本次绑定的来源判定（Death 才是亡语；Interval 即使施法者正处于死亡动画中也绝不误判成亡语）。
		/// 仅非绑定直接施法（Trigger=None）时才按施法者存活状态兜底。
		/// </summary>
		internal static bool IsZombieMarketDeathTrigger(SpellBindingTriggers trigger, object casterRaw)
		{
			if (trigger != SpellBindingTriggers.None) return trigger == SpellBindingTriggers.Death;
			return casterRaw == null || IsDeadOrDying(casterRaw) || GetHealth(casterRaw) <= 0;
		}

		public static ZombieOrigin OriginOf(SpellContext ctx)
		{
			ZombieOrigin o = new ZombieOrigin { Row = -1, Col = -1 };
			// 注意 SpellAimPoint.None 的 Row/Col 默认是 0 而非 -1：只有 Aim.Valid 时才采用瞄点行列，避免误落到 (0,0)=1行1列。
			if (ctx != null && ctx.Cast != null && ctx.Cast.Aim.Valid)
			{
				if (ctx.Cast.Aim.Row >= 0) o.Row = ctx.Cast.Aim.Row;
				if (ctx.Cast.Aim.Col >= 0) o.Col = ctx.Cast.Aim.Col;
			}
			object raw = RawZombieOf(ctx);
			if (raw != null)
			{
				try
				{
					o.Health = GetHealth(raw);
					o.MaxHealth = GetMaxHealth(raw);
					object board = ctx.TheBoard;
					float footX, footY;
					if (TryGetAnimationFootDesign(board, raw, out footX, out footY))
					{
						// 新口径：召唤落点只取动画脚底位置（Bottom/CenterX），由该设计坐标决定行列，不读 mPosX/mPosY/mRow。
						o.FootX = footX; o.FootY = footY; o.HasFoot = true;
						int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(board));
						// 行号取施法者所属行（不可用含透明留白的动画包围盒底部反查行，否则泳池/多行地图会偏到下一行）；
						// 列与水平落点由动画脚底 X 决定。
						int r = Get(sRow, raw, o.Row);
						int c = ModNativeWorldApi.DesignPixelToGridX(board, footX, footY);
						if (r < 0) r = 0;
						if (c < 0)
						{
							// 脚在草坪左侧外落第 0 列；在右侧草坪外（如僵尸行进右边缘）落最右列，而不是掉到第 0 列。
							c = footX >= ModNativeWorldApi.GridToDesignX(board, cols - 1, r) ? cols - 1 : 0;
						}
						if (c >= cols) c = cols - 1;
						o.Row = r; o.Col = c;
					}
					else
					{
						// 无重动画环境（无头自检/极少数刚生成的占位僵尸）才回退实体坐标，保证不会丢到 (0,0)。
						int r = Get(sRow, raw, o.Row);
						float x = Get(sPosX, raw, 0f);
						if (r >= 0) o.Row = r;
						int c = ModNativeWorldApi.DesignPixelToGridX(board, x, 0f);
						if (c < 0)
						{
							int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(board));
							c = x >= ModNativeWorldApi.GridToDesignX(board, cols - 1, 0) ? cols - 1 : 0;
						}
						o.Col = c;
					}
				}
				catch { }
			}
			if (o.Row < 0 || o.Col < 0)
			{
				// 既无存活 caster 可取行列，又无有效瞄点：判定 origin 无效，调用方取消召唤，绝不兜底到 (0,0)。
				o.Valid = false;
				return o;
			}
			o.Valid = true;
			return o;
		}

		/// <summary>召唤僵尸原型：按目标格位生成，设定血量后统一走原版墓碑/地面出土动画（RiseFromGrave）。</summary>
		public static object SummonAt(SpellContext ctx, string archetypeId, ZombieOrigin origin, bool followHealthPercent, float percent,
			ModZombieElitePolicy elitePolicy = ModZombieElitePolicy.MayBeElite)
		{
			if (ctx == null || ctx.TheBoard == null || !origin.Valid) return null;
			int arch = ModContentRegistry.GetZombieArchetypeId(archetypeId);
			if (arch <= 0) return null;
			return SummonResolved(ctx, origin, followHealthPercent, percent, delegate(int row, int px)
			{
				return ModContentRegistry.SpawnZombieAt(ctx.TheBoard, row, px, arch, elitePolicy);
			});
		}

		/// <summary>直接召唤原版僵尸（不套自定义原型），可指定必为精英/可能精英/必为非精英策略。</summary>
		public static object SummonVanillaAt(SpellContext ctx, int zombieType, ZombieOrigin origin, bool followHealthPercent, float percent,
			ModZombieElitePolicy elitePolicy = ModZombieElitePolicy.MayBeElite)
		{
			if (ctx == null || ctx.TheBoard == null || !origin.Valid) return null;
			if (zombieType < (int)ZombieType.ZOMBIE_NORMAL || zombieType >= (int)ZombieType.NUM_ZOMBIE_TYPES) return null;
			object summoned = SummonResolved(ctx, origin, followHealthPercent, percent, delegate(int row, int px)
			{
				return ModContentRegistry.SpawnVanillaZombieAt(ctx.TheBoard, row, px, zombieType, elitePolicy);
			});
			if (summoned != null && zombieType == (int)ZombieType.ZOMBIE_IMP) PrepareSummonedImpAnimation(summoned, ctx.TheBoard, origin.Row);
			return summoned;
		}

		/// <summary>直接召唤原版僵尸并使用扩展召唤选项（自定义精英库/权重/精英概率），命中精英时宿主在广播事件前套用原型。</summary>
		public static object SummonVanillaAt(SpellContext ctx, int zombieType, ZombieOrigin origin, bool followHealthPercent, float percent,
			ModVanillaZombieSpawnOptions options)
		{
			if (ctx == null || ctx.TheBoard == null || !origin.Valid || options == null) return null;
			if (zombieType < (int)ZombieType.ZOMBIE_NORMAL || zombieType >= (int)ZombieType.NUM_ZOMBIE_TYPES) return null;
			object summoned = SummonResolved(ctx, origin, followHealthPercent, percent, delegate(int row, int px)
			{
				return ModContentRegistry.SpawnVanillaZombieAt(ctx.TheBoard, row, px, zombieType, options);
			});
			if (summoned != null && zombieType == (int)ZombieType.ZOMBIE_IMP) PrepareSummonedImpAnimation(summoned, ctx.TheBoard, origin.Row);
			return summoned;
		}

		private static object SummonResolved(SpellContext ctx, ZombieOrigin origin, bool followHealthPercent, float percent, Func<int, int, object> spawn)
		{
			int rows = Math.Max(1, ModNativeWorldApi.GetGridRows(ctx.TheBoard));
			int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(ctx.TheBoard));
			int row = Math.Max(0, Math.Min(rows - 1, origin.Row >= 0 ? origin.Row : 0));
			int col = Math.Max(0, Math.Min(cols - 1, origin.Col >= 0 ? origin.Col : 0));
			// 召唤落点：优先直接用动画脚底的设计像素坐标（而不是实体 mPosX 对应的格位左缘）。
			int px = origin.HasFoot ? (int)Math.Round(origin.FootX) : ModNativeWorldApi.GridToDesignX(ctx.TheBoard, col, row);
			object z = spawn != null ? spawn(row, px) : null;
			if (z == null) return null;
			if (followHealthPercent && percent > 0f && origin.MaxHealth > 0)
			{
				int max = Math.Max(1, (int)Math.Round(origin.MaxHealth * percent));
				int hp = Math.Max(1, Math.Min(max, (int)Math.Round(origin.Health * percent)));
				SetHealth(z, hp, max);
			}
			TryRiseFromGrave(z, col, row);
			// 原版 RiseFromGrave 会把 mPosX 重置为格位左缘-25；若召唤源有动画脚底落点，再按新僵尸自身重动画脚底校准锚点，
			// 使其双脚正好落在源僵尸动画脚底的设计坐标（同一 X），而不是停在实体格位坐标。
			if (origin.HasFoot) AlignSummonedFootX(z, ctx.TheBoard, origin.FootX);
			return z;
		}

		/// <summary>把刚召唤的僵尸水平平移到其重动画脚底 CenterX 与目标脚底设计 X 对齐（按新僵尸自身动画包围盒测量偏移）。</summary>
		private static void AlignSummonedFootX(object zombie, object board, float targetFootDesignX)
		{
			if (zombie == null || board == null) return;
			float curFootX, curFootY;
			if (!TryGetCurrentAnimationFootDesign(board, zombie, out curFootX, out curFootY)) return;
			float delta = targetFootDesignX - curFootX;
			if (float.IsNaN(delta) || float.IsInfinity(delta)) return;
			float newPosX = Get(sPosX, zombie, 0f) + delta;
			newPosX = Math.Max(-200f, Math.Min(1200f, newPosX));
			Set(sPosX, zombie, newPosX);
			Set(sPixelX, zombie, (int)newPosX);
		}

		/// <summary>调用原版 Zombie.RiseFromGrave 并验证已进入 PHASE_RISING_FROM_GRAVE（返回 true）。</summary>
		public static bool TryRiseFromGrave(object zombie, int col, int row)
		{
			if (zombie == null || sRiseFromGrave == null) return false;
			try { if (!Equals(Get<object>(sZombiePhase, zombie, null), sPhaseNormal)) Set(sZombiePhase, zombie, sPhaseNormal); } catch { }
			Invoke(zombie, sRiseFromGrave, col, row);
			return IsRisingFromGrave(zombie);
		}

		public static bool IsRisingFromGrave(object zombie)
		{
			if (zombie == null) return false;
			return Equals(Get<object>(sZombiePhase, zombie, null), sPhaseRisingFromGrave);
		}

		public static int GetRiseRemainingTicks(object zombie)
		{
			return Get(sPhaseCounter, zombie, 0);
		}

		// ===================== 植物着火特效（纯内容侧世界绘制） =====================

		/// <summary>单个着火植物的位置/尺寸描述（逻辑虚拟屏 800x480 坐标），供绘制与无头自检复用。</summary>
		public sealed class BurnPlantFxView
		{
			public object Plant;
			public int Row;
			public float CenterX;
			public float BaseY;
			public float FlameWidth;
			public float FlameHeight;
			public int RemainingTicks;
		}

		/// <summary>收集当前棋盘所有带「着火」状态的存活植物的特效锚点（不执行绘制调用，可在无头自检中直接断言）。</summary>
		public static List<BurnPlantFxView> GetBurningPlantFx(object board)
		{
			List<BurnPlantFxView> result = new List<BurnPlantFxView>();
			if (board == null) return result;
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return result; }
			float s = 0.8f;
			try { float sc = ModNativeWorldApi.DesignPixelScale; if (sc > 0f) s = sc; } catch { }

			foreach (ModPlantView pv in plants)
			{
				object raw = pv.Plant;
				if (raw == null || !ModStatusRegistry.HasStatus(raw, BurnStatusId)) continue;
				ModVisualBounds b = default(ModVisualBounds);
				try { b = ModVisualBoundsApi.GetEntityBounds(board, raw); } catch { }
				float cx, by, w, h;
				if (b.IsValid && b.Width >= 4f && b.Height >= 4f)
				{
					cx = b.CenterX;
					by = b.Bottom - b.Height * 0.12f;
					w = Math.Max(16f, Math.Min(46f, b.Width * 0.72f));
					h = Math.Max(24f, Math.Min(62f, b.Height * 0.78f));
				}
				else
				{
					float px = 0f, py = 0f;
					try
					{
						FieldInfo mx = raw.GetType().GetField("mX", BindingFlags.Public | BindingFlags.Instance);
						FieldInfo my = raw.GetType().GetField("mY", BindingFlags.Public | BindingFlags.Instance);
						if (mx != null) px = Convert.ToSingle(mx.GetValue(raw));
						if (my != null) py = Convert.ToSingle(my.GetValue(raw));
					}
					catch { }
					cx = ModNativeWorldApi.DesignToScreenX(board, px + 25f * s);
					by = ModNativeWorldApi.DesignToScreenY(board, py + 45f * s);
					w = 28f * s;
					h = 44f * s;
				}
				result.Add(new BurnPlantFxView
				{
					Plant = raw, Row = pv.Row, CenterX = cx, BaseY = by,
					FlameWidth = w, FlameHeight = h,
					RemainingTicks = ModStatusRegistry.GetStatusRemainingTicks(raw, BurnStatusId)
				});
			}
			return result;
		}

		/// <summary>火苗多边形（7 顶点泪滴形：底部宽、顶部尖且随时间左右摆动），返回 [x0,y0, ...] 顶点序列。</summary>
		public static int[] BuildFlameTonguePolygon(int baseX, int baseY, float width, float height, float sway)
		{
			int hw = Math.Max(2, (int)Math.Round(width * 0.5f));
			int h = Math.Max(6, (int)Math.Round(height));
			int tipX = baseX + (int)Math.Round(sway);
			return new int[]
			{
				baseX - hw, baseY,
				baseX - hw - 1, baseY - h * 2 / 5,
				baseX - hw * 2 / 3, baseY - h * 7 / 10,
				tipX, baseY - h,
				baseX + hw * 2 / 3, baseY - h * 65 / 100,
				baseX + hw + 1, baseY - h * 2 / 5,
				baseX + hw, baseY
			};
		}

		private static void DrawBurnWorldCallback(ModDrawContext dc)
		{
			try
			{
				object board = dc != null && dc.Board != null ? dc.Board : ModSceneQuery.CurrentBoard();
				if (board == null) return;
				int tick = SpellSystem.GetCurrentTick(board);
				List<BurnPlantFxView> list = GetBurningPlantFx(board);
				if (list.Count == 0) return;
				foreach (BurnPlantFxView fx in list) DrawBurnFlame(fx, tick);
			}
			catch (Exception ex) { SpellLogger.Warn("[ignite] burn fx draw exception: " + ex.Message); }
		}

		private static void DrawBurnFlame(BurnPlantFxView fx, int tick)
		{
			int cx = (int)Math.Round(fx.CenterX), by = (int)Math.Round(fx.BaseY);
			int seed = RuntimeHelpers.GetHashCode(fx.Plant);
			// 底部暖光晕（半透明外圈 + 内圈）
			int glowR = Math.Max(10, (int)Math.Round(fx.FlameWidth * 0.85f));
			ModUIPaint.Circle(cx, by - glowR / 3, glowR, new SexyColor(255, 90, 20, 36));
			ModUIPaint.Circle(cx, by - glowR / 4, glowR * 2 / 3, new SexyColor(255, 150, 35, 52));

			// 三簇火苗（左/中/右），各自外焰橙红、中焰亮橙、内焰金黄
			for (int t = -1; t <= 1; t++)
			{
				float phase = (tick * 0.22f) + seed * 0.37f + t * 1.9f;
				float sway = (float)Math.Sin(phase) * (t == 0 ? 4.5f : 3.2f);
				float flicker = 0.88f + 0.22f * (float)Math.Sin(phase * 1.7f + 0.6f);
				int offsetX = (int)Math.Round(t * fx.FlameWidth * 0.28f);
				float w = fx.FlameWidth * (t == 0 ? 0.62f : 0.46f);
				float h = fx.FlameHeight * (t == 0 ? 1f : 0.76f) * flicker;

				ModUIPolygon.Fill(BuildFlameTonguePolygon(cx + offsetX, by, w, h, sway), new SexyColor(232, 62, 18, 225));
				ModUIPolygon.Fill(BuildFlameTonguePolygon(cx + offsetX, by - 1, w * 0.68f, h * 0.74f, sway * 0.8f), new SexyColor(255, 146, 32, 235));
				ModUIPolygon.Fill(BuildFlameTonguePolygon(cx + offsetX, by - 2, w * 0.38f, h * 0.46f, sway * 0.5f), new SexyColor(255, 230, 110, 245));
			}

			// 上飘火星（每 40 ticks 一个上升循环，向上偏移并淡出）
			for (int e = 0; e < 4; e++)
			{
				int cycle = ((tick + (e * 11 + seed % 7)) % 40 + 40) % 40;
				float p = cycle / 40f; // 0..1
				float ex = fx.CenterX + (float)Math.Sin(cycle * 0.25f + e * 2.1f) * (fx.FlameWidth * 0.45f) + (e - 1.5f) * 4f;
				float ey = fx.BaseY - fx.FlameHeight * 0.35f - p * (fx.FlameHeight * 1.05f);
				byte alpha = (byte)Math.Max(0, (int)Math.Round(230 * (1f - p)));
				if (alpha > 20) ModUIPaint.Circle((int)Math.Round(ex), (int)Math.Round(ey), p < 0.5f ? 2 : 1, new SexyColor(255, 195, 70, alpha));
			}
		}

		private static void TryPlayIdle(object zombie)
		{
			if (sPlayZombieReanim == null || zombie == null) return;
			try
			{
				Type ids = typeof(ModZombieContext).Assembly.GetType("Lawn.GlobalMembersReanimIds");
				FieldInfo f = ids != null ? ids.GetField("ReanimTrackId_anim_idle", BindingFlags.Public | BindingFlags.Static) : null;
				if (f == null) return;
				object[] args = new object[] { f.GetValue(null), ReanimLoopType.REANIM_LOOP, (byte)0, 8f };
				sPlayZombieReanim.Invoke(zombie, args);
			}
			catch { }
		}

		/// <summary>消耗施法者当前血量的百分比（至少保留 1 血；失败自动退款），对应文档「自身10%当前血量」。</summary>
		public sealed class CurrentHealthPercentCost : SpellCost
		{
			public readonly float Percent;
			public CurrentHealthPercentCost(float percent) { Percent = Math.Max(0f, Math.Min(0.95f, percent)); }

			private static SpellTarget Caster(SpellCast cast)
			{
				if (cast == null || cast.Casters == null) return default(SpellTarget);
				foreach (SpellCaster c in cast.Casters)
				{
					if (c == null) continue;
					foreach (SpellTarget t in c.Entities) if (t.IsValid && t.CanDamage) return t;
				}
				return default(SpellTarget);
			}

			private int Cost(SpellCast cast, SpellTarget t) { return (int)Math.Ceiling(Math.Max(0, t.Health) * Percent); }

			public override bool CanAfford(object theBoard, SpellCast theCast)
			{
				SpellTarget t = Caster(theCast);
				// 亡语触发时施法者已死亡（或 Bound 已失效），不再因 10% 当前血量付不起而阻断亡语召唤
				if (!t.IsValid || !t.CanDamage || t.Health <= 0) return true;
				int cost = Cost(theCast, t);
				return cost <= 0 || t.Health > cost;
			}

			public override bool TryPay(object theBoard, SpellCast theCast)
			{
				if (!CanAfford(theBoard, theCast)) return false;
				SpellTarget t = Caster(theCast);
				if (!t.IsValid || !t.CanDamage || t.Health <= 0)
				{
					theCast.Variables["cost.health.paid"] = 0;
					return true;
				}
				int cost = Cost(theCast, t);
				if (cost <= 0) return true;
				int before = t.Health;
				t.Damage(cost, this);
				theCast.Variables["cost.health.paid"] = Math.Max(0, before - t.Health);
				return true;
			}

			public override void Refund(object theBoard, SpellCast theCast)
			{
				if (theCast == null) return;
				object v;
				if (!theCast.Variables.TryGetValue("cost.health.paid", out v) || !(v is int)) return;
				int paid = (int)v;
				if (paid <= 0) return;
				SpellTarget t = Caster(theCast);
				if (t.IsValid) t.Heal(paid);
				theCast.Variables["cost.health.paid"] = 0;
			}
		}
	}
}
