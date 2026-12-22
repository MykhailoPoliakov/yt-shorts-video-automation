param([switch]$Tests,[switch]$MediaTests,[switch]$CheckGoogle)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$generated = @()
try {
$f = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath "$f\csc.exe")) { $f = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$common = @('/nologo','/codepage:65001','/optimize+','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Web.dll','/r:System.Drawing.dll',"/r:$f\WPF\System.Speech.dll",'/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$f\WPF\PresentationFramework.dll","/r:$f\WPF\PresentationCore.dll","/r:$f\WPF\WindowsBase.dll")
$assets = @('/resource:Maker.ico,Maker.ico','/win32icon:Maker.ico','/resource:Main.xaml,Main.xaml',
            '/resource:Styles\classic.png,classic.png','/resource:Styles\podium.png,podium.png','/resource:Styles\rush.png,rush.png')
$src = @('Core.cs','Access.cs','Publisher.cs','App.cs','Extras.cs','Studio.cs','StudioUI.cs','Generation.cs')
& "$f\csc.exe" @common @assets /target:winexe /out:..\Maker.exe @src Version.cs /win32manifest:app.manifest /platform:anycpu
if ($LASTEXITCODE) {throw 'Build failed'}
if ($Tests -or $MediaTests) {
 & "$f\csc.exe" @common @assets /define:TEST /target:exe /out:Test.exe @src Tests.cs StudioTests.cs
 if ($LASTEXITCODE) {throw 'Test build failed'}
 $generated += 'Test.exe'
 if ($MediaTests) { & .\Test.exe --test --media } else { & .\Test.exe --test }
 if ($LASTEXITCODE) {throw 'Test run failed'}
 & "$f\csc.exe" @common /target:exe /r:..\Maker.exe /out:..\Smoke.exe Smoke.cs
 if ($LASTEXITCODE) {throw 'UI test build failed'}
 $generated += '..\Smoke.exe'
 & ..\Smoke.exe
 if ($LASTEXITCODE) {throw 'UI test failed'}
}
if ($CheckGoogle) {
 & "$f\csc.exe" @common /target:exe /r:..\Maker.exe /out:..\CheckNetwork.exe CheckNetwork.cs
 if ($LASTEXITCODE) {throw 'Network check build failed'}
 $generated += '..\CheckNetwork.exe'
 & ..\CheckNetwork.exe
 if ($LASTEXITCODE) {throw 'Network check failed'}
}
} finally {
 foreach ($file in $generated) {
  Remove-Item -LiteralPath $file -ErrorAction Stop
 }
 Pop-Location
}
