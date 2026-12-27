using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Lawn.Modding;
using MagicEdition.Spells;
using Newtonsoft.Json.Linq;

namespace MagicEdition.Gameplay
{
	/// <summary>对局编排：生命周期、tick、伤害打断、反应联动、跨局进度、运行态存档快照与读档重建。</summary>
	public static class MagicGameplay
	{
		public const string RuntimeSaveKey = "magic.runtime.v1";
		public const int RuntimeSchemaVersion = 1;
		private static bool sBound;
		private static int sRestoreClock;
		private static object sObservedBoard;
		private static object sReadyBoard;
		private static string sReadyProfilePath;
		private static IDisposable sBoardStep;
		public static event Action<object> BoardExited;
		private static readonly ConditionalWeakTable<object, object> sWinRewarded = new ConditionalWeakTable<object, object>();
		public static int LastSnapshotBytes;
		public static int SnapshotSaveCount, SnapshotLoadCount;
		public static string LastSnapshotError = string.Empty;
		public static void SetClockForTests(int frame) { sRestoreClock = frame; }
		public static void SetObservedBoardForTests(object board) { sObservedBoard = board; }

		// 非实战僵尸（关卡预览 mFromWave=-2 / UI 展示 -3）统一用宿主 MOD API：ModWaveApi.IsNonGameplayZombie(object)。

		// ================= 生命周期 =================
		public static void BindEvents()
		{
			if (sBound) return;
			sBound = true;
			ModEvents.UpdateFrame += OnUpdateFrame;
			sBoardStep = ModHooks.AddPostfix<ModUpdateGameObjectsArgs>(ModHookNames.UpdateGameObjects, OnBoardStep);
			ModLevelEventApi.LevelStarted += OnLevelStarted;
			ModLevelEventApi.LevelLoaded += OnLevelLoaded;
			ModLevelEventApi.LevelWon += OnLevelWon;
			ModLevelEventApi.LevelLost += OnLevelLost;
			SpellSystem.SpellCastCompleted += OnSpellCastCompleted;
			SpellSystem.SpellEffectApplied += OnSpellEffectApplied;
			SpellSystem.ObstaclePlaced += OnObstaclePlaced;
			SpellSystem.ObstacleRemoved += OnObstacleRemoved;
			ModZombieDamageApi.ZombieTakingDamage += OnZombieTakingDamage;
			ModPlantDamageApi.PlantTakingDamage += OnPlantTakingDamage;
			ModEvents.ModUnloading += OnAnyModUnloading;
			ModSaveEvents.BoardSaving += OnBoardSaving;
			ModProfileEvents.ProfileDeleting += OnProfileDeleting;
			ModProfileEvents.ActiveProfileChanged += OnActiveProfileChanged;
			ModEvents.ModsLoaded += OnModsLoaded;
			ModEvents.ModReloaded += OnModReloaded;
			ModLevelEventApi.ZombieDied += OnZombieDied;
			ModLevelEventApi.PlantDied += OnPlantDied;
			ModLevelEventApi.PlantAdded += OnPlantSpawned;
			ModLevelEventApi.ZombieAdded += OnZombieSpawned;
			ModLevelEventApi.ProjectileHit += OnProjectileHit;
			ModLevelEventApi.PlantProducedSun += OnPlantProducedSun;
			ModLevelEventApi.PlantRemoved += OnPlantRemoved;
			try { SpellFusion.Initialize(); ZombieSpellRollModule.Initialize(); } catch (Exception ex) { SpellLogger.Warn("fusion/roll init exception isolated: " + ex.Message); }
			try { ZombieSpellStarRenderer.Initialize(); } catch (Exception ex) { SpellLogger.Warn("zombie spell star init exception isolated: " + ex.Message); }
			// 对局中热加载时，当前棋盘已经错过了 LevelStarted。
			AttachCurrentGame(ModSceneQuery.CurrentBoard());
		}

