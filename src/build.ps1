# Builds "Sharix Optimization.exe" with the C# compiler that ships with Windows (nothing to install).
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = $PSScriptRoot
$out = Split-Path $src
$obj = Join-Path $env:TEMP 'SharixBuild'
New-Item -ItemType Directory -Force $obj | Out-Null

# icon: rising core bars
Add-Type -AssemblyName System.Drawing
$bmp = New-Object Drawing.Bitmap 256, 256
$g = [Drawing.Graphics]::FromImage($bmp)
$g.Clear([Drawing.Color]::FromArgb(227, 6, 19))
$green  = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 255, 255))
$orange = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 255, 255))
$i = 0
foreach ($h in 70, 120, 95, 176) { $b = if ($i -eq 3) { $orange } else { $green }; $g.FillRectangle($b, 36 + $i * 48, 216 - $h, 38, $h); $i++ }
$ms = New-Object IO.MemoryStream
$bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
$png = $ms.ToArray()
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$obj\app.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)
$w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
$w.Write([uint32]$png.Length); $w.Write([uint32]22); $w.Write($png); $w.Close()

& "$fw\csc.exe" /nologo /optimize /target:winexe /platform:x64 "/out:$obj\SharixTimer.exe" "$src\Timer.cs"
if ($LASTEXITCODE) { throw 'timer build failed' }
& "$fw\csc.exe" /nologo /optimize /codepage:65001 /target:winexe /platform:x64 "/out:$obj\SharixCores.exe" "$src\Cores.cs" "$src\CpuSets.cs"
if ($LASTEXITCODE) { throw 'cores build failed' }
& "$fw\csc.exe" /nologo /optimize /codepage:65001 /target:winexe /platform:x64 "/out:$out\Sharix Optimization.exe" `
    "/win32manifest:$src\app.manifest" "/win32icon:$obj\app.ico" "/resource:$src\Shell.xaml,Shell.xaml" "/resource:$obj\SharixTimer.exe,SharixTimer.exe" "/resource:$obj\SharixCores.exe,SharixCores.exe" `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll "/r:$fw\System.Xaml.dll" `
    /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.ServiceProcess.dll /r:System.Web.Extensions.dll "$src\Engine.cs" "$src\Mech.cs" "$src\Game.cs" "$src\App.cs" "$src\CpuSets.cs" "$src\Driver.cs" "$src\Tests.cs" "$src\Apps.cs" "$src\Journal.cs" "$src\Manage.cs" "$src\Fixes.cs" "$src\Care.cs" "$src\Scale.cs" "$src\Tune.cs" "$src\Pages.cs" "$src\SelfTest2.cs"
if ($LASTEXITCODE) { throw 'app build failed' }
Get-Item "$out\Sharix Optimization.exe" | Select-Object Name, Length
