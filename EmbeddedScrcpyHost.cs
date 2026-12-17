using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;

namespace DeviceHub;

internal enum MirrorIconKind
{
    Keyboard,
    Record,
    StopRecord,
    Camera,
    PopOut,
    Close,
    Back,
    Home,
    Recents,
    VolumeDown,
    VolumeUp,
    Power
}

internal sealed class EmbeddedScrcpyHost : Panel, IMessageFilter
{
    private const int GWL_STYLE = -16;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_TABSTOP = 0x00010000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_MINIMIZEBOX = 0x00020000;
    private const uint WS_MAXIMIZEBOX = 0x00010000;
    private const uint WS_SYSMENU = 0x00080000;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_BORDER = 0x00800000;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MOUSEMOVE = 0x0200;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private static readonly Color BgCanvas = Color.FromArgb(245, 245, 247);
    private static readonly Color SurfaceWhite = Color.FromArgb(255, 255, 255);
    private static readonly Color HairlineColor = Color.FromArgb(230, 230, 234);
    private static readonly Color InkPrimary = Color.FromArgb(23, 23, 23);
    private static readonly Color InkMuted = Color.FromArgb(115, 115, 120);
    private static readonly Color StatusLive = Color.FromArgb(22, 163, 74);
    private static readonly Color StatusRecord = Color.FromArgb(220, 38, 38);
    private static readonly Color StatusIdle = Color.FromArgb(161, 161, 170);
    private static readonly Color AccentBlue = Color.FromArgb(0, 113, 227);

