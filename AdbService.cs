using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed class AdbService
{
    public string AdbPath { get; }

    public AdbService()
    {
        AdbPath = FindAdb() ?? throw new FileNotFoundException("Não encontrei o Android Debug Bridge (adb.exe). Instale o Android Platform Tools ou defina ANDROID_SDK_ROOT.");
    }

    public static string? FindAdb()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "adb.exe"),
            Path.Combine(AppContext.BaseDirectory, "scrcpy", "adb.exe"),
            Path.Combine(AppContext.BaseDirectory, "platform-tools", "adb.exe")
        };
        foreach (var variable in new[] { "ANDROID_SDK_ROOT", "ANDROID_HOME" })
        {
            var root = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(root)) candidates.Add(Path.Combine(root, "platform-tools", "adb.exe"));
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Android", "Sdk", "platform-tools", "adb.exe"));

        // Check WinGet scrcpy package (bundles adb.exe)
        try
        {
            var wingetRoot = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetRoot))
            {
                foreach (var pkg in Directory.GetDirectories(wingetRoot, "Genymobile.scrcpy_*"))
                    foreach (var sub in Directory.GetDirectories(pkg, "scrcpy-win64-*"))
                        candidates.Add(Path.Combine(sub, "adb.exe"));
            }
        }
        catch { }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), "adb.exe")); } catch { }
        }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "adb.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    public Task<CommandResult> RunAsync(IEnumerable<string> args, TimeSpan? timeout = null, CancellationToken cancellationToken = default, Action<string>? onOutput = null)
        => ProcessRunner.RunAsync(AdbPath, args, timeout ?? TimeSpan.FromMinutes(3), cancellationToken, onOutput);

    public Task<CommandResult> RunForDeviceAsync(string serial, IEnumerable<string> args, TimeSpan? timeout = null, CancellationToken cancellationToken = default, Action<string>? onOutput = null)
        => RunAsync(new[] { "-s", serial }.Concat(args), timeout, cancellationToken, onOutput);

    public Task<CommandResult> ShellAsync(string serial, string command, TimeSpan? timeout = null, CancellationToken cancellationToken = default, Action<string>? onOutput = null)
        => RunForDeviceAsync(serial, new[] { "shell", command }, timeout, cancellationToken, onOutput);

    public async Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(new[] { "devices", "-l" }, TimeSpan.FromSeconds(12), cancellationToken);
        if (!result.Success) throw new InvalidOperationException(result.Combined);
        var devices = new List<DeviceInfo>();
        foreach (var raw in result.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0
                || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith('*'))
                continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                devices.Add(new DeviceInfo(parts[0], parts[1], string.Join(' ', parts.Skip(2))));
        }
        return devices;
    }

    public async Task<DeviceTelemetry> GetTelemetryAsync(DeviceInfo device, CancellationToken cancellationToken = default)
    {
        var propsTask = ShellAsync(device.Serial,
            "printf '%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n' " +
            "\"$(getprop ro.product.manufacturer)\" " +
            "\"$(getprop ro.product.model)\" " +
            "\"$(getprop ro.product.marketname)\" " +
            "\"$(getprop ro.build.version.release)\" " +
            "\"$(getprop ro.build.version.sdk)\" " +
            "\"$(getprop ro.product.cpu.abi)\"",
            TimeSpan.FromSeconds(15), cancellationToken);
        var batteryTask = ShellAsync(device.Serial, "dumpsys battery", TimeSpan.FromSeconds(15), cancellationToken);
        var memTask = ShellAsync(device.Serial, "head -n 3 /proc/meminfo", TimeSpan.FromSeconds(15), cancellationToken);
        var storageTask = ShellAsync(device.Serial, "df -k /sdcard", TimeSpan.FromSeconds(15), cancellationToken);
        var ipTask = ShellAsync(device.Serial, "ip route", TimeSpan.FromSeconds(10), cancellationToken);

        await Task.WhenAll(propsTask, batteryTask, memTask, storageTask, ipTask);

        var propLines = (await propsTask).Output.Replace("\r", "").Split('\n');
        string Prop(int i) => i < propLines.Length ? propLines[i].Trim() : "";
        var manufacturer = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Prop(0).ToLowerInvariant());
        var model = Prop(1);
        var marketName = Prop(2);
        var android = Prop(3);
        var sdk = Prop(4);
        var abi = Prop(5);
        var displayName = !string.IsNullOrWhiteSpace(marketName)
            ? marketName
            : (!string.IsNullOrWhiteSpace(manufacturer) && !model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase)
                ? $"{manufacturer} {model}".Trim()
                : (string.IsNullOrWhiteSpace(model) ? "Dispositivo Android" : model));

        var battery = (await batteryTask).Output;
        var level = Regex.Match(battery, @"level:\s*(\d+)").Groups[1].Value;
        var tempRaw = Regex.Match(battery, @"temperature:\s*(\d+)").Groups[1].Value;
        var tempC = int.TryParse(tempRaw, out var tVal) ? $"{tVal / 10.0:0.0} °C" : "—";
        var usb = Regex.Match(battery, @"USB powered:\s*(true|false)").Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);

        var mem = (await memTask).Output;
        var memTotalKb = ParseMemKb(mem, "MemTotal");
        var memAvailKb = ParseMemKb(mem, "MemAvailable");
        var ramSummary = memTotalKb > 0
            ? $"{(memTotalKb - memAvailKb) / 1048576.0:0.0} / {memTotalKb / 1048576.0:0.0} GB"
            : "—";

        var storageLine = (await storageTask).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
        var storageSummary = FormatStorageSummary(storageLine);

        var ipMatch = Regex.Match((await ipTask).Output, @"src\s+(\d{1,3}(?:\.\d{1,3}){3})");
        var ipAddress = ipMatch.Success ? ipMatch.Groups[1].Value : "";

        return new DeviceTelemetry(
            device.Serial, manufacturer, model, displayName,
            android, sdk, abi, level, tempC, usb,
            ramSummary, storageSummary, ipAddress, device.Transport);
    }

    // === WIRELESS ADB ===
    public async Task<string> EnableWirelessAndConnectAsync(string usbSerial, int port = 5555, CancellationToken ct = default)
    {
        var ipRes = await ShellAsync(usbSerial, "ip route", TimeSpan.FromSeconds(10), ct);
        var match = Regex.Match(ipRes.Output, @"src\s+(\d{1,3}(?:\.\d{1,3}){3})");
        if (!match.Success) throw new InvalidOperationException("Não detectei o IP Wi-Fi do aparelho. Conecte o celular na mesma rede Wi-Fi do PC.");
        var ip = match.Groups[1].Value;
        var tcp = await RunForDeviceAsync(usbSerial, new[] { "tcpip", port.ToString(CultureInfo.InvariantCulture) }, TimeSpan.FromSeconds(15), ct);
        if (!tcp.Success) throw new InvalidOperationException("Falha ao ativar ADB via Wi-Fi: " + tcp.Combined);
        await Task.Delay(1800, ct);
        var endpoint = $"{ip}:{port}";
        var conn = await RunAsync(new[] { "connect", endpoint }, TimeSpan.FromSeconds(15), ct);
        if (!conn.Success || conn.Combined.Contains("failed", StringComparison.OrdinalIgnoreCase) || conn.Combined.Contains("unable", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Não consegui conectar via Wi-Fi: " + conn.Combined);
        return endpoint;
    }

    public async Task<string> ConnectWirelessAsync(string endpoint, CancellationToken ct = default)
    {
        var target = endpoint.Trim();
        if (!target.Contains(':')) target += ":5555";
        var res = await RunAsync(new[] { "connect", target }, TimeSpan.FromSeconds(15), ct);
        if (!res.Success || res.Combined.Contains("failed", StringComparison.OrdinalIgnoreCase) || res.Combined.Contains("unable", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(res.Combined.Length > 0 ? res.Combined : "Falha na conexão Wi-Fi.");
        return res.Combined;
    }

    public async Task<string> PairWirelessAsync(string endpoint, string code, CancellationToken ct = default)
    {
        var res = await RunAsync(new[] { "pair", endpoint.Trim(), code.Trim() }, TimeSpan.FromSeconds(20), ct);
        if (!res.Success || res.Combined.Contains("failed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(res.Combined.Length > 0 ? res.Combined : "Falha no pareamento ADB.");
        return res.Combined;
    }

    public Task<CommandResult> DisconnectWirelessAsync(string endpoint, CancellationToken ct = default)
        => RunAsync(string.IsNullOrWhiteSpace(endpoint) ? new[] { "disconnect" } : new[] { "disconnect", endpoint.Trim() }, TimeSpan.FromSeconds(12), ct);

    // === CLIPBOARD SYNC (KDE Connect / Phone Link style) ===
    public async Task SendClipboardAsync(string serial, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(text)) throw new InvalidOperationException("A área de transferência está vazia.");
        var safe = QuoteShell(text);
        var res = await ShellAsync(serial, $"cmd clipboard set-text {safe}", TimeSpan.FromSeconds(10), ct);
        if (res.Success && !res.Combined.Contains("Error", StringComparison.OrdinalIgnoreCase) && !res.Combined.Contains("Unknown", StringComparison.OrdinalIgnoreCase))
            return;
        // Fallback for older Android versions: type into focused field if short, or inform user
        throw new InvalidOperationException("Este Android não expõe 'cmd clipboard set-text' via ADB. Com o espelhamento integrado aberto, Ctrl+C / Ctrl+V sincroniza automaticamente via scrcpy.");
    }

    public async Task<string> GetClipboardAsync(string serial, CancellationToken ct = default)
    {
        var res = await ShellAsync(serial, "cmd clipboard get-text", TimeSpan.FromSeconds(10), ct);
        if (res.Success && !res.Combined.Contains("Unknown command", StringComparison.OrdinalIgnoreCase))
            return res.Output.Trim();
        throw new InvalidOperationException("Este Android restringe leitura direta do clipboard via shell. Use o espelhamento integrado (scrcpy) para copiar e colar bidirecionalmente.");
    }

    // === NOTIFICATIONS READER (KDE Connect / Phone Link style) ===
    public async Task<IReadOnlyList<NotificationItem>> GetNotificationsAsync(string serial, CancellationToken ct = default)
    {
        var res = await ShellAsync(serial, "dumpsys notification --noredact", TimeSpan.FromSeconds(20), ct);
        if (!res.Success) throw new InvalidOperationException("Não consegui ler notificações via ADB.");
        var items = new List<NotificationItem>();
        var blocks = Regex.Split(res.Output, @"NotificationRecord\(");
        foreach (var block in blocks.Skip(1))
        {
            var pkg = Regex.Match(block, @"pkg=([^\s]+)").Groups[1].Value;
            if (string.IsNullOrWhiteSpace(pkg) || pkg == "android" || pkg == "com.android.systemui") continue;
            var title = Regex.Match(block, @"android\.title=String\s*\(([^)\r\n]+)\)").Groups[1].Value.Trim();
            var text = Regex.Match(block, @"android\.text=String\s*\(([^)\r\n]+)\)").Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(text)) continue;
            var postMatch = Regex.Match(block, @"postTime=(\d+)");
            var timeStr = "";
            if (postMatch.Success && long.TryParse(postMatch.Groups[1].Value, out var ms) && ms > 1000000000000L)
                timeStr = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm");
            items.Add(new NotificationItem(pkg, string.IsNullOrWhiteSpace(title) ? pkg : title, text, timeStr));
            if (items.Count >= 25) break;
        }
        return items;
    }

    // === HARDWARE & MEDIA CONTROLS ===
    public Task<CommandResult> SendKeyEventAsync(string serial, int keyCode, CancellationToken ct = default)
        => ShellAsync(serial, $"input keyevent {keyCode}", TimeSpan.FromSeconds(10), ct);

    public Task<CommandResult> SetBrightnessAsync(string serial, int value, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(value, 10, 255);
        return ShellAsync(serial, $"settings put system screen_brightness_mode 0 && settings put system screen_brightness {clamped}", TimeSpan.FromSeconds(10), ct);
    }

    // === APP MANAGER (ADB AppControl style) ===
    public async Task<IReadOnlyList<AppPackageInfo>> ListPackagesAsync(string serial, bool includeSystem, CancellationToken ct = default)
    {
        var userTask = ShellAsync(serial, "pm list packages -3", TimeSpan.FromSeconds(30), ct);
        var disabledTask = ShellAsync(serial, "pm list packages -d", TimeSpan.FromSeconds(30), ct);
        var allTask = includeSystem ? ShellAsync(serial, "pm list packages", TimeSpan.FromSeconds(30), ct) : null;

        await Task.WhenAll(allTask is null ? new[] { userTask, disabledTask } : new[] { userTask, disabledTask, allTask });

        var userSet = ParsePackageSet((await userTask).Output);
        var disabledSet = ParsePackageSet((await disabledTask).Output);
        var source = allTask is not null ? ParsePackageSet((await allTask).Output) : userSet;

        return source
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => new AppPackageInfo(p, !userSet.Contains(p), !disabledSet.Contains(p)))
            .ToArray();
    }

    public Task<CommandResult> LaunchAppAsync(string serial, string packageName, CancellationToken ct = default)
        => ShellAsync(serial, $"monkey -p {QuoteShell(packageName)} -c android.intent.category.LAUNCHER 1", TimeSpan.FromSeconds(20), ct);

    public Task<CommandResult> ForceStopAppAsync(string serial, string packageName, CancellationToken ct = default)
        => ShellAsync(serial, $"am force-stop {QuoteShell(packageName)}", TimeSpan.FromSeconds(15), ct);

    public Task<CommandResult> SetAppEnabledAsync(string serial, string packageName, bool enabled, CancellationToken ct = default)
        => ShellAsync(serial, enabled ? $"pm enable {QuoteShell(packageName)}" : $"pm disable-user --user 0 {QuoteShell(packageName)}", TimeSpan.FromSeconds(20), ct);

    public Task<CommandResult> UninstallAppAsync(string serial, string packageName, CancellationToken ct = default)
        => RunForDeviceAsync(serial, new[] { "uninstall", packageName }, TimeSpan.FromMinutes(2), ct);

    public async Task<string> ExtractApkAsync(string serial, string packageName, string destinationFolder, CancellationToken ct = default)
    {
        var pathRes = await ShellAsync(serial, $"pm path {QuoteShell(packageName)}", TimeSpan.FromSeconds(15), ct);
        var apkLine = pathRes.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("package:", StringComparison.Ordinal));
        if (apkLine is null) throw new InvalidOperationException("Não encontrei o caminho do APK para este pacote.");
        var remoteApk = apkLine["package:".Length..].Trim();
        Directory.CreateDirectory(destinationFolder);
        var localFile = Path.Combine(destinationFolder, $"{packageName}.apk");
        var pull = await RunForDeviceAsync(serial, new[] { "pull", remoteApk, localFile }, TimeSpan.FromMinutes(3), ct);
        if (!pull.Success) throw new InvalidOperationException("Falha ao extrair APK: " + pull.Combined);
        return localFile;
    }

    public static async Task<string> OutputAsync(Task<CommandResult> task)
    {
        var result = await task;
        if (!result.Success) throw new InvalidOperationException(result.Combined.Length > 0 ? result.Combined : $"Comando terminou com código {result.ExitCode}.");
        return result.Output.Trim();
    }

    internal static string QuoteShell(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static HashSet<string> ParsePackageSet(string output)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("package:", StringComparison.Ordinal))
            {
                var pkg = trimmed["package:".Length..].Trim();
                if (pkg.Length > 0) set.Add(pkg);
            }
        }
        return set;
    }

    private static long ParseMemKb(string memInfo, string key)
    {
        var m = Regex.Match(memInfo, $@"{key}:\s+(\d+)");
        return m.Success && long.TryParse(m.Groups[1].Value, out var val) ? val : 0;
    }

    private static string FormatStorageSummary(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5) return line;
        if (!long.TryParse(parts[1], out var total) || !long.TryParse(parts[3], out var available)) return line;
        return $"{BackupService.FormatBytes(available * 1024)} livres de {BackupService.FormatBytes(total * 1024)}";
    }
}

