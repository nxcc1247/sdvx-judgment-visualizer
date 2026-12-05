function Get-VoltexBindingMap([string]$GameRoot,[string]$DataRoot) {
    $key=[IO.Path]::GetFullPath($GameRoot).TrimEnd('\','/').ToUpperInvariant()
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $name=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))).Replace('-','') }
    finally { $sha.Dispose() }
    Join-Path $DataRoot "Bindings\$name.txt"
}
function Find-VoltexBindings([string]$GameRoot,[string]$DataRoot) {
    $candidates=@()
    if($GameRoot){
        $root=[IO.Path]::GetFullPath($GameRoot)
        $map=Get-VoltexBindingMap $root $DataRoot
        if([IO.File]::Exists($map)){$candidates+=[IO.File]::ReadAllText($map).Trim()}
        $old=Join-Path $DataRoot 'bindings-path.txt'
        if([IO.File]::Exists($old)){
            $path=[IO.File]::ReadAllText($old).Trim()
            if([IO.File]::Exists($path) -and [IO.Path]::GetFullPath($path).StartsWith($root.TrimEnd('\','/')+'\',[StringComparison]::OrdinalIgnoreCase)){$candidates+=$path}
        }
        $candidates+=@((Join-Path $root 'lazy/spicetools.xml'),(Join-Path $root 'spicetools.xml'))
    }
    $candidates+=@((Join-Path $env:APPDATA 'spice2x/spicetools.xml'),(Join-Path $env:APPDATA 'spicetools.xml'))
    $candidates | Where-Object {[IO.File]::Exists($_)} | Select-Object -First 1
}
function Save-VoltexBindings([string]$GameRoot,[string]$DataRoot,[string]$Config) {
    $dest=Get-VoltexBindingMap $GameRoot $DataRoot
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    $tmp=$dest+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    try{
        [IO.File]::WriteAllText($tmp,$Config)
        try{[IO.File]::Move($tmp,$dest)}
        catch [IO.IOException]{if(![IO.File]::Exists($dest)){throw};[IO.File]::Replace($tmp,$dest,[System.Management.Automation.Language.NullString]::Value)}
    }finally{[IO.File]::Delete($tmp)}
}
