using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record SecurityFinding(
    string Id,
    string Severity, // "high", "medium", "info"
    string Category, // "app", "permission", "apk", "system"
    string Target,
    string Title,
    string Detail,
    string RecommendedAction, // "uninstall-app", "delete-apk", "enable-play-protect", "none"
    string ActionLabel);

internal sealed record SecurityScanReport(
    bool Ok,
    string ScannedAt,
    string DeviceLabel,
    int RiskScore, // 0 = limpo, 100 = crítico
    string Summary,
    bool PlayProtectEnabled,
    int SideloadedCount,
    int SuspiciousApkCount,
    IReadOnlyList<SecurityFinding> Findings,
    string Error);

/// <summary>
/// Lightweight on-demand Android & PC security scanner and cleaner (0% background CPU/GPU).
/// Checks Android sideloaded apps, abusive overlay/accessibility/device-admin permissions,
/// Play Protect status, stray APK files in /sdcard/Download, and optionally invokes native
/// Windows Defender (MpCmdRun.exe) on local transfer folders.
/// </summary>
internal static class SecurityCleanerService
{
    private static readonly Regex SuspiciousPkgName = new(
        @"(adware|spyware|trojan|malware|virus|hacktool|ram\.?booster|clean\.?master|super\.?cleaner|battery\.?doctor|fast\.?charger|free\.?vpn\.?pro|flashlight\.?hd|junk\.?cleaner|phone\.?cooler)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> TrustedInstallers = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.android.vending",
        "com.sec.android.app.samsungapps",
        "com.amazon.venezia",
        "com.xiaomi.mipicks",
        "com.huawei.appmarket",
        "com.motorola.appdirect"
    };

    public static async Task<SecurityScanReport> ScanAndroidAsync(AdbService adb, string serial, string deviceLabel, CancellationToken ct = default)
    {
        var findings = new List<SecurityFinding>();

        // 1) Play Protect & install verification status
        var ppRes = await adb.ShellAsync(serial, "settings get global package_verifier_enable; settings get global verifier_verify_adb_installs", TimeSpan.FromSeconds(10), ct);
        var ppLines = ppRes.Output.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var ppMain = ppLines.Length > 0 ? ppLines[0].Trim() : "1";
        var playProtectEnabled = ppMain != "0";
        if (!playProtectEnabled)
        {
            findings.Add(new SecurityFinding(
                Id: "sys-play-protect",
                Severity: "high",
                Category: "system",
                Target: "play_protect",
                Title: "Verificação de aplicativos (Play Protect) desativada",
                Detail: "O verificador nativo de pacotes do Android está desligado, facilitando a instalação de apps maliciosos.",
                RecommendedAction: "enable-play-protect",
                ActionLabel: "Reativar proteção"));
        }

        // 2) Third-party packages + installer source (detect sideloaded & adware patterns)
        var pkgRes = await adb.ShellAsync(serial, "pm list packages -3 -i", TimeSpan.FromSeconds(25), ct);
        var sideloaded = new List<string>();
        foreach (var raw in pkgRes.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Regex.Match(raw.Trim(), @"^package:([^\s]+)\s+installer=([^\s]*)$");
            if (!m.Success) continue;
            var pkg = m.Groups[1].Value.Trim();
            var installer = m.Groups[2].Value.Trim();
            if (pkg.StartsWith("com.droiddeck.", StringComparison.OrdinalIgnoreCase)) continue;

            var isSuspiciousName = SuspiciousPkgName.IsMatch(pkg);
            var isSideloaded = string.IsNullOrWhiteSpace(installer)
                || installer.Equals("null", StringComparison.OrdinalIgnoreCase)
                || !TrustedInstallers.Contains(installer);

            if (isSideloaded) sideloaded.Add(pkg);

            if (isSuspiciousName)
            {
                findings.Add(new SecurityFinding(
                    Id: "app-name-" + pkg,
                    Severity: "high",
                    Category: "app",
                    Target: pkg,
                    Title: $"App com padrão típico de adware/limpador falso: {pkg}",
                    Detail: $"Origem: {(string.IsNullOrWhiteSpace(installer) || installer == "null" ? "Instalado fora da loja (APK avulso)" : installer)}. Recomenda-se revisar ou desinstalar.",
                    RecommendedAction: "uninstall-app",
                    ActionLabel: "Desinstalar"));
            }
            else if (isSideloaded && findings.Count(f => f.Category == "app") < 12)
            {
                findings.Add(new SecurityFinding(
                    Id: "app-side-" + pkg,
                    Severity: "medium",
                    Category: "app",
                    Target: pkg,
                    Title: $"App instalado fora da Google Play: {pkg}",
                    Detail: $"Instalador: {(string.IsNullOrWhiteSpace(installer) || installer == "null" ? "Desconhecido (sideload)" : installer)}. Confirme se você reconhece este aplicativo.",
                    RecommendedAction: "uninstall-app",
                    ActionLabel: "Desinstalar"));
            }
        }

        // 3) Dangerous active permissions: Accessibility Services & Device Admins (common malware persistence)
        var accRes = await adb.ShellAsync(serial, "settings get secure enabled_accessibility_services", TimeSpan.FromSeconds(10), ct);
        var accRaw = accRes.Output.Trim();
        if (!string.IsNullOrWhiteSpace(accRaw) && !accRaw.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var entry in accRaw.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                var pkg = entry.Split('/')[0].Trim();
                if (string.IsNullOrWhiteSpace(pkg) || pkg.StartsWith("com.google.android.", StringComparison.OrdinalIgnoreCase) || pkg.StartsWith("com.samsung.", StringComparison.OrdinalIgnoreCase))
                    continue;
                findings.Add(new SecurityFinding(
                    Id: "perm-acc-" + pkg,
                    Severity: "medium",
                    Category: "permission",
                    Target: pkg,
                    Title: $"Acesso total de Acessibilidade ativo: {pkg}",
                    Detail: "Apps com Acessibilidade conseguem ler a tela e clicar sozinhos. Se não reconhecer este app, desinstale-o.",
                    RecommendedAction: "uninstall-app",
                    ActionLabel: "Desinstalar"));
            }
        }

