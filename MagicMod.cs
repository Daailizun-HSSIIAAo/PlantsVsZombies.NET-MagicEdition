using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Lawn.Modding;
using MagicEdition.Gameplay;
using MagicEdition.Spells;

namespace MagicEdition
{
	/// <summary>MOD 入口：加载数据驱动内容 → 绑定对局管线 → UI（实际游戏）→ 可选无头自检；卸载时完整回收所有注册/订阅/运行态。</summary>
	public static class MagicMod
	{
		public static bool IsHeadlessVerify
		{
			get
			{
				string[] args = Environment.GetCommandLineArgs();
				for (int i = 0; i < args.Length; i++) if (args[i] == "--mod-verify" || args[i] == "--magic-selftest") return true;
				return false;
			}
		}

		public static void OnModLoaded(ModInfo theInfo)
		{
			string dir = ResolveModDirectory(theInfo);
			bool verify = IsHeadlessVerify;
			if (verify)
			{
				MagicProfileStore.OverridePath = Path.Combine(Path.GetTempPath(), "magic_edition_verify_profile_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".json");
				try { if (File.Exists(MagicProfileStore.OverridePath)) File.Delete(MagicProfileStore.OverridePath); } catch { }
			}
			MagicContent.Initialize(dir);
			MagicSchools.RegisterAll();
			MagicNormalZombieContent.Initialize();
			MagicPointMultiplierContent.Initialize(!verify);
			// 读取/初始化进度（真实存档位于 userdata；verify 使用临时隔离路径，不污染玩家）。
			MagicProfileStore.Reload();
			MagicGameplay.BindEvents();
			MagicFactionEnergy.Initialize();
			if (!verify)
			{
				MagicUI.Initialize();
				MagicDiagnosticsUi.Initialize();
				if (MagicContent.LoadReport != null && MagicContent.LoadReport.Errors.Count > 0) MagicDiagnosticsUi.Open();
				SpellLogger.Info("magic edition ready: " + (MagicContent.LoadReport != null ? MagicContent.LoadReport.Spells : 0) + " spells, profile=" + MagicProfileStore.PathInUse + ", B opens spellbook");
			}
			else
			{
				MagicFactionEnergySelfTest.Register();
				MagicNormalZombieContentSelfTest.Register();
				MagicPointMultiplierSelfTest.Register();
				MagicSelfTest.RunAndWrite(dir);
			}
		}

		private static string ResolveModDirectory()
		{
			return ResolveModDirectory(null);
		}

		private static string ResolveModDirectory(ModInfo theInfo)
		{
			// Android 上 MOD 由字节流加载，Assembly.Location 为空；优先采用加载器给出的实际 MOD 目录。
			if (theInfo != null && !string.IsNullOrEmpty(theInfo.Directory) && Directory.Exists(theInfo.Directory))
			{
				return theInfo.Directory;
			}
			try
			{
				string guardDir = ModLoader.GetModDirectory("magic_edition");
				if (!string.IsNullOrEmpty(guardDir) && File.Exists(Path.Combine(guardDir, "spells.json"))) return guardDir;
			}
			catch { }
			try
			{
				string loc = typeof(MagicMod).Assembly.Location;
				if (!string.IsNullOrEmpty(loc))
				{
					string d = Path.GetDirectoryName(loc);
					if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "spells.json"))) return d;
				}
			}
			catch { }
			string baseDir = AppDomain.CurrentDomain.BaseDirectory;
			try
			{
				string mods = Path.Combine(baseDir, "Mods");
				if (Directory.Exists(mods))
				{
					foreach (string d in Directory.GetDirectories(mods))
					{
						if (File.Exists(Path.Combine(d, "spells.json")) && File.Exists(Path.Combine(d, "MagicEdition.dll"))) return d;
					}
					foreach (string d in Directory.GetDirectories(mods))
					{
						string mf = Path.Combine(d, "mod.json");
						if (!File.Exists(mf)) continue;
						try { Newtonsoft.Json.Linq.JObject o = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(mf)); if (string.Equals((string)o["id"], "magic_edition", StringComparison.OrdinalIgnoreCase)) return d; } catch { }
					}
				}
			}
			catch { }
			return baseDir;
		}

		public static void OnModUnloading(ModInfo theInfo)
		{
			try { MagicProfileStore.SyncPersistentResources(ModSceneQuery.CurrentBoard()); } catch { }
			try { MagicProfileStore.Save(); } catch { }
			try { MagicFactionEnergy.Shutdown(); } catch { }
			MagicGameplay.UnbindEvents();
			try { MagicPointMultiplierContent.Shutdown(); } catch { }
			try { MagicNormalZombieContent.Shutdown(); } catch { }
			SpellFusion.Shutdown();
			ZombieSpellRollModule.Shutdown();
			MagicUI.Shutdown();
			MagicDiagnosticsUi.Shutdown();
			SpellSystem.Shutdown();
			SpellAutoCastApi.Shutdown();
			SpellBindings.Shutdown();
			SpellAttachments.Clear();
			SpellVfxStyleRegistry.Clear();
			SpellPolicyRuntime.Shutdown();
			SpellInterceptorPipeline.RemoveByOwner(MagicContent.Owner);
			ReactionRegistry.RemoveHandlersByOwner(MagicContent.Owner);
			MagicSpellCatalog.RemoveByOwner(MagicContent.Owner);
			SpellSchoolRegistry.RemoveByOwner(MagicContent.Owner);
			ResourceRegistry.RemoveByOwner(MagicContent.Owner);
			ModStatusRegistry.UnregisterStatusesByOwner(MagicContent.Owner);
			MagicProfileStore.ResetForTests();
			MagicLevelLoadout.ClearAll();
		}
	}

	/// <summary>在 Board.SaveToFile 原版写入前把法术运行态同步到 ModSaveApi 的 Board KV（原版存档/其它 MOD 不受影响；任何异常隔离）。</summary>
	[HarmonyPatch]
	public static class MagicBoardSavePatch
	{
		static MethodBase TargetMethod()
		{
			Type boardType = Type.GetType("Lawn.Board, LAWN", true);
			MethodInfo method = boardType.GetMethod("SaveToFile", BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(Sexy.Buffer) }, null);
			if (method == null) throw new MissingMemberException("Lawn.Board.SaveToFile(Sexy.Buffer)");
			return method;
		}
		[HarmonyPrefix]
		public static void Prefix(object __instance)
		{
			try { MagicGameplay.BeforeBoardSave(__instance); }
			catch (Exception ex) { try { SpellLogger.Warn("MagicBoardSavePatch prefix exception: " + ex.Message); } catch { } }
		}
	}
}
