<#
.SYNOPSIS
  Builds MusicApp for Windows: a self-contained win-x64 publish of MusicApp.Windows, then the
  Inno Setup installer MusicApp-Setup-<version>.exe.

.EXAMPLE
  pwsh native/packaging/windows/build.ps1
  pwsh native/packaging/windows/build.ps1 -Version 0.3.1 -OutputDir C:\out

  Needs the .NET 10 SDK and Inno Setup 6 (ISCC.exe on PATH or in its default folder;
  `choco install innosetup` or `winget install JRSoftware.InnoSetup`).

  Everything dotnet and ISCC print goes to the console (CI logs show it all). The installer's path is
  written to <OutputDir>\installer-path.txt and, on GitHub Actions, as `installer=<path>` to
  $env:GITHUB_OUTPUT. Nothing is written to the pipeline, so don't pipe this script.
#>
[CmdletBinding()]
param(
    # Defaults to <Version> in native/Directory.Build.props.
    [string] $Version,
    # Where MusicApp-Setup-<version>.exe goes. Defaults to native/artifacts/installer.
    [string] $OutputDir,
    # Only publish (for the UI tests); no installer.
    [switch] $SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$native = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $native 'src\MusicApp.Windows\MusicApp.Windows.csproj'
$publishDir = Join-Path $native 'artifacts\publish\MusicApp.Windows'
if (-not $OutputDir) { $OutputDir = Join-Path $native 'artifacts\installer' }

if (-not $Version) {
    [xml] $props = Get-Content (Join-Path $native 'Directory.Build.props')
    $Version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, got '$Version'" }
Write-Host "MusicApp $Version"

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

# Self-contained .NET and Windows App SDK: runs on a clean PC. ReadyToRun: faster start.
dotnet publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publishDir `
    -p:Platform=x64 `
    -p:PublishReadyToRun=true `
    -p:Version=$Version | Out-Host
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$exe = Join-Path $publishDir 'MusicApp.exe'
if (-not (Test-Path $exe)) { throw "Publish did not produce $exe" }
# The compiled XAML/resources index. MRT Core loads resources.pri (or <exe>.pri) next to the exe;
# without it the app can't load any page.
$pri = @(Get-ChildItem -Path $publishDir -Filter '*.pri' -File | Select-Object -ExpandProperty Name)
Write-Host "Resource indexes: $($pri -join ', ')"
if (-not ($pri -contains 'resources.pri' -or $pri -contains 'MusicApp.pri')) {
    Get-ChildItem $publishDir | Select-Object -First 60 | Format-Table Name, Length | Out-String | Write-Host
    throw "Publish is missing resources.pri"
}
foreach ($required in @('Microsoft.WinUI.dll', 'Microsoft.WindowsAppRuntime.dll', 'Assets\MusicApp.ico')) {
    if (-not (Test-Path (Join-Path $publishDir $required))) { throw "Publish is missing $required" }
}
# llama.cpp (on-device AI): only win-x64's natives ship (MusicApp.Windows.csproj, KeepOnlyWindowsLlamaRuntimes).
$runtimesDir = Join-Path $publishDir 'runtimes'
if (Test-Path $runtimesDir) {
    $otherLlama = @(Get-ChildItem -Path $runtimesDir -Directory | Where-Object { $_.Name -ne 'win-x64' } |
        Where-Object { @(Get-ChildItem -Path $_.FullName -Recurse -File -Include 'llama*', 'ggml*', 'mtmd*', 'libllama*', 'libggml*', 'libmtmd*').Count -gt 0 } |
        Select-Object -ExpandProperty Name)
    if ($otherLlama.Count -gt 0) { throw "Publish holds llama.cpp runtimes for other platforms: $($otherLlama -join ', ')" }
}
$files = @(Get-ChildItem -Path $publishDir -Recurse -File)
Write-Host ("Published to {0}: {1} files, {2:N1} MB" -f $publishDir, $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB))

if ($SkipInstaller) { return }

# Get-Command returns $null when ISCC isn't on PATH; reading .Source off $null throws under StrictMode.
$isccCommand = Get-Command 'iscc.exe' -ErrorAction SilentlyContinue
$iscc = if ($isccCommand) { $isccCommand.Source } else { $null }
if (-not $iscc) {
    $iscc = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found. Install it: choco install innosetup' }
Write-Host "Inno Setup: $iscc"

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
& $iscc "/DAppVersion=$Version" "/DPublishDir=$publishDir" "/DOutputDir=$OutputDir" (Join-Path $PSScriptRoot 'MusicApp.iss') | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }

$installer = Join-Path $OutputDir "MusicApp-Setup-$Version.exe"
if (-not (Test-Path $installer)) { throw "Expected $installer" }
Write-Host ("Installer: {0} ({1:N1} MB)" -f $installer, ((Get-Item $installer).Length / 1MB))
Set-Content -Path (Join-Path $OutputDir 'installer-path.txt') -Value $installer -Encoding utf8
if ($env:GITHUB_OUTPUT) { "installer=$installer" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8 }
