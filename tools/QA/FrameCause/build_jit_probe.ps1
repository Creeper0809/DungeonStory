[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$PlayerDirectory
)
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vsRoot = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsRoot) { throw 'Install the Visual C++ x64 build tools to build the QA probe.' }
$version = (Get-Content (Join-Path $vsRoot 'VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt') -Raw).Trim()
$toolDir = Join-Path $vsRoot "VC/Tools/MSVC/$version/bin/Hostx64/x64"
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$source = Join-Path $PSScriptRoot 'WorldFrameJitProbe.c'
# The probe uses a small, stable subset of the Windows x64 ABI. Build import
# libraries from these names, so a separate Windows SDK installation is optional.
$exports = @{
    kernel32 = @('GetModuleHandleW','GetModuleHandleExW','GetProcAddress','GetCurrentThreadId','QueryPerformanceCounter','QueryPerformanceFrequency')
    msvcrt = @('_wfopen','fprintf','fclose')
}
foreach ($key in $exports.Keys) {
    $definition = Join-Path $out "$key.def"
    @("LIBRARY $key.dll", 'EXPORTS') + $exports[$key] | Set-Content -Encoding ascii $definition
    & (Join-Path $toolDir 'lib.exe') /nologo /machine:x64 "/def:$definition" "/out:$out/$key.lib"
    if ($LASTEXITCODE) { throw "Import library generation failed for $key." }
}
& (Join-Path $toolDir 'cl.exe') /nologo /c /O2 /GS- /Zl /W4 /WX "/Fo$out/WorldFrameJitProbe.obj" $source
if ($LASTEXITCODE) { throw 'Probe compilation failed.' }
$dll = Join-Path $out 'WorldFrameJitProbe.dll'
& (Join-Path $toolDir 'link.exe') /nologo /dll /noentry /nodefaultlib /machine:x64 /dynamicbase /nxcompat "/out:$dll" "$out/WorldFrameJitProbe.obj" "$out/kernel32.lib" "$out/msvcrt.lib"
if ($LASTEXITCODE) { throw 'Probe linking failed.' }
if ($PlayerDirectory) {
    $data = Join-Path $PlayerDirectory 'DungeonStory_Data'
    if (!(Test-Path -LiteralPath $data -PathType Container)) { throw "Player data folder missing at $data" }
    $plugins = [IO.Directory]::CreateDirectory((Join-Path $data 'Plugins/x86_64')).FullName
    Copy-Item -LiteralPath $dll -Destination $plugins -Force
}
Write-Output $dll
