using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record BackupFile(string Path, long Bytes, string Sha256);
internal sealed record BackupManifest(string DeviceModel, string AndroidVersion, string Serial, DateTimeOffset CreatedAt, long TotalBytes, int FileCount, IReadOnlyList<BackupFile> Files);
internal sealed record BackupResult(string Folder, int FileCount, long TotalBytes, string CloudResult);

internal static class BackupService
{
    public static IEnumerable<string> EnumerateBackupFolders(string root)
    {
        if (!Directory.Exists(root)) return [];
        return Directory.GetDirectories(root)
            .Where(d =>
            {
                var name = Path.GetFileName(d);
                return name.StartsWith("Android_", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("GalaxyS20_", StringComparison.OrdinalIgnoreCase)
                    || File.Exists(Path.Combine(d, "manifest.json"));
            })
            .OrderByDescending(Directory.GetLastWriteTimeUtc);
    }

    public static async Task<BackupResult> CreateAsync(AdbService adb, string serial, string backupRoot,
        string cloudFolder, string rcloneRemote, Action<string> report, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(backupRoot)) throw new InvalidOperationException("Escolha a pasta do backup local.");
        var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(backupRoot.Trim()));
        Directory.CreateDirectory(root);

        var model = "Device";
        var android = "";
        try
        {
            model = await AdbService.OutputAsync(adb.ShellAsync(serial, "getprop ro.product.model", TimeSpan.FromSeconds(15), token));
            android = await AdbService.OutputAsync(adb.ShellAsync(serial, "getprop ro.build.version.release", TimeSpan.FromSeconds(15), token));
        }
        catch { }

