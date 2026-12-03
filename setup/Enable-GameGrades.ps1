param([string]$GameRoot,[string]$SpiceConfig,[string]$SourceDirectory,[string]$Zig)
$ErrorActionPreference='Stop'
$local=Join-Path $env:LOCALAPPDATA 'VoltexStudio'
if (!$GameRoot) {
    $roots=@($env:SDVX_CONTENTS)+@('library.txt','library-auto.txt' | ForEach-Object {
        $path=Join-Path $local $_
        if(Test-Path -LiteralPath $path){[IO.File]::ReadAllText($path).Trim()}
    })
    $GameRoot=$roots | Where-Object {$_ -and (Test-Path -LiteralPath (Join-Path $_ 'spice64.exe'))} | Select-Object -First 1
}
if (!$GameRoot -or !(Test-Path -LiteralPath (Join-Path $GameRoot 'modules/soundvoltex.dll'))) {throw 'Specify the SDVX contents directory with -GameRoot.'}
$game=(Resolve-Path -LiteralPath $GameRoot).Path
if (!$SpiceConfig) {
    $candidates=@((Join-Path $game 'lazy/spicetools.xml'),(Join-Path $game 'spicetools.xml'))
    $saved=Join-Path $local 'bindings-path.txt'
    if(Test-Path -LiteralPath $saved){$candidates+=([IO.File]::ReadAllText($saved)).Trim()}
    $SpiceConfig=$candidates | Where-Object {$_ -and (Test-Path -LiteralPath $_)} | Select-Object -First 1
}
if (!$SpiceConfig) {throw 'Specify the active spice2x controller configuration with -SpiceConfig.'}
$config=(Resolve-Path -LiteralPath $SpiceConfig).Path
$doc=New-Object Xml.XmlDocument
$doc.XmlResolver=$null
$doc.PreserveWhitespace=$true
$doc.Load($config)
$options=$doc.SelectSingleNode("//game[@name='Sound Voltex']/options")
if (!$options) {throw 'This configuration has no Sound Voltex options.'}
$entry=$options.SelectSingleNode("option[@name='k']")
if (!$entry) {
    $entry=$doc.CreateElement('option')
    $entry.SetAttribute('name','k')
    $null=$options.AppendChild($entry)
}
$before=$entry.GetAttribute('value')
if (($before -split '\s+') -match '(?i)(^|[/\\])sdvx_accuracy\.dll$') {throw 'Select one sdvx_accuracy provider before enabling the headless build.'}
& (Join-Path $PSScriptRoot 'Build-GradeProvider.ps1') -OutputDirectory $game -SourceDirectory $SourceDirectory -Zig $Zig
$dll='VoltexGradeProvider.dll'
if (($before -split '\s+') -notcontains $dll) {
    $entry.SetAttribute('value',("$before $dll").Trim())
    $id=[guid]::NewGuid().ToString('N')
    $temp="$config.$id.tmp"
    try {
        $doc.Save($temp)
        [IO.File]::Replace($temp,$config,"$config.before-grades-$id.bak")
    } finally {if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
}
Write-Output 'Game verdict recording enabled for the next SDVX launch.'
