using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Lawn.Modding;
using MagicEdition.Spells;
using Newtonsoft.Json.Linq;
using static MagicEdition.Gameplay.MagicSelfTest;

namespace MagicEdition.Gameplay
{
	internal static class MagicProfileRegressionTests
	{
		public static void Run()
		{
			Section("profile atomic writes and late registration", delegate
			{
				string directory = Path.Combine(Path.GetTempPath(), "magic-profile-" + Guid.NewGuid().ToString("N"));
				string path = Path.Combine(directory, "profile.json");
				Directory.CreateDirectory(directory);
				try
				{
					MagicProfileStore.WithTestProfile(path, delegate
					{
						Section("profile writes", () => FileTests(path));
						Section("profile loadout", () => LoadoutTests(path));
						Section("runtime snapshot size and integrity", SnapshotTests);
						Section("large save through host MOD section", HostRoundTrip);
					});
				}
				finally
				{
					File.Delete(path + ".tmp");
					File.Delete(path);
					Directory.Delete(directory);
				}
			});
		}

		private static void FileTests(string path)
		{
			MagicProfileStore.Current.Wins = 81;
			Check("PR01 initial profile write", MagicProfileStore.Save());
			File.WriteAllText(path + ".tmp", "{\"Wins\":7}");
			MagicProfileStore.Current.Wins = 82;
			using (File.Open(path + ".tmp", FileMode.Open, FileAccess.Read, FileShare.Read))
				Check("PR02 locked stale temp cannot overwrite progress", MagicProfileStore.Save() && MagicProfileStore.Reload().Wins == 82);
			string previous = File.ReadAllText(path);
			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				MagicProfileStore.Current.Wins = 83;
				using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
					Check("PR03 replacement failure leaves original intact", !MagicProfileStore.Save() && File.ReadAllText(path) == previous);
			}
			try
			{
				MagicProfileStore.OverridePath = Path.Combine(path, "unwritable.json");
				Check("PR04 write failure is not success", !MagicProfileStore.Save() && File.ReadAllText(path) == previous);
			}
			finally { MagicProfileStore.OverridePath = path; }
			Check("PR05 no leaked temp files", Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").SequenceEqual(new[] { path + ".tmp" }));
		}

		private static void LoadoutTests(string path)
		{
			string owner = "profile_test_" + Guid.NewGuid().ToString("N");
			var first = new SpellDefinition { OwnerId = owner, Id = owner + ":first" };
			var last = new SpellDefinition { OwnerId = owner, Id = owner + ":last", StartsUnlocked = true };
			var enemy = new SpellDefinition { OwnerId = owner, Id = owner + ":enemy", UsableBy = SpellUsageFlags.Zombie };
			try
			{
				File.WriteAllText(path, "{\"Version\":1}");
				MagicProfile p = MagicProfileStore.Reload();
				Check("PR06 missing legacy loadout receives starters", p.BattleLoadout.Count > 0);
				string known = p.BattleLoadout.First();
				string[] ids = { first.Id, known, last.Id };
				var data = new JObject
				{
					["BattleLoadout"] = new JArray(ids),
					["GrantedSpells"] = new JArray(first.Id, first.Id, " "),
					["EncounteredSpells"] = new JArray(enemy.Id)
				};
				File.WriteAllText(path, data.ToString());
				p = MagicProfileStore.Reload();
				Check("PR07 missing content does not occupy active slots", p.BattleLoadout.SequenceEqual(new[] { known }));
				Check("PR08 pending choices survive save while mod disabled", MagicProfileStore.Save() &&
					JObject.Parse(File.ReadAllText(path))["BattleLoadout"].Values<string>().SequenceEqual(ids));
				p = MagicProfileStore.Reload();
				MagicSpellCatalog.Register(last);
				MagicSpellCatalog.Register(enemy);
				MagicSpellCatalog.Register(first);
				Check("PR09 late definitions restore unlocks and original order", p.IsUnlocked(enemy) && p.IsUnlocked(first) &&
					p.GrantedSpells.SequenceEqual(new[] { first.Id }) && p.BattleLoadout.SequenceEqual(ids));
				p.BattleLoadout = new List<string> { last.Id };
				Check("PR10 deselecting last card stays empty", MagicProfileStore.TryToggleLoadout(last, out _) && MagicProfileStore.Reload().BattleLoadout.Count == 0);
				p = MagicProfileStore.Current;
				p.BattleLoadout.Add(last.Id);
				p.BattleLoadout.RemoveAt(0);
				Check("PR11 removing last slot stays empty", MagicProfileStore.Save() && MagicProfileStore.Reload().BattleLoadout.Count == 0);
			}
			finally { MagicSpellCatalog.RemoveByOwner(owner); }
		}

