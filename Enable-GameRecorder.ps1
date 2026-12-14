param([string]$SpiceConfig,[switch]$NativeWorkbench,[string]$GameRoot,[switch]$MigrateRecorder)
$ErrorActionPreference='Stop'
$user=[Security.Principal.WindowsIdentity]::GetCurrent()
if(!([Security.Principal.WindowsPrincipal]$user).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
    throw '请在管理员 PowerShell 中运行一次，以启用 Windows 游戏文件事件和登录时自动录制。'
}
$studio=Join-Path $PSScriptRoot 'VoltexStudio.exe'
if(!(Test-Path -LiteralPath $studio -PathType Leaf)){throw '缺少 VoltexStudio.exe'}
$local=Join-Path $env:LOCALAPPDATA 'VoltexStudio'
$null=New-Item -ItemType Directory -Path $local -Force
. (Join-Path $PSScriptRoot 'setup/GameBindings.ps1')
$name='VoltexStudio Game Recorder'
$old=Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $name
$migrate=$false
if($old){
    $actions=@($old.Actions)
    $account=$old.Principal.UserId
    if($account -and $account -notlike 'S-1-*'){$account=([Security.Principal.NTAccount]::new($account)).Translate([Security.Principal.SecurityIdentifier]).Value}
    if($account -ne $user.User.Value -or $actions.Count -ne 1 -or
        [IO.Path]::GetFileName($actions[0].Execute) -ne 'VoltexStudio.exe' -or $actions[0].Arguments -ne '--background'){
        throw '同名任务不属于此用户的工作台录制后台，已停止安装。'
    }
    $oldPath=$actions[0].Execute
    $migrate=([IO.Path]::GetFullPath($oldPath) -ne $studio)
    if($migrate -and !$MigrateRecorder){throw "后台目前指向 $oldPath 。确认使用 $studio 时，请退出 SDVX 并使用 -MigrateRecorder 重新运行。"}
    if($migrate -and (Get-Process spice64,spice -ErrorAction SilentlyContinue)){throw '迁移前请先退出游戏，以便完成当前回放写入。'}
}
if($GameRoot){
    $detected=(Resolve-Path -LiteralPath $GameRoot).Path
    if(![IO.Directory]::Exists((Join-Path $detected 'data/music'))){throw 'GameRoot 须为包含 data/music 的 contents 目录。'}
}else{
    $detect=Start-Process -FilePath $studio -ArgumentList '--detect-library' -WindowStyle Hidden -PassThru -Wait
    $detected=if($detect.ExitCode -eq 0){[IO.File]::ReadAllText((Join-Path $local 'library-auto.txt')).Trim()}
}
if(!$SpiceConfig){$SpiceConfig=Find-VoltexBindings $detected $local}
if(!$detected -or !$SpiceConfig){throw '未找到游戏或手台配置。请先保存 spice2x 绑定，然后用 -GameRoot 和 -SpiceConfig 指定实际安装。'}
if($SpiceConfig){
    $configPath=(Resolve-Path -LiteralPath $SpiceConfig).Path
    $before=(Get-FileHash -LiteralPath $configPath).Hash
    $xml=New-Object Xml.XmlDocument
    $xml.PreserveWhitespace=$true
    $xml.XmlResolver=$null
    $xml.Load($configPath)
    $options=$xml.SelectSingleNode("//game[@name='Sound Voltex']/options")
    if(!$options){throw '所选绑定文件没有 Sound Voltex 显示设置。'}
    $changed=$false
    $pairs=@()
    $api=$options.SelectSingleNode("option[@name='api']")
    if($detected -and (!$api -or !([int]$api.GetAttribute('value')))){
        $spice=@(foreach($exeName in 'spice64.exe','spice.exe'){ $p=Join-Path $detected $exeName; if(Test-Path -LiteralPath $p){$p} })
        if($spice.Count){
            $occupied=@([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object Port)
            do{$port=Get-Random -Minimum 38000 -Maximum 48000}while(@($port,($port+1),($port+2)) | Where-Object {$_ -in $occupied})
            if(!('VoltexLoopbackFilter' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'setup\LoopbackFilter.cs')}
            foreach($app in $spice){[VoltexLoopbackFilter]::Install($app,$port)}
            $pairs+=,@('api',[string]$port)
            $password=$options.SelectSingleNode("option[@name='apipass']")
            if(!$password -or !$password.GetAttribute('value')){
                $bytes=New-Object byte[] 32
                $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
                try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
                $pairs+=,@('apipass',[Convert]::ToBase64String($bytes))
            }
        }
    }
    foreach($pair in $pairs){
        $node=$options.SelectSingleNode("option[@name='$($pair[0])']")
        if(!$node -and !$pair[1]){continue}
        if(!$node){$node=$xml.CreateElement('option');$node.SetAttribute('name',$pair[0]);$null=$options.AppendChild($node)}
        if($node.GetAttribute('value') -ne $pair[1]){$node.SetAttribute('value',$pair[1]);$changed=$true}
    }
    if($changed){
        $temp=Join-Path ([IO.Path]::GetDirectoryName($configPath)) ([guid]::NewGuid().ToString('N')+'.tmp')
        $backup=Join-Path $local ('spice-before-windowed-'+(Get-Date -Format 'yyyyMMdd-HHmmssfff')+'.xml')
        try{
            $xml.Save($temp)
            if((Get-FileHash -LiteralPath $configPath).Hash -ne $before){throw '游戏正在更新配置，请稍后重新运行。'}
            [IO.File]::Copy($configPath,$backup)
            [IO.File]::Replace($temp,$configPath,[System.Management.Automation.Language.NullString]::Value)
            [IO.File]::Copy($configPath,(Join-Path $local 'spice-after-workbench.xml'),$true)
        }finally{if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
        Write-Output "SpiceAPI 配置已更新，下次启动游戏时生效。原配置备份：$backup"
    }
    Save-VoltexBindings $detected $local $configPath
}
if($NativeWorkbench){
    if(!$detected -or !$SpiceConfig){throw '请先在工作台中选择本机 SDVX 曲库，并指定游戏使用的 spice2x 配置。'}
    & (Join-Path $PSScriptRoot 'setup/Enable-NativeWorkbench.ps1') -GameRoot $detected -SpiceConfig $configPath
}
$action=New-ScheduledTaskAction -Execute $studio -Argument '--background' -WorkingDirectory $PSScriptRoot
if($migrate){
    if($old.State -eq 'Running'){Stop-ScheduledTask -TaskPath '\' -TaskName $name}
    $deadline=[DateTime]::UtcNow.AddSeconds(8)
    do{
        $previous=Get-CimInstance Win32_Process -Filter "Name='VoltexStudio.exe'" | Where-Object {$_.ExecutablePath -eq $oldPath -and $_.CommandLine -match '(?:^|\s)--background(?:\s|$)'}
        if(!$previous){break}
        Start-Sleep -Milliseconds 150
    }while([DateTime]::UtcNow -lt $deadline)
    if($previous){throw '原目录后台仍在运行，请退出原后台后重新迁移。'}
    try{
        $null=Set-ScheduledTask -TaskPath '\' -TaskName $name -Action $action
        Start-ScheduledTask -TaskPath '\' -TaskName $name
    }catch{
        $failure=$_.Exception.Message
        $null=Set-ScheduledTask -TaskPath '\' -TaskName $name -Action $actions
        if([IO.File]::Exists($oldPath) -and $old.State -eq 'Running'){Start-ScheduledTask -TaskPath '\' -TaskName $name}
        throw "后台迁移未完成，任务已恢复到 $oldPath 。$failure"
    }
}elseif(!$old){
    $bogus=Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -eq 'spice.exe' -and @($_.Actions).Count -eq 1 -and [IO.Path]::GetFileName($_.Actions[0].Execute) -eq 'VoltexStudio.exe' -and $_.Actions[0].Arguments -eq '--background' }
    if($bogus){Unregister-ScheduledTask -TaskPath '\' -TaskName 'spice.exe' -Confirm:$false -ErrorAction SilentlyContinue}
    $trigger=New-ScheduledTaskTrigger -AtLogOn -User $user.Name
    $principal=New-ScheduledTaskPrincipal -UserId $user.Name -LogonType Interactive -RunLevel Highest
    $settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1)
    $null=Register-ScheduledTask -TaskPath '\' -TaskName $name -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force
}
if(!$migrate){Start-ScheduledTask -TaskPath '\' -TaskName $name}
Write-Output '后台录制已启用。游戏内呼出或收起工作台的快捷键显示在工作台的「游戏」栏。'
