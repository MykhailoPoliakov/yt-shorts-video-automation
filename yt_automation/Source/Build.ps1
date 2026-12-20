param([switch]$Tests,[switch]$MediaTests,[switch]$CheckGoogle)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$f = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath "$f\csc.exe")) { $f = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$common = @('/nologo','/codepage:65001','/optimize+','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Web.dll','/r:System.Drawing.dll',"/r:$f\WPF\System.Speech.dll",'/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$f\WPF\PresentationFramework.dll","/r:$f\WPF\PresentationCore.dll","/r:$f\WPF\WindowsBase.dll")
$src = @('Core.cs','Access.cs','Publisher.cs','App.cs','Extras.cs','Studio.cs','StudioUI.cs')
& "$f\csc.exe" @common /resource:Main.xaml,Main.xaml /target:winexe /out:Kadr.exe @src Version.cs /win32manifest:app.manifest /win32icon:Kadr.ico /platform:anycpu
if ($LASTEXITCODE) {throw 'Build failed'}
if ($Tests -or $MediaTests) {
 & "$f\csc.exe" @common /define:TEST /resource:Main.xaml,Main.xaml /target:exe /out:Test.exe @src Tests.cs StudioTests.cs
 if ($LASTEXITCODE) {throw 'Test build failed'}
 if ($MediaTests) { & .\Test.exe --test --media } else { & .\Test.exe --test }
 if ($LASTEXITCODE) {throw 'Test run failed'}
 & "$f\csc.exe" @common /target:exe /r:Kadr.exe /out:Smoke.exe Smoke.cs
 if ($LASTEXITCODE) {throw 'UI test build failed'}
 & .\Smoke.exe
 if ($LASTEXITCODE) {throw 'UI test failed'}
}
if ($CheckGoogle) {
 & "$f\csc.exe" @common /target:exe /r:Kadr.exe /out:CheckNetwork.exe CheckNetwork.cs
 if ($LASTEXITCODE) {throw 'Network check build failed'}
 & .\CheckNetwork.exe
 if ($LASTEXITCODE) {throw 'Network check failed'}
}
