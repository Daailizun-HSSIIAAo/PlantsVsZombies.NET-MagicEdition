using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Lawn;
using Lawn.Modding;

namespace MagicTrainerBridge
{
	/// <summary>
	/// 仅供外置 MagicTrainer.exe 调试的轻量桥接。无游戏内 UI、无热键、不注册玩法内容。
	/// 所有读取/写入都封送到游戏主线程（Board.UpdateGameObjects Postfix）执行；管道线程只负责 JSON 收发。
	/// 命名管道 MagicTrainerBridge_{PID} 仅本机当前用户可连接（PipeOptions.CurrentUserOnly 由默认 ACL + 进程管道名隔离）。
	/// </summary>
	public static class MagicTrainerBridgeMod
	{
		public const string OwnerId = "magic_trainer_bridge";
		internal const string PipePrefix = "MagicTrainerBridge_";
		private static volatile bool sRunning;
		private static Thread sThread;
		private static IDisposable sUpdateSub;
		private static readonly ConcurrentQueue<Action> sMainQueue = new ConcurrentQueue<Action>();

		public static void OnModLoaded(ModInfo theInfo)
		{
			if (sRunning) return;
			sRunning = true;
			using (ModContext.Activate(new ModOwner(OwnerId, "外置调试桥", typeof(MagicTrainerBridgeMod).Assembly)))
			{
				sUpdateSub = ModHooks.AddPostfix<ModUpdateGameObjectsArgs>(ModHookNames.UpdateGameObjects, OnBoardUpdated);
			}
			sThread = new Thread(ServerLoop) { IsBackground = true, Name = "MagicTrainerBridge-Pipe" };
			sThread.Start();
			try { Console.WriteLine("[MagicTrainerBridge] listening PID=" + Environment.ProcessId + " pipe=" + PipePrefix + Environment.ProcessId); } catch { }
		}

		public static void OnModUnloading(ModInfo theInfo)
		{
			sRunning = false;
			try { sUpdateSub?.Dispose(); } catch { }
			sUpdateSub = null;
			try { DrainQueue(); } catch { }
		}

		private static void OnBoardUpdated(ModUpdateGameObjectsArgs args)
		{
			DrainQueue();
		}

		private static void DrainQueue()
		{
			int guard = 0;
			while (sMainQueue.TryDequeue(out Action a) && guard++ < 128)
			{
				try { a(); } catch { }
			}
		}

		internal static T Main<T>(Func<T> body, int timeoutMs = 4000)
		{
			if (body == null) return default(T);
			T value = default(T);
			Exception error = null;
			int abandoned = 0;
			using (ManualResetEventSlim done = new ManualResetEventSlim(false))
			{
				sMainQueue.Enqueue(() =>
				{
					if (Volatile.Read(ref abandoned) != 0) return; // 已超时返回外置程序的旧操作不再延迟执行
					try { value = body(); }
					catch (Exception ex) { error = ex; }
					finally { try { done.Set(); } catch { } }
				});
				if (!done.Wait(timeoutMs))
				{
					Interlocked.Exchange(ref abandoned, 1);
					throw new TimeoutException("游戏主线程未响应（可能主菜单/暂停/正在加载）");
				}
			}
			if (error != null) throw new InvalidOperationException(error.Message, error);
			return value;
		}

		private static void ServerLoop()
		{
			string pipeName = PipePrefix + Environment.ProcessId;
			while (sRunning)
			{
				try
				{
					using (NamedPipeServerStream pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly))
					{
						pipe.WaitForConnection();
						using (StreamReader reader = new StreamReader(pipe, new UTF8Encoding(false), false, 65536, true))
						using (StreamWriter writer = new StreamWriter(pipe, new UTF8Encoding(false), 65536, true) { AutoFlush = true })
						{
							string line;
							while (sRunning && (line = reader.ReadLine()) != null)
							{
								string response;
								try { response = HandleLine(line); }
								catch (Exception ex) { response = new JsonObject { ["ok"] = false, ["error"] = ex.GetType().Name + ": " + ex.Message }.ToJsonString(); }
								writer.WriteLine(response);
							}
						}
					}
				}
				catch { if (!sRunning) break; Thread.Sleep(150); }
			}
		}

