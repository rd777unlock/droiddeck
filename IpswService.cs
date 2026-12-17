using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace DeviceHub;

internal sealed record IpswFirmwareEntry(
    string Identifier,
    string Version,
    string BuildId,
    long FileSize,
    string SizeLabel,
    string Url,
    string Sha1Sum,
    bool Signed,
    string ReleaseDate,
    bool DownloadedLocally,
    string LocalPath);

internal sealed record IpswDeviceCatalogItem(string Identifier, string Name);

/// <summary>
/// Official Apple IPSW catalog & downloader powered by api.ipsw.me (returns direct Apple CDN URLs
/// from updates.cdn-apple.com with SHA-1 verification and signing status, 3uTools Smart Flash workflow).
/// </summary>
internal sealed class IpswService : IDisposable
{
    private readonly HttpClient _http;
    public string DownloadDirectory { get; }

    public IpswService()
    {
        DownloadDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-IPSW");
        _http = new HttpClient { Timeout = TimeSpan.FromHours(2) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DroidDeck", UpdateService.CurrentVersion));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private static bool IsAllowedAppleUrl(Uri? uri) =>
        uri is not null
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && (uri.Host.EndsWith(".apple.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("apple.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".ipsw.me", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("ipsw.me", StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<IpswDeviceCatalogItem> GetAllIphoneModels() =>
    [
        new("iPhone18,2", "iPhone 17 Pro Max"),
        new("iPhone18,1", "iPhone 17 Pro"),
        new("iPhone18,4", "iPhone 17 Air"),
        new("iPhone18,3", "iPhone 17"),
        new("iPhone17,2", "iPhone 16 Pro Max"),
        new("iPhone17,1", "iPhone 16 Pro"),
        new("iPhone17,4", "iPhone 16 Plus"),
        new("iPhone17,3", "iPhone 16"),
        new("iPhone17,5", "iPhone 16e"),
        new("iPhone16,2", "iPhone 15 Pro Max"),
        new("iPhone16,1", "iPhone 15 Pro"),
        new("iPhone15,5", "iPhone 15 Plus"),
        new("iPhone15,4", "iPhone 15"),
        new("iPhone15,3", "iPhone 14 Pro Max"),
        new("iPhone15,2", "iPhone 14 Pro"),
        new("iPhone14,8", "iPhone 14 Plus"),
        new("iPhone14,7", "iPhone 14"),
        new("iPhone14,3", "iPhone 13 Pro Max"),
        new("iPhone14,2", "iPhone 13 Pro"),
        new("iPhone14,5", "iPhone 13"),
        new("iPhone14,4", "iPhone 13 mini"),
        new("iPhone14,6", "iPhone SE (3ª geração)"),
        new("iPhone13,4", "iPhone 12 Pro Max"),
        new("iPhone13,3", "iPhone 12 Pro"),
        new("iPhone13,2", "iPhone 12"),
        new("iPhone13,1", "iPhone 12 mini"),
        new("iPhone12,5", "iPhone 11 Pro Max"),
        new("iPhone12,3", "iPhone 11 Pro"),
        new("iPhone12,1", "iPhone 11"),
        new("iPhone12,8", "iPhone SE (2ª geração)"),
        new("iPhone11,6", "iPhone XS Max"),
        new("iPhone11,2", "iPhone XS"),
        new("iPhone11,8", "iPhone XR"),
        new("iPhone10,6", "iPhone X"),
        new("iPhone10,5", "iPhone 8 Plus"),
        new("iPhone10,4", "iPhone 8")
    ];

    public async Task<IReadOnlyList<IpswFirmwareEntry>> GetFirmwaresForDeviceAsync(string identifier, CancellationToken ct = default)
    {
        var id = (identifier ?? "").Trim();
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("Identificador de iPhone inválido.");

        var url = $"https://api.ipsw.me/v4/device/{Uri.EscapeDataString(id)}?type=ipsw";
        using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        reqCts.CancelAfter(TimeSpan.FromSeconds(25));
        using var resp = await _http.GetAsync(url, reqCts.Token);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(reqCts.Token);

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("firmwares", out var arr)
            || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<IpswFirmwareEntry>();

        Directory.CreateDirectory(DownloadDirectory);
        var list = new List<IpswFirmwareEntry>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var version = item.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var buildId = item.TryGetProperty("buildid", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
            var dlUrl = item.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            var sha1 = item.TryGetProperty("sha1sum", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
            var signed = item.TryGetProperty("signed", out var sg) && sg.ValueKind == JsonValueKind.True;
            var size = item.TryGetProperty("filesize", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var n) ? n : 0;
            var rel = item.TryGetProperty("releasedate", out var rd) && rd.ValueKind == JsonValueKind.String ? rd.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(dlUrl) || !Uri.TryCreate(dlUrl, UriKind.Absolute, out var parsedUri) || !IsAllowedAppleUrl(parsedUri)) continue;

            var fileName = Path.GetFileName(parsedUri.LocalPath);
            if (string.IsNullOrWhiteSpace(fileName)) continue;
            var localPath = Path.Combine(DownloadDirectory, fileName);
            var exists = File.Exists(localPath) && (size <= 0 || new FileInfo(localPath).Length == size);

            list.Add(new IpswFirmwareEntry(
                id,
                version,
                buildId,
                size,
                size > 0 ? BackupService.FormatBytes(size) : "—",
                dlUrl,
                sha1,
                signed,
                rel.Length >= 10 ? rel[..10] : rel,
                exists,
                localPath));
        }

        // Put signed Apple official firmwares first, newest on top
        return list
            .OrderByDescending(f => f.Signed)
            .ThenByDescending(f => f.ReleaseDate, StringComparer.Ordinal)
            .Take(20)
            .ToArray();
    }

    public async Task<string> DownloadFirmwareAsync(string url, Action<string, int?> onProgress, CancellationToken ct = default, string? expectedSha1 = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowedAppleUrl(uri))
        {
            throw new InvalidOperationException("Download bloqueado: apenas servidores HTTPS oficiais Apple (.apple.com / ipsw.me) são permitidos.");
        }

        Directory.CreateDirectory(DownloadDirectory);
        var fileName = Path.GetFileName(uri.LocalPath);
        if (string.IsNullOrWhiteSpace(fileName) || !fileName.EndsWith(".ipsw", StringComparison.OrdinalIgnoreCase))
            fileName = $"firmware-{DateTime.Now:yyyyMMddHHmmss}.ipsw";

        var finalPath = Path.Combine(DownloadDirectory, fileName);
        var tempPath = finalPath + ".part";

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!IsAllowedAppleUrl(resp.RequestMessage?.RequestUri))
            throw new InvalidOperationException("Redirecionamento bloqueado: destino fora dos domínios oficiais Apple/ipsw.me.");
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength;
        var normExpectedSha1 = string.IsNullOrWhiteSpace(expectedSha1) ? null : expectedSha1.Trim().ToLowerInvariant();
        if (File.Exists(finalPath) && totalBytes is > 0 && new FileInfo(finalPath).Length == totalBytes.Value)
        {
            if (normExpectedSha1 is null || string.Equals(await ComputeSha1HexAsync(finalPath, ct), normExpectedSha1, StringComparison.OrdinalIgnoreCase))
            {
                onProgress($"Firmware já baixado e íntegro ({fileName}).", 100);
                return finalPath;
            }
        }

        try
        {
            long received = 0;
            string actualSha1;
            using (var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1))
            {
                await using (var remote = await resp.Content.ReadAsStreamAsync(ct))
                await using (var local = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 256 * 1024, true))
                {
                    var buffer = new byte[256 * 1024];
                    var lastTick = DateTime.UtcNow;
                    int read;
                    while ((read = await remote.ReadAsync(buffer, ct)) > 0)
                    {
                        await local.WriteAsync(buffer.AsMemory(0, read), ct);
                        sha1.AppendData(buffer, 0, read);
                        received += read;
                        var now = DateTime.UtcNow;
                        if ((now - lastTick).TotalMilliseconds >= 300)
                        {
                            lastTick = now;
                            int? pct = totalBytes is > 0 ? (int)Math.Clamp((received * 100L) / totalBytes.Value, 0, 100) : null;
                            var msg = totalBytes is > 0
                                ? $"Baixando {fileName}: {BackupService.FormatBytes(received)} / {BackupService.FormatBytes(totalBytes.Value)} ({pct}%)"
                                : $"Baixando {fileName}: {BackupService.FormatBytes(received)}";
                            onProgress(msg, pct);
                        }
                    }
                    await local.FlushAsync(ct);
                }
                actualSha1 = Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
            }

            if (totalBytes is > 0 && received != totalBytes.Value)
                throw new InvalidOperationException($"Download incompleto ({BackupService.FormatBytes(received)} de {BackupService.FormatBytes(totalBytes.Value)}). Tente novamente.");
            if (normExpectedSha1 is not null && !string.Equals(actualSha1, normExpectedSha1, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Falha na verificação SHA-1 do IPSW baixado. Arquivo descartado por segurança.");

            File.Move(tempPath, finalPath, overwrite: true);
            onProgress($"Download concluído e verificado: {fileName}", 100);
            return finalPath;
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private static async Task<string> ComputeSha1HexAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024, true);
        var hash = await SHA1.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void Dispose() => _http.Dispose();
}
