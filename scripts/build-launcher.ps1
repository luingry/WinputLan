<#
    Builds the native programs of administrator mode (src/WinputLan.Launcher) with the installed MSVC tools.
    Default: WinputLan.Launcher.exe next to WinputLan.exe, plus the test builds used by the loopback suite.
    -Package <folder>: only WinputLan.AdminSetup.exe, into that folder, with the SHA-256 list of its files built in.
    Works in Windows PowerShell 5.1 and PowerShell 7.
#>
[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration = 'Release', [string]$Package = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'src/WinputLan.Launcher'
$work = Join-Path $root "artifacts/native/$Configuration"
$utf8 = New-Object System.Text.UTF8Encoding($false)
New-Item -ItemType Directory -Force $work | Out-Null

$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
[IO.File]::WriteAllText((Join-Path $work 'version.h'), "#define APP_VERSION `"$version`"`n#define APP_VERSION_NUMBERS $($version.Replace('.', ','))`n", $utf8)

$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'Visual Studio Build Tools (C++) are required to build the launcher: vswhere.exe not found.' }
$studio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
if (-not $studio) { throw 'Visual Studio Build Tools with the C++ x64 tools are required to build the launcher.' }
$vcvars = Join-Path $studio 'VC\Auxiliary\Build\vcvars64.bat'

# vcvars changes variables that MSBuild reads (Platform), so it only ever runs inside this child cmd.
function Invoke-Compiler([string]$name, [string]$main, [string]$output, [string]$options) {
    $objects = Join-Path $work $name
    New-Item -ItemType Directory -Force $objects, (Split-Path -Parent $output) | Out-Null
    $script = Join-Path $objects 'build.cmd'
    $lines = @(
        '@echo off'
        "set `"PATH=%SystemRoot%\System32;%SystemRoot%;$(Split-Path -Parent $vswhere)`""
        "call `"$vcvars`" >nul || exit /b 1"
        "cd /d `"$source`" || exit /b 1"
        "rc /nologo /i `"$work`" /fo `"$objects\version.res`" version.rc || exit /b 1"
        ("cl /nologo /std:c++17 /O1 /W4 /WX /MT /EHsc /GS /guard:cf /utf-8 /Brepro /DUNICODE /D_UNICODE /D_WIN32_WINNT=0x0A00 /DWIN32_LEAN_AND_MEAN /DNOMINMAX " +
         "$options /I`"$objects`" /Fo`"$objects\\`" /Fe`"$output`" common.cpp $main `"$objects\version.res`" " +
         "/link /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT /HIGHENTROPYVA /GUARD:CF /CETCOMPAT /DEPENDENTLOADFLAG:0x800 /Brepro /MANIFEST:NO /INCREMENTAL:NO " +
         'advapi32.lib shell32.lib ole32.lib user32.lib userenv.lib bcrypt.lib || exit /b 1'))
    [IO.File]::WriteAllText($script, ($lines -join "`r`n") + "`r`n", [Text.Encoding]::Default)
    & "$env:SystemRoot\System32\cmd.exe" /d /c "`"$script`"" | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $output)) { throw "Building $name failed." }
}

function Write-PackageList([string]$name, [string]$folder) {
    $objects = Join-Path $work $name
    New-Item -ItemType Directory -Force $objects | Out-Null
    $base = (Resolve-Path $folder).Path.TrimEnd('\') + '\'
    $lines = Get-ChildItem $base -File -Recurse | Sort-Object FullName | ForEach-Object {
        $relative = $_.FullName.Substring($base.Length).Replace('\', '\\')
        "    { L`"$relative`", `"$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())`" },"
    }
    if (-not $lines) { throw "No files to list in $folder" }
    [IO.File]::WriteAllText((Join-Path $objects 'package.inc'), ($lines -join "`n") + "`n", $utf8)
}

if ($Package) {
    $setup = Join-Path $Package 'WinputLan.AdminSetup.exe'
    if (Test-Path $setup) { Remove-Item $setup }
    Write-PackageList 'setup' $Package
    Invoke-Compiler 'setup' 'setup.cpp' $setup ''
    return
}

Invoke-Compiler 'launcher' 'launcher.cpp' (Join-Path $root "src/WinputLan/bin/$Configuration/net48/WinputLan.Launcher.exe") ''

# Test builds: same code, without the checks that need an administrator, and with a package of two known files.
$tests = Join-Path $root "tests/WinputLan.Loopback/bin/$Configuration/net48/native"
$sample = Join-Path $work 'sample'
if (Test-Path $sample) { Remove-Item $sample -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $sample 'sub/folder') | Out-Null
Copy-Item (Join-Path $root "tests/WinputLan.Loopback/bin/$Configuration/net48/WinputLan.Loopback.exe") (Join-Path $sample 'WinputLan.Hosted.exe')
[IO.File]::WriteAllText((Join-Path $sample 'sub/folder/file.txt'), 'package file', $utf8)
Write-PackageList 'setup-test' $sample
Invoke-Compiler 'launcher-test' 'launcher.cpp' (Join-Path $tests 'launcher-test.exe') '/DWINPUTLAN_TEST'
Invoke-Compiler 'setup-test' 'setup.cpp' (Join-Path $tests 'setup-test.exe') '/DWINPUTLAN_TEST'
if (Test-Path (Join-Path $tests 'package')) { Remove-Item (Join-Path $tests 'package') -Recurse -Force }
Copy-Item $sample (Join-Path $tests 'package') -Recurse
Write-Host 'Winput LAN launcher built.' -ForegroundColor Green