		private static string HandleLine(string line)
		{
			JsonObject req;
			try { req = JsonNode.Parse(line) as JsonObject; } catch { req = null; }
			if (req == null) return Error("无效 JSON");
			string op = Json.Str(req, "op").ToLowerInvariant();
			try
			{
				switch (op)
				{
					case "ping":
						JsonObject pong = new JsonObject { ["ok"] = true, ["pid"] = Environment.ProcessId, ["version"] = "1.0", ["magicLoaded"] = AppDomain.CurrentDomain.GetAssemblies().Any(a => string.Equals(a.GetName().Name, "MagicEdition", StringComparison.OrdinalIgnoreCase)) };
						try
						{
							Type gsv = typeof(ModDebugApi).Assembly.GetType("Sexy.GlobalStaticVars");
							object app = gsv?.GetField("gSexyAppBase", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
							if (app != null)
							{
								pong["viewWidth"] = Convert.ToInt32(app.GetType().GetField("mWidth", BindingFlags.Public | BindingFlags.Instance)?.GetValue(app) ?? 0);
								pong["viewHeight"] = Convert.ToInt32(app.GetType().GetField("mHeight", BindingFlags.Public | BindingFlags.Instance)?.GetValue(app) ?? 0);
								object wm = app.GetType().GetField("mWidgetManager", BindingFlags.Public | BindingFlags.Instance)?.GetValue(app);
								if (wm != null) { pong["widgetWidth"] = Convert.ToInt32(wm.GetType().GetField("mWidth", BindingFlags.Public | BindingFlags.Instance)?.GetValue(wm) ?? 0); pong["widgetHeight"] = Convert.ToInt32(wm.GetType().GetField("mHeight", BindingFlags.Public | BindingFlags.Instance)?.GetValue(wm) ?? 0); }
							}
						}
						catch { }
						return pong.ToJsonString();
					case "catalog": return BridgeInspector.Catalog(req);
					case "snapshot":
						if (ModDebugApi.CurrentBoard == null) return new JsonObject { ["ok"] = true, ["pid"] = Environment.ProcessId, ["attached"] = false, ["message"] = "当前没有棋盘（主菜单/未进入关卡）" }.ToJsonString();
						return Main(() => BridgeInspector.Snapshot(req)).ToJsonString();
					case "point": case "place": case "bind": case "unbind": case "modify": case "remove": case "board":
						if (ModDebugApi.CurrentBoard == null) return Error("当前没有棋盘（请先进入关卡/战斗）");
						if (op == "point") return Main(() => BridgeInspector.DescribePoint(req), 650).ToJsonString();
						if (op == "place") return Main(() => BridgeInspector.Place(req)).ToJsonString();
						if (op == "bind") return Main(() => BridgeInspector.Bind(req)).ToJsonString();
						if (op == "unbind") return Main(() => BridgeInspector.Unbind(req)).ToJsonString();
						if (op == "modify") return Main(() => BridgeInspector.Modify(req)).ToJsonString();
						if (op == "remove") return Main(() => BridgeInspector.Remove(req)).ToJsonString();
						return Main(() => BridgeInspector.BoardOperation(req)).ToJsonString();
					default: return Error("未知操作: " + op);
				}
			}
			catch (Exception ex) { return Error(ex.GetType().Name + ": " + ex.Message); }
		}

		internal static string Error(string message) { return new JsonObject { ["ok"] = false, ["error"] = message ?? "unknown" }.ToJsonString(); }
	}

	internal static class Json
	{
		public static string Str(JsonObject o, string key, string fallback = null)
		{
			if (o == null || !o.TryGetPropertyValue(key, out JsonNode n) || n == null) return fallback;
			try { return n.GetValue<string>(); } catch { return n.ToJsonString().Trim('"'); }
		}
		public static int Int(JsonObject o, string key, int fallback = 0)
		{
			if (o == null || !o.TryGetPropertyValue(key, out JsonNode n) || n == null) return fallback;
			try { int v = n.GetValue<int>(); return v; } catch { }
			try { double d = n.GetValue<double>(); return (int)Math.Round(d); } catch { }
			int parsed; return int.TryParse(n.ToJsonString().Trim('"'), out parsed) ? parsed : fallback;
		}
		public static float Float(JsonObject o, string key, float fallback = 0f)
		{
			if (o == null || !o.TryGetPropertyValue(key, out JsonNode n) || n == null) return fallback;
			try { return (float)n.GetValue<double>(); } catch { }
			float parsed; return float.TryParse(n.ToJsonString().Trim('"'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
		}
		public static bool Bool(JsonObject o, string key, bool fallback = false)
		{
			if (o == null || !o.TryGetPropertyValue(key, out JsonNode n) || n == null) return fallback;
			try { return n.GetValue<bool>(); } catch { return fallback; }
		}
		public static bool Has(JsonObject o, string key) { return o != null && o.TryGetPropertyValue(key, out JsonNode n) && n != null; }
		public static JsonObject Obj(JsonObject o, string key) { return o != null && o.TryGetPropertyValue(key, out JsonNode n) ? n as JsonObject : null; }
		public static string SafeFloat(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? "0" : v.ToString("R", System.Globalization.CultureInfo.InvariantCulture); }
		public static JsonValue ToNode(float v) { return JsonValue.Create(float.IsNaN(v) || float.IsInfinity(v) ? 0f : v); }
	}
}
