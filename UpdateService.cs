using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record UpdateCheckResult(
    string State, // "available", "up-to-date", "ready", "error"
    string CurrentVersion,
    string LatestVersion,
    string ReleaseNotes,
    string AssetName,
    long AssetSizeBytes,
    string DownloadUrl,
    string LocalInstallerPath,
    string Error);

/// <summary>
/// Transparent self-updater for DroidDeck. Checks local release drops (Downloads/release)
/// and optional remote GitHub Releases JSON feed, downloads new installers with progress,
/// and applies Inno Setup silently (/VERYSILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS).
/// </summary>
internal sealed class UpdateService : IDisposable
{
    public const string CurrentVersion = "2.9.0";
    public const string DefaultReleaseFeedUrl = "https://api.github.com/repos/rd777unlock/droiddeck/releases/latest";
    private readonly HttpClient _http;
    public string UpdatesDirectory { get; }

    public UpdateService()
    {
        UpdatesDirectory = Path.Combine(SettingsStore.AppDataFolder, "updates");
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(15) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DroidDeck", CurrentVersion));
    }

    private async Task<HttpResponseMessage> SendHttpsWithRedirectsAsync(Uri initialUri, bool acceptJson, HttpCompletionOption completion, CancellationToken ct)
    {
        var current = initialUri;
        for (var hop = 0; hop <= 5; hop++)
        {
            if (current.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("Redirecionamento não-HTTPS bloqueado por segurança.");
            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            if (acceptJson) req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var resp = await _http.SendAsync(req, completion, ct);
            if ((int)resp.StatusCode is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc)
            {
                var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                resp.Dispose();
                current = next;
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Muitos redirecionamentos ao baixar atualização.");
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(string? remoteFeedUrl, CancellationToken ct = default)
    {
        // 1) Check local release folders first (instant, works offline & picks up local builds)
        var localBest = FindNewestLocalInstaller();
        if (localBest is not null && IsNewerVersion(localBest.Value.Version, CurrentVersion))
        {
            var fi = new FileInfo(localBest.Value.Path);
            return new UpdateCheckResult(
                State: "ready",
                CurrentVersion: CurrentVersion,
                LatestVersion: localBest.Value.Version,
                ReleaseNotes: $"Instalador local encontrado pronto para aplicação automática ({fi.Name}).",
                AssetName: fi.Name,
                AssetSizeBytes: fi.Length,
                DownloadUrl: "",
                LocalInstallerPath: fi.FullName,
                Error: "");
        }

        // 2) Check GitHub Releases API (usa o repositorio oficial rd777unlock/droiddeck por padrao)
        var url = (remoteFeedUrl ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url))
            url = DefaultReleaseFeedUrl;
        if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(TimeSpan.FromSeconds(15));
                using var resp = await SendHttpsWithRedirectsAsync(uri, acceptJson: true, HttpCompletionOption.ResponseContentRead, reqCts.Token);
                resp.EnsureSuccessStatusCode();
                var json = await resp.Content.ReadAsStringAsync(reqCts.Token);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "").TrimStart('v', 'V') : "";
                var notes = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? (b.GetString() ?? "") : "";
                string assetUrl = "", assetName = "";
                long assetSize = 0;

                if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        var name = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                        if (Path.GetFileName(name) == name
                            && Regex.IsMatch(name, @"^DroidDeck-Setup-\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\.exe$", RegexOptions.IgnoreCase))
                        {
                            assetName = name;
                            assetUrl = a.TryGetProperty("browser_download_url", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "";
                            assetSize = a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var sz) ? sz : 0;
                            break;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(tag) && IsNewerVersion(tag, CurrentVersion) && !string.IsNullOrWhiteSpace(assetUrl))
                {
                    Directory.CreateDirectory(UpdatesDirectory);
                    var cached = Path.Combine(UpdatesDirectory, assetName);
                    var alreadyReady = File.Exists(cached) && IsValidPeExecutable(cached) && (assetSize <= 0 || new FileInfo(cached).Length == assetSize);
                    return new UpdateCheckResult(
                        State: alreadyReady ? "ready" : "available",
                        CurrentVersion: CurrentVersion,
                        LatestVersion: tag,
                        ReleaseNotes: notes.Length > 400 ? notes[..400] + "…" : notes,
                        AssetName: assetName,
                        AssetSizeBytes: assetSize,
                        DownloadUrl: assetUrl,
                        LocalInstallerPath: alreadyReady ? cached : "",
                        Error: "");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult("error", CurrentVersion, CurrentVersion, "", "", 0, "", "", ex.Message);
            }
        }

        return new UpdateCheckResult(
            State: "up-to-date",
            CurrentVersion: CurrentVersion,
            LatestVersion: CurrentVersion,
            ReleaseNotes: "Você já está usando a versão mais recente do DroidDeck.",
            AssetName: "",
            AssetSizeBytes: 0,
            DownloadUrl: "",
            LocalInstallerPath: "",
            Error: "");
    }

    public async Task<string> DownloadInstallerAsync(string url, string fileName, Action<int, long, long, string> onProgress, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Apenas URLs HTTPS são permitidas para atualização automática.");

        Directory.CreateDirectory(UpdatesDirectory);
        var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "DroidDeck-Update.exe" : fileName);
        if (string.IsNullOrWhiteSpace(safeName) || !safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            safeName = "DroidDeck-Update.exe";
        var finalPath = Path.Combine(UpdatesDirectory, safeName);
        var partPath = finalPath + ".part";

        try
        {
            using var resp = await SendHttpsWithRedirectsAsync(uri, acceptJson: false, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;

            long received = 0;
            await using (var remote = await resp.Content.ReadAsStreamAsync(ct))
            await using (var local = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var buf = new byte[128 * 1024];
                var start = DateTime.UtcNow;
                var lastTick = start;
                int read;
                while ((read = await remote.ReadAsync(buf, ct)) > 0)
                {
                    await local.WriteAsync(buf.AsMemory(0, read), ct);
                    received += read;
                    var now = DateTime.UtcNow;
                    if ((now - lastTick).TotalMilliseconds >= 250)
                    {
                        lastTick = now;
                        var secs = Math.Max(0.2, (now - start).TotalSeconds);
                        var speed = BackupService.FormatBytes((long)(received / secs)) + "/s";
                        var pct = total > 0 ? (int)Math.Clamp((received * 100L) / total, 0, 100) : 0;
                        onProgress(pct, received, total, speed);
                    }
                }
                await local.FlushAsync(ct);
            }

            if (received < 65536 || (total > 0 && received != total) || !IsValidPeExecutable(partPath))
                throw new InvalidOperationException("O arquivo baixado não é um instalador Windows (.exe) íntegro e foi descartado.");

            File.Move(partPath, finalPath, overwrite: true);
            onProgress(100, new FileInfo(finalPath).Length, total, "Concluído");
            return finalPath;
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            throw;
        }
    }

    private static bool IsValidPeExecutable(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 65536) return false;
            var hdr = new byte[2];
            return fs.Read(hdr, 0, 2) == 2 && hdr[0] == (byte)'M' && hdr[1] == (byte)'Z';
        }
        catch { return false; }
    }

