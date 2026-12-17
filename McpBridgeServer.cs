using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace DeviceHub;

/// <summary>
/// Local Named Pipe bridge (CurrentUserOnly) allowing DroidDeck.Mcp.exe
/// to inspect live state, log AI activity, and trigger DroidDeck app actions.
/// </summary>
internal sealed class McpBridgeServer : IDisposable
{
    public const string PipeName = "DroidDeck_McpBridge";

    private readonly Func<string, JsonElement, Task<object?>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;

    public bool IsRunning => !_cts.IsCancellationRequested;

    public McpBridgeServer(Func<string, JsonElement, Task<object?>> handler)
    {
        _handler = handler;
        _loopTask = Task.Run(ListenLoopAsync);
    }

    private async Task ListenLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await pipe.WaitForConnectionAsync(_cts.Token);
                var clientPipe = pipe;
                pipe = null;
                _ = Task.Run(() => HandleClientAsync(clientPipe));
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch
            {
                pipe?.Dispose();
                try { await Task.Delay(300, _cts.Token); } catch { break; }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                var line = await reader.ReadLineAsync(_cts.Token);
                if (string.IsNullOrWhiteSpace(line)) return;

                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var command = root.TryGetProperty("command", out var cmdEl) ? cmdEl.GetString() ?? "" : "";
                var args = root.TryGetProperty("args", out var argsEl) ? argsEl : default;

                try
                {
                    var result = await _handler(command, args);
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new { ok = true, data = result }));
                }
                catch (Exception ex)
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new { ok = false, error = ex.Message }));
                }
            }
            catch
            {
                // Ignore disconnected client
            }
        }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _cts.Dispose(); } catch { }
    }
}
