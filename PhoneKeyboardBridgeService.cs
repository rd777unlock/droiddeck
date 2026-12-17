using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace DeviceHub;

/// <summary>
/// Routes PC keyboard typing directly to the connected Android phone whenever:
/// 1) The user opens a text input / soft keyboard on the physical phone (auto IME detection), OR
/// 2) The user toggles direct typing via the UI or global hotkey Ctrl+Alt+K.
/// Pressing Esc always returns keyboard control immediately to Windows.
/// </summary>
internal sealed class PhoneKeyboardBridgeService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_BACK = 0x08;
    private const int VK_TAB = 0x09;
    private const int VK_RETURN = 0x0D;
    private const int VK_SPACE = 0x20;
    private const int VK_DELETE = 0x2E;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;
    private const int VK_HOME = 0x24;
    private const int VK_END = 0x23;
    private const int VK_CONTROL = 0x11;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_MENU = 0x12;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_SHIFT = 0x10;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_CAPITAL = 0x14;
    private const int VK_K = 0x4B;
    private const int VK_V = 0x56;
    private const int VK_A = 0x41;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int ptX;
        public int ptY;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);

    private readonly Func<AdbService?> _getAdb;
    private readonly Func<string?> _getSerial;
    private readonly Func<string> _getDeviceLabel;
    private readonly Func<bool> _isScrcpyFocused;
    private readonly Func<Point, bool> _isPointInMirror;
    private readonly Control _uiHost;
    private readonly LowLevelKeyboardProc _hookProc;
    private readonly LowLevelMouseProc _mouseHookProc;
    private readonly System.Windows.Forms.Timer _imeTimer = new() { Interval = 2400 };
    private readonly Channel<PhoneKeyOp> _queue = Channel.CreateBounded<PhoneKeyOp>(
        new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
    private readonly CancellationTokenSource _cts = new();
    private readonly KeyboardOverlayPill _overlay;

    private IntPtr _hookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private bool _autoEnabled = true;
    private bool _manualCapture;
    private bool _imeCapture;
    private bool _dismissedUntilImeClose;
    private bool _imePolling;
    private bool _disposed;

    public event Action<bool, string>? StateChanged;
    public event Action<string>? LogMessage;
    public event Action? ClickedInsideMirror;
    public event Action? ClickedOutsideMirror;

    public bool AutoEnabled => _autoEnabled;
    public bool IsCapturing => (_manualCapture || _imeCapture) && !string.IsNullOrWhiteSpace(_getSerial()) && !_isScrcpyFocused();
    public string ModeLabel => _manualCapture ? "Captura manual (Ctrl+Alt+K)" : (_imeCapture ? "Campo de texto detectado no celular" : (_autoEnabled ? "Pronto (automático ao digitar no celular)" : "Desativado"));

    private readonly record struct PhoneKeyOp(string Kind, string Value, int KeyCode = 0);

    public PhoneKeyboardBridgeService(
        Control uiHost,
        Func<AdbService?> getAdb,
        Func<string?> getSerial,
        Func<string> getDeviceLabel,
        Func<bool> isScrcpyFocused,
        Func<Point, bool>? isPointInMirror = null)
    {
        _uiHost = uiHost;
        _getAdb = getAdb;
        _getSerial = getSerial;
        _getDeviceLabel = getDeviceLabel;
        _isScrcpyFocused = isScrcpyFocused;
        _isPointInMirror = isPointInMirror ?? (_ => false);
        _hookProc = HookCallback;
        _mouseHookProc = MouseHookCallback;

        _overlay = new KeyboardOverlayPill();
        _overlay.ReleaseRequested += () => ReleaseCapture(dismissUntilImeCloses: true);

        InstallHook();
        _imeTimer.Tick += async (_, _) => await PollPhoneImeAsync();
        _imeTimer.Start();
        _ = Task.Run(DispatchWorkerAsync);
    }

    public void SetAutoEnabled(bool enabled)
    {
        _autoEnabled = enabled;
        if (!enabled)
        {
            _imeCapture = false;
            _dismissedUntilImeClose = false;
        }
        UpdateOverlayAndNotify();
    }

    public void ToggleManualCapture()
    {
        if (_manualCapture || _imeCapture)
        {
            ReleaseCapture(dismissUntilImeCloses: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(_getSerial()))
        {
            LogMessage?.Invoke("Conecte um celular Android para usar o teclado do PC nele.");
            return;
        }

        _manualCapture = true;
        _dismissedUntilImeClose = false;
        LogMessage?.Invoke("Teclado do PC conectado diretamente ao celular (pressione Esc para voltar ao PC).");
        UpdateOverlayAndNotify();
    }

    public void ReleaseCapture(bool dismissUntilImeCloses)
    {
        var wasCapturing = _manualCapture || _imeCapture;
        _manualCapture = false;
        _imeCapture = false;
        if (dismissUntilImeCloses) _dismissedUntilImeClose = true;
        while (_queue.Reader.TryRead(out _)) { }
        if (wasCapturing)
            LogMessage?.Invoke("Teclado devolvido ao PC.");
        UpdateOverlayAndNotify();
    }

    public void NotifyDeviceDisconnected()
    {
        _manualCapture = false;
        _imeCapture = false;
        _dismissedUntilImeClose = false;
        UpdateOverlayAndNotify();
    }

    private void InstallHook()
    {
        try
        {
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            var modHandle = curModule is not null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, modHandle, 0);
            _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, modHandle, 0);
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke("Aviso no hook de teclado: " + ex.Message);
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && (wParam == (IntPtr)WM_LBUTTONDOWN || wParam == (IntPtr)WM_RBUTTONDOWN))
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var pt = new Point(info.ptX, info.ptY);
                if (_isPointInMirror(pt))
                {
                    // Clicou na tela do Android -> scrcpy assume teclado nativamente sem duplicar captura ADB
                    _manualCapture = false;
                    _imeCapture = false;
                    _dismissedUntilImeClose = true;
                    BeginUi(() =>
                    {
                        UpdateOverlayAndNotify();
                        ClickedInsideMirror?.Invoke();
                    });
                }
                else
                {
                    // Clicou em qualquer lugar do PC -> devolve teclado IMEDIATAMENTE para o PC
                    var needRelease = _manualCapture || _imeCapture || _isScrcpyFocused();
                    _manualCapture = false;
                    _imeCapture = false;
                    _dismissedUntilImeClose = true;
                    while (_queue.Reader.TryRead(out _)) { }
                    if (needRelease)
                    {
                        BeginUi(() =>
                        {
                            UpdateOverlayAndNotify();
                            ClickedOutsideMirror?.Invoke();
                        });
                    }
                }
            }
        }
        catch { }
        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private async Task PollPhoneImeAsync()
    {
        if (_disposed || _imePolling) return;
        if (!_autoEnabled) return;
        var adb = _getAdb();
        var serial = _getSerial();
        if (adb is null || string.IsNullOrWhiteSpace(serial))
        {
            if (_imeCapture)
            {
                _imeCapture = false;
                UpdateOverlayAndNotify();
            }
            return;
        }

        // If user is already typing inside embedded scrcpy, let scrcpy handle keys natively without double capture
        if (_isScrcpyFocused())
        {
            if (_imeCapture)
            {
                _imeCapture = false;
                UpdateOverlayAndNotify();
            }
            return;
        }

        _imePolling = true;
        try
        {
            var res = await adb.ShellAsync(serial, "dumpsys input_method | grep -E 'mInputShown|isInputViewShown'", TimeSpan.FromSeconds(3), _cts.Token);
            if (!res.Success) return;
            var text = res.Output;
            var imeShown = Regex.IsMatch(text, @"(mInputShown|isInputViewShown)\s*=\s*true", RegexOptions.IgnoreCase);

            if (!imeShown)
            {
                _dismissedUntilImeClose = false;
                if (_imeCapture)
                {
                    _imeCapture = false;
                    UpdateOverlayAndNotify();
                }
            }
            else if (!_dismissedUntilImeClose && !_imeCapture && !_manualCapture)
            {
                _imeCapture = true;
                LogMessage?.Invoke("Campo de texto detectado no celular — teclado do PC pronto (Esc devolve ao PC).");
                UpdateOverlayAndNotify();
            }
        }
        catch { }
        finally { _imePolling = false; }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var vk = (int)info.vkCode;
                var ctrlDown = IsDown(VK_CONTROL) || IsDown(VK_LCONTROL) || IsDown(VK_RCONTROL);
                var altDown = IsDown(VK_MENU) || IsDown(VK_LMENU) || IsDown(VK_RMENU);
                var winDown = IsDown(VK_LWIN) || IsDown(VK_RWIN);

                // Global toggle hotkey: Ctrl + Alt + K
                if (ctrlDown && altDown && vk == VK_K)
                {
                    BeginUi(() => ToggleManualCapture());
                    return (IntPtr)1;
                }

                if (IsCapturing)
                {
                    // Esc immediately & synchronously releases keyboard back to Windows
                    if (vk == VK_ESCAPE)
                    {
                        _manualCapture = false;
                        _imeCapture = false;
                        _dismissedUntilImeClose = true;
                        while (_queue.Reader.TryRead(out _)) { }
                        BeginUi(() => UpdateOverlayAndNotify());
                        return (IntPtr)1;
                    }

                    // Never swallow Windows system chords (Win+*, Alt+Tab, Ctrl+Alt+Del)
                    if (winDown || (altDown && !ctrlDown))
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);

                    // Ignore pure modifier presses
                    if (vk is VK_SHIFT or VK_LSHIFT or VK_RSHIFT or VK_CONTROL or VK_LCONTROL or VK_RCONTROL or VK_MENU or VK_LMENU or VK_RMENU or VK_CAPITAL)
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);

                    if (ctrlDown && !altDown)
                    {
                        if (vk == VK_V)
                        {
                            BeginUi(EnqueuePcClipboardPaste);
                            return (IntPtr)1;
                        }
                        if (vk == VK_A)
                        {
                            _queue.Writer.TryWrite(new PhoneKeyOp("selectall", ""));
                            return (IntPtr)1;
                        }
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    // Map navigation & editing keys directly to Android KeyEvents
                    int? androidKey = vk switch
                    {
                        VK_RETURN => 66,
                        VK_BACK => 67,
                        VK_DELETE => 112,
                        VK_TAB => 61,
                        VK_UP => 19,
                        VK_DOWN => 20,
                        VK_LEFT => 21,
                        VK_RIGHT => 22,
                        VK_HOME => 122,
                        VK_END => 123,
                        _ => null
                    };
                    if (androidKey is { } kc)
                    {
                        _queue.Writer.TryWrite(new PhoneKeyOp("key", "", kc));
                        return (IntPtr)1;
                    }

                    // Translate character using active Windows keyboard layout (supports PT-BR ABNT2 & dead keys!)
                    var translated = TranslateVkToText(info.vkCode, info.scanCode);
                    if (!string.IsNullOrEmpty(translated))
                    {
                        _queue.Writer.TryWrite(new PhoneKeyOp("text", translated));
                        return (IntPtr)1;
                    }

                    // Consume dead-key prefix silently so it does not leak to Windows
                    if (translated is not null)
                        return (IntPtr)1;
                }
            }
        }
        catch
        {
            // Never let a low-level keyboard hook throw into Windows
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private void EnqueuePcClipboardPaste()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var txt = Clipboard.GetText();
                if (!string.IsNullOrEmpty(txt))
                    _queue.Writer.TryWrite(new PhoneKeyOp("paste", txt));
            }
        }
        catch { }
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static string? TranslateVkToText(uint vkCode, uint scanCode)
    {
        var keyState = new byte[256];
        if (IsDown(VK_SHIFT) || IsDown(VK_LSHIFT) || IsDown(VK_RSHIFT)) keyState[VK_SHIFT] = 0x80;
        if ((GetKeyState(VK_CAPITAL) & 0x0001) != 0) keyState[VK_CAPITAL] = 0x01;
        // Support AltGr (Ctrl + Right Alt) for symbols like /, ?, ° on ABNT2
        if (IsDown(VK_RMENU) || (IsDown(VK_CONTROL) && IsDown(VK_MENU)))
        {
            keyState[VK_CONTROL] = 0x80;
            keyState[VK_MENU] = 0x80;
        }

        var fg = GetForegroundWindow();
        var tid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0u;
        var hkl = GetKeyboardLayout(tid);
        var sb = new StringBuilder(8);
        var rc = ToUnicodeEx(vkCode, scanCode, keyState, sb, sb.Capacity, 0, hkl);
        if (rc < 0) return ""; // Dead key stored cleanly for next vowel (e.g., ´ + e = é)
        if (rc > 0) return sb.ToString(0, rc);
        return null;
    }

    private async Task DispatchWorkerAsync()
    {
        var asciiBatch = new StringBuilder();
        var reader = _queue.Reader;
        try
        {
            while (await reader.WaitToReadAsync(_cts.Token))
            {
                while (reader.TryRead(out var op))
                {
                    try
                    {
                        if (op.Kind == "text" && IsSimpleAscii(op.Value))
                        {
                            asciiBatch.Append(op.Value);
                            // Brief coalesce window to batch fast typing into one ADB call
                            await Task.Delay(22, _cts.Token);
                            while (reader.TryPeek(out var next) && next.Kind == "text" && IsSimpleAscii(next.Value) && asciiBatch.Length < 48)
                            {
                                reader.TryRead(out var more);
                                asciiBatch.Append(more.Value);
                            }
                            await FlushAsciiAsync(asciiBatch.ToString());
                            asciiBatch.Clear();
                        }
                        else
                        {
                            if (asciiBatch.Length > 0)
                            {
                                await FlushAsciiAsync(asciiBatch.ToString());
                                asciiBatch.Clear();
                            }
                            await ExecuteSingleOpAsync(op);
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch
                    {
                        asciiBatch.Clear();
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static bool IsSimpleAscii(string s)
    {
        foreach (var ch in s)
        {
            if (ch < 0x20 || ch > 0x7E) return false;
        }
        return s.Length > 0;
    }

    private async Task FlushAsciiAsync(string text)
    {
        var adb = _getAdb();
        var serial = _getSerial();
        if (adb is null || string.IsNullOrWhiteSpace(serial) || string.IsNullOrEmpty(text)) return;

        // ADB `input text` uses %s for spaces and needs shell quoting for special characters
        var escaped = EscapeForAdbInputText(text);
        await adb.ShellAsync(serial, $"input text {AdbService.QuoteShell(escaped)}", TimeSpan.FromSeconds(6), _cts.Token);
    }

    private static string EscapeForAdbInputText(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (ch == ' ') sb.Append("%s");
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private async Task ExecuteSingleOpAsync(PhoneKeyOp op)
    {
        var adb = _getAdb();
        var serial = _getSerial();
        if (adb is null || string.IsNullOrWhiteSpace(serial)) return;

        switch (op.Kind)
        {
            case "key":
                await adb.SendKeyEventAsync(serial, op.KeyCode, _cts.Token);
                break;
            case "selectall":
                await adb.ShellAsync(serial, "input keycombination 113 29", TimeSpan.FromSeconds(5), _cts.Token);
                break;
            case "text":
            case "paste":
                await InjectUnicodeTextAsync(adb, serial, op.Value);
                break;
        }
    }

    private async Task InjectUnicodeTextAsync(AdbService adb, string serial, string text)
    {
        // Use Android clipboard + KEYCODE_PASTE (279) for accented PT-BR chars (ç, á, é, ã, ô) and Ctrl+V
        var setClip = await adb.ShellAsync(serial, $"cmd clipboard set-text {AdbService.QuoteShell(text)}", TimeSpan.FromSeconds(6), _cts.Token);
        if (setClip.Success
            && !setClip.Combined.Contains("Error", StringComparison.OrdinalIgnoreCase)
            && !setClip.Combined.Contains("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            await adb.SendKeyEventAsync(serial, 279, _cts.Token);
            return;
        }
        // Fallback: ASCII transliteration if device blocks cmd clipboard
        var fallback = StripDiacritics(text);
        if (!string.IsNullOrEmpty(fallback))
            await FlushAsciiAsync(fallback);
    }

    private static string StripDiacritics(string s)
    {
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark && ch >= 0x20 && ch <= 0x7E)
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private void UpdateOverlayAndNotify()
    {
        BeginUi(() =>
        {
            var active = IsCapturing;
            var label = _getDeviceLabel();
            if (active)
                _overlay.ShowForDevice(label, _manualCapture ? "Manual · Esc volta ao PC" : "Automático · Esc volta ao PC");
            else
                _overlay.HideOverlay();

            StateChanged?.Invoke(active, ModeLabel);
        });
    }

    private void BeginUi(Action action)
    {
        if (_disposed || _uiHost.IsDisposed) return;
        try
        {
            if (_uiHost.InvokeRequired) _uiHost.BeginInvoke(action);
            else action();
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _queue.Writer.TryComplete(); } catch { }
        try { _cts.Cancel(); } catch { }
        try { _imeTimer.Stop(); _imeTimer.Dispose(); } catch { }
        if (_hookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_hookId); } catch { }
            _hookId = IntPtr.Zero;
        }
        if (_mouseHookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_mouseHookId); } catch { }
            _mouseHookId = IntPtr.Zero;
        }
        try { _overlay.Dispose(); } catch { }
    }

    /// <summary>
    /// Subtle, non-focus-stealing macOS-style floating pill at top-center of screen
    /// showing when the PC keyboard is actively typing into the connected smartphone.
    /// </summary>
    private sealed class KeyboardOverlayPill : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private string _title = "Teclado no celular";
        private string _hint = "Esc volta ao PC";

        public event Action? ReleaseRequested;

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public KeyboardOverlayPill()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(24, 24, 27);
            Size = new Size(344, 38);
            Cursor = Cursors.Hand;
            Click += (_, _) => ReleaseRequested?.Invoke();
        }

        public void ShowForDevice(string deviceName, string hint)
        {
            _title = $"Teclado → {deviceName}";
            _hint = hint;
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + 14);
            UpdateRoundedRegion();
            if (!Visible) Show();
            Invalidate();
        }

        public void HideOverlay()
        {
            if (Visible) Hide();
        }

        private void UpdateRoundedRegion()
        {
            using var path = new GraphicsPath();
            var r = Height;
            path.AddArc(0, 0, r, r, 90, 180);
            path.AddArc(Width - r, 0, r, r, 270, 180);
            path.CloseFigure();
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using var bg = new SolidBrush(Color.FromArgb(24, 24, 27));
            g.FillRectangle(bg, ClientRectangle);

            using var dot = new SolidBrush(Color.FromArgb(34, 197, 94));
            g.FillEllipse(dot, 14, 15, 8, 8);

            using var fTitle = new Font("Segoe UI Semibold", 8.75f);
            using var fHint = new Font("Segoe UI", 8f);
            using var bWhite = new SolidBrush(Color.White);
            using var bMuted = new SolidBrush(Color.FromArgb(161, 161, 170));

            g.DrawString(_title, fTitle, bWhite, new RectangleF(28, 10, 186, 20));
            using var sfRight = new StringFormat { Alignment = StringAlignment.Far };
            g.DrawString(_hint, fHint, bMuted, new RectangleF(206, 11, Width - 220, 18), sfRight);
        }
    }
}