		// 宿主没有提供公开的场景查询。暂停、模态窗口会阻止按钮交互，但不会结束对局。
		private static readonly Type BoardType = typeof(ModSceneQuery).Assembly.GetType("Lawn.Board");
		private static readonly FieldInfo BoardApp = BoardType?.GetField("mApp");
		private static readonly FieldInfo BoardPaused = BoardType?.GetField("mPaused");
		private static readonly FieldInfo GameScene = BoardApp?.FieldType.GetField("mGameScene");
		private static readonly PropertyInfo BoardSettled = BoardType?.GetProperty("ModSettled", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		private static bool IsPlaying(object board)
		{
			object app = BoardApp?.GetValue(board);
			return app != null && GameScene?.GetValue(app)?.ToString() == "SCENE_PLAYING";
		}

		internal static void AttachCurrentGame(object board)
		{
			if (board == null || !IsPlaying(board) || BoardSettled?.GetValue(board) is true) return;
			ObserveBoard(board);
			MagicProfileStore.ApplyPersistentResources(board);
			MarkBoardReady(board);
		}

		public static void UnbindEvents()
		{
			if (!sBound) return;
			sBound = false;
			sBoardStep?.Dispose();
			sBoardStep = null;
			sReadyBoard = sObservedBoard = null;
			sReadyProfilePath = null;
			try
			{
				ModEvents.UpdateFrame -= OnUpdateFrame;
				ModLevelEventApi.LevelStarted -= OnLevelStarted;
				ModLevelEventApi.LevelLoaded -= OnLevelLoaded;
				ModLevelEventApi.LevelWon -= OnLevelWon;
				ModLevelEventApi.LevelLost -= OnLevelLost;
				SpellSystem.SpellCastCompleted -= OnSpellCastCompleted;
				SpellSystem.SpellEffectApplied -= OnSpellEffectApplied;
				SpellSystem.ObstaclePlaced -= OnObstaclePlaced;
				SpellSystem.ObstacleRemoved -= OnObstacleRemoved;
				ModZombieDamageApi.ZombieTakingDamage -= OnZombieTakingDamage;
				ModPlantDamageApi.PlantTakingDamage -= OnPlantTakingDamage;
				ModEvents.ModUnloading -= OnAnyModUnloading;
				ModSaveEvents.BoardSaving -= OnBoardSaving;
				ModProfileEvents.ProfileDeleting -= OnProfileDeleting;
				ModProfileEvents.ActiveProfileChanged -= OnActiveProfileChanged;
				ModEvents.ModsLoaded -= OnModsLoaded;
				ModEvents.ModReloaded -= OnModReloaded;
				ModLevelEventApi.ZombieDied -= OnZombieDied;
				ModLevelEventApi.PlantDied -= OnPlantDied;
				ModLevelEventApi.PlantAdded -= OnPlantSpawned;
				ModLevelEventApi.ZombieAdded -= OnZombieSpawned;
				ModLevelEventApi.ProjectileHit -= OnProjectileHit;
				ModLevelEventApi.PlantProducedSun -= OnPlantProducedSun;
				ModLevelEventApi.PlantRemoved -= OnPlantRemoved;
				ZombieSpellStarRenderer.Shutdown();
			}
			catch { }
		}

		private static void OnModsLoaded(object sender, ModsLoadedEventArgs e) => ZombieSpellRollModule.Initialize();
		private static void OnModReloaded(object sender, ModLifecycleEventArgs e)
		{
			// 失败回滚时宿主也可能已重新发布旧版。
			if (string.Equals(e?.Mod?.Id, "elite_waves", StringComparison.OrdinalIgnoreCase))
				ZombieSpellRollModule.Initialize();
		}

		/// <summary>第三方 MOD 卸载/热重载：按 Owner 清理其拦截器、反应规则、法术定义、自动施法代理与事件订阅（法术系统“归属自动清理”）。</summary>
		internal static void OnAnyModUnloading(object sender, ModLifecycleEventArgs e)
		{
			string id = e != null && e.Mod != null ? e.Mod.Id : null;
			if (string.IsNullOrEmpty(id) || string.Equals(id, MagicContent.Owner, StringComparison.OrdinalIgnoreCase)) return;
			if (string.Equals(id, "elite_waves", StringComparison.OrdinalIgnoreCase))
				ZombieSpellRollModule.DetachEliteWaves();
			try { ResourceRegistry.RemoveByOwner(id); } catch { }
			try { ModStatusRegistry.UnregisterStatusesByOwner(id); } catch { }
			try { SpellInterceptorPipeline.RemoveByOwner(id); } catch { }
			try { ReactionRegistry.RemoveHandlersByOwner(id); } catch { }
			try { MagicSpellCatalog.RemoveByOwner(id); } catch { }
			try { SpellSchoolRegistry.RemoveByOwner(id); } catch { }
			try { SpellAutoCastApi.UnregisterByOwner(id); } catch { }
			try { SpellBindings.RemoveByOwner(id); } catch { }
			try { SpellAttachments.RemoveByOwner(id); } catch { }
			try { MagicLoc.RemoveOwner(id); } catch { }
			try { SpellVfxStyleRegistry.RemoveByOwner(id); } catch { }
			try { SpellSystem.RemoveHandlersByOwner(id); } catch { }
			try { ModContentRegistry.UnregisterByOwner(id); } catch { }
			try { ModGridItemApi.ClearGridItemsByOwner(id); } catch { }
			try { ModCoinApi.ClearCoinsByOwner(id); } catch { }
			try { SpellFusion.RemoveRecipesByOwner(id); } catch { }
			try { ZombieSpellRollModule.RemoveByOwner(id); } catch { }
		}

		private static void ObserveBoard(object board)
		{
			object previous = sObservedBoard;
			if (ReferenceEquals(previous, board)) return;
			sObservedBoard = board;
			if (previous == null) return;
			// 直接退回主菜单或重开不一定会收到 LevelLost。
			if (ReferenceEquals(previous, sReadyBoard))
			{
				SyncProfileIfReady(previous);
				MagicProfileStore.Save();
			}
			ClearBoardRuntime(previous);
		}

		private static void MarkBoardReady(object board)
		{
			ResourceRegistry.Tick(board, SpellSystem.GetCurrentTick(board));
			sReadyProfilePath = MagicProfileStore.PathInUse;
			sReadyBoard = board;
		}

		public static void SyncProfileIfReady(object board)
		{
			// 切档事件可能先于旧棋盘销毁，旧棋盘的资源不能写入新玩家档案。
			if (board != null && ReferenceEquals(board, sReadyBoard) &&
				string.Equals(sReadyProfilePath, MagicProfileStore.PathInUse, StringComparison.OrdinalIgnoreCase))
				MagicProfileStore.SyncPersistentResources(board);
		}

		private static void OnUpdateFrame(object sender, ModFrameEventArgs e)
		{
			ObserveBoard(ModSceneQuery.CurrentBoard());
			if (sObservedBoard != null) MagicUI.UpdateGameChrome();
		}

		// 仅实体模拟实际完成一步后推进。选卡、暂停与 UI 刷新不累计战斗时间。
		internal static void OnBoardStep(ModUpdateGameObjectsArgs step)
		{
			object board = step.Instance;
			if (board == null || !ReferenceEquals(board, sReadyBoard) || step.Canceled || ModUIApi.IsGamePausedByUI ||
				BoardPaused?.GetValue(board) is true || !IsPlaying(board)) return;
			try
			{
				int now = SpellSystem.GetCurrentTick(board) + 1;
				// 每个子系统独立隔离异常：任一子系统（资源/自动施法/法术 tick/绑定轮询/合成/抽法术）出错不得阻断后续子系统（尤其是条件轮询点火、定时召唤与绑定合成）。
				try { ResourceRegistry.Tick(board, now); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep ResourceRegistry.Tick exception isolated: " + ex); }
				try { SyncDeclarativeAutoCasts(board); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep SyncDeclarativeAutoCasts exception isolated: " + ex); }
				try { SpellSystem.Tick(board, now); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep SpellSystem.Tick exception isolated: " + ex); }
				try { SpellBindings.Tick(board); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep SpellBindings.Tick exception isolated: " + ex); }
				try { SpellFusion.Tick(board); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep SpellFusion.Tick exception isolated: " + ex); }
				try { ZombieSpellRollModule.Tick(board); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep ZombieSpellRollModule.Tick exception isolated: " + ex); }
				try { SpellSystem.FlushDeferred(board); } catch (Exception ex) { SpellLogger.Warn("OnBoardStep SpellSystem.FlushDeferred exception isolated: " + ex); }
				if (now % 120 == 0 && ReferenceEquals(board, sReadyBoard))
				{
					SyncProfileIfReady(board);
					MagicProfileStore.Save();
				}
			}
			catch (Exception ex) { SpellLogger.Warn("OnBoardStep exception isolated: " + ex.Message); }
		}

		private static void OnLevelStarted(object sender, ModBoardEventArgs e)
		{
			object board = e != null ? e.Board : null;
			if (board == null) return;
			ObserveBoard(board);
			sReadyBoard = null;
			try
			{
				ZombieSpellRollModule.Initialize();
				StartFresh(board);
				MarkBoardReady(board);
				MagicUI.HandleLevelBoundary();
			}
			catch (Exception ex) { SpellLogger.Warn("LevelStarted reset exception: " + ex.Message); }
		}

		private static void OnBoardSaving(object sender, ModBoardSaveEventArgs e)
		{
			if (e == null || e.Board == null) return;
			BeforeBoardSave(e.Board);
		}

		private static void OnProfileDeleting(object sender, ModProfileEventArgs e)
		{
			if (e == null || string.IsNullOrEmpty(e.PlayerId)) return;
			try { MagicProfileStore.DeleteProfileForPlayerId(e.PlayerId); }
			catch (Exception ex) { SpellLogger.Warn("profile delete event exception isolated: " + ex.Message); }
		}

		private static void OnActiveProfileChanged(object sender, ModProfileEventArgs e)
		{
			try { MagicProfileStore.SyncToActiveProfile(); }
			catch (Exception ex) { SpellLogger.Warn("active profile sync exception isolated: " + ex.Message); }
		}

		private static void OnLevelLoaded(object sender, ModBoardEventArgs e)
		{
			object board = e != null ? e.Board : null;
			if (board == null) return;
			ObserveBoard(board);
			sReadyBoard = null;
			try
			{
				LastSnapshotError = string.Empty;
				string json = ReadRuntimeSnapshot(board);
				if (!string.IsNullOrEmpty(json))
				{
					string err;
					if (RestoreRuntimeSnapshot(board, json, out err)) SnapshotLoadCount++;
					else { LastSnapshotError = err; SpellLogger.Warn("runtime snapshot restore failed, starting fresh: " + err); StartFresh(board); }
				}
				else StartFresh(board);
				MarkBoardReady(board);
				MagicUI.HandleLevelBoundary();
			}
			catch (Exception ex) { LastSnapshotError = ex.Message; SpellLogger.Warn("LevelLoaded restore exception isolated: " + ex.Message); try { StartFresh(board); MarkBoardReady(board); } catch { } }
		}

		// 原生僵尸掉落奖励前就派发 LevelWon，其中部分事件只代表完成一个阶段。
		private static bool IsIntermediateWin(object board)
		{
			if (BoardType?.GetField("mModSettled", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(board) is true) return false;
			if (BoardType?.GetField("mLevelAwardSpawned")?.GetValue(board) is not true) return false;
			object app = BoardApp?.GetValue(board);
			return BoardType.GetMethod("IsSurvivalStageWithRepick")?.Invoke(board, null) is true ||
				BoardType.GetMethod("IsLastStandStageWithRepick")?.Invoke(board, null) is true ||
				(app?.GetType().GetMethod("IsScaryPotterLevel")?.Invoke(app, null) is true &&
				 BoardType.GetMethod("IsFinalScaryPotterStage")?.Invoke(board, null) is false);
		}

		private static void OnLevelWon(object sender, ModBoardEventArgs e)
		{
			object board = e != null ? e.Board : null;
			if (board == null) return;
			try
			{
				if (IsIntermediateWin(board) || sWinRewarded.TryGetValue(board, out _)) return;
				sWinRewarded.Add(board, new object());
				SyncProfileIfReady(board);
				try { MagicUI.EnqueueWinUnlocks(MagicProfileStore.RecordWinWithUnlocks(e.Level)); }
				finally { ClearBoardRuntime(board); }
			}
			catch (Exception ex) { SpellLogger.Warn("LevelWon reward exception: " + ex.Message); }
		}

		private static void OnLevelLost(object sender, ModBoardEventArgs e)
		{
			try { if (e != null) { SyncProfileIfReady(e.Board); MagicProfileStore.Save(); ClearBoardRuntime(e.Board); } } catch { }
			MagicUI.HandleLevelBoundary();
		}

		private static void OnSpellCastCompleted(object sender, SpellCastEventArgs e)
		{
			if (e == null || !e.Success || e.Cast == null || e.Cast.Definition == null) return;
			SpellDefinition def = e.Cast.Definition;
			if (def.Id != null && def.Id.StartsWith("reaction:", StringComparison.OrdinalIgnoreCase)) return;
			try { MagicProfileStore.OnCastSucceeded(def); } catch (Exception ex) { SpellLogger.Warn("cast progress exception: " + ex.Message); }
			try { if (e.Board != null) SpellSystem.NotifyTrigger(e.Board, "spell_completed", e.Cast); } catch { }
		}

		private static void OnZombieDied(object sender, ModZombieEventArgs e)
		{
			if (e == null || ModWaveApi.IsNonGameplayZombie(e.Zombie)) return;
			try { MagicProfileStore.RecordZombieKilled(); } catch { }
			try { SpellBindings.NotifyZombieDied(e.Board, e.Zombie); } catch { }
			try { if (e.Board != null) SpellSystem.NotifyTrigger(e.Board, "zombie_died", e.Zombie); } catch { }
		}
		private static void OnPlantDied(object sender, ModPlantEventArgs e) { try { if (e != null) SpellBindings.NotifyPlantDied(e.Board, e.Plant); if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "plant_died", e.Plant); } catch { } }
		private static void OnPlantRemoved(object sender, ModPlantEventArgs e) { try { if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "plant_removed", e.Plant); } catch { } }
		private static void OnPlantSpawned(object sender, ModPlantEventArgs e) { try { if (e != null) SpellBindings.NotifyPlantSpawned(e.Board, e.Plant); if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "plant_planted", e.Plant); } catch { } }
		private static void OnZombieSpawned(object sender, ModZombieEventArgs e) { try { if (e != null && !ModWaveApi.IsNonGameplayZombie(e.Zombie)) SpellBindings.NotifyZombieSpawned(e.Board, e.Zombie); if (e != null && !ModWaveApi.IsNonGameplayZombie(e.Zombie) && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "zombie_spawned", e.Zombie); } catch { } }
		private static void OnProjectileHit(object sender, ModProjectileEventArgs e) { try { if (e != null) SpellBindings.NotifyProjectileHit(e.Board, e.Projectile, e.TargetZombie, e); if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "projectile_hit", e); } catch { } }
		private static void OnPlantProducedSun(object sender, ModPlantProducedSunEventArgs e) { try { if (e != null) SpellBindings.NotifyPlantProducedSun(e.Board, e.Plant, e); if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "plant_produced_sun", e); } catch { } }
		private static void OnObstaclePlaced(object sender, SpellObstacleEventArgs e) { try { if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "obstacle_placed", e); } catch { } }
		private static void OnObstacleRemoved(object sender, SpellObstacleEventArgs e) { try { if (e != null && e.Board != null) SpellSystem.NotifyTrigger(e.Board, "obstacle_removed", e); } catch { } }

		private static void OnSpellEffectApplied(object sender, SpellEffectAppliedEventArgs e)
		{
			if (e == null || e.Cast == null || e.Cast.Definition == null || e.Board == null) return;
			SpellDefinition def = e.Cast.Definition;
			if (def.Id != null && def.Id.StartsWith("reaction:", StringComparison.OrdinalIgnoreCase)) return;
			if (def.Tags == null || def.Tags.Length == 0) return;
			int tick = SpellSystem.GetCurrentTick(e.Board);
			SpellTarget[] targets = e.Cast.Targets.ToArray();
			if (targets.Length == 0 && def.Query != null)
			{
				try { targets = def.Query.Resolve(new SpellBoard(e.Board), e.Cast).Where(t => t.IsValid).ToArray(); } catch { targets = new SpellTarget[0]; }
			}
			for (int i = 0; i < targets.Length; i++)
			{
				SpellTarget t = targets[i];
				if (!t.IsValid || !t.CanDamage) continue;
				try { ReactionRegistry.ProcessSpellTags(e.Board, t, def.Tags, tick); }
				catch (Exception ex) { SpellLogger.Warn("reaction processing exception isolated: " + ex.Message); }
			}
		}

		private static void InterruptCharging<T>(T damage, Func<T, SpellTarget, bool> matches)
		{
			object board = sObservedBoard ?? ModSceneQuery.CurrentBoard();
			if (board == null) return;
			SpellCast[] active = SpellSystem.SnapshotLiveCasts(board, requireCharging: true);
			for (int i = 0; i < active.Length; i++)
			{
				SpellCast c = active[i];
				if (c == null || c.State != SpellCastState.Charging || c.Casters == null) continue;
				bool isCaster = false;
				for (int j = 0; j < c.Casters.Count; j++)
				{
					SpellCaster cc = c.Casters[j];
					if (cc == null) continue;
					try
					{
						foreach (var target in cc.Entities)
							if (matches(damage, target)) { isCaster = true; break; }
					}
					catch { }
					if (isCaster) break;
				}
				if (isCaster) { try { SpellSystem.InterruptCast(board, c, "caster-damaged"); } catch { } }
			}
		}
		private static void OnZombieTakingDamage(ModZombieDamageContext d)
		{
			if (d == null || d.Zombie == null || ModWaveApi.IsNonGameplayZombie(d.Zombie)) return;
			InterruptCharging(d, static (damage, t) => t.Kind == SpellEntityKind.Zombie && ReferenceEquals(t.Zombie.Zombie, damage.Zombie));
			try { SpellBindings.NotifyZombieDamaged(ModSceneQuery.CurrentBoard(), d.Zombie, d); } catch { }
		}
		private static void OnPlantTakingDamage(ModPlantDamageContext d)
		{
			if (d == null || d.Plant == null) return;
			InterruptCharging(d, static (damage, t) => t.Kind == SpellEntityKind.Plant && ReferenceEquals(t.Plant.Plant, damage.Plant));
			try { SpellBindings.NotifyPlantDamaged(ModSceneQuery.CurrentBoard(), d.Plant, d); } catch { }
			try { if (d.Kind == ModPlantDamageKind.ZombieBite && ModSceneQuery.CurrentBoard() != null) SpellSystem.NotifyTrigger(ModSceneQuery.CurrentBoard(), "plant_eaten", d); } catch { }
		}

		public static void ClearBoardRuntime(object board)
		{
			if (board == null) return;
			if (ReferenceEquals(board, sReadyBoard)) { sReadyBoard = null; sReadyProfilePath = null; }
			try { BoardExited?.Invoke(board); } catch (Exception ex) { SpellLogger.Warn("BoardExited: " + ex.Message); }
			ResetSimulation(board);
			MagicUI.HandleLevelBoundary();
		}

		private static void StartFresh(object board)
		{
			ResetSimulation(board);
			MagicProfileStore.ApplyPersistentResources(board);
		}

		private static void ResetSimulation(object board)
		{
			SpellSystem.ClearBoard(board, false);
			SpellAutoCastApi.ClearBoard(board);
			ReactionRegistry.ClearBoard(board);
			SpellBindings.ClearBoard(board);
			SpellFusion.ClearBoard(board);
			ZombieSpellRollModule.ClearBoard(board);
			ResourceRegistry.ResetBoard(board);
		}

		// ================= 自动施法注册 =================
		public static bool TryRegisterMageSunflower(SpellBoard board, SpellTarget target, int intervalTicks)
		{
			if (board == null || !target.IsValid || target.Kind != SpellEntityKind.Plant) return false;
			SpellDefinition burst = MagicSpellCatalog.Get("magic_edition:sun_burst");
			if (burst == null) return false;
			string persistId = MagicContent.PersistIdForMage(target, target.Row, target.Col);
			AutoCastInfo[] existing = SpellAutoCastApi.GetAll(board.BoardObject);
			for (int i = 0; i < existing.Length; i++)
				if (string.Equals(existing[i].PersistId, persistId, StringComparison.OrdinalIgnoreCase) && existing[i].Entity.IsValid && ReferenceEquals(existing[i].Entity.Plant.Plant, target.Plant.Plant)) return false;
			AutoCastOptions options = MagicContent.CreateMageSunflowerOptions(target, persistId);
			return SpellAutoCastApi.Register(board.BoardObject, target, burst, intervalTicks, options) != null;
		}

		// ================= 运行态存档快照 =================
		private static JObject AimJson(SpellAimPoint a)
		{
			return new JObject { ["valid"] = a.Valid, ["row"] = a.Row, ["col"] = a.Col, ["x"] = a.X, ["y"] = a.Y };
		}
		private static SpellAimPoint AimFromJson(JObject o)
		{
			if (o == null) return default(SpellAimPoint);
			return new SpellAimPoint { Valid = (bool?)o["valid"] ?? false, Row = (int?)o["row"] ?? -1, Col = (int?)o["col"] ?? -1, X = (float?)o["x"] ?? 0f, Y = (float?)o["y"] ?? 0f };
		}

		private static JObject EntityRefJson(SpellTarget t)
		{
			if (!t.IsValid) return null;
			switch (t.Kind)
			{
				case SpellEntityKind.Plant: return new JObject { ["kind"] = "plant", ["saveId"] = ModSaveApi.GetEntitySaveId(t.Plant.Plant) };
				case SpellEntityKind.Zombie: return new JObject { ["kind"] = "zombie", ["saveId"] = ModSaveApi.GetEntitySaveId(t.Zombie.Zombie) };
				case SpellEntityKind.Projectile: return new JObject { ["kind"] = "projectile", ["saveId"] = ModSaveApi.GetEntitySaveId(t.Projectile.Projectile) };
				case SpellEntityKind.GridItem:
					if (t.GridItem != null) return new JObject { ["kind"] = "gridItem", ["definitionId"] = t.GridItem.DefinitionId, ["gx"] = t.GridItem.GridX, ["gy"] = t.GridItem.GridY };
					if (t.VanillaItem is ModNativeGridItemHandle h) return new JObject { ["kind"] = "gridItem", ["vanilla"] = true, ["itemType"] = h.ItemType, ["gx"] = h.GridX, ["gy"] = h.GridY };
					return null;
				case SpellEntityKind.Coin:
					if (t.Coin != null) return new JObject { ["kind"] = "coin", ["definitionId"] = t.Coin.DefinitionId, ["x"] = t.Coin.X, ["y"] = t.Coin.Y };
					return null;
				case SpellEntityKind.LawnMower: return new JObject { ["kind"] = "mower", ["row"] = t.Row };
				default: return null;
			}
		}

		private static SpellTarget ResolveEntityRef(SpellBoard board, JObject o)
		{
			if (board == null || o == null) return default(SpellTarget);
			string kind = (string)o["kind"] ?? string.Empty;
			if (kind == "plant")
			{
				int id = (int?)o["saveId"] ?? -1;
				foreach (SpellTarget t in board.GetPlants()) if (t.IsValid && ModSaveApi.GetEntitySaveId(t.Plant.Plant) == id) return t;
				return default(SpellTarget);
			}
			if (kind == "zombie")
			{
				int id = (int?)o["saveId"] ?? -1;
				foreach (SpellTarget t in board.GetZombies()) if (ModSaveApi.GetEntitySaveId(t.Zombie.Zombie) == id) return t;
				return default(SpellTarget);
			}
			if (kind == "projectile")
			{
				int id = (int?)o["saveId"] ?? -1;
				foreach (SpellTarget t in board.GetProjectiles()) if (t.IsValid && ModSaveApi.GetEntitySaveId(t.Projectile.Projectile) == id) return t;
				return default(SpellTarget);
			}
			if (kind == "gridItem")
			{
				bool vanilla = (bool?)o["vanilla"] ?? false; int gx = (int?)o["gx"] ?? -1, gy = (int?)o["gy"] ?? -1;
				if (vanilla)
				{
					int itemType = (int?)o["itemType"] ?? -1;
					foreach (SpellTarget t in board.GetGridItems()) if (t.Kind == SpellEntityKind.GridItem && t.GridItem == null && t.VanillaItem is ModNativeGridItemHandle h && h.GridX == gx && h.GridY == gy && h.ItemType == itemType) return t;
				}
				else
				{
					string defId = (string)o["definitionId"] ?? string.Empty;
					foreach (SpellTarget t in board.GetGridItems()) if (t.Kind == SpellEntityKind.GridItem && t.GridItem != null && t.GridItem.GridX == gx && t.GridItem.GridY == gy && string.Equals(t.GridItem.DefinitionId, defId, StringComparison.OrdinalIgnoreCase)) return t;
				}
				return default(SpellTarget);
			}
			if (kind == "coin")
			{
				string defId = (string)o["definitionId"] ?? string.Empty; float x = (float?)o["x"] ?? 0f, y = (float?)o["y"] ?? 0f;
				foreach (SpellTarget t in board.GetCoins()) if (t.Coin != null && string.Equals(t.Coin.DefinitionId, defId, StringComparison.OrdinalIgnoreCase) && Math.Abs(t.Coin.X - x) < 0.5f && Math.Abs(t.Coin.Y - y) < 0.5f) return t;
				return default(SpellTarget);
			}
			if (kind == "mower")
			{
				int row = (int?)o["row"] ?? -1;
				foreach (SpellTarget t in board.GetLawnMowers()) if (t.IsValid && t.Row == row) return t;
			}
			return default(SpellTarget);
		}

		private static JArray CastersJson(SpellCast c)
		{
			JArray arr = new JArray();
			for (int i = 0; i < c.Casters.Count; i++)
			{
				SpellCaster cc = c.Casters[i]; if (cc == null) continue;
				foreach (SpellTarget t in cc.Entities) { JObject r = EntityRefJson(t); if (r != null) arr.Add(r); }
			}
			return arr;
		}

		public static string BuildRuntimeSnapshot(object theBoard)
		{
			if (theBoard == null) return string.Empty;
			SpellSystem.BoardRuntime rt = SpellSystem.GetRuntime(theBoard, false);
			int now = rt != null ? rt.CurrentTick : sRestoreClock;
			JObject root = new JObject();
			root["v"] = RuntimeSchemaVersion;
			root["savedAtFrame"] = now;
			JArray casts = new JArray();
			if (rt != null)
			{
				SpellCast[] snapshot;
				lock (rt.Casts) snapshot = rt.Casts.ToArray();
				foreach (SpellCast c in snapshot)
				{
					if (c == null || c.Completed || c.Definition == null || !c.IsLive) continue;
					SpellLifecycle lc = c.Definition.Lifecycle ?? new SpellLifecycle();
					if (!lc.PersistAcrossSave) continue;
					casts.Add(CastToJson(c, now));
				}
			}
			root["casts"] = casts;
			JObject cooldowns = new JObject();
			if (rt != null) foreach (KeyValuePair<string, int> kv in rt.Cooldowns) { int left = kv.Value - now; if (left > 0) cooldowns[kv.Key] = left; }
			root["cooldowns"] = cooldowns;
			JObject charges = new JObject(); JObject chargeMax = new JObject();
			if (rt != null)
			{
				foreach (KeyValuePair<string, int> kv in rt.Charges) charges[kv.Key] = kv.Value;
				foreach (KeyValuePair<string, int> kv in rt.ChargeMax) chargeMax[kv.Key] = kv.Value;
			}
			root["charges"] = charges; root["chargeMax"] = chargeMax;
			JObject resources = new JObject();
			foreach (KeyValuePair<string, int> kv in ResourceRegistry.Snapshot(theBoard)) resources[kv.Key] = kv.Value;
			root["resources"] = resources;
			JObject regen = new JObject();
			foreach (var kv in ResourceRegistry.SnapshotRegen(theBoard)) if (kv.Value > 0) regen[kv.Key] = kv.Value;
			if (regen.HasValues) root["resourceRegen"] = regen;
			root["zombieSpellSlots"] = ZombieSpellRollModule.ExportSnapshots(theBoard);
			JArray autos = new JArray();
			foreach (AutoCastSnapshot a in SpellAutoCastApi.ExportSnapshots(theBoard))
			{
				JObject ao = new JObject();
				ao["persistId"] = a.PersistId; ao["spellId"] = a.SpellId; ao["ownerId"] = a.OwnerId; ao["entityKind"] = a.EntityKind; ao["entitySaveId"] = a.EntitySaveId;
				ao["entityDefinitionId"] = a.EntityDefinitionId; ao["entityGridX"] = a.EntityGridX; ao["entityGridY"] = a.EntityGridY;
				ao["intervalTicks"] = a.IntervalTicks; ao["initialDelayTicks"] = a.InitialDelayTicks; ao["maxCasts"] = a.MaxCasts; ao["jitterTicks"] = a.JitterTicks;
				ao["nextTick"] = a.NextTick; ao["castsDone"] = a.CastsDone; ao["jitterSeed"] = a.JitterSeed; ao["cancelOnCasterDeath"] = a.CancelOnCasterDeath;
				autos.Add(ao);
			}
			root["autoCasts"] = autos;
			JArray binds = new JArray();
			foreach (SpellBindingSnapshot bs in SpellBindings.ExportSnapshots(theBoard))
			{
				JObject bo = new JObject();
				bo["persistId"] = bs.PersistId; bo["spellId"] = bs.SpellId; bo["ownerId"] = bs.OwnerId; bo["entityKind"] = bs.EntityKind; bo["entitySaveId"] = bs.EntitySaveId;
				bo["entityDefinitionId"] = bs.EntityDefinitionId; bo["entityGridX"] = bs.EntityGridX; bo["entityGridY"] = bs.EntityGridY;
				bo["triggers"] = bs.Triggers; bo["intervalTicks"] = bs.IntervalTicks; bo["initialDelayTicks"] = bs.InitialDelayTicks; bo["jitterTicks"] = bs.JitterTicks; bo["maxCasts"] = bs.MaxCasts;
				bo["cooldownTicks"] = bs.CooldownTicks; bo["conditionIntervalTicks"] = bs.ConditionIntervalTicks; bo["removeOnTrigger"] = bs.RemoveOnTrigger;
				bo["persistAcrossSave"] = bs.PersistAcrossSave; bo["customEventName"] = bs.CustomEventName; bo["conditionIds"] = new JArray(bs.ConditionIds.ToArray());
				bo["requiresFactory"] = bs.RequiresFactory;
				bo["countActiveCasts"] = bs.CountActiveCasts;
				bo["castsDone"] = bs.CastsDone; bo["nextTickIn"] = bs.NextTickIn; bo["nextConditionIn"] = bs.NextConditionIn; bo["readyIn"] = bs.ReadyIn; bo["jitterSeed"] = bs.JitterSeed;
				binds.Add(bo);
			}
			root["bindings"] = binds;
			// 延迟效果队列（rt.Pending）：按剩余 tick 序列化；不可序列化效果（委托类）计数丢弃，不阻断快照。
			JArray pending = new JArray();
			int pendingDropped = 0;
			if (rt != null)
			{
				HashSet<long> savedCastIds = new HashSet<long>();
				foreach (JToken ct in casts) { JObject co = ct as JObject; long rid = co != null ? ((long?)co["castRuntimeId"] ?? 0) : 0; if (rid != 0) savedCastIds.Add(rid); }
				SpellSystem.PendingSpellEffect[] pend;
				lock (rt.Pending) pend = rt.Pending.ToArray();
				Array.Sort(pend, delegate(SpellSystem.PendingSpellEffect a, SpellSystem.PendingSpellEffect b) { int d = a.DueTick.CompareTo(b.DueTick); return d != 0 ? d : a.Id.CompareTo(b.Id); });
				foreach (SpellSystem.PendingSpellEffect p in pend)
				{
					if (p == null) continue;
					SpellCast pc = p.Context != null ? p.Context.Cast : null;
					JObject effJson = SpellEffectJson.ToJson(p.Effect);
					if (effJson == null || pc == null) { pendingDropped++; continue; }
					JObject po = new JObject();
					po["id"] = p.Id;
					po["dueIn"] = Math.Max(0, p.DueTick - now);
					po["castId"] = pc.RuntimeId;
					po["effect"] = effJson;
					if (!savedCastIds.Contains(pc.RuntimeId)) po["cast"] = CastToJson(pc, now);
					pending.Add(po);
				}
			}
			root["pending"] = pending;
			if (pendingDropped > 0) root["pendingDropped"] = pendingDropped;
			string json = root.ToString(Newtonsoft.Json.Formatting.None);
			LastSnapshotBytes = System.Text.Encoding.UTF8.GetByteCount(json);
			return json;
		}

		/// <summary>单个施法实例快照 JSON（活跃施法列表与孤儿延迟条目内联施法共用）；castRuntimeId 供 pending 队列共享施法查找。</summary>
		private static JObject CastToJson(SpellCast c, int now)
		{
			JObject jo = new JObject();
			jo["definitionId"] = c.Definition != null ? c.Definition.Id : string.Empty;
			jo["castRuntimeId"] = c.RuntimeId;
			jo["state"] = (int)c.State;
			jo["binding"] = (int)c.Binding;
			jo["aim"] = AimJson(c.Aim);
			jo["remainingTicks"] = c.RemainingTicks;
			jo["triggerCount"] = c.TriggerCount;
			jo["startedAgo"] = Math.Max(0, now - c.StartedTick);
			jo["hasExpiry"] = c.ExpiresAtTick > 0;
			jo["expiresIn"] = c.ExpiresAtTick > 0 ? Math.Max(1, c.ExpiresAtTick - now) : 0;
			jo["nextTickIn"] = c.NextTickAtTick >= 0 ? Math.Max(0, c.NextTickAtTick - now) : -1;
			jo["nextChannelIn"] = c.NextChannelAtTick >= 0 ? Math.Max(0, c.NextChannelAtTick - now) : -1;
			jo["pendingApplyIn"] = c.PendingApplyAtTick >= 0 ? Math.Max(0, c.PendingApplyAtTick - now) : -1;
			jo["channelPaidTicks"] = c.ChannelPaidTicks;
			jo["paid"] = c.Paid; jo["refunded"] = c.Refunded;
			if (c.Paid && !c.Refunded && c.PaidCost != null && !ReferenceEquals(c.PaidCost, c.Definition.Cost))
				jo["paidCost"] = CostMath.SaveReceipt(c.PaidCost);
			// RuntimeId 在重载时重排。只给仍拥有该槽的施法写标志，避免旧实例清除后一发的冷却。
			var runtime = SpellSystem.GetRuntime(c.BoardObject, false);
			if (runtime != null)
			{
				if (runtime.CooldownOwners.TryGetValue(c.Definition.Id, out long owner) && owner == c.RuntimeId)
					jo["ownsCooldown"] = true;
				if (runtime.CooldownOwners.TryGetValue("cost:" + c.Definition.Id, out owner) && owner == c.RuntimeId)
					jo["ownsCostCooldown"] = true;
			}
			jo["projectileStarted"] = c.ProjectileStarted;
			jo["px"] = c.ProjectileX; jo["py"] = c.ProjectileY; jo["vx"] = c.ProjectileVelocityX; jo["vy"] = c.ProjectileVelocityY;
			JObject vars = new JObject();
			foreach (KeyValuePair<string, object> kv in c.Variables)
			{
				if (string.IsNullOrEmpty(kv.Key) || kv.Key.StartsWith("__", StringComparison.Ordinal)) continue;
				if (kv.Value is int || kv.Value is long || kv.Value is float || kv.Value is double || kv.Value is bool || kv.Value is string) vars[kv.Key] = JToken.FromObject(kv.Value);
			}
			jo["variables"] = vars;
			jo["casters"] = CastersJson(c);
			JArray targets = new JArray(); foreach (SpellTarget t in c.Targets) { JObject r = EntityRefJson(t); if (r != null) targets.Add(r); } jo["targets"] = targets;
			return jo;
		}

		// 宿主按 UTF-8 计算配额。小快照保持旧格式，大快照最后写入带版本和完整性校验的分片清单。
		private const int MaxValueBytes = 64 * 1024;
		private const int MaxBoardBytes = 256 * 1024;
		private const string ManifestPrefix = "magic-parts/1/";
		private static string PartKey(int i) { return RuntimeSaveKey + ".part." + i.ToString(CultureInfo.InvariantCulture); }

		private static string SnapshotDigest(byte[] bytes)
		{
			using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes));
		}

