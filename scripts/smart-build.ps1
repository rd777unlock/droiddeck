<#
.SYNOPSIS
    DroidDeck Smart Build — Compilacao incremental com cache SHA-256 por modulo.
    Evita recompilar Windows, MCP, Linux, Android ou iOS quando os arquivos fonte nao mudaram.
#>
param(
    [switch]$Force,
    [switch]$SkipInstaller,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifestPath = Join-Path $root '.build-cache-manifest.json'

function Get-ModuleHash([string[]]$Paths) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $sb = New-Object System.Text.StringBuilder
        foreach ($p in $Paths) {
            $full = Join-Path $root $p
            if (Test-Path $full -PathType Container) {
                $files = Get-ChildItem -Recurse -File $full |
                    Where-Object { $_.FullName -notmatch '\\(bin|obj|build|build-\d+|publish-|installer-stage|release)\\' } |
                    Sort-Object FullName
                foreach ($f in $files) {
                    $h = (Get-FileHash -Algorithm SHA256 -Path $f.FullName).Hash
                    [void]$sb.AppendLine("$($f.FullName.Substring($root.Length))=$h")
                }
            } elseif (Test-Path $full -PathType Leaf) {
                $h = (Get-FileHash -Algorithm SHA256 -Path $full).Hash
                [void]$sb.AppendLine("$p=$h")
            }
        }
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
        return ([System.BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

$prev = @{}
if ((Test-Path $manifestPath) -and (-not $Force)) {
    try {
        $raw = Get-Content -Raw $manifestPath | ConvertFrom-Json
        foreach ($prop in $raw.PSObject.Properties) { $prev[$prop.Name] = [string]$prop.Value }
    } catch { $prev = @{} }
}

$modules = [ordered]@{
    windows = @('DeviceHub.csproj','Program.cs','MainForm.cs','Models.cs','AdbService.cs','BackupService.cs','DeviceAiService.cs','DriverService.cs','EmbeddedScrcpyHost.cs','FinanceLockBetaService.cs','IosService.cs','IpswService.cs','KernelService.cs','McpBridgeServer.cs','PhoneHarnessService.cs','PhoneKeyboardBridgeService.cs','SecurityCleanerService.cs','UpdateService.cs','ui','installer\DroidDeck.iss')
    mcp     = @('mcp\DroidDeck.Mcp.csproj','mcp\Program.cs','Models.cs','AdbService.cs','PhoneHarnessService.cs','BackupService.cs','IosService.cs')
    linux   = @('linux\DroidDeck.Linux.csproj','linux\Program.cs','linux\install-linux.sh','ui')
    android = @('android\DroidDeckAndroid\AndroidManifest.xml','android\DroidDeckAndroid\java','android\DroidDeckAndroid\res')
    ios     = @('ios\DroidDeckIOS','.github\workflows\build-ios.yml')
}

$current = [ordered]@{}
$changed = @()
$skipped = @()

foreach ($name in $modules.Keys) {
    $hash = Get-ModuleHash $modules[$name]
    $current[$name] = $hash
    if ($Force -or (-not $prev.ContainsKey($name)) -or ($prev[$name] -ne $hash)) {
        $changed += $name
    } else {
        $skipped += $name
    }
}

Write-Host "=== DroidDeck Smart Build (Supervisor de Eficiencia) ==="
Write-Host ("Modulos reaproveitados do cache (pulados): " + ($(if ($skipped.Count -gt 0) { $skipped -join ', ' } else { 'nenhum' })))
Write-Host ("Modulos alterados (para compilar):         " + ($(if ($changed.Count -gt 0) { $changed -join ', ' } else { 'nenhum — tudo ja atualizado!' })))

if ($DryRun) {
    Write-Host "[DryRun] Nenhuma compilacao executada."
    exit 0
}

if ($changed.Count -eq 0) {
    Write-Host "Economia maxima: 0 compilacoes necessarias."
    exit 0
}

if ($changed -contains 'windows') {
    Write-Host "-> Compilando Windows x64..."
    Get-Process -Name 'DeviceHub','DroidDeck' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    dotnet publish "$root\DeviceHub.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "$root\publish-win"
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar Windows" }
    Copy-Item -Force "$root\publish-win\DeviceHub.exe" "$root\installer-stage\DroidDeck.exe"
    $localApp = Join-Path $env:LOCALAPPDATA 'Programs\DroidDeck'
    if (Test-Path $localApp) { Copy-Item -Force "$root\publish-win\DeviceHub.exe" (Join-Path $localApp 'DroidDeck.exe') }
}

if ($changed -contains 'mcp') {
    Write-Host "-> Compilando MCP (win-x64 e linux-x64)..."
    dotnet publish "$root\mcp\DroidDeck.Mcp.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o "$root\publish-mcp-win"
    if ($LASTEXITCODE -ne 0) { throw "Falha MCP win-x64" }
    dotnet publish "$root\mcp\DroidDeck.Mcp.csproj" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o "$root\publish-mcp-linux"
    if ($LASTEXITCODE -ne 0) { throw "Falha MCP linux-x64" }
    Copy-Item -Force "$root\publish-mcp-win\DroidDeck.Mcp.exe" "$root\installer-stage\DroidDeck.Mcp.exe"
    $localApp = Join-Path $env:LOCALAPPDATA 'Programs\DroidDeck'
    if (Test-Path $localApp) { Copy-Item -Force "$root\publish-mcp-win\DroidDeck.Mcp.exe" (Join-Path $localApp 'DroidDeck.Mcp.exe') }
}

if ((-not $SkipInstaller) -and (($changed -contains 'windows') -or ($changed -contains 'mcp') -or ($changed -contains 'android'))) {
    $iscc = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($iscc) {
        Write-Host "-> Gerando instalador Inno Setup..."
        & $iscc "$root\installer\DroidDeck.iss"
        if ($LASTEXITCODE -ne 0) { throw "ISCC falhou" }
    }
}

if (($changed -contains 'linux') -or ($changed -contains 'mcp')) {
    if ($changed -contains 'linux') {
        Write-Host "-> Compilando Linux x64..."
        dotnet publish "$root\linux\DroidDeck.Linux.csproj" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o "$root\publish-linux"
        if ($LASTEXITCODE -ne 0) { throw "Falha Linux" }
    }
    Write-Host "-> Empacotando tar.gz Linux..."
    $linuxStage = Join-Path $root 'linux-stage-smart'
    if (Test-Path $linuxStage) { Remove-Item -Recurse -Force $linuxStage }
    New-Item -ItemType Directory -Force -Path $linuxStage | Out-Null
    Copy-Item -Force "$root\publish-linux\droiddeck" "$linuxStage\droiddeck"
    Copy-Item -Force "$root\publish-mcp-linux\DroidDeck.Mcp" "$linuxStage\DroidDeck.Mcp"
    $shText = (Get-Content -Raw "$root\linux\install-linux.sh") -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText("$linuxStage\install-linux.sh", $shText, (New-Object System.Text.UTF8Encoding($false)))
    & tar.exe -czf "$root\release\DroidDeck-Linux-2.9.0-x64.tar.gz" -C $linuxStage .
    Remove-Item -Recurse -Force $linuxStage
}

if ($changed -contains 'ios') {
    Write-Host "-> Empacotando iOS Beta ZIP..."
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $iosZip = Join-Path $root 'release\DroidDeck-iOS-Beta-2.9.0.zip'
    if (Test-Path $iosZip) { Remove-Item -Force $iosZip }
    [System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'ios\DroidDeckIOS'), $iosZip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
}

$current | ConvertTo-Json | Set-Content -Encoding UTF8 $manifestPath
Write-Host "Manifesto incremental salvo em $manifestPath."
