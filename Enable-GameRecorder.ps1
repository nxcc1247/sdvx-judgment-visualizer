param([string]$SpiceConfig,[switch]$NativeWorkbench)
$ErrorActionPreference='Stop'
$user=[Security.Principal.WindowsIdentity]::GetCurrent()
if(!([Security.Principal.WindowsPrincipal]$user).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
    throw '请在管理员 PowerShell 中运行一次，以启用 Windows 游戏文件事件和登录时自动录制。'
}
$studio=Join-Path $PSScriptRoot 'VoltexStudio.exe'
if(!(Test-Path -LiteralPath $studio -PathType Leaf)){throw '缺少 VoltexStudio.exe'}
$local=Join-Path $env:LOCALAPPDATA 'VoltexStudio'
$null=New-Item -ItemType Directory -Path $local -Force
$detect=Start-Process -FilePath $studio -ArgumentList '--detect-library' -WindowStyle Hidden -PassThru -Wait
$detected=if($detect.ExitCode -eq 0){[IO.File]::ReadAllText((Join-Path $local 'library-auto.txt')).Trim()}
if(!$SpiceConfig){
    $roots=@($detected)
    $configs=@(foreach($root in $roots){if($root){Join-Path $root 'lazy\spicetools.xml';Join-Path $root 'spicetools.xml'}})
    $configs+=@(Join-Path $env:APPDATA 'spice2x\spicetools.xml';Join-Path $env:APPDATA 'spicetools.xml')
    $SpiceConfig=$configs | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf} | Select-Object -First 1
}
if($SpiceConfig){
    $configPath=(Resolve-Path -LiteralPath $SpiceConfig).Path
    $before=(Get-FileHash -LiteralPath $configPath).Hash
    $xml=New-Object Xml.XmlDocument
    $xml.PreserveWhitespace=$true
    $xml.XmlResolver=$null
    $xml.Load($configPath)
    $options=$xml.SelectSingleNode("//game[@name='Sound Voltex']/options")
    if(!$options){throw '所选绑定文件没有 Sound Voltex 显示设置。'}
    [IO.File]::WriteAllText((Join-Path $local 'bindings-path.txt'),$configPath)
    $changed=$false
    $pairs=@()
    $api=$options.SelectSingleNode("option[@name='api']")
    if($detected -and (!$api -or !([int]$api.GetAttribute('value')))){
        $spice=@(foreach($name in 'spice64.exe','spice.exe'){ $p=Join-Path $detected $name; if(Test-Path -LiteralPath $p){$p} })
        if(!$spice.Count){$spice=@(Get-Process spice64,spice -ErrorAction SilentlyContinue | Where-Object Path | ForEach-Object Path)}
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
}
if($NativeWorkbench){
    if(!$detected -or !$SpiceConfig){throw '请先在工作台中选择本机 SDVX 曲库，并指定游戏使用的 spice2x 配置。'}
    & (Join-Path $PSScriptRoot 'setup/Enable-NativeWorkbench.ps1') -GameRoot $detected -SpiceConfig $configPath
}
$name='VoltexStudio Game Recorder'
$action=New-ScheduledTaskAction -Execute $studio -Argument '--background' -WorkingDirectory $PSScriptRoot
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user.Name
$principal=New-ScheduledTaskPrincipal -UserId $user.Name -LogonType Interactive -RunLevel Highest
$settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1)
$null=Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force
Start-ScheduledTask -TaskName $name
Write-Output '后台录制已启用。游戏内呼出或收起工作台的快捷键显示在工作台的「游戏」栏。'
