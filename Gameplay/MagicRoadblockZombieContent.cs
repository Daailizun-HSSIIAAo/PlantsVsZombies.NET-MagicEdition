// ============================================================================
// 内容侧：设计文档「路障僵尸」组（本体 + 精英怪1/2/3）特性与关联法术
//
// 依据《植物大战僵尸改版设计文档.xlsx》「僵尸」A12:E15 与「法术汇总」A8:J12：
//   本体：速度为常规的 2 倍，无基础法术。
//   精英怪1：点数1，权重1000，淡灰色，1.5 倍速；法术池 = 风行、呼风。
//   精英怪2：点数2（用户改），权重500，亮白色，3 倍速；法术池 = 穿梭。
//   精英怪3：点数3（用户改），权重50，几乎透明（低不透明度），8 倍速；血量本体 540、帽子 740；法术池 = 吹飞。
// 用户确认口径：
//   - 法术全部进入随机抽取池，无固定绑定；三只路障精英默认全关卡出怪。
//   - 风行：3×3 圆（按格子尺寸归一 + 碰撞箱）+ 不包含自身，x = 2^(1 - t/3000)，t 为施法路障怪入场 ticks；
//     多只风行重叠只取最高倍率不叠乘；受影响僵尸显示风环特效。
//   - 呼风：每 5s 吹出风，使施法者同行、前方 1 格宽区域内的其他僵尸前进 1 格，最多 3 次。
//   - 呼风速行：风行 + 呼风 合成；每 3s 3×3 内所有僵尸（含自身）前进 1 格并共享本次速度倍率
//     （第1次 3×、第2次 2×、第3次 1.5×，各持续 3s），第 3 次施法后自身直接死亡（无视防具与锁血、不触发亡语）。
//   - 吹飞：啃咬时触发，吹飞被啃植物所在格及其上下各 1 格（同列最多 3 株），不触发植物死亡亡语；
//     之后自身速率乘以 1/4，法术失效（最多 1 次）。
//   - 穿梭：碰到植物时直接越过，每次越过后 3s 冷却；速率乘以 0.8，保底不低于原速（1×）。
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
	public static class MagicRoadblockZombieContent
	{
		public const string OwnerId = "magic_edition";

		public const string Elite1Id = "magic_edition:roadblock_zombie_elite1";
		public const string Elite2Id = "magic_edition:roadblock_zombie_elite2";
		public const string Elite3Id = "magic_edition:roadblock_zombie_elite3";

		public const string SpellFengxing = "magic_edition:fengxing";
		public const string SpellHufeng = "magic_edition:hufeng";
		public const string SpellHufengSuXing = "magic_edition:hufeng_suxing";
		public const string SpellChuifei = "magic_edition:chuifei";
		public const string SpellChuansuo = "magic_edition:chuansuo";
		public const string RecipeHufengSuXing = "magic_edition:fusion_hufeng_suxing";

		public const string SpeedStatusId = "magic_edition:roadblock_wind_speed";
		public const string ChuifeiSlowStatusId = "magic_edition:roadblock_chuifei_slow";
		public const string WindFxLocalDrawId = "roadblock_wind_fx";

		// 宿主逻辑频率 TodLibConstants.TICKS_PER_SECOND = 100（1s = 100 ticks）
		public const int TicksPerSecond = 100;
		public const int FengxingAuraIntervalTicks = 20; // 0.2s 刷新一次光环（连续光环）
		public const int FengxingAuraWindowTicks = 30; // 光环贡献有效期
		public const int WindDecayTicks = 3000; // x = 2^(1 - t/3000)
		public const int HufengIntervalTicks = 500; // 每 5s
		public const int HufengMaxCasts = 3;
		public const int HufengSuXingIntervalTicks = 300; // 每 3s
		public const int HufengSuXingMaxCasts = 3;
		public const int HufengSuXingBuffTicks = 300; // 加速持续 3s
		public const int ChuifeiMaxCasts = 1;
		public const int ChuansuoCooldownTicks = 300; // 3s 冷却
		public const int ChuifeiSlowDurationTicks = 1000000;
		public const float ChuifeiSlowMultiplier = 0.25f; // 吹飞后自身速率乘以 1/4
		public const float ChuansuoStepMultiplier = 0.8f; // 穿梭后速率乘以 0.8
		public const float ChuansuoLandingMarginCells = 0.125f; // 落点只越过植物格左边界1/8格，刚好进入左侧相邻格
		public const float BaseRoadblockSpeedMultiplier = 2f; // 本体速度为常规的 2 倍
		public const float CircleRadiusCells = 1.5f; // 3x3 圆半径（以施法者所在格尺寸归一）
		public const float DefaultCellWidth = 80f;
		public const float DefaultCellHeight = 100f;
		public const float MoveClampMinDesignX = -160f;
		public const float HufengMowerStopCells = 2f; // 呼风/呼风速行：施法者距同行小推车 ≤2 格时不再释放

		public const int Elite1TintR = 200, Elite1TintG = 200, Elite1TintB = 200, Elite1TintA = 255; // 淡灰色
		public const int Elite2TintR = 255, Elite2TintG = 255, Elite2TintB = 255, Elite2TintA = 255; // 亮白色（原版贴图已达最亮，无法加亮：不着色即满亮度）
		public const int Elite3TintR = 255, Elite3TintG = 255, Elite3TintB = 255, Elite3TintA = 40; // 几乎透明
		public const int Elite1SpeedScalePct = 150;
		public const int Elite2SpeedScalePct = 300;
		public const int Elite3SpeedScalePct = 800;
		public const int Elite3BodyHealth = 540;
		public const int Elite3HelmHealth = 740;
		public const int Elite1HelmHealth = 370;
		public const int Elite2HelmHealth = 370;

		private const string BaseSpeedSaveKey = "magic_edition:roadblock.base_speed.v1";
		private const string ChuifeiUsedSaveKey = "magic_edition:roadblock.chuifei_used.v1";
		private const string ShuttleFactorSaveKey = "magic_edition:roadblock.shuttle_factor.v1";
		private const string SuXingCastsSaveKey = "magic_edition:roadblock.hufeng_suxing_casts.v1";

		[ThreadStatic] private static SpellBindingTriggers sLastBindingTrigger;

		private static readonly Type sZombieT = typeof(ModZombieContext).Assembly.GetType("Lawn.Zombie");
		private static readonly Type sPlantT = typeof(ModPlantView).Assembly.GetType("Lawn.Plant");
		private static readonly FieldInfo sIsEating = Field("mIsEating");
		private static readonly FieldInfo sVelX = Field("mVelX");
		private static readonly FieldInfo sBodyHealth = Field("mBodyHealth");
		private static readonly FieldInfo sTargetPlant = Field("mTargetPlantID");
		private static readonly FieldInfo sRow = Field("mRow");
		private static readonly FieldInfo sPosX = Field("mPosX");
		private static readonly FieldInfo sPosY = Field("mPosY");
		private static readonly FieldInfo sPixelX = Field("mX");
		private static readonly FieldInfo sZombieDead = Field("mDead");
		private static readonly FieldInfo sBoardApp = Field("mApp");
		private static readonly FieldInfo sGameScene = Field("mGameScene");
		private static readonly FieldInfo sPlantDead = sPlantT != null ? sPlantT.GetField("mDead", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantHealth = sPlantT != null ? sPlantT.GetField("mPlantHealth", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantRow = sPlantT != null ? sPlantT.GetField("mRow", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly FieldInfo sPlantCol = sPlantT != null ? sPlantT.GetField("mPlantCol", BindingFlags.Public | BindingFlags.Instance) : null;
		private static readonly MethodInfo sIsDeadOrDying = sZombieT != null
			? sZombieT.GetMethod("IsDeadOrDying", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sUpdateAnimSpeed = sZombieT != null
			? sZombieT.GetMethod("UpdateAnimSpeed", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sStopEating = sZombieT != null
			? sZombieT.GetMethod("StopEating", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sGetZombieAttackRect = sZombieT != null
			? sZombieT.GetMethod("GetZombieAttackRect", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sCheckForBoardEdge = sZombieT != null
			? sZombieT.GetMethod("CheckForBoardEdge", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)
			: null;
		private static readonly MethodInfo sDieNoLoot = sZombieT != null
			? sZombieT.GetMethod("DieNoLoot", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(bool) }, null)
			: null;
		private static readonly Type sZombieAttackType = sZombieT != null ? sZombieT.GetNestedType("ZombieAttackType", BindingFlags.Public | BindingFlags.NonPublic) : null;
		private static readonly MethodInfo sFindPlantTarget = sZombieT != null && sZombieAttackType != null
			? sZombieT.GetMethod("FindPlantTarget", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { sZombieAttackType }, null)
			: null;
		private static readonly object sAttackTypeChew = sZombieAttackType != null ? Enum.Parse(sZombieAttackType, "ATTACKTYPE_CHEW") : null;

		private static FieldInfo Field(string name)
		{
			return sZombieT != null ? sZombieT.GetField(name, BindingFlags.Public | BindingFlags.Instance) : null;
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

		// ===================== 基础读取辅助 =====================

		public static bool IsEating(object zombie) { return Get(sIsEating, zombie, false); }
		public static float GetVelX(object zombie) { return Get(sVelX, zombie, 0f); }
		public static void SetVelX(object zombie, float v) { Set(sVelX, zombie, v); }
		public static int GetHealth(object zombie) { return Get(sBodyHealth, zombie, 0); }
		public static bool IsDead(object zombie) { return zombie == null || Get(sZombieDead, zombie, false); }

		public static bool IsDeadOrDying(object zombie)
		{
			if (zombie == null) return true;
			object r = Invoke(zombie, sIsDeadOrDying);
			return r is bool ? (bool)r : IsDead(zombie);
		}

		/// <summary>取僵尸当前正在啃咬的植物（优先 mTargetPlantID，空时走原版 FindPlantTarget(ATTACKTYPE_CHEW)）。</summary>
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

		private static bool IsPlantDead(object plant)
		{
			if (plant == null) return true;
			return Get(sPlantDead, plant, false);
		}

		private static int GetPlantHealth(object plant)
		{
			return plant != null ? Get(sPlantHealth, plant, 0) : 0;
		}

		private static string GetEntityString(object entity, string key)
		{
			try { return ModSaveApi.GetEntityData(entity, key); }
			catch { return null; }
		}

		private static void SetEntityString(object entity, string key, string value)
		{
			try { ModSaveApi.SetEntityData(entity, key, value); } catch { }
		}

		private static float ParseFloat(string s, float fallback)
		{
			float v;
			if (!string.IsNullOrEmpty(s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v)) return v;
			return fallback;
		}

		private static int ParseInt(string s, int fallback)
		{
			int v;
			if (!string.IsNullOrEmpty(s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
			return fallback;
		}

		// ===================== 运行时状态（加速/共享倍率/穿梭因子） =====================

		private sealed class ObjectRefComparer : IEqualityComparer<object>
		{
			public static readonly ObjectRefComparer Instance = new ObjectRefComparer();
			public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
			public int GetHashCode(object obj) { return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj); }
		}

		private sealed class WindContribution
		{
			public float Multiplier;
			public int ExpireTick;
		}

		private sealed class RoadblockRuntime
		{
			public object Board;
			public int EntityId = -1;
			public int EnterTick;
			public bool EnterTickKnown;
			public readonly Dictionary<object, WindContribution> Wind = new Dictionary<object, WindContribution>(ObjectRefComparer.Instance);
			public float SharedMultiplier;
			public int SharedExpireTick;
			public float ShuttleFactor = 1f;
			public bool ShuttleLoaded;
			public int ShuttleNextTick;
			public int SuXingCasts;
			public bool SuXingLoaded;

			public void ResetFor(object board, int entityId)
			{
				Board = board; EntityId = entityId;
				EnterTick = 0; EnterTickKnown = false;
				Wind.Clear();
				SharedMultiplier = 0f; SharedExpireTick = 0;
				ShuttleFactor = 1f; ShuttleLoaded = false;
				ShuttleNextTick = 0;
				SuXingCasts = 0; SuXingLoaded = false;
			}
		}

		private static readonly ConditionalWeakTable<object, RoadblockRuntime> sRuntime = new ConditionalWeakTable<object, RoadblockRuntime>();

		private static RoadblockRuntime GetRt(object zombie, object board)
		{
			if (zombie == null) return null;
			int id = -1;
			try { id = ModSaveApi.GetEntitySaveId(zombie); } catch { id = -1; }
			RoadblockRuntime rt = sRuntime.GetOrCreateValue(zombie);
			if (rt == null) return null;
			if (rt.Board == null && board != null)
			{
				rt.ResetFor(board, id);
				return rt;
			}
			if (rt.Board != null && (!ReferenceEquals(rt.Board, board) || rt.EntityId != id))
			{
				// 对象池复用（ModSaveId 变化 = 同一 Zombie 实例换了一只新僵尸）或棋盘切换：清空旧实例残留。
				rt.ResetFor(board, id);
				return rt;
			}
			if (rt.Board == null && rt.EntityId != id) rt.EntityId = id;
			return rt;
		}

		private static void EnsureLoaded(object zombie, RoadblockRuntime rt)
		{
			if (rt == null || zombie == null) return;
			if (!rt.ShuttleLoaded)
			{
				rt.ShuttleLoaded = true;
				float f = ParseFloat(GetEntityString(zombie, ShuttleFactorSaveKey), 1f);
				rt.ShuttleFactor = f > 0.05f && f <= 1f ? f : (f > 1f ? 1f : (f <= 0.05f && f > 0f ? 0.05f : 1f));
			}
			if (!rt.SuXingLoaded)
			{
				rt.SuXingLoaded = true;
				rt.SuXingCasts = Math.Max(0, ParseInt(GetEntityString(zombie, SuXingCastsSaveKey), 0));
			}
		}

		/// <summary>风行倍率公式：x = 2^(1 - t/3000)，t 为施法者入场 ticks；t≥3000 时 x≤1（不再加速）。</summary>
		public static float ComputeWindMultiplier(int ageTicks)
		{
			double t = Math.Max(0, ageTicks);
			double x = Math.Pow(2.0, 1.0 - t / WindDecayTicks);
			if (double.IsNaN(x) || double.IsInfinity(x)) return 1f;
			return (float)x;
		}

		private static float ComputeActiveBuff(RoadblockRuntime rt, int now)
		{
			float best = 0f;
			if (rt == null) return 0f;
			if (rt.Wind.Count > 0)
			{
				List<object> expired = null;
				foreach (KeyValuePair<object, WindContribution> kv in rt.Wind)
				{
					if (kv.Value == null || kv.Value.ExpireTick <= now)
					{
						if (expired == null) expired = new List<object>();
						expired.Add(kv.Key);
						continue;
					}
					if (kv.Value.Multiplier > best) best = kv.Value.Multiplier;
				}
				if (expired != null) for (int i = 0; i < expired.Count; i++) rt.Wind.Remove(expired[i]);
			}
			if (rt.SharedExpireTick > now && rt.SharedMultiplier > best) best = rt.SharedMultiplier;
			return best;
		}

		private static float ResolveSpeedStatus(ModStatusContext ctx)
		{
			if (ctx == null || ctx.Entity == null) return 1f;
			return EvaluateSpeedFactor(ctx.Board, ctx.Entity);
		}

		/// <summary>当前状态倍率：max(风行光环, 呼啸共享加速) × 穿梭累计因子，结果保底 1×（不低于原速）。多只风行取最高不叠乘。</summary>
		internal static float EvaluateSpeedFactor(object board, object zombie)
		{
			if (zombie == null) return 1f;
			RoadblockRuntime rt;
			if (!sRuntime.TryGetValue(zombie, out rt) || rt == null) return 1f;
			if (board != null && rt.Board != null && !ReferenceEquals(rt.Board, board)) return 1f;
			int now = board != null ? SpellSystem.GetCurrentTick(board) : 0;
			float buff = ComputeActiveBuff(rt, now);
			if (buff < 1f) buff = 1f;
			float eff = buff * rt.ShuttleFactor;
			if (eff < 1f) eff = 1f; // 速率乘以 0.8，但最低不低于原速 1×
			if (float.IsNaN(eff) || float.IsInfinity(eff)) return 1f;
			return Math.Max(0.05f, Math.Min(4f, eff));
		}

		internal static float GetShuttleFactor(object board, object zombie)
		{
			RoadblockRuntime rt;
			if (zombie == null || !sRuntime.TryGetValue(zombie, out rt) || rt == null) return 1f;
			if (board != null && rt.Board != null && !ReferenceEquals(rt.Board, board)) return 1f;
			return rt.ShuttleFactor;
		}

		private static void RefreshSpeedStatus(object board, object target, int now, object source)
		{
			RoadblockRuntime rt = GetRt(target, board);
			if (rt == null) return;
			EnsureLoaded(target, rt);
			int duration = FengxingAuraWindowTicks;
			if (rt.SharedExpireTick > now) duration = Math.Max(duration, rt.SharedExpireTick - now);
			if (rt.Wind.Count > 0)
			{
				foreach (KeyValuePair<object, WindContribution> kv in rt.Wind)
					if (kv.Value != null && kv.Value.ExpireTick > now && kv.Value.ExpireTick - now > duration) duration = kv.Value.ExpireTick - now;
			}
			ModStatusRegistry.ApplyStatus(target, SpeedStatusId, Math.Max(1, duration), 1, source);
		}

		/// <summary>给受影响僵尸登记/刷新来自施法者的风行加速贡献（同一僵尸多只风行只取最高倍率）。</summary>
		internal static void ApplyWindContribution(object board, object target, object caster, float multiplier, int now)
		{
			if (board == null || target == null || caster == null || ReferenceEquals(target, caster)) return;
			if (ModWaveApi.IsNonGameplayZombie(target) || IsDeadOrDying(target)) return;
			RoadblockRuntime rt = GetRt(target, board);
			if (rt == null) return;
			EnsureLoaded(target, rt);
			WindContribution c;
			if (!rt.Wind.TryGetValue(caster, out c) || c == null)
			{
				c = new WindContribution();
				rt.Wind[caster] = c;
			}
			c.Multiplier = multiplier;
			c.ExpireTick = now + FengxingAuraWindowTicks;
			RefreshSpeedStatus(board, target, now, caster);
		}

		/// <summary>呼啸共享加速：3s 内所有范围内僵尸（含自身）共享同一倍率；多次重叠取最高倍率不叠乘。</summary>
		internal static void ApplySharedBuff(object board, object target, float multiplier, int now, object source)
		{
			if (board == null || target == null) return;
			if (ModWaveApi.IsNonGameplayZombie(target) || IsDeadOrDying(target)) return;
			RoadblockRuntime rt = GetRt(target, board);
			if (rt == null) return;
			EnsureLoaded(target, rt);
			if (rt.SharedExpireTick > now && rt.SharedMultiplier > 0f)
			{
				if (multiplier > rt.SharedMultiplier) rt.SharedMultiplier = multiplier;
				int newExpire = now + HufengSuXingBuffTicks;
				if (newExpire > rt.SharedExpireTick) rt.SharedExpireTick = newExpire;
			}
			else
			{
				rt.SharedMultiplier = multiplier;
				rt.SharedExpireTick = now + HufengSuXingBuffTicks;
			}
			RefreshSpeedStatus(board, target, now, source);
		}

		// ===================== 初始化 / 清理 =====================

		public static void Initialize()
		{
			RegisterStatuses();
			RegisterSpells();
			RegisterRolledSpellAttachments();
			RegisterRecipes();
			RegisterArchetypes();
			RegisterDefaultZombieSpellRule();
		}

		private static string sWindFxRegisteredNs = string.Empty;

		public static void Shutdown()
		{
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_TRAFFIC_CONE); } catch { }
			foreach (string id in new string[] { Elite1Id, Elite2Id, Elite3Id })
			{
				try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { }
			}
			try { SpellFusion.UnregisterRecipe(RecipeHufengSuXing); } catch { }
			foreach (string id in new string[] { SpellFengxing, SpellHufeng, SpellHufengSuXing, SpellChuifei, SpellChuansuo })
			{
				try { ZombieSpellRollModule.UnregisterSpellAttachment(id); } catch { }
				try { MagicSpellCatalog.Unregister(id); } catch { }
				try { SpellBindings.UnregisterPersistFactory(BindingPersistId(id)); } catch { }
			}
			try { ModWorldRenderOrderApi.Unregister(!string.IsNullOrEmpty(sWindFxRegisteredNs) ? sWindFxRegisteredNs : WindFxLocalDrawId); } catch { }
			sWindFxRegisteredNs = string.Empty;
			try { ModStatusRegistry.UnregisterStatus(SpeedStatusId); } catch { }
			try { ModStatusRegistry.UnregisterStatus(ChuifeiSlowStatusId); } catch { }
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
			lock (sFxGate) sGustFx.Clear();
		}

		private static void RegisterStatuses()
		{
			ModStatusRegistry.RegisterStatus(new ModStatusDefinition
			{
				OwnerId = OwnerId, Id = SpeedStatusId, Name = "风之加速（僵尸）",
				TargetEntity = ModStatusTarget.Zombie,
				Polarity = ModStatusPolarity.Buff,
				DurationTicks = FengxingAuraWindowTicks,
				MaxStacks = 1,
				StackMode = ModStatusStackMode.Refresh,
				SpeedMultiplier = 1f,
				SpeedMultiplierResolver = ResolveSpeedStatus,
				AffectsSpeed = true,
				AffectsLogicUpdates = false,
				PersistAcrossSave = false // 光环/共享加速为战斗内时效状态，由施法者绑定持续刷新
			});
			ModStatusRegistry.RegisterStatus(new ModStatusDefinition
			{
				OwnerId = OwnerId, Id = ChuifeiSlowStatusId, Name = "吹飞迟缓（僵尸）",
				TargetEntity = ModStatusTarget.Zombie,
				Polarity = ModStatusPolarity.Debuff,
				DurationTicks = ChuifeiSlowDurationTicks,
				MaxStacks = 1,
				StackMode = ModStatusStackMode.Refresh,
				SpeedMultiplier = ChuifeiSlowMultiplier,
				AffectsSpeed = true,          // 实际行走位移与行走动画 ×1/4
				AffectsLogicUpdates = false,  // 不降低逻辑更新次数：啃咬动画与节拍保持原版速度
				PersistAcrossSave = true
			});
			try
			{
				sWindFxRegisteredNs = ModWorldRenderOrderApi.Register(WindFxLocalDrawId, ModWorldRenderLayer.Top, DrawWorldFxCallback, false);
			}
			catch (Exception ex) { SpellLogger.Warn("[roadblock] wind fx register failed: " + ex.Message); }
		}

		private static void RegisterSpells()
		{
			// 风行：被动光环，使 3×3 圆内其他僵尸获得随时间指数衰减的加速（不包含自己）
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellFengxing, Name = "风行",
				School = SpellSchoolKind.Storm, SchoolId = "wind",
				Weight = 0.8f, Power = 1.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastFengxingAura(ctx))
			});

			// 呼风：每 5s 吹出风，使同行前方 1 格宽区域内的其他僵尸前进 1 格，最多 3 次
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellHufeng, Name = "呼风",
				School = SpellSchoolKind.Storm, SchoolId = "wind",
				Weight = 1f, Power = 1f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastHufeng(ctx))
			});

			// 呼风速行：风行 + 呼风合成产物（法强自动推断不取整 = (1.5 + 1.0) × 2原料倍率1 = 2.5）
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellHufengSuXing, Name = "呼风速行",
				School = SpellSchoolKind.Storm, SchoolId = "wind",
				Weight = 0.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastHufengSuXing(ctx))
			});

			// 吹飞：啃咬到植物时吹飞该植物及其同列上下各 1 格植物，然后自身速率 ×1/4，法术失效
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellChuifei, Name = "吹飞",
				School = SpellSchoolKind.Storm, SchoolId = "wind",
				Weight = 1f, Power = 2f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastChuifei(ctx))
			});

			// 穿梭：碰到植物时直接越过，每次越过后 3s 冷却；自身速率 ×0.8，最低不低于原速
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellChuansuo, Name = "穿梭",
				School = SpellSchoolKind.Arcane, SchoolId = "space",
				Weight = 1f, Power = 2f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new NoneCost(),
				Effect = new ActionEffect(ctx => CastChuansuo(ctx))
			});
		}

		private static void RegisterRolledSpellAttachments()
		{
			ZombieSpellRollModule.RegisterSpellAttachment(SpellFengxing, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellHufeng, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellHufengSuXing, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellChuifei, AttachRolledSpell);
			ZombieSpellRollModule.RegisterSpellAttachment(SpellChuansuo, AttachRolledSpell);
			// 读档恢复绑定需要内容初始化时即注册各法术的持久化工厂（参数与 AttachRolledSpell/BindSpell 一致）
			RegisterZombieBindingPersistFactory(SpellFengxing, SpellBindingTriggers.Interval, FengxingAuraIntervalTicks, null, 0);
			RegisterZombieBindingPersistFactory(SpellHufeng, SpellBindingTriggers.Interval, HufengIntervalTicks, HufengOnlyCondition, HufengMaxCasts);
			RegisterZombieBindingPersistFactory(SpellHufengSuXing, SpellBindingTriggers.Interval, HufengSuXingIntervalTicks, HufengForwardCondition, HufengSuXingMaxCasts);
			RegisterZombieBindingPersistFactory(SpellChuifei, SpellBindingTriggers.ConditionPoll, 0, ChuifeiCondition, ChuifeiMaxCasts);
			RegisterZombieBindingPersistFactory(SpellChuansuo, SpellBindingTriggers.ConditionPoll, 0, ChuansuoCondition, 0);
		}

		private static void RegisterRecipes()
		{
			SpellFusion.RegisterRecipe(new SpellFusionRecipe
			{
				Id = RecipeHufengSuXing,
				OwnerId = OwnerId,
				Materials = new List<string> { SpellFengxing, SpellHufeng },
				ResultSpellId = SpellHufengSuXing,
				EnableOnLoadout = true,
				EnableOnBinding = true,
				// 同一只僵尸同时持有 风行 + 呼风 时立即合成为 呼风速行：产物固定每 3s 触发、最多 3 次，不沿用材料间隔。
				ProductBindingTweaks = TweakHufengSuXingBinding
			});
		}

		private static void TweakHufengSuXingBinding(SpellBindingOptions opt)
		{
			if (opt == null) return;
			opt.Triggers = SpellBindingTriggers.Interval;
			opt.IntervalTicks = HufengSuXingIntervalTicks;
			opt.InitialDelayTicks = -1;
			opt.JitterTicks = 0;
			opt.MaxCasts = HufengSuXingMaxCasts;
			opt.CooldownTicks = 0;
			opt.ConditionIntervalTicks = 10;
			opt.PersistId = BindingPersistId(SpellHufengSuXing);
			opt.PersistAcrossSave = true;
			opt.Conditions = new List<Func<SpellBindingContext, bool>> { HufengForwardCondition };
			opt.ConditionIds = new List<string>();
			opt.AimFactory = BuildBindingAim;
			opt.CasterFactory = BoundCasterFactory;
			opt.BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; };
			opt.AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; };
			opt.Selector = null;
		}

		private static void RegisterArchetypes()
		{
			RoadblockZombieBehaviour vanillaBehaviour = new RoadblockZombieBehaviour { SpeedFactor = BaseRoadblockSpeedMultiplier };
			ModVanillaObjectApi.RegisterZombieBehaviour((int)ZombieType.ZOMBIE_TRAFFIC_CONE, vanillaBehaviour);
			// 精英速度直接由宿主按原型的 SpeedScale 相对原版基础速度缩放（精英3 = 原版基础×8），不再叠加路障本体的额外 ×2。
			RoadblockZombieBehaviour eliteBehaviour = new RoadblockZombieBehaviour { SpeedFactor = 1f };

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "roadblock_zombie_elite1", Name = "路障僵尸精英1",
				BaseZombieType = (int)ZombieType.ZOMBIE_TRAFFIC_CONE,
				ZombiePoints = 0, ElitePoints = 1, ZombieWeight = 1000,
				SpeedScale = Elite1SpeedScalePct / 100f,
				OriginalHelmType = HelmType.HELMTYPE_TRAFFIC_CONE, OriginalHelmHealth = Elite1HelmHealth,
				TintR = Elite1TintR, TintG = Elite1TintG, TintB = Elite1TintB, TintA = Elite1TintA,
				Behaviour = eliteBehaviour
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "roadblock_zombie_elite2", Name = "路障僵尸精英2",
				BaseZombieType = (int)ZombieType.ZOMBIE_TRAFFIC_CONE,
				ZombiePoints = 0, ElitePoints = 2, ZombieWeight = 500,
				SpeedScale = Elite2SpeedScalePct / 100f,
				OriginalHelmType = HelmType.HELMTYPE_TRAFFIC_CONE, OriginalHelmHealth = Elite2HelmHealth,
				TintR = Elite2TintR, TintG = Elite2TintG, TintB = Elite2TintB, TintA = Elite2TintA,
				Behaviour = eliteBehaviour
			}, OwnerId);

			ModContentRegistry.RegisterZombieArchetype(new ModZombieArchetypeDefinition
			{
				OwnerId = OwnerId, Id = "roadblock_zombie_elite3", Name = "路障僵尸精英3",
				BaseZombieType = (int)ZombieType.ZOMBIE_TRAFFIC_CONE,
				ZombiePoints = 0, ElitePoints = 3, ZombieWeight = 50,
				HealthScale = (float)Elite3BodyHealth / 270f, // 原版路障本体 270 -> 540
				SpeedScale = Elite3SpeedScalePct / 100f,
				OriginalHelmType = HelmType.HELMTYPE_TRAFFIC_CONE, OriginalHelmHealth = Elite3HelmHealth,
				TintR = Elite3TintR, TintG = Elite3TintG, TintB = Elite3TintB, TintA = Elite3TintA,
				Behaviour = eliteBehaviour
			}, OwnerId);

			// 全局兜底允许池：三只路障精英默认所有关卡均可进入 elite_waves 允许池
			EliteWavesApi.RegisterDefaultAllowed(Elite1Id, Elite2Id, Elite3Id);
		}

		private static void RegisterDefaultZombieSpellRule()
		{
			ZombieSpellRollRule noRoll = new ZombieSpellRollRule { Spells = new List<ZombieSpellPoolEntry>() };
			ZombieSpellRollModule.SetVanillaZombieRule(ZombieType.ZOMBIE_TRAFFIC_CONE, noRoll);
			int elite1Arch = ModContentRegistry.GetZombieArchetypeId(Elite1Id);
			if (elite1Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite1Arch, BuildEliteSpellDrawRule(SpellFengxing, SpellHufeng));
			int elite2Arch = ModContentRegistry.GetZombieArchetypeId(Elite2Id);
			if (elite2Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite2Arch, BuildEliteSpellDrawRule(SpellChuansuo));
			int elite3Arch = ModContentRegistry.GetZombieArchetypeId(Elite3Id);
			if (elite3Arch > 0) ZombieSpellRollModule.SetArchetypeRule(elite3Arch, BuildEliteSpellDrawRule(SpellChuifei));
		}

		/// <summary>精英候选池规则：完全基于 ZombieSpellRollModule 默认抽取规则（链式概率/权重/不重复/默认费用倍率），只替换候选法术池。</summary>
		private static ZombieSpellRollRule BuildEliteSpellDrawRule(params string[] spellIds)
		{
			ZombieSpellRollRule rule = ZombieSpellRollRule.CreateDefault();
			rule.Spells = new List<ZombieSpellPoolEntry>();
			foreach (string id in spellIds) rule.Spells.Add(new ZombieSpellPoolEntry(id, 1f));
			return rule;
		}

		// ===================== 行为类（本体 2 倍速 + 精英入场记录） =====================

		private sealed class RoadblockZombieBehaviour : ModZombieBehaviour
		{
			/// <summary>本行为在僵尸基础 mVelX 上的额外倍率：原版路障本体 2f；精英原型自身由宿主 SpeedScale 相对原版基础速度缩放，故为 1f。</summary>
			public float SpeedFactor = 1f;

			public override void OnSpawn(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null || ModWaveApi.IsNonGameplayZombie(theCtx.Zombie)) return;
				object board = theCtx.Board;
				RoadblockRuntime rt = GetRt(theCtx.Zombie, board);
				if (rt != null)
				{
					EnsureLoaded(theCtx.Zombie, rt);
					rt.EnterTick = board != null ? SpellSystem.GetCurrentTick(board) : 0;
					rt.EnterTickKnown = true;
				}
				if (SpeedFactor != 1f && SpeedFactor > 0f)
				{
					// 基准速度持久化到实体 KV：读档重建僵尸再次触发 OnSpawn 时不会把已 ×2 的 mVelX 再乘一次。
					float baseSpeed = ParseFloat(GetEntityString(theCtx.Zombie, BaseSpeedSaveKey), 0f);
					if (baseSpeed <= 0.001f)
					{
						baseSpeed = GetVelX(theCtx.Zombie);
						if (baseSpeed <= 0.001f) baseSpeed = 0.3f;
						SetEntityString(theCtx.Zombie, BaseSpeedSaveKey, baseSpeed.ToString("R", CultureInfo.InvariantCulture));
					}
					theCtx.CustomFloat = baseSpeed;
					SetVelX(theCtx.Zombie, baseSpeed * SpeedFactor);
					Invoke(theCtx.Zombie, sUpdateAnimSpeed);
				}
			}

			public override void OnDeath(ModZombieContext theCtx)
			{
				if (theCtx == null || theCtx.Zombie == null) return;
				RoadblockRuntime rt;
				if (sRuntime.TryGetValue(theCtx.Zombie, out rt) && rt != null)
				{
					rt.Wind.Clear();
					rt.SharedMultiplier = 0f;
					rt.SharedExpireTick = 0;
				}
			}
		}

		// ===================== 绑定 / 施法者辅助 =====================

		private static string BindingPersistId(string spellId) { return "magic_edition:roadblock_zombie:" + spellId; }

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

		private static SpellBindingOptions CreateBindingOptions(string spellId, SpellBindingTriggers triggers, int intervalTicks,
			Func<SpellBindingContext, bool> condition, int maxCasts)
		{
			SpellBindingOptions opts = new SpellBindingOptions
			{
				Triggers = triggers,
				IntervalTicks = intervalTicks,
				MaxCasts = maxCasts,
				PersistId = BindingPersistId(spellId),
				ConditionIntervalTicks = 10,
				PersistAcrossSave = true,
				AimFactory = BuildBindingAim,
				CasterFactory = BoundCasterFactory,
				BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
				AfterCast = (c, ok) => { sLastBindingTrigger = SpellBindingTriggers.None; }
			};
			if (condition != null) opts.Conditions.Add(condition);
			return opts;
		}

		private static void RegisterZombieBindingPersistFactory(string spellId, SpellBindingTriggers triggers, int intervalTicks,
			Func<SpellBindingContext, bool> condition, int maxCasts)
		{
			string persistId = BindingPersistId(spellId);
			try
			{
				using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicRoadblockZombieContent).Assembly)))
				{
					SpellBindings.RegisterPersistFactory(persistId, rc => CreateBindingOptions(spellId, triggers, intervalTicks, condition, maxCasts));
				}
			}
			catch (Exception ex) { SpellLogger.Warn("magic_edition roadblock binding persist factory register failed (" + persistId + "): " + ex.Message); }
		}

		private static bool AttachRolledSpell(object board, object zombie, SpellDefinition def)
		{
			if (def == null) return false;
			if (string.Equals(def.Id, SpellFengxing, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellFengxing, SpellBindingTriggers.Interval, FengxingAuraIntervalTicks, null, 0) != null;
			if (string.Equals(def.Id, SpellHufeng, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellHufeng, SpellBindingTriggers.Interval, HufengIntervalTicks, HufengOnlyCondition, HufengMaxCasts) != null;
			if (string.Equals(def.Id, SpellHufengSuXing, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellHufengSuXing, SpellBindingTriggers.Interval, HufengSuXingIntervalTicks, HufengForwardCondition, HufengSuXingMaxCasts) != null;
			if (string.Equals(def.Id, SpellChuifei, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellChuifei, SpellBindingTriggers.ConditionPoll, 0, ChuifeiCondition, ChuifeiMaxCasts) != null;
			if (string.Equals(def.Id, SpellChuansuo, StringComparison.OrdinalIgnoreCase))
				return BindSpell(board, zombie, SpellChuansuo, SpellBindingTriggers.ConditionPoll, 0, ChuansuoCondition, 0) != null;
			return false;
		}

		private static SpellBindingHandle BindSpell(object board, object zombie, string spellId, SpellBindingTriggers triggers,
			int intervalTicks, Func<SpellBindingContext, bool> condition, int maxCasts)
		{
			if (board == null || zombie == null || ModWaveApi.IsNonGameplayZombie(zombie)) return null;
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def == null) return null;
			SpellTarget target = FindTarget(board, zombie);
			if (!target.IsValid) return null;
			using (ModContext.Activate(new ModOwner(OwnerId, "magic_edition", typeof(MagicRoadblockZombieContent).Assembly)))
			{
				SpellBindingOptions opts = CreateBindingOptions(spellId, triggers, intervalTicks, condition, maxCasts);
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

		/// <summary>绑定瞄点工厂：从 Bound 持有的原始僵尸取动画脚底位置换算行列；无动画时回退 mRow/mPosX。</summary>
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
				int row = Get(sRow, raw, -1);
				float footX, footY;
				GetCasterFootDesign(c.BoardObject, raw, out footX, out footY);
				int col = ModNativeWorldApi.DesignPixelToGridX(c.BoardObject, footX, footY);
				if (row < 0) row = 0;
				if (row >= rows) row = rows - 1;
				if (col < 0) col = 0;
				if (col >= cols) col = cols - 1;
				return SpellAimPoint.FromCell(row, col, 0f, 0f);
			}
			catch { return SpellAimPoint.None; }
		}

		// ===================== 几何 / 移动辅助 =====================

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

		/// <summary>施法位置：优先宿主 ModVisualBoundsApi 的当前动画脚底设计坐标；无动画/无头测试替身回退视觉包围盒底边中心，再回退对象位置。</summary>
		internal static void GetCasterFootDesign(object board, object zombie, out float x, out float y)
		{
			x = Get(sPosX, zombie, 0f); y = Get(sPosY, zombie, 0f);
			float ax = 0f, ay = 0f;
			try
			{
				// 统一使用宿主新增的动画脚底设计坐标 API；异常/未就绪结果校验后回退对象位置。
				if (board != null && ModVisualBoundsApi.TryGetZombieAnimationFootDesign(zombie, out ax, out ay)
					&& ax != 0f && ay != 0f
					&& !float.IsNaN(ax) && !float.IsInfinity(ax) && !float.IsNaN(ay) && !float.IsInfinity(ay)
					&& Math.Abs(ax - x) <= DefaultCellWidth * 2f && Math.Abs(ay - y) <= DefaultCellHeight * 3f)
				{
					x = ax; y = ay; return;
				}
			}
			catch { }
		}

		/// <summary>范围判定中心：优先宿主 ModVisualBoundsApi 的当前动画包围盒正中心设计坐标；无动画/无头测试替身回退视觉包围盒中心/对象格中心。</summary>
		internal static bool TryGetZombieAnimationCenterDesign(object board, object zombie, out float x, out float y)
		{
			x = y = 0f;
			if (zombie == null) return false;
			try { if (ModVisualBoundsApi.TryGetZombieAnimationCenterDesign(zombie, out x, out y)) return true; } catch { }
			int row = Get(sRow, zombie, 0);
			// 仅无重动画的测试替身走对象坐标兜底；真实游戏所有僵尸均有重动画，使用上面动画包围盒正中心。
			x = Get(sPosX, zombie, 0f);
			y = Get(sPosY, zombie, 0f);
			return true;
		}

		private static float GridCenterDesignX(object board, object zombie)
		{
			try
			{
				int row = Get(sRow, zombie, 0);
				float x = Get(sPosX, zombie, 0f);
				int col = ModNativeWorldApi.DesignPixelToGridX(board, x, 0f);
				return ModNativeWorldApi.GridToDesignX(board, col, row) + CellWidth(board, row) * 0.5f;
			}
			catch { return Get(sPosX, zombie, 0f) + DefaultCellWidth * 0.5f; }
		}

		private static float GridCenterDesignY(object board, object zombie)
		{
			try
			{
				int row = Get(sRow, zombie, 0);
				return ModNativeWorldApi.GridToDesignY(board, 0, row) + CellHeight(board, row) * 0.5f;
			}
			catch { return Get(sPosY, zombie, 0f) + DefaultCellHeight * 0.5f; }
		}

		private static bool TryGetZombieDesignBounds(object board, object zombie, out float left, out float top, out float right, out float bottom)
		{
			left = top = right = bottom = 0f;
			if (zombie == null) return false;
			float sx = 0f, sy = 0f, sw = 0f, sh = 0f;
			bool hasBounds = false;
			try { hasBounds = ModVisualBoundsApi.TryGetEntityBounds(board, zombie, out sx, out sy, out sw, out sh) && sw > 0.5f && sh > 0.5f; }
			catch { hasBounds = false; }
			if (hasBounds)
			{
				left = ModNativeWorldApi.ScreenToDesignX(board, sx);
				right = ModNativeWorldApi.ScreenToDesignX(board, sx + sw);
				top = ModNativeWorldApi.ScreenToDesignY(board, sy);
				bottom = ModNativeWorldApi.ScreenToDesignY(board, sy + sh);
				if (right < left) { float tmp = left; left = right; right = tmp; }
				if (bottom < top) { float tmp = top; top = bottom; bottom = tmp; }
				return true;
			}
			// 无动画/无头自检兜底：以实体坐标构造近似碰撞箱
			float x = Get(sPosX, zombie, 0f);
			float y = Get(sPosY, zombie, 0f);
			left = x; right = x + DefaultCellWidth * 0.75f; top = y; bottom = y + DefaultCellHeight * 0.8f;
			return true;
		}

		private static bool CircleHitsZombieBounds(float centerX, float centerY, float cellW, float cellH,
			float left, float top, float right, float bottom)
		{
			float nx = Math.Max(left, Math.Min(right, centerX));
			float ny = Math.Max(top, Math.Min(bottom, centerY));
			float dx = (nx - centerX) / Math.Max(1f, cellW);
			float dy = (ny - centerY) / Math.Max(1f, cellH);
			return dx * dx + dy * dy <= CircleRadiusCells * CircleRadiusCells + 0.0001f;
		}

		/// <summary>3×3 圆形范围：施法者与候选均取当前动画包围盒正中心（ModVisualBoundsApi），按施法者格宽高归一做中心点距离判定。</summary>
		internal static List<object> GetZombiesInCircle(object board, object caster, bool includeCaster)
		{
			List<object> result = new List<object>();
			if (board == null || caster == null) return result;
			float cx, cy;
			if (!TryGetZombieAnimationCenterDesign(board, caster, out cx, out cy)) return result;
			int casterRow = Get(sRow, caster, 0);
			float cellW = CellWidth(board, casterRow);
			float cellH = CellHeight(board, casterRow);
			ModZombieView[] views;
			try { views = ModSceneApi.GetZombies(board, false); } catch { return result; }
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null) continue;
				if (!includeCaster && ReferenceEquals(z, caster)) continue;
				if (ModWaveApi.IsNonGameplayZombie(z) || IsDeadOrDying(z)) continue;
				float tx, ty;
				if (!TryGetZombieAnimationCenterDesign(board, z, out tx, out ty)) continue;
				float dx = (tx - cx) / Math.Max(1f, cellW);
				float dy = (ty - cy) / Math.Max(1f, cellH);
				if (dx * dx + dy * dy <= CircleRadiusCells * CircleRadiusCells + 0.0001f) result.Add(z);
			}
			return result;
		}

		/// <summary>法术推动僵尸前进；返回 true 表示本次移动已使其进家并触发游戏失败过场（调用方应立即停止后续推动/增益/自毁）。</summary>
		private static bool MoveZombieForward(object board, object zombie, float deltaDesignPx)
		{
			if (zombie == null || deltaDesignPx <= 0f) return false;
			float x = Get(sPosX, zombie, 0f);
			float nx = x - deltaDesignPx;
			if (nx < MoveClampMinDesignX) nx = MoveClampMinDesignX;
			Set(sPosX, zombie, nx);
			Set(sPixelX, zombie, (int)nx);
			// 原版 CheckForBoardEdge 在 mX <= BOARD_EDGE 且仍有头时调用 Board.ZombiesWon(this)：
			// 立即切到 SCENE_ZOMBIES_WON、播放该僵尸走进屋子的失败过场并冻结特效，不等下一次自然行走更新。
			try { if (sCheckForBoardEdge != null) sCheckForBoardEdge.Invoke(zombie, null); }
			catch (Exception ex) { SpellLogger.Warn("[roadblock] board edge trigger failed: " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message)); }
			try
			{
				object app = sBoardApp != null ? sBoardApp.GetValue(board) : null;
				// GameScenes.SCENE_ZOMBIES_WON == 4
				return app != null && sGameScene != null && Convert.ToInt32(sGameScene.GetValue(app)) == 4;
			}
			catch { return false; }
		}

		private static void SetZombiePositionDesignX(object zombie, float designX)
		{
			if (zombie == null) return;
			if (designX < MoveClampMinDesignX) designX = MoveClampMinDesignX;
			Set(sPosX, zombie, designX);
			Set(sPixelX, zombie, (int)designX);
		}

		/// <summary>施法者是否已进入同行小推车前方 2 格内（按设计像素格宽归一；仅未触发/未失效的小推车算数）。</summary>
		internal static bool IsNearLawnMower(object board, object zombie, int row)
		{
			if (board == null || zombie == null || row < 0) return false;
			try
			{
				float cellW = CellWidth(board, row);
				if (cellW <= 0f) cellW = DefaultCellWidth;
				float zombieX, zombieY;
				GetCasterFootDesign(board, zombie, out zombieX, out zombieY);
				ModNativeMowerHandle[] mowers = ModNativeWorldApi.GetLawnMowers(board);
				for (int i = 0; i < mowers.Length; i++)
				{
					ModNativeMowerHandle m = mowers[i];
					if (m == null || !m.IsValid || m.IsRunning || m.Row != row) continue;
					if (Math.Abs(zombieX - m.X) <= cellW * HufengMowerStopCells + 0.001f) return true;
				}
			}
			catch { }
			return false;
		}

		/// <summary>呼风/呼风速行共用的释放条件：施法者靠近同行小推车 2 格内直接不触发，不计次数、不产生风效。</summary>
		private static bool HufengForwardCondition(SpellBindingContext ctx)
		{
			if (ctx == null) return false;
			object raw = FindRawZombie(ctx.Bound, ctx.BoardObject);
			if (raw == null || ModWaveApi.IsNonGameplayZombie(raw) || IsDeadOrDying(raw)) return false;
			return !IsNearLawnMower(ctx.BoardObject, raw, Get(sRow, raw, -1));
		}

		/// <summary>纯呼风额外要求施法者同行前方 1 格宽区域内至少有一只其他存活僵尸；否则不释放、不计次数、不产生风效。呼风速行仍只受小推车距离限制。</summary>
		private static bool HufengOnlyCondition(SpellBindingContext ctx)
		{
			if (!HufengForwardCondition(ctx)) return false;
			object raw = FindRawZombie(ctx.Bound, ctx.BoardObject);
			return HasHufengFrontTarget(ctx.BoardObject, raw);
		}

		private static bool HasHufengFrontTarget(object board, object caster)
		{
			if (board == null || caster == null) return false;
			int row = Get(sRow, caster, -1);
			if (row < 0) return false;
			float casterX, casterY;
			GetCasterFootDesign(board, caster, out casterX, out casterY);
			float cellW = CellWidth(board, row);
			ModZombieView[] views;
			try { views = ModSceneApi.GetZombies(board, false); } catch { return false; }
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null || ReferenceEquals(z, caster)) continue;
				if (ModWaveApi.IsNonGameplayZombie(z) || IsDeadOrDying(z)) continue;
				if (Get(sRow, z, -1) != row) continue;
				float zx, zy;
				if (!TryGetZombieAnimationCenterDesign(board, z, out zx, out zy)) continue;
				if (zx > casterX + 0.5f || zx < casterX - cellW - 0.5f) continue;
				return true;
			}
			return false;
		}

		// ===================== 法术效果实现 =====================

		private static void CastFengxingAura(SpellContext ctx)
		{
			if (ctx == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null) return;
			if (ModWaveApi.IsNonGameplayZombie(caster) || IsDeadOrDying(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			RoadblockRuntime crt = GetRt(caster, board);
			if (crt == null) return;
			EnsureLoaded(caster, crt);
			if (!crt.EnterTickKnown)
			{
				crt.EnterTick = now;
				crt.EnterTickKnown = true;
			}
			float multiplier = ComputeWindMultiplier(now - crt.EnterTick);
			if (multiplier <= 1f) return;
			List<object> targets = GetZombiesInCircle(board, caster, false);
			for (int i = 0; i < targets.Count; i++)
			{
				object target = targets[i];
				if (ModWaveApi.IsNonGameplayZombie(target) || IsDeadOrDying(target)) continue;
				ApplyWindContribution(board, target, caster, multiplier, now);
			}
		}

		private static void CastHufeng(SpellContext ctx)
		{
			if (ctx == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null) return;
			if (ModWaveApi.IsNonGameplayZombie(caster) || IsDeadOrDying(caster)) return;
			int row = Get(sRow, caster, -1);
			if (row < 0) return;
			if (IsNearLawnMower(board, caster, row)) return;
			float casterX, casterFootY;
			GetCasterFootDesign(board, caster, out casterX, out casterFootY);
			float cellW = CellWidth(board, row);
			int now = SpellSystem.GetCurrentTick(board);
			ModZombieView[] views;
			try { views = ModSceneApi.GetZombies(board, false); } catch { return; }
			List<object> targets = new List<object>();
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null || ReferenceEquals(z, caster)) continue;
				if (ModWaveApi.IsNonGameplayZombie(z) || IsDeadOrDying(z)) continue;
				if (Get(sRow, z, -1) != row) continue;
				float zx, zy;
				if (!TryGetZombieAnimationCenterDesign(board, z, out zx, out zy)) continue;
				// 施法者前方（僵尸朝左走，前方 = 左侧）1 格宽矩形区域
				if (zx > casterX + 0.5f) continue;
				if (zx < casterX - cellW - 0.5f) continue;
				targets.Add(z);
			}
			for (int i = 0; i < targets.Count; i++)
			{
				object z = targets[i];
				if (MoveZombieForward(board, z, CellWidth(board, Get(sRow, z, row)))) return;
			}
			// 前方区域内没有其他存活僵尸：不产生风效；由绑定条件保证不会消耗次数。直接调用的兜底也不播放/不计有效释放。
			if (targets.Count == 0) return;
			float centerX = casterX - cellW * 0.5f;
			float centerY = casterFootY;
			AddGustFx(board, GustKind.Hufeng, centerX, centerY, now, 70, cellW * 0.8f);
		}

		private static void CastHufengSuXing(SpellContext ctx)
		{
			if (ctx == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null) return;
			if (ModWaveApi.IsNonGameplayZombie(caster) || IsDeadOrDying(caster)) return;
			int casterRow = Get(sRow, caster, -1);
			if (casterRow < 0 || IsNearLawnMower(board, caster, casterRow)) return;
			int now = SpellSystem.GetCurrentTick(board);
			RoadblockRuntime crt = GetRt(caster, board);
			if (crt == null) return;
			EnsureLoaded(caster, crt);
			int castIndex = crt.SuXingCasts; // 0=第1次, 1=第2次, 2=第3次
			float multiplier;
			if (castIndex <= 0) multiplier = 3f;
			else if (castIndex == 1) multiplier = 2f;
			else multiplier = 1.5f;
			if (crt.SuXingCasts < HufengSuXingMaxCasts)
			{
				crt.SuXingCasts++;
				SetEntityString(caster, SuXingCastsSaveKey, crt.SuXingCasts.ToString(CultureInfo.InvariantCulture));
			}
			List<object> targets = GetZombiesInCircle(board, caster, true);
			// 确保自身在列表内（无头/边界兜底）
			bool hasSelf = false;
			for (int i = 0; i < targets.Count; i++) if (ReferenceEquals(targets[i], caster)) { hasSelf = true; break; }
			if (!hasSelf) targets.Add(caster);
			for (int i = 0; i < targets.Count; i++)
			{
				object z = targets[i];
				if (ModWaveApi.IsNonGameplayZombie(z) || IsDeadOrDying(z)) continue;
				int zrow = Get(sRow, z, Get(sRow, caster, 0));
				if (MoveZombieForward(board, z, CellWidth(board, zrow))) return;
				ApplySharedBuff(board, z, multiplier, now, caster);
			}
			float cx, cy;
			TryGetZombieAnimationCenterDesign(board, caster, out cx, out cy);
			AddGustFx(board, GustKind.HufengSuXing, cx, cy, now, 60, CellWidth(board, Get(sRow, caster, 0)) * 1.5f);
			if (castIndex >= HufengSuXingMaxCasts - 1)
			{
				// 第 3 次施法后自身直接死亡：无视防具与锁血，不触发亡语
				SelfDestruct(board, caster);
			}
		}

		private static bool ChuifeiCondition(SpellBindingContext ctx)
		{
			if (ctx == null) return false;
			object raw = FindRawZombie(ctx.Bound, ctx.BoardObject);
			if (raw == null || ModWaveApi.IsNonGameplayZombie(raw) || IsDeadOrDying(raw)) return false;
			if (!IsEating(raw)) return false;
			object plant = GetEatingPlant(raw);
			return plant != null && !IsPlantDead(plant) && GetPlantHealth(plant) > 0;
		}

		private static bool FindPlantCell(object board, object plant, out int row, out int col)
		{
			row = -1; col = -1;
			if (plant == null) return false;
			try
			{
				ModPlantView[] views = ModSceneApi.GetPlants(board, true);
				for (int i = 0; i < views.Length; i++)
				{
					if (ReferenceEquals(views[i].Plant, plant))
					{
						row = views[i].Row; col = views[i].Col;
						return true;
					}
				}
			}
			catch { }
			row = Get(sPlantRow, plant, -1);
			col = Get(sPlantCol, plant, -1);
			return row >= 0 && col >= 0;
		}

		private static void CastChuifei(SpellContext ctx)
		{
			if (ctx == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null) return;
			if (ModWaveApi.IsNonGameplayZombie(caster) || IsDeadOrDying(caster)) return;
			// 吹飞对同一只僵尸严格一生仅生效一次（随实体 KV 持久化）：即使存在重复绑定、读档或再次啃咬，也不能二次吹飞或再次减速。
			if (string.Equals(GetEntityString(caster, ChuifeiUsedSaveKey), "1", StringComparison.Ordinal))
			{
				if (IsEating(caster))
				{
					if (sStopEating != null) Invoke(caster, sStopEating);
					if (IsEating(caster)) { Set(sIsEating, caster, false); if (sUpdateAnimSpeed != null) Invoke(caster, sUpdateAnimSpeed); }
					Set(sTargetPlant, caster, null);
				}
				return;
			}
			object eaten = GetEatingPlant(caster);
			if (eaten == null || IsPlantDead(eaten)) return;
			int row, col;
			if (!FindPlantCell(board, eaten, out row, out col)) return;
			int now = SpellSystem.GetCurrentTick(board);
			int rows = Math.Max(1, ModNativeWorldApi.GetGridRows(board));
			int cols = Math.Max(1, ModNativeWorldApi.GetGridColumns(board));
			int[] targetRows = new int[] { row, row - 1, row + 1 };
			int blownCount = 0;
			List<object> blownPlants = new List<object>();
			for (int ri = 0; ri < targetRows.Length; ri++)
			{
				int r = targetRows[ri];
				if (r < 0 || r >= rows) continue;
				if (col < 0 || col >= cols) continue;
				ModPlantView pv = ModSceneApi.GetPlantAt(board, r, col);
				if (!pv.IsValid) continue;
				object plant = pv.Plant;
				if (plant == null || IsPlantDead(plant)) continue;
				float cellW = CellWidth(board, r);
				float cellH = CellHeight(board, r);
				float fx = ModNativeWorldApi.GridToDesignX(board, col, r) + cellW * 0.5f;
				float fy = ModNativeWorldApi.GridToDesignY(board, col, r) + cellH * 0.5f;
				AddGustFx(board, GustKind.Chuifei, fx, fy, now, 80, cellW * 0.75f);
				// 吹飞 = 直接移除植物，不走植物死亡管线（不触发 plant_died / 植物死亡亡语）
				Set(sPlantHealth, plant, 0);
				Set(sPlantDead, plant, true);
				blownPlants.Add(plant);
				blownCount++;
			}
			if (blownCount <= 0) return;
			// 被吹飞的植物不复存在：所有正在啃咬这些植物的僵尸都必须走原版 StopEating 结束啃咬并恢复行走动画，
			// 不能只清施法者的 mIsEating（其他同桌/相邻格僵尸仍会保持啃咬动画与目标）。
			StopZombiesEatingBlownPlants(board, blownPlants);
			SetEntityString(caster, ChuifeiUsedSaveKey, "1");
			// 迟缓只在首次成功吹飞时施加一次；MaxStacks=1，后续啃咬绝不刷新或叠乘。
			if (!ModStatusRegistry.HasStatus(caster, ChuifeiSlowStatusId))
				ModStatusRegistry.ApplyStatus(caster, ChuifeiSlowStatusId, ChuifeiSlowDurationTicks, 1, caster);
		}

		/// <summary>吹飞后结算：对每个仍以被吹飞植物为目标的僵尸调用原版 StopEating；无真实动画的测试替身则回退清字段。</summary>
		private static void StopZombiesEatingBlownPlants(object board, List<object> blownPlants)
		{
			if (blownPlants == null || blownPlants.Count == 0) return;
			ModZombieView[] zombies;
			try { zombies = ModSceneApi.GetZombies(board, false); } catch { return; }
			for (int i = 0; i < zombies.Length; i++)
			{
				object z = zombies[i].Zombie;
				if (z == null || IsDead(z)) continue;
				object target = sTargetPlant != null ? sTargetPlant.GetValue(z) : null;
				if (target == null && IsEating(z)) target = GetEatingPlant(z);
				bool affected = false;
				if (target != null)
				{
					for (int b = 0; b < blownPlants.Count; b++)
						if (ReferenceEquals(target, blownPlants[b]) || ReferenceEquals(GetEatingPlant(z), blownPlants[b])) { affected = true; break; }
				}
				if (!affected) continue;
				if (sStopEating != null) Invoke(z, sStopEating);
				// StopEating 在真实游戏中完成停啃 + StartWalkAnim；若对象没有完整动画上下文或异常未清状态，下面兜底保证不残留错误啃咬目标。
				if (IsEating(z)) { Set(sIsEating, z, false); if (sUpdateAnimSpeed != null) Invoke(z, sUpdateAnimSpeed); }
				Set(sTargetPlant, z, null);
			}
		}

		private static ModPlantView FindChuansuoTargetPlant(object board, object zombie, out int row, out int col)
		{
			row = -1; col = -1;
			int zrow = Get(sRow, zombie, -1);
			if (zrow < 0) return default(ModPlantView);
			float zx, zy;
			GetCasterFootDesign(board, zombie, out zx, out zy);
			// 动画脚底是身体中心附近，而植物接触容差沿用“僵尸左缘/前缘”尺度；用脚底相对对象原点的偏移把同一接触窗口换算到脚底坐标。
			float footOffsetX = zx - Get(sPosX, zombie, 0f);
			float cellW = CellWidth(board, zrow);
			ModPlantView[] plants;
			try { plants = ModSceneApi.GetPlants(board, false); } catch { return default(ModPlantView); }
			ModPlantView best = default(ModPlantView);
			float bestLeft = float.MaxValue;
			for (int i = 0; i < plants.Length; i++)
			{
				ModPlantView pv = plants[i];
				if (!pv.IsValid || pv.Row != zrow) continue;
				if (IsPlantDead(pv.Plant)) continue;
				float left = ModNativeWorldApi.GridToDesignX(board, pv.Col, zrow);
				// 以动画脚底为施法位置：脚底进入植物格接触范围（按脚底相对前缘的偏移换算，保留原版外10/内30容差）。
				bool footTouches = zx <= left + cellW + 10f + footOffsetX && zx >= left - 30f + footOffsetX;
				// 兜底直接使用原版僵尸啃咬攻击框（真实 mPos/mX 与当前相位决定的接触几何）与植物格水平相交；
				// 动画包围盒含头手/武器，脚底中心与对象锚点偏移会随姿态变化，不能只靠换算阈值判断是否已接触植物。
				bool attackRectTouches = false;
				try
				{
					object rectResult = sGetZombieAttackRect != null ? sGetZombieAttackRect.Invoke(zombie, null) : null;
					if (rectResult is TRect)
					{
						TRect attack = (TRect)rectResult;
						attackRectTouches = attack.mX <= left + cellW && attack.mX + attack.mWidth >= left;
					}
				}
				catch { }
				if (!footTouches && !attackRectTouches) continue;
				if (left < bestLeft) { bestLeft = left; best = pv; }
			}
			if (!best.IsValid) return default(ModPlantView);
			row = best.Row; col = best.Col;
			return best;
		}

		private static bool ChuansuoCondition(SpellBindingContext ctx)
		{
			if (ctx == null) return false;
			object raw = FindRawZombie(ctx.Bound, ctx.BoardObject);
			if (raw == null || ModWaveApi.IsNonGameplayZombie(raw) || IsDeadOrDying(raw)) return false;
			object board = ctx.BoardObject;
			if (board == null) return false;
			// 撑杆精英2：穿梭仅在首次成功翻越植物后解锁；其它僵尸保持原行为。
			if (!MagicPoleVaultZombieContent.CanUseChuansuo(raw)) return false;
			int now = SpellSystem.GetCurrentTick(board);
			RoadblockRuntime rt = GetRt(raw, board);
			if (rt != null)
			{
				EnsureLoaded(raw, rt);
				if (now < rt.ShuttleNextTick) return false;
			}
			int row, col;
			ModPlantView pv = FindChuansuoTargetPlant(board, raw, out row, out col);
			return pv.IsValid;
		}

		private static void CastChuansuo(SpellContext ctx)
		{
			if (ctx == null) return;
			object board = ctx.TheBoard;
			object caster = RawZombieOf(ctx);
			if (board == null || caster == null) return;
			if (ModWaveApi.IsNonGameplayZombie(caster) || IsDeadOrDying(caster)) return;
			int now = SpellSystem.GetCurrentTick(board);
			RoadblockRuntime rt = GetRt(caster, board);
			if (rt == null) return;
			EnsureLoaded(caster, rt);
			if (now < rt.ShuttleNextTick) return;
			int row, col;
			ModPlantView plant = FindChuansuoTargetPlant(board, caster, out row, out col);
			if (!plant.IsValid) return;
			if (!MagicPoleVaultZombieContent.AllowOrFanoutChuansuo(board, caster)) return;
			float zx, footY;
			GetCasterFootDesign(board, caster, out zx, out footY);
			float footOffsetX = zx - Get(sPosX, caster, 0f);
			float cellLeft = ModNativeWorldApi.GridToDesignX(board, col, row);
			float cellW = CellWidth(board, row);
			// 动画脚底刚好越过植物左边界进入左侧相邻格（标准80px格宽约10px），不再深入下一格中心，避免位移过长。
			float pastFootX = cellLeft - Math.Max(1f, cellW * ChuansuoLandingMarginCells);
			SetZombiePositionDesignX(caster, pastFootX - footOffsetX); // mPosX保存对象原点，需扣回脚底偏移使脚底真正落到目标点
			// 接触时僵尸可能已进入本帧啃咬：走原版 StopEating 清目标并恢复行走动画，避免传送后仍停在啃咬姿态。
			if (IsEating(caster))
			{
				if (sStopEating != null) Invoke(caster, sStopEating);
				if (IsEating(caster)) { Set(sIsEating, caster, false); if (sUpdateAnimSpeed != null) Invoke(caster, sUpdateAnimSpeed); }
			}
			Set(sTargetPlant, caster, null);
			rt.ShuttleNextTick = now + ChuansuoCooldownTicks;
			rt.ShuttleFactor = Math.Max(0.05f, rt.ShuttleFactor * ChuansuoStepMultiplier);
			SetEntityString(caster, ShuttleFactorSaveKey, rt.ShuttleFactor.ToString("R", CultureInfo.InvariantCulture));
			float fx = (zx + pastFootX) * 0.5f;
			float fy = footY;
			AddGustFx(board, GustKind.Chuansuo, fx, fy, now, 45, cellW * 0.7f);
		}

		/// <summary>呼啸第 3 次施法后的自杀：先移除该僵尸全部法术绑定（亡语不再触发）与抽取法术，再走原版 DieNoLoot（无视防具/锁血）。</summary>
		private static void SelfDestruct(object board, object zombie)
		{
			if (board == null || zombie == null) return;
			try
			{
				SpellBindings.SpellBindingDetail[] details = SpellBindings.GetBindingDetails(board);
				for (int i = 0; i < details.Length; i++)
				{
					if (details[i] != null && details[i].RawTarget != null && ReferenceEquals(details[i].RawTarget, zombie))
						SpellBindings.Remove(board, details[i].Id);
				}
			}
			catch { }
			try { ZombieSpellRollModule.ClearSpellsForZombie(board, zombie); } catch { }
			try
			{
				RoadblockRuntime rt;
				if (sRuntime.TryGetValue(zombie, out rt) && rt != null)
				{
					rt.Wind.Clear();
					rt.SharedMultiplier = 0f;
					rt.SharedExpireTick = 0;
				}
			}
			catch { }
			bool died = false;
			if (sDieNoLoot != null)
			{
				try
				{
					sDieNoLoot.Invoke(zombie, new object[] { false });
					died = Get(sZombieDead, zombie, false);
				}
				catch { died = false; }
			}
			if (!died)
			{
				// 无头自检/无 mApp 兜底：直接置死亡位，不走伤害管线
				Set(sZombieDead, zombie, true);
				Set(sBodyHealth, zombie, 0);
			}
		}

		// ===================== 提速特效（风环 / 阵风） =====================

		private enum GustKind { Hufeng = 1, HufengSuXing = 2, Chuifei = 3, Chuansuo = 4 }

		private sealed class GustFx
		{
			public object Board;
			public int Kind;
			public float DesignX;
			public float DesignY;
			public int StartTick;
			public int DurationTicks;
			public float RadiusDesign;
		}

		private static readonly List<GustFx> sGustFx = new List<GustFx>();
		private static readonly object sFxGate = new object();
		private static int sFxDrawErrors;

		public struct WindFxState
		{
			public object Zombie;
			public float Multiplier;
		}

		private static void AddGustFx(object board, GustKind kind, float designX, float designY, int startTick, int durationTicks, float radiusDesign)
		{
			if (board == null) return;
			lock (sFxGate)
			{
				// 先清理明显过期的（按当前起始 tick 估算）
				if (sGustFx.Count > 128)
				{
					sGustFx.RemoveAll(f => f == null || startTick - f.StartTick > f.DurationTicks + 500);
					if (sGustFx.Count > 160) sGustFx.RemoveRange(0, sGustFx.Count - 160);
				}
				sGustFx.Add(new GustFx
				{
					Board = board, Kind = (int)kind, DesignX = designX, DesignY = designY,
					StartTick = startTick, DurationTicks = Math.Max(1, durationTicks), RadiusDesign = radiusDesign
				});
			}
		}

		internal static int GetGustFxCount(object board)
		{
			if (board == null) return 0;
			int n = 0;
			lock (sFxGate)
			{
				for (int i = 0; i < sGustFx.Count; i++)
					if (sGustFx[i] != null && ReferenceEquals(sGustFx[i].Board, board)) n++;
			}
			return n;
		}

		/// <summary>收集当前棋盘带有风环特效的僵尸（风行光环 / 呼啸共享加速生效中）。</summary>
		public static List<WindFxState> GetWindFxStates(object board)
		{
			List<WindFxState> result = new List<WindFxState>();
			if (board == null) return result;
			int now = SpellSystem.GetCurrentTick(board);
			ModZombieView[] views;
			try { views = ModSceneApi.GetZombies(board, false); } catch { return result; }
			for (int i = 0; i < views.Length; i++)
			{
				object z = views[i].Zombie;
				if (z == null) continue;
				RoadblockRuntime rt;
				if (!sRuntime.TryGetValue(z, out rt) || rt == null) continue;
				if (rt.Board == null || !ReferenceEquals(rt.Board, board)) continue;
				float mult = ComputeActiveBuff(rt, now);
				if (mult > 1.001f) result.Add(new WindFxState { Zombie = z, Multiplier = mult });
			}
			return result;
		}

		private static void DrawWorldFxCallback(ModDrawContext dc)
		{
			try
			{
				object board = dc != null && dc.Board != null ? dc.Board : ModSceneQuery.CurrentBoard();
				if (board == null) return;
				int tick = SpellSystem.GetCurrentTick(board);
				List<WindFxState> states = GetWindFxStates(board);
				for (int i = 0; i < states.Count; i++) DrawWindRing(board, states[i].Zombie, states[i].Multiplier, tick);
				DrawGustFx(board, tick);
			}
			catch (Exception ex)
			{
				if (sFxDrawErrors++ < 3) SpellLogger.Warn("[roadblock] wind fx draw exception: " + ex.Message);
			}
		}

		private static void DrawWindRing(object board, object zombie, float multiplier, int tick)
		{
			float x = 0f, y = 0f, w = 0f, h = 0f;
			bool ok = false;
			try { ok = ModVisualBoundsApi.TryGetEntityBounds(board, zombie, out x, out y, out w, out h) && w > 1f && h > 1f; }
			catch { ok = false; }
			if (!ok)
			{
				float dx = Get(sPosX, zombie, 0f);
				float dy = Get(sPosY, zombie, 0f);
				x = ModNativeWorldApi.DesignToScreenX(board, dx);
				y = ModNativeWorldApi.DesignToScreenY(board, dy);
				w = ModNativeWorldApi.DesignToScreenLength(board, DefaultCellWidth * 0.75f);
				h = ModNativeWorldApi.DesignToScreenLength(board, DefaultCellHeight * 0.8f);
			}
			int cx = (int)Math.Round(x + w * 0.5f);
			int cy = (int)Math.Round(y + h * 0.5f);
			float rx = Math.Max(14f, w * 0.44f);
			float ry = Math.Max(8f, h * 0.22f);
			int strength = (int)Math.Round(90 + 40 * Math.Min(1f, Math.Max(0f, multiplier - 1f)));
			byte alphaOuter = (byte)Math.Max(0, Math.Min(255, 90 + strength));
			byte alphaInner = (byte)Math.Max(0, Math.Min(255, 70 + strength));
			for (int ring = 0; ring < 2; ring++)
			{
				float scale = ring == 0 ? 1f : 0.66f;
				float baseAngle = tick * (ring == 0 ? 0.085f : -0.12f) + ring * 1.7f;
				SexyColor color = ring == 0 ? new SexyColor(168, 232, 208, alphaOuter) : new SexyColor(230, 255, 244, alphaInner);
				for (int arc = 0; arc < 3; arc++)
					DrawEllipseArc(cx, cy, rx * scale, ry * scale, baseAngle + arc * 2.094f, 1.0f, 6, ring == 0 ? 2 : 1, color);
			}
			// 上方小风旋
			int swirlY = cy - (int)Math.Round(ry) - 6;
			int swirlPhase = (tick / 3) % 12;
			for (int k = 0; k < 2; k++)
			{
				int ox = cx - 9 + swirlPhase + k * 14;
				int oy = swirlY - k * 3;
				ModDrawApi.DrawLine(ox, oy, ox + 7, oy - 3, 1, new SexyColor(200, 245, 230, (byte)(160 - k * 50)));
				ModDrawApi.DrawLine(ox + 7, oy - 3, ox + 11, oy, 1, new SexyColor(200, 245, 230, (byte)(150 - k * 50)));
			}
		}

		private static void DrawGustFx(object board, int tick)
		{
			GustFx[] snapshot;
			lock (sFxGate)
			{
				snapshot = sGustFx.ToArray();
			}
			for (int i = 0; i < snapshot.Length; i++)
			{
				GustFx fx = snapshot[i];
				if (fx == null || !ReferenceEquals(fx.Board, board)) continue;
				int age = tick - fx.StartTick;
				if (age < 0 || age > fx.DurationTicks)
				{
					lock (sFxGate) { if (age > fx.DurationTicks) sGustFx.Remove(fx); }
					continue;
				}
				float p = Math.Max(0f, Math.Min(1f, age / (float)fx.DurationTicks));
				float px = ModNativeWorldApi.DesignToScreenX(board, fx.DesignX);
				float py = ModNativeWorldApi.DesignToScreenY(board, fx.DesignY);
				float drift = ModNativeWorldApi.DesignToScreenLength(board, 60f) * p; // 风向左吹
				float radius = Math.Max(8f, ModNativeWorldApi.DesignToScreenLength(board, fx.RadiusDesign));
				int cx = (int)Math.Round(px - drift);
				int cy = (int)Math.Round(py);
				byte alpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(210 * (1f - p))));
				if (alpha <= 6) continue;
				SexyColor color = new SexyColor(196, 244, 228, alpha);
				float start = tick * 0.12f + fx.Kind * 0.9f;
				for (int arc = 0; arc < 3; arc++)
				{
					float scale = radius * (1f - arc * 0.22f);
					DrawEllipseArc(cx - arc * 4, cy + arc * 2, scale, scale * 0.36f, start + arc * 1.8f, 1.25f, 7, arc == 0 ? 2 : 1, color);
				}
				for (int dot = 0; dot < 3; dot++)
				{
					int dx = cx - (int)(radius * 0.7f) + dot * 9;
					int dy = cy - 4 - dot * 2 + (int)(Math.Sin(tick * 0.2f + dot) * 3);
					ModUIPaint.Circle(dx, dy, 1, new SexyColor(230, 252, 244, (byte)Math.Max(0, alpha - 40)));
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
	}
}
