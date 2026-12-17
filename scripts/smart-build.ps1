<#
.SYNOPSIS
    DroidDeck Smart Build + Auto-Publish GitHub.
    Compila apenas os modulos alterados (cache SHA-256), valida privacidade e publica automaticamente
    no GitHub (commit + push na main + atualizacao da Release v<versao>) sempre que o app for atualizado.
#>
param(
    [switch]$Force,
    [switch]$SkipInstaller,
    [switch]$NoPublish,
    [switch]$DryRun,
    [string]$CommitMessage = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifestPath = Join-Path $root '.build-cache-manifest.json'

function Find-Bin($name, $fallbacks) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($p in $fallbacks) { if (Test-Path $p) { return $p } }
    return $null
}

# Detecta versao atual direto de UpdateService.cs
$updateSrc = Get-Content -Raw (Join-Path $root 'UpdateService.cs')
$appVersion = if ($updateSrc -match 'CurrentVersion\s*=\s*"([^"]+)"') { $Matches[1] } else { '2.9.0' }

function Get-ModuleHash([string[]]$Paths) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $sb = New-Object System.Text.StringBuilder
        foreach ($p in $Paths) {
            $full = Join-Path $root $p
            if (Test-Path $full -PathType Container) {
                $files = Get-ChildItem -Recurse -File $full |
                    Where-Object { $_.FullName -notmatch '\\(bin|obj|build|build-\d+|build-out|publish-[^\\]+|installer-stage|release)\\' } |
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
    windows = @('DeviceHub.csproj','Program.cs','MainForm.cs','Models.cs','AdbService.cs','BackupService.cs','BenchTestService.cs','DeviceAiService.cs','DriverService.cs','EmbeddedScrcpyHost.cs','FinanceLockBetaService.cs','IosService.cs','IpswService.cs','KernelService.cs','McpBridgeServer.cs','PhoneHarnessService.cs','PhoneKeyboardBridgeService.cs','SecurityCleanerService.cs','UpdateService.cs','ui','installer\DroidDeck.iss')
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

Write-Host "=== DroidDeck Smart Build v$appVersion (Build Incremental + Auto-Publish GitHub) ==="
Write-Host ("Modulos reaproveitados do cache (pulados): " + ($(if ($skipped.Count -gt 0) { $skipped -join ', ' } else { 'nenhum' })))
Write-Host ("Modulos alterados (para compilar):         " + ($(if ($changed.Count -gt 0) { $changed -join ', ' } else { 'nenhum — tudo ja atualizado!' })))

if ($DryRun) {
    Write-Host "[DryRun] Nenhuma compilacao ou publicacao executada."
    exit 0
}

# Auditoria de segredos e chaves privadas antes de qualquer build/push
$secretPattern = 'ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|BEGIN (RSA |EC )?PRIVATE KEY'
$srcCheck = Get-ChildItem -Path $root -Recurse -File | Where-Object {
    $_.FullName -notmatch '\\(bin|obj|publish-[^\\]+|portable|installer-stage|release|\.git|build-out)\\' -and
    $_.Extension -in '.cs','.js','.html','.css','.json','.iss','.ps1','.java','.xml','.md','.csproj','.sh','.yml','.swift'
}
foreach ($sf in $srcCheck) {
    if ($sf.Name -in 'smart-build.ps1','auto-release.yml') { continue }
    $hit = Select-String -Path $sf.FullName -Pattern $secretPattern -CaseSensitive:$false -ErrorAction SilentlyContinue
    if ($hit) { throw "BLOQUEIO DE SEGURANCA: credencial ou chave privada detectada em $($sf.FullName)" }
}

if ($changed -contains 'windows') {
    Write-Host "-> Compilando Windows x64..."
    Get-Process -Name 'DeviceHub','DroidDeck' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $pubUi = Join-Path $root 'publish-win\ui'
    if (Test-Path $pubUi) { Remove-Item -Recurse -Force $pubUi }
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
    & tar.exe -czf "$root\release\DroidDeck-Linux-$appVersion-x64.tar.gz" -C $linuxStage .
    Remove-Item -Recurse -Force $linuxStage
}

if ($changed -contains 'ios') {
    Write-Host "-> Empacotando iOS Beta ZIP..."
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $iosZip = Join-Path $root "release\DroidDeck-iOS-Beta-$appVersion.zip"
    if (Test-Path $iosZip) { Remove-Item -Force $iosZip }
    [System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'ios\DroidDeckIOS'), $iosZip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
}

$current | ConvertTo-Json | Set-Content -Encoding UTF8 $manifestPath
Write-Host "Manifesto incremental salvo em $manifestPath."

# Publicacao automatica no GitHub sempre que houver atualizacao
if (-not $NoPublish) {
    $git = Find-Bin 'git' @(
        "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Git.MinGit_Microsoft.Winget.Source_8wekyb3d8bbwe\cmd\git.exe",
        'C:\Program Files\Git\cmd\git.exe',
        "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe"
    )
    $gh = Find-Bin 'gh' @(
        'D:\Program Files\GitHub CLI\gh.exe',
        'C:\Program Files\GitHub CLI\gh.exe',
        "$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe"
    )

    if ($git -and $gh -and (Test-Path (Join-Path $root '.git'))) {
        Set-Location $root
        $env:PATH = "$(Split-Path $git);$(Split-Path $gh);$env:PATH"
        $ErrorActionPreference = 'Continue'
        & $gh auth status 2>$null | Out-Null
        $logged = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = 'Stop'

        if ($logged) {
            Write-Host "-> Sincronizando atualizacao automaticamente com o GitHub (v$appVersion)..."
            & $git add -A
            $pending = @(& $git status --porcelain)
            if ($pending.Count -gt 0) {
                $msg = if ([string]::IsNullOrWhiteSpace($CommitMessage)) {
                    "release: atualizacao automatica DroidDeck v$appVersion ($($changed -join ', '))"
                } else { $CommitMessage }
                & $git commit -m $msg
            }
            & $git push -u origin main

            # Atualiza Release v<appVersion> com instaladores gerados localmente
            $releaseAssets = @()
            $setupPath = Join-Path $root "release\DroidDeck-Setup-$appVersion.exe"
            if (Test-Path $setupPath) { $releaseAssets += $setupPath }
            $apkPath = Join-Path $root "release\DroidDeck-Android-$appVersion.apk"
            if (Test-Path $apkPath) { $releaseAssets += $apkPath }
            $linuxPath = Join-Path $root "release\DroidDeck-Linux-$appVersion-x64.tar.gz"
            if (Test-Path $linuxPath) { $releaseAssets += $linuxPath }

            if ($releaseAssets.Count -gt 0) {
                $tag = "v$appVersion"
                $ErrorActionPreference = 'Continue'
                & $gh release view $tag 2>$null | Out-Null
                $relExists = ($LASTEXITCODE -eq 0)
                $ErrorActionPreference = 'Stop'

                if ($relExists) {
                    & $gh release upload $tag @releaseAssets --clobber
                } else {
                    & $gh release create $tag @releaseAssets --title "DroidDeck $appVersion" --notes "Atualizacao automatica DroidDeck $appVersion." --latest
                }
                Write-Host "Release $tag atualizada automaticamente no GitHub!"
            }
        } else {
            Write-Host "[Aviso] GitHub CLI nao autenticado — pulando auto-publish (rode 'gh auth login')."
        }
    }
}
