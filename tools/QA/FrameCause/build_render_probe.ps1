[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$PlayerDirectory,
    [string]$UnityEditor,
    [string]$SdkRoot
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$UnityEditor) {
    $versionLine = Get-Content (Join-Path $repo 'ProjectSettings/ProjectVersion.txt') -TotalCount 1
    $UnityEditor = Join-Path $env:ProgramFiles ("Unity/Hub/Editor/" + ($versionLine -split ': ')[1] + '/Editor')
}
$pluginApi = Join-Path $UnityEditor 'Data/PluginAPI'
if (!(Test-Path -LiteralPath "$pluginApi/IUnityGraphicsD3D11.h")) { throw "Unity D3D11 headers missing at $pluginApi" }
if (!$SdkRoot) {
    $SdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10'
    if (!(Test-Path -LiteralPath "$SdkRoot/Include")) { $SdkRoot = Join-Path $repo 'Artifacts/QA/GridDisplayPacing/sdk/c' }
}
$sdk = Get-ChildItem -LiteralPath "$SdkRoot/Include" -Directory | Sort-Object { [Version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Pass -SdkRoot with Windows SDK Include and x64 libraries.' }
$libs = Join-Path $SdkRoot "Lib/$($sdk.Name)"
if (!(Test-Path -LiteralPath $libs)) { $libs = $SdkRoot }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Visual C++ x64 build tools missing.' }
$version = (Get-Content "$vs/VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt" -Raw).Trim()
$vc = Join-Path $vs "VC/Tools/MSVC/$version"
$bin = Join-Path $vc 'bin/Hostx64/x64'
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dll = Join-Path $out 'WorldRenderProbe.dll'
& "$bin/cl.exe" /nologo /utf-8 /c /O2 /MT /W4 /WX /EHsc "/I$vc/include" "/I$($sdk.FullName)/um" "/I$($sdk.FullName)/shared" "/I$($sdk.FullName)/ucrt" "/I$pluginApi" "/Fo$out/WorldRenderProbe.obj" "$PSScriptRoot/WorldRenderProbe.cpp"
if ($LASTEXITCODE) { throw 'Render probe compilation failed.' }
& "$bin/link.exe" /nologo /DLL /DYNAMICBASE /NXCOMPAT "/OUT:$dll" "/LIBPATH:$vc/lib/x64" "/LIBPATH:$libs/um/x64" "/LIBPATH:$libs/ucrt/x64" "$out/WorldRenderProbe.obj" kernel32.lib
if ($LASTEXITCODE) { throw 'Render probe linking failed.' }
if ($PlayerDirectory) {
    $data = Join-Path $PlayerDirectory 'DungeonStory_Data'
    if (!(Test-Path -LiteralPath $data -PathType Container)) { throw "Player data folder missing at $data" }
    $plugins = [IO.Directory]::CreateDirectory((Join-Path $data 'Plugins/x86_64')).FullName
    Copy-Item -LiteralPath $dll -Destination $plugins -Force
}
Write-Output $dll