        var admRes = await adb.ShellAsync(serial, "dumpsys device_policy | grep -i 'ComponentInfo{' | head -n 10", TimeSpan.FromSeconds(12), ct);
        foreach (Match m in Regex.Matches(admRes.Output, @"ComponentInfo\{([^/\}]+)/"))
        {
            var pkg = m.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(pkg)
                || pkg.StartsWith("com.google.android.", StringComparison.OrdinalIgnoreCase)
                || pkg.StartsWith("com.samsung.", StringComparison.OrdinalIgnoreCase)
                || pkg.StartsWith("com.android.", StringComparison.OrdinalIgnoreCase))
                continue;
            findings.Add(new SecurityFinding(
                Id: "perm-adm-" + pkg,
                Severity: "high",
                Category: "permission",
                Target: pkg,
                Title: $"Administrador do Dispositivo de terceiros: {pkg}",
                Detail: "Vírus costumam se registrar como Administrador para dificultar a remoção. Revogue em Segurança → Apps de administração se não reconhecer.",
                RecommendedAction: "uninstall-app",
                ActionLabel: "Tentar remover"));
        }

        // 4) Stray APK files sitting in /sdcard/Download (common infection re-entry vector)
        var apkRes = await adb.ShellAsync(serial, "find /sdcard/Download -maxdepth 2 -iname '*.apk' 2>/dev/null | head -n 15", TimeSpan.FromSeconds(12), ct);
        var apkFiles = apkRes.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.StartsWith("/sdcard/Download/", StringComparison.OrdinalIgnoreCase) && s.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var apkPath in apkFiles)
        {
            var fileName = Path.GetFileName(apkPath);
            if (fileName.StartsWith("DroidDeck-", StringComparison.OrdinalIgnoreCase)) continue;
            findings.Add(new SecurityFinding(
                Id: "apk-" + fileName,
                Severity: SuspiciousPkgName.IsMatch(fileName) ? "high" : "info",
                Category: "apk",
                Target: apkPath,
                Title: $"Instalador APK solto em Downloads: {fileName}",
                Detail: $"Caminho: {apkPath}. Remover instaladores antigos reduz risco de reinstalação acidental e libera espaço.",
                RecommendedAction: "delete-apk",
                ActionLabel: "Remover APK"));
        }

        var highCount = findings.Count(f => f.Severity == "high");
        var medCount = findings.Count(f => f.Severity == "medium");
        var riskScore = Math.Clamp(highCount * 35 + medCount * 15, 0, 100);
        var summary = findings.Count == 0
            ? "Aparelho limpo! Nenhum app suspeito, permissão abusiva ou APK avulso encontrado."
            : (highCount > 0
                ? $"Atenção: {highCount} alerta(s) alto(s) e {medCount} ponto(s) para revisão encontrados."
                : $"{findings.Count} item(ns) para revisão (nenhuma ameaça crítica detectada).");

        return new SecurityScanReport(
            Ok: true,
            ScannedAt: DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
            DeviceLabel: deviceLabel,
            RiskScore: riskScore,
            Summary: summary,
            PlayProtectEnabled: playProtectEnabled,
            SideloadedCount: sideloaded.Count,
            SuspiciousApkCount: apkFiles.Length,
            Findings: findings,
            Error: "");
    }

    public static async Task<string> DeleteStrayApkAsync(AdbService adb, string serial, string remoteApkPath, CancellationToken ct = default)
    {
        var p = (remoteApkPath ?? "").Trim().Replace('\\', '/');
        if (!p.StartsWith("/sdcard/Download/", StringComparison.OrdinalIgnoreCase)
            || !p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
            || p.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Por segurança, apenas arquivos .apk dentro de /sdcard/Download podem ser removidos por este botão.");
        }
        var res = await adb.ShellAsync(serial, $"rm -f {AdbService.QuoteShell(p)}", TimeSpan.FromSeconds(15), ct);
        if (!res.Success) throw new InvalidOperationException("Não foi possível remover o APK: " + res.Combined);
        return $"APK removido do celular: {Path.GetFileName(p)}";
    }

    public static async Task<string> EnablePlayProtectAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var res = await adb.ShellAsync(serial, "settings put global package_verifier_enable 1 && settings put global verifier_verify_adb_installs 1", TimeSpan.FromSeconds(10), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao reativar proteção: " + res.Combined);
        return "Verificação nativa de aplicativos (Play Protect) reativada no Android.";
    }

    public static async Task<(int CleanedCount, IReadOnlyList<string> Actions, SecurityScanReport AfterReport)> QuickCleanAndroidAsync(
        AdbService adb, string serial, string deviceLabel, CancellationToken ct = default)
    {
        var before = await ScanAndroidAsync(adb, serial, deviceLabel, ct);
        var actions = new List<string>();
        var cleaned = 0;

        if (!before.PlayProtectEnabled)
        {
            try
            {
                await EnablePlayProtectAsync(adb, serial, ct);
                actions.Add("Play Protect reativado");
                cleaned++;
            }
            catch { }
        }

        // Remove high-risk adware/fake-cleaner apps and stray APKs automatically
        foreach (var f in before.Findings)
        {
            if (f.Severity == "high" && f.RecommendedAction == "uninstall-app")
            {
                var u = await adb.UninstallAppAsync(serial, f.Target, ct);
                if (u.Success)
                {
                    actions.Add($"Removido adware/ameaça: {f.Target}");
                    cleaned++;
                }
            }
            else if (f.RecommendedAction == "delete-apk")
            {
                try
                {
                    await DeleteStrayApkAsync(adb, serial, f.Target, ct);
                    actions.Add($"APK removido: {Path.GetFileName(f.Target)}");
                    cleaned++;
                }
                catch { }
            }
        }

        // Safe system cache trim (frees temporary junk without touching user files)
        var trim = await adb.ShellAsync(serial, "pm trim-caches 999G", TimeSpan.FromSeconds(20), ct);
        if (trim.Success)
        {
            actions.Add("Caches temporários de aplicativos limpos com segurança");
        }

        var after = await ScanAndroidAsync(adb, serial, deviceLabel, ct);
        return (cleaned, actions, after);
    }

    public static async Task<(bool Clean, string Summary)> ScanPcFolderWithDefenderAsync(string folderPath, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folderPath);
        var mpCmd = FindWindowsDefenderCli()
            ?? throw new FileNotFoundException("Windows Defender CLI (MpCmdRun.exe) não encontrado neste PC.");

        var res = await ProcessRunner.RunAsync(
            mpCmd,
            new[] { "-Scan", "-ScanType", "3", "-File", folderPath },
            TimeSpan.FromMinutes(3),
            ct);

        // Exit code 0 = no threats; exit code 2 = threat detected (and handled/quarantined by Defender)
        if (res.ExitCode == 0)
            return (true, $"Windows Defender: nenhuma ameaça encontrada em {Path.GetFileName(folderPath)}.");
        if (res.ExitCode == 2)
            return (false, $"Windows Defender detectou ameaça(s) em {Path.GetFileName(folderPath)} e acionou a quarentena do Windows. Confira a Segurança do Windows.");

        var detail = string.IsNullOrWhiteSpace(res.Combined) ? $"código {res.ExitCode}" : res.Combined.Trim();
        throw new InvalidOperationException($"Verificação do Windows Defender retornou: {(detail.Length > 220 ? detail[..220] : detail)}");
    }

    private static string? FindWindowsDefenderCli()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe")
        };
        try
        {
            var platformRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
            if (Directory.Exists(platformRoot))
            {
                foreach (var dir in Directory.GetDirectories(platformRoot).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                    candidates.Insert(0, Path.Combine(dir, "MpCmdRun.exe"));
            }
        }
        catch { }
        return candidates.FirstOrDefault(File.Exists);
    }
}