        var safeModel = Regex.Replace(model, @"[^A-Za-z0-9_-]+", "_").Trim('_');
        if (string.IsNullOrWhiteSpace(safeModel)) safeModel = "Device";
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var folder = Path.Combine(root, $"Android_{safeModel}_{stamp}");
        Directory.CreateDirectory(folder);
        var localComplete = false;
        var completedFileCount = 0;
        long completedBytes = 0;
        try
        {
            report($"Copiando o armazenamento compartilhado (/sdcard) de {model}. Isso pode levar alguns minutos.");
            var pull = await adb.RunForDeviceAsync(serial, new[] { "pull", "/sdcard/", folder }, TimeSpan.FromHours(4), token,
                line => report(line.Contains('%') ? RegexSanitizeProgress(line) : "Transferência de arquivos em andamento…"));
            if (!pull.Success) throw new InvalidOperationException("A cópia ADB falhou. Verifique a conexão USB/Wi-Fi e o espaço livre.");

            report("Verificando arquivos e criando manifesto SHA-256…");
            var files = new List<BackupFile>();
            long bytes = 0;
            foreach (var file in EnumerateFilesWithoutReparse(folder))
            {
                token.ThrowIfCancellationRequested();
                var info = new FileInfo(file);
                await using var input = File.OpenRead(file);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token)).ToLowerInvariant();
                var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                files.Add(new BackupFile(relative, info.Length, hash));
                bytes += info.Length;
                if (files.Count % 250 == 0) report($"Manifesto: {files.Count} arquivos, {FormatBytes(bytes)} verificados.");
            }
            var manifest = new BackupManifest(model, android, serial, DateTimeOffset.Now, bytes, files.Count, files);
            await File.WriteAllTextAsync(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), token);
            completedFileCount = files.Count;
            completedBytes = bytes;
            localComplete = true;
            report($"Backup local pronto: {files.Count} arquivos, {FormatBytes(bytes)}.");

            var cloudResults = new List<string>();
            if (!string.IsNullOrWhiteSpace(cloudFolder))
            {
                var cloud = Path.GetFullPath(Environment.ExpandEnvironmentVariables(cloudFolder.Trim()));
                var target = Path.Combine(cloud, Path.GetFileName(folder));
                if (string.Equals(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    || IsInside(folder, target) || IsInside(target, folder))
                    throw new InvalidOperationException("A pasta de destino cloud não pode ser a mesma do backup nem ficar dentro dela.");
                report($"Copiando cópia para a pasta sincronizada escolhida: {target}");
                CopyDirectory(folder, target, token);
                await VerifyCopiesAsync(folder, target, token);
                cloudResults.Add("Pasta sincronizada: cópia verificada no PC.");
            }
            if (!string.IsNullOrWhiteSpace(rcloneRemote))
            {
                var rclone = FindExecutable("rclone.exe") ?? throw new FileNotFoundException("rclone.exe não foi encontrado; instale e configure um remote crypt antes do envio.");
                var remote = rcloneRemote.Trim();
                if (!remote.Contains(':', StringComparison.Ordinal)) throw new InvalidOperationException("Destino rclone precisa ter formato remote:path.");
                var remoteName = remote[..remote.IndexOf(':')];
                var config = await ProcessRunner.RunAsync(rclone, new[] { "config", "show", remoteName }, TimeSpan.FromSeconds(30), token);
                if (!config.Success || !Regex.IsMatch(config.Output, @"(?im)^\s*type\s*=\s*crypt\s*$"))
                    throw new InvalidOperationException("O destino rclone não foi confirmado como remote crypt.");
                report("Enviando para o destino rclone informado…");
                var result = await ProcessRunner.RunAsync(rclone, new[] { "copy", folder, remote, "--checksum", "--create-empty-src-dirs", "--stats-one-line", "--stats", "15s" }, TimeSpan.FromHours(6), token, _ => report("Upload cloud em andamento…"));
                if (!result.Success) throw new InvalidOperationException("Upload rclone falhou; confira conexão e autenticação.");
                cloudResults.Add("Upload rclone concluído através de um remote crypt.");
            }
            return new BackupResult(folder, files.Count, bytes, cloudResults.Count == 0 ? "Cloud não configurada; cópia local concluída." : string.Join(" ", cloudResults));
        }
        catch (Exception ex)
        {
            if (localComplete)
                return new BackupResult(folder, completedFileCount, completedBytes,
                    "Backup local concluído; a etapa cloud falhou. Confira destino e conexão.");
            try { await File.WriteAllTextAsync(Path.Combine(folder, "BACKUP_INCOMPLETO.txt"), $"{DateTimeOffset.Now:u}\r\n{ex.Message}"); } catch { }
            throw;
        }
    }

    public static async Task<bool> VerifyAsync(string folder, CancellationToken token, Action<string> report)
    {
        var manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("manifest.json não existe nesta pasta de backup.");
        var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath, token))
            ?? throw new InvalidDataException("Manifesto inválido.");
        foreach (var item in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(Path.Combine(folder, item.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsInside(folder, full) || !File.Exists(full)) throw new InvalidDataException($"Arquivo ausente/inválido: {item.Path}");
            var info = new FileInfo(full);
            if (info.Length != item.Bytes) throw new InvalidDataException($"Tamanho diferente: {item.Path}");
            await using var input = File.OpenRead(full);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(item.Sha256)))
                throw new InvalidDataException($"Hash diferente: {item.Path}");
        }
        report($"Integridade confirmada: {manifest.FileCount} arquivos, {FormatBytes(manifest.TotalBytes)}.");
        return true;
    }

    private static IEnumerable<string> EnumerateFilesWithoutReparse(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                else if (!Path.GetFileName(entry).Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) yield return entry;
            }
        }
    }

    private static void CopyDirectory(string source, string destination, CancellationToken token)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(destination, rel));
        }
        foreach (var file in EnumerateFilesWithoutReparse(source))
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private static async Task VerifyCopiesAsync(string source, string destination, CancellationToken token)
    {
        var sourceFiles = EnumerateFilesWithoutReparse(source).ToArray();
        var destFiles = EnumerateFilesWithoutReparse(destination).ToArray();
        if (sourceFiles.Length != destFiles.Length) throw new IOException("A contagem de arquivos na pasta sincronizada não confere.");
        foreach (var file in sourceFiles)
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(file).Length)
                throw new IOException($"Cópia para a pasta sincronizada incompleta: {Path.GetFileName(file)}");
            await using var sourceStream = File.OpenRead(file);
            await using var targetStream = File.OpenRead(target);
            var sourceHash = await SHA256.HashDataAsync(sourceStream, token);
            var targetHash = await SHA256.HashDataAsync(targetStream, token);
            if (!CryptographicOperations.FixedTimeEquals(sourceHash, targetHash))
                throw new IOException($"Hash da cópia sincronizada não confere: {Path.GetFileName(file)}");
        }
    }

    private static bool IsInside(string root, string candidate)
    {
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(candidate).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindExecutable(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var path = Path.Combine(dir.Trim('"'), name); if (File.Exists(path)) return path; } catch { }
        }
        return null;
    }

    internal static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double n = bytes; var i = 0;
        while (n >= 1024 && i < units.Length - 1) { n /= 1024; i++; }
        return $"{n:0.##} {units[i]}";
    }

    private static string RegexSanitizeProgress(string line)
    {
        var percent = Regex.Match(line, @"\b(\d{1,3})%\b").Groups[1].Value;
        return percent.Length > 0 ? $"Transferência de arquivos: {percent}%" : "Transferência de arquivos em andamento…";
    }
}
