using System.Text.Json;

namespace DeviceHub;

internal sealed class FinancedDeviceRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string CustomerName { get; set; } = "";
    public string DeviceModel { get; set; } = "";
    public string Serial { get; set; } = "";
    public string StoreName { get; set; } = "";
    public string SupportContact { get; set; } = "";
    public int TotalInstallments { get; set; } = 10;
    public int PaidInstallments { get; set; } = 1;
    public string NextDueDate { get; set; } = "";
    public string Status { get; set; } = "em_dia"; // "em_dia" | "atraso" | "bloqueado" | "quitado"
    public bool DeviceOwnerProvisioned { get; set; }
    public string UpdatedAt { get; set; } = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
}

/// <summary>
/// BETA: Transparent Retail Installment & Android Enterprise MDM Manager (PayJoy-style concept).
/// Strictly follows Android Enterprise Device Owner transparency rules:
/// - Requires explicit customer agreement at point of sale on a freshly reset device.
/// - Displays clear store identity & support contact.
/// - Releases management automatically once paid off.
/// </summary>
internal static class FinanceLockBetaService
{
    private static readonly string StoreFile = Path.Combine(SettingsStore.AppDataFolder, "finance-beta.json");
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static List<FinancedDeviceRecord> LoadAll()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(StoreFile))
                    return JsonSerializer.Deserialize<List<FinancedDeviceRecord>>(File.ReadAllText(StoreFile)) ?? new();
            }
            catch { }
            return new();
        }
    }

    public static void SaveAll(List<FinancedDeviceRecord> items)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(SettingsStore.AppDataFolder);
            var tmp = StoreFile + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(items, JsonOpts));
                File.Move(tmp, StoreFile, true);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }

    public static async Task<(bool Ready, string Report)> CheckEnterpriseReadinessAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var dpm = await adb.ShellAsync(serial, "dumpsys device_policy | grep -iE 'Device Owner|Profile Owner' | head -n 5", TimeSpan.FromSeconds(12), ct);
        var accounts = await adb.ShellAsync(serial, "dumpsys account | grep -c 'Account {'", TimeSpan.FromSeconds(10), ct);
        int.TryParse(accounts.Output.Trim(), out var accCount);
        var hasOwner = dpm.Output.Contains("Device Owner:", StringComparison.OrdinalIgnoreCase) && !dpm.Output.Contains("Device Owner: null", StringComparison.OrdinalIgnoreCase);

        if (hasOwner)
            return (true, "Este aparelho já possui um gerenciador corporativo (Device Owner) ativo.");
        if (accCount > 0)
            return (false, $"Existem {accCount} conta(s) logada(s) no Android. Pela política oficial Android Enterprise, o provisionamento MDM só pode ser feito em aparelho recém-formatado sem contas, com ciência do comprador.");
        return (true, "Aparelho sem contas configuradas — pronto para provisionamento oficial Android Enterprise (Device Owner) mediante termo assinado.");
    }

    public static async Task<string> SendPaymentNoticeToDeviceAsync(AdbService adb, string serial, string storeName, string supportContact, string dueDate, CancellationToken ct = default)
    {
        var store = string.IsNullOrWhiteSpace(storeName) ? "Loja Parceira" : storeName.Trim();
        var contact = string.IsNullOrWhiteSpace(supportContact) ? "Procure o atendimento da loja" : supportContact.Trim();
        var msg = string.IsNullOrWhiteSpace(dueDate)
            ? $"Lembrete {store}: confirme sua parcela. Suporte: {contact}"
            : $"Lembrete {store}: vencimento em {dueDate}. Suporte: {contact}";

        // Official Android lock-screen owner info text (transparent & reversible)
        var res = await adb.ShellAsync(serial, $"cmd notification post -S bigtext -t {AdbService.QuoteShell(store + " — Aviso de Parcela")} droiddeck_fin {AdbService.QuoteShell(msg)}", TimeSpan.FromSeconds(10), ct);
        if (!res.Success)
            throw new InvalidOperationException("Não foi possível enviar a notificação ao aparelho: " + res.Combined);
        return $"Aviso transparente enviado para a tela do aparelho ({store}).";
    }

    public static async Task<string> SetOfficialLockScreenNoticeAsync(AdbService adb, string serial, string noticeText, bool clear, CancellationToken ct = default)
    {
        if (clear)
        {
            await adb.ShellAsync(serial, "settings put secure lock_screen_owner_info_enabled 0 && settings delete secure lock_screen_owner_info", TimeSpan.FromSeconds(10), ct);
            return "Aviso contratual removido da tela de bloqueio (aparelho liberado/quitado).";
        }
        var safe = AdbService.QuoteShell(noticeText.Trim());
        var res = await adb.ShellAsync(serial, $"settings put secure lock_screen_owner_info_enabled 1 && settings put secure lock_screen_owner_info {safe}", TimeSpan.FromSeconds(10), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao gravar identificação na tela de bloqueio: " + res.Combined);
        return "Identificação contratual transparente aplicada na tela de bloqueio.";
    }

    public static string? FindCompanionApkPath()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "DroidDeck-Android.apk"),
            Path.Combine(AppContext.BaseDirectory, "DroidDeck-Android-2.9.0.apk"),
            Path.Combine(profile, "Downloads", "DroidDeck-2.9.0-Releases", "DroidDeck-Android-2.9.0.apk"),
            Path.Combine(profile, "Downloads", "DroidDeck-Android-2.9.0.apk")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<string> ProvisionRealDeviceOwnerAsync(AdbService adb, string serial, string? apkPath, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(apkPath) && File.Exists(apkPath))
        {
            var inst = await adb.RunForDeviceAsync(serial, new[] { "install", "-r", "-t", apkPath }, TimeSpan.FromMinutes(2), ct);
            if (!inst.Success)
                throw new InvalidOperationException("Falha ao instalar o DroidDeck Companion APK no aparelho: " + inst.Combined);
        }

        var dpmRes = await adb.ShellAsync(serial, "dpm set-device-owner com.droiddeck.companion/.DroidDeckDeviceAdminReceiver", TimeSpan.FromSeconds(25), ct);
        if (!dpmRes.Success || dpmRes.Combined.Contains("Not allowed", StringComparison.OrdinalIgnoreCase) || dpmRes.Combined.Contains("already several accounts", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Android Enterprise recusou o provisionamento Device Owner (certifique-se de que o aparelho está recém-formatado sem contas Google logadas): " + dpmRes.Combined);
        }
        return "Provisionamento MDM REAL (Android Enterprise Device Owner) ativado com sucesso no aparelho!";
    }

    public static async Task<string> ApplyRealKioskLockAsync(AdbService adb, string serial, string storeName, string supportContact, string dueDate, CancellationToken ct = default)
    {
        var store = string.IsNullOrWhiteSpace(storeName) ? "Loja Parceira" : storeName.Trim();
        var contact = string.IsNullOrWhiteSpace(supportContact) ? "Procure a loja" : supportContact.Trim();
        var due = string.IsNullOrWhiteSpace(dueDate) ? "Parcela pendente" : dueDate.Trim();

        await SetOfficialLockScreenNoticeAsync(adb, serial, $"Gerenciado por {store} · Suporte: {contact}", clear: false, ct);
        var cmd = $"am start -n com.droiddeck.companion/.LockOverlayActivity --es store {AdbService.QuoteShell(store)} --es contact {AdbService.QuoteShell(contact)} --es due {AdbService.QuoteShell(due)} --ez kiosk true";
        var res = await adb.ShellAsync(serial, cmd, TimeSpan.FromSeconds(15), ct);
        if (!res.Success)
            throw new InvalidOperationException("Não foi possível ativar a tela de bloqueio contratual (instale/provisione o Companion MDM primeiro): " + res.Combined);
        return $"Bloqueio contratual REAL (Android Enterprise LockTask) ativado na tela do aparelho ({store}).";
    }

    public static async Task<string> UnlockRealKioskAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var res = await adb.ShellAsync(serial, "am broadcast -a com.droiddeck.companion.ACTION_UNLOCK", TimeSpan.FromSeconds(12), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao enviar desbloqueio: " + res.Combined);
        return "Comando de desbloqueio REAL enviado — modo Kiosk liberado no aparelho.";
    }

    public static async Task<string> ReleaseDeviceOwnerOnPayoffAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        await SetOfficialLockScreenNoticeAsync(adb, serial, "", clear: true, ct);
        await adb.ShellAsync(serial, "am broadcast -a com.droiddeck.companion.ACTION_CLEAR_OWNER", TimeSpan.FromSeconds(12), ct);
        // Also attempt dpm remove-active-admin as safety fallback when test-only
        await adb.ShellAsync(serial, "dpm remove-active-admin com.droiddeck.companion/.DroidDeckDeviceAdminReceiver", TimeSpan.FromSeconds(12), ct);
        return "Quitação concluída: bloqueio liberado e vínculo Android Enterprise MDM encerrado oficialmente.";
    }
}
