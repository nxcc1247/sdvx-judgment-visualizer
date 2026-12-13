param([string]$AppPath=(Join-Path (Split-Path $PSScriptRoot) 'VoltexStudio.exe'),[switch]$LegacyPlugin)
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('voltex-native-check-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
[IO.File]::WriteAllText((Join-Path $root 'software-options.txt'),'volume=0')
$name="Local\VoltexStudio.NativeDesk.1.$PID"
$budget=if($LegacyPlugin){1280*720}else{3840*2160}
$map=[IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew($name,128+$budget*4)
$view=$map.CreateViewAccessor()
$pixels=[Threading.Mutex]::new($false,$name+'.pixels')
$hasLock=$false
function Wait-Frame([int]$w,[int]$h){
    $deadline=[DateTime]::UtcNow.AddSeconds(12)
    do{
        $sequence=$view.ReadInt32(24)
        if($sequence -gt 0 -and !($sequence%2) -and $view.ReadInt32(28) -eq $w -and $view.ReadInt32(32) -eq $h -and $view.ReadInt32(72) -eq 1){return}
        if($player.HasExited){throw 'Renderer exited before publishing a frame.'}
        Start-Sleep -Milliseconds 30
    }while([DateTime]::UtcNow -lt $deadline)
    throw "No complete frame at $w x $h."
}
function Read-PageHeader {
    if(!$pixels.WaitOne(1500)){throw 'Could not read the published page header.'}
    try{
        $width=$view.ReadInt32(28)
        $bytes=[byte[]]::new(4*$width*[int]($view.ReadInt32(32)/24))
        [void]$view.ReadArray(128,$bytes,0,$bytes.Length)
        $sha=[Security.Cryptography.SHA256]::Create()
        try{return [Convert]::ToBase64String($sha.ComputeHash($bytes))}finally{$sha.Dispose()}
    }finally{$pixels.ReleaseMutex()}
}
try{
    $view.Write(0,0x31535756);$view.Write(4,1);$view.Write(16,1080);$view.Write(20,1920);$view.Write(68,1)
    $start=[Diagnostics.ProcessStartInfo]::new($AppPath,"--native-workbench $PID 1")
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.EnvironmentVariables['VOLTEX_REPLAY_DIR']=$root
    $hasLock=$pixels.WaitOne(0)
    if(!$hasLock){throw 'Could not take the test frame mutex.'}
    $player=[Diagnostics.Process]::Start($start)
    $deadline=[DateTime]::UtcNow.AddSeconds(12)
    while($view.ReadInt32(12) -eq 0 -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 30}
    if($view.ReadInt32(12) -eq 0 -or $view.ReadInt32(24) -ne 0){throw 'Renderer failed the busy-frame check.'}
    $pixels.ReleaseMutex();$hasLock=$false
    if($LegacyPlugin){Wait-Frame 720 1280}else{Wait-Frame 1080 1920}
    $openingHeader=Read-PageHeader
    $view.Write(16,1920);$view.Write(20,1080)
    if($LegacyPlugin){Wait-Frame 1280 720}else{Wait-Frame 1920 1080}
    $view.Write(16,1080);$view.Write(20,1920)
    if($LegacyPlugin){Wait-Frame 720 1280}else{Wait-Frame 1080 1920}
    if($openingHeader -ne (Read-PageHeader)){throw 'The first frame showed a different page before the library.'}
    $view.Write(36,9840);$view.Write(40,100)
    # The original workbench close button returns to the game.
    $view.Write(48,9840);$view.Write(52,100);$view.Write(44,1)
    if(!$player.WaitForExit(5000) -or $player.ExitCode -ne 0 -or $view.ReadInt32(4) -ne 0){throw 'Return to game failed.'}
    'Native workbench passed: opening page, contended frame, portrait, landscape, and return.'
}finally{
    $view.Write(4,0)
    if($hasLock){$pixels.ReleaseMutex()}
    if($player){
        if(!$player.WaitForExit(3000)){
            # Only the dedicated renderer this test launched, never a user session.
            $player.Kill()
            $player.WaitForExit()
        }
        $player.Dispose()
    }
    $pixels.Dispose();$view.Dispose();$map.Dispose()
    $path=[IO.Path]::GetFullPath($root)
    if([IO.Path]::GetDirectoryName($path) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($path) -match '^voltex-native-check-[0-9a-f]{32}$'){
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