		private static void ClearRuntimeSnapshot(object board)
		{
			ModSaveApi.RemoveBoardData(board, RuntimeSaveKey);
			for (int i = 0; i < MaxBoardBytes / MaxValueBytes; i++) ModSaveApi.RemoveBoardData(board, PartKey(i));
		}

		internal static string ReadRuntimeSnapshot(object board)
		{
			string header = ModSaveApi.GetBoardData(board, RuntimeSaveKey);
			if (string.IsNullOrEmpty(header)) return null;
			if (Encoding.UTF8.GetByteCount(header) > MaxValueBytes) throw new InvalidDataException("runtime snapshot header exceeds 64 KiB");
			if (!header.StartsWith(ManifestPrefix, StringComparison.Ordinal)) return header;
			string[] fields = header.Substring(ManifestPrefix.Length).Split(new[] { ':' }, 3);
			if (fields.Length != 3 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
				|| count < 2 || count > MaxBoardBytes / MaxValueBytes
				|| !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int expectedBytes)
				|| expectedBytes <= MaxValueBytes || expectedBytes > MaxBoardBytes)
				throw new InvalidDataException("invalid runtime snapshot manifest");
			var result = new StringBuilder(expectedBytes);
			for (int i = 0; i < count; i++)
			{
				string chunk = ModSaveApi.GetBoardData(board, PartKey(i));
				if (string.IsNullOrEmpty(chunk) || Encoding.UTF8.GetByteCount(chunk) > MaxValueBytes)
					throw new InvalidDataException("missing or invalid runtime snapshot part " + i);
				result.Append(chunk);
			}
			string json = result.ToString();
			byte[] bytes = Encoding.UTF8.GetBytes(json);
			if (bytes.Length != expectedBytes || !string.Equals(SnapshotDigest(bytes), fields[2], StringComparison.Ordinal))
				throw new InvalidDataException("runtime snapshot checksum mismatch");
			return json;
		}

