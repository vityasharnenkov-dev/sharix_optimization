# Makes index.html from page.html: every {{heading}} becomes the program's own lettering (glyphs come from src\Mech.cs).
$here = $PSScriptRoot; $utf = New-Object Text.UTF8Encoding $false; $inv = [Globalization.CultureInfo]::InvariantCulture
$map = @{}; foreach ($m in [regex]::Matches([IO.File]::ReadAllText("$here\..\src\Mech.cs"), 'A\("([^"]+)", ([\d.]+), "([^"]+)"\)')) { foreach ($c in $m.Groups[1].Value.ToCharArray()) { $map[[string]$c] = @([double]::Parse($m.Groups[2].Value, $inv), $m.Groups[3].Value) } }
# straight ends at the top and bottom grow by half a stroke, so every letter has the same height
function Get-Even($d) {
    ($d.Trim() -split '(?=M)' | Where-Object { $_ } | ForEach-Object {
        if ($_ -match 'Z') { return $_ }; $q = @([regex]::Matches($_, '(-?[\d.]+),(-?[\d.]+)') | ForEach-Object { , @([double]::Parse($_.Groups[1].Value, $inv), [double]::Parse($_.Groups[2].Value, $inv)) }); $e = $q.Count - 1
        foreach ($k in @(0, 1), @($e, ($e - 1))) { if ($q[$k[0]][0] -eq $q[$k[1]][0]) { if ($q[$k[0]][1] -eq 0) { $q[$k[0]][1] = -0.68 } elseif ($q[$k[0]][1] -eq 6) { $q[$k[0]][1] = 6.68 } } }
        'M' + (($q | ForEach-Object { $_[0].ToString($inv) + ',' + $_[1].ToString($inv) }) -join ' L')
    }) -join ' '
}
function Get-Word($w) {
    $x = 0.68; $p = ''
    foreach ($c in $w.ToUpper([Globalization.CultureInfo]'uk-UA').ToCharArray()) { $g = $map[[string]$c]; if (-not $g) { throw "no glyph for '$c'" }; $p += '<path transform="translate(' + $x.ToString('0.##', $inv) + ' 0)" d="' + (Get-Even $g[1]) + '"/>'; $x += $g[0] + 2.36 }
    '<svg aria-hidden="true" viewBox="0 -2.52 ' + ($x - 1.68).ToString('0.##', $inv) + ' 11.04">' + $p + '</svg>'
}
$html = [regex]::Replace([IO.File]::ReadAllText("$here\page.html"), '\{\{(.+?)\}\}', { param($m) $t = $m.Groups[1].Value; '<span class="sr">' + $t.Replace('~', ' ') + '</span>' + (($t -split ' ' | ForEach-Object { if ($_ -match '~') { '<span class="tie">' + (($_ -split '~' | ForEach-Object { Get-Word $_ }) -join '') + '</span>' } else { Get-Word $_ } }) -join '') })
[IO.File]::WriteAllText("$here\index.html", $html, $utf)