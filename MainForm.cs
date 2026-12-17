using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace DeviceHub;

internal sealed class MainForm : Form
{
    private readonly HubSettings _settings = SettingsStore.Load();
    private readonly AdbService? _adb;
    private readonly DeviceAiService _ai = new();
    private readonly PhoneHarnessService _harness = new();
    private readonly IosService _ios = new();
    private readonly IpswService _ipsw = new();
    private readonly KernelService _kernels = new();
    private readonly UpdateService _updater = new();
    private readonly DriverService _drivers = new();
    private readonly BenchTestService _benchTest = new();
    private BenchTestReport? _lastBenchReport;
    private PhoneKeyboardBridgeService? _keyboardBridge;
    private McpBridgeServer? _mcpBridge;
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(245, 245, 247) };
    private readonly EmbeddedScrcpyHost _scrcpyHost = new();
    private readonly Splitter _splitter = new() { Dock = DockStyle.Right, Width = 4, BackColor = Color.FromArgb(228, 228, 231), Visible = false };
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 3000 };
    private readonly System.Windows.Forms.Timer _awakePokeTimer = new() { Interval = 12000 };
    private readonly System.Windows.Forms.Timer _healthTimer = new() { Interval = 60000 };
    private DateTime _lastHealthCheck = DateTime.MinValue;
    private string _lastHealthSummary = "Aguardando primeira auditoria periódica";
    private CancellationTokenSource? _updateCts;
    private UpdateCheckResult? _lastUpdateResult;
    private object? _lastDeviceHealthReport;
    private string _lastHomeCscPath = "";
    private string _lastWipeCscPath = "";
    private string _lastStatusJson = "";
    private string _lastPortsJson = "";
    private string _lastFastbootSerial = "";
    private Dictionary<string, string> _ipswSha1ByUrl = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object LanIpGate = new();
    private static string _cachedLanIp = "127.0.0.1";
    private static long _cachedLanIpTick;
    private int _recoverBackoffSeconds = 15;
    private readonly NotifyIcon _tray = new() { Text = "DroidDeck — Android & iPhone", Visible = true };
    private Icon? _ownedIcon;
    private ContextMenuStrip? _trayMenu;
    private readonly bool _startMinimized;
    private readonly RegisteredWaitHandle? _activateRegistration;

    private bool _closingFromTray;
    private bool _polling;
    private bool _backupRunning;
    private bool _ipswFlashing;
    private CancellationTokenSource? _backupCancellation;
    private CancellationTokenSource? _aiDownloadCts;
    private CancellationTokenSource? _aiChatCts;
    private CancellationTokenSource? _harnessCts;
    private CancellationTokenSource? _ipswDownloadCts;
    private CancellationTokenSource? _driverDownloadCts;
    private int _iosMissCount;
    private bool _recovering;
    private bool _mirrorSuppressed;
    private string? _activeSerial;
    private IReadOnlyList<DeviceInfo> _devices = [];
    private DeviceTelemetry? _telemetry;
    private IReadOnlyList<IosDeviceSummary> _iosDevices = [];
    private IosDeviceSummary? _activeIos;
    private DateTime _lastIosProbe = DateTime.MinValue;
    private DateTime _lastRecovery = DateTime.MinValue;
    private DateTime _lastProbe = DateTime.MinValue;
    private DateTime _nextAutoBackupAttempt = DateTime.MinValue;
    private string _transferFolder;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    public MainForm(bool startMinimized, EventWaitHandle? activateEvent = null)
    {
        _startMinimized = startMinimized;
        if (activateEvent is not null)
            _activateRegistration = ThreadPool.RegisterWaitForSingleObject(activateEvent, (_, _) => RestoreFromTray(), null, -1, executeOnlyOnce: false);

        _transferFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-Transfer");
        if (_settings.LastAutoBackupUtc is { } lastBackup) _nextAutoBackupAttempt = lastBackup.UtcDateTime.AddHours(24);

        try { _adb = new AdbService(); }
        catch (Exception ex) { _adb = null; Log(ex.Message); }

        var (appIcon, owned) = LoadEmbeddedIcon();
        if (owned) _ownedIcon = appIcon;
        Icon = appIcon;
        _tray.Icon = appIcon;

        Text = "DroidDeck — Android & iPhone Studio";
        MinimumSize = new Size(1020, 740);
        Size = new Size(1280, 860);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(245, 245, 247);
        ForeColor = Color.FromArgb(23, 23, 23);
        Font = new Font("Segoe UI", 9.5f);

        Controls.Add(_webView);
        Controls.Add(_splitter);
        Controls.Add(_scrcpyHost);

        WireScrcpyHost();
        SetupTray();
        _keyboardBridge = new PhoneKeyboardBridgeService(
            this,
            () => _adb,
            () => _activeSerial,
            () => _telemetry?.DisplayName ?? "Android",
            () => _scrcpyHost.IsKeyboardFocused,
            pt => _scrcpyHost.ContainsScreenPoint(pt));
        _keyboardBridge.ClickedInsideMirror += () => _scrcpyHost.FocusEmbeddedKeyboard(force: true);
        _keyboardBridge.ClickedOutsideMirror += () => _scrcpyHost.ReleaseEmbeddedKeyboard();
        _keyboardBridge.SetAutoEnabled(_settings.AutoPhoneKeyboard);
        _keyboardBridge.LogMessage += Log;
        _keyboardBridge.StateChanged += (_, _) => SendStatusToUi();
        _mcpBridge = new McpBridgeServer(HandleMcpBridgeAsync);

        _watch.Tick += async (_, _) => await WatchAsync();
        _healthTimer.Tick += async (_, _) =>
        {
            if (_settings.PersistentWatchdog) await RunPeriodicHealthAuditAsync(manual: false);
        };
        _awakePokeTimer.Tick += async (_, _) =>
        {
            if (_adb is null || string.IsNullOrWhiteSpace(_activeSerial)) return;
            try { await _harness.KeepAwakePokeAsync(_adb, _activeSerial); } catch { }
        };
        Shown += async (_, _) =>
        {
            if (_settings.StartWithWindows) SetStartup(true);
            if (_startMinimized)
            {
                Hide();
                _tray.ShowBalloonTip(2500, "DroidDeck", "Monitoramento Android, espelhamento e backup ativos.", ToolTipIcon.Info);
            }
            await InitializeWebViewAsync();
            _watch.Start();
            _healthTimer.Start();
            await WatchAsync();
            if (_settings.PersistentWatchdog) _ = RunPeriodicHealthAuditAsync(manual: false);
            if (_settings.AutoCheckUpdates)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(5000);
                    if (!IsDisposed && IsHandleCreated)
                        try { BeginInvoke(new Action(() => _ = CheckForUpdatesAsync(manual: false))); } catch { }
                });
            }
        };

        FormClosing += (_, e) =>
        {
            if (!_closingFromTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                _tray.ShowBalloonTip(1800, "DroidDeck", "O DroidDeck continua rodando em segundo plano. Use o ícone da bandeja para sair.", ToolTipIcon.Info);
                return;
            }
            _watch.Stop();
            _healthTimer.Stop();
            _awakePokeTimer.Stop();
            CancelAndDisposeCts(ref _backupCancellation);
            CancelAndDisposeCts(ref _aiDownloadCts);
            CancelAndDisposeCts(ref _aiChatCts);
            CancelAndDisposeCts(ref _harnessCts);
            CancelAndDisposeCts(ref _ipswDownloadCts);
            CancelAndDisposeCts(ref _driverDownloadCts);
            CancelAndDisposeCts(ref _updateCts);
            _activateRegistration?.Unregister(null);
            _scrcpyHost.Stop();
            _ai.StopServer(_adb);
            _ai.Dispose();
            _harness.Dispose();
            _ipsw.Dispose();
            _updater.Dispose();
            _drivers.Dispose();
            _keyboardBridge?.Dispose();
            _mcpBridge?.Dispose();
            _watch.Dispose();
            _healthTimer.Dispose();
            _awakePokeTimer.Dispose();
            _tray.Visible = false;
            _tray.ContextMenuStrip = null;
            _tray.Icon = null;
            _tray.Dispose();
            try { _trayMenu?.Dispose(); } catch { }
            try { _ownedIcon?.Dispose(); } catch { }
            SetThreadExecutionState(ES_CONTINUOUS);
            SaveSettings();
        };
    }

    private static CancellationTokenSource ReplaceCts(ref CancellationTokenSource? slot)
    {
        var next = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref slot, next);
        if (prev is not null)
        {
            try { prev.Cancel(); } catch { }
            try { prev.Dispose(); } catch { }
        }
        return next;
    }

    private static void CancelAndDisposeCts(ref CancellationTokenSource? slot)
    {
        var prev = Interlocked.Exchange(ref slot, null);
        if (prev is not null)
        {
            try { prev.Cancel(); } catch { }
            try { prev.Dispose(); } catch { }
        }
    }

    private static (Icon Icon, bool Owned) LoadEmbeddedIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("DeviceHub.app.ico");
            if (stream is not null) return (new Icon(stream), true);
        }
        catch { }
        return (SystemIcons.Application, false);
    }

    private void WireScrcpyHost()
    {
        _scrcpyHost.LogMessage += Log;
        _scrcpyHost.RunningChanged += running =>
        {
            if (!running && !_scrcpyHost.Visible) return;
            SendStatusToUi();
        };
        _scrcpyHost.KeyboardFocusChanged += _ => SendStatusToUi();
        _scrcpyHost.HardwareKeyRequested += async keyCode =>
        {
            if (_adb is null || string.IsNullOrWhiteSpace(_activeSerial)) return;
            try { await _adb.SendKeyEventAsync(_activeSerial, keyCode); }
            catch (Exception ex) { Log("Controle hardware: " + ex.Message); }
        };
        _scrcpyHost.ScreenshotRequested += async () => await CaptureScreenAsync();
        _scrcpyHost.PopOutRequested += async () => await StartMirrorAsync(manual: true, embedded: false);
        _scrcpyHost.CloseRequested += () => StopMirror(hidePanel: true);
        _scrcpyHost.RecordButton.Click += async (_, _) => await ToggleMirrorRecordingAsync();
    }

    private void RestoreFromTray()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(RestoreFromTray); } catch { } return; }
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void SetupTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir DroidDeck", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Espelhar tela integrada", null, async (_, _) => { RestoreFromTray(); await StartMirrorAsync(true, true); });
        menu.Items.Add("Fazer backup agora", null, async (_, _) => { RestoreFromTray(); await RunBackupAsync(false); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => { _closingFromTray = true; Close(); });
        _trayMenu = menu;
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => RestoreFromTray();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var uiFolder = ResolveUiFolder();
            var dataFolder = Path.Combine(SettingsStore.AppDataFolder, "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
            if (IsDisposed || _webView.IsDisposed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (IsDisposed || _webView.IsDisposed) return;
            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping("droiddeck.local", uiFolder, CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) =>
            {
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || !uri.Host.Equals("droiddeck.local", StringComparison.OrdinalIgnoreCase))
                    e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += async (_, e) => await HandleWebMessageAsync(e.WebMessageAsJson);
            core.ProcessFailed += (_, e) => Log($"Interface WebView2 falhou ({e.ProcessFailedKind}).");
            core.Navigate("https://droiddeck.local/index.html");
        }
        catch (Exception ex)
        {
            Log("Não consegui abrir a interface visual: " + ex.Message);
            MessageBox.Show(this, "A interface do DroidDeck não pôde ser carregada. Verifique se o WebView2 Runtime está instalado.\n\n" + ex.Message,
                "Interface indisponível", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string ResolveUiFolder()
    {
        var localUi = Path.Combine(AppContext.BaseDirectory, "ui");
        if (File.Exists(Path.Combine(localUi, "index.html"))
            && File.Exists(Path.Combine(localUi, "styles.css"))
            && File.Exists(Path.Combine(localUi, "app.js"))
            && File.Exists(Path.Combine(localUi, "assets", "device-studio.png")))
            return localUi;

        var extractedUi = Path.Combine(SettingsStore.AppDataFolder, "ui");
        Directory.CreateDirectory(extractedUi);

        const string prefix = "DeviceHub.ui.";
        var assembly = typeof(MainForm).Assembly;
        var rootPrefix = Path.GetFullPath(extractedUi).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var relative = resourceName[prefix.Length..].Replace('\\', Path.DirectorySeparatorChar);
            var target = Path.GetFullPath(Path.Combine(extractedUi, relative));
            if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null) continue;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var content = memory.ToArray();
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(content)) continue;

            var temp = target + "." + Environment.ProcessId + ".tmp";
            try
            {
                File.WriteAllBytes(temp, content);
                File.Move(temp, target, true);
            }
            finally
            {
                if (File.Exists(temp)) { try { File.Delete(temp); } catch { } }
            }
        }

        if (!File.Exists(Path.Combine(extractedUi, "index.html")))
            throw new FileNotFoundException("Os arquivos da interface não foram encontrados na pasta ui nem nos recursos embutidos.");

        return extractedUi;
    }

    private async Task WatchAsync(bool force = false)
    {
        if (_polling || IsDisposed) return;
        _polling = true;
        try
        {
            if (_adb is not null)
            {
                _devices = await _adb.GetDevicesAsync();
                var previous = _activeSerial;
                var selected = _devices.FirstOrDefault(d => d.Serial == _settings.PreferredSerial && d.State == "device")
                    ?? _devices.FirstOrDefault(d => d.State == "device" && d.Transport == "USB")
                    ?? _devices.FirstOrDefault(d => d.State == "device");

                if (selected is not null)
                {
                    if (selected.Serial != previous) _mirrorSuppressed = false;
                    _activeSerial = selected.Serial;
                    _recoverBackoffSeconds = 15;
                    UpdateSleepPolicy();
                    if (force || selected.Serial != previous || _telemetry is null || DateTime.Now - _lastProbe > TimeSpan.FromSeconds(20))
                        await ProbeDeviceAsync(selected);
                    if (_settings.AutoMirror && !_mirrorSuppressed && !_scrcpyHost.IsRunning)
                        await StartMirrorAsync(false, _settings.MirrorEmbedded);
                    if (_settings.BackUpSharedStorage && !_backupRunning && DateTime.UtcNow >= _nextAutoBackupAttempt)
                    {
                        if (_nextAutoBackupAttempt == DateTime.MinValue) _nextAutoBackupAttempt = DateTime.UtcNow.AddSeconds(25);
                        else if (DateTime.UtcNow >= _nextAutoBackupAttempt) _ = RunBackupAsync(true);
                    }
                }
                else
                {
                    if (_activeSerial is not null) _keyboardBridge?.NotifyDeviceDisconnected();
                    _activeSerial = null;
                    _telemetry = null;
                    UpdateSleepPolicy();
                    if (_settings.AutoReconnect && DateTime.Now - _lastRecovery > TimeSpan.FromSeconds(_recoverBackoffSeconds))
                    {
                        await RecoverAsync(false);
                        _recoverBackoffSeconds = Math.Min(120, _recoverBackoffSeconds * 2);
                    }
                }
            }

            // Also detect USB iPhones (Normal, Recovery/iTunes, DFU) with 2-miss stability guard
            // Throttled to 6s so lockdownd is never hammered, and paused during IPSW flash or iOS backup.
            var iosBusy = _ipswFlashing || (_backupRunning && IsIosActive);
            if (_ios.IsSupported && !iosBusy && (force || DateTime.Now - _lastIosProbe > TimeSpan.FromSeconds(6)))
            {
                var prevIos = _activeIos?.Udid + ":" + _activeIos?.Mode;
                var (iosList, pollOk) = await _ios.GetDevicesStableAsync();
                _lastIosProbe = DateTime.Now;
                if (iosList.Count > 0)
                {
                    _iosMissCount = 0;
                    _iosDevices = iosList;
                    _activeIos = _iosDevices.FirstOrDefault(d => d.Udid == _settings.PreferredSerial) ?? _iosDevices.FirstOrDefault();
                    var nextIos = _activeIos?.Udid + ":" + _activeIos?.Mode;
                    if (_activeIos is not null && nextIos != prevIos)
                        Log($"iOS detectado ({_activeIos.Mode}): {_activeIos.MarketingModel} [{_activeIos.ProductType}] · iOS {_activeIos.IosVersion}");
                }
                else if (pollOk)
                {
                    _iosMissCount++;
                    if (_iosMissCount >= 2)
                    {
                        _iosDevices = Array.Empty<IosDeviceSummary>();
                        _activeIos = null;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log("Monitor: " + ex.Message);
            UpdateSleepPolicy();
        }
        finally
        {
            _polling = false;
            SendStatusToUi(force);
            _ = SendPortsStatusToUiAsync(includeFastboot: false, force: force);
        }
    }

    private async Task ProbeDeviceAsync(DeviceInfo d)
    {
        if (_adb is null || d.State != "device") return;
        try
        {
            _telemetry = await _adb.GetTelemetryAsync(d);
            _lastProbe = DateTime.Now;
            Log($"ADB OK: {_telemetry.DisplayName}, Android {_telemetry.AndroidVersion}, bateria {_telemetry.BatteryLevel}% ({_telemetry.BatteryTempC}).");
        }
        catch (Exception ex) { Log("Telemetria: " + ex.Message); }
    }

    private async Task HandleWebMessageAsync(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var msg = document.RootElement;
            var action = WebString(msg, "action");
            switch (action)
            {
                case "ui-ready":
                    SendStatusToUi(true);
                    SendSettingsToUi();
                    SendMcpInfoToUi();
                    _ = SendPortsStatusToUiAsync(false, true);
                    await LoadBackupHistoryAsync();
                    await SendAiStatusToUiAsync();
                    break;
                case "refresh": await WatchAsync(true); break;
                case "select-device":
                    var chosen = WebString(msg, "serial");
                    if (!string.IsNullOrWhiteSpace(chosen))
                    {
                        _settings.PreferredSerial = chosen;
                        var isKnownIos = _iosDevices.Any(d => d.Udid.Equals(chosen, StringComparison.OrdinalIgnoreCase));
                        if (isKnownIos)
                        {
                            _activeIos = _iosDevices.First(d => d.Udid.Equals(chosen, StringComparison.OrdinalIgnoreCase));
                            _activeSerial = null;
                        }
                        else
                        {
                            _activeSerial = chosen;
                        }
                        _telemetry = null;
                        SaveSettings();
                        await WatchAsync(true);
                    }
                    break;
                case "reconnect":
                    if (IsIosActive)
                    {
                        await WatchAsync(true);
                        PostUi(new { type = "toast", message = "Conexão USB com o iPhone verificada." });
                    }
                    else
                    {
                        await RecoverAsync(true);
                        await WatchAsync(true);
                        PostUi(new { type = "toast", message = "Reconexão ADB solicitada." });
                    }
                    break;

                // Wireless ADB
                case "wifi-enable": await EnableWirelessAsync(); break;
                case "wifi-connect": await ConnectWirelessAsync(WebString(msg, "endpoint")); break;
                case "wifi-pair": await PairWirelessAsync(WebString(msg, "endpoint"), WebString(msg, "code")); break;
                case "wifi-disconnect": await DisconnectWirelessAsync(WebString(msg, "endpoint")); break;

                // Integrated Scrcpy
                case "mirror":
                case "mirror-embedded":
                    await StartMirrorAsync(true, true);
                    break;
                case "mirror-popout":
                    await StartMirrorAsync(true, false);
                    break;
                case "mirror-stop":
                    StopMirror(hidePanel: true);
                    break;
                case "mirror-record-toggle":
                    await ToggleMirrorRecordingAsync();
                    break;
                case "save-mirror-settings":
                    _settings.MirrorEmbedded = WebBool(msg, "embedded");
                    _settings.MirrorMaxSize = WebInt(msg, "maxSize", 1280);
                    _settings.MirrorBitRate = string.IsNullOrWhiteSpace(WebString(msg, "bitRate")) ? "8M" : WebString(msg, "bitRate");
                    _settings.MirrorMaxFps = WebInt(msg, "maxFps", 60);
                    _settings.MirrorAudio = WebBool(msg, "audio");
                    _settings.MirrorTurnScreenOff = WebBool(msg, "turnScreenOff");
                    var kbMode = WebString(msg, "keyboardMode");
                    if (kbMode is "sdk" or "uhid") _settings.MirrorKeyboardMode = kbMode;
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = "Configurações de espelhamento salvas." });
                    break;

                // PC Keyboard -> Phone Bridge
                case "toggle-phone-keyboard":
                    _keyboardBridge?.ToggleManualCapture();
                    break;
                case "set-auto-keyboard":
                    _settings.AutoPhoneKeyboard = WebBool(msg, "enabled");
                    _keyboardBridge?.SetAutoEnabled(_settings.AutoPhoneKeyboard);
                    SaveSettings();
                    SendSettingsToUi();
                    SendStatusToUi();
                    PostUi(new { type = "toast", message = _settings.AutoPhoneKeyboard ? "Teclado automático no celular ativado." : "Teclado automático pausado." });
                    break;
                case "open-android-keyboard-settings":
                    await ShellActionAsync("am start -a android.settings.HARD_KEYBOARD_SETTINGS", "Abrir layout de teclado físico no Android");
                    break;

                // Default DNS Preset (Android Private DNS)
                case "apply-default-dns":
                    await ApplyDefaultDnsAsync(WebString(msg, "preset"));
                    break;

                // Guided Coach (Lightweight Heuristic Assistant)
                case "set-guided-coach":
                    _settings.GuidedCoachEnabled = WebBool(msg, "enabled");
                    SaveSettings();
                    SendSettingsToUi();
                    break;

                // iPhone / iOS Actions (Normal, Recovery/iTunes, DFU, IPSW, Developer Mode)
                case "ios-pair": await IosPairAsync(); break;
                case "ios-devmode": await IosEnableDevModeAsync(); break;
                case "ios-ipsw-update": await IosFlashIpswAsync(eraseData: false); break;
                case "ios-ipsw-restore": await IosFlashIpswAsync(eraseData: true); break;
                case "ios-enter-recovery": await IosEnterRecoveryAsync(); break;
                case "ios-exit-recovery": await IosExitRecoveryAsync(); break;
                case "ios-backup": await IosBackupAsync(); break;
                case "ios-screenshot": await IosScreenshotAsync(); break;
                case "ios-reboot": await IosRebootAsync(); break;

                // Official IPSW.me Firmware Catalog & Direct Download/Flash (3uTools Smart Flash)
                case "ipsw-load-catalog": await LoadIpswCatalogAsync(WebString(msg, "identifier")); break;
                case "ipsw-download": await DownloadIpswAsync(WebString(msg, "url"), flashAfter: false, eraseData: false); break;
                case "ipsw-download-flash": await DownloadIpswAsync(WebString(msg, "url"), flashAfter: true, eraseData: WebBool(msg, "eraseData")); break;
                case "ipsw-cancel-download": _ipswDownloadCts?.Cancel(); break;

                // App Store (Apple ID via ipatool) & Google Play Store Direct Search
                case "store-status": await SendStoreAccountStatusAsync(); break;
                case "store-apple-login": await OpenAppleAccountLoginAsync(); break;
                case "store-search": await StoreSearchAsync(WebString(msg, "query")); break;
                case "store-apple-install": await StoreAppleDownloadAndInstallAsync(WebString(msg, "bundleId")); break;

                // Hardware, Media, Clipboard & Notifications
                case "hardware-key":
                    if (TryGetDevice(out var keySerial))
                    {
                        await _adb!.SendKeyEventAsync(keySerial, WebInt(msg, "keyCode", 3));
                    }
                    break;
                case "set-brightness":
                    if (TryGetDevice(out var brSerial))
                    {
                        await _adb!.SetBrightnessAsync(brSerial, WebInt(msg, "value", 160));
                        PostUi(new { type = "toast", message = "Brilho atualizado no aparelho." });
                    }
                    break;
                case "clipboard-to-phone": await SendClipboardToPhoneAsync(WebString(msg, "text")); break;
                case "clipboard-from-phone": await PullClipboardFromPhoneAsync(); break;
                case "load-notifications": await LoadNotificationsAsync(); break;

                // Android Shortcuts & App Manager
                case "open-settings": await ShellActionAsync("am start -a android.settings.SETTINGS", "Abrir Configurações do Android"); break;
                case "open-wifi": await ShellActionAsync("am start -a android.settings.WIFI_SETTINGS", "Abrir configurações de Wi-Fi"); break;
                case "open-bluetooth": await ShellActionAsync("am start -a android.settings.BLUETOOTH_SETTINGS", "Abrir configurações de Bluetooth"); break;
                case "load-packages": await LoadPackagesAsync(WebBool(msg, "includeSystem")); break;
                case "list-apps": await LoadPackagesAsync(false); break;
                case "app-launch": await AppActionAsync(WebString(msg, "pkg"), "launch"); break;
                case "app-stop": await AppActionAsync(WebString(msg, "pkg"), "stop"); break;
                case "app-disable": await AppActionAsync(WebString(msg, "pkg"), "disable"); break;
                case "app-enable": await AppActionAsync(WebString(msg, "pkg"), "enable"); break;
                case "app-extract": await ExtractApkAsync(WebString(msg, "pkg")); break;
                case "app-uninstall": await UninstallAppAsync(WebString(msg, "pkg")); break;
                case "install-apk": await InstallApkAsync(); break;
                case "capture": await CaptureScreenAsync(); break;
                case "logcat": await ReadLogcatAsync(); break;
                case "reboot": await RebootAsync(); break;
                case "run-shell": await RunShellAsync(WebString(msg, "command")); break;

                // Files
                case "list-files": await ListRemoteFilesAsync(WebString(msg, "path")); break;
                case "pull-selected": await PullSelectedAsync(WebString(msg, "path"), WebStringArray(msg, "items")); break;
                case "push-file": await PushFileToPathAsync(WebString(msg, "path")); break;
                case "push-folder": await PushFolderToPathAsync(WebString(msg, "path")); break;

                // Backups
                case "backup-now": await RunBackupAsync(false); await LoadBackupHistoryAsync(); break;
                case "cancel-backup": _backupCancellation?.Cancel(); break;
                case "verify-backup": await VerifyLatestBackupAsync(); break;
                case "load-backups": await LoadBackupHistoryAsync(); break;
                case "choose-backup-folder":
                    if (ChooseWebFolder(_settings.BackupRoot) is { } backupFolder)
                    {
                        _settings.BackupRoot = backupFolder;
                        SaveSettings();
                        SendSettingsToUi();
                        await LoadBackupHistoryAsync();
                    }
                    break;
                case "choose-cloud-folder":
                    if (ChooseWebFolder(_settings.CloudFolder) is { } cloudFolder)
                    {
                        _settings.CloudFolder = cloudFolder;
                        SaveSettings();
                        SendSettingsToUi();
                    }
                    break;
                case "save-backup-settings":
                    _settings.CloudFolder = WebString(msg, "cloudFolder").Trim();
                    _settings.RcloneRemote = WebString(msg, "rcloneRemote").Trim();
                    _settings.BackupToCloud = WebBool(msg, "backupToCloud");
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = "Destino de backup salvo." });
                    break;
                case "save-general-settings":
                    _settings.BackUpSharedStorage = WebBool(msg, "backUpSharedStorage");
                    _settings.AutoReconnect = WebBool(msg, "autoReconnect");
                    _settings.AutoMirror = WebBool(msg, "autoMirror");
                    _settings.StartWithWindows = WebBool(msg, "startWithWindows");
                    _settings.KeepPcAwake = WebBool(msg, "keepPcAwake");
                    SetStartup(_settings.StartWithWindows);
                    UpdateSleepPolicy();
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = "Preferências salvas." });
                    break;

                // UI Mode (Basic / Pro) & Onboarding Tutorial persistence
                case "set-ui-mode":
                    _settings.UiProMode = WebBool(msg, "proMode");
                    SaveSettings();
                    SendSettingsToUi();
                    break;
                case "set-onboarding-done":
                    _settings.OnboardingCompleted = WebBool(msg, "completed");
                    SaveSettings();
                    SendSettingsToUi();
                    break;

                // On-Device Android AI & Chat
                case "ai-status": await SendAiStatusToUiAsync(); break;
                case "ai-download-model": await DownloadAiModelAsync(WebString(msg, "presetId"), WebString(msg, "customUrl"), WebString(msg, "customName")); break;
                case "ai-cancel-download": _aiDownloadCts?.Cancel(); break;
                case "ai-import-model": await ImportLocalAiModelAsync(); break;
                case "ai-delete-model": await DeleteAiModelAsync(WebString(msg, "fileName")); break;
                case "ai-import-runtime": await ImportAiRuntimeAsync(); break;
                case "ai-auto-install-runtime": await AutoInstallAiRuntimeAsync(); break;
                case "ai-start": await StartAiServerAsync(msg); break;
                case "ai-connect-bridge": await ConnectAiBridgeAsync(msg); break;
                case "ai-stop":
                    _ai.StopServer(_adb);
                    Log("Motor de IA local encerrado.");
                    await SendAiStatusToUiAsync();
                    PostUi(new { type = "toast", message = "Servidor de IA parado." });
                    break;
                case "ai-chat-send": await SendAiChatAsync(msg); break;
                case "ai-chat-cancel": _aiChatCts?.Cancel(); break;

                // Phone Harness (Accessibility Tree, Quick Automation, mDNS, Autonomous Agent)
                case "harness-inspect": await HarnessInspectAsync(); break;
                case "harness-tap": await HarnessTapAsync(WebInt(msg, "x", 0), WebInt(msg, "y", 0)); break;
                case "harness-tap-text": await HarnessTapTextAsync(WebString(msg, "query")); break;
                case "harness-open-app": await HarnessOpenAppAsync(WebString(msg, "app")); break;
                case "harness-type": await HarnessTypeAsync(WebString(msg, "text")); break;
                case "harness-press": await HarnessPressAsync(WebString(msg, "key")); break;
                case "harness-scroll": await HarnessScrollAsync(WebString(msg, "direction")); break;
                case "harness-swipe": await HarnessSwipeAsync(WebString(msg, "direction")); break;
                case "harness-mdns": await HarnessDiscoverMdnsAsync(); break;
                case "harness-awake-toggle":
                    if (_awakePokeTimer.Enabled) { _awakePokeTimer.Stop(); PostUi(new { type = "harness-awake", active = false }); PostUi(new { type = "toast", message = "Modo manter tela acordada (poke) desativado." }); }
                    else { _awakePokeTimer.Start(); PostUi(new { type = "harness-awake", active = true }); PostUi(new { type = "toast", message = "Modo manter tela acordada (Phone Harness awake) ativado!" }); }
                    break;
                case "harness-agent-run": await HarnessRunAgentAsync(msg); break;
                case "harness-agent-stop": _harnessCts?.Cancel(); break;

                // Local MCP Server Configuration Helpers
                case "mcp-info": SendMcpInfoToUi(); break;
                case "mcp-copy-snippet": CopyMcpSnippet(WebString(msg, "kind")); break;
                case "mcp-test-handshake": await TestMcpHandshakeAsync(); break;

                // Persistent Watchdog & Periodic Self-Health Verification
                case "health-check-now": await RunPeriodicHealthAuditAsync(manual: true); break;
                case "set-persistent-watchdog":
                    _settings.PersistentWatchdog = WebBool(msg, "enabled");
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = _settings.PersistentWatchdog ? "Modo persistente e auditoria periódica (60s) ativados." : "Auditoria periódica pausada." });
                    break;

                // Kernels Personalizados, Bootloader Oficial (Fastboot) & Root Oficial (Magisk / KernelSU)
                case "kernel-probe": await ProbeKernelAsync(); break;
                case "kernel-reboot-bootloader": await KernelRebootToModeAsync("bootloader"); break;
                case "kernel-reboot-recovery": await KernelRebootToModeAsync("recovery"); break;
                case "kernel-fastboot-reboot": await KernelFastbootRebootAsync(); break;
                case "kernel-get-unlock-data": await KernelGetUnlockDataAsync(); break;
                case "kernel-unlock-bootloader": await KernelUnlockBootloaderAsync(WebString(msg, "oemKey")); break;
                case "kernel-lock-bootloader": await KernelLockBootloaderAsync(); break;
                case "kernel-boot-temp": await KernelBootTempImageAsync(); break;
                case "kernel-flash-img": await KernelFlashPartitionAsync(WebString(msg, "partition"), WebBool(msg, "allSlots"), WebBool(msg, "disableVerity")); break;
                case "kernel-sideload-zip": await KernelSideloadZipAsync(); break;
                case "kernel-pull-patched": await KernelPullPatchedRootAsync(); break;
                case "kernel-set-slot": await KernelSetActiveSlotAsync(WebString(msg, "slot")); break;
                case "kernel-open-url": KernelOpenOfficialUrl(WebString(msg, "target")); break;

                // Emulador Android integrado (modo leve)
                case "emu-list": await ListEmulatorsAsync(); break;
                case "emu-start": await StartEmulatorAsync(WebString(msg, "avd"), WebBool(msg, "liteMode")); break;
                case "emu-stop": await StopEmulatorAsync(); break;

                // Flash Android estilo Odin (BL / AP / CP / CSC / USERDATA)
                case "odin-status": await SendOdinStatusAsync(); break;
                case "odin-pick-slot": PickOdinSlotFile(WebString(msg, "slot")); break;
                case "odin-reboot-download": await KernelRebootToModeAsync("download"); break;
                case "odin-start": await RunOdinFlashAsync(msg); break;

                // Modo Ultra-Leve (PCs DDR2/DDR3 sem GPU)
                case "set-lite-mode":
                    _settings.LitePerformanceMode = WebBool(msg, "enabled");
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = _settings.LitePerformanceMode ? "Modo Desempenho ativado (efeitos reduzidos)." : "Visual padrão completo ativado." });
                    break;

                // Auto-Atualizador Transparente (v2.8.0)
                case "update-check": await CheckForUpdatesAsync(WebBool(msg, "manual")); break;
                case "update-download": await DownloadPendingUpdateAsync(); break;
                case "update-cancel": _updateCts?.Cancel(); break;
                case "update-install": ApplyDownloadedUpdate(); break;
                case "save-update-settings":
                    _settings.AutoCheckUpdates = WebBool(msg, "autoCheckUpdates");
                    _settings.UpdateFeedUrl = WebString(msg, "updateFeedUrl").Trim();
                    SaveSettings();
                    SendSettingsToUi();
                    PostUi(new { type = "toast", message = "Preferências de atualização salvas." });
                    break;

                // Laudo de Saúde & Verificação de Hardware (3uTools-style)
                case "device-health-scan": await ScanDeviceHealthAsync(); break;
                case "device-health-export": await ExportDeviceHealthReportAsync(WebString(msg, "format")); break;

                // Auto-detectar Pasta ROM Odin + alternância HOME_CSC/CSC
                case "odin-scan-folder": ScanOdinRomFolder(); break;
                case "odin-switch-csc": SwitchOdinCscMode(WebString(msg, "mode")); break;

                // Monitor de Portas ao Vivo no Rodapé
                case "ports-refresh": await SendPortsStatusToUiAsync(WebBool(msg, "includeFastboot"), force: true); break;

                // Central de Contas, Perfil & Preferências Inteligentes
                case "save-account-settings": SaveAccountAndPreferences(msg); break;
                case "apply-usage-preset": ApplyUsagePreset(WebString(msg, "preset")); break;
                case "export-app-settings": await ExportAppSettingsAsync(); break;
                case "import-app-settings": await ImportAppSettingsAsync(); break;
                case "reset-app-settings": ResetAppSettings(); break;

                // Gerenciador Direto de Drivers USB (sem redirect)
                case "drivers-status": await SendDriversStatusAsync(); break;
                case "drivers-download": await DownloadOrInstallDriverAsync(WebString(msg, "id"), WebBool(msg, "autoInstall")); break;
                case "drivers-cancel": _driverDownloadCts?.Cancel(); break;
                case "drivers-install-local": InstallDownloadedDriver(WebString(msg, "fileName")); break;
                case "drivers-import": await ImportDriverFileAsync(); break;
                case "drivers-delete": await DeleteDownloadedDriverAsync(WebString(msg, "fileName")); break;
                case "drivers-open-folder": OpenDriversFolder(); break;

                // Antivírus Leve & Limpeza de Ameaças (Android ADB + Windows Defender sob demanda)
                case "security-scan-android": await SecurityScanAndroidAsync(); break;
                case "security-quick-clean": await SecurityQuickCleanAndroidAsync(); break;
                case "security-scan-pc": await SecurityScanPcTransfersAsync(); break;
                case "security-fix-item": await SecurityFixItemAsync(WebString(msg, "fixAction"), WebString(msg, "target")); break;
                case "bench-test-run": await RunBenchTestAsync(); break;
                case "bench-test-vibrate": await BenchTestVibrateAsync(); break;
                case "bench-test-export": ExportBenchTestHtml(); break;

                // Módulo BETA: Gestão de Vendas Parceladas & Bloqueio Contratual Oficial (MDM / Estilo PayJoy)
                case "finance-list": SendFinanceListToUi(); break;
                case "finance-save": SaveFinanceRecord(msg); break;
                case "finance-delete": DeleteFinanceRecord(WebString(msg, "id")); break;
                case "finance-check-mdm": await FinanceCheckMdmAsync(); break;
                case "finance-provision-mdm": await FinanceProvisionMdmAsync(WebString(msg, "id")); break;
                case "finance-lock-real": await FinanceLockRealAsync(WebString(msg, "id")); break;
                case "finance-unlock-real": await FinanceUnlockRealAsync(WebString(msg, "id")); break;
                case "finance-payoff-release": await FinancePayoffReleaseAsync(WebString(msg, "id")); break;
                case "finance-send-notice": await FinanceSendNoticeAsync(WebString(msg, "id")); break;
                case "finance-set-status": await FinanceUpdateStatusAsync(WebString(msg, "id"), WebString(msg, "status")); break;
            }
        }
        catch (Exception ex)
        {
            Log("Ação falhou: " + ex.Message);
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    // === WIRELESS ADB ===
    private async Task EnableWirelessAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Ativando ADB Wi-Fi", async () =>
        {
            var endpoint = await _adb!.EnableWirelessAndConnectAsync(serial);
            Log($"ADB Wi-Fi conectado em {endpoint}. Agora você pode desconectar o cabo USB.");
            PostUi(new { type = "toast", message = $"Wi-Fi conectado em {endpoint}!" });
            await WatchAsync(true);
        });
    }

    private async Task ConnectWirelessAsync(string endpoint)
    {
        if (_adb is null) { PostUi(new { type = "toast", message = "ADB não encontrado.", error = true }); return; }
        if (string.IsNullOrWhiteSpace(endpoint)) { PostUi(new { type = "toast", message = "Informe IP:porta (ex.: 192.168.1.50:5555).", error = true }); return; }
        await RunBusyAsync("Conectando via Wi-Fi", async () =>
        {
            var output = await _adb.ConnectWirelessAsync(endpoint);
            Log("ADB Wi-Fi: " + output);
            PostUi(new { type = "toast", message = "Conectado via Wi-Fi!" });
            await WatchAsync(true);
        });
    }

    private async Task PairWirelessAsync(string endpoint, string code)
    {
        if (_adb is null) { PostUi(new { type = "toast", message = "ADB não encontrado.", error = true }); return; }
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(code))
        {
            PostUi(new { type = "toast", message = "Informe IP:porta de pareamento e o código de 6 dígitos.", error = true });
            return;
        }
        await RunBusyAsync("Pareando depuração sem fio", async () =>
        {
            var output = await _adb.PairWirelessAsync(endpoint, code);
            Log("Pareamento Wi-Fi: " + output);
            PostUi(new { type = "toast", message = "Pareamento concluído! Agora conecte na porta exibida pelo Android." });
        });
    }

    private async Task DisconnectWirelessAsync(string endpoint)
    {
        if (_adb is null) return;
        await _adb.DisconnectWirelessAsync(endpoint);
        Log("Conexão ADB Wi-Fi desconectada.");
        PostUi(new { type = "toast", message = "ADB Wi-Fi desconectado." });
        await WatchAsync(true);
    }

    // === INTEGRATED SCRCPY ===
    private async Task StartMirrorAsync(bool manual, bool embedded, string? recordPath = null)
    {
        if (!TryGetDevice(out var serial)) return;
        if (manual) _mirrorSuppressed = false;
        try
        {
            var label = _telemetry?.DisplayName ?? "Android";
            if (embedded)
            {
                _splitter.Visible = true;
                _scrcpyHost.Visible = true;
                if (Width < 1380) Width = 1420;
            }
            else
            {
                _splitter.Visible = false;
                _scrcpyHost.Visible = false;
            }
            await _scrcpyHost.StartAsync(serial, label, _settings, embedded, recordPath);
            SendStatusToUi();
        }
        catch (Exception ex)
        {
            Log("Espelhamento: " + ex.Message);
            if (manual) PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    private void StopMirror(bool hidePanel)
    {
        _mirrorSuppressed = true;
        _scrcpyHost.Stop();
        if (hidePanel)
        {
            _splitter.Visible = false;
            _scrcpyHost.Visible = false;
        }
        SendStatusToUi();
    }

    private async Task ToggleMirrorRecordingAsync()
    {
        if (_scrcpyHost.IsRecording)
        {
            StopMirror(hidePanel: false);
            await StartMirrorAsync(true, _scrcpyHost.Visible);
            PostUi(new { type = "toast", message = "Gravação finalizada e salva na pasta Vídeos\\DroidDeck." });
            return;
        }
        if (!TryGetDevice(out _)) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "DroidDeck");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "recording_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
        await StartMirrorAsync(true, true, file);
        PostUi(new { type = "toast", message = "Gravando tela em MP4… clique em ■ Parar quando terminar." });
    }

    // === CLIPBOARD & NOTIFICATIONS ===
    private async Task SendClipboardToPhoneAsync(string explicitText)
    {
        if (!TryGetDevice(out var serial)) return;
        var text = string.IsNullOrWhiteSpace(explicitText) ? (Clipboard.ContainsText() ? Clipboard.GetText() : "") : explicitText;
        if (string.IsNullOrWhiteSpace(text)) { PostUi(new { type = "toast", message = "Digite um texto ou copie algo no PC primeiro.", error = true }); return; }
        await _adb!.SendClipboardAsync(serial, text);
        Log("Texto enviado para a área de transferência do Android.");
        PostUi(new { type = "toast", message = "Enviado para o clipboard do Android!" });
    }

    private async Task PullClipboardFromPhoneAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        var text = await _adb!.GetClipboardAsync(serial);
        if (!string.IsNullOrEmpty(text)) Clipboard.SetText(text);
        PostUi(new { type = "clipboard", text });
        PostUi(new { type = "toast", message = string.IsNullOrEmpty(text) ? "Clipboard do Android está vazio." : "Clipboard do Android copiado para o PC!" });
    }

    private async Task LoadNotificationsAsync()
    {
        if (!TryGetDevice(out var serial)) { PostUi(new { type = "notifications", items = Array.Empty<object>() }); return; }
        var items = await _adb!.GetNotificationsAsync(serial);
        PostUi(new
        {
            type = "notifications",
            items = items.Select(n => new { pkg = n.PackageName, title = n.Title, text = n.Text, time = n.Time }).ToArray()
        });
    }

    private bool IsIosActive => _activeIos is not null && (string.IsNullOrWhiteSpace(_activeSerial) || _settings.PreferredSerial == _activeIos.Udid);

    // === APP MANAGER (Android ADB + iOS ideviceinstaller) ===
    private async Task LoadPackagesAsync(bool includeSystem)
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            if (ios.Mode != "Normal" || !ios.Paired)
            {
                PostUi(new { type = "toast", message = "Autorize o iPhone em Modo Normal para listar os aplicativos.", error = true });
                return;
            }
            await RunBusyAsync("Carregando aplicativos do iPhone", async () =>
            {
                var pkgs = await _ios.ListAppsAsync(ios.Udid, includeSystem);
                PostUi(new
                {
                    type = "packages",
                    items = pkgs.Select(p => new { name = p.PackageName, isSystem = p.IsSystem, isEnabled = p.IsEnabled }).ToArray()
                });
                Log($"iPhone Apps: {pkgs.Count} aplicativos carregados.");
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Carregando aplicativos", async () =>
        {
            var pkgs = await _adb!.ListPackagesAsync(serial, includeSystem);
            PostUi(new
            {
                type = "packages",
                items = pkgs.Select(p => new { name = p.PackageName, isSystem = p.IsSystem, isEnabled = p.IsEnabled }).ToArray()
            });
            Log($"Gerenciador de apps: {pkgs.Count} pacotes carregados.");
        });
    }

    private async Task AppActionAsync(string pkg, string kind)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(pkg)) return;
        await RunBusyAsync($"App {pkg}", async () =>
        {
            var res = kind switch
            {
                "launch" => await _adb!.LaunchAppAsync(serial, pkg),
                "stop" => await _adb!.ForceStopAppAsync(serial, pkg),
                "disable" => await _adb!.SetAppEnabledAsync(serial, pkg, false),
                "enable" => await _adb!.SetAppEnabledAsync(serial, pkg, true),
                _ => throw new InvalidOperationException("Ação desconhecida.")
            };
            if (!res.Success) throw new InvalidOperationException(res.Combined);
            PostUi(new { type = "toast", message = $"Ação '{kind}' concluída para {pkg}." });
        });
    }

    private async Task ExtractApkAsync(string pkg)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(pkg)) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-APKs");
        await RunBusyAsync("Extraindo APK", async () =>
        {
            var file = await _adb!.ExtractApkAsync(serial, pkg, folder);
            Log("APK extraído para " + file);
            PostUi(new { type = "toast", message = $"APK salvo em {Path.GetFileName(file)}." });
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        });
    }

    private async Task UninstallAppAsync(string pkg)
    {
        if (string.IsNullOrWhiteSpace(pkg)) return;
        if (IsIosActive && _activeIos is { } ios)
        {
            if (MessageBox.Show(this, $"Desinstalar '{pkg}' do iPhone?", "Confirmar desinstalação", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await RunBusyAsync("Desinstalando app do iPhone", async () =>
            {
                await _ios.UninstallAppAsync(ios.Udid, pkg);
                Log($"App iOS desinstalado: {pkg}");
                PostUi(new { type = "toast", message = $"{pkg} removido do iPhone." });
                await LoadPackagesAsync(false);
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        if (MessageBox.Show(this, $"Desinstalar o pacote '{pkg}' do aparelho?", "Confirmar desinstalação", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunBusyAsync("Desinstalando app", async () =>
        {
            var res = await _adb!.UninstallAppAsync(serial, pkg);
            if (!res.Success) throw new InvalidOperationException(res.Combined);
            Log($"Pacote {pkg} desinstalado.");
            PostUi(new { type = "toast", message = $"{pkg} desinstalado." });
            await LoadPackagesAsync(false);
        });
    }

    // === ON-DEVICE ANDROID AI ===
    private async Task SendAiStatusToUiAsync()
    {
        var catalog = DeviceAiService.Catalog.Select(m => new
        {
            id = m.Id, name = m.Name, size = m.SizeLabel, ram = m.RamHint, description = m.Description, fileName = m.FileName
        }).ToArray();

        if (_adb is null || string.IsNullOrWhiteSpace(_activeSerial))
        {
            PostUi(new
            {
                type = "ai-status",
                deviceConnected = false,
                runtimeInstalled = false,
                runtimePath = "",
                serverRunning = false,
                activeModel = "",
                localPort = _settings.AiLocalPort,
                devicePort = _settings.AiDevicePort,
                threads = _settings.AiThreads,
                contextSize = _settings.AiContextSize,
                systemPrompt = _settings.AiSystemPrompt,
                selectedModel = _settings.AiSelectedModel,
                deviceModels = Array.Empty<string>(),
                catalog
            });
            return;
        }

        try
        {
            var status = await _ai.GetStatusAsync(_adb, _activeSerial, _settings.AiLocalPort, _settings.AiDevicePort);
            PostUi(new
            {
                type = "ai-status",
                deviceConnected = true,
                runtimeInstalled = status.RuntimeInstalled,
                runtimePath = status.RuntimePath,
                serverRunning = status.ServerRunning,
                activeModel = status.ActiveModel,
                localPort = status.LocalPort,
                devicePort = status.DevicePort,
                threads = _settings.AiThreads,
                contextSize = _settings.AiContextSize,
                systemPrompt = _settings.AiSystemPrompt,
                selectedModel = string.IsNullOrWhiteSpace(_settings.AiSelectedModel) ? status.DeviceModels.FirstOrDefault() ?? "" : _settings.AiSelectedModel,
                deviceModels = status.DeviceModels,
                catalog
            });
        }
        catch (Exception ex) { Log("Status IA: " + ex.Message); }
    }

    private async Task DownloadAiModelAsync(string presetId, string customUrl, string customName)
    {
        if (!TryGetDevice(out var serial)) return;
        string url, fileName;
        if (!string.IsNullOrWhiteSpace(presetId))
        {
            var preset = DeviceAiService.Catalog.FirstOrDefault(m => m.Id == presetId)
                ?? throw new InvalidOperationException("Modelo não encontrado no catálogo.");
            url = preset.DownloadUrl;
            fileName = preset.FileName;
        }
        else
        {
            url = customUrl.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
                throw new InvalidOperationException("Informe uma URL HTTPS válida para um arquivo .gguf.");
            fileName = string.IsNullOrWhiteSpace(customName) ? Path.GetFileName(uri.LocalPath) : customName.Trim();
            if (!fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) fileName += ".gguf";
        }

        var dlCts = ReplaceCts(ref _aiDownloadCts);
        PostUi(new { type = "ai-download-progress", active = true, message = $"Preparando download de {fileName}…", percent = 0 });
        try
        {
            await _ai.DownloadAndPushModelAsync(_adb!, serial, fileName, url,
                (message, pct) => PostUi(new { type = "ai-download-progress", active = true, message, percent = pct }),
                dlCts.Token);
            _settings.AiSelectedModel = fileName;
            SaveSettings();
            Log($"Modelo de IA {fileName} baixado e enviado para o aparelho Android.");
            PostUi(new { type = "ai-download-progress", active = false, message = $"Modelo {fileName} pronto no aparelho!", percent = 100 });
            PostUi(new { type = "toast", message = $"Modelo {fileName} instalado no Android!" });
            await SendAiStatusToUiAsync();
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "ai-download-progress", active = false, message = "Download cancelado.", percent = 0 });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "ai-download-progress", active = false, message = "Erro: " + ex.Message, percent = 0 });
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    private async Task ImportLocalAiModelAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        using var dialog = new OpenFileDialog { Title = "Escolha um modelo local (.gguf) para enviar ao Android", Filter = "Modelos GGUF (*.gguf)|*.gguf|Todos os arquivos (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        PostUi(new { type = "ai-download-progress", active = true, message = $"Enviando {Path.GetFileName(dialog.FileName)} para o Android…", percent = (int?)null });
        try
        {
            await _ai.PushLocalModelAsync(_adb!, serial, dialog.FileName,
                (m, pct) => PostUi(new { type = "ai-download-progress", active = true, message = m, percent = pct }),
                CancellationToken.None);
            _settings.AiSelectedModel = Path.GetFileName(dialog.FileName);
            SaveSettings();
            PostUi(new { type = "ai-download-progress", active = false, message = "Modelo enviado com sucesso!", percent = 100 });
            await SendAiStatusToUiAsync();
        }
        catch (Exception ex)
        {
            PostUi(new { type = "ai-download-progress", active = false, message = ex.Message, percent = 0 });
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    private async Task DeleteAiModelAsync(string fileName)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(fileName)) return;
        if (MessageBox.Show(this, $"Apagar o modelo '{fileName}' do armazenamento do Android?", "Remover modelo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await _ai.DeleteDeviceModelAsync(_adb!, serial, fileName);
        Log($"Modelo {fileName} removido do aparelho.");
        PostUi(new { type = "toast", message = $"Modelo {fileName} removido." });
        await SendAiStatusToUiAsync();
    }

    private async Task AutoInstallAiRuntimeAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        var ct = ReplaceCts(ref _aiDownloadCts).Token;

        await RunBusyAsync("Instalando runtime oficial llama-server (ARM64)", async () =>
        {
            await _ai.InstallOfficialAndroidRuntimeAsync(_adb!, serial, (msg, pct) =>
            {
                PostUi(new { type = "ai-download-progress", active = true, message = msg, percent = pct });
            }, ct);
            PostUi(new { type = "ai-download-progress", active = false, message = "Runtime llama-server ARM64 instalado!", percent = 100 });
            PostUi(new { type = "toast", message = "Runtime oficial llama-server instalado no Android!" });
            await SendAiStatusToUiAsync();
        });
    }

    private async Task ImportAiRuntimeAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        using var dialog = new OpenFileDialog
        {
            Title = "Selecione o binário llama-server (ARM64 Android) e bibliotecas .so",
            Multiselect = true,
            Filter = "Binários e bibliotecas (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.FileNames.Length == 0) return;
        await RunBusyAsync("Instalando runtime IA no Android", async () =>
        {
            await _ai.InstallRuntimeFilesAsync(_adb!, serial, dialog.FileNames, Log);
            PostUi(new { type = "toast", message = "Runtime llama-server instalado no aparelho!" });
            await SendAiStatusToUiAsync();
        });
    }

    private async Task StartAiServerAsync(JsonElement msg)
    {
        if (!TryGetDevice(out var serial)) return;
        var model = WebString(msg, "model");
        _settings.AiSelectedModel = model;
        _settings.AiDevicePort = WebInt(msg, "devicePort", _settings.AiDevicePort);
        _settings.AiLocalPort = WebInt(msg, "localPort", _settings.AiLocalPort);
        _settings.AiThreads = WebInt(msg, "threads", _settings.AiThreads);
        _settings.AiContextSize = WebInt(msg, "contextSize", _settings.AiContextSize);
        if (WebString(msg, "systemPrompt") is { Length: > 0 } sp) _settings.AiSystemPrompt = sp;
        SaveSettings();

        await RunBusyAsync("Iniciando IA local no Android", async () =>
        {
            await _ai.StartServerOnDeviceAsync(_adb!, serial, model, _settings, Log, CancellationToken.None);
            PostUi(new { type = "toast", message = "IA local ativa no Android! Pode conversar no chat." });
            await SendAiStatusToUiAsync();
        });
    }

    private async Task ConnectAiBridgeAsync(JsonElement msg)
    {
        if (!TryGetDevice(out var serial)) return;
        _settings.AiDevicePort = WebInt(msg, "devicePort", _settings.AiDevicePort);
        _settings.AiLocalPort = WebInt(msg, "localPort", _settings.AiLocalPort);
        SaveSettings();
        await RunBusyAsync("Conectando ponte ADB da IA", async () =>
        {
            await _ai.ForwardPortAsync(_adb!, serial, _settings.AiLocalPort, _settings.AiDevicePort);
            var ok = await _ai.CheckHealthAsync(_settings.AiLocalPort);
            await SendAiStatusToUiAsync();
            PostUi(new
            {
                type = "toast",
                message = ok
                    ? $"Conectado ao servidor de IA no Android (porta {_settings.AiDevicePort} → PC:{_settings.AiLocalPort})!"
                    : $"Porta {_settings.AiDevicePort} encaminhada para 127.0.0.1:{_settings.AiLocalPort}, mas nenhum servidor respondeu ainda.",
                error = !ok
            });
        });
    }

    private async Task SendAiChatAsync(JsonElement msg)
    {
        var systemPrompt = WebString(msg, "systemPrompt");
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            _settings.AiSystemPrompt = systemPrompt;
            SaveSettings();
        }
        var messages = new List<(string Role, string Content)>();
        if (msg.TryGetProperty("messages", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var role = WebString(item, "role");
                var content = WebString(item, "content");
                if (!string.IsNullOrWhiteSpace(role) && !string.IsNullOrWhiteSpace(content))
                    messages.Add((role, content));
            }
        }
        if (messages.Count == 0) return;

        var chatCts = ReplaceCts(ref _aiChatCts);
        try
        {
            await _ai.StreamChatAsync(
                _settings.AiLocalPort,
                _settings.AiSystemPrompt,
                messages,
                token => PostUi(new { type = "ai-token", token }),
                stats => PostUi(new { type = "ai-done", stats }),
                chatCts.Token);
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "ai-done", stats = "Geração interrompida." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "ai-error", message = ex.Message });
        }
    }

    // === PHONE HARNESS ENGINE ===
    private async Task HarnessInspectAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Lendo árvore UI (Phone Harness)", async () =>
        {
            var (awake, locked) = await _harness.GetScreenStatusAsync(_adb!, serial);
            var (w, h) = await _harness.GetScreenBoundsAsync(_adb!, serial);
            var currentApp = await _harness.GetCurrentAppAsync(_adb!, serial);
            var nodes = locked ? Array.Empty<HarnessNode>() : await _harness.GetUiTreeAsync(_adb!, serial);
            PostUi(new
            {
                type = "harness-tree",
                awake,
                locked,
                width = w,
                height = h,
                currentApp,
                nodes = nodes.Select(n => new
                {
                    index = n.Index,
                    text = n.Text,
                    desc = n.Desc,
                    id = n.ResourceId,
                    clickable = n.Clickable,
                    x = n.X,
                    y = n.Y,
                    w = n.W,
                    h = n.H
                }).ToArray()
            });
            Log($"Phone Harness: {nodes.Count} elementos lidos em {(string.IsNullOrWhiteSpace(currentApp) ? "tela atual" : currentApp)} ({w}x{h}).");
        });
    }

    private async Task HarnessTapAsync(int x, int y)
    {
        if (!TryGetDevice(out var serial)) return;
        await _harness.TapAsync(_adb!, serial, x, y);
        PostUi(new { type = "toast", message = $"Toque enviado em ({x}, {y})." });
    }

    private async Task HarnessTapTextAsync(string query)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(query)) return;
        await RunBusyAsync($"Tocando em '{query}'", async () =>
        {
            var node = await _harness.TapTextOrUiAsync(_adb!, serial, query);
            Log($"Phone Harness: tap_ui(\"{query}\") → ({node.X}, {node.Y}).");
            PostUi(new { type = "toast", message = $"Tocou em '{node.Label}' ({node.X}, {node.Y})." });
        });
    }

    private async Task HarnessOpenAppAsync(string app)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(app)) return;
        await RunBusyAsync($"Abrindo '{app}'", async () =>
        {
            var pkg = await _harness.OpenAppByNameAsync(_adb!, serial, app);
            Log($"Phone Harness: open_app(\"{app}\") → {pkg}.");
            PostUi(new { type = "toast", message = $"App aberto: {pkg}" });
        });
    }

    private async Task HarnessTypeAsync(string text)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrEmpty(text)) return;
        await _harness.TypeTextAsync(_adb!, serial, text);
        PostUi(new { type = "toast", message = "Texto digitado no campo em foco." });
    }

    private async Task HarnessPressAsync(string key)
    {
        if (!TryGetDevice(out var serial) || string.IsNullOrWhiteSpace(key)) return;
        await _harness.PressKeyAsync(_adb!, serial, key);
    }

    private async Task HarnessScrollAsync(string direction)
    {
        if (!TryGetDevice(out var serial)) return;
        await _harness.ScrollAsync(_adb!, serial, string.IsNullOrWhiteSpace(direction) ? "down" : direction);
    }

    private async Task HarnessSwipeAsync(string direction)
    {
        if (!TryGetDevice(out var serial)) return;
        await _harness.SwipeAsync(_adb!, serial, string.IsNullOrWhiteSpace(direction) ? "up" : direction);
    }

    private async Task HarnessDiscoverMdnsAsync()
    {
        if (_adb is null) return;
        var services = await _harness.DiscoverMdnsAsync(_adb);
        PostUi(new
        {
            type = "harness-mdns",
            services = services.Select(s => new { serial = s.Serial, kind = s.Kind, endpoint = s.Endpoint }).ToArray()
        });
        PostUi(new { type = "toast", message = services.Count > 0 ? $"{services.Count} serviço(s) Android mDNS encontrado(s) na rede!" : "Nenhum telefone com Depuração sem fio (mDNS) encontrado na rede." });
    }

    private async Task HarnessRunAgentAsync(JsonElement msg)
    {
        if (!TryGetDevice(out var serial)) return;
        var goal = WebString(msg, "goal").Trim();
        var endpoint = WebString(msg, "endpoint").Trim();
        if (string.IsNullOrWhiteSpace(endpoint)) endpoint = $"http://127.0.0.1:{_settings.AiLocalPort}";
        var apiKey = WebString(msg, "apiKey").Trim();
        var model = WebString(msg, "model").Trim();
        var maxSteps = WebInt(msg, "maxSteps", 10);

        var harnessCts = ReplaceCts(ref _harnessCts);
        PostUi(new { type = "harness-agent-state", running = true });
        try
        {
            await _harness.RunAutonomousTaskAsync(
                _adb!, serial, goal, endpoint, apiKey, model, maxSteps,
                ev => PostUi(new { type = "harness-step", step = ev.Step, action = ev.Action, detail = ev.Detail, done = ev.IsDone, error = ev.IsError }),
                harnessCts.Token);
            Log($"Phone Harness agente concluiu: {goal}");
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "harness-step", step = 0, action = "stop", detail = "Execução interrompida pelo usuário.", done = true, error = false });
        }
        catch (Exception ex)
        {
            Log("Phone Harness agente falhou: " + ex.Message);
            PostUi(new { type = "harness-step", step = 0, action = "error", detail = ex.Message, done = true, error = true });
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
        finally
        {
            PostUi(new { type = "harness-agent-state", running = false });
        }
    }

    // === FILES, BACKUPS & SYSTEM (Android ADB + iOS AFC) ===
    private async Task ListRemoteFilesAsync(string requestedPath)
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            var iosPath = string.IsNullOrWhiteSpace(requestedPath) || requestedPath.StartsWith("/sdcard", StringComparison.OrdinalIgnoreCase)
                ? "/"
                : requestedPath.Trim();
            await RunBusyAsync("Listando arquivos do iPhone", async () =>
            {
                var list = await _ios.ListFilesAsync(ios.Udid, iosPath);
                var entries = list.Select(e => new { name = e.Name, isDirectory = e.IsDirectory }).ToArray();
                PostUi(new { type = "files", path = iosPath, entries });
                Log($"iPhone AFC: {entries.Length} itens em {iosPath}.");
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        var path = string.IsNullOrWhiteSpace(requestedPath) ? "/sdcard/Download" : requestedPath.Trim();
        if (!IsSafeAndroidPath(path)) { PostUi(new { type = "toast", message = "Informe um caminho Android absoluto válido.", error = true }); return; }
        await RunBusyAsync("Listando arquivos", async () =>
        {
            var result = await _adb!.ShellAsync(serial, $"ls -1p {AdbService.QuoteShell(path)}", TimeSpan.FromSeconds(30));
            if (!result.Success) throw new InvalidOperationException("Não consegui abrir a pasta. Confira o caminho e a autorização do ADB.");
            var entries = result.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line is not "." and not "..")
                .Select(line => new { name = line.TrimEnd('/'), isDirectory = line.EndsWith("/", StringComparison.Ordinal) })
                .Where(entry => entry.name.Length > 0)
                .ToArray();
            PostUi(new { type = "files", path, entries });
            Log($"Listagem pronta: {entries.Length} itens em {path}.");
        });
    }

    private async Task PullSelectedAsync(string path, IReadOnlyList<string> names)
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            if (names.Count == 0) { PostUi(new { type = "toast", message = "Selecione itens válidos para baixar.", error = true }); return; }
            using var iosDlg = new FolderBrowserDialog { Description = "Escolha onde salvar os arquivos do iPhone", UseDescriptionForTitle = true, SelectedPath = _transferFolder };
            if (iosDlg.ShowDialog(this) != DialogResult.OK) return;
            _transferFolder = iosDlg.SelectedPath;
            await RunBusyAsync("Baixando arquivos do iPhone", async () =>
            {
                foreach (var name in names)
                {
                    var remote = (path.TrimEnd('/') == "" ? "" : path.TrimEnd('/')) + "/" + name;
                    var local = Path.Combine(iosDlg.SelectedPath, name);
                    await _ios.PullFileAsync(ios.Udid, remote, local);
                }
                PostUi(new { type = "toast", message = $"{names.Count} arquivo(s) baixado(s) do iPhone." });
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        if (!IsSafeAndroidPath(path) || names.Count == 0 || names.Any(n => string.IsNullOrWhiteSpace(n) || n is "." or ".." || n.Contains('/') || n.Contains('\\')))
        {
            PostUi(new { type = "toast", message = "Selecione itens válidos para baixar.", error = true }); return;
        }
        using var dialog = new FolderBrowserDialog { Description = "Escolha onde salvar os itens selecionados", UseDescriptionForTitle = true, SelectedPath = _transferFolder };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _transferFolder = dialog.SelectedPath;
        await RunBusyAsync("Baixando itens selecionados", async () =>
        {
            foreach (var name in names)
            {
                var remote = path.TrimEnd('/') + "/" + name;
                var result = await _adb!.RunForDeviceAsync(serial, new[] { "pull", remote, dialog.SelectedPath }, TimeSpan.FromHours(2));
                if (!result.Success) throw new InvalidOperationException("Uma transferência ADB falhou.");
            }
            Log($"Download concluído: {names.Count} item(ns).");
            PostUi(new { type = "toast", message = $"{names.Count} item(ns) baixado(s) para o PC." });
        });
    }

    private async Task PushFileToPathAsync(string requestedPath)
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            var iosDir = string.IsNullOrWhiteSpace(requestedPath) || requestedPath.StartsWith("/sdcard", StringComparison.OrdinalIgnoreCase)
                ? "/Downloads"
                : requestedPath.Trim();
            using var iosOpen = new OpenFileDialog { Title = "Escolha o arquivo para enviar ao iPhone" };
            if (iosOpen.ShowDialog(this) != DialogResult.OK) return;
            await RunBusyAsync("Enviando arquivo ao iPhone", async () =>
            {
                var target = iosDir.TrimEnd('/') + "/" + Path.GetFileName(iosOpen.FileName);
                await _ios.PushFileAsync(ios.Udid, iosOpen.FileName, target);
                PostUi(new { type = "toast", message = "Arquivo enviado ao iPhone." });
                await ListRemoteFilesAsync(iosDir);
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        var path = string.IsNullOrWhiteSpace(requestedPath) ? "/sdcard/Download" : requestedPath.Trim();
        if (!IsSafeAndroidPath(path)) return;
        using var dialog = new OpenFileDialog { Title = "Escolha o arquivo a enviar" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await RunBusyAsync("Enviando arquivo", async () =>
        {
            var result = await _adb!.RunForDeviceAsync(serial, new[] { "push", dialog.FileName, path.TrimEnd('/') + "/" }, TimeSpan.FromHours(1));
            if (!result.Success) throw new InvalidOperationException("O envio ADB falhou.");
            Log("Arquivo enviado ao aparelho.");
            await ListRemoteFilesAsync(path);
        });
    }

    private async Task PushFolderToPathAsync(string requestedPath)
    {
        if (!TryGetDevice(out var serial)) return;
        var path = string.IsNullOrWhiteSpace(requestedPath) ? "/sdcard/Download" : requestedPath.Trim();
        if (!IsSafeAndroidPath(path)) return;
        using var dialog = new FolderBrowserDialog { Description = "Escolha a pasta local para enviar ao Android", UseDescriptionForTitle = true, SelectedPath = _transferFolder };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var folderName = Path.GetFileName(dialog.SelectedPath.TrimEnd(Path.DirectorySeparatorChar));
        if (MessageBox.Show(this, $"Enviar a pasta '{folderName}' para {path}?", "Confirmar transferência", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await RunBusyAsync("Enviando pasta", async () =>
        {
            var result = await _adb!.RunForDeviceAsync(serial, new[] { "push", dialog.SelectedPath, path.TrimEnd('/') + "/" }, TimeSpan.FromHours(2));
            if (!result.Success) throw new InvalidOperationException("O envio da pasta falhou.");
            Log("Pasta enviada ao aparelho.");
            await ListRemoteFilesAsync(path);
        });
    }

    private async Task RunBackupAsync(bool automatic)
    {
        if (IsIosActive && _activeIos is not null)
        {
            if (!automatic) await IosBackupAsync();
            return;
        }
        if (_backupRunning || !TryGetDevice(out var serial)) return;
        if (!automatic && _settings.BackupToCloud && string.IsNullOrWhiteSpace(_settings.CloudFolder) && string.IsNullOrWhiteSpace(_settings.RcloneRemote))
        {
            MessageBox.Show(this, "Escolha uma pasta sincronizada ou informe o remote rclone antes de enviar à nuvem.", "Destino cloud", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!automatic)
        {
            var answer = MessageBox.Show(this, "O backup irá copiar os arquivos compartilhados (/sdcard) do aparelho para o PC. Deseja iniciar?", "Confirmar backup", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
        }
        _backupRunning = true;
        PostUi(new { type = "backup-progress", running = true, message = "Preparando backup…" });
        _backupCancellation = new CancellationTokenSource();
        _nextAutoBackupAttempt = DateTime.UtcNow.AddHours(24);
        try
        {
            var result = await BackupService.CreateAsync(_adb!, serial, _settings.BackupRoot,
                _settings.BackupToCloud ? _settings.CloudFolder : "",
                _settings.BackupToCloud ? _settings.RcloneRemote : "",
                Log, _backupCancellation.Token);
            _settings.LastAutoBackupUtc = DateTimeOffset.UtcNow;
            SaveSettings();
            Log($"Backup finalizado: {result.Folder} · {result.FileCount} arquivos · {BackupService.FormatBytes(result.TotalBytes)}.");
            Log(result.CloudResult);
            if (!automatic) PostUi(new { type = "toast", message = $"Backup concluído: {result.FileCount} arquivos ({BackupService.FormatBytes(result.TotalBytes)})." });
        }
        catch (Exception ex) { Log("Backup falhou: " + (ex is OperationCanceledException ? "cancelado." : ex.Message)); _nextAutoBackupAttempt = DateTime.UtcNow.AddMinutes(15); }
        finally
        {
            _backupRunning = false;
            _backupCancellation.Dispose();
            _backupCancellation = null;
            PostUi(new { type = "backup-progress", running = false, message = "Backup finalizado." });
            await LoadBackupHistoryAsync();
        }
    }

    private async Task VerifyLatestBackupAsync()
    {
        var root = Environment.ExpandEnvironmentVariables(_settings.BackupRoot.Trim());
        var latest = BackupService.EnumerateBackupFolders(root).FirstOrDefault();
        if (latest is null) { PostUi(new { type = "toast", message = "Nenhum backup local foi encontrado.", error = true }); return; }
        await RunBusyAsync("Verificando hashes do backup", async () => await BackupService.VerifyAsync(latest, CancellationToken.None, Log));
        await LoadBackupHistoryAsync();
    }

    private async Task LoadBackupHistoryAsync()
    {
        try
        {
            var root = Environment.ExpandEnvironmentVariables(_settings.BackupRoot.Trim());
            var folders = BackupService.EnumerateBackupFolders(root).Take(8).ToArray();
            var history = new List<object>();
            BackupManifest? latestManifest = null;
            string? latestName = null;
            foreach (var folder in folders)
            {
                var manifestPath = Path.Combine(folder, "manifest.json");
                if (!File.Exists(manifestPath)) continue;
                try
                {
                    var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath));
                    if (manifest is null) continue;
                    latestManifest ??= manifest;
                    latestName ??= Path.GetFileName(folder);
                    history.Add(new
                    {
                        name = Path.GetFileName(folder),
                        model = manifest.DeviceModel,
                        createdAt = manifest.CreatedAt,
                        fileCount = manifest.FileCount,
                        size = BackupService.FormatBytes(manifest.TotalBytes),
                        integrity = "Manifesto SHA-256"
                    });
                }
                catch { }
            }
            PostUi(new { type = "history", items = history });
            if (latestManifest is not null && latestName is not null)
                PostUi(new { type = "backup-summary", date = latestManifest.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), fileCount = latestManifest.FileCount, integrity = "Manifesto disponível", folder = latestName });
        }
        catch (Exception ex) { Log("Histórico de backup: " + ex.Message); }
    }

    private async Task InstallApkAsync()
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            using var ipaDlg = new OpenFileDialog { Title = "Escolha um pacote iOS (.ipa)", Filter = "Pacotes iOS (*.ipa)|*.ipa|Todos os arquivos (*.*)|*.*" };
            if (ipaDlg.ShowDialog(this) != DialogResult.OK) return;
            if (MessageBox.Show(this, $"Instalar {Path.GetFileName(ipaDlg.FileName)} no {ios.MarketingModel}?", "Confirmar instalação", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await RunBusyAsync("Instalando .ipa no iPhone", async () =>
            {
                await _ios.InstallIpaAsync(ios.Udid, ipaDlg.FileName);
                PostUi(new { type = "toast", message = "Aplicativo .ipa instalado no iPhone." });
                await LoadPackagesAsync(false);
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        using var dialog = new OpenFileDialog { Title = "Escolha um APK confiável", Filter = "Pacotes Android (*.apk)|*.apk|Todos os arquivos (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, $"Instalar {Path.GetFileName(dialog.FileName)} no aparelho?", "Confirmar instalação", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunBusyAsync("Instalando APK", async () =>
        {
            var result = await _adb!.RunForDeviceAsync(serial, new[] { "install", "-r", dialog.FileName }, TimeSpan.FromMinutes(5), default, Log);
            if (!result.Success) throw new InvalidOperationException(result.Combined);
            Log("Instalação do APK concluída.");
            PostUi(new { type = "toast", message = "APK instalado com sucesso." });
        });
    }

    private async Task CaptureScreenAsync()
    {
        if (IsIosActive && _activeIos is not null)
        {
            await IosScreenshotAsync();
            return;
        }
        if (!TryGetDevice(out var serial)) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DroidDeck");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "screen_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
        await RunBusyAsync("Capturando tela", async () =>
        {
            await ProcessRunner.RunBinaryToFileAsync(_adb!.AdbPath, new[] { "-s", serial, "exec-out", "screencap", "-p" }, file, TimeSpan.FromSeconds(30));
            Log("Captura salva em " + file);
            PostUi(new { type = "toast", message = "Captura salva em Imagens\\DroidDeck." });
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        });
    }

    private async Task ReadLogcatAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Lendo últimos 300 eventos", async () =>
        {
            var result = await _adb!.RunForDeviceAsync(serial, new[] { "logcat", "-d", "-t", "300" }, TimeSpan.FromSeconds(50));
            if (!result.Success) throw new InvalidOperationException(result.Combined);
            PostUi(new { type = "shell", output = result.Output, message = "Logcat atualizado." });
        });
    }

    private async Task ShellActionAsync(string command, string description)
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync(description, async () =>
        {
            var result = await _adb!.ShellAsync(serial, command, TimeSpan.FromSeconds(60));
            if (!result.Success) throw new InvalidOperationException(result.Combined);
            PostUi(new { type = "shell", output = result.Output, message = description + " concluído." });
        });
    }

    private async Task RunShellAsync(string rawCommand)
    {
        if (!TryGetDevice(out var serial)) return;
        var command = rawCommand.Trim();
        if (command.Length == 0) { PostUi(new { type = "toast", message = "Informe um comando primeiro.", error = true }); return; }
        if (MessageBox.Show(this, $"Executar este comando diretamente no Android?\n\n{command}", "Confirmar comando ADB", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        await RunBusyAsync("Executando ADB shell", async () =>
        {
            var result = await _adb!.ShellAsync(serial, command, TimeSpan.FromMinutes(2));
            PostUi(new { type = "shell", output = result.Combined, message = result.Success ? "Comando concluído." : "Comando retornou erro.", error = !result.Success });
        });
    }

    private async Task RebootAsync()
    {
        if (IsIosActive && _activeIos is not null)
        {
            await IosRebootAsync();
            return;
        }
        if (!TryGetDevice(out var serial)) return;
        if (MessageBox.Show(this, "Reiniciar o aparelho Android agora?", "Confirmar reinicialização", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunBusyAsync("Reiniciando aparelho", async () =>
        {
            var result = await _adb!.RunForDeviceAsync(serial, new[] { "reboot" }, TimeSpan.FromSeconds(20));
            Log(result.Success ? "Reinicialização enviada." : result.Combined);
        });
    }

    private async Task RecoverAsync(bool force)
    {
        if (_adb is null || _recovering) return;
        _recovering = true;
        _lastRecovery = DateTime.Now;
        try
        {
            if (force) Log("Solicitando reconexão dos transports ADB…");
            await _adb.RunAsync(new[] { "reconnect", "offline" }, TimeSpan.FromSeconds(12));
            await _adb.RunAsync(new[] { "reconnect", "device" }, TimeSpan.FromSeconds(12));
        }
        catch (Exception ex) { Log("Reconexão: " + ex.Message); }
        finally { _recovering = false; }
    }

    // === UI SYNC HELPERS ===
    private void PostUi(object message) => PostUiJson(JsonSerializer.Serialize(message));

    private void PostUiJson(string json)
    {
        if (IsDisposed || _webView.IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => PostUiJson(json)); } catch { } return; }
        try
        {
            if (_webView.CoreWebView2 is { } core) core.PostWebMessageAsJson(json);
        }
        catch { }
    }

    private void SendStatusToUi(bool force = false)
    {
        if (IsDisposed || _webView.IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => SendStatusToUi(force)); } catch { } return; }
        var hasAndroid = !string.IsNullOrWhiteSpace(_activeSerial);
        var hasIos = _activeIos is not null;
        var useIos = hasIos && (!hasAndroid || _settings.PreferredSerial == _activeIos!.Udid);
        var connected = hasAndroid || hasIos;

        var combinedDevices = _devices
            .Select(d => new { serial = d.Serial, state = d.State, transport = d.Transport, platform = "android" })
            .Concat(_iosDevices.Select(i => new { serial = i.Udid, state = i.Mode, transport = "USB · iOS", platform = "ios" }))
            .ToArray();

        object payload;
        if (useIos && _activeIos is { } ios)
        {
            payload = new
            {
                type = "status",
                connected = true,
                platform = "ios",
                iosMode = ios.Mode,
                iosVersion = ios.IosVersion,
                iosBuild = ios.BuildVersion,
                iosPaired = ios.Paired,
                iosDevMode = ios.DeveloperModeEnabled,
                iosEcid = ios.Ecid,
                iosDeviceName = ios.ProductName,
                iosModelNumber = string.IsNullOrWhiteSpace(ios.ModelNumber) ? "" : $"{ios.ModelNumber}{ios.RegionInfo}",
                iosSerialNumber = ios.SerialNumber,
                iosActivation = ios.ActivationState,
                iosHardwareModel = ios.HardwareModel,
                iosWifiAddress = ios.WifiAddress,
                iosDiskNominal = ios.DiskNominal,
                iosBatteryCharging = ios.BatteryCharging,
                iosCanFlashIpsw = _ios.CanFlashIpsw,
                iosToolsFound = _ios.IsSupported,
                state = ios.Mode == "Normal" ? (ios.Paired ? "Conectado · iOS" : "Aguardando Confiar") : $"Modo {ios.Mode}",
                serial = ios.Udid,
                transport = "USB",
                displayName = ios.MarketingModel,
                manufacturer = "Apple",
                model = ios.ProductType,
                modelId = ios.ProductType,
                android = "",
                sdk = "",
                abi = "",
                battery = ios.BatteryLevel,
                temp = ios.BatteryCharging ? "Carregando" : "",
                ram = string.IsNullOrWhiteSpace(ios.HardwareModel) ? "—" : $"{ios.HardwareModel} · {ios.DiskNominal}",
                storage = ios.StorageSummary,
                ipAddress = string.IsNullOrWhiteSpace(ios.WifiAddress) ? GetLocalLanIp() : ios.WifiAddress,
                localPcIp = GetLocalLanIp(),
                mirrorRunning = false,
                mirrorEmbedded = false,
                mirrorRecording = false,
                scrcpyKeyboardFocused = false,
                keyboardCapturing = false,
                keyboardModeLabel = "Indisponível no iOS (restrição Apple)",
                autoPhoneKeyboard = _settings.AutoPhoneKeyboard,
                devices = combinedDevices
            };
        }
        else
        {
            payload = new
            {
                type = "status",
                connected = hasAndroid,
                platform = hasAndroid ? "android" : "none",
                iosMode = "",
                iosVersion = "",
                iosBuild = "",
                iosPaired = false,
                iosDevMode = false,
                iosEcid = "",
                iosCanFlashIpsw = _ios.CanFlashIpsw,
                iosToolsFound = _ios.IsSupported,
                state = hasAndroid ? "Conectado" : "Aguardando conexão",
                serial = _activeSerial ?? "",
                transport = _telemetry?.Transport ?? (hasAndroid && _activeSerial!.Contains(':') ? "Wi-Fi" : "USB"),
                displayName = _telemetry?.DisplayName ?? "Dispositivo Android",
                manufacturer = _telemetry?.Manufacturer ?? "",
                model = _telemetry?.Model ?? "",
                modelId = _telemetry?.Model ?? "",
                android = _telemetry?.AndroidVersion ?? "",
                sdk = _telemetry?.SdkInt ?? "",
                abi = _telemetry?.CpuAbi ?? "",
                battery = _telemetry?.BatteryLevel ?? "",
                temp = _telemetry?.BatteryTempC ?? "",
                ram = _telemetry?.RamSummary ?? "",
                storage = _telemetry?.StorageSummary ?? "",
                ipAddress = _telemetry?.IpAddress ?? "",
                localPcIp = GetLocalLanIp(),
                mirrorRunning = _scrcpyHost.IsRunning,
                mirrorEmbedded = _scrcpyHost.Visible && _scrcpyHost.IsRunning,
                mirrorRecording = _scrcpyHost.IsRecording,
                scrcpyKeyboardFocused = _scrcpyHost.IsKeyboardFocused,
                keyboardCapturing = _keyboardBridge?.IsCapturing ?? false,
                keyboardModeLabel = _keyboardBridge?.ModeLabel ?? "Pronto",
                autoPhoneKeyboard = _settings.AutoPhoneKeyboard,
                devices = combinedDevices
            };
        }

        if (_webView.CoreWebView2 is null) return;
        var json = JsonSerializer.Serialize(payload);
        if (!force && json == _lastStatusJson) return;
        _lastStatusJson = json;
        PostUiJson(json);
    }

    private void SendSettingsToUi()
    {
        PostUi(new
        {
            type = "settings",
            backupRoot = _settings.BackupRoot,
            cloudFolder = _settings.CloudFolder,
            rcloneRemote = _settings.RcloneRemote,
            backupToCloud = _settings.BackupToCloud,
            backUpSharedStorage = _settings.BackUpSharedStorage,
            autoReconnect = _settings.AutoReconnect,
            persistentWatchdog = _settings.PersistentWatchdog,
            litePerformanceMode = _settings.LitePerformanceMode,
            autoCheckUpdates = _settings.AutoCheckUpdates,
            updateFeedUrl = _settings.UpdateFeedUrl,
            autoMirror = _settings.AutoMirror,
            startWithWindows = _settings.StartWithWindows,
            keepPcAwake = _settings.KeepPcAwake,
            lastBackup = _settings.LastAutoBackupUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "",
            mirrorEmbedded = _settings.MirrorEmbedded,
            mirrorMaxSize = _settings.MirrorMaxSize,
            mirrorBitRate = _settings.MirrorBitRate,
            mirrorMaxFps = _settings.MirrorMaxFps,
            mirrorAudio = _settings.MirrorAudio,
            mirrorTurnScreenOff = _settings.MirrorTurnScreenOff,
            mirrorKeyboardMode = _settings.MirrorKeyboardMode,
            autoPhoneKeyboard = _settings.AutoPhoneKeyboard,
            guidedCoachEnabled = _settings.GuidedCoachEnabled,
            defaultDnsPreset = _settings.DefaultDnsPreset,
            uiProMode = _settings.UiProMode,
            onboardingCompleted = _settings.OnboardingCompleted,
            userDisplayName = _settings.UserDisplayName,
            userEmail = _settings.UserEmail,
            workshopName = _settings.WorkshopName,
            googleAccountLabel = _settings.GoogleAccountLabel,
            gitHubAccount = _settings.GitHubAccount,
            tooltipsEnabled = _settings.TooltipsEnabled,
            uiDensity = _settings.UiDensity,
            confirmDestructive = _settings.ConfirmDestructive,
            activeProfilePreset = _settings.ActiveProfilePreset
        });
    }

    private async Task RunBusyAsync(string title, Func<Task> operation)
    {
        UseWaitCursor = true;
        Log(title + "…");
        try { await operation(); }
        catch (Exception ex)
        {
            Log(title + " falhou: " + ex.Message);
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
        finally { UseWaitCursor = false; }
    }

    private bool TryGetDevice(out string serial)
    {
        serial = _activeSerial ?? "";
        if (_adb is null) { PostUi(new { type = "toast", message = "ADB não encontrado; confira o Android Platform Tools.", error = true }); return false; }
        if (serial.Length == 0) { PostUi(new { type = "toast", message = "Conecte um Android ou iPhone autorizado por USB ou Wi-Fi.", error = true }); return false; }
        return true;
    }

    private string? ChooseWebFolder(string current)
    {
        var selected = Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        using var dialog = new FolderBrowserDialog { Description = "Escolha uma pasta", UseDescriptionForTitle = true, SelectedPath = selected };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private static bool IsSafeAndroidPath(string path)
        => path.StartsWith("/", StringComparison.Ordinal) && !path.Contains('\0') && !path.Split('/').Any(part => part is "." or "..");

    private static string WebString(JsonElement message, string name)
        => message.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool WebBool(JsonElement message, string name)
        => message.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int WebInt(JsonElement message, string name, int fallback)
    {
        if (!message.TryGetProperty(name, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
        return fallback;
    }

    private static string[] WebStringArray(JsonElement message, string name)
        => message.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToArray()
            : [];

    private void Log(string message)
    {
        LocalLog.Write(message);
        if (IsDisposed) return;
        PostUi(new { type = "log", message, time = DateTime.Now.ToString("HH:mm:ss") });
        if (_backupRunning)
        {
            var match = Regex.Match(message, @"(?<!\d)(\d{1,3})%");
            var percent = match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : (int?)null;
            PostUi(new { type = "backup-progress", running = true, message, percent });
        }
    }

    private void SaveSettings()
    {
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) { Log("Preferências: " + ex.Message); }
    }

    private void SetStartup(bool enabled)
    {
        const string runPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(runPath, true);
            if (key is null) return;
            key.DeleteValue("S20DeviceHub", false);
            if (enabled)
            {
                key.SetValue("DroidDeck", $"\"{Application.ExecutablePath}\" --minimized");
                Log("Inicialização automática no login habilitada.");
            }
            else
            {
                key.DeleteValue("DroidDeck", false);
                Log("Inicialização automática desabilitada.");
            }
        }
        catch (Exception ex) { Log("Inicialização: " + ex.Message); }
    }

    private static string ResolveMcpExePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "DroidDeck.Mcp.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DroidDeck", "DroidDeck.Mcp.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DroidDeck.Mcp.exe")
        };
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    private void SendMcpInfoToUi()
    {
        var mcpPath = ResolveMcpExePath();
        var exists = File.Exists(mcpPath);
        var escaped = mcpPath.Replace("\\", "\\\\");
        var jsonSnippet = "{\n  \"mcpServers\": {\n    \"droiddeck\": {\n      \"command\": \"" + escaped + "\"\n    }\n  }\n}";
        var claudeCmd = $"claude mcp add droiddeck -- \"{mcpPath}\"";
        var codexToml = $"[mcp_servers.droiddeck]\ncommand = \"{escaped}\"";

        PostUi(new
        {
            type = "mcp-info",
            bridgeActive = _mcpBridge?.IsRunning ?? false,
            pipeName = McpBridgeServer.PipeName,
            exePath = mcpPath,
            exeFound = exists,
            localPcIp = GetLocalLanIp(),
            jsonSnippet,
            claudeCmd,
            codexToml
        });
    }

    private static string GetLocalLanIp()
    {
        lock (LanIpGate)
        {
            var now = Environment.TickCount64;
            if (_cachedLanIpTick > 0 && now - _cachedLanIpTick < 60_000)
                return _cachedLanIp;

            var resolved = "127.0.0.1";
            try
            {
                string? fallback = null;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(g.Address));
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        {
                            var ip = ua.Address.ToString();
                            if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                            if (hasGateway) { resolved = ip; goto Done; }
                            fallback ??= ip;
                        }
                    }
                }
                if (fallback is not null) resolved = fallback;
            }
            catch { }
        Done:
            _cachedLanIp = resolved;
            _cachedLanIpTick = now;
            return resolved;
        }
    }

    private async Task ApplyDefaultDnsAsync(string preset)
    {
        var normalized = (preset ?? "auto").Trim().ToLowerInvariant();
        _settings.DefaultDnsPreset = normalized;
        SaveSettings();
        SendSettingsToUi();

        if (!TryGetDevice(out var serial))
        {
            PostUi(new { type = "toast", message = "DNS padrão salvo nas preferências (conecte um Android para aplicar no aparelho)." });
            return;
        }

        await RunBusyAsync("Aplicando DNS padrão no Android", async () =>
        {
            var host = normalized switch
            {
                "cloudflare" => "1dot1dot1dot1.cloudflare-dns.com",
                "google" => "dns.google",
                "quad9" => "dns.quad9.net",
                _ => ""
            };
            if (string.IsNullOrEmpty(host))
            {
                await _adb!.ShellAsync(serial, "settings put global private_dns_mode opportunistic", TimeSpan.FromSeconds(10));
                Log("DNS padrão restaurado para Automático (oportunista).");
                PostUi(new { type = "toast", message = "DNS padrão do celular ajustado para Automático." });
            }
            else
            {
                await _adb!.ShellAsync(serial, $"settings put global private_dns_mode hostname && settings put global private_dns_specifier {AdbService.QuoteShell(host)}", TimeSpan.FromSeconds(10));
                Log($"DNS privado padrão configurado para {host}.");
                PostUi(new { type = "toast", message = $"DNS padrão aplicado: {host}" });
            }
        });
    }

    private async Task TestMcpHandshakeAsync()
    {
        var mcpPath = ResolveMcpExePath();
        if (!File.Exists(mcpPath))
        {
            PostUi(new { type = "mcp-handshake-result", ok = false, summary = $"Binário não encontrado em {mcpPath}" });
            return;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var payload = string.Join("\n", new[]
            {
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-03-26\",\"capabilities\":{},\"clientInfo\":{\"name\":\"droiddeck-ui\",\"version\":\"2.8.0\"}}}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}",
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}",
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"droiddeck_app_control\",\"arguments\":{\"action\":\"status\"}}}"
            });

            var start = new ProcessStartInfo(mcpPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            using var proc = Process.Start(start) ?? throw new InvalidOperationException("Falha ao iniciar DroidDeck.Mcp.exe.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            string output;
            try
            {
                await proc.StandardInput.WriteLineAsync(payload);
                proc.StandardInput.Close();
                var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
                var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
                await proc.WaitForExitAsync(cts.Token);
                output = await outTask;
                _ = await errTask;
            }
            catch
            {
                try { proc.Kill(true); } catch { }
                throw;
            }
            sw.Stop();

            var lines = output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            var toolCount = 0;
            var protocol = "";
            var bridgeOk = false;
            foreach (var ln in lines)
            {
                using var doc = JsonDocument.Parse(ln);
                var root = doc.RootElement;
                var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt32() : 0;
                if (id == 1 && root.TryGetProperty("result", out var r1) && r1.TryGetProperty("protocolVersion", out var pv))
                    protocol = pv.GetString() ?? "";
                else if (id == 3 && root.TryGetProperty("result", out var r3) && r3.TryGetProperty("tools", out var tl))
                    toolCount = tl.GetArrayLength();
                else if (id == 4 && root.TryGetProperty("result", out var r4) && r4.TryGetProperty("isError", out var errEl))
                    bridgeOk = !errEl.GetBoolean();
            }

            var ok = !string.IsNullOrEmpty(protocol) && toolCount >= 15 && bridgeOk;
            var summary = ok
                ? $"Handshake OK ({sw.ElapsedMilliseconds} ms) · protocolo {protocol} · {toolCount} ferramentas · IP {GetLocalLanIp()}"
                : $"Handshake incompleto ({sw.ElapsedMilliseconds} ms) · respostas: {lines.Length}";
            Log("Diagnóstico MCP: " + summary);
            PostUi(new { type = "mcp-handshake-result", ok, summary });
            PostUi(new { type = "toast", message = summary, error = !ok });
        }
        catch (Exception ex)
        {
            sw.Stop();
            PostUi(new { type = "mcp-handshake-result", ok = false, summary = ex.Message });
            PostUi(new { type = "toast", message = "Falha no handshake MCP: " + ex.Message, error = true });
        }
    }

    // === iPHONE / iOS HANDLERS ===
    private bool TryGetIos(out IosDeviceSummary ios)
    {
        ios = _activeIos!;
        if (_activeIos is null)
        {
            PostUi(new { type = "toast", message = "Conecte um iPhone via USB (Normal, Recovery ou DFU).", error = true });
            return false;
        }
        return true;
    }

    private bool TryGetNormalIos(out IosDeviceSummary ios, string actionLabel)
    {
        if (!TryGetIos(out ios)) return false;
        if (!string.Equals(ios.Mode, "Normal", StringComparison.OrdinalIgnoreCase))
        {
            PostUi(new { type = "toast", message = $"{actionLabel} exige o iPhone em Modo Normal (atual: {ios.Mode}).", error = true });
            return false;
        }
        return true;
    }

    private async Task IosPairAsync()
    {
        if (!TryGetNormalIos(out var ios, "Autorizar iPhone")) return;
        await RunBusyAsync("Autorizando iPhone (Confiar)", async () =>
        {
            var msg = await _ios.PairAsync(ios.Udid);
            Log("iOS Pair: " + msg);
            PostUi(new { type = "toast", message = msg });
            await WatchAsync(true);
        });
    }

    private async Task IosEnableDevModeAsync()
    {
        if (!TryGetNormalIos(out var ios, "Modo de Desenvolvedor")) return;
        string? dmg = null;
        if (_ios.IosGoCliPath is null)
        {
            using var dialog = new OpenFileDialog { Title = "Selecionar DeveloperDiskImage.dmg (opcional)", Filter = "Disk Image (*.dmg)|*.dmg|Todos (*.*)|*.*" };
            if (dialog.ShowDialog(this) == DialogResult.OK) dmg = dialog.FileName;
        }
        await RunBusyAsync("Configurando Modo de Desenvolvedor iOS", async () =>
        {
            var msg = await _ios.EnableDeveloperModeAsync(ios.Udid, dmg);
            Log("iOS DevMode: " + msg);
            PostUi(new { type = "toast", message = msg });
            await WatchAsync(true);
        });
    }

    private async Task IosFlashIpswAsync(bool eraseData)
    {
        if (!TryGetIos(out var ios)) return;
        using var dialog = new OpenFileDialog { Title = eraseData ? "Selecionar IPSW para restaurar iPhone" : "Selecionar IPSW para atualizar iPhone", Filter = "Firmware Apple (*.ipsw)|*.ipsw" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        if (MessageBox.Show(this,
            eraseData
                ? $"Restaurar {ios.MarketingModel} do zero com '{Path.GetFileName(dialog.FileName)}'?\n\nATENÇÃO: Isso apaga todos os dados do iPhone."
                : $"Atualizar {ios.MarketingModel} usando '{Path.GetFileName(dialog.FileName)}' (mantendo seus dados)?",
            eraseData ? "Confirmar restauração IPSW" : "Confirmar atualização IPSW",
            MessageBoxButtons.YesNo,
            eraseData ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        await RunBusyAsync(eraseData ? "Restaurando iPhone via IPSW" : "Atualizando iPhone via IPSW", async () =>
        {
            _ipswFlashing = true;
            PostUi(new { type = "ios-ipsw-progress", running = true, message = "Iniciando idevicerestore…" });
            try
            {
                await _ios.FlashIpswAsync(ios.Udid, dialog.FileName, eraseData, line =>
                {
                    Log("IPSW: " + line);
                    PostUi(new { type = "ios-ipsw-progress", running = true, message = line });
                });
                PostUi(new { type = "ios-ipsw-progress", running = false, message = "Operação IPSW concluída com sucesso." });
                PostUi(new { type = "toast", message = "iPhone atualizado/restaurado via IPSW com sucesso." });
            }
            catch
            {
                PostUi(new { type = "ios-ipsw-progress", running = false, message = "Operação IPSW interrompida." });
                throw;
            }
            finally
            {
                _ipswFlashing = false;
            }
            await WatchAsync(true);
        });
    }

    private async Task IosEnterRecoveryAsync()
    {
        if (!TryGetNormalIos(out var ios, "Entrar em Modo Recovery")) return;
        if (MessageBox.Show(this, $"Colocar {ios.MarketingModel} no Modo Recovery (iTunes)?", "Confirmar Modo Recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunBusyAsync("Entrando em Modo Recovery (iTunes)", async () =>
        {
            await _ios.EnterRecoveryAsync(ios.Udid);
            PostUi(new { type = "toast", message = "Comando de Modo Recovery enviado." });
            await Task.Delay(2500);
            await WatchAsync(true);
        });
    }

    private async Task IosExitRecoveryAsync()
    {
        if (!TryGetIos(out _)) return;
        await RunBusyAsync("Saindo do Modo Recovery", async () =>
        {
            await _ios.ExitRecoveryAsync();
            PostUi(new { type = "toast", message = "iPhone reiniciando para o modo normal." });
            await Task.Delay(2500);
            await WatchAsync(true);
        });
    }

    private async Task IosBackupAsync()
    {
        if (!TryGetNormalIos(out var ios, "Backup local do iPhone")) return;
        if (_backupRunning) { PostUi(new { type = "toast", message = "Já existe um backup em andamento." }); return; }
        var backupRoot = Environment.ExpandEnvironmentVariables(_settings.BackupRoot);
        var safeName = Regex.Replace(ios.MarketingModel, @"[^a-zA-Z0-9_-]+", "_");
        var target = Path.Combine(backupRoot, $"iPhone_{safeName}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}");
        _backupRunning = true;
        _backupCancellation = new CancellationTokenSource();
        SendStatusToUi();
        PostUi(new { type = "backup-progress", running = true, message = $"Iniciando backup local de {ios.MarketingModel}…" });
        try
        {
            await _ios.RunBackupAsync(ios.Udid, target, line =>
            {
                Log("Backup iOS: " + line);
                PostUi(new { type = "backup-progress", running = true, message = line });
            }, _backupCancellation.Token);

            var files = Directory.Exists(target) ? Directory.GetFiles(target, "*", SearchOption.AllDirectories) : Array.Empty<string>();
            var manifest = new
            {
                model = $"{ios.MarketingModel} ({ios.ProductType})",
                createdAt = DateTimeOffset.UtcNow,
                fileCount = files.Length,
                totalBytes = files.Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } }),
                platform = "ios"
            };
            await File.WriteAllTextAsync(Path.Combine(target, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            PostUi(new { type = "backup-progress", running = false, message = $"Backup do iPhone concluído ({files.Length} arquivos)." });
            PostUi(new { type = "toast", message = $"Backup do iPhone salvo em {target}." });
            await LoadBackupHistoryAsync();
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "backup-progress", running = false, message = "Backup do iPhone cancelado." });
            PostUi(new { type = "toast", message = "Backup do iPhone cancelado." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "backup-progress", running = false, message = "Falha no backup do iPhone: " + ex.Message });
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
        finally
        {
            _backupRunning = false;
            _backupCancellation?.Dispose();
            _backupCancellation = null;
            SendStatusToUi();
        }
    }

    private async Task IosScreenshotAsync()
    {
        if (!TryGetNormalIos(out var ios, "Captura de tela")) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DroidDeck");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"iphone-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
        await RunBusyAsync("Capturando tela do iPhone", async () =>
        {
            await _ios.CaptureScreenshotAsync(ios.Udid, path);
            PostUi(new { type = "toast", message = "Captura do iPhone salva em " + path });
        });
    }

    private async Task IosRebootAsync()
    {
        if (!TryGetNormalIos(out var ios, "Reiniciar iPhone")) return;
        if (MessageBox.Show(this, $"Reiniciar {ios.MarketingModel} agora?", "Confirmar reinicialização", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await RunBusyAsync("Reiniciando iPhone", async () =>
        {
            await _ios.RebootAsync(ios.Udid);
            PostUi(new { type = "toast", message = "Reinicialização enviada ao iPhone." });
        });
    }

    private void CopyMcpSnippet(string kind)
    {
        var mcpPath = ResolveMcpExePath();
        var escaped = mcpPath.Replace("\\", "\\\\");
        var (text, label) = kind switch
        {
            "claude" => ($"claude mcp add droiddeck -- \"{mcpPath}\"", "Comando Claude Code"),
            "codex" => ($"[mcp_servers.droiddeck]\ncommand = \"{escaped}\"", "Bloco Codex CLI (TOML)"),
            "path" => (mcpPath, "Caminho do DroidDeck.Mcp.exe"),
            _ => ("{\n  \"mcpServers\": {\n    \"droiddeck\": {\n      \"command\": \"" + escaped + "\"\n    }\n  }\n}", "JSON MCP (Gemini CLI / Cursor / Antigravity)")
        };

        try
        {
            Clipboard.SetText(text);
            PostUi(new { type = "toast", message = $"{label} copiado para a área de transferência." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "toast", message = "Não consegui copiar: " + ex.Message, error = true });
        }
    }

    private Task<object?> HandleMcpBridgeAsync(string command, JsonElement args)
    {
        var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (IsDisposed) { tcs.SetResult(null); return tcs.Task; }

        BeginInvoke(new Action(async () =>
        {
            try
            {
                object? res = command switch
                {
                    "status" => new
                    {
                        appVersion = "2.9.0",
                        localPcIp = GetLocalLanIp(),
                        platform = _activeIos is not null && string.IsNullOrWhiteSpace(_activeSerial) ? "ios" : (string.IsNullOrWhiteSpace(_activeSerial) ? "none" : "android"),
                        activeSerial = _activeSerial ?? _activeIos?.Udid,
                        connected = _telemetry is not null || _activeIos is not null,
                        deviceName = _telemetry?.DisplayName ?? _activeIos?.MarketingModel,
                        modelId = _telemetry?.Model ?? _activeIos?.ProductType,
                        osVersion = _telemetry is not null ? $"Android {_telemetry.AndroidVersion}" : (_activeIos is not null ? $"iOS {_activeIos.IosVersion} ({_activeIos.Mode})" : ""),
                        mirrorRunning = _scrcpyHost.IsRunning,
                        mirrorRecording = _scrcpyHost.IsRecording,
                        keyboardCapturing = _keyboardBridge?.IsCapturing ?? false,
                        backupRunning = _backupRunning,
                        transferFolder = _transferFolder,
                        backupRoot = _settings.BackupRoot,
                        proMode = _settings.UiProMode
                    },
                    "log" => InvokeMcpLog(WebString(args, "message")),
                    "notify" => InvokeMcpNotify(WebString(args, "message"), WebBool(args, "error")),
                    "navigate" => InvokeMcpNavigate(WebString(args, "page")),
                    "open_files_path" => await InvokeMcpOpenFilesAsync(WebString(args, "path")),
                    "mirror_start" => await InvokeMcpMirrorStartAsync(!args.TryGetProperty("embedded", out var emb) || emb.ValueKind != JsonValueKind.False),
                    "mirror_stop" => InvokeMcpMirrorStop(),
                    "mirror_preview" => InvokeMcpMirrorPreview(WebBool(args, "visible")),
                    "backup_now" => InvokeMcpBackupStart(),
                    _ => throw new InvalidOperationException($"Comando de ponte desconhecido: {command}")
                };
                tcs.TrySetResult(res);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }));
        return tcs.Task;
    }

    private object InvokeMcpLog(string message)
    {
        if (!string.IsNullOrWhiteSpace(message)) Log(message);
        return new { logged = true };
    }

    private object InvokeMcpNotify(string message, bool error)
    {
        if (!string.IsNullOrWhiteSpace(message))
            PostUi(new { type = "toast", message, error });
        return new { notified = true };
    }

    private object InvokeMcpNavigate(string page)
    {
        RestoreFromTray();
        PostUi(new { type = "navigate", page = string.IsNullOrWhiteSpace(page) ? "overview" : page });
        return new { navigated = page };
    }

    private async Task<object> InvokeMcpOpenFilesAsync(string path)
    {
        RestoreFromTray();
        PostUi(new { type = "navigate", page = "files" });
        await ListRemoteFilesAsync(string.IsNullOrWhiteSpace(path) ? "/sdcard/Download" : path);
        return new { opened = path };
    }

    private async Task<object> InvokeMcpMirrorStartAsync(bool embedded)
    {
        RestoreFromTray();
        await StartMirrorAsync(manual: true, embedded: embedded);
        return new { mirrorRunning = _scrcpyHost.IsRunning, embedded };
    }

    private object InvokeMcpMirrorStop()
    {
        StopMirror(hidePanel: true);
        return new { mirrorRunning = false };
    }

    private object InvokeMcpMirrorPreview(bool visible)
    {
        _scrcpyHost.Visible = visible;
        _splitter.Visible = visible;
        return new { visible };
    }

    private object InvokeMcpBackupStart()
    {
        if (!_backupRunning) _ = RunBackupAsync(false);
        return new { backupStarted = true };
    }

    private async Task LoadIpswCatalogAsync(string requestedId)
    {
        var id = string.IsNullOrWhiteSpace(requestedId)
            ? (_activeIos?.ProductType is { Length: > 0 } pt && pt.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase) ? pt : "iPhone13,2")
            : requestedId.Trim();

        var models = IpswService.GetAllIphoneModels()
            .Select(m => new { id = m.Identifier, name = m.Name })
            .ToArray();

        try
        {
            PostUi(new { type = "ipsw-catalog-loading", identifier = id, models });
            var firmwares = await _ipsw.GetFirmwaresForDeviceAsync(id);
            foreach (var f in firmwares)
            {
                if (!string.IsNullOrWhiteSpace(f.Url) && !string.IsNullOrWhiteSpace(f.Sha1Sum))
                    _ipswSha1ByUrl[f.Url] = f.Sha1Sum;
            }
            PostUi(new
            {
                type = "ipsw-catalog",
                identifier = id,
                models,
                downloadDir = _ipsw.DownloadDirectory,
                firmwares = firmwares.Select(f => new
                {
                    identifier = f.Identifier,
                    version = f.Version,
                    buildId = f.BuildId,
                    size = f.SizeLabel,
                    url = f.Url,
                    signed = f.Signed,
                    releaseDate = f.ReleaseDate,
                    downloaded = f.DownloadedLocally,
                    localPath = f.LocalPath
                }).ToArray()
            });
            Log($"IPSW.me: {firmwares.Count} versões carregadas para {id} ({firmwares.Count(f => f.Signed)} assinadas pela Apple).");
        }
        catch (Exception ex)
        {
            PostUi(new { type = "ipsw-catalog-error", identifier = id, models, message = ex.Message });
            PostUi(new { type = "toast", message = "Falha ao consultar IPSW.me: " + ex.Message, error = true });
        }
    }

    private async Task DownloadIpswAsync(string url, bool flashAfter, bool eraseData)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (flashAfter && !TryGetIos(out _)) return;

        if (flashAfter)
        {
            var msg = eraseData
                ? "Baixar (se necessário) e RESTAURAR o iPhone apagando todos os dados usando este firmware oficial Apple?"
                : "Baixar (se necessário) e ATUALIZAR o iPhone mantendo seus dados usando este firmware oficial Apple?";
            if (MessageBox.Show(this, msg, "Confirmar Smart Flash IPSW", MessageBoxButtons.YesNo, eraseData ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
        }

        var ipswCts = ReplaceCts(ref _ipswDownloadCts);
        _ipswSha1ByUrl.TryGetValue(url, out var expectedSha1);
        try
        {
            PostUi(new { type = "ipsw-download-progress", active = true, message = "Conectando ao servidor oficial Apple (ipsw.me)…", percent = (int?)null });
            var localFile = await _ipsw.DownloadFirmwareAsync(url, (text, pct) =>
            {
                PostUi(new { type = "ipsw-download-progress", active = true, message = text, percent = pct });
            }, ipswCts.Token, expectedSha1);

            PostUi(new { type = "ipsw-download-progress", active = false, message = $"Firmware pronto em {localFile}", percent = 100 });
            Log("IPSW baixado: " + localFile);
            PostUi(new { type = "toast", message = $"IPSW baixado: {Path.GetFileName(localFile)}" });

            if (flashAfter && _activeIos is { } ios)
            {
                await RunBusyAsync(eraseData ? "Restaurando iPhone via IPSW" : "Atualizando iPhone via IPSW", async () =>
                {
                    _ipswFlashing = true;
                    PostUi(new { type = "ios-ipsw-progress", running = true, message = "Executando idevicerestore com firmware oficial…" });
                    try
                    {
                        await _ios.FlashIpswAsync(ios.Udid, localFile, eraseData, line =>
                        {
                            Log("IPSW: " + line);
                            PostUi(new { type = "ios-ipsw-progress", running = true, message = line });
                        });
                        PostUi(new { type = "ios-ipsw-progress", running = false, message = "Atualização/Restauração IPSW concluída com sucesso." });
                        PostUi(new { type = "toast", message = "iPhone atualizado com sucesso via IPSW oficial." });
                    }
                    finally
                    {
                        _ipswFlashing = false;
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "ipsw-download-progress", active = false, message = "Download cancelado.", percent = 0 });
            PostUi(new { type = "toast", message = "Download de IPSW cancelado." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "ipsw-download-progress", active = false, message = "Erro: " + ex.Message, percent = 0 });
            PostUi(new { type = "toast", message = "Falha no IPSW: " + ex.Message, error = true });
        }
    }

    private async Task SendStoreAccountStatusAsync()
    {
        var ipatool = _ios.IpaToolPath;
        var appleEmail = "";
        if (ipatool is not null)
        {
            try
            {
                var info = await ProcessRunner.RunAsync(ipatool, new[] { "auth", "info", "--format", "json" }, TimeSpan.FromSeconds(8));
                if (info.Success && info.Output.Contains("email", StringComparison.OrdinalIgnoreCase))
                {
                    using var doc = JsonDocument.Parse(info.Output);
                    if (doc.RootElement.TryGetProperty("email", out var em)) appleEmail = em.GetString() ?? "";
                }
            }
            catch { }
        }
        PostUi(new
        {
            type = "store-status",
            ipatoolInstalled = ipatool is not null,
            appleEmail,
            platform = IsIosActive ? "ios" : (!string.IsNullOrWhiteSpace(_activeSerial) ? "android" : "none")
        });
    }

    private async Task OpenAppleAccountLoginAsync()
    {
        if (_ios.IpaToolPath is not null)
        {
            // Launch official interactive ipatool login console (2FA safe; password never touches DroidDeck)
            using var _ = Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{_ios.IpaToolPath}\" auth login && echo. && echo Conta Apple vinculada! Pode fechar esta janela e clicar em Atualizar no DroidDeck.\"")
            {
                UseShellExecute = true
            });
            PostUi(new { type = "toast", message = "Janela segura de login Apple ID (2FA) aberta. Após entrar, clique em Atualizar status." });
            return;
        }

        // Offer 1-click official WinGet installation of ipatool
        using var _wg = Process.Start(new ProcessStartInfo("cmd.exe", "/k \"winget install --id majd.ipatool -e --accept-source-agreements --accept-package-agreements && echo. && echo ipatool instalado! Reabra o DroidDeck ou clique em Vincular Apple ID novamente.\"")
        {
            UseShellExecute = true
        });
        PostUi(new { type = "toast", message = "Instalando ipatool oficial via WinGet para login Apple ID seguro (2FA)." });
    }

    private async Task StoreSearchAsync(string rawQuery)
    {
        var q = (rawQuery ?? "").Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            PostUi(new { type = "toast", message = "Digite o nome de um aplicativo para buscar.", error = true });
            return;
        }

        if (IsIosActive)
        {
            if (_ios.IpaToolPath is null)
            {
                PostUi(new { type = "toast", message = "Clique em 'Vincular Apple ID (2FA)' para instalar o ipatool oficial e buscar apps da App Store.", error = true });
                return;
            }
            await RunBusyAsync($"Buscando '{q}' na App Store", async () =>
            {
                var res = await ProcessRunner.RunAsync(_ios.IpaToolPath, new[] { "search", q, "--limit", "8", "--format", "json" }, TimeSpan.FromSeconds(25));
                if (!res.Success) throw new InvalidOperationException("Faça login na sua conta Apple primeiro clicando em 'Vincular Apple ID (2FA)'.");
                using var doc = JsonDocument.Parse(res.Output);
                var apps = new List<object>();
                if (doc.RootElement.TryGetProperty("apps", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in arr.EnumerateArray())
                    {
                        apps.Add(new
                        {
                            name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                            bundleId = a.TryGetProperty("bundleID", out var b) ? b.GetString() ?? "" : "",
                            version = a.TryGetProperty("version", out var v) ? v.GetString() ?? "" : ""
                        });
                    }
                }
                PostUi(new { type = "store-results", platform = "ios", items = apps });
            });
            return;
        }

        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync($"Abrindo '{q}' na Google Play do celular", async () =>
        {
            var encoded = Uri.EscapeDataString(q);
            await _adb!.ShellAsync(serial, $"am start -a android.intent.action.VIEW -d \"market://search?q={encoded}&c=apps\"", TimeSpan.FromSeconds(15));
            PostUi(new { type = "toast", message = $"Google Play aberta no celular com a busca '{q}' (usando sua conta Google conectada)." });
        });
    }

    private async Task StoreAppleDownloadAndInstallAsync(string bundleId)
    {
        if (!TryGetIos(out var ios) || _ios.IpaToolPath is null || string.IsNullOrWhiteSpace(bundleId)) return;
        var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-IPAs");
        Directory.CreateDirectory(outDir);
        var ipaFile = Path.Combine(outDir, $"{bundleId}.ipa");
        await RunBusyAsync($"Baixando e instalando {bundleId}", async () =>
        {
            var dl = await ProcessRunner.RunAsync(_ios.IpaToolPath, new[] { "download", "-b", bundleId, "--purchase", "-o", ipaFile }, TimeSpan.FromMinutes(10));
            if (!dl.Success || !File.Exists(ipaFile)) throw new InvalidOperationException("Falha ao baixar da App Store: " + dl.Combined);
            await _ios.InstallIpaAsync(ios.Udid, ipaFile);
            PostUi(new { type = "toast", message = $"{bundleId} baixado da App Store e instalado no iPhone." });
            await LoadPackagesAsync(false);
        });
    }

    private async Task RunPeriodicHealthAuditAsync(bool manual)
    {
        try
        {
            var issues = new List<string>();
            var adbOk = _adb is not null && File.Exists(_adb.AdbPath);
            if (!adbOk) issues.Add("ADB não localizado");
            var fbOk = _kernels.IsFastbootAvailable;
            var iosOk = _ios.IsSupported;

            // Self-heal MCP Named Pipe bridge if it ever stopped
            if (_mcpBridge is null || !_mcpBridge.IsRunning)
            {
                try { _mcpBridge?.Dispose(); } catch { }
                _mcpBridge = new McpBridgeServer(HandleMcpBridgeAsync);
                Log("Watchdog persistente: ponte MCP reiniciada automaticamente.");
            }
            var mcpOk = _mcpBridge.IsRunning;
            if (!mcpOk) issues.Add("Ponte MCP inativa");

            _lastHealthCheck = DateTime.Now;
            var ok = issues.Count == 0;
            _lastHealthSummary = ok
                ? $"Saudável às {_lastHealthCheck:HH:mm:ss} · ADB {(adbOk ? "OK" : "—")} · Fastboot {(fbOk ? "OK" : "—")} · iOS {(iosOk ? "OK" : "—")} · MCP Ativo"
                : $"Atenção ({_lastHealthCheck:HH:mm:ss}): {string.Join("; ", issues)}";

            PostUi(new
            {
                type = "health-report",
                ok,
                timestamp = _lastHealthCheck.ToString("HH:mm:ss"),
                summary = _lastHealthSummary,
                adbOk,
                fastbootOk = fbOk,
                iosOk,
                mcpOk,
                persistent = _settings.PersistentWatchdog
            });

            if (manual)
            {
                Log("Auditoria de saúde: " + _lastHealthSummary);
                PostUi(new { type = "toast", message = ok ? "Auditoria concluída: todos os módulos saudáveis." : _lastHealthSummary, error = !ok });
            }
        }
        catch (Exception ex)
        {
            if (manual) PostUi(new { type = "toast", message = "Falha na auditoria: " + ex.Message, error = true });
        }
    }

    // === KERNELS PERSONALIZADOS, BOOTLOADER OFICIAL & ROOT OFICIAL ===
    private async Task ProbeKernelAsync()
    {
        var info = await _kernels.ProbeAsync(_adb, _activeSerial);
        PostUi(new
        {
            type = "kernel-status",
            mode = info.Mode,
            serial = info.Serial,
            manufacturer = info.Manufacturer,
            model = info.Model,
            kernelRelease = info.KernelRelease,
            arch = info.Arch,
            gkiTag = info.GkiTag,
            slotSuffix = info.SlotSuffix,
            isAbDevice = info.IsAbDevice,
            verifiedBootState = info.VerifiedBootState,
            bootloaderUnlocked = info.BootloaderUnlocked,
            recommendedRootPartition = info.RecommendedRootPartition,
            rootStatus = info.RootStatus,
            brandUnlockPolicy = info.BrandUnlockPolicy,
            fastbootAvailable = info.FastbootAvailable,
            fastbootPath = info.FastbootPath
        });
    }

    private async Task KernelRebootToModeAsync(string targetMode)
    {
        if (!TryGetDevice(out var serial)) return;
        var label = targetMode == "bootloader" ? "Bootloader / Fastboot"
            : (targetMode == "download" ? "Download Mode (Odin)" : "Recovery (TWRP/OrangeFox/Stock)");
        if (MessageBox.Show(this, $"Reiniciar o Android conectado para o modo {label}?", $"Reiniciar para {label}", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunBusyAsync($"Reiniciando para {label}", async () =>
        {
            var res = await _adb!.RunForDeviceAsync(serial, new[] { "reboot", targetMode }, TimeSpan.FromSeconds(20));
            if (!res.Success) throw new InvalidOperationException($"Falha ao reiniciar para {label}: {res.Combined}");
            PostUi(new { type = "kernel-log", line = $"Comando adb reboot {targetMode} enviado. Aguarde o aparelho reiniciar…" });
            PostUi(new { type = "toast", message = $"Reiniciando para {label}…" });
            await Task.Delay(3500);
            await ProbeKernelAsync();
        });
    }

    private async Task KernelFastbootRebootAsync()
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Nenhum aparelho detectado em Modo Fastboot.", error = true }); return; }
        await RunBusyAsync("Reiniciando sistema via Fastboot", async () =>
        {
            await _kernels.RebootFromFastbootAsync(fb);
            PostUi(new { type = "kernel-log", line = "fastboot reboot executado com sucesso." });
            PostUi(new { type = "toast", message = "Saindo do Fastboot e reiniciando o Android." });
        });
    }

    private async Task KernelGetUnlockDataAsync()
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Coloque o aparelho em Modo Fastboot antes de consultar o Unlock Data.", error = true }); return; }
        await RunBusyAsync("Consultando Unlock Data oficial", async () =>
        {
            var data = await _kernels.GetMotorolaUnlockDataAsync(fb);
            PostUi(new { type = "kernel-log", line = data });
            try { Clipboard.SetText(data); } catch { }
            PostUi(new { type = "toast", message = "Unlock Data lido e copiado para a área de transferência." });
        });
    }

    private async Task KernelUnlockBootloaderAsync(string oemKey)
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Conecte o aparelho em Modo Fastboot para o desbloqueio oficial de bootloader.", error = true }); return; }

        var warn = "ATENÇÃO — DESBLOQUEIO OFICIAL DE BOOTLOADER:\n\n" +
                   "1. O desbloqueio oficial APAGA TODOS OS DADOS do aparelho (restauração de fábrica obrigatória do Android).\n" +
                   "2. 'Desbloqueio de OEM' precisa já estar ativado nas Opções do Desenvolvedor pelo dono do aparelho.\n" +
                   "3. Você precisará confirmar fisicamente na tela do aparelho.\n\n" +
                   "Deseja continuar com o comando oficial fastboot?";
        if (MessageBox.Show(this, warn, "Confirmar Desbloqueio Oficial de Bootloader", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        await RunBusyAsync("Enviando desbloqueio oficial de bootloader", async () =>
        {
            var result = await _kernels.UnlockBootloaderOfficialAsync(fb, oemKey, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "kernel-log", line = result });
            PostUi(new { type = "toast", message = result });
            await ProbeKernelAsync();
        });
    }

    private async Task KernelLockBootloaderAsync()
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Conecte o aparelho em Modo Fastboot.", error = true }); return; }
        if (MessageBox.Show(this, "ATENÇÃO: Só rebloqueie o bootloader com a ROM e kernel 100% originais de fábrica, caso contrário o aparelho pode não iniciar. Deseja enviar fastboot flashing lock?", "Rebloquear Bootloader", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunBusyAsync("Rebloqueando bootloader", async () =>
        {
            var msg = await _kernels.LockBootloaderOfficialAsync(fb, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "toast", message = msg });
            await ProbeKernelAsync();
        });
    }

    private async Task KernelBootTempImageAsync()
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Coloque o aparelho em Modo Fastboot primeiro.", error = true }); return; }
        using var dlg = new OpenFileDialog { Title = "Escolha uma imagem de kernel (.img) para testar sem gravar", Filter = "Imagens Android (*.img)|*.img|Todos (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await RunBusyAsync("Testando imagem sem gravar (fastboot boot)", async () =>
        {
            await _kernels.BootKernelImageTemporaryAsync(fb, dlg.FileName, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "toast", message = "Imagem iniciada em modo teste (sem alterar partição). Se precisar voltar, apenas reinicie." });
        });
    }

    private async Task KernelFlashPartitionAsync(string partition, bool allSlots, bool disableVerity)
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Coloque o aparelho em Modo Fastboot antes de gravar a partição.", error = true }); return; }
        var part = string.IsNullOrWhiteSpace(partition) ? "boot" : partition.Trim().ToLowerInvariant();
        using var dlg = new OpenFileDialog { Title = $"Escolha o arquivo .img para gravar em {part}", Filter = "Imagens Android (*.img)|*.img|Todos (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var vbmetaWarn = part == "vbmeta" && disableVerity
            ? "\n\nATENÇÃO: desativar verity/verification no vbmeta pode exigir restauração de fábrica (wipe data) em muitos aparelhos para iniciar."
            : "";
        var confirm = $"Gravar '{Path.GetFileName(dlg.FileName)}' na partição '{part}'{(allSlots ? " (slots A e B)" : "")}?\n\n" +
                      $"Verifique se esta imagem corresponde exatamente ao modelo e versão GKI/Android do seu aparelho.{vbmetaWarn}";
        if (MessageBox.Show(this, confirm, $"Confirmar Flash ({part})", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        await RunBusyAsync($"Gravando {part} via Fastboot", async () =>
        {
            await _kernels.FlashPartitionAsync(fb, part, dlg.FileName, allSlots, disableVerity, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "toast", message = $"Partição '{part}' gravada com sucesso! Clique em Reiniciar sistema quando terminar." });
            await ProbeKernelAsync();
        });
    }

    private async Task KernelSideloadZipAsync()
    {
        if (_adb is null) { PostUi(new { type = "toast", message = "ADB não encontrado.", error = true }); return; }
        var devs = await _adb.GetDevicesAsync();
        var target = devs.FirstOrDefault(d => d.State is "sideload" or "recovery")
            ?? devs.FirstOrDefault(d => d.Serial == _activeSerial);
        if (target is null)
        {
            PostUi(new { type = "toast", message = "Coloque o aparelho no Recovery em 'ADB Sideload' e conecte via USB antes de enviar o .zip.", error = true });
            return;
        }
        using var dlg = new OpenFileDialog { Title = "Escolha o pacote de kernel AnyKernel3 (.zip)", Filter = "Pacotes Kernel ZIP (*.zip)|*.zip" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, $"Enviar '{Path.GetFileName(dlg.FileName)}' via ADB Sideload para {target.Serial} ({target.State})?\n\nCertifique-se de que o Recovery do aparelho está aguardando em 'ADB Sideload'.", "Confirmar ADB Sideload", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunBusyAsync("Instalando kernel .zip via ADB Sideload", async () =>
        {
            await _kernels.SideloadZipAsync(_adb, target.Serial, dlg.FileName, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "toast", message = "Pacote de kernel enviado via ADB Sideload." });
        });
    }

    private async Task KernelPullPatchedRootAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-Root");
        await RunBusyAsync("Buscando imagem patcheada (Magisk/KernelSU) no celular", async () =>
        {
            var local = await _kernels.PullLatestPatchedRootImageAsync(_adb!, serial, outDir);
            if (local is null)
            {
                PostUi(new { type = "toast", message = "Nenhuma imagem *patched*.img encontrada em /sdcard/Download. Gere o patch no app Magisk ou KernelSU primeiro.", error = true });
                return;
            }
            PostUi(new { type = "kernel-patched-pulled", path = local });
            PostUi(new { type = "kernel-log", line = $"Imagem patcheada puxada para o PC: {local}" });
            PostUi(new { type = "toast", message = $"Imagem pronta no PC: {Path.GetFileName(local)}" });
        });
    }

    private async Task KernelSetActiveSlotAsync(string slot)
    {
        var fb = await _kernels.GetFastbootSerialAsync();
        if (string.IsNullOrWhiteSpace(fb)) { PostUi(new { type = "toast", message = "Conecte o aparelho em Modo Fastboot.", error = true }); return; }
        var slotNorm = (slot ?? "").Trim().ToLowerInvariant();
        if (slotNorm is not ("a" or "b")) { PostUi(new { type = "toast", message = "Slot inválido (escolha A ou B).", error = true }); return; }
        if (MessageBox.Show(this, $"Alterar o slot ativo de boot do aparelho para Slot {slotNorm.ToUpperInvariant()}?\n\nCertifique-se de que existe um sistema válido no slot selecionado.", "Confirmar troca de Slot A/B", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunBusyAsync($"Alternando para Slot {slotNorm.ToUpperInvariant()}", async () =>
        {
            await _kernels.SetActiveSlotAsync(fb, slotNorm, line => PostUi(new { type = "kernel-log", line }));
            PostUi(new { type = "toast", message = $"Slot ativo alterado para {slotNorm.ToUpperInvariant()}." });
            await ProbeKernelAsync();
        });
    }

    private void KernelOpenOfficialUrl(string target)
    {
        var url = target switch
        {
            "magisk" => "https://github.com/topjohnwu/Magisk/releases",
            "kernelsu" => "https://github.com/tiann/KernelSU/releases",
            "gki" => "https://source.android.com/docs/core/architecture/kernel/gki-release-builds",
            "motorola" => "https://en-us.support.motorola.com/app/standalone/bootloader/unlock-your-device-a",
            "xiaomi" => "https://en.miui.com/unlock/",
            _ => "https://source.android.com/docs/core/architecture/bootloader/locking_unlocking"
        };
        try { using var _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    // === EMULADOR ANDROID INTEGRADO (MODO LEVE) ===
    private static string? FindEmulatorExe()
    {
        var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        if (string.IsNullOrWhiteSpace(sdk))
            sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
        var path = Path.Combine(sdk, "emulator", "emulator.exe");
        return File.Exists(path) ? path : null;
    }

    private async Task ListEmulatorsAsync()
    {
        var emuExe = FindEmulatorExe();
        if (emuExe is null)
        {
            PostUi(new { type = "emu-status", available = false, running = false, avds = Array.Empty<string>(), message = "Android SDK Emulator não encontrado em %LocalAppData%\\Android\\Sdk\\emulator." });
            return;
        }
        var res = await ProcessRunner.RunAsync(emuExe, new[] { "-list-avds" }, TimeSpan.FromSeconds(10));
        var avds = res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0 && !s.StartsWith("INFO", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var running = _devices.Any(d => d.Serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase));
        PostUi(new { type = "emu-status", available = true, running, avds, message = avds.Length > 0 ? $"{avds.Length} aparelho(s) virtual(is) encontrado(s)." : "Nenhum AVD criado no Android Studio ainda." });
    }

    private async Task StartEmulatorAsync(string avdName, bool liteMode)
    {
        var emuExe = FindEmulatorExe();
        if (emuExe is null) { PostUi(new { type = "toast", message = "Android Emulator não encontrado no PC.", error = true }); return; }
        var avd = string.IsNullOrWhiteSpace(avdName) ? "Small_Phone" : avdName.Trim();
        var sdkRoot = Directory.GetParent(Path.GetDirectoryName(emuExe)!)!.FullName;
        var platformTools = Path.Combine(sdkRoot, "platform-tools");

        await RunBusyAsync($"Iniciando emulador {avd} (modo leve)", async () =>
        {
            var args = liteMode
                ? $"-avd \"{avd}\" -no-audio -no-boot-anim -no-snapshot-save -gpu swiftshader_indirect -memory 1024 -cores 2"
                : $"-avd \"{avd}\" -no-audio -no-boot-anim -gpu auto";

            var psi = new ProcessStartInfo
            {
                FileName = emuExe,
                Arguments = args,
                WorkingDirectory = Directory.Exists(platformTools) ? platformTools : Path.GetDirectoryName(emuExe)!,
                UseShellExecute = false
            };
            psi.Environment["ANDROID_SDK_ROOT"] = sdkRoot;
            psi.Environment["ANDROID_HOME"] = sdkRoot;
            psi.Environment["PATH"] = platformTools + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
            using var _emu = Process.Start(psi);

            Log($"Emulador '{avd}' iniciado ({(liteMode ? "Modo Ultra-Leve 1GB RAM" : "Padrão")}). Aguardando conexão ADB…");
            PostUi(new { type = "toast", message = $"Emulador {avd} iniciando — conectará automaticamente como USB em ~20s." });
            await Task.Delay(2000);
            await ListEmulatorsAsync();
        });
    }

    private async Task StopEmulatorAsync()
    {
        var emuDev = _devices.FirstOrDefault(d => d.Serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase));
        if (_adb is not null && emuDev is not null)
        {
            await _adb.RunForDeviceAsync(emuDev.Serial, new[] { "emu", "kill" }, TimeSpan.FromSeconds(10));
            Log($"Emulador {emuDev.Serial} encerrado.");
            PostUi(new { type = "toast", message = "Emulador virtual encerrado." });
        }
        else
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.ProcessName.Contains("qemu-system", StringComparison.OrdinalIgnoreCase))
                        try { p.Kill(true); } catch { }
                }
            }
            PostUi(new { type = "toast", message = "Processos do emulador encerrados." });
        }
        await Task.Delay(1200);
        await WatchAsync(true);
        await ListEmulatorsAsync();
    }

    // === FLASH ANDROID ESTILO ODIN ===
    private static string? FindOdinTool()
    {
        foreach (var name in new[] { "odin4.exe", "heimdall.exe" })
        {
            var local = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(local)) return local;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try { var p = Path.Combine(dir.Trim('"'), name); if (File.Exists(p)) return p; } catch { }
            }
        }
        return null;
    }

    private async Task SendOdinStatusAsync()
    {
        var odinTool = FindOdinTool();
        var fbSerial = await _kernels.GetFastbootSerialAsync();
        var mode = !string.IsNullOrWhiteSpace(fbSerial)
            ? $"FASTBOOT:{fbSerial}"
            : (!string.IsNullOrWhiteSpace(_activeSerial) ? $"ADB:{_activeSerial}" : "Aguardando Download Mode / Fastboot");
        PostUi(new
        {
            type = "odin-status",
            portLabel = mode,
            connected = !string.IsNullOrWhiteSpace(fbSerial) || !string.IsNullOrWhiteSpace(_activeSerial),
            odinTool = odinTool is not null ? Path.GetFileName(odinTool) : "",
            fastbootAvailable = _kernels.IsFastbootAvailable
        });
    }

    private void PickOdinSlotFile(string slot)
    {
        var s = (slot ?? "").Trim().ToUpperInvariant();
        if (s is not ("BL" or "AP" or "CP" or "CSC" or "USERDATA")) return;
        using var dlg = new OpenFileDialog
        {
            Title = $"Selecionar firmware para slot {s} (Odin / Fastboot)",
            Filter = "Firmwares Android (*.tar;*.tar.md5;*.img;*.zip)|*.tar;*.tar.md5;*.img;*.zip|Todos (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (s == "CSC") { _lastHomeCscPath = ""; _lastWipeCscPath = ""; }
        PostUi(new { type = "odin-slot-file", slot = s, path = dlg.FileName });
        PostUi(new { type = "odin-log", line = $"<ID:0/001> Slot {s} carregado: {Path.GetFileName(dlg.FileName)}" });
    }

    private async Task RunOdinFlashAsync(JsonElement msg)
    {
        var bl = WebString(msg, "bl").Trim();
        var ap = WebString(msg, "ap").Trim();
        var cp = WebString(msg, "cp").Trim();
        var csc = WebString(msg, "csc").Trim();
        var userdata = WebString(msg, "userdata").Trim();
        var autoReboot = !msg.TryGetProperty("autoReboot", out var ar) || ar.ValueKind != JsonValueKind.False;
        var fReset = !msg.TryGetProperty("fResetTime", out var fr) || fr.ValueKind != JsonValueKind.False;

        var selected = new List<(string Slot, string Path)>();
        if (bl.Length > 0) selected.Add(("BL", bl));
        if (ap.Length > 0) selected.Add(("AP", ap));
        if (cp.Length > 0) selected.Add(("CP", cp));
        if (csc.Length > 0) selected.Add(("CSC", csc));
        if (userdata.Length > 0) selected.Add(("USERDATA", userdata));

        if (selected.Count == 0)
        {
            PostUi(new { type = "toast", message = "Selecione ao menos um arquivo de firmware (BL, AP, CP, CSC ou USERDATA) antes de clicar em Start.", error = true });
            return;
        }

        var missing = selected.FirstOrDefault(x => !File.Exists(x.Path));
        if (!string.IsNullOrEmpty(missing.Slot))
        {
            PostUi(new { type = "toast", message = $"Arquivo do slot {missing.Slot} não encontrado no disco.", error = true });
            return;
        }

        var hasTar = selected.Any(x => x.Path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) || x.Path.EndsWith(".tar.md5", StringComparison.OrdinalIgnoreCase));
        var hasNonTar = selected.Any(x => !x.Path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) && !x.Path.EndsWith(".tar.md5", StringComparison.OrdinalIgnoreCase));
        if (hasTar && hasNonTar)
        {
            PostUi(new { type = "toast", message = "Não misture arquivos Samsung (.tar/.tar.md5) com imagens Fastboot (.img/.zip) no mesmo flash.", error = true });
            return;
        }

        var summary = string.Join("\n", selected.Select(x => $"• {x.Slot}: {Path.GetFileName(x.Path)}"));
        var cscFileName = csc.Length > 0 ? Path.GetFileName(csc) : "";
        var willWipeCsc = cscFileName.StartsWith("CSC_", StringComparison.OrdinalIgnoreCase) && !cscFileName.StartsWith("HOME_CSC_", StringComparison.OrdinalIgnoreCase);
        var willWipeUserdata = userdata.Length > 0;
        var cscWipeWarn = (willWipeCsc || willWipeUserdata)
            ? "\n\nATENÇÃO: arquivo CSC (não HOME_CSC) ou USERDATA selecionado — esta operação APAGARÁ todos os dados do aparelho!"
            : "";
        if (MessageBox.Show(this, $"Iniciar gravação de firmware Android com os slots selecionados?\n\n{summary}{cscWipeWarn}\n\nNão desconecte o cabo USB durante a gravação.", "Confirmar Flash Android (Odin / Fastboot)", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        if ((willWipeCsc || willWipeUserdata)
            && MessageBox.Show(this, "CONFIRMAÇÃO FINAL DE APAGAMENTO DE DADOS:\n\nVocê selecionou CSC (sem HOME_CSC) ou USERDATA. Todos os arquivos, fotos e aplicativos do celular serão apagados permanentemente.\n\nTem certeza absoluta que deseja prosseguir?", "Confirmar Apagamento Completo", MessageBoxButtons.YesNo, MessageBoxIcon.Stop, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        await RunBusyAsync("Executando Flash Android", async () =>
        {
            try
            {
                PostUi(new { type = "odin-progress", percent = 10, state = "FLASHING" });
                var odinExe = FindOdinTool();

                if (hasTar && odinExe is not null && Path.GetFileName(odinExe).StartsWith("odin4", StringComparison.OrdinalIgnoreCase))
                {
                    var args = new List<string>();
                    if (bl.Length > 0) { args.Add("-b"); args.Add(bl); }
                    if (ap.Length > 0) { args.Add("-a"); args.Add(ap); }
                    if (cp.Length > 0) { args.Add("-c"); args.Add(cp); }
                    if (csc.Length > 0) { args.Add("-s"); args.Add(csc); }
                    if (userdata.Length > 0) { args.Add("-u"); args.Add(userdata); }
                    if (!autoReboot) args.Add("--no-reboot");
                    PostUi(new { type = "odin-log", line = $"<ID:0/001> Iniciando odin4 (AutoReboot={autoReboot}, F.ResetTime={fReset})…" });
                    var res = await ProcessRunner.RunAsync(odinExe, args, TimeSpan.FromMinutes(25), default, line => PostUi(new { type = "odin-log", line }));
                    if (!res.Success)
                        throw new InvalidOperationException("Odin4 falhou: " + res.Combined);
                    PostUi(new { type = "odin-progress", percent = 100, state = "PASS" });
                    PostUi(new { type = "toast", message = "PASS! Firmware Samsung gravado com sucesso." });
                    return;
                }

                if (hasTar)
                {
                    PostUi(new { type = "odin-log", line = "<OSM> Para arquivos Samsung .tar/.tar.md5 em Download Mode, coloque odin4.exe na pasta do DroidDeck ou no PATH (heimdall não aceita pacotes .tar.md5 diretamente)." });
                    throw new InvalidOperationException("Arquivo Samsung .tar/.tar.md5 detectado: coloque odin4.exe na pasta do DroidDeck para gravar em Download Mode.");
                }

                // Fastboot flash path (.img / .zip)
                var fb = await _kernels.GetFastbootSerialAsync();
                if (string.IsNullOrWhiteSpace(fb))
                    throw new InvalidOperationException("Coloque o Android em Modo Fastboot/Bootloader para gravar arquivos .img ou .zip.");

                var step = 0;
                foreach (var item in selected)
                {
                    step++;
                    var pct = (int)Math.Round(15 + (step * 75.0 / selected.Count));
                    PostUi(new { type = "odin-progress", percent = pct, state = "FLASHING" });
                    if (item.Path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        PostUi(new { type = "odin-log", line = $"<FASTBOOT> Executando fastboot update {Path.GetFileName(item.Path)}…" });
                        var res = await _kernels.RunFastbootAsync(new[] { "-s", fb, "update", item.Path }, TimeSpan.FromMinutes(20), default, line => PostUi(new { type = "odin-log", line }));
                        if (!res.Success) throw new InvalidOperationException(res.Combined);
                    }
                    else
                    {
                        var part = item.Slot switch
                        {
                            "BL" => "bootloader",
                            "CP" => "radio",
                            "CSC" => "vendor_boot",
                            "USERDATA" => "userdata",
                            _ => "boot"
                        };
                        PostUi(new { type = "odin-log", line = $"<FASTBOOT> Gravando {item.Slot} -> partição {part} ({Path.GetFileName(item.Path)})…" });
                        var res = await _kernels.RunFastbootAsync(new[] { "-s", fb, "flash", part, item.Path }, TimeSpan.FromMinutes(10), default, line => PostUi(new { type = "odin-log", line }));
                        if (!res.Success) throw new InvalidOperationException(res.Combined);
                    }
                }
                if (autoReboot)
                {
                    PostUi(new { type = "odin-log", line = "<FASTBOOT> Auto Reboot ativado: reiniciando aparelho…" });
                    await _kernels.RebootFromFastbootAsync(fb);
                }
                PostUi(new { type = "odin-progress", percent = 100, state = "PASS" });
                PostUi(new { type = "toast", message = "PASS! Firmware Android gravado com sucesso." });
            }
            catch
            {
                PostUi(new { type = "odin-progress", percent = 0, state = "FAIL" });
                throw;
            }
        });
    }

    // === AUTO-ATUALIZADOR TRANSPARENTE (V2.8.0) ===
    private async Task CheckForUpdatesAsync(bool manual)
    {
        PostUi(new { type = "update-status", state = "checking", currentVersion = UpdateService.CurrentVersion, latestVersion = UpdateService.CurrentVersion, releaseNotes = "Verificando novas versões…", assetName = "", assetSizeBytes = 0L, downloadedPath = "", error = "" });
        var result = await _updater.CheckForUpdateAsync(_settings.UpdateFeedUrl);
        _lastUpdateResult = result;
        PostUi(new
        {
            type = "update-status",
            state = result.State,
            currentVersion = result.CurrentVersion,
            latestVersion = result.LatestVersion,
            releaseNotes = result.ReleaseNotes,
            assetName = result.AssetName,
            assetSizeBytes = result.AssetSizeBytes,
            downloadedPath = result.LocalInstallerPath,
            error = result.Error
        });
        if (manual)
        {
            var msg = result.State switch
            {
                "ready" => $"Versão {result.LatestVersion} pronta para aplicar automaticamente!",
                "available" => $"Nova versão {result.LatestVersion} disponível para download.",
                "error" => "Falha ao verificar atualizações: " + result.Error,
                _ => $"DroidDeck {result.CurrentVersion} já está na versão mais recente."
            };
            PostUi(new { type = "toast", message = msg, error = result.State == "error" });
        }
        else if (result.State is "ready" or "available")
        {
            Log($"Auto-Update: versão {result.LatestVersion} detectada ({result.State}).");
        }
    }

    private async Task DownloadPendingUpdateAsync()
    {
        if (_lastUpdateResult is null || string.IsNullOrWhiteSpace(_lastUpdateResult.DownloadUrl))
        {
            PostUi(new { type = "toast", message = "Nenhuma atualização remota pendente para download.", error = true });
            return;
        }
        var updCts = ReplaceCts(ref _updateCts);
        try
        {
            var path = await _updater.DownloadInstallerAsync(
                _lastUpdateResult.DownloadUrl,
                _lastUpdateResult.AssetName,
                (pct, got, total, speed) => PostUi(new { type = "update-progress", percent = pct, downloadedBytes = got, totalBytes = total, speedLabel = speed }),
                updCts.Token);
            _lastUpdateResult = _lastUpdateResult with { State = "ready", LocalInstallerPath = path };
            PostUi(new { type = "update-status", state = "ready", currentVersion = UpdateService.CurrentVersion, latestVersion = _lastUpdateResult.LatestVersion, releaseNotes = _lastUpdateResult.ReleaseNotes, assetName = _lastUpdateResult.AssetName, assetSizeBytes = _lastUpdateResult.AssetSizeBytes, downloadedPath = path, error = "" });
            PostUi(new { type = "toast", message = $"Atualização {_lastUpdateResult.LatestVersion} baixada. Clique em Aplicar e Reiniciar." });
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "toast", message = "Download da atualização cancelado." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "toast", message = "Erro ao baixar atualização: " + ex.Message, error = true });
        }
    }

    private void ApplyDownloadedUpdate()
    {
        var path = _lastUpdateResult?.LocalInstallerPath ?? "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            PostUi(new { type = "toast", message = "Nenhum instalador pronto. Verifique atualizações primeiro.", error = true });
            return;
        }
        if (MessageBox.Show(this, $"Aplicar automaticamente o DroidDeck {_lastUpdateResult?.LatestVersion} agora?\nO aplicativo será fechado, atualizado silenciosamente e reaberto automaticamente.", "Atualização Automática DroidDeck", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            UpdateService.LaunchSilentInstaller(path);
            _closingFromTray = true;
            Close();
        }
        catch (Exception ex)
        {
            PostUi(new { type = "toast", message = "Não consegui iniciar o atualizador: " + ex.Message, error = true });
        }
    }

    // === LAUDO DE SAÚDE & VERIFICAÇÃO DE HARDWARE (3UTOOLS-STYLE) ===
    private async Task ScanDeviceHealthAsync()
    {
        if (IsIosActive && _activeIos is { } ios)
        {
            if (!string.Equals(ios.Mode, "Normal", StringComparison.OrdinalIgnoreCase))
            {
                PostUi(new { type = "device-health-result", ok = false, platform = "ios", scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"), overallScore = 0, overallGrade = "warn", checks = Array.Empty<object>(), error = $"O iPhone está em Modo {ios.Mode}. Saia do modo Recovery/DFU e autorize o computador para gerar o laudo completo." });
                return;
            }
            var battNum = int.TryParse(ios.BatteryLevel, out var bn) ? bn : -1;
            var battStatus = battNum >= 25 ? "ok" : (battNum >= 0 ? "warn" : "unknown");
            var actStatus = ios.ActivationState.Equals("Activated", StringComparison.OrdinalIgnoreCase) && ios.Paired ? "ok" : "warn";
            var checks = new[]
            {
                new { id = "battery_health", label = "Bateria e Carga", value = battNum >= 0 ? $"{battNum}%{(ios.BatteryCharging ? " · Carregando" : "")}" : "Aguardando Confiar", detail = $"Modelo {ios.ModelNumber}{ios.RegionInfo}", status = battStatus },
                new { id = "storage", label = "Armazenamento", value = ios.StorageSummary, detail = string.IsNullOrWhiteSpace(ios.DiskNominal) ? "Capacidade nominal" : $"Disco nominal: {ios.DiskNominal}", status = ios.StorageSummary == "—" ? "unknown" : "ok" },
                new { id = "activation", label = "Ativação e Pareamento", value = $"{ios.ActivationState} · {(ios.Paired ? "Autorizado" : "Pendente")}", detail = $"Serial: {ios.SerialNumber}", status = actStatus },
                new { id = "system", label = "Versão iOS & Hardware", value = $"iOS {ios.IosVersion} ({ios.BuildVersion})", detail = $"Placa: {ios.HardwareModel} · ID: {ios.ProductType}", status = "ok" }
            };
            var score = checks.Count(c => c.status == "ok") * 25;
            var report = new
            {
                type = "device-health-result",
                ok = true,
                platform = "ios",
                scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
                overallScore = score,
                overallGrade = score >= 85 ? "healthy" : (score >= 60 ? "warn" : "critical"),
                device = new { name = ios.MarketingModel, modelId = ios.ProductType, serial = ios.SerialNumber, osVersion = $"iOS {ios.IosVersion} ({ios.BuildVersion})", securityPatch = ios.BuildVersion },
                checks,
                error = ""
            };
            _lastDeviceHealthReport = report;
            PostUi(report);
            return;
        }

        if (!TryGetDevice(out var serial))
        {
            PostUi(new { type = "device-health-result", ok = false, platform = "none", scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"), overallScore = 0, overallGrade = "warn", checks = Array.Empty<object>(), error = "Conecte um Android ou iPhone autorizado para gerar o laudo." });
            return;
        }

        await RunBusyAsync("Gerando laudo de saúde do aparelho", async () =>
        {
            var probe = await _adb!.ShellAsync(serial,
                "printf '%s\\n%s\\n%s\\n%s\\n%s\\n' " +
                "\"$(getprop ro.build.version.security_patch)\" " +
                "\"$(getprop ro.boot.verifiedbootstate)\" " +
                "\"$(getprop ro.boot.flash.locked)\" " +
                "\"$(cat /sys/class/power_supply/battery/cycle_count 2>/dev/null || echo -)\" " +
                "\"$(uname -r)\"",
                TimeSpan.FromSeconds(10));
            var battDump = await _adb.ShellAsync(serial, "dumpsys battery", TimeSpan.FromSeconds(10));
            var lines = probe.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string L(int i) => i < lines.Length ? lines[i].Trim() : "";

            var patch = L(0);
            var vbs = L(1);
            var locked = L(2);
            var cycles = L(3);
            var krel = L(4);

            var healthCode = Regex.Match(battDump.Output, @"^\s*health:\s*(\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value;
            var voltRaw = Regex.Match(battDump.Output, @"^\s*voltage:\s*(\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value;
            var voltStr = int.TryParse(voltRaw, out var mv) && mv > 0 ? $"{(mv > 10000 ? mv / 1000000.0 : mv / 1000.0):0.00}V" : "—";
            var healthText = healthCode switch
            {
                "2" => "Boa",
                "3" => "Superaquecida",
                "4" => "Desgastada",
                "5" => "Sobretensão",
                "6" => "Falha não especificada",
                "7" => "Fria",
                "" or "1" => "Desconhecida",
                _ => $"Código {healthCode}"
            };
            var battOk = healthCode switch { "2" => "ok", "" or "1" => "unknown", _ => "warn" };

            var isBlUnlocked = locked == "0" || vbs.Equals("orange", StringComparison.OrdinalIgnoreCase);
            var isBlLocked = locked == "1" || vbs.Equals("green", StringComparison.OrdinalIgnoreCase);
            var blLabel = isBlUnlocked ? "Desbloqueado (orange)" : (isBlLocked ? "Bloqueado (oficial)" : "Desconhecido");
            var blStatus = isBlUnlocked ? "warn" : (isBlLocked ? "ok" : "unknown");

            var checks = new[]
            {
                new { id = "battery_health", label = "Saúde da bateria", value = $"{healthText} · {_telemetry?.BatteryLevel ?? "—"}% · {_telemetry?.BatteryTempC ?? "—"} · {voltStr}", detail = cycles is "" or "-" ? "Ciclos não expostos pelo kernel" : $"Ciclos de carga: {cycles}", status = battOk },
                new { id = "storage", label = "Armazenamento interno", value = _telemetry?.StorageSummary ?? "—", detail = $"RAM: {_telemetry?.RamSummary ?? "—"}", status = string.IsNullOrWhiteSpace(_telemetry?.StorageSummary) ? "unknown" : "ok" },
                new { id = "bootloader", label = "Bootloader & Integridade", value = blLabel, detail = $"Kernel: {(string.IsNullOrWhiteSpace(krel) ? "—" : krel)}", status = blStatus },
                new { id = "security", label = "Patch de segurança Android", value = string.IsNullOrWhiteSpace(patch) ? "Não informado" : patch, detail = $"Android {_telemetry?.AndroidVersion ?? "—"} (API {_telemetry?.SdkInt ?? "—"})", status = string.IsNullOrWhiteSpace(patch) ? "unknown" : "ok" }
            };
            var score = (int)Math.Round(checks.Count(c => c.status == "ok") * 100.0 / checks.Length);
            var report = new
            {
                type = "device-health-result",
                ok = true,
                platform = "android",
                scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
                overallScore = score,
                overallGrade = score >= 85 ? "healthy" : (score >= 60 ? "warn" : "critical"),
                device = new { name = _telemetry?.DisplayName ?? serial, modelId = _telemetry?.Model ?? serial, serial, osVersion = $"Android {_telemetry?.AndroidVersion ?? "—"}", securityPatch = patch },
                checks,
                error = ""
            };
            _lastDeviceHealthReport = report;
            PostUi(report);
        });
    }

    private async Task ExportDeviceHealthReportAsync(string format)
    {
        if (_lastDeviceHealthReport is null)
        {
            PostUi(new { type = "toast", message = "Gere a verificação de saúde antes de exportar o laudo.", error = true });
            return;
        }
        var ext = string.Equals(format, "txt", StringComparison.OrdinalIgnoreCase) ? "txt" : "html";
        var model = Regex.Replace(_telemetry?.Model ?? _activeIos?.ProductType ?? "Aparelho", @"[^a-zA-Z0-9_-]+", "_");
        using var dlg = new SaveFileDialog
        {
            Title = "Salvar Laudo de Saúde do Aparelho",
            FileName = $"Laudo-{model}-{DateTime.Now:yyyyMMdd-HHmm}.{ext}",
            Filter = ext == "html" ? "Relatório HTML (*.html)|*.html" : "Texto (*.txt)|*.txt"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var json = JsonSerializer.Serialize(_lastDeviceHealthReport, new JsonSerializerOptions { WriteIndented = true });
        var techLine = string.IsNullOrWhiteSpace(_settings.WorkshopName) && string.IsNullOrWhiteSpace(_settings.UserDisplayName)
            ? ""
            : $"Técnico / Bancada: {string.Join(" · ", new[] { _settings.UserDisplayName, _settings.WorkshopName, _settings.UserEmail }.Where(s => !string.IsNullOrWhiteSpace(s)))}";
        if (ext == "txt")
        {
            var header = string.IsNullOrEmpty(techLine)
                ? "LAUDO DE SAÚDE — DROIDDECK 2.9.0\n\n"
                : $"LAUDO DE SAÚDE — DROIDDECK 2.9.0\n{techLine}\n\n";
            await File.WriteAllTextAsync(dlg.FileName, header + json);
        }
        else
        {
            var techHtml = string.IsNullOrEmpty(techLine) ? "" : $"<p><strong>{WebUtility.HtmlEncode(techLine)}</strong></p>";
            var html = $"<!doctype html><html lang='pt-BR'><head><meta charset='utf-8'><title>Laudo DroidDeck</title>" +
                       "<style>body{font-family:Segoe UI,sans-serif;max-width:760px;margin:32px auto;padding:20px;background:#f5f7fb;color:#15171c}pre{background:#fff;padding:16px;border-radius:12px;border:1px solid #dde3ec;overflow:auto}</style>" +
                       $"</head><body><h1>Laudo Técnico de Hardware — DroidDeck 2.9</h1>{techHtml}<p>Gerado em {DateTime.Now:dd/MM/yyyy HH:mm}</p><pre>{WebUtility.HtmlEncode(json)}</pre></body></html>";
            await File.WriteAllTextAsync(dlg.FileName, html);
        }
        PostUi(new { type = "device-health-exported", ok = true, path = dlg.FileName, error = "" });
        PostUi(new { type = "toast", message = $"Laudo salvo em {Path.GetFileName(dlg.FileName)}" });
    }

    // === AUTO-DETECÇÃO DE PASTA ROM ODIN + HOME_CSC VS CSC ===
    private void ScanOdinRomFolder()
    {
        var folder = ChooseWebFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;

        var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".tar.md5", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".img", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var tarFiles = files
            .Where(f => f.EndsWith(".tar.md5", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        string PickOdin(string prefix) => tarFiles.FirstOrDefault(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ?? "";

        var bl = PickOdin("BL_");
        var ap = PickOdin("AP_");
        var cp = PickOdin("CP_");
        var homeCsc = PickOdin("HOME_CSC_");
        var wipeCsc = tarFiles.FirstOrDefault(f => Path.GetFileName(f).StartsWith("CSC_", StringComparison.OrdinalIgnoreCase)) ?? "";
        var userdata = PickOdin("USERDATA_");

        _lastHomeCscPath = homeCsc;
        _lastWipeCscPath = wipeCsc;
        var chosenCsc = homeCsc.Length > 0 ? homeCsc : wipeCsc;
        var cscMode = homeCsc.Length > 0 ? "home_csc" : (wipeCsc.Length > 0 ? "csc" : "none");

        var isOdin = new[] { bl, ap, cp, chosenCsc, userdata }.Any(x => x.Length > 0);
        if (!isOdin)
        {
            ap = files.FirstOrDefault(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                 ?? files.FirstOrDefault(f => Path.GetFileName(f).Equals("boot.img", StringComparison.OrdinalIgnoreCase))
                 ?? files.FirstOrDefault(f => Path.GetFileName(f).Equals("init_boot.img", StringComparison.OrdinalIgnoreCase))
                 ?? "";
        }

        var count = new[] { bl, ap, cp, chosenCsc, userdata }.Count(x => x.Length > 0);
        var warn = cscMode == "home_csc"
            ? "HOME_CSC selecionado automaticamente: seus dados serão preservados."
            : (cscMode == "csc" ? "ATENÇÃO: apenas CSC encontrado — gravar CSC apaga todos os dados do aparelho!" : (count > 0 ? $"{count} arquivo(s) de firmware detectado(s)." : "Nenhum firmware compatível (.tar.md5/.img/.zip) encontrado nesta pasta."));

        PostUi(new
        {
            type = "odin-folder-detected",
            folder,
            engine = isOdin ? "odin4" : "fastboot",
            slots = new { BL = bl, AP = ap, CP = cp, CSC = chosenCsc, USERDATA = userdata },
            cscMode,
            hasHomeCsc = homeCsc.Length > 0,
            hasWipeCsc = wipeCsc.Length > 0,
            homeCscPath = homeCsc,
            wipeCscPath = wipeCsc,
            matchedCount = count,
            warning = warn
        });
        PostUi(new { type = "odin-log", line = $"<OSM> Pasta analisada: {folder} ({count} slot(s) preenchido(s))." });
    }

    private void SwitchOdinCscMode(string mode)
    {
        var wantHome = string.Equals(mode, "home_csc", StringComparison.OrdinalIgnoreCase);
        var path = wantHome ? _lastHomeCscPath : _lastWipeCscPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            PostUi(new { type = "toast", message = "Arquivo CSC não encontrado nesta pasta.", error = true });
            return;
        }
        PostUi(new { type = "odin-slot-file", slot = "CSC", path });
        PostUi(new { type = "toast", message = wantHome ? "HOME_CSC ativo (preserva dados)." : "CSC ativo (ATENÇÃO: apaga dados)." });
    }

    // === MONITOR DE PORTAS AO VIVO NO RODAPÉ ===
    private async Task SendPortsStatusToUiAsync(bool includeFastboot, bool force = false)
    {
        try
        {
            var adbCount = _devices.Count(d => d.State == "device");
            var adbTransport = _activeSerial is null ? "none" : (_activeSerial.Contains(':') ? "wifi" : "usb");
            if (includeFastboot)
                _lastFastbootSerial = await _kernels.GetFastbootSerialAsync() ?? "";
            var fbSerial = _lastFastbootSerial;

            // Lightweight registry check for active COM ports (Samsung Download / Modem) — zero process spawn
            string comPort = "";
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                if (key is not null)
                {
                    foreach (var name in key.GetValueNames())
                    {
                        if (name.Contains("ssudmdm", StringComparison.OrdinalIgnoreCase) || name.Contains("USBSER", StringComparison.OrdinalIgnoreCase))
                        {
                            comPort = key.GetValue(name)?.ToString() ?? "";
                            if (comPort.Length > 0) break;
                        }
                    }
                }
            }
            catch { }

            var payload = new
            {
                type = "ports-status",
                adb = new { active = adbCount > 0, transport = adbTransport, count = adbCount, label = adbCount > 0 ? $"ADB {(adbTransport == "wifi" ? "Wi-Fi" : "USB")} ({adbCount})" : "ADB: —" },
                fastboot = new { active = !string.IsNullOrWhiteSpace(fbSerial), serial = fbSerial ?? "", label = !string.IsNullOrWhiteSpace(fbSerial) ? $"Fastboot: {fbSerial}" : "Fastboot: —" },
                download = new { active = comPort.Length > 0, port = comPort, label = comPort.Length > 0 ? $"ID:COM ({comPort})" : "Download: —" },
                ios = new { active = _activeIos is not null, mode = _activeIos?.Mode ?? "none", label = _activeIos is not null ? $"iOS: {_activeIos.Mode}" : "iOS: —" }
            };
            var serialized = JsonSerializer.Serialize(payload);
            if (!force && serialized == _lastPortsJson) return;
            _lastPortsJson = serialized;
            PostUiJson(serialized);
        }
        catch { }
    }

    // === CENTRAL DE CONTAS, PERFIL & PREFERÊNCIAS INTELIGENTES ===
    private void SaveAccountAndPreferences(JsonElement msg)
    {
        _settings.UserDisplayName = WebString(msg, "userDisplayName").Trim();
        _settings.UserEmail = WebString(msg, "userEmail").Trim();
        _settings.WorkshopName = WebString(msg, "workshopName").Trim();
        _settings.GoogleAccountLabel = WebString(msg, "googleAccountLabel").Trim();
        _settings.GitHubAccount = WebString(msg, "gitHubAccount").Trim();
        if (msg.TryGetProperty("tooltipsEnabled", out var te)) _settings.TooltipsEnabled = te.ValueKind != JsonValueKind.False;
        if (msg.TryGetProperty("confirmDestructive", out var cd)) _settings.ConfirmDestructive = cd.ValueKind != JsonValueKind.False;
        var density = WebString(msg, "uiDensity").Trim().ToLowerInvariant();
        if (density is "default" or "compact") _settings.UiDensity = density;
        if (!string.IsNullOrWhiteSpace(_settings.GitHubAccount) && string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl) && _settings.GitHubAccount.Contains('/'))
            _settings.UpdateFeedUrl = $"https://api.github.com/repos/{_settings.GitHubAccount}/releases/latest";

        SaveSettings();
        SendSettingsToUi();
        PostUi(new { type = "toast", message = "Conta, perfil e preferências salvos com sucesso." });
    }

    private void ApplyUsagePreset(string preset)
    {
        var p = (preset ?? "").Trim().ToLowerInvariant();
        switch (p)
        {
            case "workbench":
                _settings.UiProMode = true;
                _settings.PersistentWatchdog = true;
                _settings.AutoReconnect = true;
                _settings.GuidedCoachEnabled = false;
                _settings.TooltipsEnabled = true;
                _settings.UiDensity = "compact";
                _settings.LitePerformanceMode = false;
                _settings.ActiveProfilePreset = "workbench";
                break;
            case "beginner":
                _settings.UiProMode = false;
                _settings.PersistentWatchdog = true;
                _settings.AutoReconnect = true;
                _settings.GuidedCoachEnabled = true;
                _settings.TooltipsEnabled = true;
                _settings.BackUpSharedStorage = true;
                _settings.UiDensity = "default";
                _settings.ActiveProfilePreset = "beginner";
                break;
            case "modest":
                _settings.LitePerformanceMode = true;
                _settings.TooltipsEnabled = true;
                _settings.AutoMirror = false;
                _settings.UiDensity = "compact";
                _settings.ActiveProfilePreset = "modest";
                break;
            default:
                return;
        }
        SaveSettings();
        SendSettingsToUi();
        var label = p == "workbench" ? "Bancada Técnica" : (p == "beginner" ? "Iniciante / Doméstico" : "PC Modesto (DDR2/DDR3)");
        PostUi(new { type = "toast", message = $"Perfil '{label}' aplicado instantaneamente!" });
    }

    private async Task ExportAppSettingsAsync()
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Exportar Configurações do DroidDeck",
            FileName = $"DroidDeck-Config-{DateTime.Now:yyyyMMdd}.json",
            Filter = "Configurações JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(dlg.FileName, json);
        PostUi(new { type = "toast", message = $"Configurações exportadas em {Path.GetFileName(dlg.FileName)}." });
    }

    private async Task ImportAppSettingsAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Importar Configurações do DroidDeck",
            Filter = "Configurações JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var raw = await File.ReadAllTextAsync(dlg.FileName);
        var loaded = JsonSerializer.Deserialize<HubSettings>(raw) ?? throw new InvalidOperationException("Arquivo de configurações inválido.");
        _settings.UserDisplayName = loaded.UserDisplayName;
        _settings.UserEmail = loaded.UserEmail;
        _settings.WorkshopName = loaded.WorkshopName;
        _settings.GoogleAccountLabel = loaded.GoogleAccountLabel;
        _settings.GitHubAccount = loaded.GitHubAccount;
        _settings.UiProMode = loaded.UiProMode;
        _settings.LitePerformanceMode = loaded.LitePerformanceMode;
        _settings.TooltipsEnabled = loaded.TooltipsEnabled;
        _settings.UiDensity = loaded.UiDensity;
        _settings.GuidedCoachEnabled = loaded.GuidedCoachEnabled;
        _settings.PersistentWatchdog = loaded.PersistentWatchdog;
        _settings.AutoReconnect = loaded.AutoReconnect;
        _settings.AutoCheckUpdates = loaded.AutoCheckUpdates;
        _settings.UpdateFeedUrl = loaded.UpdateFeedUrl;
        _settings.DefaultDnsPreset = loaded.DefaultDnsPreset;
        SaveSettings();
        SendSettingsToUi();
        PostUi(new { type = "toast", message = "Configurações importadas e aplicadas!" });
    }

    private void ResetAppSettings()
    {
        if (MessageBox.Show(this, "Restaurar as preferências visuais e de perfil do DroidDeck para o padrão de fábrica?\n\nSeus backups e arquivos baixados NÃO serão apagados.", "Restaurar Padrões", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        var fresh = new HubSettings { OnboardingCompleted = true, BackupRoot = _settings.BackupRoot };
        _settings.UserDisplayName = fresh.UserDisplayName;
        _settings.UserEmail = fresh.UserEmail;
        _settings.WorkshopName = fresh.WorkshopName;
        _settings.GoogleAccountLabel = fresh.GoogleAccountLabel;
        _settings.GitHubAccount = fresh.GitHubAccount;
        _settings.UiProMode = fresh.UiProMode;
        _settings.LitePerformanceMode = fresh.LitePerformanceMode;
        _settings.TooltipsEnabled = fresh.TooltipsEnabled;
        _settings.UiDensity = fresh.UiDensity;
        _settings.ConfirmDestructive = fresh.ConfirmDestructive;
        _settings.ActiveProfilePreset = fresh.ActiveProfilePreset;
        _settings.GuidedCoachEnabled = fresh.GuidedCoachEnabled;
        _settings.PersistentWatchdog = fresh.PersistentWatchdog;
        SaveSettings();
        SendSettingsToUi();
        PostUi(new { type = "toast", message = "Preferências restauradas para o padrão." });
    }

    // === GERENCIADOR DIRETO DE DRIVERS USB (SEM REDIRECT) ===
    private async Task SendDriversStatusAsync()
    {
        var downloaded = _drivers.ListDownloadedDrivers();
        var installed = await _drivers.ListInstalledMobileDriversAsync();
        var catalog = DriverService.GetOfficialCatalog().Select(c => new
        {
            id = c.Id,
            brand = c.Brand,
            name = c.Name,
            category = c.Category,
            description = c.Description,
            fileName = c.FileName,
            installMethod = c.InstallMethod,
            downloaded = downloaded.Any(d => d.FileName.Equals(c.FileName, StringComparison.OrdinalIgnoreCase))
        }).ToArray();

        PostUi(new
        {
            type = "drivers-status",
            driversDir = _drivers.DriversDirectory,
            catalog,
            downloaded = downloaded.Select(d => new { fileName = d.FileName, size = d.SizeLabel, ext = d.Extension, modifiedAt = d.ModifiedAt }).ToArray(),
            installed = installed.Select(i => new { published = i.PublishedName, original = i.OriginalName, provider = i.Provider, cls = i.ClassName, version = i.Version }).ToArray()
        });
    }

    private async Task DownloadOrInstallDriverAsync(string driverId, bool autoInstall)
    {
        if (string.IsNullOrWhiteSpace(driverId)) return;
        var cts = ReplaceCts(ref _driverDownloadCts);
        PostUi(new { type = "drivers-progress", active = true, message = "Preparando download/instalação direta do driver…", percent = (int?)0 });
        try
        {
            var summary = await _drivers.DownloadAndOptionallyInstallAsync(
                driverId,
                autoInstall,
                (text, pct) => PostUi(new { type = "drivers-progress", active = true, message = text, percent = pct }),
                cts.Token);
            PostUi(new { type = "drivers-progress", active = false, message = summary, percent = 100 });
            Log("Drivers: " + summary);
            PostUi(new { type = "toast", message = summary });
            await SendDriversStatusAsync();
        }
        catch (OperationCanceledException)
        {
            PostUi(new { type = "drivers-progress", active = false, message = "Operação de driver cancelada.", percent = 0 });
            PostUi(new { type = "toast", message = "Download de driver cancelado." });
        }
        catch (Exception ex)
        {
            PostUi(new { type = "drivers-progress", active = false, message = "Erro: " + ex.Message, percent = 0 });
            PostUi(new { type = "toast", message = ex.Message, error = true });
        }
    }

    private void InstallDownloadedDriver(string fileName)
    {
        var msg = _drivers.InstallOrOpenDownloadedDriver(fileName);
        Log("Drivers: " + msg);
        PostUi(new { type = "toast", message = msg });
    }

    private async Task ImportDriverFileAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Importar driver USB (.exe, .msi, .zip ou .inf)",
            Filter = "Pacotes de Driver (*.exe;*.msi;*.zip;*.inf)|*.exe;*.msi;*.zip;*.inf|Todos (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var dest = _drivers.ImportLocalDriverFile(dlg.FileName);
        PostUi(new { type = "toast", message = $"Driver importado para a biblioteca: {Path.GetFileName(dest)}" });
        await SendDriversStatusAsync();
    }

    private async Task DeleteDownloadedDriverAsync(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        if (MessageBox.Show(this, $"Remover '{fileName}' da pasta de drivers baixados?", "Remover driver", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _drivers.DeleteDownloadedDriver(fileName);
        PostUi(new { type = "toast", message = $"Driver '{fileName}' removido." });
        await SendDriversStatusAsync();
    }

    private void OpenDriversFolder()
    {
        Directory.CreateDirectory(_drivers.DriversDirectory);
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_drivers.DriversDirectory}\"") { UseShellExecute = true });
    }

    // === ANTIVÍRUS LEVE & LIMPEZA DE AMEAÇAS ===
    private async Task SecurityScanAndroidAsync()
    {
        if (IsIosActive)
        {
            PostUi(new
            {
                type = "security-scan-result",
                ok = true,
                scannedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
                deviceLabel = _activeIos?.MarketingModel ?? "iPhone",
                riskScore = 0,
                summary = "iOS usa isolamento nativo (sandbox). Para segurança extra, mantenha o iOS atualizado em Flash & Firmware → iPhone IPSW.me e revise perfis em Ajustes → Geral → VPN e Gerenciamento.",
                playProtectEnabled = true,
                sideloadedCount = 0,
                suspiciousApkCount = 0,
                findings = Array.Empty<object>(),
                error = ""
            });
            return;
        }

        if (!TryGetDevice(out var serial))
        {
            PostUi(new { type = "security-scan-result", ok = false, summary = "Conecte um celular Android autorizado para escanear ameaças.", findings = Array.Empty<object>(), error = "Nenhum Android conectado." });
            return;
        }

        await RunBusyAsync("Verificando ameaças e permissões no Android", async () =>
        {
            var label = _telemetry?.DisplayName ?? serial;
            var report = await SecurityCleanerService.ScanAndroidAsync(_adb!, serial, label);
            PostUi(new
            {
                type = "security-scan-result",
                ok = report.Ok,
                scannedAt = report.ScannedAt,
                deviceLabel = report.DeviceLabel,
                riskScore = report.RiskScore,
                summary = report.Summary,
                playProtectEnabled = report.PlayProtectEnabled,
                sideloadedCount = report.SideloadedCount,
                suspiciousApkCount = report.SuspiciousApkCount,
                findings = report.Findings.Select(f => new
                {
                    id = f.Id,
                    severity = f.Severity,
                    category = f.Category,
                    target = f.Target,
                    title = f.Title,
                    detail = f.Detail,
                    recommendedAction = f.RecommendedAction,
                    actionLabel = f.ActionLabel
                }).ToArray(),
                error = report.Error
            });
            Log($"Limpeza de Vírus: {report.Summary}");
            PostUi(new { type = "toast", message = report.Summary });
        });
    }

    private async Task SecurityQuickCleanAndroidAsync()
    {
        if (IsIosActive)
        {
            await SecurityScanAndroidAsync();
            return;
        }
        if (!TryGetDevice(out var serial)) return;
        if (MessageBox.Show(this,
            "Executar Limpeza Rápida de Vírus no Android conectado?\n\n" +
            "O DroidDeck vai:\n" +
            "• Reativar o Google Play Protect (se estiver desligado)\n" +
            "• Remover aplicativos identificados como adware/limpadores falsos de risco alto\n" +
            "• Remover arquivos .apk soltos em /sdcard/Download\n" +
            "• Limpar caches temporários sem apagar suas fotos ou conversas.",
            "Limpar Vírus Agora", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) != DialogResult.Yes)
            return;

        await RunBusyAsync("Limpando ameaças e caches no Android", async () =>
        {
            var label = _telemetry?.DisplayName ?? serial;
            var (cleaned, actions, after) = await SecurityCleanerService.QuickCleanAndroidAsync(_adb!, serial, label);
            var msg = cleaned > 0
                ? $"Limpeza concluída: {cleaned} item(ns) limpo(s) ({string.Join("; ", actions)})."
                : $"Limpeza concluída: nenhuma ameaça crítica encontrada ({string.Join("; ", actions)}).";
            Log("Limpar Vírus: " + msg);
            PostUi(new
            {
                type = "security-scan-result",
                ok = after.Ok,
                scannedAt = after.ScannedAt,
                deviceLabel = after.DeviceLabel,
                riskScore = after.RiskScore,
                summary = msg,
                playProtectEnabled = after.PlayProtectEnabled,
                sideloadedCount = after.SideloadedCount,
                suspiciousApkCount = after.SuspiciousApkCount,
                findings = after.Findings.Select(f => new
                {
                    id = f.Id, severity = f.Severity, category = f.Category, target = f.Target,
                    title = f.Title, detail = f.Detail, recommendedAction = f.RecommendedAction, actionLabel = f.ActionLabel
                }).ToArray(),
                error = ""
            });
            PostUi(new { type = "toast", message = msg });
        });
    }

    // === MÓDULO BETA: GESTÃO DE VENDAS PARCELADAS & BLOQUEIO CONTRATUAL OFICIAL (MDM) ===
    private void SendFinanceListToUi()
    {
        var items = FinanceLockBetaService.LoadAll();
        PostUi(new { type = "finance-list", items });
    }

    private void SaveFinanceRecord(JsonElement msg)
    {
        var customer = WebString(msg, "customerName").Trim();
        if (string.IsNullOrWhiteSpace(customer))
        {
            PostUi(new { type = "toast", message = "Informe o nome do cliente para registrar a venda parcelada.", error = true });
            return;
        }
        var items = FinanceLockBetaService.LoadAll();
        var rec = new FinancedDeviceRecord
        {
            CustomerName = customer,
            DeviceModel = string.IsNullOrWhiteSpace(WebString(msg, "deviceModel")) ? (_telemetry?.DisplayName ?? "Aparelho Android") : WebString(msg, "deviceModel").Trim(),
            Serial = string.IsNullOrWhiteSpace(WebString(msg, "serial")) ? (_activeSerial ?? "—") : WebString(msg, "serial").Trim(),
            StoreName = string.IsNullOrWhiteSpace(WebString(msg, "storeName")) ? (_settings.WorkshopName is { Length: > 0 } w ? w : "Loja Parceira") : WebString(msg, "storeName").Trim(),
            SupportContact = WebString(msg, "supportContact").Trim(),
            TotalInstallments = Math.Clamp(WebInt(msg, "totalInstallments", 10), 1, 60),
            PaidInstallments = Math.Clamp(WebInt(msg, "paidInstallments", 1), 0, 60),
            NextDueDate = WebString(msg, "nextDueDate").Trim(),
            Status = "em_dia",
            UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm")
        };
        items.Insert(0, rec);
        FinanceLockBetaService.SaveAll(items);
        SendFinanceListToUi();
        PostUi(new { type = "toast", message = $"Aparelho registrado na Gestão de Vendas Beta ({rec.CustomerName})." });
    }

    private void DeleteFinanceRecord(string id)
    {
        var items = FinanceLockBetaService.LoadAll();
        items.RemoveAll(x => x.Id == id);
        FinanceLockBetaService.SaveAll(items);
        SendFinanceListToUi();
        PostUi(new { type = "toast", message = "Registro removido da lista." });
    }

    private async Task FinanceCheckMdmAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Verificando prontidão Android Enterprise (MDM)", async () =>
        {
            var (ready, report) = await FinanceLockBetaService.CheckEnterpriseReadinessAsync(_adb!, serial);
            PostUi(new { type = "finance-mdm-status", ready, report });
            PostUi(new { type = "toast", message = report, error = !ready });
        });
    }

    private async Task FinanceProvisionMdmAsync(string id)
    {
        if (!TryGetDevice(out var serial)) return;
        var apk = FinanceLockBetaService.FindCompanionApkPath();
        if (apk is null)
        {
            using var dlg = new OpenFileDialog { Title = "Selecionar DroidDeck-Android-2.9.0.apk", Filter = "Android APK (*.apk)|*.apk" };
            if (dlg.ShowDialog(this) == DialogResult.OK) apk = dlg.FileName;
        }
        if (MessageBox.Show(this,
            "Provisionar este aparelho Android no modo OFICIAL Android Enterprise (Device Owner)?\n\n" +
            "Requisitos obrigatórios de transparência e do Android:\n" +
            "1. O comprador deve ter ciência expressa no contrato de venda.\n" +
            "2. O aparelho deve estar recém-formatado sem contas Google logadas.\n" +
            "3. Na quitação, o botão 'Quitar & Remover MDM' libera o aparelho definitivamente.",
            "Confirmar Provisionamento MDM Real", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        await RunBusyAsync("Provisionando Android Enterprise Device Owner", async () =>
        {
            var msg = await FinanceLockBetaService.ProvisionRealDeviceOwnerAsync(_adb!, serial, apk);
            if (!string.IsNullOrWhiteSpace(id))
            {
                var items = FinanceLockBetaService.LoadAll();
                var rec = items.FirstOrDefault(x => x.Id == id);
                if (rec is not null) { rec.DeviceOwnerProvisioned = true; rec.UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"); FinanceLockBetaService.SaveAll(items); SendFinanceListToUi(); }
            }
            Log("MDM Beta: " + msg);
            PostUi(new { type = "finance-mdm-status", ready = true, report = msg });
            PostUi(new { type = "toast", message = msg });
        });
    }

    private async Task FinanceLockRealAsync(string id)
    {
        if (!TryGetDevice(out var serial)) return;
        var items = FinanceLockBetaService.LoadAll();
        var rec = items.FirstOrDefault(x => x.Id == id);
        var store = rec?.StoreName ?? (_settings.WorkshopName is { Length: > 0 } w ? w : "Loja Parceira");
        var contact = rec?.SupportContact ?? "Atendimento da loja";
        var due = rec?.NextDueDate ?? "Parcela pendente";

        await RunBusyAsync("Ativando bloqueio contratual real (Kiosk MDM)", async () =>
        {
            var msg = await FinanceLockBetaService.ApplyRealKioskLockAsync(_adb!, serial, store, contact, due);
            if (rec is not null) { rec.Status = "bloqueado"; rec.UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"); FinanceLockBetaService.SaveAll(items); SendFinanceListToUi(); }
            Log("MDM Beta: " + msg);
            PostUi(new { type = "toast", message = msg });
        });
    }

    private async Task FinanceUnlockRealAsync(string id)
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Desbloqueando modo Kiosk MDM", async () =>
        {
            var msg = await FinanceLockBetaService.UnlockRealKioskAsync(_adb!, serial);
            var items = FinanceLockBetaService.LoadAll();
            var rec = items.FirstOrDefault(x => x.Id == id);
            if (rec is not null) { rec.Status = "em_dia"; rec.UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"); FinanceLockBetaService.SaveAll(items); SendFinanceListToUi(); }
            Log("MDM Beta: " + msg);
            PostUi(new { type = "toast", message = msg });
        });
    }

    private async Task FinancePayoffReleaseAsync(string id)
    {
        if (!TryGetDevice(out var serial)) return;
        if (MessageBox.Show(this, "Confirmar QUITAÇÃO do aparelho e remover definitivamente o gerenciamento Android Enterprise MDM?", "Quitar e Liberar MDM", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        await RunBusyAsync("Quitando e liberando Device Owner MDM", async () =>
        {
            var msg = await FinanceLockBetaService.ReleaseDeviceOwnerOnPayoffAsync(_adb!, serial);
            var items = FinanceLockBetaService.LoadAll();
            var rec = items.FirstOrDefault(x => x.Id == id);
            if (rec is not null) { rec.Status = "quitado"; rec.PaidInstallments = rec.TotalInstallments; rec.DeviceOwnerProvisioned = false; rec.UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm"); FinanceLockBetaService.SaveAll(items); SendFinanceListToUi(); }
            Log("MDM Beta: " + msg);
            PostUi(new { type = "finance-mdm-status", ready = true, report = msg });
            PostUi(new { type = "toast", message = msg });
        });
    }

    private async Task FinanceSendNoticeAsync(string id)
    {
        if (!TryGetDevice(out var serial)) return;
        var rec = FinanceLockBetaService.LoadAll().FirstOrDefault(x => x.Id == id);
        var store = rec?.StoreName ?? (_settings.WorkshopName is { Length: > 0 } w ? w : "Loja Parceira");
        var contact = rec?.SupportContact ?? "Atendimento da loja";
        var due = rec?.NextDueDate ?? "";
        await RunBusyAsync("Enviando lembrete transparente de parcela", async () =>
        {
            var msg = await FinanceLockBetaService.SendPaymentNoticeToDeviceAsync(_adb!, serial, store, contact, due);
            PostUi(new { type = "toast", message = msg });
        });
    }

    private async Task FinanceUpdateStatusAsync(string id, string status)
    {
        var items = FinanceLockBetaService.LoadAll();
        var rec = items.FirstOrDefault(x => x.Id == id);
        if (rec is null) return;
        rec.Status = status;
        if (status == "quitado") rec.PaidInstallments = rec.TotalInstallments;
        rec.UpdatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
        FinanceLockBetaService.SaveAll(items);
        SendFinanceListToUi();

        // If device is connected via USB/ADB, sync transparent lock-screen identification or clear on payoff
        if (_adb is not null && !string.IsNullOrWhiteSpace(_activeSerial))
        {
            try
            {
                if (status == "quitado")
                {
                    var msg = await FinanceLockBetaService.SetOfficialLockScreenNoticeAsync(_adb, _activeSerial, "", clear: true);
                    PostUi(new { type = "toast", message = $"Contrato quitado! {msg}" });
                    return;
                }
                if (status == "bloqueado" || status == "atraso")
                {
                    var text = $"Aparelho financiado por {rec.StoreName} · Parcela em atraso · Suporte: {rec.SupportContact}";
                    await FinanceLockBetaService.SetOfficialLockScreenNoticeAsync(_adb, _activeSerial, text, clear: false);
                    await FinanceLockBetaService.SendPaymentNoticeToDeviceAsync(_adb, _activeSerial, rec.StoreName, rec.SupportContact, rec.NextDueDate);
                    PostUi(new { type = "toast", message = "Status atualizado e aviso contratual transparente enviado ao aparelho conectado." });
                    return;
                }
            }
            catch { }
        }
        PostUi(new { type = "toast", message = $"Status do contrato atualizado para '{status}'." });
    }

    private async Task SecurityScanPcTransfersAsync()
    {
        await RunBusyAsync("Verificando pasta de transferências no PC com Windows Defender", async () =>
        {
            var (clean, summary) = await SecurityCleanerService.ScanPcFolderWithDefenderAsync(_transferFolder);
            Log("Defender PC: " + summary);
            PostUi(new { type = "security-pc-result", clean, summary });
            PostUi(new { type = "toast", message = summary, error = !clean });
        });
    }

    private async Task SecurityFixItemAsync(string fixAction, string target)
    {
        if (!TryGetDevice(out var serial)) return;
        switch (fixAction)
        {
            case "uninstall-app":
                await UninstallAppAsync(target);
                await SecurityScanAndroidAsync();
                break;
            case "delete-apk":
                if (MessageBox.Show(this, $"Remover o arquivo APK '{Path.GetFileName(target)}' do celular?", "Limpar APK", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                await RunBusyAsync("Removendo APK", async () =>
                {
                    var msg = await SecurityCleanerService.DeleteStrayApkAsync(_adb!, serial, target);
                    Log(msg);
                    PostUi(new { type = "toast", message = msg });
                    await SecurityScanAndroidAsync();
                });
                break;
            case "enable-play-protect":
                await RunBusyAsync("Reativando Play Protect", async () =>
                {
                    var msg = await SecurityCleanerService.EnablePlayProtectAsync(_adb!, serial);
                    Log(msg);
                    PostUi(new { type = "toast", message = msg });
                    await SecurityScanAndroidAsync();
                });
                break;
        }
    }

    // === TESTE AUTOMATIZADO DE BANCADA + PONTUAÇÃO ESTILO 3UTOOLS (0-100) ===
    private async Task RunBenchTestAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Executando Teste de Bancada & Pontuação (0–100)", async () =>
        {
            var name = _telemetry?.DisplayName ?? serial;
            var ver = _telemetry?.AndroidVersion ?? "";
            var report = await _benchTest.RunFullBenchTestAsync(_adb!, serial, name, ver, Log);
            _lastBenchReport = report;
            Log($"Bancada {name}: {report.Summary}");
            PostUi(new
            {
                type = "bench-test-result",
                serial = report.Serial,
                deviceName = report.DeviceName,
                score = report.Score,
                grade = report.Grade,
                passedCount = report.PassedCount,
                warningCount = report.WarningCount,
                failedCount = report.FailedCount,
                batteryCycles = report.BatteryCycles,
                displayAuthenticity = report.DisplayAuthenticity,
                summary = report.Summary,
                timestamp = report.Timestamp,
                checks = report.Checks.Select(c => new { id = c.Id, category = c.Category, name = c.Name, status = c.Status, points = c.Points, maxPoints = c.MaxPoints, detail = c.Detail })
            });
            PostUi(new { type = "toast", message = report.Summary, error = report.FailedCount > 0 });
        });
    }

    private async Task BenchTestVibrateAsync()
    {
        if (!TryGetDevice(out var serial)) return;
        await RunBusyAsync("Enviando pulso físico de vibração e volume", async () =>
        {
            var msg = await _benchTest.TriggerVibrationAndBeepTestAsync(_adb!, serial);
            Log("Teste físico: " + msg);
            PostUi(new { type = "toast", message = msg });
        });
    }

    private void ExportBenchTestHtml()
    {
        if (_lastBenchReport is null)
        {
            PostUi(new { type = "toast", message = "Execute primeiro o Teste de Bancada & Pontuação antes de exportar.", error = true });
            return;
        }
        try
        {
            var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DroidDeck-Laudos");
            var path = _benchTest.ExportPrintableHtmlReport(_lastBenchReport, _settings.WorkshopName, outDir);
            Log("Laudo de Pontuação salvo em " + path);
            PostUi(new { type = "toast", message = "Laudo HTML salvo em Documentos\\DroidDeck-Laudos!" });
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }
        catch (Exception ex)
        {
            PostUi(new { type = "toast", message = "Falha ao exportar laudo: " + ex.Message, error = true });
        }
    }

    private void UpdateSleepPolicy()
    {
        try
        {
            if (_settings.KeepPcAwake && _activeSerial is not null) SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
            else SetThreadExecutionState(ES_CONTINUOUS);
        }
        catch { }
    }
}
