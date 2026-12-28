param([string]$Mode = "all", [string]$PluginDir = "..\..\plugins\pianai.wechat")
$ErrorActionPreference = "Stop"
$base = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $base
if(!(Test-Path -LiteralPath "$base\tmp")) {New-Item -ItemType Directory -Path "$base\tmp" | Out-Null }
$env:TEMP = "$base\tmp"; $env:TMP = $env:TEMP
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fx\csc.exe"; $md = "$env:WINDIR\System32\WinMetadata"
$flags = @('/nologo','/utf8output','/codepage:65001','/optimize+','/platform:x64','/warn:4','/nowarn:0649')
if(!(Test-Path -LiteralPath 'tmp\AccessApi.dll')){
   & $csc @flags /out:tmp\apis.exe work\bridge\InteropBuilder.cs
   if ($LASTEXITCODE) { throw "interop compiler error" }
   & .\tmp\apis.exe tmp\AccessApi.dll
   if ($LASTEXITCODE) { throw "interop import error" }
}
$refs = @("/r:Microsoft.CSharp.dll","/link:tmp\AccessApi.dll","/r:$md\Windows.Foundation.winmd","/r:$md\Windows.UI.winmd","/r:$md\Windows.ApplicationModel.winmd","/r:$md\Windows.Data.winmd","/r:$md\Windows.Storage.winmd","/r:$md\Windows.System.winmd","/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Threading.Tasks.dll","/r:$fx\System.Collections.dll","/r:$fx\System.ObjectModel.dll","/r:System.Web.Extensions.dll","/r:System.Security.dll","/r:System.Drawing.dll","/r:System.Windows.Forms.dll","/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\PresentationCore.dll","/r:System.Xaml.dll")
$libs = Get-ChildItem -LiteralPath ".\work\bridge" -Filter "*.cs" | Where-Object {$_.Name -notin @('InteropBuilder.cs','UI.cs')} | ForEach-Object {$_.FullName}
if ($Mode -eq 'library'){
   & $csc @flags @refs /target:library /out:tmp\PianAi.Core.dll @libs
   exit $LASTEXITCODE
}

if ($Mode -eq "test"){
    & $csc @flags @refs /define:CHECKS /out:tmp\checks.exe @libs work\tests\EngineTests.cs
    if ($LASTEXITCODE) {throw 'Test compile failed'}
    $entry=Join-Path $PluginDir 'main.js'
    if(!(Test-Path -LiteralPath $entry -PathType Leaf)){throw 'Pass the 1.1.0 plugin directory as -PluginDir'}
    & .\tmp\checks.exe tmp\fixtures (Resolve-Path -LiteralPath $entry).Path
    exit $LASTEXITCODE
}

if ($Mode -eq "synthetic"){
    & $csc @flags @refs "/r:$fx\WPF\UIAutomationTypes.dll" "/r:$fx\WPF\UIAutomationProvider.dll" /out:tmp\sim.exe @libs work\tests\SimulatedWindow.cs
    if ($LASTEXITCODE) {throw 'mock UI build failed'}
    & .\tmp\sim.exe
    exit $LASTEXITCODE
}
$ui=@('/resource:work\bridge\Connect.xaml,Setup.xaml','/resource:work\bridge\heart.ico,Heart.ico','/win32manifest:work\bridge\app.manifest')
if ($Mode -eq "render"){
    & $csc @flags @refs @ui /define:RENDER /nowarn:0649 /out:tmp\render.exe @libs work\bridge\UI.cs work\tests\Render.cs
    if ($LASTEXITCODE) {throw 'Render compile failed'}
    & .\tmp\render.exe
    exit $LASTEXITCODE
}
& $csc @flags @refs @ui /target:winexe /win32icon:work\bridge\heart.ico /out:tmp\PianAi.exe @libs work\bridge\UI.cs
if ($LASTEXITCODE) {throw 'Build failed'}
Get-Item -LiteralPath 'tmp\PianAi.exe' | Select-Object Name,Length
