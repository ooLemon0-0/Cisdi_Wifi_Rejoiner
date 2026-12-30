$ErrorActionPreference='Stop'
$originalTemp=$env:TEMP
$originalTmp=$env:TMP
Push-Location -LiteralPath $PSScriptRoot
try {
$work=Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
[void][System.IO.Directory]::CreateDirectory($work)
$env:TEMP=$work
$env:TMP=$work
$fw="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
if(-not (Test-Path -LiteralPath "$fw\csc.exe")){$fw="$env:windir\Microsoft.NET\Framework\v4.0.30319"}
if(-not (Test-Path -LiteralPath "$fw\csc.exe")){throw 'Install .NET Framework 4.8 before building.'}
$refs=@('/reference:System.Web.Extensions.dll','/reference:System.Net.Http.dll')
$common=@('Engine.cs','Store.cs','Controller.cs','Smart.cs','GptSpeed.cs','OpenAiTraffic.cs','Quota.cs','QuotaSource.cs','QuotaPace.cs','Handoff.cs','Portable.cs','Updates.cs')
& "$fw\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32icon:wifi.ico /out:"$work\NetworkAssistant.exe" /reference:"$fw\WPF\PresentationFramework.dll" /reference:"$fw\WPF\PresentationCore.dll" /reference:"$fw\WPF\WindowsBase.dll" /reference:System.Xaml.dll @refs @common Monitor.cs Design.cs Views.cs Panels.cs Brain.cs Nodes.cs Notifications.cs TrafficView.cs PlanView.cs DevicePanel.cs
if($LASTEXITCODE -ne 0){throw 'Build failed'}
& "$fw\csc.exe" /nologo /codepage:65001 /optimize+ /target:exe /define:TESTS /platform:anycpu /out:"$work\Tests.exe" @refs @common Tests.cs Scenarios.cs GptTests.cs TrafficTests.cs PlanTests.cs PortableTests.cs AdaptiveTests.cs
if($LASTEXITCODE -ne 0){throw 'Test build failed'}
& "$work\Tests.exe"
if($LASTEXITCODE -ne 0){throw 'Tests failed'}

} finally {
    Pop-Location
    $env:TEMP=$originalTemp
    $env:TMP=$originalTmp
}