    private readonly Panel _stageWrapper;
    private readonly Panel _viewport;
    private readonly StudioPlaceholderPanel _placeholder;
    private readonly StudioStatusDot _statusDot;
    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;
    private readonly StudioIconButton _keyboardBtn;
    private readonly StudioIconButton _recordBtn;
    private readonly StudioDockPanel _dockPanel;
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 4000, InitialDelay = 250, ReshowDelay = 120 };
    private readonly System.Windows.Forms.Timer _focusPoll = new() { Interval = 220 };

    private Process? _process;
    private IntPtr _embeddedHwnd = IntPtr.Zero;
    private uint _attachedScrcpyThreadId;
    private uint _attachedUiThreadId;
    private bool _keyboardFocused;
    private bool _autoFocusOnHover = true;
    private string? _activeSerial;
    private bool _isRecording;
    private string? _recordingFile;

    public event Action<string>? LogMessage;
    public event Action<bool>? RunningChanged;
    public event Action<bool>? KeyboardFocusChanged;
    public event Action<int>? HardwareKeyRequested;
    public event Action? ScreenshotRequested;
    public event Action? PopOutRequested;
    public event Action? CloseRequested;

    public bool IsRunning => _process is { HasExited: false };
    public bool IsRecording => _isRecording;
    public bool IsKeyboardFocused => _keyboardFocused && _embeddedHwnd != IntPtr.Zero && IsWindow(_embeddedHwnd);
    public Control RecordButton => _recordBtn;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AutoFocusOnHover
    {
        get => _autoFocusOnHover;
        set => _autoFocusOnHover = value;
    }

    public EmbeddedScrcpyHost()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Right;
        Width = 388;
        MinimumSize = new Size(320, 460);
        BackColor = HairlineColor;
        Padding = new Padding(1, 0, 0, 0);
        Visible = false;

        // === TOP STUDIO HEADER (54px — aligns seamlessly with WebView topbar) ===
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 54,
            BackColor = SurfaceWhite,
            Padding = new Padding(14, 0, 12, 0)
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(HairlineColor, 1f);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        _statusDot = new StudioStatusDot
        {
            Size = new Size(10, 10),
            Location = new Point(14, 22),
            DotColor = StatusIdle
        };

        var titleStack = new Panel
        {
            Location = new Point(32, 9),
            Size = new Size(148, 36),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Color.Transparent
        };
        _titleLabel = new Label
        {
            Text = "Tela do aparelho",
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 19,
            ForeColor = InkPrimary,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Regular),
            TextAlign = ContentAlignment.BottomLeft,
            AutoEllipsis = true
        };
        _subtitleLabel = new Label
        {
            Text = "Espelhamento integrado",
            AutoSize = false,
            Dock = DockStyle.Bottom,
            Height = 16,
            ForeColor = InkMuted,
            Font = new Font("Segoe UI", 8f, FontStyle.Regular),
            TextAlign = ContentAlignment.TopLeft,
            AutoEllipsis = true
        };
        titleStack.Controls.Add(_titleLabel);
        titleStack.Controls.Add(_subtitleLabel);

        var headerActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 11, 0, 0)
        };
        _keyboardBtn = CreateHeaderButton(MirrorIconKind.Keyboard, "Focar teclado do PC na tela do celular", (_, _) => FocusEmbeddedKeyboard(force: true));
        _recordBtn = CreateHeaderButton(MirrorIconKind.Record, "Gravar tela em MP4", (_, _) => { });
        var shotBtn = CreateHeaderButton(MirrorIconKind.Camera, "Capturar tela (PNG)", (_, _) => ScreenshotRequested?.Invoke());
        var popBtn = CreateHeaderButton(MirrorIconKind.PopOut, "Abrir em janela solta", (_, _) => PopOutRequested?.Invoke());
        var closeBtn = CreateHeaderButton(MirrorIconKind.Close, "Fechar espelhamento", (_, _) => CloseRequested?.Invoke(), dangerHover: true);
        headerActions.Controls.AddRange(new Control[] { _keyboardBtn, _recordBtn, shotBtn, popBtn, closeBtn });

        header.Controls.Add(titleStack);
        header.Controls.Add(_statusDot);
        header.Controls.Add(headerActions);
        header.Resize += (_, _) =>
        {
            var avail = Math.Max(70, header.ClientSize.Width - headerActions.Width - 46);
            titleStack.Width = avail;
        };

        // === CENTER VIEWPORT STAGE ===
        _stageWrapper = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BgCanvas,
            Padding = new Padding(12)
        };

        var bezelHost = new StudioBezelPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6)
        };

        _viewport = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(18, 18, 20)
        };
        _placeholder = new StudioPlaceholderPanel
        {
            Dock = DockStyle.Fill,
            Headline = "Espelhamento integrado",
            Subtext = "Conectando tela do Android…"
        };
        _viewport.Controls.Add(_placeholder);
        _viewport.Resize += (_, _) => ResizeEmbeddedWindow();
        _viewport.MouseEnter += (_, _) => { if (_autoFocusOnHover) FocusEmbeddedKeyboard(force: false); };
        _viewport.MouseDown += (_, _) => FocusEmbeddedKeyboard(force: true);
        bezelHost.Controls.Add(_viewport);
        _stageWrapper.Controls.Add(bezelHost);

        // === BOTTOM HARDWARE CONTROL DOCK (60px, floating macOS pill) ===
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            BackColor = SurfaceWhite
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(HairlineColor, 1f);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        _dockPanel = new StudioDockPanel();
        var navButtons = new Control[]
        {
            CreateDockButton(MirrorIconKind.Back, "Voltar", 4),
            CreateDockButton(MirrorIconKind.Home, "Tela inicial", 3),
            CreateDockButton(MirrorIconKind.Recents, "Apps recentes", 187),
            CreateDockDivider(),
            CreateDockButton(MirrorIconKind.VolumeDown, "Diminuir volume", 25),
            CreateDockButton(MirrorIconKind.VolumeUp, "Aumentar volume", 24),
            CreateDockButton(MirrorIconKind.Power, "Ligar / desligar tela", 26)
        };
        _dockPanel.AddControls(navButtons);
        footer.Controls.Add(_dockPanel);
        footer.Resize += (_, _) => CenterDock(footer);
        CenterDock(footer);

        Controls.Add(_stageWrapper);
        Controls.Add(header);
        Controls.Add(footer);

        _focusPoll.Tick += (_, _) => PollKeyboardFocus();
        Application.AddMessageFilter(this);
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (!Visible || _embeddedHwnd == IntPtr.Zero || !IsWindow(_embeddedHwnd)) return false;
        if (m.Msg == WM_LBUTTONDOWN || m.Msg == WM_RBUTTONDOWN || (_autoFocusOnHover && m.Msg == WM_MOUSEMOVE))
        {
            var pt = Cursor.Position;
            var screenRect = _viewport.RectangleToScreen(_viewport.ClientRectangle);
            if (screenRect.Contains(pt))
            {
                var topForm = FindForm();
                if (topForm is not null && GetForegroundWindow() == topForm.Handle)
                    FocusEmbeddedKeyboard(force: m.Msg != WM_MOUSEMOVE);
            }
        }
        return false;
    }

    public void FocusEmbeddedKeyboard(bool force)
    {
        if (_embeddedHwnd == IntPtr.Zero || !IsWindow(_embeddedHwnd) || !Visible) return;
        try
        {
            var topForm = FindForm();
            if (!force && (topForm is null || GetForegroundWindow() != topForm.Handle)) return;

            EnsureThreadInputAttached();
            if (GetFocus() != _embeddedHwnd)
                SetFocus(_embeddedHwnd);

            UpdateKeyboardFocusVisual(true);
        }
        catch { }
    }

    private void PollKeyboardFocus()
    {
        if (_embeddedHwnd == IntPtr.Zero || !IsWindow(_embeddedHwnd) || !Visible)
        {
            UpdateKeyboardFocusVisual(false);
            return;
        }
        try
        {
            var topForm = FindForm();
            var isFg = topForm is not null && GetForegroundWindow() == topForm.Handle;
            if (isFg && _autoFocusOnHover)
            {
                var screenRect = _viewport.RectangleToScreen(_viewport.ClientRectangle);
                if (screenRect.Contains(Cursor.Position) && GetFocus() != _embeddedHwnd)
                    FocusEmbeddedKeyboard(force: false);
            }
            var focused = isFg && GetFocus() == _embeddedHwnd;
            UpdateKeyboardFocusVisual(focused);
        }
        catch { }
    }

    private void UpdateKeyboardFocusVisual(bool focused)
    {
        if (_keyboardFocused == focused) return;
        _keyboardFocused = focused;
        _keyboardBtn.ActiveAccent = focused;
        _toolTip.SetToolTip(_keyboardBtn, focused
            ? "Teclado do PC ativo no celular (digite normalmente)"
            : "Clique ou mova o mouse para a tela para digitar com o teclado do PC");
        if (IsRunning && !_isRecording)
            _subtitleLabel.Text = focused ? "Teclado do PC ativo" : "Ao vivo · scrcpy";
        KeyboardFocusChanged?.Invoke(focused);
    }

    private void EnsureThreadInputAttached()
    {
        if (_embeddedHwnd == IntPtr.Zero || !IsWindow(_embeddedHwnd)) return;
        var scrcpyTid = GetWindowThreadProcessId(_embeddedHwnd, out _);
        var uiTid = GetCurrentThreadId();
        if (scrcpyTid == 0 || scrcpyTid == uiTid) return;
        if (_attachedScrcpyThreadId == scrcpyTid && _attachedUiThreadId == uiTid) return;
        DetachThreadInput();
        if (AttachThreadInput(uiTid, scrcpyTid, true))
        {
            _attachedUiThreadId = uiTid;
            _attachedScrcpyThreadId = scrcpyTid;
        }
    }

    private void DetachThreadInput()
    {
        if (_attachedUiThreadId != 0 && _attachedScrcpyThreadId != 0)
        {
            try { AttachThreadInput(_attachedUiThreadId, _attachedScrcpyThreadId, false); } catch { }
            _attachedUiThreadId = 0;
            _attachedScrcpyThreadId = 0;
        }
    }

    private void CenterDock(Panel footer)
    {
        _dockPanel.Left = Math.Max(10, (footer.ClientSize.Width - _dockPanel.Width) / 2);
        _dockPanel.Top = (footer.ClientSize.Height - _dockPanel.Height) / 2;
    }

    private StudioIconButton CreateHeaderButton(MirrorIconKind kind, string tooltip, EventHandler click, bool dangerHover = false)
    {
        var btn = new StudioIconButton
        {
            IconKind = kind,
            Size = new Size(32, 32),
            Margin = new Padding(4, 0, 0, 0),
            DangerHover = dangerHover,
            ShowBorder = true
        };
        btn.Click += click;
        _toolTip.SetToolTip(btn, tooltip);
        return btn;
    }

    private StudioIconButton CreateDockButton(MirrorIconKind kind, string tooltip, int keyCode)
    {
        var btn = new StudioIconButton
        {
            IconKind = kind,
            Size = new Size(40, 34),
            Margin = new Padding(2, 0, 2, 0),
            ShowBorder = false,
            DangerHover = kind == MirrorIconKind.Power
        };
        btn.Click += (_, _) =>
        {
            HardwareKeyRequested?.Invoke(keyCode);
            FocusEmbeddedKeyboard(force: true);
        };
        _toolTip.SetToolTip(btn, tooltip);
        return btn;
    }

    private static Panel CreateDockDivider()
    {
        var div = new Panel
        {
            Size = new Size(1, 18),
            BackColor = Color.FromArgb(214, 214, 220),
            Margin = new Padding(6, 8, 6, 8)
        };
        return div;
    }

    private void UpdateVisualState(bool running, bool recording, string? deviceLabel = null)
    {
        if (!string.IsNullOrWhiteSpace(deviceLabel))
            _titleLabel.Text = deviceLabel;

        if (recording)
        {
            _statusDot.DotColor = StatusRecord;
            _subtitleLabel.Text = "Gravando vídeo MP4";
            _recordBtn.IconKind = MirrorIconKind.StopRecord;
            _recordBtn.ActiveAlert = true;
            _toolTip.SetToolTip(_recordBtn, "Parar gravação MP4");
        }
        else if (running)
        {
            _statusDot.DotColor = StatusLive;
            _subtitleLabel.Text = _keyboardFocused ? "Teclado do PC ativo" : "Ao vivo · scrcpy";
            _recordBtn.IconKind = MirrorIconKind.Record;
            _recordBtn.ActiveAlert = false;
            _toolTip.SetToolTip(_recordBtn, "Gravar tela em MP4");
        }
        else
        {
            _statusDot.DotColor = StatusIdle;
            _subtitleLabel.Text = "Espelhamento parado";
            _recordBtn.IconKind = MirrorIconKind.Record;
            _recordBtn.ActiveAlert = false;
            _keyboardBtn.ActiveAccent = false;
            _toolTip.SetToolTip(_recordBtn, "Gravar tela em MP4");
        }
    }

    public static string? FindScrcpy()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "scrcpy.exe"),
            Path.Combine(AppContext.BaseDirectory, "scrcpy", "scrcpy.exe")
        };

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        try
        {
            if (Directory.Exists(root))
            {
                foreach (var package in Directory.GetDirectories(root, "Genymobile.scrcpy_*"))
                {
                    foreach (var dir in Directory.GetDirectories(package, "scrcpy-win64-*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(Path.Combine(dir, "scrcpy.exe"));
                }
            }
        }
        catch { }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), "scrcpy.exe")); } catch { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task StartAsync(string serial, string deviceLabel, HubSettings settings, bool embedded, string? recordPath = null)
    {
        var scrcpyPath = FindScrcpy();
        if (scrcpyPath is null)
            throw new FileNotFoundException("scrcpy.exe não encontrado. Instale o pacote oficial Genymobile.scrcpy (WinGet) ou coloque scrcpy.exe ao lado do app.");

        Stop();
        _activeSerial = serial;
        _isRecording = !string.IsNullOrWhiteSpace(recordPath);
        _recordingFile = recordPath;
        var title = string.IsNullOrWhiteSpace(deviceLabel) ? "Tela do aparelho" : deviceLabel;
        UpdateVisualState(running: true, recording: _isRecording, deviceLabel: title);

        if (embedded)
        {
            Visible = true;
            _placeholder.Headline = title;
            _placeholder.Subtext = "Iniciando transmissão da tela…";
            _placeholder.Visible = true;
        }

        var start = new ProcessStartInfo(scrcpyPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(scrcpyPath)!
        };
        start.ArgumentList.Add("--serial");
        start.ArgumentList.Add(serial);
        start.ArgumentList.Add("--stay-awake");
        start.ArgumentList.Add("--window-title");
        start.ArgumentList.Add(embedded ? $"DroidDeck-Host-{Environment.ProcessId}" : $"{title} - DroidDeck");

        // Configure PC-to-Android keyboard mode
        var kbMode = (settings.MirrorKeyboardMode ?? "sdk").Trim().ToLowerInvariant();
        if (kbMode == "uhid")
        {
            start.ArgumentList.Add("--keyboard=uhid");
        }
        else
        {
            start.ArgumentList.Add("--keyboard=sdk");
            start.ArgumentList.Add("--prefer-text");
        }

        if (embedded)
            start.ArgumentList.Add("--window-borderless");

        if (settings.MirrorMaxSize > 0)
        {
            start.ArgumentList.Add("--max-size");
            start.ArgumentList.Add(settings.MirrorMaxSize.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(settings.MirrorBitRate))
        {
            start.ArgumentList.Add("--video-bit-rate");
            start.ArgumentList.Add(settings.MirrorBitRate.Trim());
        }
        if (settings.MirrorMaxFps > 0)
        {
            start.ArgumentList.Add("--max-fps");
            start.ArgumentList.Add(settings.MirrorMaxFps.ToString(CultureInfo.InvariantCulture));
        }
        if (!settings.MirrorAudio)
            start.ArgumentList.Add("--no-audio");
        if (settings.MirrorTurnScreenOff)
            start.ArgumentList.Add("--turn-screen-off");
        if (!string.IsNullOrWhiteSpace(recordPath))
        {
            start.ArgumentList.Add("--record");
            start.ArgumentList.Add(recordPath);
        }

        _process = Process.Start(start);
        if (_process is null) throw new InvalidOperationException("Não foi possível iniciar o processo do scrcpy.");

        _process.EnableRaisingEvents = true;
        var currentProc = _process;
        _process.Exited += (_, _) =>
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (_process == currentProc)
                    {
                        DetachThreadInput();
                        _focusPoll.Stop();
                        _embeddedHwnd = IntPtr.Zero;
                        _isRecording = false;
                        UpdateKeyboardFocusVisual(false);
                        UpdateVisualState(running: false, recording: false);
                        _placeholder.Headline = "Espelhamento encerrado";
                        _placeholder.Subtext = "Clique em Espelhar tela para reconectar";
                        _placeholder.Visible = true;
                        RunningChanged?.Invoke(false);
                        if (!string.IsNullOrWhiteSpace(_recordingFile) && File.Exists(_recordingFile))
                            LogMessage?.Invoke("Gravação salva em " + _recordingFile);
                        _recordingFile = null;
                    }
                });
            }
            catch { }
        };

        RunningChanged?.Invoke(true);
        LogMessage?.Invoke(embedded
            ? $"scrcpy integrado iniciado para {title} ({serial}) · teclado {kbMode.ToUpperInvariant()}."
            : $"scrcpy em janela solta iniciado para {title} ({serial}) · teclado {kbMode.ToUpperInvariant()}.");

        if (!embedded) return;

        var pid = (uint)_process.Id;
        var hwnd = IntPtr.Zero;
        for (var i = 0; i < 80; i++)
        {
            if (_process.HasExited) break;
            hwnd = FindProcessWindow(pid);
            if (hwnd != IntPtr.Zero) break;
            await Task.Delay(100);
        }

        if (hwnd != IntPtr.Zero && !IsDisposed && !_viewport.IsDisposed && !_process.HasExited)
        {
            _embeddedHwnd = hwnd;
            var style = (ulong)GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU | WS_POPUP | WS_BORDER);
            style |= WS_CHILD | WS_VISIBLE | WS_TABSTOP;
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(unchecked((long)style)));
            SetParent(hwnd, _viewport.Handle);
            _placeholder.Visible = false;
            ResizeEmbeddedWindow();
            EnsureThreadInputAttached();
            FocusEmbeddedKeyboard(force: true);
            _focusPoll.Start();
        }
        else if (!_process.HasExited)
        {
            _placeholder.Headline = title;
            _placeholder.Subtext = "Tela aberta em janela separada";
        }
    }

    public void ResizeEmbeddedWindow()
    {
        if (_embeddedHwnd == IntPtr.Zero || !IsWindow(_embeddedHwnd) || _viewport.IsDisposed) return;
        var w = Math.Max(1, _viewport.ClientSize.Width);
        var h = Math.Max(1, _viewport.ClientSize.Height);
        MoveWindow(_embeddedHwnd, 0, 0, w, h, true);
        SetWindowPos(_embeddedHwnd, IntPtr.Zero, 0, 0, w, h, SWP_NOZORDER | SWP_FRAMECHANGED);
    }

    public void Stop()
    {
        _focusPoll.Stop();
        DetachThreadInput();
        _embeddedHwnd = IntPtr.Zero;
        _isRecording = false;
        if (_process is { HasExited: false } proc)
        {
            try
            {
                if (!proc.CloseMainWindow()) proc.Kill(true);
                else if (!proc.WaitForExit(1500)) proc.Kill(true);
            }
            catch { }
        }
        _process = null;
        if (!IsDisposed)
        {
            UpdateKeyboardFocusVisual(false);
            UpdateVisualState(running: false, recording: false);
            _placeholder.Headline = "Espelhamento parado";
            _placeholder.Subtext = "Clique em Espelhar tela para retomar";
            _placeholder.Visible = true;
            RunningChanged?.Invoke(false);
        }
    }

    private static IntPtr FindProcessWindow(uint targetPid)
    {
        var found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == targetPid && IsWindowVisible(hWnd))
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            _focusPoll.Dispose();
            Stop();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    // ==================== CUSTOM MACOS VECTOR CONTROLS ====================

    private static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class StudioStatusDot : Control
    {
        private Color _dotColor = StatusIdle;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color DotColor
        {
            get => _dotColor;
            set { _dotColor = value; Invalidate(); }
        }

        public StudioStatusDot()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(_dotColor);
            e.Graphics.FillEllipse(brush, 1f, 1f, Width - 2.5f, Height - 2.5f);
        }
    }

    private sealed class StudioBezelPanel : Panel
    {
        public StudioBezelPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = BgCanvas;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = CreateRoundedPath(rect, 16f);
            using var fill = new SolidBrush(Color.FromArgb(18, 18, 20));
            using var border = new Pen(Color.FromArgb(42, 42, 46), 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
        }
    }

    private sealed class StudioPlaceholderPanel : Panel
    {
        private string _headline = "Espelhamento integrado";
        private string _subtext = "Aguardando aparelho…";

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Headline { get => _headline; set { _headline = value; Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Subtext { get => _subtext; set { _subtext = value; Invalidate(); } }

        public StudioPlaceholderPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(18, 18, 20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var cx = Width / 2f;
            var cy = Height / 2f - 20f;

            var phoneRect = new RectangleF(cx - 22f, cy - 38f, 44f, 76f);
            using (var phonePath = CreateRoundedPath(phoneRect, 9f))
            using (var stroke = new Pen(Color.FromArgb(90, 90, 98), 1.6f))
            using (var fill = new SolidBrush(Color.FromArgb(28, 28, 32)))
            {
                g.FillPath(fill, phonePath);
                g.DrawPath(stroke, phonePath);
            }
            using (var cam = new SolidBrush(Color.FromArgb(100, 100, 110)))
                g.FillEllipse(cam, cx - 2f, phoneRect.Top + 6f, 4f, 4f);
            using (var pill = new Pen(Color.FromArgb(90, 90, 98), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(pill, cx - 8f, phoneRect.Bottom - 7f, cx + 8f, phoneRect.Bottom - 7f);

            using var fTitle = new Font("Segoe UI Semibold", 10f);
            using var fSub = new Font("Segoe UI", 8.75f);
            using var bTitle = new SolidBrush(Color.FromArgb(228, 228, 232));
            using var bSub = new SolidBrush(Color.FromArgb(148, 148, 158));
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };

            var textW = Math.Max(120f, Width - 32f);
            g.DrawString(_headline, fTitle, bTitle, new RectangleF(16f, phoneRect.Bottom + 16f, textW, 24f), sf);
            g.DrawString(_subtext, fSub, bSub, new RectangleF(16f, phoneRect.Bottom + 40f, textW, 38f), sf);
        }
    }

    private sealed class StudioDockPanel : Panel
    {
        private readonly FlowLayoutPanel _flow;

        public StudioDockPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = SurfaceWhite;
            Height = 42;
            Padding = new Padding(6, 4, 6, 4);

            _flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                WrapContents = false,
                AutoSize = true,
                BackColor = Color.Transparent
            };
            Controls.Add(_flow);
        }

        public void AddControls(Control[] controls)
        {
            _flow.Controls.AddRange(controls);
            var w = Padding.Horizontal;
            foreach (var c in controls) w += c.Width + c.Margin.Horizontal;
            Width = w;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = CreateRoundedPath(rect, 11f);
            using var fill = new SolidBrush(Color.FromArgb(244, 244, 246));
            using var border = new Pen(Color.FromArgb(226, 226, 231), 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
        }
    }

    private sealed class StudioIconButton : Control
    {
        private MirrorIconKind _iconKind;
        private bool _hovered;
        private bool _pressed;
        private bool _activeAlert;
        private bool _activeAccent;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public MirrorIconKind IconKind { get => _iconKind; set { _iconKind = value; Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool DangerHover { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowBorder { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ActiveAlert { get => _activeAlert; set { _activeAlert = value; Invalidate(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ActiveAccent { get => _activeAccent; set { _activeAccent = value; Invalidate(); } }

        public StudioIconButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = CreateRoundedPath(rect, 8f);

            Color fillColor;
            Color borderColor = Color.Transparent;
            Color inkColor = Color.FromArgb(38, 38, 42);

            if (_activeAlert)
            {
                fillColor = _pressed ? Color.FromArgb(254, 202, 202) : (_hovered ? Color.FromArgb(254, 226, 226) : Color.FromArgb(254, 242, 242));
                borderColor = Color.FromArgb(252, 165, 165);
                inkColor = StatusRecord;
            }
            else if (_activeAccent)
            {
                fillColor = Color.FromArgb(236, 253, 243);
                borderColor = Color.FromArgb(134, 239, 172);
                inkColor = Color.FromArgb(21, 128, 61);
            }
            else if (_pressed)
            {
                fillColor = DangerHover ? Color.FromArgb(254, 226, 226) : Color.FromArgb(228, 228, 232);
                borderColor = ShowBorder ? Color.FromArgb(212, 212, 218) : Color.Transparent;
                if (DangerHover) inkColor = StatusRecord;
            }
            else if (_hovered)
            {
                fillColor = DangerHover ? Color.FromArgb(254, 242, 242) : Color.FromArgb(236, 236, 240);
                borderColor = ShowBorder ? (DangerHover ? Color.FromArgb(252, 165, 165) : Color.FromArgb(212, 212, 218)) : Color.Transparent;
                if (DangerHover) inkColor = StatusRecord;
            }
            else
            {
                fillColor = ShowBorder ? SurfaceWhite : Color.Transparent;
                borderColor = ShowBorder ? Color.FromArgb(224, 224, 229) : Color.Transparent;
            }

            if (fillColor != Color.Transparent)
            {
                using var fill = new SolidBrush(fillColor);
                g.FillPath(fill, path);
            }
            if (borderColor != Color.Transparent)
            {
                using var pen = new Pen(borderColor, 1f);
                g.DrawPath(pen, path);
            }

            DrawIcon(g, _iconKind, Width / 2f, Height / 2f, inkColor);
        }

        private static void DrawIcon(Graphics g, MirrorIconKind kind, float cx, float cy, Color ink)
        {
            using var pen = new Pen(ink, 1.6f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            using var brush = new SolidBrush(ink);

            switch (kind)
            {
                case MirrorIconKind.Keyboard:
                    using (var kb = CreateRoundedPath(new RectangleF(cx - 7.5f, cy - 4.8f, 15f, 9.6f), 2.2f))
                        g.DrawPath(pen, kb);
                    g.FillEllipse(brush, cx - 4.8f, cy - 2.3f, 1.7f, 1.7f);
                    g.FillEllipse(brush, cx - 2.0f, cy - 2.3f, 1.7f, 1.7f);
                    g.FillEllipse(brush, cx + 0.8f, cy - 2.3f, 1.7f, 1.7f);
                    g.FillEllipse(brush, cx + 3.5f, cy - 2.3f, 1.7f, 1.7f);
                    g.DrawLine(pen, cx - 3.6f, cy + 2.0f, cx + 3.6f, cy + 2.0f);
                    break;

                case MirrorIconKind.Record:
                    g.DrawEllipse(pen, cx - 6.5f, cy - 6.5f, 13f, 13f);
                    using (var red = new SolidBrush(StatusRecord))
                        g.FillEllipse(red, cx - 3.2f, cy - 3.2f, 6.4f, 6.4f);
                    break;

                case MirrorIconKind.StopRecord:
                    g.DrawEllipse(pen, cx - 6.5f, cy - 6.5f, 13f, 13f);
                    using (var stopPath = CreateRoundedPath(new RectangleF(cx - 2.8f, cy - 2.8f, 5.6f, 5.6f), 1.2f))
                        g.FillPath(brush, stopPath);
                    break;

                case MirrorIconKind.Camera:
                    using (var body = CreateRoundedPath(new RectangleF(cx - 7f, cy - 4.2f, 14f, 9.6f), 2.2f))
                        g.DrawPath(pen, body);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - 3.2f, cy - 4.2f),
                        new PointF(cx - 2.0f, cy - 6.2f),
                        new PointF(cx + 2.0f, cy - 6.2f),
                        new PointF(cx + 3.2f, cy - 4.2f)
                    });
                    g.DrawEllipse(pen, cx - 2.4f, cy - 1.8f, 4.8f, 4.8f);
                    break;

                case MirrorIconKind.PopOut:
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - 1.5f, cy - 5.5f),
                        new PointF(cx - 5.5f, cy - 5.5f),
                        new PointF(cx - 5.5f, cy + 5.5f),
                        new PointF(cx + 5.5f, cy + 5.5f),
                        new PointF(cx + 5.5f, cy + 1.5f)
                    });
                    g.DrawLine(pen, cx - 0.5f, cy + 0.5f, cx + 5.5f, cy - 5.5f);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx + 1.5f, cy - 5.5f),
                        new PointF(cx + 5.5f, cy - 5.5f),
                        new PointF(cx + 5.5f, cy - 1.5f)
                    });
                    break;

                case MirrorIconKind.Close:
                    g.DrawLine(pen, cx - 4.6f, cy - 4.6f, cx + 4.6f, cy + 4.6f);
                    g.DrawLine(pen, cx + 4.6f, cy - 4.6f, cx - 4.6f, cy + 4.6f);
                    break;

                case MirrorIconKind.Back:
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx + 2.6f, cy - 5.4f),
                        new PointF(cx - 3.0f, cy),
                        new PointF(cx + 2.6f, cy + 5.4f)
                    });
                    break;

                case MirrorIconKind.Home:
                    g.DrawEllipse(pen, cx - 5.6f, cy - 5.6f, 11.2f, 11.2f);
                    break;

                case MirrorIconKind.Recents:
                    using (var sq = CreateRoundedPath(new RectangleF(cx - 5.2f, cy - 5.2f, 10.4f, 10.4f), 2.4f))
                        g.DrawPath(pen, sq);
                    break;

                case MirrorIconKind.VolumeDown:
                    DrawSpeaker(g, pen, cx - 2.0f, cy);
                    g.DrawArc(pen, cx + 0.4f, cy - 3.2f, 4.2f, 6.4f, -55, 110);
                    break;

                case MirrorIconKind.VolumeUp:
                    DrawSpeaker(g, pen, cx - 3.2f, cy);
                    g.DrawArc(pen, cx - 0.8f, cy - 3.0f, 3.8f, 6.0f, -55, 110);
                    g.DrawArc(pen, cx - 0.2f, cy - 5.2f, 6.8f, 10.4f, -55, 110);
                    break;

                case MirrorIconKind.Power:
                    g.DrawArc(pen, cx - 5.6f, cy - 5.2f, 11.2f, 11.2f, -55, 290);
                    g.DrawLine(pen, cx, cy - 6.6f, cx, cy - 0.8f);
                    break;
            }
        }

        private static void DrawSpeaker(Graphics g, Pen pen, float cx, float cy)
        {
            g.DrawPolygon(pen, new[]
            {
                new PointF(cx - 4.5f, cy - 2.2f),
                new PointF(cx - 2.0f, cy - 2.2f),
                new PointF(cx + 1.4f, cy - 5.0f),
                new PointF(cx + 1.4f, cy + 5.0f),
                new PointF(cx - 2.0f, cy + 2.2f),
                new PointF(cx - 4.5f, cy + 2.2f)
            });
        }
    }
}