    public static void LaunchSilentInstaller(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("Instalador de atualização não encontrado.", installerPath);
        if (!IsValidPeExecutable(installerPath))
            throw new InvalidOperationException("Instalador inválido ou corrompido.");

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("Não foi possível iniciar o processo do instalador silencioso.");
    }

    private (string Version, string Path)? FindNewestLocalInstaller()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var searchDirs = new[]
        {
            UpdatesDirectory,
            Path.Combine(profile, "Downloads"),
            Path.Combine(profile, "Desktop")
        };

        string? bestPath = null;
        string? bestRaw = null;

        foreach (var dir in searchDirs)
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "DroidDeck-Setup-*.exe", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.EnumerateDirectories(dir, "DroidDeck-*-Releases")
                        .SelectMany(sub => { try { return Directory.EnumerateFiles(sub, "DroidDeck-Setup-*.exe"); } catch { return Array.Empty<string>(); } }));
            }
            catch { continue; }

            foreach (var f in files)
            {
                var m = Regex.Match(Path.GetFileName(f), @"^DroidDeck-Setup-(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\.exe$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var candidate = m.Groups[1].Value;
                if (!TryParseSemVer(candidate, out _, out _, out _, out _)) continue;
                if (bestRaw is null || IsNewerVersion(candidate, bestRaw))
                {
                    bestRaw = candidate;
                    bestPath = f;
                }
            }
        }

        return bestPath is not null && bestRaw is not null
            ? (bestRaw, bestPath)
            : null;
    }

    public static bool IsNewerVersion(string candidate, string current)
    {
        if (!TryParseSemVer(candidate, out var cMaj, out var cMin, out var cPat, out var cPre)
            || !TryParseSemVer(current, out var curMaj, out var curMin, out var curPat, out var curPre))
            return false;

        if (cMaj != curMaj) return cMaj > curMaj;
        if (cMin != curMin) return cMin > curMin;
        if (cPat != curPat) return cPat > curPat;
        if (string.IsNullOrEmpty(cPre) && !string.IsNullOrEmpty(curPre)) return true;
        if (!string.IsNullOrEmpty(cPre) && string.IsNullOrEmpty(curPre)) return false;
        return string.Compare(cPre, curPre, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static bool TryParseSemVer(string raw, out int major, out int minor, out int patch, out string preRelease)
    {
        major = minor = patch = 0;
        preRelease = "";
        var m = Regex.Match((raw ?? "").Trim().TrimStart('v', 'V'), @"^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$");
        if (!m.Success) return false;
        major = int.Parse(m.Groups[1].Value);
        minor = int.Parse(m.Groups[2].Value);
        patch = int.Parse(m.Groups[3].Value);
        preRelease = m.Groups[4].Success ? m.Groups[4].Value : "";
        return true;
    }

    public void Dispose() => _http.Dispose();
}