		internal static void WriteRuntimeSnapshot(object board, string json)
		{
			// 不允许旧清单或旧单值与本次原版棋盘混用。写入失败时也不保留半份分片。
			ClearRuntimeSnapshot(board);
			if (string.IsNullOrEmpty(json)) throw new InvalidDataException("empty runtime snapshot");
			int size = Encoding.UTF8.GetByteCount(json);
			if (size > MaxBoardBytes) throw new InvalidDataException("runtime snapshot exceeds 256 KiB");
			string header = json;
			var parts = new List<string>();
			if (size > MaxValueBytes)
			{
				byte[] bytes = Encoding.UTF8.GetBytes(json);
				for (int pos = 0; pos < size;)
				{
					int end = Math.Min(pos + MaxValueBytes, size);
					while (end < size && (bytes[end] & 0xc0) == 0x80) end--; // 不拆开多字节字符
					parts.Add(Encoding.UTF8.GetString(bytes, pos, end - pos));
					pos = end;
				}
				header = ManifestPrefix + parts.Count.ToString(CultureInfo.InvariantCulture) + ":" + size.ToString(CultureInfo.InvariantCulture) + ":" + SnapshotDigest(bytes);
			}
			int total = Encoding.UTF8.GetByteCount(RuntimeSaveKey) + Encoding.UTF8.GetByteCount(header);
			foreach (string key in ModSaveApi.GetMyBoardKeys(board))
				total += Encoding.UTF8.GetByteCount(key) + Encoding.UTF8.GetByteCount(ModSaveApi.GetBoardData(board, key) ?? string.Empty);
			for (int i = 0; i < parts.Count; i++)
				total += Encoding.UTF8.GetByteCount(PartKey(i)) + Encoding.UTF8.GetByteCount(parts[i]);
			if (total > MaxBoardBytes) throw new InvalidDataException("runtime snapshot and other board data exceed 256 KiB owner limit");
			try
			{
				for (int i = 0; i < parts.Count; i++)
				{
					ModSaveApi.SetBoardData(board, PartKey(i), parts[i]);
					if (ModSaveApi.GetBoardData(board, PartKey(i)) != parts[i]) throw new IOException("runtime snapshot part rejected: " + i);
				}
				ModSaveApi.SetBoardData(board, RuntimeSaveKey, header);
				if (ReadRuntimeSnapshot(board) != json) throw new IOException("runtime snapshot failed readback");
			}
			catch { ClearRuntimeSnapshot(board); throw; }
		}

