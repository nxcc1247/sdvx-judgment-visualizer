param([string]$SpiceConfig)
$ErrorActionPreference='Stop'
$user=[Security.Principal.WindowsIdentity]::GetCurrent()
if(!([Security.Principal.WindowsPrincipal]$user).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
    throw '请在管理员 PowerShell 中运行一次，以启用 Windows 游戏文件事件和登录时自动录制。'
}
$studio=Join-Path $PSScriptRoot 'VoltexStudio.exe'
if(!(Test-Path -LiteralPath $studio -PathType Leaf)){throw '缺少 VoltexStudio.exe'}
$local=Join-Path $env:LOCALAPPDATA 'VoltexStudio'
$null=New-Item -ItemType Directory -Path $local -Force
if(!$SpiceConfig){
    $saved=Join-Path $local 'library.txt'
    $roots=@($(if(Test-Path -LiteralPath $saved){[IO.File]::ReadAllText($saved)}),$env:SDVX_CONTENTS,'D:\sdvx\LAZY_KFC\contents')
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
    foreach($pair in @(@('w','/ENABLED'),@('sp2x-windowborder','1'),@('sp2x-sdvxnosub','/ENABLED'),@('sp2x-autosubscreen',''))){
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
        }finally{if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
        Write-Output "已设为无边框窗口，触控副屏由 spice2x 按需呼出。新设置在下次启动游戏时生效。原配置备份：$backup"
    }
}
$name='VoltexStudio Game Recorder'
$action=New-ScheduledTaskAction -Execute $studio -Argument '--background' -WorkingDirectory $PSScriptRoot
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user.Name
$principal=New-ScheduledTaskPrincipal -UserId $user.Name -LogonType Interactive -RunLevel Highest
$settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1)
$null=Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force
Start-ScheduledTask -TaskName $name
Write-Output '后台录制已启用。游戏内呼出或收起工作台的快捷键显示在工作台的「游戏」栏。'