internal static class ProcessRunner
{
    public static async Task<CommandResult> RunAsync(string executable, IEnumerable<string> args, TimeSpan timeout,
        CancellationToken cancellationToken = default, Action<string>? onOutput = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var output = new StringBuilder();
        var error = new StringBuilder();
        var outEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) { outEof.TrySetResult(); return; }
            lock (output) output.AppendLine(e.Data);
            onOutput?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) { errEof.TrySetResult(); return; }
            lock (error) error.AppendLine(e.Data);
            onOutput?.Invoke(e.Data);
        };
        if (!process.Start()) throw new InvalidOperationException($"Não consegui iniciar {Path.GetFileName(executable)}.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try { await process.WaitForExitAsync(timeoutCts.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            var limitText = timeout.TotalSeconds < 60
                ? $"{Math.Ceiling(timeout.TotalSeconds):0} s"
                : $"{timeout.TotalMinutes:0.#} min";
            throw new TimeoutException($"{Path.GetFileName(executable)} excedeu o tempo limite de {limitText}.");
        }
        await Task.WhenAny(Task.WhenAll(outEof.Task, errEof.Task), Task.Delay(2000));
        string outText, errText;
        lock (output) outText = output.ToString();
        lock (error) errText = error.ToString();
        return new CommandResult(process.ExitCode, outText, errText);
    }

    public static async Task<int> RunBinaryToFileAsync(string executable, IEnumerable<string> args, string outputPath, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Não consegui iniciar o comando de captura.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await using var file = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 128, true);
            var copy = process.StandardOutput.BaseStream.CopyToAsync(file, cts.Token);
            var error = process.StandardError.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            await copy;
            var errors = await error;
            await file.FlushAsync(cts.Token);
            if (process.ExitCode != 0) throw new InvalidOperationException(errors);
            return process.ExitCode;
        }
        catch
        {
            try { process.Kill(true); } catch { }
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
            throw;
        }
    }
}
