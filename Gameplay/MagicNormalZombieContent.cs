// ============================================================================
// 内容侧：设计文档「普通僵尸」组（本体 + 精英怪1/2）特性与关联法术
//
// 本文件全部位于内容工程 MagicEdition.dll，不修改宿主 MOD 系统与魔法版支持库 API。
// 依据《植物大战僵尸改版设计文档.xlsx》「僵尸」A4:E7 与「法术汇总」A4:J7：
//   本体：到达 1/3 临界值后不进入原版死亡动画，锁血为 1/3、保持 idle 不啃食不前进 3s，
//         3s 后交回原版伤害管线进入死亡动画（原版临界值 = 本体血量 < 1/3 最大血量）
//   精英怪1：点数1，淡紫色渲染，血量提升为370，保留本体特性
//            法术：尸界唤生、小鬼闹市、僵尸闹市
//   精英怪2：点数2，深橙色渲染，断手后速度加快4倍
//            法术：点火
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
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
		public const string SummonedImpId = "magic_edition:normal_zombie_imp_summoned";
		public const string SummonedEliteId = "magic_edition:normal_zombie_elite_summoned";

		public const string SpellSummonNormal = "magic_edition:shijie_huansheng";
		public const string SpellImpMarket = "magic_edition:xiaogui_naoshi";
		public const string SpellZombieMarket = "magic_edition:jiangshi_naoshi";
		public const string SpellIgnite = "magic_edition:dianhuo";
		public const string BurnStatusId = "magic_edition:ignite_burn";
		public const string RecipeZombieMarket = "magic_edition:fusion_jiangshi_naoshi";

		// 宿主逻辑频率 TodLibConstants.TICKS_PER_SECOND = 100（1s = 100 ticks）
		public const int TicksPerSecond = 100;
		public const int CriticalStunTicks = 3 * TicksPerSecond; // 发呆 3s = 300 ticks
		public const int BurnDurationTicks = 3 * TicksPerSecond; // 着火持续 3s = 300 ticks
		public const int BurnTickIntervalTicks = 100; // 文档直接指定每 100 ticks 扣血
		public const float BurnHealthPercent = 0.15f;
		public const int ImpSummonIntervalTicks = 300; // 文档直接指定每 300 ticks 召唤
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
		private static readonly object sPhaseDying = sZombieT != null && sZombieT.Assembly.GetType("Lawn.ZombiePhase") != null
			? Enum.Parse(sZombieT.Assembly.GetType("Lawn.ZombiePhase"), "PHASE_ZOMBIE_DYING") : null;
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

		[ThreadStatic] private static SpellBindingTriggers sLastBindingTrigger;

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
		public static object GetEatingPlant(object zombie) { return sTargetPlant != null ? sTargetPlant.GetValue(zombie) : null; }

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

		public static void Initialize()
		{
			RegisterStatuses();
			RegisterSpells();
			RegisterRecipes();
			RegisterArchetypes();
		}

		public static void Shutdown()
		{
			try { ModVanillaObjectApi.UnregisterZombieBehaviour((int)ZombieType.ZOMBIE_NORMAL); } catch { }
			foreach (string id in new string[] { Elite1Id, Elite2Id, SummonedNormalId, SummonedImpId, SummonedEliteId })
			{
				try { ModContentRegistry.UnregisterZombieArchetype(id); } catch { }
			}
			try { SpellFusion.UnregisterRecipe(RecipeZombieMarket); } catch { }
			foreach (string id in new string[] { SpellSummonNormal, SpellImpMarket, SpellZombieMarket, SpellIgnite })
			{
				try { MagicSpellCatalog.Unregister(id); } catch { }
			}
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellSummonNormal)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellImpMarket)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellZombieMarket)); } catch { }
			try { SpellBindings.UnregisterPersistFactory(BindingPersistId(SpellIgnite)); } catch { }
			try { ModStatusRegistry.UnregisterStatus(BurnStatusId); } catch { }
			try { EliteWavesApi.RemoveByOwner(OwnerId); } catch { }
		}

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
		}

		private static void RegisterSpells()
		{
			// 尸界唤生：亡语召唤非精英普通僵尸，特效模仿墓碑钻出僵尸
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
					object z = SummonAt(ctx, SummonedNormalId, origin, false, 0f);
					if (z != null) RiseFromGrave(z, ctx, origin);
				})
			});

			// 小鬼闹市：每 300 ticks 召唤非精英小鬼僵尸（血量百分比跟随召唤者），消耗自身 10% 当前血量
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellImpMarket, Name = "小鬼闹市",
				School = SpellSchoolKind.Spirit, SchoolId = "undead",
				Weight = 1f, Power = 1f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new CurrentHealthPercentCost(SummonHealthCostPercent),
				Effect = new ActionEffect(ctx =>
				{
					ZombieOrigin origin = OriginOf(ctx);
					SummonAt(ctx, SummonedImpId, origin, true, 1f);
				})
			});

			// 僵尸闹市：尸界唤生+小鬼闹市合成；亡语召唤可能为精英的普通僵尸，定时召唤效果同小鬼闹市
			MagicSpellCatalog.Register(new SpellDefinition
			{
				OwnerId = OwnerId, Id = SpellZombieMarket, Name = "僵尸闹市",
				School = SpellSchoolKind.Spirit, SchoolId = "undead",
				Weight = 0.2f, Power = 1.5f,
				UsableBy = SpellUsageFlags.Zombie, Activation = SpellActivationMode.Passive,
				Targeting = SpellTargetingMode.None,
				Cost = new CurrentHealthPercentCost(SummonHealthCostPercent),
				Effect = new ActionEffect(ctx =>
				{
					ZombieOrigin origin = OriginOf(ctx);
					if (sLastBindingTrigger == SpellBindingTriggers.Death)
					{
						string id = PickEliteSummonId();
						bool grave = id == SummonedNormalId;
						object z = SummonAt(ctx, id, origin, true, 0f);
						if (z != null && grave) RiseFromGrave(z, ctx, origin);
					}
					else
					{
						SummonAt(ctx, SummonedImpId, origin, true, 1f);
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
				EnableOnBinding = true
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
				OwnerId = OwnerId, Id = "normal_zombie_imp_summoned", Name = "小鬼僵尸（召唤）",
				BaseZombieType = (int)ZombieType.ZOMBIE_IMP,
				ZombiePoints = 0, ElitePoints = 0, ZombieWeight = 0,
				Behaviour = normalBehaviour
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
				if (theCtx == null) return;
				// 读档重建僵尸实例时 OnSpawn 会重新触发，从实体 KV 恢复临界发呆状态
				theCtx.Data = LoadCriticalStun(theCtx);
				theCtx.CustomFloat = GetVelX(theCtx.Zombie);
			}

			public override void OnDeath(ModZombieContext theCtx)
			{
				ClearCriticalStun(theCtx);
			}

			public override bool OnTakeDamage(ModZombieContext theCtx, ref int theDamage, ref uint theDamageFlags)
			{
				if (theCtx == null || theCtx.Zombie == null) return false;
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
				if (theCtx == null || theCtx.Zombie == null || theCtx.IsDead || IsDeadOrDying(theCtx.Zombie)) return;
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
			public override void OnSpawn(ModZombieContext theCtx)
			{
				base.OnSpawn(theCtx);
				BindSpell(theCtx, SpellSummonNormal, SpellBindingTriggers.Death);
				BindSpell(theCtx, SpellImpMarket, SpellBindingTriggers.Interval, ImpSummonIntervalTicks);
				BindSpell(theCtx, SpellZombieMarket, SpellBindingTriggers.Death | SpellBindingTriggers.Interval, ImpSummonIntervalTicks);
			}
		}

		private sealed class NormalZombieElite2Behaviour : NormalZombieBehaviour
		{
			public NormalZombieElite2Behaviour(ModZombieBehaviour baseBehaviour) { }
			public override void OnSpawn(ModZombieContext theCtx)
			{
				base.OnSpawn(theCtx);
				BindSpell(theCtx, SpellIgnite, SpellBindingTriggers.ConditionPoll, condition: IgniteCondition, maxCasts: IgniteMaxCasts);
			}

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
			if (raw == null || !IsEating(raw)) return false;
			object plant = GetEatingPlant(raw);
			return plant != null && !ModStatusRegistry.HasStatus(plant, BurnStatusId);
		}

		// ===================== 绑定 / 召唤辅助 =====================

		private static string BindingPersistId(string spellId) { return "magic_edition:normal_zombie:" + spellId; }

		private static SpellBindingHandle BindSpell(ModZombieContext ctx, string spellId, SpellBindingTriggers triggers,
			int intervalTicks = 0, Func<SpellBindingContext, bool> condition = null, int maxCasts = 0)
		{
			if (ctx == null || ctx.Board == null || ctx.Zombie == null) return null;
			SpellDefinition def = MagicSpellCatalog.Get(spellId);
			if (def == null) return null;
			SpellTarget target = FindTarget(ctx.Board, ctx.Zombie);
			if (!target.IsValid) return null;
			string persistId = BindingPersistId(spellId);
			SpellBindingOptions opts = new SpellBindingOptions
			{
				Triggers = triggers,
				IntervalTicks = intervalTicks,
				MaxCasts = maxCasts,
				PersistId = persistId,
				PersistAcrossSave = true,
				BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; }
			};
			if (condition != null) opts.Conditions.Add(condition);
			SpellBindings.RegisterPersistFactory(persistId, rc => new SpellBindingOptions
			{
				Triggers = triggers,
				IntervalTicks = intervalTicks,
				MaxCasts = maxCasts,
				PersistId = persistId,
				PersistAcrossSave = true,
				BeforeCast = c => { sLastBindingTrigger = c != null ? c.Trigger : SpellBindingTriggers.None; },
				Conditions = condition != null ? new List<Func<SpellBindingContext, bool>> { condition } : new List<Func<SpellBindingContext, bool>>()
			});
			if ((triggers & SpellBindingTriggers.Death) != 0) return SpellBindings.BindOnDeath(ctx.Board, target, def, opts);
			if ((triggers & SpellBindingTriggers.Interval) != 0) return SpellBindings.BindInterval(ctx.Board, target, def, Math.Max(1, intervalTicks), opts);
			if ((triggers & SpellBindingTriggers.ConditionPoll) != 0) return SpellBindings.BindWhen(ctx.Board, target, def, condition, 10, opts);
			return SpellBindings.Bind(ctx.Board, target, def, opts);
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
			if (target.IsValid && target.Kind == SpellEntityKind.Zombie && target.Zombie.Zombie != null) return target.Zombie.Zombie;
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

		private struct ZombieOrigin
		{
			public int Row;
			public int Col;
			public float Health;
			public int MaxHealth;
			public bool Valid;
		}

		private static ZombieOrigin OriginOf(SpellContext ctx)
		{
			ZombieOrigin o = new ZombieOrigin { Row = ctx != null && ctx.Cast != null && ctx.Cast.Aim.Valid ? ctx.Cast.Aim.Row : -1, Col = -1 };
			object raw = RawZombieOf(ctx);
			if (raw == null) return o;
			try
			{
				FieldInfo rowF = sZombieT.GetField("mRow", BindingFlags.Public | BindingFlags.Instance);
				FieldInfo xF = sZombieT.GetField("mPosX", BindingFlags.Public | BindingFlags.Instance);
				if (rowF != null) o.Row = Convert.ToInt32(rowF.GetValue(raw));
				float x = xF != null ? Convert.ToSingle(xF.GetValue(raw)) : 0f;
				o.Health = GetHealth(raw);
				o.MaxHealth = GetMaxHealth(raw);
				o.Valid = o.Row >= 0;
				object board = ctx.TheBoard;
				o.Col = ModNativeWorldApi.DesignPixelToGridX(board, x, 0f);
				if (o.Col < 0) o.Col = 0;
			}
			catch { o.Valid = o.Row >= 0; }
			return o;
		}

		private static string PickEliteSummonId()
		{
			int roll = new Random().Next(3);
			if (roll == 0) return Elite1Id;
			if (roll == 1) return Elite2Id;
			return SummonedNormalId;
		}

		private static object SummonAt(SpellContext ctx, string archetypeId, ZombieOrigin origin, bool followHealthPercent, float percent)
		{
			if (ctx == null || ctx.TheBoard == null) return null;
			int arch = ModContentRegistry.GetZombieArchetypeId(archetypeId);
			if (arch <= 0) return null;
			int row = origin.Row >= 0 ? origin.Row : 0;
			int col = origin.Col >= 0 ? origin.Col : 0;
			int px = ModNativeWorldApi.GridToDesignX(ctx.TheBoard, col, row);
			object z = ModContentRegistry.SpawnZombieAt(ctx.TheBoard, row, px, arch);
			if (z == null) return null;
			if (followHealthPercent && origin.MaxHealth > 0)
			{
				int max = Math.Max(1, (int)Math.Round(origin.MaxHealth * percent));
				int hp = Math.Max(1, Math.Min(max, (int)Math.Round(origin.Health * percent)));
				SetHealth(z, hp, max);
			}
			return z;
		}

		private static void RiseFromGrave(object zombie, SpellContext ctx, ZombieOrigin origin)
		{
			if (zombie == null || ctx == null) return;
			int col = origin.Col >= 0 ? origin.Col : 0;
			int row = origin.Row >= 0 ? origin.Row : 0;
			Invoke(zombie, sRiseFromGrave, col, row);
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
				if (!t.IsValid || !t.CanDamage) return false;
				int cost = Cost(theCast, t);
				return cost <= 0 || t.Health > cost;
			}

			public override bool TryPay(object theBoard, SpellCast theCast)
			{
				if (!CanAfford(theBoard, theCast)) return false;
				SpellTarget t = Caster(theCast);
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