		private static bool InvalidSnapshot(object board)
		{
			try { MagicGameplay.ReadRuntimeSnapshot(board); return false; }
			catch (InvalidDataException) { return true; }
		}

		private static void HostRoundTrip()
		{
			const string owner = "magic_save_roundtrip";
			object src = NewBoard(0), dst = NewBoard(0);
			int previousSize = MagicGameplay.LastSnapshotBytes;
			try
			{
				var spell = MagicSpellCatalog.Register(new SpellDefinition {
					Id = owner + ":passive", OwnerId = owner, Activation = SpellActivationMode.Passive,
					Targeting = SpellTargetingMode.None, Effect = new ActionEffect(null)
				});
				var rolled = MagicSpellCatalog.Register(new SpellDefinition {
					Id = owner + ":rolled", OwnerId = owner, Activation = SpellActivationMode.Passive,
					Targeting = SpellTargetingMode.None, Effect = new ActionEffect(null)
				});
				object zombie = AddZombie(src, 500, 1, 400, 200, 901);
				object loaded = AddZombie(dst, 500, 1, 400, 200, 901);
				var target = new SpellBoard(src).GetZombies()[0];
				for (int i = 0; i < 160; ++i)
					SpellBindings.BindInterval(src, target, spell, 120, new SpellBindingOptions { PersistId = "slot_" + i });
				ZombieSpellRollModule.AttachSpellsToZombie(src, zombie, new List<SpellDefinition> { spell }, 45);
				Check("PR21a a bound spell cannot also occupy a rolled slot", ZombieSpellRollModule.ExportSnapshots(src).Count == 0);
				ZombieSpellRollModule.AttachSpellsToZombie(src, zombie, new List<SpellDefinition> { rolled }, 45);
				Check("PR21b distinct rolled slot exists before serialization", ZombieSpellRollModule.ExportSnapshots(src).Count == 1);
				string json = MagicGameplay.BuildRuntimeSnapshot(src);
				MagicGameplay.WriteRuntimeSnapshot(src, json);

				// 走宿主实际的二进制读写，防止只验证内存 KV 而遗漏序列化边界。
				Type persistence = typeof(ModSaveApi).Assembly.GetType("Lawn.Modding.ModSavePersistence", true);
				const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
				var buffer = new Sexy.Buffer();
				bool written = (bool)persistence.GetMethod("WriteSection", flags).Invoke(null, new object[] { buffer, src });
				buffer.SeekFront();
				object data = persistence.GetMethod("ReadSection", flags).Invoke(null, new object[] { buffer });
				persistence.GetMethod("ApplyLoaded", flags).Invoke(null, new[] { dst, data });
				string recovered = MagicGameplay.ReadRuntimeSnapshot(dst);
				Check("PR20 host binary section retains the complete multi-part snapshot", written && MagicGameplay.LastSnapshotBytes > 65536 && recovered == json);
				Check("PR21 restored board retains all bindings and the rolled slot",
					MagicGameplay.RestoreRuntimeSnapshot(dst, recovered, out _) && SpellBindings.GetAll(dst).Length == 160 &&
					ZombieSpellRollModule.ExportSnapshots(dst).Count == 1 && ZombieSpellRollModule.GetHeldSpells(dst, loaded).Contains(spell) &&
					ZombieSpellRollModule.GetHeldSpells(dst, loaded).Contains(rolled));
			}
			finally
			{
				MagicGameplay.ClearBoardRuntime(src);
				MagicGameplay.ClearBoardRuntime(dst);
				MagicSpellCatalog.RemoveByOwner(owner);
				MagicGameplay.LastSnapshotBytes = previousSize;
			}
		}

