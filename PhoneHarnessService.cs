using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DeviceHub;

internal sealed record HarnessNode(
    int Index,
    string Text,
    string Desc,
    string ResourceId,
    string ClassName,
    bool Clickable,
    int X,
    int Y,
    int W,
    int H)
{
    public string Label => !string.IsNullOrWhiteSpace(Text) ? Text : Desc;
}

internal sealed record MdnsServiceInfo(string Serial, string Kind, string Endpoint);

internal sealed record HarnessStepEvent(int Step, string Action, string Detail, bool IsDone = false, bool IsError = false);

internal sealed class PhoneHarnessService : IDisposable
{
    private static readonly Dictionary<string, string> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = "ENTER", ["return"] = "ENTER", ["tab"] = "TAB", ["space"] = "SPACE",
        ["delete"] = "DEL", ["backspace"] = "DEL", ["escape"] = "ESCAPE", ["esc"] = "ESCAPE",
        ["home"] = "HOME", ["back"] = "BACK", ["recents"] = "APP_SWITCH", ["menu"] = "MENU",
        ["up"] = "DPAD_UP", ["down"] = "DPAD_DOWN", ["left"] = "DPAD_LEFT",
        ["right"] = "DPAD_RIGHT", ["power"] = "POWER", ["volumeup"] = "VOLUME_UP",
        ["volumedown"] = "VOLUME_DOWN", ["search"] = "SEARCH"
    };

    private static readonly Dictionary<string, string[]> KnownAppIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tiktok"] = ["com.zhiliaoapp.musically", "com.ss.android.ugc.trill"],
        ["x"] = ["com.twitter.android"],
        ["twitter"] = ["com.twitter.android"],
        ["threads"] = ["com.instagram.barcelona"],
        ["facebook"] = ["com.facebook.katana", "com.facebook.lite"],
        ["messenger"] = ["com.facebook.orca"],
        ["whatsapp"] = ["com.whatsapp", "com.whatsapp.w4b"],
        ["instagram"] = ["com.instagram.android"],
        ["youtube"] = ["com.google.android.youtube"],
        ["chrome"] = ["com.android.chrome"],
        ["gmail"] = ["com.google.android.gm"],
        ["playstore"] = ["com.android.vending"],
        ["googleplay"] = ["com.android.vending"],
        ["uber"] = ["com.ubercab"],
        ["ubereats"] = ["com.ubercab.eats"],
        ["amazon"] = ["com.amazon.mShop.android.shopping"],
        ["maps"] = ["com.google.android.apps.maps"],
        ["googlemaps"] = ["com.google.android.apps.maps"],
        ["messages"] = ["com.google.android.apps.messaging", "com.samsung.android.messaging"],
        ["phone"] = ["com.google.android.dialer", "com.samsung.android.dialer", "com.android.dialer"],
        ["clock"] = ["com.google.android.deskclock", "com.sec.android.app.clockpackage", "com.android.deskclock"],
        ["settings"] = ["com.android.settings"],
        ["configuracoes"] = ["com.android.settings"],
        ["files"] = ["com.google.android.documentsui", "com.sec.android.app.myfiles", "com.android.documentsui"],
        ["camera"] = ["com.sec.android.app.camera", "com.google.android.GoogleCamera", "com.android.camera"],
        ["spotify"] = ["com.spotify.music"],
        ["telegram"] = ["org.telegram.messenger"]
    };

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private bool? _supportsMotionEvent;

    public PhoneHarnessService()
    {
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DroidDeck-PhoneHarness", "2.1"));
    }

    // === SCREEN STATE & GATE (from phone-harness/android.py) ===
    public async Task<(bool Awake, bool Locked)> GetScreenStatusAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var powerTask = adb.ShellAsync(serial, "dumpsys power | grep -m1 mWakefulness=", TimeSpan.FromSeconds(10), ct);
        var windowTask = adb.ShellAsync(serial, "dumpsys window | grep -m1 isKeyguardShowing", TimeSpan.FromSeconds(10), ct);
        await Task.WhenAll(powerTask, windowTask);
        var awake = (await powerTask).Output.Contains("Awake", StringComparison.OrdinalIgnoreCase);
        var locked = (await windowTask).Output.Contains("isKeyguardShowing=true", StringComparison.OrdinalIgnoreCase);
        return (awake, locked);
    }

    public async Task EnsureUnlockedAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var (awake, locked) = await GetScreenStatusAsync(adb, serial, ct);
        if (!awake)
        {
            await adb.ShellAsync(serial, "input keyevent KEYCODE_WAKEUP", TimeSpan.FromSeconds(8), ct);
            await Task.Delay(450, ct);
            (awake, locked) = await GetScreenStatusAsync(adb, serial, ct);
        }
        if (locked)
            throw new InvalidOperationException("O aparelho Android está bloqueado. Desbloqueie com PIN/biometria e tente novamente (o harness nunca digita senhas).");
    }

    public async Task<(int Width, int Height)> GetScreenBoundsAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var disp = await adb.ShellAsync(serial, "dumpsys window displays", TimeSpan.FromSeconds(12), ct);
        var m = Regex.Match(disp.Output, @"Display: mDisplayId=0\b[^\n]*\n[^\n]*\bcur=(\d+)x(\d+)");
        if (!m.Success)
        {
            var wm = await adb.ShellAsync(serial, "wm size", TimeSpan.FromSeconds(10), ct);
            m = Regex.Match(wm.Output, @"Override size:\s*(\d+)x(\d+)");
            if (!m.Success) m = Regex.Match(wm.Output, @"Physical size:\s*(\d+)x(\d+)");
        }
        if (m.Success && int.TryParse(m.Groups[1].Value, out var w) && int.TryParse(m.Groups[2].Value, out var h))
            return (w, h);
        return (1080, 2400);
    }

    public async Task<string> GetCurrentAppAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var res = await adb.ShellAsync(serial, "dumpsys activity activities", TimeSpan.FromSeconds(15), ct);
        var m = Regex.Match(res.Output, @"topResumedActivity=ActivityRecord\{[^}]*?\bu\d+ ([\w.]+)/");
        if (!m.Success) m = Regex.Match(res.Output, @"mResumedActivity: ActivityRecord\{[^}]*?\bu\d+ ([\w.]+)/");
        return m.Success ? m.Groups[1].Value : "";
    }

    public Task KeepAwakePokeAsync(AdbService adb, string serial, CancellationToken ct = default)
        => adb.ShellAsync(serial, "input keyevent KEYCODE_UNKNOWN", TimeSpan.FromSeconds(8), ct);

    // === ACCESSIBILITY TREE (uiautomator dump /dev/tty) ===
    public async Task<IReadOnlyList<HarnessNode>> GetUiTreeAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        string? xmlText = null;
        string lastError = "empty dump";

        for (var attempt = 0; attempt < 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var res = await adb.RunForDeviceAsync(serial, new[] { "exec-out", "uiautomator", "dump", "/dev/tty" }, TimeSpan.FromSeconds(25), ct);
            var combined = res.Output;
            var start = combined.IndexOf("<?xml", StringComparison.Ordinal);
            if (start >= 0)
            {
                var end = combined.LastIndexOf('>');
                if (end > start)
                {
                    xmlText = combined[start..(end + 1)];
                    break;
                }
            }
            lastError = res.Combined.Trim();
            if (lastError.Contains("idle", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A árvore de acessibilidade está ocupada nesta tela (vídeo ou animação contínua). Tente novamente após pausar a animação.");
            await Task.Delay(450 * (attempt + 1), ct);
        }

        if (xmlText is null)
            throw new InvalidOperationException($"uiautomator dump falhou: {lastError}");

        var doc = XDocument.Parse(xmlText);
        var nodes = new List<HarnessNode>();
        var idx = 0;
        foreach (var el in doc.Descendants("node"))
        {
            var bounds = el.Attribute("bounds")?.Value ?? "";
            var m = Regex.Match(bounds, @"\[(\d+),(\d+)\]\[(\d+),(\d+)\]");
            if (!m.Success) continue;
            var x1 = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var y1 = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var x2 = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            var y2 = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            var text = el.Attribute("text")?.Value ?? "";
            var desc = el.Attribute("content-desc")?.Value ?? "";
            var resId = el.Attribute("resource-id")?.Value ?? "";
            var cls = el.Attribute("class")?.Value ?? "";
            var clickable = string.Equals(el.Attribute("clickable")?.Value, "true", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(desc) && !clickable) continue;
            if (x2 - x1 <= 0 || y2 - y1 <= 0) continue;

            nodes.Add(new HarnessNode(++idx, text, desc, resId, cls, clickable, (x1 + x2) / 2, (y1 + y2) / 2, x2 - x1, y2 - y1));
        }
        return nodes;
    }

    // === INPUT HELPERS ===
    public async Task TapAsync(AdbService adb, string serial, int x, int y, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        await adb.ShellAsync(serial, $"input tap {x} {y}", TimeSpan.FromSeconds(10), ct);
    }

    public async Task LongPressAsync(AdbService adb, string serial, int x, int y, int durationMs = 800, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        await adb.ShellAsync(serial, $"input swipe {x} {y} {x} {y} {Math.Clamp(durationMs, 200, 4000)}", TimeSpan.FromSeconds(12), ct);
    }

    public async Task<HarnessNode> TapTextOrUiAsync(AdbService adb, string serial, string query, bool exact = false, CancellationToken ct = default)
    {
        var nodes = await GetUiTreeAsync(adb, serial, ct);
        var q = query.Trim();
        var match = nodes.FirstOrDefault(n => MatchesNode(n, q, exact));
        if (match is null)
        {
            var visible = string.Join(", ", nodes.Where(n => !string.IsNullOrWhiteSpace(n.Label)).Select(n => n.Label).Distinct().Take(12));
            throw new InvalidOperationException($"Elemento '{query}' não encontrado na tela. Visíveis: {visible}");
        }
        await TapAsync(adb, serial, match.X, match.Y, ct);
        return match;
    }

    public async Task TypeTextAsync(AdbService adb, string serial, string text, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) await adb.ShellAsync(serial, "input keyevent KEYCODE_ENTER", TimeSpan.FromSeconds(8), ct);
            var chunk = lines[i];
            if (chunk.Length == 0) continue;
            var encoded = chunk.Replace(" ", "%s");
            await adb.ShellAsync(serial, "input text " + AdbService.QuoteShell(encoded), TimeSpan.FromSeconds(15), ct);
        }
    }

    public async Task PressKeyAsync(AdbService adb, string serial, string keyName, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        var key = keyName.Trim().ToLowerInvariant();
        if (!KeyMap.TryGetValue(key, out var code))
        {
            if (key.Length == 1 && char.IsLetterOrDigit(key[0])) code = key.ToUpperInvariant();
            else throw new InvalidOperationException($"Tecla '{keyName}' não suportada no Android.");
        }
        await adb.ShellAsync(serial, $"input keyevent KEYCODE_{code}", TimeSpan.FromSeconds(10), ct);
    }

    // No-fling precision scroll (exact port of phone-harness motionevent scroll)
    public async Task ScrollAsync(AdbService adb, string serial, string direction = "down", double amount = 0.45, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        var (w, h) = await GetScreenBoundsAsync(adb, serial, ct);
        var cx = w / 2;
        var cy = h / 2;
        var distY = (int)(h * Math.Clamp(amount, 0.15, 0.75));
        var distX = (int)(w * Math.Clamp(amount, 0.15, 0.75));

        int x1 = cx, y1 = cy, x2 = cx, y2 = cy;
        switch (direction.Trim().ToLowerInvariant())
        {
            case "down": y1 = cy + distY / 2; y2 = cy - distY / 2; break;
            case "up": y1 = cy - distY / 2; y2 = cy + distY / 2; break;
            case "right": x1 = cx + distX / 2; x2 = cx - distX / 2; break;
            case "left": x1 = cx - distX / 2; x2 = cx + distX / 2; break;
            default: y1 = cy + distY / 2; y2 = cy - distY / 2; break;
        }
        x1 = Math.Clamp(x1, (int)(w * 0.08), (int)(w * 0.92));
        x2 = Math.Clamp(x2, (int)(w * 0.08), (int)(w * 0.92));
        y1 = Math.Clamp(y1, (int)(h * 0.08), (int)(h * 0.92));
        y2 = Math.Clamp(y2, (int)(h * 0.08), (int)(h * 0.92));

        if (_supportsMotionEvent != false)
        {
            const int steps = 6;
            var moves = Enumerable.Range(1, steps)
                .Select(i => $"input motionevent MOVE {x1 + (x2 - x1) * i / steps} {y1 + (y2 - y1) * i / steps}");
            var cmd = $"input motionevent DOWN {x1} {y1} && {string.Join(" && ", moves)} && sleep 0.18 && input motionevent UP {x2} {y2}";
            var res = await adb.ShellAsync(serial, cmd, TimeSpan.FromSeconds(15), ct);
            if (res.Success) { _supportsMotionEvent = true; return; }
            _supportsMotionEvent = false;
        }

        await adb.ShellAsync(serial, $"input swipe {x1} {y1} {x2} {y2} 750", TimeSpan.FromSeconds(12), ct);
    }

    public async Task SwipeAsync(AdbService adb, string serial, string direction = "up", double distance = 0.45, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        var (w, h) = await GetScreenBoundsAsync(adb, serial, ct);
        var cx = w / 2;
        var cy = h / 2;
        var dy = (int)(h * Math.Clamp(distance, 0.2, 0.75) / 2);
        var dx = (int)(w * Math.Clamp(distance, 0.2, 0.75) / 2);
        int x1 = cx, y1 = cy, x2 = cx, y2 = cy;
        switch (direction.Trim().ToLowerInvariant())
        {
            case "up": y1 = cy + dy; y2 = cy - dy; break;
            case "down": y1 = cy - dy; y2 = cy + dy; break;
            case "left": x1 = cx + dx; x2 = cx - dx; break;
            case "right": x1 = cx - dx; x2 = cx + dx; break;
        }
        await adb.ShellAsync(serial, $"input swipe {x1} {y1} {x2} {y2} 280", TimeSpan.FromSeconds(10), ct);
    }

    // Smart human-name app launch (exact port of phone-harness _apps_launch)
    public async Task<string> OpenAppByNameAsync(AdbService adb, string serial, string name, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(adb, serial, ct);
        var pkgs = (await adb.ListPackagesAsync(serial, includeSystem: true, ct)).Select(p => p.PackageName).ToList();
        var want = Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "");
        var pkg = pkgs.FirstOrDefault(p => p.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (pkg is null && KnownAppIds.TryGetValue(want, out var candidates))
            pkg = candidates.FirstOrDefault(c => pkgs.Contains(c, StringComparer.OrdinalIgnoreCase));
        if (pkg is null && want.Length > 0)
            pkg = pkgs.Where(p => p.Replace(".", "").Contains(want, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Length).FirstOrDefault();

        if (pkg is null)
            throw new InvalidOperationException($"Nenhum aplicativo instalado corresponde a '{name}'.");

        var resolve = await adb.ShellAsync(serial, $"cmd package resolve-activity --brief -c android.intent.category.LAUNCHER {AdbService.QuoteShell(pkg)}", TimeSpan.FromSeconds(12), ct);
        var comp = resolve.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Reverse()
            .FirstOrDefault(l => l.Contains('/'));
        if (comp is not null)
        {
            var start = await adb.ShellAsync(serial, $"am start -W -n {AdbService.QuoteShell(comp)}", TimeSpan.FromSeconds(15), ct);
            if (start.Success) return pkg;
        }
        await adb.LaunchAppAsync(serial, pkg, ct);
        return pkg;
    }

    // === mDNS WIRELESS DISCOVERY (from phone-harness/android.py) ===
    public async Task<IReadOnlyList<MdnsServiceInfo>> DiscoverMdnsAsync(AdbService adb, CancellationToken ct = default)
    {
        var res = await adb.RunAsync(new[] { "mdns", "services" }, TimeSpan.FromSeconds(10), ct);
        var list = new List<MdnsServiceInfo>();
        foreach (var line in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Contains('\t') ? line.Split('\t', StringSplitOptions.RemoveEmptyEntries) : line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            var svc = parts[1];
            var kind = svc.Contains("_adb-tls-pairing", StringComparison.OrdinalIgnoreCase) ? "pairing"
                : svc.Contains("_adb-tls-connect", StringComparison.OrdinalIgnoreCase) ? "connect" : "";
            if (kind.Length == 0) continue;
            var m = Regex.Match(parts[0], @"adb-(.+)-[^-]+$");
            var serial = m.Success ? m.Groups[1].Value : parts[0];
            list.Add(new MdnsServiceInfo(serial, kind, parts[2].Trim()));
        }
        return list;
    }

    // === AUTONOMOUS PHONE-HARNESS AGENT LOOP ===
    public async Task RunAutonomousTaskAsync(
        AdbService adb,
        string serial,
        string goal,
        string llmEndpointUrl,
        string apiKey,
        string modelName,
        int maxSteps,
        Action<HarnessStepEvent> onStep,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(goal)) throw new InvalidOperationException("Informe um objetivo para o agente autônomo.");
        var history = new List<string>();
        var stepsLimit = Math.Clamp(maxSteps, 1, 25);

        for (var step = 1; step <= stepsLimit; step++)
        {
            ct.ThrowIfCancellationRequested();
            onStep(new HarnessStepEvent(step, "read", "Lendo tela e árvore de acessibilidade do Android…"));

            var currentApp = "";
            try { currentApp = await GetCurrentAppAsync(adb, serial, ct); } catch { }
            var nodes = await GetUiTreeAsync(adb, serial, ct);

            var compactTree = string.Join("\n", nodes.Take(65).Select(n =>
            {
                var idShort = n.ResourceId.Contains('/') ? n.ResourceId[(n.ResourceId.IndexOf('/') + 1)..] : n.ResourceId;
                var parts = new List<string> { $"#{n.Index}" };
                if (!string.IsNullOrWhiteSpace(n.Text)) parts.Add($"text=\"{Truncate(n.Text, 48)}\"");
                if (!string.IsNullOrWhiteSpace(n.Desc)) parts.Add($"desc=\"{Truncate(n.Desc, 48)}\"");
                if (!string.IsNullOrWhiteSpace(idShort)) parts.Add($"id=\"{idShort}\"");
                if (n.Clickable) parts.Add("clickable");
                parts.Add($"@({n.X},{n.Y})");
                return string.Join(" ", parts);
            }));

            var prompt =
                $"Objetivo do usuário: {goal}\n" +
                $"App atual em primeiro plano: {(string.IsNullOrWhiteSpace(currentApp) ? "desconhecido" : currentApp)}\n" +
                $"Passos anteriores:\n{(history.Count == 0 ? "(nenhum ainda)" : string.Join("\n", history.TakeLast(6)))}\n\n" +
                $"Elementos visíveis na tela (árvore de acessibilidade):\n{compactTree}\n\n" +
                "Responda APENAS com um objeto JSON válido (sem markdown) escolhendo UMA ação:\n" +
                "{\"action\":\"open_app\",\"app\":\"nome_ou_pacote\",\"reason\":\"...\"}\n" +
                "{\"action\":\"tap_node\",\"index\":12,\"reason\":\"...\"}\n" +
                "{\"action\":\"tap\",\"x\":540,\"y\":1200,\"reason\":\"...\"}\n" +
                "{\"action\":\"type_text\",\"text\":\"texto\",\"reason\":\"...\"}\n" +
                "{\"action\":\"press\",\"key\":\"enter|back|home|recents\",\"reason\":\"...\"}\n" +
                "{\"action\":\"scroll\",\"direction\":\"down|up|left|right\",\"reason\":\"...\"}\n" +
                "{\"action\":\"swipe\",\"direction\":\"up|down|left|right\",\"reason\":\"...\"}\n" +
                "{\"action\":\"wait\",\"ms\":1200,\"reason\":\"...\"}\n" +
                "{\"action\":\"done\",\"summary\":\"resumo do que foi concluído\"}";

            var rawReply = await AskLlmJsonAsync(llmEndpointUrl, apiKey, modelName, prompt, ct);
            using var doc = ParseFirstJsonObject(rawReply);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var a) ? (a.GetString() ?? "").ToLowerInvariant() : "";
            var reason = root.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";

            switch (action)
            {
                case "done":
                    var summary = root.TryGetProperty("summary", out var s) ? s.GetString() ?? "Tarefa concluída." : "Tarefa concluída.";
                    onStep(new HarnessStepEvent(step, "done", summary, IsDone: true));
                    return;

                case "open_app":
                    var app = root.TryGetProperty("app", out var ap) ? ap.GetString() ?? "" : "";
                    var launched = await OpenAppByNameAsync(adb, serial, app, ct);
                    var msgOpen = $"open_app(\"{app}\") → {launched}" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgOpen}");
                    onStep(new HarnessStepEvent(step, "open_app", msgOpen));
                    await Task.Delay(1200, ct);
                    break;

                case "tap_node":
                    var idx = root.TryGetProperty("index", out var ix) && ix.TryGetInt32(out var iv) ? iv : 0;
                    var target = nodes.FirstOrDefault(n => n.Index == idx)
                        ?? throw new InvalidOperationException($"O agente pediu tap_node #{idx}, mas esse elemento não existe.");
                    await TapAsync(adb, serial, target.X, target.Y, ct);
                    var msgNode = $"tap_node(#{idx} \"{Truncate(target.Label, 30)}\") @ ({target.X},{target.Y})" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgNode}");
                    onStep(new HarnessStepEvent(step, "tap", msgNode));
                    await Task.Delay(900, ct);
                    break;

                case "tap":
                    var tx = root.TryGetProperty("x", out var xp) && xp.TryGetInt32(out var xv) ? xv : 540;
                    var ty = root.TryGetProperty("y", out var yp) && yp.TryGetInt32(out var yv) ? yv : 1000;
                    await TapAsync(adb, serial, tx, ty, ct);
                    var msgTap = $"tap({tx}, {ty})" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgTap}");
                    onStep(new HarnessStepEvent(step, "tap", msgTap));
                    await Task.Delay(900, ct);
                    break;

                case "type_text":
                    var txt = root.TryGetProperty("text", out var tp) ? tp.GetString() ?? "" : "";
                    await TypeTextAsync(adb, serial, txt, ct);
                    var msgType = $"type_text(\"{Truncate(txt, 40)}\")" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgType}");
                    onStep(new HarnessStepEvent(step, "type_text", msgType));
                    await Task.Delay(600, ct);
                    break;

                case "press":
                    var key = root.TryGetProperty("key", out var kp) ? kp.GetString() ?? "enter" : "enter";
                    await PressKeyAsync(adb, serial, key, ct);
                    var msgKey = $"press(\"{key}\")" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgKey}");
                    onStep(new HarnessStepEvent(step, "press", msgKey));
                    await Task.Delay(700, ct);
                    break;

                case "scroll":
                    var dir = root.TryGetProperty("direction", out var dp) ? dp.GetString() ?? "down" : "down";
                    await ScrollAsync(adb, serial, dir, 0.45, ct);
                    var msgScroll = $"scroll(\"{dir}\")" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgScroll}");
                    onStep(new HarnessStepEvent(step, "scroll", msgScroll));
                    await Task.Delay(700, ct);
                    break;

                case "swipe":
                    var sdir = root.TryGetProperty("direction", out var sdp) ? sdp.GetString() ?? "up" : "up";
                    await SwipeAsync(adb, serial, sdir, 0.45, ct);
                    var msgSwipe = $"swipe(\"{sdir}\")" + (reason.Length > 0 ? $" · {reason}" : "");
                    history.Add($"Passo {step}: {msgSwipe}");
                    onStep(new HarnessStepEvent(step, "swipe", msgSwipe));
                    await Task.Delay(700, ct);
                    break;

                case "wait":
                    var ms = root.TryGetProperty("ms", out var mp) && mp.TryGetInt32(out var mv) ? Math.Clamp(mv, 300, 5000) : 1200;
                    onStep(new HarnessStepEvent(step, "wait", $"Aguardando {ms}ms…"));
                    await Task.Delay(ms, ct);
                    break;

                default:
                    throw new InvalidOperationException($"Ação desconhecida retornada pelo modelo: '{action}'.");
            }
        }

        onStep(new HarnessStepEvent(stepsLimit, "done", $"Limite de {stepsLimit} passos atingido.", IsDone: true));
    }

    private async Task<string> AskLlmJsonAsync(string endpointUrl, string apiKey, string modelName, string prompt, CancellationToken ct)
    {
        var url = endpointUrl.Trim().TrimEnd('/');
        if (!url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            url += "/v1/chat/completions";

        var body = JsonSerializer.Serialize(new
        {
            model = string.IsNullOrWhiteSpace(modelName) ? "local-android" : modelName,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = "Você é o agente Phone Harness controlando um smartphone Android via ADB. Retorne exclusivamente um único JSON válido com a próxima ação. Nunca digite senhas, PINs ou códigos 2FA." },
                new { role = "user", content = prompt }
            }
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"LLM retornou HTTP {(int)res.StatusCode}: {Truncate(text, 220)}");

        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private static JsonDocument ParseFirstJsonObject(string raw)
    {
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start)
            throw new InvalidOperationException("O modelo não retornou JSON válido: " + Truncate(raw, 180));
        return JsonDocument.Parse(raw[start..(end + 1)]);
    }

    private static bool MatchesNode(HarnessNode n, string query, bool exact)
    {
        var cmp = StringComparison.OrdinalIgnoreCase;
        if (exact)
            return n.Text.Equals(query, cmp) || n.Desc.Equals(query, cmp) || n.ResourceId.Equals(query, cmp);
        return n.Text.Contains(query, cmp) || n.Desc.Contains(query, cmp) || n.ResourceId.Contains(query, cmp);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public void Dispose() => _http.Dispose();
}
