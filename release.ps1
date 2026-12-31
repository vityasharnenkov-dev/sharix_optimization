# Publishes a new version: raises the number, builds, tests, signs and pushes. Installed copies then update themselves.
# Example: .\release.ps1 -Notes "What is new"
param([Parameter(Mandatory)][string]$Notes, [string]$Version)
$ErrorActionPreference = 'Stop'; $root = $PSScriptRoot; $utf = New-Object Text.UTF8Encoding $false; $bom = New-Object Text.UTF8Encoding $true
$key = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Sharix keys\update-key.xml'; if (-not (Test-Path $key)) { throw "Signing key not found: $key" }
$git = 'C:\Program Files\Git\cmd\git.exe'; $repo = 'https://raw.githubusercontent.com/vityasharnenkov-dev/sharix_optimization/refs/tags'
$app = "$root\src\App.cs"; $text = [IO.File]::ReadAllText($app); $now = [version][regex]::Match($text, 'AssemblyVersion\("([\d.]+)"\)').Groups[1].Value
if (-not $Version) { $Version = "$($now.Major).$($now.Minor).$($now.Build + 1)" }; if ([version]$Version -le [version]"$($now.Major).$($now.Minor).$($now.Build)") { throw "Version must be higher than $now" }
[IO.File]::WriteAllText($app, $text.Replace("AssemblyVersion(`"$now`")", "AssemblyVersion(`"$Version.0`")"), $bom)
try {
powershell -NoProfile -ExecutionPolicy Bypass -File "$root\src\build.ps1"; if ($LASTEXITCODE) { throw 'build failed' }
$exe = "$root\Sharix Optimization.exe"; $tests = @(@('--selftest', "$env:TEMP\sharix-t0.txt"), @('--selftest2', "$env:TEMP\sharix-t1.txt", 'update')) | ForEach-Object { Start-Process $exe -ArgumentList $_ -PassThru }
foreach ($p in $tests) { if (-not $p.WaitForExit(60000) -or $p.ExitCode) { throw 'self-test failed, nothing was published' } }
Copy-Item $exe "$root\Sharix Setup.exe" -Force          # the same program: under this name it opens as the installer
$secret = Get-ChildItem $root -Recurse -File | Where-Object { $_.Extension -notin '.exe', '.png', '.jpg' -and $_.FullName -notmatch '\\\.git\\' } | Select-String -Pattern '<D>[A-Za-z0-9+/=]{40}|<InverseQ>[A-Za-z0-9+/=]{40}|sb_secret_\w{8}|eyJ[\w-]{30,}\.eyJ' -List | Where-Object { $_.Path -ne $PSCommandPath }; if ($secret) { throw "secret found in $($secret.Path)" }
powershell -NoProfile -ExecutionPolicy Bypass -File "$root\docs\build.ps1"
$info = [ordered]@{ version = $Version; url = "$repo/v$Version/Sharix%20Optimization.exe"; sha256 = (Get-FileHash $exe).Hash; size = (Get-Item $exe).Length; notes = $Notes }
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider (New-Object Security.Cryptography.CspParameters 24); $rsa.PersistKeyInCsp = $false
try { $rsa.FromXmlString([IO.File]::ReadAllText($key)); $info.signature = [Convert]::ToBase64String($rsa.SignData($utf.GetBytes(($info.Values -join "`n")), 'SHA256')) } finally { $rsa.Dispose() }
[IO.File]::WriteAllText("$root\update.json", ($info | ConvertTo-Json), $utf)
$msg = "$env:TEMP\sharix-commit.txt"; [IO.File]::WriteAllText($msg, "Version ${Version}: $Notes`n`nCo-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`n", $utf)
} catch { [IO.File]::WriteAllText($app, $text, $bom); throw }          # nothing published: the old number comes back
& $git -C $root add -A; & $git -C $root commit -q -F $msg; if ($LASTEXITCODE) { throw 'commit failed' }; & $git -C $root tag "v$Version"
# the tag goes first, so the file already exists when programs read its description
& $git -C $root push -q origin "v$Version"; if ($LASTEXITCODE) { throw 'push of the tag failed' }
$probe = "$env:TEMP\sharix-probe.bin"; $good = $false; foreach ($i in 1..8) { curl.exe -sL -m 40 -o $probe $info.url; if ((Test-Path $probe) -and (Get-FileHash $probe).Hash -eq $info.sha256) { $good = $true; break }; Start-Sleep 4 }
if (-not $good) { throw "The published file does not download yet. Nothing was announced; run: git push origin main" }
& $git -C $root push -q origin main; if ($LASTEXITCODE) { throw 'push failed' }
"Published $Version"