		private static void SnapshotTests()
		{
			object board = NewBoard(100);
			int count = MagicGameplay.SnapshotSaveCount, previousSize = MagicGameplay.LastSnapshotBytes;
			string previousError = MagicGameplay.LastSnapshotError;
			try
			{
				const string key = MagicGameplay.RuntimeSaveKey;
				foreach (int n in new[] { 65535, 65536, 65537 })
				{
					string json = "{\"x\":\"" + new string('x', n - 8) + "\"}";
					MagicGameplay.WriteRuntimeSnapshot(board, json);
					Check("PR12 snapshot boundary " + n, MagicGameplay.ReadRuntimeSnapshot(board) == json &&
						(ModSaveApi.GetBoardData(board, key) == json) == (n <= 65536));
				}
				string unicode = "{\"x\":\"" + new string('x', 65529) + "\U0001F331" + new string('水', 53000) + "\"}";
				MagicGameplay.WriteRuntimeSnapshot(board, unicode);
				Check("PR13 UTF-8 four-part round trip", MagicGameplay.ReadRuntimeSnapshot(board) == unicode);
				ModSaveApi.RemoveBoardData(board, key + ".part.1");
				Check("PR14 missing chunk rejected", InvalidSnapshot(board));
				MagicGameplay.WriteRuntimeSnapshot(board, unicode);
				string part = ModSaveApi.GetBoardData(board, key + ".part.0");
				ModSaveApi.SetBoardData(board, key + ".part.0", part.Replace('x', 'q'));
				Check("PR15 same-size corruption rejected", InvalidSnapshot(board));
				MagicGameplay.BeforeBoardSave(board);
				Check("PR16 small save removes stale chunks", MagicGameplay.SnapshotSaveCount == count + 1 &&
					ModSaveApi.GetMyBoardKeys(board).SequenceEqual(new[] { key }));
				SpellSystem.StartCooldown(board, new string('x', 70000), 10);
				MagicGameplay.BeforeBoardSave(board);
				Check("PR17 oversized single value uses verified parts", MagicGameplay.SnapshotSaveCount == count + 2 &&
					MagicGameplay.ReadRuntimeSnapshot(board) == MagicGameplay.BuildRuntimeSnapshot(board));
				string unrelated = new string('y', 60000);
				ModSaveApi.SetBoardData(board, "other", unrelated);
				SpellSystem.StartCooldown(board, new string('z', 140000), 10);
				MagicGameplay.BeforeBoardSave(board);
				Check("PR18 owner overflow invalidates old snapshot only", MagicGameplay.SnapshotSaveCount == count + 2 &&
					!string.IsNullOrEmpty(MagicGameplay.LastSnapshotError) && MagicGameplay.ReadRuntimeSnapshot(board) == null &&
					ModSaveApi.GetBoardData(board, "other") == unrelated);
				SpellSystem.ClearBoard(board);
				MagicGameplay.BeforeBoardSave(board);
				Check("PR19 success clears error", MagicGameplay.SnapshotSaveCount == count + 3 && string.IsNullOrEmpty(MagicGameplay.LastSnapshotError));
			}
			finally
			{
				SpellSystem.ClearBoard(board);
				MagicGameplay.SnapshotSaveCount = count;
				MagicGameplay.LastSnapshotBytes = previousSize;
				MagicGameplay.LastSnapshotError = previousError;
			}
		}
	}
}