		/// <summary>由宿主 ModSaveEvents.BoardSaving 事件调用：在 MOD 存档段写入前，把法术运行态同步到 ModSaveApi 的 Board KV。</summary>
		public static void BeforeBoardSave(object theBoard)
		{
			if (theBoard == null) return;
			try
			{
				WriteRuntimeSnapshot(theBoard, BuildRuntimeSnapshot(theBoard));
				LastSnapshotError = string.Empty;
				SnapshotSaveCount++;
			}
			catch (Exception ex)
			{
				LastSnapshotError = ex.Message;
				SpellLogger.Warn("BeforeBoardSave exception isolated: " + ex.Message);
				ClearRuntimeSnapshot(theBoard);
			}
			SyncProfileIfReady(theBoard);
			MagicProfileStore.Save();
		}

		public static bool RestoreRuntimeSnapshot(object theBoard, string json, out string error)
		{
			error = string.Empty;
			if (theBoard == null || string.IsNullOrWhiteSpace(json)) { error = "empty board/json"; return false; }
			try
			{
				JObject root = JObject.Parse(json);
				int v = (int?)root["v"] ?? 0;
				if (v <= 0 || v > RuntimeSchemaVersion) { error = "unsupported runtime snapshot version " + v; return false; }
				// 清理新读档棋盘的旧运行时，避免重复。
				StartFresh(theBoard);
				SpellSystem.BoardRuntime rt = SpellSystem.GetRuntime(theBoard, true);
				int now = sRestoreClock;
				rt.CurrentTick = now;
				ZombieSpellRollModule.RestoreSnapshots(theBoard, root["zombieSpellSlots"] as JArray);
				SpellBoard board = new SpellBoard(theBoard);
				// 资源
				JObject resources = root["resources"] as JObject;
				if (resources != null)
				{
					foreach (JProperty p in resources.Properties()) ResourceRegistry.RestoreValue(theBoard, p.Name, (int?)p.Value ?? 0);
				}
				if (root["resourceRegen"] is JObject regen)
					foreach (JProperty p in regen.Properties()) ResourceRegistry.RestoreRegen(theBoard, p.Name, (int?)p.Value ?? 0);
				ResourceRegistry.Tick(theBoard, now);
				// 冷却/充能
				JObject cds = root["cooldowns"] as JObject;
				if (cds != null) foreach (JProperty p in cds.Properties()) { int left = (int?)p.Value ?? 0; if (left > 0) rt.Cooldowns[p.Name] = now + left; }
				JObject charges = root["charges"] as JObject;
				if (charges != null) foreach (JProperty p in charges.Properties()) rt.Charges[p.Name] = (int?)p.Value ?? 0;
				JObject chargeMax = root["chargeMax"] as JObject;
				if (chargeMax != null) foreach (JProperty p in chargeMax.Properties()) rt.ChargeMax[p.Name] = (int?)p.Value ?? 0;
				// 活跃施法
				JArray casts = root["casts"] as JArray;
				Dictionary<long, SpellCast> restoredCastIds = new Dictionary<long, SpellCast>();
				if (casts != null)
				{
					foreach (JToken ct in casts)
					{
						JObject co = ct as JObject; if (co == null) continue;
						string defId = (string)co["definitionId"] ?? string.Empty;
						SpellDefinition def = MagicSpellCatalog.Get(defId);
						if (def == null || !def.IsActive || def.Effect == null) { SpellLogger.Warn("restore cast skipped, unknown definition " + defId); continue; }
						SpellCastState state = (SpellCastState)((int?)co["state"] ?? 0);
						if (state != SpellCastState.Charging && state != SpellCastState.Active && state != SpellCastState.Dormant) continue;
						SpellCast c = new SpellCast();
					c.RuntimeId = rt.NextId++; c.Definition = def; c.BoardObject = theBoard; c.State = state;
					c.Binding = (SpellBinding)((int?)co["binding"] ?? (int)(def.Lifecycle != null ? def.Lifecycle.Binding : SpellBinding.Location));
						c.Aim = AimFromJson(co["aim"] as JObject);
						c.RemainingTicks = (int?)co["remainingTicks"] ?? 0; c.TriggerCount = (int?)co["triggerCount"] ?? 0;
						int startedAgo = (int?)co["startedAgo"] ?? 0; c.StartedTick = now - startedAgo;
						c.ExpiresAtTick = ((bool?)co["hasExpiry"] ?? false) ? now + Math.Max(1, (int?)co["expiresIn"] ?? 1) : 0;
						int next = (int?)co["nextTickIn"] ?? -1; c.NextTickAtTick = next >= 0 ? now + next : -1;
						int nch = (int?)co["nextChannelIn"] ?? -1; c.NextChannelAtTick = nch >= 0 ? now + nch : -1;
						int pa = (int?)co["pendingApplyIn"] ?? -1; c.PendingApplyAtTick = pa >= 0 ? now + pa : -1;
						c.ChannelPaidTicks = (int?)co["channelPaidTicks"] ?? 0; c.Paid = (bool?)co["paid"] ?? true; c.Refunded = (bool?)co["refunded"] ?? false;
						if (co["paidCost"] != null) c.PaidCost = CostMath.RestoreReceipt(co["paidCost"]);
						c.ProjectileStarted = (bool?)co["projectileStarted"] ?? false;
						c.ProjectileX = (float?)co["px"] ?? 0f; c.ProjectileY = (float?)co["py"] ?? 0f; c.ProjectileVelocityX = (float?)co["vx"] ?? 0f; c.ProjectileVelocityY = (float?)co["vy"] ?? 0f;
						CopyCastVariables(co["variables"] as JObject, c);
						JArray casters = co["casters"] as JArray;
						if (casters != null) foreach (JToken jt in casters) { SpellTarget t = ResolveEntityRef(board, jt as JObject); if (t.IsValid) c.Casters.Add(new EntityCaster { Target = t }); }
						JArray targets = co["targets"] as JArray;
						if (targets != null) foreach (JToken jt in targets) { SpellTarget t = ResolveEntityRef(board, jt as JObject); if (t.IsValid) c.Targets.Add(t); }
						bool needsTargets = def.Targeting == SpellTargetingMode.Entity || def.Targeting == SpellTargetingMode.PointAndEntity;
						if (needsTargets && c.Targets.Count == 0) { SpellLogger.Warn("restore cast skipped (targets gone): " + def.Id); continue; }
						if (c.Binding == SpellBinding.Caster && c.Casters.Count == 0) { SpellLogger.Warn("restore cast skipped (caster gone): " + def.Id); continue; }
						if (state == SpellCastState.Charging && c.Casters.Count == 0 && def.Id.EndsWith(":meteor", StringComparison.OrdinalIgnoreCase)) { SpellLogger.Warn("restore charging cast skipped (caster gone)"); continue; }
						if (state == SpellCastState.Active && c.PendingApplyAtTick < 0 && !c.ProjectileStarted)
						{
							try { def.Effect?.OnRestore(SpellSystem.MakeContext(rt, c)); }
							catch (Exception ex) { SpellLogger.Warn("restore effect " + def.Id + ": " + ex.Message); }
						}
						rt.Casts.Add(c);
						if ((bool?)co["ownsCooldown"] == true && rt.Cooldowns.ContainsKey(def.Id))
							rt.CooldownOwners[def.Id] = c.RuntimeId;
						if ((bool?)co["ownsCostCooldown"] == true && rt.Cooldowns.ContainsKey("cost:" + def.Id))
							rt.CooldownOwners["cost:" + def.Id] = c.RuntimeId;
						long savedRid = (long?)co["castRuntimeId"] ?? 0;
						if (savedRid != 0) restoredCastIds[savedRid] = c;
						SpellLifecycle mlc = def.Lifecycle ?? new SpellLifecycle();
						if (mlc.Mode == SpellLifecycleMode.Charged && state == SpellCastState.Dormant)
						{
							List<SpellCast> bank;
							if (!rt.Charged.TryGetValue(def.Id, out bank)) { bank = new List<SpellCast>(); rt.Charged[def.Id] = bank; }
							bank.Add(c);
						}
					}
				}
				// 延迟效果队列（rt.Pending）：按剩余时间重新入队（ScheduleEffect 以恢复后时钟为基准）；
				// 与活跃施法共享施法的条目复用同一活对象（变量写入保持同步），孤儿条目携带内联施法快照。
				JArray pending = root["pending"] as JArray;
				if (pending != null)
				{
					foreach (JToken pt in pending)
					{
						JObject po = pt as JObject; if (po == null) continue;
						SpellEffect eff = SpellEffectJson.FromJson(po["effect"] as JObject);
						if (eff == null) continue;
						SpellCast pc = null;
						long cid = (long?)po["castId"] ?? 0;
						if (cid != 0) restoredCastIds.TryGetValue(cid, out pc);
						if (pc == null) pc = CastStandaloneFromJson(po["cast"] as JObject, rt, board);
						if (pc == null) continue;
						SpellSystem.ScheduleEffect(SpellSystem.MakeContext(rt, pc), Math.Max(0, (int?)po["dueIn"] ?? 0), eff);
					}
				}
				// 自动施法：按 PersistId 工厂恢复 NextTick/CastsDone/抖动种子。
				JArray autos = root["autoCasts"] as JArray;
				if (autos != null) foreach (JToken at in autos) { JObject ao = at as JObject; if (ao == null) continue; RestoreAutoCast(board, ao); }
				JArray bindings = root["bindings"] as JArray;
				if (bindings != null)
				{
					List<SpellBindingSnapshot> restoredBindings = new List<SpellBindingSnapshot>();
					foreach (JToken bt in bindings)
					{
						JObject bo = bt as JObject; if (bo == null) continue;
						SpellBindingSnapshot bs = new SpellBindingSnapshot
						{
							PersistId = (string)bo["persistId"] ?? string.Empty, SpellId = (string)bo["spellId"] ?? string.Empty, OwnerId = (string)bo["ownerId"] ?? string.Empty,
							EntityKind = (int?)bo["entityKind"] ?? 0, EntitySaveId = (int?)bo["entitySaveId"] ?? -1, EntityDefinitionId = (string)bo["entityDefinitionId"] ?? string.Empty,
							EntityGridX = (int?)bo["entityGridX"] ?? -1, EntityGridY = (int?)bo["entityGridY"] ?? -1, Triggers = (int?)bo["triggers"] ?? 0,
							IntervalTicks = (int?)bo["intervalTicks"] ?? 0, InitialDelayTicks = (int?)bo["initialDelayTicks"] ?? -1, JitterTicks = (int?)bo["jitterTicks"] ?? 0,
							MaxCasts = (int?)bo["maxCasts"] ?? 0, CooldownTicks = (int?)bo["cooldownTicks"] ?? 0, ConditionIntervalTicks = (int?)bo["conditionIntervalTicks"] ?? 20,
							RemoveOnTrigger = (bool?)bo["removeOnTrigger"] ?? false, PersistAcrossSave = (bool?)bo["persistAcrossSave"] ?? true,
							CountActiveCasts = (bool?)bo["countActiveCasts"] ?? true,
							CustomEventName = (string)bo["customEventName"] ?? string.Empty, CastsDone = (int?)bo["castsDone"] ?? 0, NextTickIn = (int?)bo["nextTickIn"] ?? -1,
							NextConditionIn = (int?)bo["nextConditionIn"] ?? -1, ReadyIn = (int?)bo["readyIn"] ?? 0, JitterSeed = (int?)bo["jitterSeed"] ?? 0,
							// 旧存档没有该字段：按最安全处理为需要工厂，等 PersistFactory 注册后延迟补建，绝不当成无条件绑定直接放行。
							RequiresFactory = (bool?)bo["requiresFactory"] ?? true
						};
						JArray cids = bo["conditionIds"] as JArray;
						if (cids != null) foreach (JToken ct in cids) { string cid = ct != null ? ct.ToString() : string.Empty; if (cid.Length > 0) bs.ConditionIds.Add(cid); }
						restoredBindings.Add(bs);
					}
					SpellBindings.RestoreSnapshots(theBoard, restoredBindings);
				}
				// 直到整份快照恢复成功才允许写回档案，避免后半段损坏时污染跨局资源。
				MagicProfileStore.SyncPersistentResources(theBoard);
				return true;
			}
			catch (Exception ex) { error = ex.Message; StartFresh(theBoard); return false; }
		}

