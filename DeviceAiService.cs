using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DeviceHub;

internal sealed record DeviceAiStatus(
    bool RuntimeInstalled,
    string RuntimePath,
    bool ServerRunning,
    string ActiveModel,
    int LocalPort,
    int DevicePort,
    string EndpointUrl,
    IReadOnlyList<string> DeviceModels);

internal sealed class DeviceAiService : IDisposable
{
    public const string RemoteModelDir = "/sdcard/DroidDeck/models";
    public const string RemoteRuntimeDir = "/data/local/tmp/droiddeck-ai";
    public const string RemoteRuntimeBinary = RemoteRuntimeDir + "/llama-server";
    public const string TermuxRuntimeBinary = "/data/data/com.termux/files/usr/bin/llama-server";

    public static readonly IReadOnlyList<AiModelPreset> Catalog =
    [
        new("qwen25-0.5b", "Qwen 2.5 0.5B Instruct", "~400 MB", "2 GB+ RAM",
            "Ultra-leve e instantâneo; roda com folga em praticamente qualquer smartphone Android.",
            "qwen2.5-0.5b-instruct-q4_k_m.gguf",
            "https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/qwen2.5-0.5b-instruct-q4_k_m.gguf"),
        new("llama32-1b", "Llama 3.2 1B Instruct", "~800 MB", "4 GB+ RAM",
            "Modelo compacto da Meta com excelente velocidade de geração e respostas naturais.",
            "Llama-3.2-1B-Instruct-Q4_K_M.gguf",
            "https://huggingface.co/bartowski/Llama-3.2-1B-Instruct-GGUF/resolve/main/Llama-3.2-1B-Instruct-Q4_K_M.gguf"),
        new("qwen25-1.5b", "Qwen 2.5 1.5B Instruct", "~1.0 GB", "4 GB+ RAM",
            "Ótimo equilíbrio para português, resumos, código e chat cotidiano direto no celular.",
            "qwen2.5-1.5b-instruct-q4_k_m.gguf",
            "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf"),
        new("qwen25-3b", "Qwen 2.5 3B Instruct", "~2.0 GB", "6–12 GB RAM",
            "Alta qualidade de raciocínio e escrita para aparelhos intermediários/top de linha.",
            "qwen2.5-3b-instruct-q4_k_m.gguf",
            "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf")
    ];

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private Process? _serverProcess;
    private string _activeModel = "";
    private string? _activeSerial;
    private int _localPort = 11435;
    private int _devicePort = 8081;

    public bool IsServerRunning => _serverProcess is { HasExited: false };

    public DeviceAiService()
    {
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DroidDeck", "2.0"));
    }

    public async Task<DeviceAiStatus> GetStatusAsync(AdbService adb, string serial, int localPort, int devicePort, CancellationToken ct = default)
    {
        _localPort = localPort;
        _devicePort = devicePort;

        var runtimePath = await DetectRuntimeAsync(adb, serial, ct);
        var models = await ListDeviceModelsAsync(adb, serial, ct);
        var serverReady = await CheckHealthAsync(localPort, ct);
        return new DeviceAiStatus(
            !string.IsNullOrEmpty(runtimePath),
            runtimePath,
            serverReady,
            serverReady ? _activeModel : "",
            localPort,
            devicePort,
            $"http://127.0.0.1:{localPort}",
            models);
    }

