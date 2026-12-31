# Builds the program with the C# compiler that comes with Windows, so there is nothing to install.
#
#   build.ps1                        out\KatanaPresetLoader.exe
#   build.ps1 -Test                  the tests as well, and runs them
#   build.ps1 -Tool tools\Probe.cs   one of the small tools instead
param([switch]$Test, [string]$Tool, [string]$Out = "$PSScriptRoot\out")

$ErrorActionPreference = 'Stop'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$gac = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"
$token = 'v4.0_4.0.0.0__b03f5f7f11d50a3a'

$references = @(
    # Bluetooth and MIDI
    "$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd"
    "$env:WINDIR\System32\WinMetadata\Windows.Devices.winmd"
    "$env:WINDIR\System32\WinMetadata\Windows.Storage.winmd"
    "$gac\System.Runtime\$token\System.Runtime.dll"
    "$gac\System.Runtime.InteropServices.WindowsRuntime\$token\System.Runtime.InteropServices.WindowsRuntime.dll"
    # the window
    "$net\WPF\PresentationFramework.dll"
    "$net\WPF\PresentationCore.dll"
    "$net\WPF\WindowsBase.dll"
    "$net\System.Xaml.dll"
    # .tsl files are JSON
    "$net\System.Web.Extensions.dll"
) | ForEach-Object { "/r:$_" }

function Invoke-Compiler([string]$name, [string[]]$options) {
    & "$net\csc.exe" /nologo /utf8output /optimize+ /warn:4 /warnaserror+ "/out:$Out\$name" $references $resources $options
    if ($LASTEXITCODE) { throw "$name did not build" }
}

$sources = Get-ChildItem "$PSScriptRoot\src" -Recurse -Filter *.cs | ForEach-Object FullName
$parts = $sources | Where-Object { $_ -notlike '*\Program.cs' }
$resources = Get-ChildItem "$PSScriptRoot\src", "$PSScriptRoot\presets" -Recurse -File |
    Where-Object { $_.Extension -in '.xaml', '.txt' } | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
New-Item -ItemType Directory -Force $Out | Out-Null

if ($Tool) {
    $name = [IO.Path]::GetFileNameWithoutExtension($Tool).ToLower() + '.exe'
    Invoke-Compiler $name (@('/target:exe') + $parts + $Tool)
    "Built $Out\$name"
    return
}

$look = @("/win32icon:$PSScriptRoot\src\app.ico", "/win32manifest:$PSScriptRoot\src\app.manifest")
Invoke-Compiler 'KatanaPresetLoader.exe' (@('/target:winexe') + $look + $sources)
"Built $Out\KatanaPresetLoader.exe"

if ($Test) {
    $tests = Get-ChildItem "$PSScriptRoot\test" -Filter *.cs | ForEach-Object FullName
    Invoke-Compiler 'tests.exe' (@('/target:exe') + $parts + $tests)
    & "$Out\tests.exe"
    exit $LASTEXITCODE
}
