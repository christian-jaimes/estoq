# Builds the estoq Windows installer: artifacts\estoq-setup-<version>.exe
# Usage: .\scripts\build-installer.ps1 [-Version 0.1.0]
# Needs: the .NET SDK from global.json. Inno Setup 6 is downloaded and installed for the current user on first run if missing.
# The app is published unpackaged and self-contained (no MSIX, no certificate, no .NET or Windows App Runtime install on the target PC).
# google-oauth.json at the repository root (git-ignored) is bundled when it exists, the same way a normal build does.
param([string]$Version = '0.1.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root 'artifacts\publish'
$out = Join-Path $root 'artifacts'

Get-Process estoq -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish "$root\src\estoq.App\estoq.App.csproj" -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsPackageType=None -p:Version=$Version -p:PublishReadyToRun=false -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
if (-not (Test-Path "$publish\estoq.exe")) { throw 'estoq.exe is missing from the publish folder.' }

function Find-Iscc {
    $candidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue).Source,
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    # Inno Setup registers its install folder; this also finds per-user installs in other places.
    foreach ($key in 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
                     'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
                     'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1') {
        $dir = (Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation
        if ($dir) { $candidates += (Join-Path $dir 'ISCC.exe') }
    }
    $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}

$iscc = Find-Iscc
if (-not $iscc) {
    # No admin rights and no winget needed: the Inno Setup compiler is also published as a NuGet package on nuget.org
    # (the same host dotnet already uses), so it is fetched into artifacts\tools once and reused.
    Write-Host 'Inno Setup 6 not found. Fetching the compiler from nuget.org (one time)...'
    $tools = Join-Path $out 'tools\innosetup'
    $found = Get-ChildItem $tools -Recurse -Filter ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $found) {
        New-Item -ItemType Directory -Force $tools | Out-Null
        $index = Invoke-RestMethod 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/index.json'
        $latest = $index.versions | Where-Object { $_ -notmatch '-' -and $_ -like '6.*' } | Select-Object -Last 1
        $pkg = Join-Path $env:TEMP "tools.innosetup.$latest.zip"
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$latest/tools.innosetup.$latest.nupkg" -OutFile $pkg -UseBasicParsing
        Expand-Archive $pkg -DestinationPath $tools -Force
        Remove-Item $pkg -ErrorAction SilentlyContinue
        $found = Get-ChildItem $tools -Recurse -Filter ISCC.exe | Select-Object -First 1
    }
    if ($found) { $iscc = $found.FullName }
}
if (-not $iscc) { throw 'Inno Setup 6 could not be found or fetched. Install it from https://jrsoftware.org/isdl.php, then run this script again.' }

$defines = @("/DAppVersion=$Version", "/DSourceDir=$publish", "/DOutputDir=$out")
# Spanish setup text ships with the full Inno Setup install; the lighter package may not have it.
if (Test-Path (Join-Path (Split-Path $iscc) 'Languages\Spanish.isl')) { $defines += '/DWithSpanish=1' }
& $iscc @defines "$root\installer\estoq.iss"
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
Write-Host "Installer: $out\estoq-setup-$Version.exe"