    public async Task<string> DetectRuntimeAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var check = await adb.ShellAsync(serial,
            $"if [ -x {RemoteRuntimeBinary} ]; then echo {RemoteRuntimeBinary}; " +
            $"elif [ -x {TermuxRuntimeBinary} ]; then echo {TermuxRuntimeBinary}; " +
            "elif command -v llama-server >/dev/null 2>&1; then command -v llama-server; fi",
            TimeSpan.FromSeconds(10), ct);
        return check.Success ? check.Output.Trim() : "";
    }

    public async Task<IReadOnlyList<string>> ListDeviceModelsAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var res = await adb.ShellAsync(serial, $"ls -1 {RemoteModelDir} 2>/dev/null", TimeSpan.FromSeconds(15), ct);
        if (!res.Success) return [];
        return res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task DownloadAndPushModelAsync(
        AdbService adb,
        string serial,
        string fileName,
        string downloadUrl,
        Action<string, int?> reportProgress,
        CancellationToken ct)
    {
        var cacheDir = Path.Combine(SettingsStore.AppDataFolder, "models");
        Directory.CreateDirectory(cacheDir);
        var localPath = Path.Combine(cacheDir, fileName);
        var tempPath = localPath + ".part";

        if (!File.Exists(localPath))
        {
            reportProgress($"Baixando {fileName}…", 0);
            using var response = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1L;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 256, true))
            {
                var buffer = new byte[1024 * 128];
                long readTotal = 0;
                var lastReport = DateTime.UtcNow;
                int bytesRead;
                while ((bytesRead = await remoteStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    readTotal += bytesRead;
                    if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(350))
                    {
                        lastReport = DateTime.UtcNow;
                        int? pct = total > 0 ? (int)Math.Clamp(readTotal * 100L / total, 0, 100) : null;
                        var label = total > 0
                            ? $"Baixando {fileName}: {BackupService.FormatBytes(readTotal)} / {BackupService.FormatBytes(total)}"
                            : $"Baixando {fileName}: {BackupService.FormatBytes(readTotal)}";
                        reportProgress(label, pct);
                    }
                }
            }
            File.Move(tempPath, localPath, true);
        }

        await PushLocalModelAsync(adb, serial, localPath, reportProgress, ct);
    }

    public async Task PushLocalModelAsync(
        AdbService adb,
        string serial,
        string localFilePath,
        Action<string, int?> reportProgress,
        CancellationToken ct)
    {
        var name = Path.GetFileName(localFilePath);
        reportProgress($"Enviando {name} para o aparelho Android ({RemoteModelDir})…", null);
        await adb.ShellAsync(serial, $"mkdir -p {RemoteModelDir}", TimeSpan.FromSeconds(15), ct);
        var push = await adb.RunForDeviceAsync(serial, new[] { "push", localFilePath, $"{RemoteModelDir}/{name}" }, TimeSpan.FromMinutes(30), ct);
        if (!push.Success) throw new InvalidOperationException("Falha ao enviar o modelo para o Android: " + push.Combined);
        reportProgress($"Modelo {name} pronto no aparelho Android.", 100);
    }

    public async Task DeleteDeviceModelAsync(AdbService adb, string serial, string fileName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            throw new InvalidOperationException("Nome de modelo inválido.");
        var res = await adb.ShellAsync(serial, $"rm -f {AdbService.QuoteShell(RemoteModelDir + "/" + fileName)}", TimeSpan.FromSeconds(15), ct);
        if (!res.Success) throw new InvalidOperationException("Não consegui remover o modelo do aparelho.");
    }

    public async Task InstallRuntimeFilesAsync(AdbService adb, string serial, IReadOnlyList<string> localFiles, Action<string> report, CancellationToken ct = default)
    {
        await adb.ShellAsync(serial, $"mkdir -p {RemoteRuntimeDir}", TimeSpan.FromSeconds(15), ct);
        foreach (var file in localFiles)
        {
            var name = Path.GetFileName(file);
            report($"Enviando runtime {name} para o Android…");
            var push = await adb.RunForDeviceAsync(serial, new[] { "push", file, $"{RemoteRuntimeDir}/{name}" }, TimeSpan.FromMinutes(5), ct);
            if (!push.Success) throw new InvalidOperationException($"Falha ao enviar {name}: {push.Combined}");
        }
        await adb.ShellAsync(serial, $"chmod +x {RemoteRuntimeBinary} 2>/dev/null; chmod +x {RemoteRuntimeDir}/*.so* 2>/dev/null; true", TimeSpan.FromSeconds(15), ct);
        report("Runtime llama-server instalado no dispositivo Android.");
    }

    public async Task ForwardPortAsync(AdbService adb, string serial, int localPort, int devicePort, CancellationToken ct = default)
    {
        _localPort = localPort;
        _devicePort = devicePort;
        var res = await adb.RunForDeviceAsync(serial, new[] { "forward", $"tcp:{localPort}", $"tcp:{devicePort}" }, TimeSpan.FromSeconds(12), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao encaminhar porta ADB da IA: " + res.Combined);
    }

    public async Task StartServerOnDeviceAsync(
        AdbService adb,
        string serial,
        string modelFileName,
        HubSettings settings,
        Action<string> report,
        CancellationToken ct)
    {
        StopServer(adb);
        _activeSerial = serial;
        _localPort = settings.AiLocalPort;
        _devicePort = settings.AiDevicePort;

        await ForwardPortAsync(adb, serial, _localPort, _devicePort, ct);

        // If user already started an OpenAI-compatible server on the phone (Termux / PocketPal / Ollama), connect directly!
        if (await CheckHealthAsync(_localPort, ct))
        {
            _activeModel = string.IsNullOrWhiteSpace(modelFileName) ? "Servidor ativo no Android" : modelFileName;
            report($"Conectado ao servidor de IA já ativo no aparelho (porta {_devicePort} → PC:{_localPort}).");
            return;
        }

        var runtime = await DetectRuntimeAsync(adb, serial, ct);
        if (string.IsNullOrEmpty(runtime))
            throw new FileNotFoundException(
                "Runtime llama-server (ARM64) não encontrado no Android. " +
                "Instale o binário ARM64 em 'Importar runtime llama-server' ou inicie llama-server / Ollama no Termux e clique em 'Conectar à porta'.");

        if (string.IsNullOrWhiteSpace(modelFileName))
            throw new InvalidOperationException("Selecione ou baixe um modelo .gguf no aparelho antes de iniciar a IA.");

        var remoteModelPath = $"{RemoteModelDir}/{modelFileName}";
        var threads = Math.Clamp(settings.AiThreads, 1, 12);
        var ctx = Math.Clamp(settings.AiContextSize, 512, 8192);
        var libDir = Path.GetDirectoryName(runtime)?.Replace('\\', '/') ?? RemoteRuntimeDir;
        var cmd = $"LD_LIBRARY_PATH={AdbService.QuoteShell(libDir)} {AdbService.QuoteShell(runtime)} " +
                  $"-m {AdbService.QuoteShell(remoteModelPath)} --host 127.0.0.1 --port {_devicePort} -c {ctx} -t {threads}";

        report($"Iniciando IA local no Android ({modelFileName})…");
        var startInfo = new ProcessStartInfo(adb.AdbPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-s");
        startInfo.ArgumentList.Add(serial);
        startInfo.ArgumentList.Add("shell");
        startInfo.ArgumentList.Add(cmd);

        _serverProcess = Process.Start(startInfo);
        if (_serverProcess is null) throw new InvalidOperationException("Não consegui iniciar o processo ADB do llama-server.");
        _serverProcess.BeginOutputReadLine();
        _serverProcess.BeginErrorReadLine();
        _activeModel = modelFileName;

        // Wait up to 45s for llama-server to load GGUF weights into Android RAM
        for (var i = 0; i < 90; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (_serverProcess.HasExited)
                throw new InvalidOperationException("O motor llama-server encerrou inesperadamente no Android. Verifique se o binário é compatível com a arquitetura ARM64 do aparelho e se há RAM livre.");
            if (await CheckHealthAsync(_localPort, ct))
            {
                report($"IA local pronta no Android! Modelo {modelFileName} carregado em 127.0.0.1:{_localPort}.");
                return;
            }
            await Task.Delay(500, ct);
        }
        throw new TimeoutException("Tempo limite aguardando o carregamento do modelo na RAM do Android.");
    }

    public async Task<bool> CheckHealthAsync(int localPort, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var res = await _http.GetAsync($"http://127.0.0.1:{localPort}/health", cts.Token);
            if (res.IsSuccessStatusCode) return true;
            using var modelsRes = await _http.GetAsync($"http://127.0.0.1:{localPort}/v1/models", cts.Token);
            return modelsRes.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task StreamChatAsync(
        int localPort,
        string systemPrompt,
        IReadOnlyList<(string Role, string Content)> messages,
        Action<string> onToken,
        Action<string> onDone,
        CancellationToken ct)
    {
        var payloadMessages = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            payloadMessages.Add(new { role = "system", content = systemPrompt });
        foreach (var (role, content) in messages)
            payloadMessages.Add(new { role, content });

        var body = JsonSerializer.Serialize(new
        {
            model = string.IsNullOrWhiteSpace(_activeModel) ? "local-android" : _activeModel,
            messages = payloadMessages,
            temperature = 0.7,
            stream = true
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{localPort}/v1/chat/completions")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        var sw = Stopwatch.StartNew();
        var tokenCount = 0;

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errText = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Servidor de IA retornou HTTP {(int)response.StatusCode}: {errText}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (await reader.ReadLineAsync(ct) is { } line)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (data == "[DONE]") break;

            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var first = choices[0];
                    if (first.TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var contentProp) && contentProp.ValueKind == JsonValueKind.String)
                    {
                        var piece = contentProp.GetString();
                        if (!string.IsNullOrEmpty(piece))
                        {
                            tokenCount++;
                            onToken(piece);
                        }
                    }
                }
            }
            catch { }
        }

        sw.Stop();
        var tps = sw.Elapsed.TotalSeconds > 0.05 ? tokenCount / sw.Elapsed.TotalSeconds : 0;
        onDone(tokenCount > 0 ? $"{tokenCount} chunks · {tps:0.0} tok/s · {sw.Elapsed.TotalSeconds:0.1}s" : "Resposta concluída.");
    }

    public void StopServer(AdbService? adb = null)
    {
        if (_serverProcess is { HasExited: false } proc)
        {
            try { proc.Kill(true); } catch { }
        }
        _serverProcess = null;
        _activeModel = "";
        if (adb is not null && !string.IsNullOrWhiteSpace(_activeSerial))
        {
            var serial = _activeSerial;
            _ = Task.Run(async () =>
            {
                try { await adb.ShellAsync(serial, "pkill -f llama-server 2>/dev/null; true", TimeSpan.FromSeconds(6)); }
                catch { }
            });
        }
    }

    public void Dispose()
    {
        StopServer();
        _http.Dispose();
    }
}
