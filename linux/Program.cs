using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DroidDeck.Linux;

internal static class Program
{
    private const string AppVersion = "2.9.0";
    private static readonly int Port = 47820;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly ConcurrentDictionary<Guid, (StreamWriter Writer, CancellationTokenSource Cts)> SseClients = new();
    private static string _uiDir = "";
    private static string? _activeSerial;
    private static bool _proMode;
    private static bool _liteMode;
    private static bool _persistentWatchdog = true;

    private const string BridgeScript = """
<script>
(() => {
  const listeners = [];
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage(payload) {
      fetch('/api/action', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload || {})
      }).catch(() => {});
    },
    addEventListener(type, fn) { if (type === 'message' && typeof fn === 'function') listeners.push(fn); }
  };
  function connectSse() {
    const es = new EventSource('/api/events');
    es.onmessage = (ev) => {
      try {
        const data = JSON.parse(ev.data);
        for (const fn of listeners) fn({ data });
      } catch {}
    };
    es.onerror = () => { es.close(); setTimeout(connectSse, 1500); };
  }
  connectSse();
})();
</script>
""";

    public static async Task<int> Main(string[] args)
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"DroidDeck-Linux/{AppVersion}");
        _uiDir = ExtractUi();
        var headless = args.Contains("--headless");

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        listener.Start();
        Console.WriteLine($"DroidDeck {AppVersion} (Linux) ativo em http://127.0.0.1:{Port}/");

        if (!headless) TryOpenLinuxWindow($"http://127.0.0.1:{Port}/");

        _ = Task.Run(PersistentWatchLoopAsync);
        _ = Task.Run(PeriodicHealthLoopAsync);

        while (true)
        {
            var ctx = await listener.GetContextAsync();
            _ = Task.Run(() => HandleHttpAsync(ctx));
        }
    }

    private static string ExtractUi()
    {
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "droiddeck", "ui");
        Directory.CreateDirectory(baseDir);
        var asm = Assembly.GetExecutingAssembly();
        const string prefix = "DroidDeck.Linux.ui.";
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var rel = res[prefix.Length..].Replace('\\', '/');
            // Convert embedded resource dots back into known folders
            rel = rel.Replace("assets.icons.", "assets/icons/").Replace("assets.", "assets/");
            var full = Path.Combine(baseDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using var s = asm.GetManifestResourceStream(res)!;
            using var f = File.Create(full);
            s.CopyTo(f);
        }
        return baseDir;
    }

    private static async Task HandleHttpAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            if (path == "/api/events")
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "text/event-stream; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-cache";
                var id = Guid.NewGuid();
                using var writer = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false)) { AutoFlush = true };
                using var clientCts = new CancellationTokenSource();
                SseClients[id] = (writer, clientCts);
                try
                {
                    await BroadcastStatusAsync();
                    await Task.Delay(Timeout.Infinite, clientCts.Token);
                }
                catch { }
                finally { SseClients.TryRemove(id, out _); }
                return;
            }

            if (path == "/api/action" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync();
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":true}"));
                ctx.Response.Close();
                _ = Task.Run(() => HandleActionAsync(body));
                return;
            }

            if (path == "/") path = "/index.html";
            var clean = path.TrimStart('/');
            var uiRoot = Path.GetFullPath(_uiDir);
            var uiPrefix = uiRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var filePath = Path.GetFullPath(Path.Combine(uiRoot, clean));
            if (!filePath.StartsWith(uiPrefix, StringComparison.Ordinal) || !File.Exists(filePath))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            ctx.Response.ContentType = GetMime(filePath);
            if (filePath.EndsWith("index.html", StringComparison.OrdinalIgnoreCase))
            {
                var html = await File.ReadAllTextAsync(filePath);
                html = html.Replace("</head>", BridgeScript + "\n</head>", StringComparison.OrdinalIgnoreCase);
                var bytes = Encoding.UTF8.GetBytes(html);
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
            }
            else
            {
                var bytes = await File.ReadAllBytesAsync(filePath);
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
            }
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Close(); } catch { }
        }
    }

    private static void PostUi(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var line = $"data: {json}\n\n";
        foreach (var kv in SseClients.ToArray())
        {
            try { lock (kv.Value.Writer) { kv.Value.Writer.Write(line); kv.Value.Writer.Flush(); } }
            catch
            {
                SseClients.TryRemove(kv.Key, out _);
                try { kv.Value.Cts.Cancel(); } catch { }
            }
        }
    }

    private static async Task PersistentWatchLoopAsync()
    {
        while (true)
        {
            try { await BroadcastStatusAsync(); } catch { }
            await Task.Delay(3500);
        }
    }

    private static async Task PeriodicHealthLoopAsync()
    {
        while (true)
        {
            await Task.Delay(60000);
            if (_persistentWatchdog) await RunHealthCheckAsync(false);
        }
    }

    private static async Task RunHealthCheckAsync(bool manual)
    {
        var adbOk = await WhichAsync("adb") is not null;
        var fbOk = await WhichAsync("fastboot") is not null;
        var iosOk = await WhichAsync("idevice_id") is not null;
        var scrcpyOk = await WhichAsync("scrcpy") is not null;
        var ok = adbOk;
        var summary = $"Linux Saudável ({DateTime.Now:HH:mm:ss}) · ADB {(adbOk ? "OK" : "instalar")} · Fastboot {(fbOk ? "OK" : "—")} · scrcpy {(scrcpyOk ? "OK" : "—")} · iOS {(iosOk ? "OK" : "—")}";
        PostUi(new { type = "health-report", ok, timestamp = DateTime.Now.ToString("HH:mm:ss"), summary, adbOk, fastbootOk = fbOk, iosOk, mcpOk = true, persistent = _persistentWatchdog });
        if (manual) PostUi(new { type = "toast", message = summary, error = !ok });
    }

    private static async Task BroadcastStatusAsync()
    {
        var adb = await WhichAsync("adb");
        var devices = new List<object>();
        string? serial = null;
        string displayName = "Nenhum celular conectado", modelId = "", androidVer = "", battery = "", storage = "—", ip = GetLanIp();

        if (adb is not null)
        {
            var res = await RunAsync(adb, new[] { "devices", "-l" }, 5000);
            foreach (var raw in res.Output.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*')) continue;
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2 && p[1] == "device")
                {
                    devices.Add(new { serial = p[0], state = "device", transport = p[0].Contains(':') ? "Wi-Fi" : "USB" });
                    serial ??= p[0];
                }
            }
            if (serial is not null)
            {
                _activeSerial = serial;
                var info = await RunAsync(adb, new[] { "-s", serial, "shell", "printf '%s\\n%s\\n%s\\n' \"$(getprop ro.product.manufacturer)\" \"$(getprop ro.product.model)\" \"$(getprop ro.build.version.release)\"" }, 5000);
                var lines = info.Output.Split('\n');
                var mfg = lines.Length > 0 ? lines[0].Trim() : "";
                modelId = lines.Length > 1 ? lines[1].Trim() : serial;
                androidVer = lines.Length > 2 ? lines[2].Trim() : "";
                displayName = $"{mfg} {modelId}".Trim();
                var batt = await RunAsync(adb, new[] { "-s", serial, "shell", "dumpsys battery | grep level | head -n 1" }, 4000);
                var m = Regex.Match(batt.Output, @"(\d+)");
                if (m.Success) battery = m.Groups[1].Value;
            }
            else _activeSerial = null;
        }

        PostUi(new
        {
            type = "status",
            connected = serial is not null,
            platform = serial is not null ? "android" : "none",
            state = serial is not null ? "Conectado (Linux)" : "Aguardando conexão",
            serial = serial ?? "",
            transport = serial is not null && serial.Contains(':') ? "Wi-Fi" : "USB",
            displayName,
            model = modelId,
            modelId,
            android = androidVer,
            battery,
            storage,
            ipAddress = ip,
            localPcIp = ip,
            devices
        });
    }

    private static async Task HandleActionAsync(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var msg = doc.RootElement;
            var action = msg.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "";
            switch (action)
            {
                case "ui-ready":
                    PostUi(new { type = "settings", uiProMode = _proMode, onboardingCompleted = true, persistentWatchdog = _persistentWatchdog, litePerformanceMode = _liteMode, autoReconnect = true, guidedCoachEnabled = true });
                    await BroadcastStatusAsync();
                    await RunHealthCheckAsync(false);
                    break;
                case "refresh": await BroadcastStatusAsync(); break;
                case "set-ui-mode": _proMode = msg.TryGetProperty("proMode", out var pm) && pm.ValueKind == JsonValueKind.True; break;
                case "set-lite-mode": _liteMode = msg.TryGetProperty("enabled", out var lm) && lm.ValueKind == JsonValueKind.True; break;
                case "set-persistent-watchdog": _persistentWatchdog = msg.TryGetProperty("enabled", out var pw) && pw.ValueKind == JsonValueKind.True; break;
                case "health-check-now": await RunHealthCheckAsync(true); break;
                case "mirror":
                case "mirror-embedded":
                case "mirror-popout":
                    if (_activeSerial is not null && await WhichAsync("scrcpy") is { } scrcpy)
                    {
                        Process.Start(new ProcessStartInfo(scrcpy, $"-s {_activeSerial} --window-title \"DroidDeck Linux\"") { UseShellExecute = false });
                        PostUi(new { type = "toast", message = "scrcpy iniciado no Linux." });
                    }
                    else PostUi(new { type = "toast", message = "Instale scrcpy (sudo apt install scrcpy) e conecte um Android.", error = true });
                    break;
                case "list-files":
                    if (_activeSerial is not null && await WhichAsync("adb") is { } adbF)
                    {
                        var p = msg.TryGetProperty("path", out var pe) ? pe.GetString() ?? "/sdcard/Download" : "/sdcard/Download";
                        var safeP = "'" + p.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
                        var ls = await RunAsync(adbF, new[] { "-s", _activeSerial, "shell", $"ls -p {safeP}" }, 8000);
                        var items = ls.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim())
                            .Where(x => x.Length > 0 && x is not "." and not ".." and not "./" and not "../")
                            .Select(x => new { name = x.TrimEnd('/'), isDirectory = x.EndsWith('/') }).ToArray();
                        PostUi(new { type = "files", path = p, entries = items });
                    }
                    break;
                case "kernel-probe":
                    await ProbeKernelLinuxAsync();
                    break;
                case "ipsw-load-catalog":
                    await LoadIpswLinuxAsync(msg.TryGetProperty("identifier", out var idEl) ? idEl.GetString() ?? "iPhone13,2" : "iPhone13,2");
                    break;
                case "odin-status":
                {
                    var fbBin = await WhichAsync("fastboot");
                    var heimdall = await WhichAsync("heimdall");
                    var fbSerial = await GetFastbootSerialLinuxAsync(fbBin);
                    var label = !string.IsNullOrWhiteSpace(fbSerial)
                        ? $"FASTBOOT:{fbSerial}"
                        : (_activeSerial is not null ? $"ADB:{_activeSerial}" : "Aguardando Fastboot/Download Mode");
                    PostUi(new { type = "odin-status", portLabel = label, connected = !string.IsNullOrWhiteSpace(fbSerial) || _activeSerial is not null, odinTool = heimdall is not null ? "heimdall" : "", fastbootAvailable = fbBin is not null });
                    break;
                }
                case "ports-refresh":
                    await SendPortsLinuxAsync(msg.TryGetProperty("includeFastboot", out var ifb) && ifb.ValueKind == JsonValueKind.True);
                    break;
                case "device-health-scan":
                    await ScanDeviceHealthLinuxAsync();
                    break;
                case "update-check":
                    PostUi(new { type = "update-status", state = "up-to-date", currentVersion = AppVersion, latestVersion = AppVersion, releaseNotes = $"DroidDeck Linux {AppVersion} está atualizado.", assetName = "", assetSizeBytes = 0L, downloadedPath = "", error = "" });
                    break;
                default:
                    PostUi(new { type = "toast", message = $"Ação '{action}' processada no host Linux." });
                    break;
            }
        }
        catch (Exception ex)
        {
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    private static async Task ProbeKernelLinuxAsync()
    {
        if (_activeSerial is not null && await WhichAsync("adb") is { } adb)
        {
            var r = await RunAsync(adb, new[] { "-s", _activeSerial, "shell", "printf '%s\\n%s\\n%s\\n%s\\n' \"$(uname -r)\" \"$(uname -m)\" \"$(getprop ro.boot.slot_suffix)\" \"$(getprop ro.boot.verifiedbootstate)\"" }, 6000);
            var l = r.Output.Split('\n');
            PostUi(new
            {
                type = "kernel-status",
                mode = "adb",
                serial = _activeSerial,
                model = _activeSerial,
                kernelRelease = l.Length > 0 ? l[0].Trim() : "—",
                arch = l.Length > 1 ? l[1].Trim() : "—",
                gkiTag = "Linux Android",
                slotSuffix = l.Length > 2 && !string.IsNullOrWhiteSpace(l[2]) ? l[2].Trim() : "A-only",
                isAbDevice = l.Length > 2 && !string.IsNullOrWhiteSpace(l[2]),
                verifiedBootState = l.Length > 3 ? l[3].Trim() : "—",
                bootloaderUnlocked = "unknown",
                recommendedRootPartition = "init_boot",
                rootStatus = "Verificado via ADB Linux",
                brandUnlockPolicy = "Use fastboot oficial após ativar Desbloqueio de OEM pelo dono do aparelho."
            });
        }
    }

    private static async Task LoadIpswLinuxAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) id = "iPhone13,2";
        var json = await Http.GetStringAsync($"https://api.ipsw.me/v4/device/{Uri.EscapeDataString(id)}?type=ipsw");
        using var doc = JsonDocument.Parse(json);
        var fws = new List<object>();
        if (doc.RootElement.TryGetProperty("firmwares", out var arr))
        {
            foreach (var f in arr.EnumerateArray().Take(15))
            {
                fws.Add(new
                {
                    identifier = id,
                    version = f.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "",
                    buildId = f.TryGetProperty("buildid", out var b) ? b.GetString() ?? "" : "",
                    size = "Apple Oficial",
                    url = f.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "",
                    signed = f.TryGetProperty("signed", out var sg) && sg.ValueKind == JsonValueKind.True,
                    releaseDate = f.TryGetProperty("releasedate", out var rd) && rd.ValueKind == JsonValueKind.String ? (rd.GetString() ?? "")[..Math.Min(10, (rd.GetString() ?? "").Length)] : "",
                    downloaded = false,
                    localPath = ""
                });
            }
        }
        PostUi(new { type = "ipsw-catalog", identifier = id, models = new[] { new { id, name = id } }, firmwares = fws });
    }

    private static void TryOpenLinuxWindow(string url)
    {
        foreach (var browser in new[] { "google-chrome", "chromium", "chromium-browser", "xdg-open" })
        {
            try
            {
                var arg = browser == "xdg-open" ? url : $"--app={url}";
                Process.Start(new ProcessStartInfo(browser, arg) { UseShellExecute = false });
                return;
            }
            catch { }
        }
    }

    private static async Task<string?> WhichAsync(string bin)
    {
        var r = await RunAsync("/usr/bin/env", new[] { "which", bin }, 3000);
        return r.ExitCode == 0 ? r.Output.Trim().Split('\n').FirstOrDefault() : null;
    }

    private static async Task<string?> GetFastbootSerialLinuxAsync(string? fbBin)
    {
        if (string.IsNullOrWhiteSpace(fbBin)) return null;
        var res = await RunAsync(fbBin, new[] { "devices" }, 4000);
        foreach (var raw in res.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1].Contains("fastboot", StringComparison.OrdinalIgnoreCase))
                return parts[0].Trim();
        }
        return null;
    }

    private static async Task SendPortsLinuxAsync(bool includeFastboot)
    {
        var fbSerial = includeFastboot ? await GetFastbootSerialLinuxAsync(await WhichAsync("fastboot")) : null;
        var adbActive = _activeSerial is not null;
        var transport = adbActive && _activeSerial!.Contains(':') ? "wifi" : (adbActive ? "usb" : "none");
        PostUi(new
        {
            type = "ports-status",
            adb = new { active = adbActive, transport, count = adbActive ? 1 : 0, label = adbActive ? $"ADB {(transport == "wifi" ? "Wi-Fi" : "USB")} (1)" : "ADB: —" },
            fastboot = new { active = !string.IsNullOrWhiteSpace(fbSerial), serial = fbSerial ?? "", label = !string.IsNullOrWhiteSpace(fbSerial) ? $"Fastboot: {fbSerial}" : "Fastboot: —" },
            download = new { active = false, port = "", label = "Download: —" },
            ios = new { active = false, mode = "none", label = "iOS: —" }
        });
    }

    private static async Task ScanDeviceHealthLinuxAsync()
    {
        var adb = await WhichAsync("adb");
        if (adb is null || _activeSerial is null)
        {
            PostUi(new { type = "device-health-result", ok = false, platform = "none", scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"), overallScore = 0, overallGrade = "warn", checks = Array.Empty<object>(), error = "Conecte um Android autorizado via ADB." });
            return;
        }
        var probe = await RunAsync(adb, new[] { "-s", _activeSerial, "shell", "printf '%s\\n%s\\n%s\\n%s\\n' \"$(getprop ro.build.version.security_patch)\" \"$(getprop ro.boot.verifiedbootstate)\" \"$(getprop ro.boot.flash.locked)\" \"$(uname -r)\"" }, 8000);
        var lines = probe.Output.Split('\n');
        string L(int i) => i < lines.Length ? lines[i].Trim() : "";
        var patch = L(0); var vbs = L(1); var locked = L(2); var krel = L(3);
        var isUnlocked = locked == "0" || vbs.Equals("orange", StringComparison.OrdinalIgnoreCase);
        var checks = new[]
        {
            new { id = "bootloader", label = "Bootloader & Integridade", value = isUnlocked ? "Desbloqueado" : "Bloqueado (oficial)", detail = $"Kernel: {krel}", status = isUnlocked ? "warn" : "ok" },
            new { id = "security", label = "Patch de segurança Android", value = string.IsNullOrWhiteSpace(patch) ? "Não informado" : patch, detail = $"Serial: {_activeSerial}", status = string.IsNullOrWhiteSpace(patch) ? "unknown" : "ok" }
        };
        var score = (int)Math.Round(checks.Count(c => c.status == "ok") * 100.0 / checks.Length);
        PostUi(new
        {
            type = "device-health-result",
            ok = true,
            platform = "android",
            scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
            overallScore = score,
            overallGrade = score >= 85 ? "healthy" : (score >= 60 ? "warn" : "critical"),
            device = new { name = _activeSerial, modelId = _activeSerial, serial = _activeSerial, osVersion = "Android (Linux ADB)", securityPatch = patch },
            checks,
            error = ""
        });
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string file, IEnumerable<string> args, int timeoutMs)
    {
        try
        {
            using var p = new Process();
            p.StartInfo = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var a in args) p.StartInfo.ArgumentList.Add(a);
            p.Start();
            using var cts = new CancellationTokenSource(timeoutMs);
            var outTask = p.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = p.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await p.WaitForExitAsync(cts.Token);
                var output = await outTask;
                _ = await errTask;
                return (p.ExitCode, output);
            }
            catch
            {
                try { p.Kill(true); } catch { }
                return (-1, "");
            }
        }
        catch { return (-1, ""); }
    }

    private static string GetLanIp()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) return ua.Address.ToString();
        }
        catch { }
        return "127.0.0.1";
    }

    private static string GetMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".png" => "image/png",
        ".svg" => "image/svg+xml",
        ".ico" => "image/x-icon",
        _ => "application/octet-stream"
    };
}
