param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'Foundation','Globalization','Media','Graphics','Storage' | ForEach-Object {"/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd"}
$refs += 'System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.Runtime','System.Web.Extensions' | ForEach-Object {"/r:$fw\$_.dll"}
New-Item -ItemType Directory -Force bin | Out-Null
$common = '/nologo','/codepage:65001','/optimize+','/main:Guard','src\Guard.cs','src\Discovery.cs','src\Follow.cs'
& "$fw\csc.exe" @refs /target:winexe /win32manifest:src\guard.manifest /out:bin\LeiGuardV2.exe @common
if($LASTEXITCODE){throw 'Guard build failed'}
& "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /out:bin\LeiFollow.exe src\Follow.cs
if($LASTEXITCODE){throw 'Follow build failed'}
if($Test){
 & "$fw\csc.exe" @refs /define:TEST /target:exe /out:bin\Tests.exe @common
 if($LASTEXITCODE){throw 'Test build failed'}
 & .\bin\Tests.exe
 if($LASTEXITCODE){throw 'Test failed'}
}