		/// <summary>孤儿延迟条目的内联施法快照：只重建效果实际读取的字段（目标/瞄准/变量/等级/棋盘）；不加回 rt.Casts、不参与 tick 推进。</summary>
		private static SpellCast CastStandaloneFromJson(JObject co, SpellSystem.BoardRuntime rt, SpellBoard board)
		{
			if (co == null) return null;
			try
			{
				SpellCast c = new SpellCast();
				c.RuntimeId = rt.NextId++;
				c.BoardObject = board.BoardObject;
				c.State = SpellCastState.Active;
				c.Aim = AimFromJson(co["aim"] as JObject);
				c.StartedTick = rt.CurrentTick;
				CopyCastVariables(co["variables"] as JObject, c);
				JArray casters = co["casters"] as JArray;
				if (casters != null) foreach (JToken jt in casters) { SpellTarget t = ResolveEntityRef(board, jt as JObject); if (t.IsValid) c.Casters.Add(new EntityCaster { Target = t }); }
				JArray targets = co["targets"] as JArray;
				if (targets != null) foreach (JToken jt in targets) { SpellTarget t = ResolveEntityRef(board, jt as JObject); if (t.IsValid) c.Targets.Add(t); }
				return c;
			}
			catch { return null; }
		}

		private static void CopyCastVariables(JObject vars, SpellCast c)
		{
			if (vars == null) return;
			foreach (JProperty p in vars.Properties())
			{
				JToken vt = p.Value; if (vt == null) continue;
				if (vt.Type == JTokenType.Integer) c.Variables[p.Name] = (int)vt;
				else if (vt.Type == JTokenType.Float) c.Variables[p.Name] = (float)vt;
				else if (vt.Type == JTokenType.Boolean) c.Variables[p.Name] = (bool)vt;
				else if (vt.Type == JTokenType.String) c.Variables[p.Name] = (string)vt;
			}
		}

