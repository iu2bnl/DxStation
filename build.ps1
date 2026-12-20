# Compila DxStation e crea l'installer DxStation_setup.exe.
# Uso:  powershell -ExecutionPolicy Bypass -File build.ps1
# Richiede: .NET 8 SDK e Inno Setup 6.3 o successivo.
param(
    [string]$WorkDir = (Join-Path $PSScriptRoot 'build'),   # file intermedi (usa un percorso breve se il progetto è in una cartella molto profonda)
    [string]$OutDir = (Join-Path $PSScriptRoot 'dist'),     # dove finisce DxStation_setup.exe
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 non trovato: installalo da https://jrsoftware.org/isdl.php' }

if (-not $SkipTests) {
    Write-Host '== Test automatici ==' -ForegroundColor Cyan
    dotnet build (Join-Path $PSScriptRoot 'src\Tools') -c Release -nologo -v q --artifacts-path $WorkDir
    if ($LASTEXITCODE -ne 0) { throw 'Compilazione degli strumenti non riuscita' }
    dotnet (Join-Path $WorkDir 'bin\DxStation.Tools\release\dxstation-tools.dll') test (Join-Path $PSScriptRoot 'src\App')
    if ($LASTEXITCODE -ne 0) { throw 'Test falliti: installer non creato' }
}

Write-Host '== Pubblicazione dell''app (self-contained, win-x64) ==' -ForegroundColor Cyan
dotnet publish (Join-Path $PSScriptRoot 'src\App') -c Release -r win-x64 --self-contained true -nologo -v q --artifacts-path $WorkDir
if ($LASTEXITCODE -ne 0) { throw 'Pubblicazione non riuscita' }
$appDir = Join-Path $WorkDir 'publish\DxStation\release_win-x64'
if (-not (Test-Path (Join-Path $appDir 'DxStation.exe'))) { throw "DxStation.exe non trovato in $appDir" }

Write-Host '== Creazione dell''installer ==' -ForegroundColor Cyan
New-Item -ItemType Directory -Force $OutDir | Out-Null
& $iscc /Qp "/DAppDir=$appDir" "/DOutDir=$OutDir" (Join-Path $PSScriptRoot 'installer\DxStation.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup ha segnalato un errore' }

$setup = Get-Item (Join-Path $OutDir 'DxStation_setup.exe')
Write-Host ("Fatto: {0} ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
