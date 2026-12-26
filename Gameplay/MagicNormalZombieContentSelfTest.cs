// ============================================================================
// 内容侧自检：普通僵尸本体与精英怪的 1/3 临界锁血 / idle 3s / 实体 KV 存档恢复 /
// 原版死亡动画交接，以及精英怪原型、法术、合成配方、植物着火状态注册。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using Lawn;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	internal static class MagicNormalZombieContentSelfTest
	{
		public static void Register()
		{
			MagicSelfTest.RegisterExternalSuite("normal-zombie (content)", RunTests);
		}

		private static ModZombieBehaviour Behaviour()
		{
			MethodInfo m = typeof(ModVanillaObjectApi).GetMethod("ZombieFor", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			return m != null ? m.Invoke(null, new object[] { (int)ZombieType.ZOMBIE_NORMAL }) as ModZombieBehaviour : null;
		}

		private static ModZombieContext Context(object zombie)
		{
			MethodInfo m = typeof(ModContentRegistry).GetMethod("GetZombieContext", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			return m != null ? m.Invoke(null, new object[] { zombie }) as ModZombieContext : null;
		}

		private static int Int(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null ? Convert.ToInt32(f.GetValue(obj)) : -1;
		}

		private static float Float(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null ? Convert.ToSingle(f.GetValue(obj)) : -1f;
		}

		private static bool Bool(object obj, string field)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			return f != null && f.GetValue(obj) is bool && (bool)f.GetValue(obj);
		}

		private static void Set(object obj, string field, object value)
		{
			FieldInfo f = obj == null ? null : obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
			if (f != null) f.SetValue(obj, value);
		}

		private static void RunTests()
		{
			// 主用例 A11/A12 会按 owner 清理法术目录，重入内容侧注册后验证（同 owner 覆盖幂等）
			MagicNormalZombieContent.Initialize();
			object board = MagicSelfTest.NewBoard(0);
			ModZombieBehaviour beh = Behaviour();
			object z = MagicSelfTest.AddZombie(board, 270, 1, 300f, 200f, 9801);
			Set(z, "mHasHead", true);
			Set(z, "mHasArm", true);
			ModZombieContext ctx = Context(z);
			if (ctx != null) beh.OnSpawn(ctx);
			int damage = 20;
			uint flags = 0U;

			// ---- NZ01 非临界伤害不触发临界，返回 false 让原版正常结算 ----
			bool cancelNormal = beh.OnTakeDamage(ctx, ref damage, ref flags);
			MagicSelfTest.Check("NZ01 non-critical damage passes through (hp=270, -20 -> threshold=90)",
				ctx != null && !cancelNormal && damage == 20 && MagicNormalZombieContent.CriticalThreshold(270) == 90 && !MagicNormalZombieContent.IsAtCritical(z));

			// ---- NZ02 到达 1/3 临界点：取消本次伤害、锁血为 90、不进入原版死亡动画 ----
			int hpBefore = MagicNormalZombieContent.GetHealth(z);
			Set(z, "mBodyHealth", 100);
			damage = 20;
			bool cancelCritical = beh.OnTakeDamage(ctx, ref damage, ref flags);
			bool nz02 = cancelCritical && MagicNormalZombieContent.GetHealth(z) == 90
				&& !MagicNormalZombieContent.IsDeadOrDying(z) && Bool(z, "mHasHead") && !MagicNormalZombieContent.IsAtCritical(z);
			MagicSelfTest.Check("NZ02 reaching 1/3 locks hp=90, cancels damage, keeps head and skips vanilla death anim [before=" + hpBefore + "]", nz02);

			// ---- NZ03 发呆期间大伤害同样被取消，血量恒为 90、不前进不啃食 ----
			int big = 1800;
			bool cancelDuringStun = beh.OnTakeDamage(ctx, ref big, ref flags);
			beh.OnUpdate(ctx);
			bool nz03 = cancelDuringStun && MagicNormalZombieContent.GetHealth(z) == 90
				&& Math.Abs(Float(z, "mVelX")) < 0.0001f && !Bool(z, "mIsEating");
			MagicSelfTest.Check("NZ03 stun locks hp to 1/3, ignores 1800 damage, no movement/eating", nz03);

			// ---- NZ04 临界发呆状态经实体 KV 随存档保存，读档 OnSpawn 重建后恢复剩余 ticks 与定身 X ----
			string saved = ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1");
			string[] kvParts = saved != null ? saved.Split(';') : new string[0];
			float savedX;
			ctx.Data = null;
			beh.OnSpawn(ctx); // 模拟读档重建实例
			bool restored = kvParts.Length == 2 && kvParts[0] == "299"
				&& float.TryParse(kvParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out savedX)
				&& Math.Abs(savedX - 300f) < 0.0001f
				&& ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1") == saved
				&& ctx.Data != null;
			MagicSelfTest.Check("NZ04 critical stun persisted via entity KV and restored on reload [kv=" + saved + "]", restored);

			// ---- NZ05 发呆 3s（300 ticks，含上面 1 tick）= 299 次仍存活，第 300 次交回原版死亡动画 ----
			for (int i = 0; i < MagicNormalZombieContent.CriticalStunTicks - 2; i++) beh.OnUpdate(ctx);
			bool beforeExpiry = !MagicNormalZombieContent.IsDeadOrDying(z)
				&& MagicNormalZombieContent.GetHealth(z) == 90
				&& Math.Abs(ctx.X - 300f) < 0.0001f;
			beh.OnUpdate(ctx);
			bool afterExpiry = MagicNormalZombieContent.IsDeadOrDying(z) && MagicNormalZombieContent.GetHealth(z) == 0
				&& ModSaveApi.GetEntityData(z, "magic_edition:critical_stun.v1") == null;
			MagicSelfTest.Check("NZ05 idle 3s then hands off to vanilla death animation at 300 ticks and clears KV", beforeExpiry && afterExpiry);

			// ---- NZ06 内容侧注册完整：4 法术、合成配方、植物着火状态、本体/精英原型 ----
			bool spells = MagicSpellCatalog.Get(MagicNormalZombieContent.SpellSummonNormal) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellImpMarket) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellZombieMarket) != null
				&& MagicSpellCatalog.Get(MagicNormalZombieContent.SpellIgnite) != null;
			bool recipe = Array.Exists(SpellFusion.GetRecipes(), r => r != null && r.Id == MagicNormalZombieContent.RecipeZombieMarket);
			bool status = ModStatusRegistry.GetStatusDefinition(MagicNormalZombieContent.BurnStatusId) != null;
			bool archetypes = ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedNormalId) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedImpId) > 0
				&& ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.SummonedEliteId) > 0;
			MagicSelfTest.Check("NZ06 content registration (4 spells/fusion recipe/plant burn status/5 archetypes)", spells && recipe && status && archetypes);

			// ---- NZ07 两种精英怪已注册为全局兜底允许精英，所有未单独设白名单的关卡均可出 ----
			string[] defaultAllowed = EliteWavesApi.GetDefaultAllowedIds();
			bool eliteSpawn = Array.IndexOf(defaultAllowed, MagicNormalZombieContent.Elite1Id) >= 0
				&& Array.IndexOf(defaultAllowed, MagicNormalZombieContent.Elite2Id) >= 0
				&& ModContentRegistry.GetElitePoints(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite1Id)) == 1
				&& ModContentRegistry.GetElitePoints(ModContentRegistry.GetZombieArchetypeId(MagicNormalZombieContent.Elite2Id)) == 2;
			MagicSelfTest.Check("NZ07 elite1/elite2 registered in global default allowed pool for all levels", eliteSpawn);
		}
	}
}
