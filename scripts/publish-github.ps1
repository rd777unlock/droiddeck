<#
.SYNOPSIS
    Publica o codigo-fonte limpo do DroidDeck 2.9.0 e os pacotes da Release v2.9.0 no GitHub.
    Usa autenticacao oficial interativa do GitHub CLI (gh auth login) — nenhuma senha passa por scripts.
#>
param(
    [string]$RepoName = "droiddeck",
    [switch]$Private
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Find-Bin($name, $fallbacks) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($p in $fallbacks) { if (Test-Path $p) { return $p } }
    return $null
}

$git = Find-Bin 'git' @('C:\Program Files\Git\cmd\git.exe', "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe")
$gh  = Find-Bin 'gh'  @('C:\Program Files\GitHub CLI\gh.exe', "$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe")

if (-not $git) {
    Write-Host "Instalando Git oficial via WinGet..."
    winget install --id Git.Git -e --silent --accept-package-agreements --accept-source-agreements
    $git = Find-Bin 'git' @('C:\Program Files\Git\cmd\git.exe', "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe")
}
if (-not $gh) {
    Write-Host "Instalando GitHub CLI oficial via WinGet..."
    winget install --id GitHub.cli -e --silent --accept-package-agreements --accept-source-agreements
    $gh = Find-Bin 'gh' @('C:\Program Files\GitHub CLI\gh.exe', "$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe")
}

& $gh auth status 2>$null
if ($LASTEXITCODE -ne 0) {
    Write-Host "Abrindo login oficial do GitHub no navegador..."
    & $gh auth login --web --git-protocol https
}

if (-not (Test-Path (Join-Path $root '.git'))) {
    & $git init -b main
}
if (-not (& $git config user.name)) { & $git config user.name "DroidDeck Maintainer" }
if (-not (& $git config user.email)) { & $git config user.email "maintainers@droiddeck.local" }

& $git add -A
$pending = & $git status --porcelain
if ($pending) {
    & $git commit -m "DroidDeck 2.9.0 — Limpar Virus 1-Clique, MDM Real Android Enterprise, Paleta Ctrl+K, Comunidade e Drivers Diretos"
}

$vis = if ($Private) { '--private' } else { '--public' }
$hasOrigin = (& $git remote) -contains 'origin'
if (-not $hasOrigin) {
    & $gh repo create $RepoName $vis --source . --remote origin --push
} else {
    & $git push -u origin main
}

$stage29 = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'Downloads\DroidDeck-2.9.0-Releases'
if (Test-Path $stage29) {
    $assets = @(Get-ChildItem -File $stage29 | ForEach-Object { $_.FullName })
    Write-Host "Publicando Release v2.9.0 com $($assets.Count) arquivo(s)..."
    & $gh release create v2.9.0 $assets --title "DroidDeck 2.9.0" --notes "Atualizacao 2.9.0: Limpar Virus 1-Clique (ADB + Windows Defender), Vendas Parceladas & Bloqueio Real MDM Android Enterprise (Device Owner + Kiosk no APK 2.9.0), Paleta Spotlight Ctrl+K + Rotinas de 1 Clique, Comunidade Moderada, Limpeza Segura de Bloatware gratuita, Drivers USB diretos sem redirect, Monitor SVG de Bateria/Temperatura e Instalador sem erros."
}
Write-Host "Publicacao no GitHub concluida!"
