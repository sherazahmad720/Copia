using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Copia.Core;
using Copia.Platform;

namespace Copia.Bridge;

/// Per-user named pipe the copia-bridge.exe helper connects to. Messages are framed as 4-byte little-endian
/// length + UTF-8 JSON (the same framing Chrome native messaging uses). Only copia-bridge.exe next to
/// Copia.exe may connect (checked via the client's process id) (debug builds can skip this with COPIA_BRIDGE_ALLOW_ANY=1).
public sealed class BridgeServer
{
    private const int MaxFrame = 8 * 1_048_576;

    private readonly Func<JsonObject, Task<JsonObject>> _handler;
    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly List<NamedPipeServerStream> _pipes = new();
    private CancellationTokenSource? _cts;

    public BridgeServer(Func<JsonObject, Task<JsonObject>> handler)
    {
        _handler = handler;
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public void Start()
    {
        Stop();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(() => AcceptLoop(cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        lock (_gate)
        {
            foreach (var p in _pipes) { try { p.Dispose(); } catch { } }
            _pipes.Clear();
        }
    }

    private static PipeSecurity CreateSecurity()
    {
        var sec = new PipeSecurity();
        sec.SetAccessRuleProtection(true, false);
        var user = WindowsIdentity.GetCurrent().User!;
        sec.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        // No remote clients, ever.
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        return sec;
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(AppPaths.PipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                    0, 0, CreateSecurity());
                lock (_gate) _pipes.Add(pipe);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                failures = 0;
                var connected = pipe;
                pipe = null;
                _ = Task.Run(() => Serve(connected, ct));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Debug.WriteLine($"Copia bridge: accept failed: {e.Message}");
                if (pipe != null) Remove(pipe);
                if (++failures > 20) break;
                try { await Task.Delay(Math.Min(5000, 200 * failures), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private void Remove(NamedPipeServerStream pipe)
    {
        lock (_gate) _pipes.Remove(pipe);
        try { pipe.Dispose(); } catch { }
    }

    private async Task Serve(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var writeLock = new SemaphoreSlim(1, 1);
        var closed = false;
        try
        {
            if (!ClientIsTrusted(pipe))
            {
                Debug.WriteLine("Copia bridge: rejected untrusted client");
                return;
            }
            while (!ct.IsCancellationRequested)
            {
                var data = await ReadFrame(pipe, ct).ConfigureAwait(false);
                if (data == null) break;
                JsonObject? msg;
                try { msg = JsonNode.Parse(data) as JsonObject; }
                catch (JsonException) { continue; }
                if (msg == null) continue;
                _ = Respond(msg);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Debug.WriteLine($"Copia bridge: client error: {e.Message}"); }
        finally
        {
            await writeLock.WaitAsync().ConfigureAwait(false);
            closed = true;
            writeLock.Release();
            Remove(pipe);
        }

        async Task Respond(JsonObject msg)
        {
            JsonObject reply;
            try
            {
                var op = _dispatcher.InvokeAsync(() => _handler(msg));
                reply = await (await op.Task.ConfigureAwait(false)).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Debug.WriteLine($"Copia bridge: handler failed: {e}");
                reply = new JsonObject { ["ok"] = false, ["error"] = "internal" };
            }
            reply ??= new JsonObject { ["ok"] = false, ["error"] = "internal" };
            if (msg["id"] is JsonNode id) reply["id"] = id.DeepClone();
            byte[] bytes;
            try { bytes = Encoding.UTF8.GetBytes(reply.ToJsonString()); }
            catch { return; }
            await writeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (closed || !pipe.IsConnected) return;
                await WriteFrame(pipe, bytes).ConfigureAwait(false);
            }
            catch (Exception e) { Debug.WriteLine($"Copia bridge: write failed: {e.Message}"); }
            finally { writeLock.Release(); }
        }
    }

    // ───────────── Framing ─────────────

    private static async Task<byte[]?> ReadFrame(Stream s, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactly(s, header, ct).ConfigureAwait(false)) return null;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length == 0 || length >= MaxFrame) return null;
        var body = new byte[length];
        return await ReadExactly(s, body, ct).ConfigureAwait(false) ? body : null;
    }

    private static async Task<bool> ReadExactly(Stream s, byte[] buffer, CancellationToken ct)
    {
        var got = 0;
        while (got < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(got, buffer.Length - got), ct).ConfigureAwait(false);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    private static async Task WriteFrame(Stream s, byte[] data)
    {
        var frame = new byte[4 + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)data.Length);
        Buffer.BlockCopy(data, 0, frame, 4, data.Length);
        await s.WriteAsync(frame).ConfigureAwait(false);
        await s.FlushAsync().ConfigureAwait(false);
    }

    // ───────────── Peer check ─────────────

    private static bool ClientIsTrusted(NamedPipeServerStream pipe)
    {
#if DEBUG   // test hook; never compiled into release builds
        if (Environment.GetEnvironmentVariable("COPIA_BRIDGE_ALLOW_ANY") == "1") return true;
#endif
        if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) || pid == 0) return false;
        var peer = NativeMethods.ProcessImagePath(pid);
        if (string.IsNullOrEmpty(peer)) return false;
        try
        {
            var expected = Path.GetFullPath(AppPaths.BridgeExe);
            return string.Equals(Path.GetFullPath(peer), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}
