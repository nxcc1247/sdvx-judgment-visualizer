param([string]$GameRoot,[string]$SpiceConfig)
$ErrorActionPreference='Stop'
$data=Join-Path $env:LOCALAPPDATA 'VoltexStudio'
if(!$GameRoot){foreach($name in 'library.txt','library-auto.txt'){
    $file=Join-Path $data $name
    if(Test-Path -LiteralPath $file){$candidate=[IO.File]::ReadAllText($file).Trim()
        if(Test-Path -LiteralPath (Join-Path $candidate 'spice64.exe')){$GameRoot=$candidate;break}}
}}
if(!$GameRoot){throw 'Specify the installed SDVX contents directory with -GameRoot.'}
$root=(Resolve-Path -LiteralPath $GameRoot).Path
if(!(Test-Path -LiteralPath (Join-Path $root 'spice64.exe')) -or !(Test-Path -LiteralPath (Join-Path $root 'modules/soundvoltex.dll'))){throw 'SDVX x64 installation not found.'}
if(!$SpiceConfig){
    $saved=Join-Path $data 'bindings-path.txt'
    $candidates=@(if(Test-Path -LiteralPath $saved){[IO.File]::ReadAllText($saved).Trim()})+@((Join-Path $root 'lazy/spicetools.xml'),(Join-Path $root 'spicetools.xml'))
    $SpiceConfig=$candidates|Where-Object {$_ -and (Test-Path -LiteralPath $_ -PathType Leaf)}|Select-Object -First 1
}
$cfg=(Resolve-Path -LiteralPath $SpiceConfig).Path
$name='VoltexNativeWorkbench.dll'
$package=Join-Path $PSScriptRoot $name
$target=Join-Path $root $name
$receipt=Join-Path $data 'native-workbench-install.txt'
$hash=(Get-FileHash -LiteralPath $package).Hash
if(Test-Path -LiteralPath $receipt){
    $prior=[IO.File]::ReadAllLines($receipt)
    if($prior.Length -ne 3 -or $prior[0] -ne $cfg -or $prior[1] -ne $target){throw 'Another workbench integration is registered. Remove that installation first.'}
}
$targetHash=if(Test-Path -LiteralPath $target){(Get-FileHash -LiteralPath $target).Hash}
if($targetHash -and $targetHash -ne $hash -and (!$prior -or $prior[2] -ne $targetHash)){throw 'An unrecognized plugin already exists at the destination.'}
$before=(Get-FileHash -LiteralPath $cfg).Hash
$xml=[Xml.XmlDocument]::new();$xml.XmlResolver=$null;$xml.PreserveWhitespace=$true;$xml.Load($cfg)
$options=$xml.SelectSingleNode("//game[@name='Sound Voltex']/options")
if(!$options){throw 'Sound Voltex options not found.'}
$entry=$options.SelectSingleNode("option[@name='k']")
if(!$entry){$entry=$xml.CreateElement('option');$entry.SetAttribute('name','k');[void]$options.AppendChild($entry)}
if($targetHash -ne $hash){
    $staged=$target+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    try{[IO.File]::Copy($package,$staged);if($targetHash){[IO.File]::Replace($staged,$target,[System.Management.Automation.Language.NullString]::Value)}else{[IO.File]::Move($staged,$target)}}
    finally{if(Test-Path -LiteralPath $staged){Remove-Item -LiteralPath $staged}}
}
[void][IO.Directory]::CreateDirectory($data)
[IO.File]::WriteAllLines($receipt,[string[]]@($cfg,$target,$hash))
$old=$entry.GetAttribute('value')
if(($old -split '\s+') -notcontains $name){
    $entry.SetAttribute('value',("$old $name").Trim());$temp=$cfg+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    try{
        $xml.Save($temp)
        if((Get-FileHash -LiteralPath $cfg).Hash -ne $before){throw 'SDVX settings changed. Retry installation.'}
        [IO.File]::Replace($temp,$cfg,[System.Management.Automation.Language.NullString]::Value)
    }finally{if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
}
'Native workbench enabled for the next SDVX launch.'
