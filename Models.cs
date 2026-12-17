using System.Text.Json;

namespace DeviceHub;

internal sealed record DeviceInfo(string Serial, string State, string Details)
{
    public string Transport => Serial.Contains(':') ? "Wi-Fi" : "USB";
    public string Label => $"{Serial}  ·  {Transport}  ·  {State}";
    public override string ToString() => Label;
}

internal sealed record DeviceTelemetry(
    string Serial,
    string Manufacturer,
    string Model,
    string DisplayName,
    string AndroidVersion,
    string SdkInt,
    string CpuAbi,
    string BatteryLevel,
    string BatteryTempC,
    bool UsbPowered,
    string RamSummary,
    string StorageSummary,
    string IpAddress,
    string Transport);

internal sealed record AppPackageInfo(string PackageName, bool IsSystem, bool IsEnabled);

internal sealed record NotificationItem(string PackageName, string Title, string Text, string Time);

internal sealed record AiModelPreset(
    string Id,
    string Name,
    string SizeLabel,
    string RamHint,
    string Description,
    string FileName,
    string DownloadUrl);

internal sealed record CommandResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;
    public string Combined => string.Join(Environment.NewLine, new[] { Output.Trim(), Error.Trim() }.Where(s => s.Length > 0));
}

internal sealed class HubSettings
{
    public string PreferredSerial { get; set; } = "";
    public string BackupRoot { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DroidDeckBackups");
    public string CloudFolder { get; set; } = "";
    public string RcloneRemote { get; set; } = "";
    public bool BackupToCloud { get; set; }
    public bool AutoReconnect { get; set; } = true;
    public bool PersistentWatchdog { get; set; } = true;
    public int PeriodicHealthIntervalSeconds { get; set; } = 60;
    public bool AutoMirror { get; set; } = false;
    public bool StartWithWindows { get; set; } = true;
    public bool KeepPcAwake { get; set; } = true;
    public bool BackUpSharedStorage { get; set; } = true;
    public DateTimeOffset? LastAutoBackupUtc { get; set; }

    // Interface preferences (UI mode is purely a free preference, never resets services)
    public bool UiProMode { get; set; } = false;
    public bool OnboardingCompleted { get; set; } = false;
    public bool GuidedCoachEnabled { get; set; } = true;
    public bool LitePerformanceMode { get; set; } = false;
    public bool AutoCheckUpdates { get; set; } = true;
    public string UpdateFeedUrl { get; set; } = "https://api.github.com/repos/rd777unlock/droiddeck/releases/latest";
    public string SkippedUpdateVersion { get; set; } = "";
    public string DefaultDnsPreset { get; set; } = "auto";

    // User Account, Technician Profile & Smart App Preferences
    public string UserDisplayName { get; set; } = "";
    public string UserEmail { get; set; } = "";
    public string WorkshopName { get; set; } = "";
    public string GoogleAccountLabel { get; set; } = "";
    public string GitHubAccount { get; set; } = "";
    public bool TooltipsEnabled { get; set; } = true;
    public string UiDensity { get; set; } = "default"; // "default" | "compact"
    public bool ConfirmDestructive { get; set; } = true;
    public string ActiveProfilePreset { get; set; } = "custom";

    // Integrated Scrcpy & PC Keyboard Bridge settings
    public bool MirrorEmbedded { get; set; } = true;
    public int MirrorMaxSize { get; set; } = 1280;
    public string MirrorBitRate { get; set; } = "8M";
    public int MirrorMaxFps { get; set; } = 60;
    public bool MirrorAudio { get; set; } = false;
    public bool MirrorTurnScreenOff { get; set; } = false;
    public string MirrorKeyboardMode { get; set; } = "sdk";
    public bool AutoPhoneKeyboard { get; set; } = true;

    // On-device Android AI settings
    public int AiLocalPort { get; set; } = 11435;
    public int AiDevicePort { get; set; } = 8081;
    public int AiThreads { get; set; } = 4;
    public int AiContextSize { get; set; } = 2048;
    public string AiSelectedModel { get; set; } = "";
    public string AiSystemPrompt { get; set; } = "Você é um assistente de IA rodando localmente no smartphone Android do usuário via DroidDeck. Responda de forma clara, direta e útil em português.";
}

internal static class SettingsStore
{
    internal static readonly string AppDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DroidDeck");
    private static readonly string LegacyFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "S20DeviceHub");
    private static readonly string FilePath = Path.Combine(AppDataFolder, "settings.json");
    private static readonly string LegacyFilePath = Path.Combine(LegacyFolder, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly object SaveGate = new();

    public static HubSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(FilePath)) ?? new HubSettings();
            if (File.Exists(LegacyFilePath))
            {
                var migrated = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(LegacyFilePath)) ?? new HubSettings();
                Save(migrated);
                return migrated;
            }
        }
        catch { }
        return new HubSettings();
    }

    public static void Save(HubSettings settings)
    {
        lock (SaveGate)
        {
            Directory.CreateDirectory(AppDataFolder);
            var temp = FilePath + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
                File.Move(temp, FilePath, true);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }
    }
}

internal static class LocalLog
{
    private static readonly string LogDirectory = Path.Combine(SettingsStore.AppDataFolder, "logs");
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var file = Path.Combine(LogDirectory, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            lock (Gate)
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length > 2 * 1024 * 1024) return;
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