		/// <summary>
		/// 声明式自动施法：JSON spell.autocast.target 指定宿主内容（plant/griditem/coin/zombie/projectile）；
		/// 每帧扫描匹配实体并幂等注册，无需第三方在自身生成回调里手写 RegisterDefinition。
		/// </summary>
		internal static void SyncDeclarativeAutoCasts(object boardObject)
		{
			if (boardObject == null) return;
			SpellDefinition[] defs = MagicSpellCatalog.ForDeclarativeAutoCast();
			if (defs.Length == 0) return;
			SpellBoard board = new SpellBoard(boardObject); if (!board.IsValid) return;
			for (int di = 0; di < defs.Length; di++)
			{
				SpellDefinition def = defs[di]; if (def == null || !def.IsActive || !def.HasDeclarativeAutoCast || def.EffectiveActivation != SpellActivationMode.Passive) continue;
				SpellTarget[] targets = DeclarativeAutoCastCandidates(board, def);
				for (int ti = 0; ti < targets.Length; ti++)
				{
					SpellTarget t = targets[ti]; if (!t.IsValid) continue;
					if (SpellAutoCastApi.HasRegistration(boardObject, t, def)) continue;
					string persist = BuildDeclarativePersistId(def, t);
					SpellAutoCastApi.RegisterDefinition(boardObject, t, def, persist);
				}
			}
		}
		private static bool AutoCastIdMatches(string actual, string wanted)
		{
			if (string.IsNullOrEmpty(actual) || string.IsNullOrEmpty(wanted)) return false;
			if (string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase)) return true;
			return actual.EndsWith(":" + wanted, StringComparison.OrdinalIgnoreCase) || wanted.EndsWith(":" + actual, StringComparison.OrdinalIgnoreCase);
		}
		private static SpellTarget[] DeclarativeAutoCastCandidates(SpellBoard board, SpellDefinition def)
		{
			string kind = (def.AutoCastTargetKind ?? string.Empty).ToLowerInvariant();
			List<SpellTarget> list = new List<SpellTarget>();
			if (kind == "plant")
			{
				foreach (SpellTarget t in board.GetPlants())
				{
					if (!t.IsValid || !AutoCastIdMatches(t.Plant.ContentId, def.AutoCastTargetId)) continue;
					if (def.AutoCastTargetForm >= 0 && t.Plant.FormIndex != def.AutoCastTargetForm) continue;
					list.Add(t);
				}
			}
			else if (kind == "griditem")
			{
				foreach (SpellTarget t in board.GetGridItems()) if (t.IsValid && t.GridItem != null && AutoCastIdMatches(t.GridItem.DefinitionId, def.AutoCastTargetId)) list.Add(t);
			}
			else if (kind == "coin")
			{
				foreach (SpellTarget t in board.GetCoins()) if (t.IsValid && t.Coin != null && AutoCastIdMatches(t.Coin.DefinitionId, def.AutoCastTargetId)) list.Add(t);
			}
			else if (kind == "zombie")
			{
				foreach (SpellTarget t in board.GetZombies()) if (t.IsValid && AutoCastIdMatches(t.Zombie.ArchetypeContentId, def.AutoCastTargetId)) list.Add(t);
			}
			else if (kind == "projectile")
			{
				foreach (SpellTarget t in board.GetProjectiles()) if (t.IsValid && string.Equals(t.Projectile.Type.ToString(), def.AutoCastTargetId, StringComparison.OrdinalIgnoreCase)) list.Add(t);
			}
			return list.ToArray();
		}
		private static string BuildDeclarativePersistId(SpellDefinition def, SpellTarget t)
		{
			string template = def.AutoCastPersistId ?? string.Empty;
			if (string.IsNullOrEmpty(template)) return "autocast_template:" + def.Id + ":" + SpellAutoCastApi.EntityKey(t);
			object raw = null; try { if (t.Kind == SpellEntityKind.Plant) raw = t.Plant.Plant; else if (t.Kind == SpellEntityKind.Zombie) raw = t.Zombie.Zombie; else if (t.Kind == SpellEntityKind.Coin) raw = t.Coin; else if (t.Kind == SpellEntityKind.GridItem) raw = t.GridItem; else if (t.Kind == SpellEntityKind.Projectile) raw = t.Projectile.Projectile; } catch { }
			int saveId = -1; try { if (raw != null) saveId = ModSaveApi.GetEntitySaveId(raw); } catch { }
			return template.Replace("{row}", t.Row.ToString()).Replace("{col}", t.Col.ToString()).Replace("{saveId}", saveId.ToString()).Replace("{spell}", def.Id).Replace("{kind}", t.Kind.ToString().ToLowerInvariant());
		}
		private static SpellTarget FindDeclarativeAutoCastTarget(SpellBoard board, SpellDefinition def, AutoCastSnapshot snap)
		{
			SpellTarget[] candidates = DeclarativeAutoCastCandidates(board, def);
			if (candidates.Length == 0) return default(SpellTarget);
			for (int i = 0; i < candidates.Length; i++)
			{
				SpellTarget t = candidates[i]; if (!t.IsValid) continue;
				if ((int)t.Kind != snap.EntityKind || SpellAutoCastApi.HasRegistration(board.BoardObject, t, def)) continue;
				if (snap.EntitySaveId >= 0)
				{
					if (ModSaveApi.GetEntitySaveId(SpellBindings.RawOf(t)) == snap.EntitySaveId) return t;
					continue;
				}
				if ((t.Kind == SpellEntityKind.GridItem || t.Kind == SpellEntityKind.Coin) &&
					t.Row == snap.EntityGridY && t.Col == snap.EntityGridX) return t;
			}
			return default(SpellTarget);
		}

		private static void RestoreAutoCast(SpellBoard board, JObject o)
		{
			string persistId = (string)o["persistId"] ?? string.Empty; string spellId = (string)o["spellId"] ?? string.Empty;
			SpellDefinition def = MagicSpellCatalog.Get(spellId); if (def == null || string.IsNullOrEmpty(persistId)) return;
			AutoCastSnapshot snap = new AutoCastSnapshot
			{
				PersistId = persistId, SpellId = def.Id, OwnerId = (string)o["ownerId"] ?? string.Empty, EntityKind = (int?)o["entityKind"] ?? 0, EntitySaveId = (int?)o["entitySaveId"] ?? -1,
				EntityDefinitionId = (string)o["entityDefinitionId"] ?? string.Empty, EntityGridX = (int?)o["entityGridX"] ?? -1, EntityGridY = (int?)o["entityGridY"] ?? -1,
				IntervalTicks = (int?)o["intervalTicks"] ?? 300, InitialDelayTicks = (int?)o["initialDelayTicks"] ?? 0, MaxCasts = (int?)o["maxCasts"] ?? 0, JitterTicks = (int?)o["jitterTicks"] ?? 0,
				NextTick = (int?)o["nextTick"] ?? 0, CastsDone = (int?)o["castsDone"] ?? 0, JitterSeed = (int?)o["jitterSeed"] ?? 0, CancelOnCasterDeath = (bool?)o["cancelOnCasterDeath"] ?? true
			};
			SpellTarget target = default(SpellTarget); AutoCastOptions options = null;
			if (persistId.StartsWith(MagicContent.MageSunflowerPersistPrefix, StringComparison.OrdinalIgnoreCase))
			{
				foreach (SpellTarget p in board.GetPlants()) if (p.IsValid && ModSaveApi.GetEntitySaveId(p.Plant.Plant) == snap.EntitySaveId) { target = p; break; }
				if (!target.IsValid) return;
				options = MagicContent.CreateMageSunflowerOptions(target, persistId);
			}
			else if (persistId.StartsWith(MagicContent.PortalTombstonePersistPrefix, StringComparison.OrdinalIgnoreCase))
			{
				foreach (SpellTarget g in board.GetGridItems()) if (g.GridItem != null && string.Equals(g.GridItem.DefinitionId, snap.EntityDefinitionId, StringComparison.OrdinalIgnoreCase) && g.GridItem.GridX == snap.EntityGridX && g.GridItem.GridY == snap.EntityGridY) { target = g; break; }
				if (!target.IsValid || target.GridItem == null) return;
				options = MagicContent.CreatePortalTombstoneOptions(target.GridItem, target, persistId);
			}
			else if (def.HasDeclarativeAutoCast)
			{
				target = FindDeclarativeAutoCastTarget(board, def, snap);
				if (!target.IsValid) return;
				options = SpellAutoCastApi.BuildDefinitionOptions(def, persistId, board.BoardObject);
			}
			if (!target.IsValid || options == null) return;
			// 棋盘在 RestoreRuntimeSnapshot 开头已清理。不要移除同一实体上刚恢复的其他法术。
			SpellAutoCastApi.RestoreSnapshot(board.BoardObject, snap, target, def, options);
		}
	}
}
