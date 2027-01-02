# Builds "Sharix Optimization.exe" with the C# compiler that ships with Windows (nothing to install).
param([string]$To)
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = $PSScriptRoot
$out = Split-Path $src
$obj = Join-Path $env:TEMP 'SharixBuild'
New-Item -ItemType Directory -Force $obj | Out-Null

# icon: SX monogram
& "$src\icon.ps1" -out "$obj\app.ico" -preview "$out\logo.png"

& "$fw\csc.exe" /nologo /optimize /target:winexe /platform:x64 "/out:$obj\SharixTimer.exe" "$src\Timer.cs"
if ($LASTEXITCODE) { throw 'timer build failed' }
& "$fw\csc.exe" /nologo /optimize /codepage:65001 /target:winexe /platform:x64 "/out:$obj\SharixCores.exe" "$src\Cores.cs" "$src\CpuSets.cs"
if ($LASTEXITCODE) { throw 'cores build failed' }
& "$fw\csc.exe" /nologo /optimize /codepage:65001 /target:winexe /platform:x64 "/out:$obj\SharixScreen.exe" "$src\Screen.cs"
if ($LASTEXITCODE) { throw 'screen build failed' }
$exe = if ($To) { $To } else { "$out\Sharix Optimization.exe" }
& "$fw\csc.exe" /nologo /optimize /unsafe /codepage:65001 /target:winexe /platform:x64 "/out:$exe" `
    "/win32manifest:$src\app.manifest" "/win32icon:$obj\app.ico" "/resource:$src\Shell.xaml,Shell.xaml" "/resource:$obj\SharixTimer.exe,SharixTimer.exe" "/resource:$obj\SharixCores.exe,SharixCores.exe" "/resource:$obj\SharixScreen.exe,SharixScreen.exe" `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll "/r:$fw\System.Xaml.dll" `
    /r:System.Security.dll /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.ServiceProcess.dll /r:System.Web.Extensions.dll /r:System.Numerics.dll "$src\CoreTest.cs" "$src\Engine.cs" "$src\Mech.cs" "$src\Game.cs" "$src\App.cs" "$src\CpuSets.cs" "$src\Driver.cs" "$src\Tests.cs" "$src\Online.cs" "$src\Amd.cs" "$src\Nic.cs" "$src\Update.cs" "$src\Bench.cs" "$src\Ready.cs" "$src\Disks.cs" "$src\Installer.cs" "$src\Dialogs.cs" "$src\Cs2Bench.cs" "$src\Clock.cs" "$src\Batch.cs" "$src\FastAlt.cs" "$src\Safety.cs" "$src\Stress.cs" "$src\Apps.cs" "$src\Journal.cs" "$src\Manage.cs" "$src\Fixes.cs" "$src\Care.cs" "$src\Scale.cs" "$src\Tune.cs" "$src\Pages.cs" "$src\Ratings.cs" "$src\RatingsPage.cs" "$src\Peri.cs" "$src\Cs2Video.cs" "$src\Cs2Auto.cs" "$src\Cs2SetTest.cs" "$src\Vbs.cs" "$src\Overlay.cs" "$src\Advice.cs" "$src\SelfTest2.cs" "$src\DrvSetup.cs" "$src\DrvClean.cs" "$src\DrvCleanTest.cs" "$src\DrvSetupPage.cs" "$src\DrvSetupTest.cs"
if ($LASTEXITCODE) { throw 'app build failed' }
Get-Item $exe | Select-Object Name, Length
