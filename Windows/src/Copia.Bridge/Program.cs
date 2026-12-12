// copia-bridge.exe — Chrome / Edge / Brave native-messaging host.
// The browser starts this process and talks to it over stdin/stdout (4-byte little-endian length + UTF-8 JSON).
// Each message is relayed to the running Copia app over a per-user named pipe; replies flow back the same way.
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json.Nodes;

namespace Copia.Bridge;

internal static class Program
{
    private const int MaxFrame = 8 * 1_048_576;
    private const int ConnectTimeoutMs = 1500;

    // Same as Copia.Core.AppPaths.PipeName (this project deliberately doesn't reference the app).
    private static readonly string PipeName = $"copia-bridge-{Environment.UserName}";

    private static readonly object StdoutLock = new();
    private static readonly object PipeLock = new();
    private static Stream _stdout = Stream.Null;
    private static NamedPipeClientStream? _pipe;

    private static int Main(string[] args)
    {
        var stdin = Console.OpenStandardInput();
        _stdout = Console.OpenStandardOutput();

        // Main loop: browser → app
        while (true)
        {
            byte[]? data;
            try { data = ReadFrame(stdin); }
            catch { data = null; }
            if (data == null) break;   // browser closed the port

            JsonObject? message = null;
            try { message = JsonNode.Parse(data) as JsonObject; } catch { }
            var id = message?["id"]?.DeepClone();

            if (message?["type"] is JsonValue tv && tv.TryGetValue<string>(out var type) && type == "launchApp")
            {
                var launched = LaunchApp();
                Reply(launched
                    ? new JsonObject { ["id"] = id, ["ok"] = true }
                    : new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = "launch_failed" });
                continue;
            }

            if (!SendToApp(data))
                Reply(new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = "app_not_running" });
        }

        lock (PipeLock)
        {
            try { _pipe?.Dispose(); } catch { }
            _pipe = null;
        }
        return 0;
    }

    // ───────────── App connection ─────────────

    private static bool SendToApp(byte[] data)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var pipe = EnsureConnection();
            if (pipe == null) return false;
            try
            {
                WriteFrame(pipe, data);
                return true;
            }
            catch (Exception) { Drop(pipe); }   // broken pipe — reconnect once
        }
        return false;
    }

    private static NamedPipeClientStream? EnsureConnection()
    {
        lock (PipeLock)
        {
            if (_pipe is { IsConnected: true }) return _pipe;
            if (_pipe != null) { try { _pipe.Dispose(); } catch { } _pipe = null; }

            // Asynchronous (overlapped) so the reader thread's blocking Read doesn't serialize our Writes.
            var p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { p.Connect(ConnectTimeoutMs); }
            catch
            {
                p.Dispose();
                return null;
            }
            _pipe = p;
            var reader = new Thread(() => ReaderLoop(p)) { IsBackground = true, Name = "copia-pipe-reader" };
            reader.Start();
            return p;
        }
    }

    /// App → browser.
    private static void ReaderLoop(NamedPipeClientStream pipe)
    {
        try
        {
            while (true)
            {
                var data = ReadFrame(pipe);
                if (data == null) break;
                lock (StdoutLock) WriteFrame(_stdout, data);
            }
        }
        catch { }
        Drop(pipe);
    }

    private static void Drop(NamedPipeClientStream pipe)
    {
        lock (PipeLock)
        {
            if (ReferenceEquals(_pipe, pipe)) _pipe = null;
        }
        try { pipe.Dispose(); } catch { }
    }

    private static void Reply(JsonObject obj)
    {
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(obj.ToJsonString());
            lock (StdoutLock) WriteFrame(_stdout, bytes);
        }
        catch { }
    }

    /// Starts Copia.exe (installed next to this helper) in the background. ShellExecute so the app does not
    /// inherit the browser's stdio pipe handles.
    private static bool LaunchApp()
    {
        try
        {
            var dir = AppContext.BaseDirectory;
            var exe = Path.Combine(dir, "Copia.exe");
            if (!File.Exists(exe)) return false;
            // Launch through Explorer: a process started directly would sit inside the browser's
            // job object and be killed when Chrome closes the native-messaging connection.
            using var p = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"")
            {
                UseShellExecute = false,
                WorkingDirectory = dir,
                CreateNoWindow = true,
            });
            return true;
        }
        catch { return false; }
    }

    // ───────────── Framing ─────────────

    private static byte[]? ReadFrame(Stream s)
    {
        var header = new byte[4];
        if (!ReadExactly(s, header)) return null;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length == 0 || length >= MaxFrame) return null;
        var body = new byte[length];
        return ReadExactly(s, body) ? body : null;
    }

    private static bool ReadExactly(Stream s, byte[] buffer)
    {
        var got = 0;
        while (got < buffer.Length)
        {
            var n = s.Read(buffer, got, buffer.Length - got);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    private static void WriteFrame(Stream s, byte[] data)
    {
        var frame = new byte[4 + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)data.Length);
        Buffer.BlockCopy(data, 0, frame, 4, data.Length);
        s.Write(frame, 0, frame.Length);
        s.Flush();
    }
}
