param([switch]$Tests,[switch]$MediaTests,[switch]$CheckGoogle)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$generated = @()
$stage = Join-Path $PSScriptRoot ("testing\stage-" + [Guid]::NewGuid().ToString("N"))
[void][IO.Directory]::CreateDirectory($stage)
$candidate = Join-Path $stage 'Maker.exe'
$generated += $candidate
try {
$f = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath "$f\csc.exe")) { $f = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$common = @('/nologo','/codepage:65001','/optimize+','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Web.dll','/r:System.Drawing.dll',"/r:$f\WPF\System.Speech.dll",'/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$f\WPF\PresentationFramework.dll","/r:$f\WPF\PresentationCore.dll","/r:$f\WPF\WindowsBase.dll")
$assets = @('/resource:Maker.ico,Maker.ico','/win32icon:Maker.ico','/resource:Main.xaml,Main.xaml',
            '/resource:Styles\classic.png,classic.png','/resource:Styles\podium.png,podium.png','/resource:Styles\rush.png,rush.png')
$src = @('Core.cs','Access.cs','YouTubeKey.cs','Publisher.cs','App.cs','Extras.cs','Studio.cs','StudioUI.cs','Generation.cs',
         'Reconciliation.cs','Pilot.cs','Planner.cs','Analytics.cs','Dashboard.cs','Branding.cs','BrandingUI.cs','Connections.cs')
& "$f\csc.exe" @common @assets /target:winexe "/out:$candidate" @src Version.cs /win32manifest:app.manifest /platform:anycpu
if ($LASTEXITCODE) {throw 'Build failed'}
if ($Tests -or $MediaTests) {
 & "$f\csc.exe" @common @assets /define:TEST /target:exe /out:Test.exe @src Tests.cs StudioTests.cs PilotTests.cs
 if ($LASTEXITCODE) {throw 'Test build failed'}
 $generated += 'Test.exe'
 if ($MediaTests) { & .\Test.exe --test --media } else { & .\Test.exe --test }
 if ($LASTEXITCODE) {throw 'Test run failed'}
 $smoke = Join-Path $stage 'Smoke.exe'
 & "$f\csc.exe" @common /target:exe "/r:$candidate" "/out:$smoke" Smoke.cs
 if ($LASTEXITCODE) {throw 'UI test build failed'}
 $generated += $smoke
 & $smoke
 if ($LASTEXITCODE) {throw 'UI test failed'}
}
if ($CheckGoogle) {
 $check = Join-Path $stage 'CheckNetwork.exe'
 & "$f\csc.exe" @common /target:exe "/r:$candidate" "/out:$check" CheckNetwork.cs
 if ($LASTEXITCODE) {throw 'Network check build failed'}
 $generated += $check
 & $check
 if ($LASTEXITCODE) {throw 'Network check failed'}
}
# Only install a build after the requested checks have passed. Never terminate
# a running Maker or interrupt its jobs to update the executable.
$target = Join-Path (Split-Path -Parent $PSScriptRoot) 'Maker.exe'
if (Test-Path -LiteralPath $target) {
 $previous = Join-Path $PSScriptRoot 'testing\Maker.previous.exe'
 try { [IO.File]::Replace($candidate, $target, $previous) }
 catch [IO.IOException] {
  if (!(Test-Path -LiteralPath $candidate) -or !(Test-Path -LiteralPath $target)) { throw }
  $previous = Join-Path $PSScriptRoot ("testing\Maker.previous-" + [Guid]::NewGuid().ToString("N") + '.exe')
  [IO.File]::Move($target, $previous)
  try { [IO.File]::Move($candidate, $target) }
  catch { [IO.File]::Move($previous, $target); throw }
 }
} else { [IO.File]::Move($candidate, $target) }
Write-Output "Built $target"
} finally {
 foreach ($file in $generated) {
  if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -ErrorAction Stop }
 }
 [IO.Directory]::Delete($stage)
 Pop-Location
}
