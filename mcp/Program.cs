using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeviceHub;

namespace DroidDeck.Mcp;

internal static class Program
{
    private const string ServerName = "droiddeck-mcp";
    private const string ServerVersion = "2.9.0";
    private const string BridgePipeName = "DroidDeck_McpBridge";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static readonly JsonSerializerOptions PrettyOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly SemaphoreSlim WriteLock = new(1, 1);
    private static readonly PhoneHarnessService Harness = new();
    private static readonly IosService Ios = new();

    private static string GetLocalLanIp()
    {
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
                        if (hasGateway) return ip;
                        fallback ??= ip;
                    }
                }
            }
            if (fallback is not null) return fallback;
        }
        catch { }
        return "127.0.0.1";
    }

    private static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);

        if (args.Contains("--version", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"{ServerName} {ServerVersion}");
            return 0;
        }

        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("DroidDeck MCP Server (stdio JSON-RPC 2.0)");
            Console.Error.WriteLine("Configure este executavel como servidor MCP stdio no Claude Code, Gemini CLI, Codex CLI ou Cursor.");
            return 0;
        }

        try
        {
            await RunStdioLoopAsync();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[droiddeck-mcp] fatal: {ex.Message}");
            return 1;
        }
        finally
        {
            Harness.Dispose();
        }
    }

    private static async Task RunStdioLoopAsync()
    {
        const int MaxFrameBytes = 10 * 1024 * 1024;
        using var stdin = new BufferedStream(Console.OpenStandardInput(), 8192);

        static async Task<string?> ReadAsciiLineAsync(Stream s)
        {
            using var ms = new MemoryStream();
            var b = new byte[1];
            while (true)
            {
                var n = await s.ReadAsync(b, 0, 1);
                if (n <= 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
                if (b[0] == (byte)'\n') break;
                if (b[0] != (byte)'\r') ms.WriteByte(b[0]);
                if (ms.Length > MaxFrameBytes) throw new InvalidOperationException("Linha excede limite de 10 MB.");
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        while (true)
        {
            var rawLine = await ReadAsciiLineAsync(stdin);
            if (rawLine is null) break;
            rawLine = rawLine.TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(rawLine)) continue;

            string jsonPayload;
            if (rawLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(rawLine["Content-Length:".Length..].Trim(), out var len) || len <= 0 || len > MaxFrameBytes)
                {
                    await SendErrorAsync(null, -32700, "Content-Length invalido ou acima do limite de 10 MB.");
                    continue;
                }
                string? hdr;
                while (!string.IsNullOrEmpty(hdr = await ReadAsciiLineAsync(stdin))) { }
                var buf = new byte[len];
                var read = 0;
                while (read < len)
                {
                    var n = await stdin.ReadAsync(buf, read, len - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < len) break;
                jsonPayload = Encoding.UTF8.GetString(buf, 0, read);
            }
            else
            {
                jsonPayload = rawLine;
            }

            try
            {
                using var doc = JsonDocument.Parse(jsonPayload);
                await HandleRpcMessageAsync(doc.RootElement);
            }
            catch (Exception ex)
            {
                await SendErrorAsync(null, -32700, "Parse error: " + ex.Message);
            }
        }
    }

    private static async Task HandleRpcMessageAsync(JsonElement msg)
    {
        var hasId = msg.TryGetProperty("id", out var idEl) && idEl.ValueKind != JsonValueKind.Null && idEl.ValueKind != JsonValueKind.Undefined;
        JsonNode? idNode = hasId ? JsonNode.Parse(idEl.GetRawText()) : null;
        var method = msg.TryGetProperty("method", out var mEl) ? mEl.GetString() ?? "" : "";
        var hasParams = msg.TryGetProperty("params", out var paramsEl);

        // Notifications do not receive responses
        if (!hasId)
        {
            return;
        }

        try
        {
            switch (method)
            {
                case "initialize":
                {
                    var clientVersion = hasParams && paramsEl.TryGetProperty("protocolVersion", out var pv)
                        ? pv.GetString() ?? "2024-11-05"
                        : "2024-11-05";
                    var negotiated = clientVersion is "2024-11-05" or "2025-03-26" or "2025-06-18"
                        ? clientVersion
                        : "2024-11-05";

                    await SendResultAsync(idNode, new
                    {
                        protocolVersion = negotiated,
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = ServerName, version = ServerVersion },
                        instructions = "DroidDeck MCP conecta IAs locais de console ao aplicativo DroidDeck e diretamente ao smartphone Android conectado via ADB. Use android_* para ler, criar, editar, buscar e transferir arquivos no celular ou inspecionar/automatizar a tela, e droiddeck_* para controlar o app no PC e editar arquivos na pasta local do DroidDeck."
                    });
                    break;
                }

                case "ping":
                    await SendResultAsync(idNode, new { });
                    break;

                case "tools/list":
                    await SendResultAsync(idNode, new { tools = GetToolDefinitions() });
                    break;

                case "tools/call":
                {
                    var toolName = hasParams && paramsEl.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var toolArgs = hasParams && paramsEl.TryGetProperty("arguments", out var aEl) ? aEl : default;
                    var (text, isError) = await ExecuteToolAsync(toolName, toolArgs);
                    await SendResultAsync(idNode, new
                    {
                        content = new[] { new { type = "text", text } },
                        isError
                    });
                    break;
                }

                default:
                    await SendErrorAsync(idNode, -32601, $"Method not found: {method}");
                    break;
            }
        }
        catch (Exception ex)
        {
            await SendErrorAsync(idNode, -32603, ex.Message);
        }
    }

    private static async Task SendResultAsync(JsonNode? id, object result)
    {
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = JsonSerializer.SerializeToNode(result, JsonOpts)
        };
        await WriteJsonLineAsync(payload.ToJsonString(JsonOpts));
    }

    private static async Task SendErrorAsync(JsonNode? id, int code, string message)
    {
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        await WriteJsonLineAsync(payload.ToJsonString(JsonOpts));
    }

    private static async Task WriteJsonLineAsync(string json)
    {
        await WriteLock.WaitAsync();
        try
        {
            await Console.Out.WriteLineAsync(json);
            await Console.Out.FlushAsync();
        }
        finally
        {
            WriteLock.Release();
        }
    }

    // ==================== TOOL EXECUTION ====================

    private static async Task<(string Text, bool IsError)> ExecuteToolAsync(string name, JsonElement args)
    {
        try
        {
            var result = name switch
            {
                "android_status" => await ToolAndroidStatusAsync(args),
                "android_list_files" => await ToolAndroidListFilesAsync(args),
                "android_read_file" => await ToolAndroidReadFileAsync(args),
                "android_write_file" => await ToolAndroidWriteFileAsync(args),
                "android_edit_file" => await ToolAndroidEditFileAsync(args),
                "android_delete_path" => await ToolAndroidDeletePathAsync(args),
                "android_mkdir" => await ToolAndroidMkdirAsync(args),
                "android_search_files" => await ToolAndroidSearchFilesAsync(args),
                "android_transfer" => await ToolAndroidTransferAsync(args),
                "android_screenshot" => await ToolAndroidScreenshotAsync(args),
                "android_ui_inspect" => await ToolAndroidUiInspectAsync(args),
                "android_ui_act" => await ToolAndroidUiActAsync(args),
                "android_shell" => await ToolAndroidShellAsync(args),
                "droiddeck_app_control" => await ToolDroidDeckAppControlAsync(args),
                "droiddeck_local_files" => await ToolDroidDeckLocalFilesAsync(args),
                _ => throw new InvalidOperationException($"Ferramenta desconhecida: {name}")
            };
            return (result, false);
        }
        catch (Exception ex)
        {
            return ($"Erro em {name}: {ex.Message}", true);
        }
    }

    private static AdbService CreateAdb() => new();

    private static async Task<(AdbService Adb, string Serial)> ResolveDeviceAsync(JsonElement args)
    {
        var adb = CreateAdb();
        var requested = Str(args, "serial");
        if (!string.IsNullOrWhiteSpace(requested))
            return (adb, requested);

        // Prefer active serial from running DroidDeck app if available
        var bridgeStatus = await TryBridgeCallAsync("status", new { });
        if (bridgeStatus is { ValueKind: JsonValueKind.Object } bs
            && bs.TryGetProperty("activeSerial", out var activeEl)
            && !string.IsNullOrWhiteSpace(activeEl.GetString()))
        {
            return (adb, activeEl.GetString()!);
        }

        var settings = SettingsStore.Load();
        var devices = await adb.GetDevicesAsync();
        var online = devices.Where(d => d.State.Equals("device", StringComparison.OrdinalIgnoreCase)).ToList();
        if (online.Count == 0)
            throw new InvalidOperationException("Nenhum dispositivo Android conectado via ADB. Conecte o cabo USB (com Depuracao USB ativada) ou ADB via Wi-Fi.");

        var preferred = online.FirstOrDefault(d => d.Serial.Equals(settings.PreferredSerial, StringComparison.OrdinalIgnoreCase));
        return (adb, (preferred ?? online[0]).Serial);
    }

    private static string NormalizeAndroidPath(string raw)
    {
        var p = (raw ?? "").Trim().Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(p)) return "/sdcard";
        if (!p.StartsWith('/')) p = "/sdcard/" + p;
        var parts = new List<string>();
        foreach (var seg in p.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..") throw new InvalidOperationException($"Segmento '..' bloqueado por seguranca: {raw}");
            parts.Add(seg);
        }
        return parts.Count == 0 ? "/" : "/" + string.Join('/', parts);
    }

    private static void EnsureSafeAndroidDeletePath(string path)
    {
        var p = NormalizeAndroidPath(path);
        var canonical = p;
        if (canonical.StartsWith("/storage/emulated/0", StringComparison.OrdinalIgnoreCase))
            canonical = "/sdcard" + canonical["/storage/emulated/0".Length..];
        else if (canonical.StartsWith("/storage/self/primary", StringComparison.OrdinalIgnoreCase))
            canonical = "/sdcard" + canonical["/storage/self/primary".Length..];

        var blockedExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/", "/system", "/vendor", "/data", "/proc", "/dev", "/sys", "/etc",
            "/sdcard", "/storage", "/storage/emulated", "/storage/self",
            "/sdcard/DCIM", "/sdcard/Download", "/sdcard/Documents", "/sdcard/Pictures", "/sdcard/Android"
        };
        var blockedPrefixes = new[] { "/system/", "/vendor/", "/proc/", "/dev/", "/sys/", "/etc/" };
        if (blockedExact.Contains(canonical) || blockedPrefixes.Any(pref => canonical.StartsWith(pref, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Caminho protegido bloqueado por seguranca: {p}");
    }

    private static string EnsureSafeLocalTransferPath(string rawPath)
    {
        var full = Path.GetFullPath(rawPath);
        var settings = SettingsStore.Load();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var allowedRoots = new[]
        {
            Path.Combine(userProfile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.GetTempPath(),
            settings.BackupRoot
        }.Where(r => !string.IsNullOrWhiteSpace(r))
         .Select(r => Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
         .ToArray();

        if (!allowedRoots.Any(r => full.StartsWith(r, StringComparison.OrdinalIgnoreCase)
            || full.Equals(r.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Caminho local fora das pastas permitidas do usuario (Downloads, Documentos, Imagens, Area de Trabalho, Backups ou Temp).");
        }
        return full;
    }

    private static async Task<string> ToolAndroidStatusAsync(JsonElement args)
    {
        AdbService? adb = null;
        IReadOnlyList<DeviceInfo> devices = Array.Empty<DeviceInfo>();
        try
        {
            adb = CreateAdb();
            devices = await adb.GetDevicesAsync();
        }
        catch { }

        var online = devices.Where(d => d.State.Equals("device", StringComparison.OrdinalIgnoreCase)).ToList();
        var iosDevices = Ios.IsSupported ? await Ios.GetDevicesAsync() : Array.Empty<IosDeviceSummary>();
        var bridge = await TryBridgeCallAsync("status", new { });

        DeviceTelemetry? telemetry = null;
        if (adb is not null && online.Count > 0)
        {
            var requested = Str(args, "serial");
            var target = !string.IsNullOrWhiteSpace(requested)
                ? online.FirstOrDefault(d => d.Serial.Equals(requested, StringComparison.OrdinalIgnoreCase)) ?? online[0]
                : online[0];
            try { telemetry = await adb.GetTelemetryAsync(target); } catch { }
        }

        return JsonSerializer.Serialize(new
        {
            serverVersion = ServerVersion,
            localPcIp = GetLocalLanIp(),
            adbPath = adb?.AdbPath,
            iosToolsAvailable = Ios.IsSupported,
            droiddeckAppRunning = bridge is not null,
            droiddeckApp = bridge,
            connectedAndroidCount = online.Count,
            connectedIosCount = iosDevices.Count,
            androidDevices = devices.Select(d => new { d.Serial, d.State, d.Transport, d.Details }).ToArray(),
            activeAndroid = telemetry is null ? null : new
            {
                telemetry.Serial,
                modelId = telemetry.Model,
                marketingModel = telemetry.DisplayName,
                telemetry.Manufacturer,
                androidVersion = telemetry.AndroidVersion,
                telemetry.SdkInt,
                telemetry.CpuAbi,
                telemetry.BatteryLevel,
                telemetry.BatteryTempC,
                telemetry.RamSummary,
                telemetry.StorageSummary,
                telemetry.IpAddress,
                telemetry.Transport
            },
            iosDevices = iosDevices.Select(i => new
            {
                i.Udid,
                i.Mode,
                modelId = i.ProductType,
                marketingModel = i.MarketingModel,
                i.ProductName,
                iosVersion = i.IosVersion,
                i.BuildVersion,
                i.BatteryLevel,
                i.StorageSummary,
                i.SerialNumber,
                i.Ecid,
                i.Paired,
                i.DeveloperModeEnabled
            }).ToArray()
        }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidListFilesAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var path = NormalizeAndroidPath(Str(args, "path", "/sdcard/Download"));
        var res = await adb.ShellAsync(serial, $"ls -1p {AdbService.QuoteShell(path)}", TimeSpan.FromSeconds(20));
        if (!res.Success)
            throw new InvalidOperationException(res.Combined.Length > 0 ? res.Combined : $"Nao foi possivel listar {path}");

        var entries = new List<object>();
        foreach (var raw in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line is "./" or "../") continue;
            var isDir = line.EndsWith('/');
            var name = isDir ? line[..^1] : line;
            entries.Add(new
            {
                name,
                path = path == "/" ? "/" + name : $"{path}/{name}",
                type = isDir ? "directory" : "file"
            });
        }

        await NotifyBridgeLogAsync($"MCP listou {path} ({entries.Count} itens)");
        return JsonSerializer.Serialize(new { serial, path, count = entries.Count, entries }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidReadFileAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "path"));
        var startLine = Int(args, "start_line", 1);
        var endLine = Int(args, "end_line", 0);

        var tempFile = Path.Combine(Path.GetTempPath(), $"droiddeck-mcp-read-{Guid.NewGuid():N}.tmp");
        try
        {
            var pull = await adb.RunForDeviceAsync(serial, new[] { "pull", remotePath, tempFile }, TimeSpan.FromSeconds(45));
            if (!pull.Success || !File.Exists(tempFile))
                throw new InvalidOperationException($"Nao foi possivel ler {remotePath}: {pull.Combined}");

            var fi = new FileInfo(tempFile);
            if (fi.Length > 2 * 1024 * 1024)
                throw new InvalidOperationException($"Arquivo muito grande ({BackupService.FormatBytes(fi.Length)}). Limite de leitura direta de texto: 2 MB.");

            var content = await File.ReadAllTextAsync(tempFile, Encoding.UTF8);
            var lines = content.Replace("\r\n", "\n").Split('\n');
            var totalLines = lines.Length;

            if (startLine > 1 || endLine > 0)
            {
                var from = Math.Clamp(startLine, 1, Math.Max(1, totalLines));
                var to = endLine > 0 ? Math.Clamp(endLine, from, totalLines) : totalLines;
                content = string.Join('\n', lines.Skip(from - 1).Take(to - from + 1));
            }

            await NotifyBridgeLogAsync($"MCP leu {remotePath} ({totalLines} linhas)");
            return JsonSerializer.Serialize(new
            {
                serial,
                path = remotePath,
                bytes = fi.Length,
                totalLines,
                content
            }, PrettyOpts);
        }
        finally
        {
            if (File.Exists(tempFile)) { try { File.Delete(tempFile); } catch { } }
        }
    }

    private static async Task<string> ToolAndroidWriteFileAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "path"));
        var content = Str(args, "content");
        var append = Bool(args, "append", false);

        var tempFile = Path.Combine(Path.GetTempPath(), $"droiddeck-mcp-write-{Guid.NewGuid():N}.tmp");
        try
        {
            var finalContent = content;
            if (append)
            {
                var pull = await adb.RunForDeviceAsync(serial, new[] { "pull", remotePath, tempFile }, TimeSpan.FromSeconds(30));
                if (pull.Success && File.Exists(tempFile))
                {
                    var existing = await File.ReadAllTextAsync(tempFile, Encoding.UTF8);
                    finalContent = existing + content;
                }
            }

            await File.WriteAllTextAsync(tempFile, finalContent, new UTF8Encoding(false));

            var parentDir = remotePath.Contains('/') ? remotePath[..remotePath.LastIndexOf('/')] : "/sdcard";
            if (!string.IsNullOrWhiteSpace(parentDir))
                await adb.ShellAsync(serial, $"mkdir -p {AdbService.QuoteShell(parentDir)}", TimeSpan.FromSeconds(15));

            var push = await adb.RunForDeviceAsync(serial, new[] { "push", tempFile, remotePath }, TimeSpan.FromSeconds(45));
            if (!push.Success)
                throw new InvalidOperationException($"Falha ao gravar {remotePath}: {push.Combined}");

            var bytes = new FileInfo(tempFile).Length;
            await NotifyBridgeLogAsync($"MCP gravou {remotePath} ({BackupService.FormatBytes(bytes)})");
            return JsonSerializer.Serialize(new
            {
                serial,
                path = remotePath,
                mode = append ? "append" : "overwrite",
                bytesWritten = bytes,
                ok = true
            }, PrettyOpts);
        }
        finally
        {
            if (File.Exists(tempFile)) { try { File.Delete(tempFile); } catch { } }
        }
    }

    private static async Task<string> ToolAndroidEditFileAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "path"));
        var oldText = RequiredStr(args, "old_text");
        var newText = Str(args, "new_text");
        var replaceAll = Bool(args, "replace_all", false);

        var tempFile = Path.Combine(Path.GetTempPath(), $"droiddeck-mcp-edit-{Guid.NewGuid():N}.tmp");
        try
        {
            var pull = await adb.RunForDeviceAsync(serial, new[] { "pull", remotePath, tempFile }, TimeSpan.FromSeconds(45));
            if (!pull.Success || !File.Exists(tempFile))
                throw new InvalidOperationException($"Arquivo nao encontrado no aparelho: {remotePath}");

            var original = await File.ReadAllTextAsync(tempFile, Encoding.UTF8);
            var count = CountOccurrences(original, oldText);
            if (count == 0)
                throw new InvalidOperationException($"O trecho 'old_text' nao foi encontrado em {remotePath}. Leia o arquivo antes de editar.");
            if (!replaceAll && count > 1)
                throw new InvalidOperationException($"O trecho 'old_text' aparece {count} vezes em {remotePath}. Forneca mais contexto ou defina replace_all=true.");

            var updated = replaceAll
                ? original.Replace(oldText, newText, StringComparison.Ordinal)
                : ReplaceFirst(original, oldText, newText);

            await File.WriteAllTextAsync(tempFile, updated, new UTF8Encoding(false));
            var push = await adb.RunForDeviceAsync(serial, new[] { "push", tempFile, remotePath }, TimeSpan.FromSeconds(45));
            if (!push.Success)
                throw new InvalidOperationException($"Falha ao salvar alteracoes em {remotePath}: {push.Combined}");

            var replacements = replaceAll ? count : 1;
            await NotifyBridgeLogAsync($"MCP editou {remotePath} ({replacements} alteracao(oes))");
            return JsonSerializer.Serialize(new
            {
                serial,
                path = remotePath,
                replacements,
                bytesBefore = Encoding.UTF8.GetByteCount(original),
                bytesAfter = Encoding.UTF8.GetByteCount(updated),
                ok = true
            }, PrettyOpts);
        }
        finally
        {
            if (File.Exists(tempFile)) { try { File.Delete(tempFile); } catch { } }
        }
    }

    private static async Task<string> ToolAndroidDeletePathAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "path"));
        var recursive = Bool(args, "recursive", false);
        EnsureSafeAndroidDeletePath(remotePath);

        var cmd = recursive
            ? $"rm -rf {AdbService.QuoteShell(remotePath)}"
            : $"rm -f {AdbService.QuoteShell(remotePath)}";
        var res = await adb.ShellAsync(serial, cmd, TimeSpan.FromSeconds(25));
        if (!res.Success)
            throw new InvalidOperationException(res.Combined.Length > 0 ? res.Combined : $"Nao foi possivel remover {remotePath}");

        await NotifyBridgeLogAsync($"MCP removeu {remotePath}");
        return JsonSerializer.Serialize(new { serial, path = remotePath, deleted = true }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidMkdirAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "path"));
        var res = await adb.ShellAsync(serial, $"mkdir -p {AdbService.QuoteShell(remotePath)}", TimeSpan.FromSeconds(15));
        if (!res.Success)
            throw new InvalidOperationException(res.Combined);

        await NotifyBridgeLogAsync($"MCP criou pasta {remotePath}");
        return JsonSerializer.Serialize(new { serial, path = remotePath, created = true }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidSearchFilesAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var rootPath = NormalizeAndroidPath(Str(args, "path", "/sdcard"));
        var namePattern = Str(args, "name_pattern");
        var textQuery = Str(args, "text_query");
        var maxResults = Math.Clamp(Int(args, "max_results", 50), 1, 200);

        if (string.IsNullOrWhiteSpace(namePattern) && string.IsNullOrWhiteSpace(textQuery))
            throw new InvalidOperationException("Informe 'name_pattern' (nome do arquivo) ou 'text_query' (texto dentro dos arquivos).");

        string cmd;
        if (!string.IsNullOrWhiteSpace(textQuery))
        {
            cmd = $"grep -rnI -m 3 -- {AdbService.QuoteShell(textQuery)} {AdbService.QuoteShell(rootPath)} 2>/dev/null | head -n {maxResults}";
        }
        else
        {
            var pat = namePattern.Contains('*') ? namePattern : $"*{namePattern}*";
            cmd = $"find {AdbService.QuoteShell(rootPath)} -maxdepth 5 -iname {AdbService.QuoteShell(pat)} 2>/dev/null | head -n {maxResults}";
        }

        var res = await adb.ShellAsync(serial, cmd, TimeSpan.FromSeconds(30));
        var lines = res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToArray();

        return JsonSerializer.Serialize(new { serial, path = rootPath, count = lines.Length, matches = lines }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidTransferAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var direction = RequiredStr(args, "direction").ToLowerInvariant();
        var remotePath = NormalizeAndroidPath(RequiredStr(args, "remote_path"));
        var localPath = EnsureSafeLocalTransferPath(RequiredStr(args, "local_path"));

        if (direction == "pull")
        {
            var parent = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            var res = await adb.RunForDeviceAsync(serial, new[] { "pull", remotePath, localPath }, TimeSpan.FromMinutes(3));
            if (!res.Success) throw new InvalidOperationException(res.Combined);
            await NotifyBridgeLogAsync($"MCP baixou {remotePath} -> {localPath}");
            return JsonSerializer.Serialize(new { serial, direction, remotePath, localPath, output = res.Combined }, PrettyOpts);
        }

        if (direction == "push")
        {
            if (!File.Exists(localPath) && !Directory.Exists(localPath))
                throw new FileNotFoundException($"Caminho local nao encontrado: {localPath}");
            var res = await adb.RunForDeviceAsync(serial, new[] { "push", localPath, remotePath }, TimeSpan.FromMinutes(3));
            if (!res.Success) throw new InvalidOperationException(res.Combined);
            await NotifyBridgeLogAsync($"MCP enviou {localPath} -> {remotePath}");
            return JsonSerializer.Serialize(new { serial, direction, localPath, remotePath, output = res.Combined }, PrettyOpts);
        }

        throw new InvalidOperationException("direction deve ser 'pull' (celular -> PC) ou 'push' (PC -> celular).");
    }

    private static async Task<string> ToolAndroidScreenshotAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var outPath = Str(args, "output_path");
        if (string.IsNullOrWhiteSpace(outPath))
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DroidDeck");
            Directory.CreateDirectory(folder);
            outPath = Path.Combine(folder, $"mcp-capture-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
        }
        else
        {
            outPath = EnsureSafeLocalTransferPath(outPath);
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        }

        await ProcessRunner.RunBinaryToFileAsync(adb.AdbPath, new[] { "-s", serial, "exec-out", "screencap", "-p" }, outPath, TimeSpan.FromSeconds(25));
        await NotifyBridgeLogAsync($"MCP capturou tela em {outPath}");
        return JsonSerializer.Serialize(new { serial, path = outPath, bytes = new FileInfo(outPath).Length }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidUiInspectAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var (awake, locked) = await Harness.GetScreenStatusAsync(adb, serial);
        var (w, h) = await Harness.GetScreenBoundsAsync(adb, serial);
        var currentApp = await Harness.GetCurrentAppAsync(adb, serial);
        var nodes = locked ? Array.Empty<HarnessNode>() : await Harness.GetUiTreeAsync(adb, serial);

        return JsonSerializer.Serialize(new
        {
            serial,
            awake,
            locked,
            screen = new { width = w, height = h },
            currentApp,
            nodeCount = nodes.Count,
            nodes = nodes.Take(120).Select(n => new
            {
                n.Index,
                n.Text,
                n.Desc,
                id = n.ResourceId,
                n.Clickable,
                n.X,
                n.Y,
                n.W,
                n.H
            }).ToArray()
        }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidUiActAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var action = RequiredStr(args, "action").ToLowerInvariant();
        string detail;

        switch (action)
        {
            case "open_app":
            {
                var pkg = await Harness.OpenAppByNameAsync(adb, serial, RequiredStr(args, "app"));
                detail = $"App aberto: {pkg}";
                break;
            }
            case "tap_text":
            {
                var node = await Harness.TapTextOrUiAsync(adb, serial, RequiredStr(args, "query"));
                detail = $"Tocou em '{node.Label}' ({node.X}, {node.Y})";
                break;
            }
            case "tap":
            {
                var x = Int(args, "x", 0);
                var y = Int(args, "y", 0);
                await Harness.TapAsync(adb, serial, x, y);
                detail = $"Toque enviado em ({x}, {y})";
                break;
            }
            case "type":
            {
                await Harness.TypeTextAsync(adb, serial, RequiredStr(args, "text"));
                detail = "Texto digitado no campo em foco";
                break;
            }
            case "scroll":
            {
                var dir = Str(args, "direction", "down");
                await Harness.ScrollAsync(adb, serial, dir);
                detail = $"Rolagem '{dir}' executada";
                break;
            }
            case "swipe":
            {
                var dir = Str(args, "direction", "up");
                await Harness.SwipeAsync(adb, serial, dir);
                detail = $"Swipe '{dir}' executado";
                break;
            }
            case "press":
            {
                var key = RequiredStr(args, "key");
                await Harness.PressKeyAsync(adb, serial, key);
                detail = $"Tecla '{key}' enviada";
                break;
            }
            default:
                throw new InvalidOperationException("action deve ser: open_app, tap_text, tap, type, scroll, swipe ou press.");
        }

        await NotifyBridgeLogAsync($"MCP UI: {detail}");
        return JsonSerializer.Serialize(new { serial, action, detail, ok = true }, PrettyOpts);
    }

    private static async Task<string> ToolAndroidShellAsync(JsonElement args)
    {
        var (adb, serial) = await ResolveDeviceAsync(args);
        var command = RequiredStr(args, "command");
        var timeoutSec = Math.Clamp(Int(args, "timeout_seconds", 30), 3, 180);
        var res = await adb.ShellAsync(serial, command, TimeSpan.FromSeconds(timeoutSec));
        await NotifyBridgeLogAsync($"MCP shell: {command}");
        return JsonSerializer.Serialize(new
        {
            serial,
            exitCode = res.ExitCode,
            output = res.Output.TrimEnd(),
            error = res.Error.TrimEnd()
        }, PrettyOpts);
    }

    private static async Task<string> ToolDroidDeckAppControlAsync(JsonElement args)
    {
        var action = RequiredStr(args, "action").ToLowerInvariant();
        object payload = action switch
        {
            "status" => new { },
            "mirror_start" => new { embedded = Bool(args, "embedded", true) },
            "mirror_stop" => new { },
            "backup_now" => new { },
            "navigate" => new { page = Str(args, "page", "overview") },
            "open_files_path" => new { path = NormalizeAndroidPath(Str(args, "path", "/sdcard/Download")) },
            "notify" => new { message = RequiredStr(args, "message"), error = Bool(args, "error", false) },
            _ => throw new InvalidOperationException("action deve ser: status, mirror_start, mirror_stop, backup_now, navigate, open_files_path ou notify.")
        };

        var resp = await TryBridgeCallAsync(action, payload);
        if (resp is null)
            throw new InvalidOperationException("O aplicativo desktop DroidDeck nao esta aberto no momento. Abra o DroidDeck ou use as ferramentas android_* diretamente via ADB.");

        return JsonSerializer.Serialize(resp.Value, PrettyOpts);
    }

    private static async Task<string> ToolDroidDeckLocalFilesAsync(JsonElement args)
    {
        var operation = RequiredStr(args, "operation").ToLowerInvariant();
        var scope = Str(args, "scope", "transfer").ToLowerInvariant();
        var settings = SettingsStore.Load();

        var rootDir = scope switch
        {
            "transfer" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DroidDeck-Transfer"),
            "backups" => settings.BackupRoot,
            "screenshots" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DroidDeck"),
            _ => throw new InvalidOperationException("scope deve ser 'transfer', 'backups' ou 'screenshots'.")
        };
        Directory.CreateDirectory(rootDir);

        string ResolveSafeLocal(string rel)
        {
            var clean = (rel ?? "").Trim().TrimStart('/', '\\');
            var full = Path.GetFullPath(Path.Combine(rootDir, clean));
            var rootPrefix = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.Equals(Path.GetFullPath(rootDir), StringComparison.OrdinalIgnoreCase)
                && !full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Acesso fora da pasta autorizada do DroidDeck bloqueado.");
            }
            return full;
        }

        switch (operation)
        {
            case "list":
            {
                var dir = ResolveSafeLocal(Str(args, "relative_path"));
                if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"Pasta nao encontrada: {dir}");
                var dirs = Directory.GetDirectories(dir).Select(d => new { name = Path.GetFileName(d), type = "directory", fullPath = d });
                var files = Directory.GetFiles(dir).Select(f => new { name = Path.GetFileName(f), type = "file", bytes = new FileInfo(f).Length, fullPath = f });
                var items = dirs.Cast<object>().Concat(files).ToArray();
                return JsonSerializer.Serialize(new { scope, rootDir, directory = dir, count = items.Length, items }, PrettyOpts);
            }
            case "read":
            {
                var file = ResolveSafeLocal(RequiredStr(args, "relative_path"));
                if (!File.Exists(file)) throw new FileNotFoundException($"Arquivo nao encontrado: {file}");
                var text = await File.ReadAllTextAsync(file, Encoding.UTF8);
                return JsonSerializer.Serialize(new { file, bytes = new FileInfo(file).Length, content = text }, PrettyOpts);
            }
            case "write":
            {
                if (scope == "backups") throw new InvalidOperationException("A pasta de backups e somente leitura via MCP para preservar a integridade SHA-256.");
                var file = ResolveSafeLocal(RequiredStr(args, "relative_path"));
                var dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                var content = Str(args, "content");
                await File.WriteAllTextAsync(file, content, new UTF8Encoding(false));
                await NotifyBridgeLogAsync($"MCP gravou arquivo local {Path.GetFileName(file)}");
                return JsonSerializer.Serialize(new { file, bytes = new FileInfo(file).Length, ok = true }, PrettyOpts);
            }
            case "edit":
            {
                if (scope == "backups") throw new InvalidOperationException("A pasta de backups e somente leitura via MCP para preservar a integridade SHA-256.");
                var file = ResolveSafeLocal(RequiredStr(args, "relative_path"));
                if (!File.Exists(file)) throw new FileNotFoundException($"Arquivo nao encontrado: {file}");
                var oldText = RequiredStr(args, "old_text");
                var newText = Str(args, "new_text");
                var replaceAll = Bool(args, "replace_all", false);
                var original = await File.ReadAllTextAsync(file, Encoding.UTF8);
                var count = CountOccurrences(original, oldText);
                if (count == 0) throw new InvalidOperationException("Trecho 'old_text' nao encontrado no arquivo local.");
                if (!replaceAll && count > 1) throw new InvalidOperationException($"'old_text' aparece {count} vezes; informe mais contexto ou replace_all=true.");
                var updated = replaceAll ? original.Replace(oldText, newText, StringComparison.Ordinal) : ReplaceFirst(original, oldText, newText);
                await File.WriteAllTextAsync(file, updated, new UTF8Encoding(false));
                await NotifyBridgeLogAsync($"MCP editou arquivo local {Path.GetFileName(file)}");
                return JsonSerializer.Serialize(new { file, replacements = replaceAll ? count : 1, ok = true }, PrettyOpts);
            }
            default:
                throw new InvalidOperationException("operation deve ser: list, read, write ou edit.");
        }
    }

    // ==================== NAMED PIPE CLIENT ====================

    private static async Task NotifyBridgeLogAsync(string message)
    {
        try { await TryBridgeCallAsync("log", new { message }); } catch { }
    }

    private static async Task<JsonElement?> TryBridgeCallAsync(string command, object args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", BridgePipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
            await pipe.ConnectAsync(cts.Token);

            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);

            var req = JsonSerializer.Serialize(new { command, args });
            await writer.WriteLineAsync(req);

            using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var respLine = await reader.ReadLineAsync(readCts.Token);
            if (string.IsNullOrWhiteSpace(respLine)) return null;

            using var doc = JsonDocument.Parse(respLine);
            var root = doc.RootElement;
            if (root.TryGetProperty("ok", out var okEl) && !okEl.GetBoolean())
            {
                var err = root.TryGetProperty("error", out var errEl) ? errEl.GetString() : "Falha na ponte do DroidDeck.";
                throw new InvalidOperationException(err);
            }
            return root.TryGetProperty("data", out var dataEl) ? dataEl.Clone() : root.Clone();
        }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException) { return null; }
        catch (IOException) { return null; }
    }

    // ==================== HELPERS ====================

    private static string Str(JsonElement el, string prop, string fallback = "")
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    private static string RequiredStr(JsonElement el, string prop)
    {
        var value = Str(el, prop);
        if (string.IsNullOrEmpty(value))
            throw new InvalidOperationException($"Parametro obrigatorio ausente: '{prop}'.");
        return value;
    }

    private static int Int(JsonElement el, string prop, int fallback)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return fallback;
    }

    private static bool Bool(JsonElement el, string prop, bool fallback)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        return fallback;
    }

    private static int CountOccurrences(string source, string term)
    {
        if (string.IsNullOrEmpty(term)) return 0;
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(term, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += term.Length;
        }
        return count;
    }

    private static string ReplaceFirst(string source, string oldText, string newText)
    {
        var idx = source.IndexOf(oldText, StringComparison.Ordinal);
        return idx < 0 ? source : source[..idx] + newText + source[(idx + oldText.Length)..];
    }

    // ==================== MCP TOOL SCHEMAS ====================

    private static object[] GetToolDefinitions() =>
    [
        Tool("android_status",
            "Lista dispositivos Android conectados (USB/Wi-Fi), telemetria (bateria, armazenamento, RAM, Android, IP) e status do app DroidDeck.",
            new Dictionary<string, object>
            {
                ["serial"] = Prop("string", "Serial ADB opcional se houver mais de um aparelho conectado.")
            }),

        Tool("android_list_files",
            "Lista arquivos e pastas diretamente em um diretorio do smartphone Android (ex.: /sdcard/Download, /sdcard/Documents).",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho no Android (padrao: /sdcard/Download)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }),

        Tool("android_read_file",
            "Le o conteudo de um arquivo de texto diretamente no smartphone Android, com suporte a intervalo de linhas.",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho absoluto do arquivo no Android (ex.: /sdcard/Documents/notas.txt)."),
                ["start_line"] = Prop("integer", "Linha inicial (1-based, opcional)."),
                ["end_line"] = Prop("integer", "Linha final (inclusive, opcional)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["path"]),

        Tool("android_write_file",
            "Cria, sobrescreve ou acrescenta texto em um arquivo diretamente no smartphone Android (UTF-8 seguro).",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho do arquivo no Android (ex.: /sdcard/Documents/relatorio.md)."),
                ["content"] = Prop("string", "Conteudo textual completo para gravar."),
                ["append"] = Prop("boolean", "Se true, acrescenta ao final do arquivo existente em vez de sobrescrever."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["path", "content"]),

        Tool("android_edit_file",
            "Edita cirurgicamente um arquivo de texto diretamente no smartphone Android substituindo old_text por new_text.",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho do arquivo no Android."),
                ["old_text"] = Prop("string", "Trecho exato atual a substituir."),
                ["new_text"] = Prop("string", "Novo texto substituto."),
                ["replace_all"] = Prop("boolean", "Se true, substitui todas as ocorrencias; caso contrario exige correspondencia unica."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["path", "old_text", "new_text"]),

        Tool("android_delete_path",
            "Remove um arquivo ou pasta no smartphone Android (com protecao contra remocao de diretorios raiz do sistema).",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho do arquivo ou pasta no Android."),
                ["recursive"] = Prop("boolean", "Se true, remove pasta e conteudo recursivamente."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["path"]),

        Tool("android_mkdir",
            "Cria diretorios (mkdir -p) diretamente no smartphone Android.",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Caminho da pasta a criar no Android."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["path"]),

        Tool("android_search_files",
            "Busca arquivos por nome ou procura texto dentro de arquivos diretamente no smartphone Android.",
            new Dictionary<string, object>
            {
                ["path"] = Prop("string", "Diretorio base de busca no Android (padrao: /sdcard)."),
                ["name_pattern"] = Prop("string", "Padrao de nome de arquivo (ex.: *.txt, relatorio)."),
                ["text_query"] = Prop("string", "Texto para procurar dentro dos arquivos."),
                ["max_results"] = Prop("integer", "Limite de resultados (padrao: 50, maximo: 200)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }),

        Tool("android_transfer",
            "Transfere arquivos ou pastas entre o PC e o smartphone (pull baixa do celular para o PC; push envia do PC para o celular).",
            new Dictionary<string, object>
            {
                ["direction"] = Prop("string", "'pull' (celular -> PC) ou 'push' (PC -> celular)."),
                ["remote_path"] = Prop("string", "Caminho no Android."),
                ["local_path"] = Prop("string", "Caminho completo no Windows."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["direction", "remote_path", "local_path"]),

        Tool("android_screenshot",
            "Captura a tela atual do smartphone em PNG e salva no PC para inspecao visual.",
            new Dictionary<string, object>
            {
                ["output_path"] = Prop("string", "Caminho PNG opcional no Windows (padrao: Imagens\\DroidDeck)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }),

        Tool("android_ui_inspect",
            "Le a arvore de interface (Phone Harness uiautomator) da tela atual do smartphone, listando app em foco e elementos clicaveis com coordenadas.",
            new Dictionary<string, object>
            {
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }),

        Tool("android_ui_act",
            "Executa uma acao na interface do smartphone: open_app, tap_text, tap, type, scroll, swipe ou press.",
            new Dictionary<string, object>
            {
                ["action"] = Prop("string", "Acao: open_app, tap_text, tap, type, scroll, swipe ou press."),
                ["app"] = Prop("string", "Nome ou pacote do app (para open_app)."),
                ["query"] = Prop("string", "Texto/rotulo do botao na tela (para tap_text)."),
                ["x"] = Prop("integer", "Coordenada X (para tap)."),
                ["y"] = Prop("integer", "Coordenada Y (para tap)."),
                ["text"] = Prop("string", "Texto para digitar (para type)."),
                ["direction"] = Prop("string", "Direcao up/down/left/right (para scroll/swipe)."),
                ["key"] = Prop("string", "Tecla home, back, enter, recents, power, etc. (para press)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["action"]),

        Tool("android_shell",
            "Executa um comando adb shell diretamente no smartphone conectado.",
            new Dictionary<string, object>
            {
                ["command"] = Prop("string", "Comando shell Android."),
                ["timeout_seconds"] = Prop("integer", "Timeout em segundos (padrao: 30)."),
                ["serial"] = Prop("string", "Serial ADB opcional.")
            }, ["command"]),

        Tool("droiddeck_app_control",
            "Controla o aplicativo desktop DroidDeck aberto no PC (abrir/parar espelhamento, navegar para paineis, abrir pasta em Arquivos, iniciar backup, enviar notificacao).",
            new Dictionary<string, object>
            {
                ["action"] = Prop("string", "status, mirror_start, mirror_stop, backup_now, navigate, open_files_path ou notify."),
                ["embedded"] = Prop("boolean", "Para mirror_start: true abre integrado na janela, false abre solto."),
                ["page"] = Prop("string", "Para navigate: overview, files, apps, backups, flash, kernels, ai, harness ou system."),
                ["path"] = Prop("string", "Para open_files_path: pasta Android a exibir no painel Arquivos."),
                ["message"] = Prop("string", "Para notify: mensagem a exibir no toast do DroidDeck."),
                ["error"] = Prop("boolean", "Para notify: marca o toast como erro.")
            }, ["action"]),

        Tool("droiddeck_local_files",
            "Lista, le, cria ou edita arquivos nas pastas locais gerenciadas pelo DroidDeck no PC (transfer, backups ou screenshots).",
            new Dictionary<string, object>
            {
                ["operation"] = Prop("string", "list, read, write ou edit."),
                ["scope"] = Prop("string", "transfer (Downloads\\DroidDeck-Transfer), backups ou screenshots (padrao: transfer)."),
                ["relative_path"] = Prop("string", "Caminho relativo dentro da pasta escolhida."),
                ["content"] = Prop("string", "Conteudo para write."),
                ["old_text"] = Prop("string", "Trecho original para edit."),
                ["new_text"] = Prop("string", "Novo trecho para edit."),
                ["replace_all"] = Prop("boolean", "Para edit: substituir todas as ocorrencias.")
            }, ["operation"])
    ];

    private static object Tool(string name, string description, Dictionary<string, object> properties, string[]? required = null) => new
    {
        name,
        description,
        inputSchema = new
        {
            type = "object",
            properties,
            required = required ?? Array.Empty<string>()
        }
    };

    private static object Prop(string type, string description) => new { type, description };
}
