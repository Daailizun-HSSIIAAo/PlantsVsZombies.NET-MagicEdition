using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace MagicTrainer;

/// <summary>外置进程通过每游戏进程独立的本机命名管道连接调试桥。</summary>
internal sealed class TrainerClient : IDisposable
{
	private readonly NamedPipeClientStream mPipe;
	private readonly StreamReader mReader;
	private readonly StreamWriter mWriter;
	private readonly SemaphoreSlim mGate = new SemaphoreSlim(1, 1);
	public readonly int Pid;

	private TrainerClient(int pid, NamedPipeClientStream pipe)
	{
		Pid = pid; mPipe = pipe;
		mReader = new StreamReader(pipe, new UTF8Encoding(false), false, 65536, true);
		mWriter = new StreamWriter(pipe, new UTF8Encoding(false), 65536, true) { AutoFlush = true };
	}

	public static TrainerClient Connect(out string error)
	{
		error = string.Empty;
		List<Process> procs = new List<Process>();
		foreach (string name in new[] { "LAWN", "DotNETPvZ_GL_PC", "DotNETPvZ_DX_PC" })
		{
			try { procs.AddRange(Process.GetProcessesByName(name)); } catch { }
		}
		foreach (Process p in procs.OrderByDescending(x => x.Id))
		{
			NamedPipeClientStream pipe = null;
			try
			{
				pipe = new NamedPipeClientStream(".", "MagicTrainerBridge_" + p.Id, PipeDirection.InOut, PipeOptions.Asynchronous);
				pipe.Connect(220);
				TrainerClient c = new TrainerClient(p.Id, pipe);
				JsonObject r = c.Request(new JsonObject { ["op"] = "ping" });
				if (r != null && r["ok"]?.GetValue<bool>() == true) return c;
				c.Dispose();
			}
			catch { try { pipe?.Dispose(); } catch { } }
		}
		error = "未找到已加载桥接的 LAWN 游戏进程。请先启动游戏并确认 Mods\\magic_trainer_bridge 已安装。";
		return null;
	}

	public JsonObject Request(JsonObject req)
	{
		string json = req.ToJsonString();
		mWriter.WriteLine(json);
		string line = mReader.ReadLine();
		if (line == null) throw new IOException("桥接已关闭连接");
		return JsonNode.Parse(line) as JsonObject;
	}

	/// <summary>异步串行请求：等待管道响应时不阻塞 WinForms UI 线程；鼠标预览与定时刷新不会把界面冻结。</summary>
	public async Task<JsonObject> RequestAsync(JsonObject req)
	{
		await mGate.WaitAsync().ConfigureAwait(false);
		try
		{
			string json = req.ToJsonString();
			await mWriter.WriteLineAsync(json).ConfigureAwait(false);
			string line = await mReader.ReadLineAsync().ConfigureAwait(false);
			if (line == null) throw new IOException("桥接已关闭连接");
			return JsonNode.Parse(line) as JsonObject;
		}
		finally
		{
			try { mGate.Release(); } catch (ObjectDisposedException) { }
		}
	}

	public void Dispose()
	{
		try { mGate.Dispose(); } catch { }
		try { mWriter?.Dispose(); } catch { }
		try { mReader?.Dispose(); } catch { }
		try { mPipe?.Dispose(); } catch { }
	}
}
