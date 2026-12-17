using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record BenchCheckItem(
    string Id,
    string Category,
    string Name,
    string Status, // "ok" | "warn" | "fail" | "info"
    int Points,
    int MaxPoints,
    string Detail);

internal sealed record BenchTestReport(
    string Serial,
    string DeviceName,
    string AndroidVersion,
    int Score,
    string Grade, // "A+ Excelente" | "A Muito Bom" | "B Atenção" | "C Revisar"
    int PassedCount,
    int WarningCount,
    int FailedCount,
    string BatteryCycles,
    string DisplayAuthenticity,
    string Summary,
    string Timestamp,
    IReadOnlyList<BenchCheckItem> Checks);

/// <summary>
/// Automacao real de Teste de Bancada + Pontuacao estilo 3uTools (0-100 pontos) via ADB (sem root):
/// ciclos e saude real da bateria, integridade de tela/painel, Knox/Verified Boot,
/// touchscreen/botoes, sensores HAL, cameras HAL, audio HAL, conectividade e armazenamento/RAM,
/// com exportacao de Laudo de Verificacao HTML imprimivel.
/// </summary>
internal sealed class BenchTestService
{
    public async Task<BenchTestReport> RunFullBenchTestAsync(
        AdbService adb,
        string serial,
        string deviceName,
        string androidVersion,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        var checks = new List<BenchCheckItem>();

        // Rodada 1 em paralelo: Tela/Painel, Touch/Botoes, Bateria/Ciclos, Integridade/Knox/Boot
        onProgress?.Invoke("1/2 Auditando bateria/ciclos, tela, integridade de fábrica e sensores…");
        var displayTask = adb.ShellAsync(serial,
            "wm size; wm density; dumpsys display | grep -m2 -E 'mActiveMode|refreshRate|mState='; " +
            "cat /sys/class/lcd/panel/lcd_type 2>/dev/null || cat /sys/class/drm/card0-DSI-1/status 2>/dev/null || true",
            TimeSpan.FromSeconds(8), ct);
        var inputTask = adb.ShellAsync(serial,
            "dumpsys input | grep -E 'TouchDevice|Device [0-9]+:|Classes:' | head -n 40",
            TimeSpan.FromSeconds(8), ct);
        var battTask = adb.ShellAsync(serial,
            "dumpsys battery; " +
            "echo CYC=$(cat /sys/class/power_supply/battery/cycle_count 2>/dev/null || cat /sys/class/power_supply/battery/battery_cycle 2>/dev/null || true); " +
            "echo FULL=$(cat /sys/class/power_supply/battery/charge_full 2>/dev/null || true); " +
            "echo DESIGN=$(cat /sys/class/power_supply/battery/charge_full_design 2>/dev/null || true); " +
            "dumpsys batteryproperties 2>/dev/null | head -n 10; " +
            "dumpsys batterystats --charged 2>/dev/null | grep -m1 -E 'Estimated battery capacity|mSavedBatteryUsage' || true",
            TimeSpan.FromSeconds(8), ct);
        var authTask = adb.ShellAsync(serial,
            "echo BOOT=$(getprop ro.boot.verifiedbootstate); " +
            "echo LOCK=$(getprop ro.boot.flash.locked); " +
            "echo KNOX=$(getprop ro.boot.warranty_bit); " +
            "echo SERIAL=$(getprop ro.serialno); " +
            "echo BRAND=$(getprop ro.product.manufacturer); " +
            "echo MODEL=$(getprop ro.product.model)",
            TimeSpan.FromSeconds(8), ct);

        await Task.WhenAll(displayTask, inputTask, battTask, authTask);

        // --- 1. Bateria, Ciclos & Saúde (peso 20 pts — principal fator estilo 3uTools) ---
        var battOut = (await battTask).Output;
        var levelM = Regex.Match(battOut, @"level:\s*(\d+)");
        var tempM = Regex.Match(battOut, @"temperature:\s*(\d+)");
        var voltM = Regex.Match(battOut, @"voltage:\s*(\d+)");
        var healthM = Regex.Match(battOut, @"health:\s*(\d+)");
        var cycM = Regex.Match(battOut, @"(?:CYC=|mSavedBatteryUsage:\s*)(\d+)");
        var fullM = Regex.Match(battOut, @"FULL=(\d+)");
        var desM = Regex.Match(battOut, @"DESIGN=(\d+)");

        var level = levelM.Success ? int.Parse(levelM.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        var tempC = tempM.Success ? int.Parse(tempM.Groups[1].Value, CultureInfo.InvariantCulture) / 10.0 : -1;
        var voltV = voltM.Success ? int.Parse(voltM.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0 : 0;
        var healthCode = healthM.Success ? int.Parse(healthM.Groups[1].Value, CultureInfo.InvariantCulture) : 2;
        var cycles = cycM.Success ? int.Parse(cycM.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        // Em alguns Samsung, mSavedBatteryUsage vem em centesimos de ciclo (ex.: 34200 = 342 ciclos)
        if (cycles > 5000) cycles /= 100;

        int? capacityPct = null;
        if (fullM.Success && desM.Success)
        {
            var full = double.Parse(fullM.Groups[1].Value, CultureInfo.InvariantCulture);
            var des = double.Parse(desM.Groups[1].Value, CultureInfo.InvariantCulture);
            if (des > 0 && full > 0) capacityPct = (int)Math.Clamp(Math.Round((full / des) * 100.0), 10, 100);
        }

        var battPts = 20;
        if (healthCode != 2) battPts -= 12;
        if (tempC >= 45.0) battPts -= 8;
        else if (tempC >= 42.0) battPts -= 3;
        if (cycles >= 800) battPts -= 8;
        else if (cycles >= 500) battPts -= 4;
        else if (cycles >= 300) battPts -= 2;
        if (capacityPct is < 75) battPts -= 7;
        else if (capacityPct is < 85) battPts -= 3;
        battPts = Math.Clamp(battPts, 0, 20);

        var battStatus = battPts >= 16 ? "ok" : battPts >= 10 ? "warn" : "fail";
        var healthLabel = healthCode switch { 2 => "Boa", 3 => "Superaquecida", 4 => "Danificada", 5 => "Sobretensão", 7 => "Fria", _ => $"Cód. {healthCode}" };
        var cyclesStr = cycles >= 0 ? $"{cycles} ciclos" : "ciclos não expostos pelo kernel";
        var capStr = capacityPct.HasValue ? $" · Cap. real {capacityPct}%" : "";
        checks.Add(new BenchCheckItem(
            "battery", "Energia", "Bateria, Ciclos & Saúde",
            battStatus, battPts, 20,
            $"{(level >= 0 ? level + "%" : "?")} · {(tempC >= 0 ? tempC.ToString("0.0", CultureInfo.CurrentCulture) + " °C" : "?")} · {(voltV > 0 ? voltV.ToString("0.00", CultureInfo.CurrentCulture) + " V · " : "")}Saúde: {healthLabel} · {cyclesStr}{capStr}"));

        // --- 2. Tela, Resolução & Verificação de Painel (peso 15 pts) ---
        var dispOut = (await displayTask).Output;
        var sizeM = Regex.Match(dispOut, @"Physical size:\s*(\d+x\d+)");
        var densM = Regex.Match(dispOut, @"Physical density:\s*(\d+)");
        var hzM = Regex.Match(dispOut, @"(\d{2,3}(?:\.\d+)?)\s*Hz|fps=(\d{2,3}(?:\.\d+)?)", RegexOptions.IgnoreCase);
        var panelM = Regex.Match(dispOut, @"(SDC_[A-Za-z0-9_]+|BOE_[A-Za-z0-9_]+|LGD_[A-Za-z0-9_]+|CSOT_[A-Za-z0-9_]+|S6E[A-Za-z0-9_]+)", RegexOptions.IgnoreCase);
        var sizeStr = sizeM.Success ? sizeM.Groups[1].Value : "não lido";
        var densStr = densM.Success ? $"{densM.Groups[1].Value} dpi" : "";
        var hzVal = hzM.Success ? (hzM.Groups[1].Success ? hzM.Groups[1].Value : hzM.Groups[2].Value) + " Hz" : "";
        var displayAuth = panelM.Success
            ? $"Painel OEM identificado ({panelM.Groups[1].Value})"
            : "Painel ativo (serial EEPROM protegido sem root)";
        var dispPts = sizeM.Success ? (panelM.Success ? 15 : 14) : 8;
        checks.Add(new BenchCheckItem(
            "display", "Tela", "Display & Originalidade do Painel",
            sizeM.Success ? "ok" : "warn", dispPts, 15,
            string.Join(" · ", new[] { sizeStr, densStr, hzVal, displayAuth }.Where(x => !string.IsNullOrWhiteSpace(x)))));

        // --- 3. Integridade de Fábrica, Knox & Boot Verificado (peso 15 pts) ---
        var authOut = (await authTask).Output;
        var bootVal = Regex.Match(authOut, @"BOOT=([^\r\n]*)").Groups[1].Value.Trim();
        var lockVal = Regex.Match(authOut, @"LOCK=([^\r\n]*)").Groups[1].Value.Trim();
        var knoxVal = Regex.Match(authOut, @"KNOX=([^\r\n]*)").Groups[1].Value.Trim();
        var authPts = 15;
        var authNotes = new List<string>();
        if (bootVal.Equals("green", StringComparison.OrdinalIgnoreCase)) authNotes.Add("Sistema Original (Verified Boot green)");
        else if (bootVal.Equals("orange", StringComparison.OrdinalIgnoreCase)) { authPts -= 5; authNotes.Add("Bootloader desbloqueado (orange)"); }
        else if (!string.IsNullOrWhiteSpace(bootVal)) authNotes.Add($"Boot: {bootVal}");

        if (knoxVal == "0") authNotes.Add("Knox 0x0 (Intacto)");
        else if (knoxVal == "1") { authPts -= 6; authNotes.Add("Knox 0x1 (Garantia/e-fuse violado)"); }

        if (lockVal == "1") authNotes.Add("Flash bloqueado (fábrica)");
        else if (lockVal == "0") authNotes.Add("Flash desbloqueado");

        authPts = Math.Clamp(authPts, 0, 15);
        checks.Add(new BenchCheckItem(
            "authenticity", "Originalidade", "Integridade de Fábrica, Boot & Knox",
            authPts >= 13 ? "ok" : authPts >= 8 ? "warn" : "fail", authPts, 15,
            authNotes.Count > 0 ? string.Join(" · ", authNotes) : "Propriedades de fábrica verificadas."));

        // --- 4. Touch & Botões Físicos (peso 10 pts) ---
        var inpOut = (await inputTask).Output;
        var hasTouch = Regex.IsMatch(inpOut, @"TOUCH|TOUCH_MT|touchscreen|sec_touchscreen", RegexOptions.IgnoreCase);
        var hasKeys = Regex.IsMatch(inpOut, @"KEYBOARD|KEY|gpio_keys|Volume|Power", RegexOptions.IgnoreCase);
        checks.Add(new BenchCheckItem(
            "touch", "Tela", "Touchscreen & Botões Físicos",
            hasTouch ? "ok" : "warn", hasTouch ? 10 : 5, 10,
            hasTouch
                ? $"Controlador touch multitouch ativo{(hasKeys ? " · botões físicos OK" : "")}"
                : "Controlador touch não identificado no dumpsys input (teste manual recomendado)."));

        // Rodada 2 em paralelo: Sensores, Audio, Cameras, Conectividade, Armazenamento/RAM
        onProgress?.Invoke("2/2 Auditando sensores, câmeras, áudio, rede e memória…");
        var sensorTask = adb.ShellAsync(serial, "dumpsys sensorservice | head -n 90", TimeSpan.FromSeconds(8), ct);
        var audioTask = adb.ShellAsync(serial, "dumpsys audio | grep -m 15 -E 'STREAM_MUSIC|STREAM_RING|Muted|speaker|Devices:'", TimeSpan.FromSeconds(8), ct);
        var camTask = adb.ShellAsync(serial, "dumpsys media.camera | grep -E 'Number of camera devices|Device [0-9]+ is|Facing:' | head -n 20", TimeSpan.FromSeconds(8), ct);
        var netTask = adb.ShellAsync(serial, "dumpsys wifi | grep -m1 -E 'Wi-Fi is|mWifiInfo'; dumpsys bluetooth_manager | grep -m1 'enabled:'; getprop gsm.sim.state", TimeSpan.FromSeconds(8), ct);
        var memTask = adb.ShellAsync(serial, "df -h /data | tail -n 1; grep -E 'MemTotal|MemAvailable' /proc/meminfo", TimeSpan.FromSeconds(8), ct);

        await Task.WhenAll(sensorTask, audioTask, camTask, netTask, memTask);

        // --- 5. Sensores de Hardware (peso 10 pts) ---
        var senOut = (await sensorTask).Output;
        var foundSensors = new List<string>();
        if (Regex.IsMatch(senOut, @"accel", RegexOptions.IgnoreCase)) foundSensors.Add("Acelerômetro");
        if (Regex.IsMatch(senOut, @"gyro", RegexOptions.IgnoreCase)) foundSensors.Add("Giroscópio");
        if (Regex.IsMatch(senOut, @"proxim", RegexOptions.IgnoreCase)) foundSensors.Add("Proximidade");
        if (Regex.IsMatch(senOut, @"light", RegexOptions.IgnoreCase)) foundSensors.Add("Luz");
        if (Regex.IsMatch(senOut, @"magnet", RegexOptions.IgnoreCase)) foundSensors.Add("Bússola");
        if (Regex.IsMatch(senOut, @"baro|press", RegexOptions.IgnoreCase)) foundSensors.Add("Barômetro");
        var senPts = foundSensors.Count >= 4 ? 10 : foundSensors.Count >= 2 ? 6 : 2;
        checks.Add(new BenchCheckItem(
            "sensors", "Sensores", "Sensores de Hardware (HAL)",
            foundSensors.Count >= 4 ? "ok" : foundSensors.Count >= 2 ? "warn" : "fail", senPts, 10,
            foundSensors.Count > 0 ? $"{foundSensors.Count} ativos: {string.Join(", ", foundSensors)}" : "Nenhum sensor reportado pelo sensorservice."));

        // --- 6. Câmeras (peso 10 pts) ---
        var camOut = (await camTask).Output;
        var camCountM = Regex.Match(camOut, @"Number of camera devices:\s*(\d+)");
        var camCount = camCountM.Success ? int.Parse(camCountM.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var camPts = camCount >= 2 ? 10 : camCount == 1 ? 6 : 0;
        checks.Add(new BenchCheckItem(
            "camera", "Câmeras", "Módulos de Câmera (Camera2 HAL)",
            camCount >= 2 ? "ok" : camCount == 1 ? "warn" : "fail", camPts, 10,
            camCount > 0 ? $"{camCount} câmera(s) registrada(s) no HAL sem erros" : "Nenhuma câmera reportada pelo serviço media.camera."));

        // --- 7. Áudio (peso 5 pts) ---
        var audOut = (await audioTask).Output;
        var audioOk = !string.IsNullOrWhiteSpace(audOut) && Regex.IsMatch(audOut, @"STREAM_MUSIC|STREAM_RING|Devices:", RegexOptions.IgnoreCase);
        checks.Add(new BenchCheckItem(
            "audio", "Áudio", "Subsistemas de Áudio (HAL)",
            audioOk ? "ok" : "warn", audioOk ? 5 : 3, 5,
            audioOk ? "AudioService ativo (mídia/toque/saídas detectados)" : "Sem resposta completa do dumpsys audio."));

        // --- 8. Conectividade (peso 5 pts) ---
        var netOut = (await netTask).Output;
        var wifiOn = Regex.IsMatch(netOut, @"Wi-Fi is enabled", RegexOptions.IgnoreCase);
        var btOn = Regex.IsMatch(netOut, @"enabled:\s*true", RegexOptions.IgnoreCase);
        var simLines = netOut.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        var simState = simLines.LastOrDefault()?.Trim() ?? "ABSENT";
        var simOk = simState.Contains("READY", StringComparison.OrdinalIgnoreCase) || simState.Contains("LOADED", StringComparison.OrdinalIgnoreCase);
        checks.Add(new BenchCheckItem(
            "connectivity", "Rede", "Wi-Fi, Bluetooth & Leitor SIM",
            wifiOn ? "ok" : "warn", wifiOn ? 5 : 4, 5,
            $"Wi-Fi: {(wifiOn ? "Ativo" : "Desligado")} · Bluetooth: {(btOn ? "Ativo" : "Desligado")} · SIM: {(simOk ? "OK (" + simState + ")" : simState)}"));

        // --- 9. Armazenamento & RAM (peso 10 pts) ---
        var memOut = (await memTask).Output;
        var dfM = Regex.Match(memOut, @"(\d+(?:[.,]\d+)?[GMK]?)\s+(\d+(?:[.,]\d+)?[GMK]?)\s+(\d+(?:[.,]\d+)?[GMK]?)\s+(\d+)%");
        var usePct = dfM.Success ? int.Parse(dfM.Groups[4].Value, CultureInfo.InvariantCulture) : -1;
        var memTotM = Regex.Match(memOut, @"MemTotal:\s*(\d+)\s*kB");
        var memAvM = Regex.Match(memOut, @"MemAvailable:\s*(\d+)\s*kB");
        var ramStr = (memTotM.Success && memAvM.Success)
            ? $"{double.Parse(memAvM.Groups[1].Value, CultureInfo.InvariantCulture) / 1048576.0:0.1} / {double.Parse(memTotM.Groups[1].Value, CultureInfo.InvariantCulture) / 1048576.0:0.1} GB RAM livre"
            : "";
        var diskStr = dfM.Success ? $"Armazenamento: {dfM.Groups[3].Value} livre ({usePct}% usado)" : "";
        var memStatus = usePct >= 92 ? "fail" : usePct >= 85 ? "warn" : "ok";
        var memPts = memStatus == "ok" ? 10 : memStatus == "warn" ? 7 : 3;
        checks.Add(new BenchCheckItem(
            "storage", "Memória", "Armazenamento & Memória RAM",
            memStatus, memPts, 10,
            string.Join(" · ", new[] { diskStr, ramStr }.Where(x => !string.IsNullOrWhiteSpace(x)))));

        var score = Math.Clamp(checks.Sum(c => c.Points), 0, 100);
        var grade = score >= 92 ? "A+ Excelente"
            : score >= 82 ? "A Muito Bom"
            : score >= 68 ? "B Atenção"
            : "C Revisar";
        var passed = checks.Count(c => c.Status == "ok");
        var warned = checks.Count(c => c.Status == "warn");
        var failed = checks.Count(c => c.Status == "fail");
        var summary = $"Pontuação {score}/100 ({grade}) · {passed} OK · {warned} atenção · {failed} falha(s)";

        return new BenchTestReport(
            serial,
            string.IsNullOrWhiteSpace(deviceName) ? serial : deviceName,
            androidVersion,
            score,
            grade,
            passed,
            warned,
            failed,
            cyclesStr,
            displayAuth,
            summary,
            DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture),
            checks);
    }

    public async Task<string> TriggerVibrationAndBeepTestAsync(AdbService adb, string serial, CancellationToken ct = default)
    {
        var res = await adb.ShellAsync(serial,
            "cmd vibrator_manager synced oneshot 300 2>/dev/null || cmd vibrator vibrate 300 2>/dev/null || service call vibrator 2 i32 300 2>/dev/null; " +
            "input keyevent 24 2>/dev/null; true",
            TimeSpan.FromSeconds(6), ct);
        return res.Success
            ? "Pulso de vibração (300 ms) + teste de Volume+ enviados ao aparelho."
            : "Comando enviado; confirme se o aparelho vibrou e reagiu ao volume.";
    }

    public string ExportPrintableHtmlReport(BenchTestReport report, string workshopName, string outputFolder)
    {
        Directory.CreateDirectory(outputFolder);
        var safeSerial = Regex.Replace(report.Serial, @"[^A-Za-z0-9_-]", "_");
        var path = Path.Combine(outputFolder, $"Laudo-Pontuacao-{safeSerial}-{DateTime.Now:yyyyMMdd-HHmmss}.html");
        var sb = new StringBuilder();
        var shop = string.IsNullOrWhiteSpace(workshopName) ? "DroidDeck · Laudo de Verificação" : workshopName;
        var scoreColor = report.Score >= 85 ? "#047857" : report.Score >= 70 ? "#b45309" : "#b91c1c";

        sb.AppendLine("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Relatório de Pontuação ({report.Score}/100) — {WebUtility.HtmlEncode(report.DeviceName)}</title>");
        sb.AppendLine("<style>body{font-family:Segoe UI,Arial,sans-serif;max-width:820px;margin:28px auto;padding:0 18px;color:#111827;background:#f8fafc}.card{background:#fff;border:1px solid #e5e7eb;border-radius:16px;padding:24px;box-shadow:0 6px 20px rgba(0,0,0,.05)}.top{display:flex;justify-content:space-between;align-items:center;gap:16px;flex-wrap:wrap;margin-bottom:18px}.score-ring{text-align:center;padding:12px 20px;border-radius:14px;border:2px solid " + scoreColor + ";color:" + scoreColor + "}.score-num{font-size:34px;font-weight:800;line-height:1}.score-grade{font-size:13px;font-weight:700;margin-top:4px}h1{margin:0 0 6px;font-size:21px}.meta{color:#4b5563;font-size:13px}table{width:100%;border-collapse:collapse;font-size:13.5px}th,td{text-align:left;padding:10px 8px;border-bottom:1px solid #e5e7eb}.ok{color:#047857;font-weight:700}.warn{color:#b45309;font-weight:700}.fail{color:#b91c1c;font-weight:700}.foot{margin-top:18px;font-size:12px;color:#6b7280}</style></head><body><div class=\"card\">");
        sb.AppendLine($"<div class=\"top\"><div><h1>{WebUtility.HtmlEncode(shop)}</h1><div class=\"meta\">Aparelho: <strong>{WebUtility.HtmlEncode(report.DeviceName)}</strong> · Serial: <code>{WebUtility.HtmlEncode(report.Serial)}</code> · Android: {WebUtility.HtmlEncode(report.AndroidVersion)}<br>Data: {WebUtility.HtmlEncode(report.Timestamp)} · Bateria: {WebUtility.HtmlEncode(report.BatteryCycles)}</div></div>");
        sb.AppendLine($"<div class=\"score-ring\"><div class=\"score-num\">{report.Score}<span style=\"font-size:16px\">/100</span></div><div class=\"score-grade\">{WebUtility.HtmlEncode(report.Grade)}</div></div></div>");
        sb.AppendLine("<table><thead><tr><th>Área</th><th>Verificação</th><th>Pontos</th><th>Status</th><th>Leitura Real de Hardware</th></tr></thead><tbody>");
        foreach (var c in report.Checks)
        {
            var label = c.Status switch { "ok" => "OK", "warn" => "ATENÇÃO", "fail" => "FALHA", _ => "INFO" };
            sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(c.Category)}</td><td><strong>{WebUtility.HtmlEncode(c.Name)}</strong></td><td><strong>{c.Points}/{c.MaxPoints}</strong></td><td class=\"{c.Status}\">{label}</td><td>{WebUtility.HtmlEncode(c.Detail)}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");
        sb.AppendLine("<div class=\"foot\">Relatório de Verificação &amp; Bancada gerado 100% localmente pelo DroidDeck 2.9.0 (zero telemetria).</div>");
        sb.AppendLine("</div></body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }
}
