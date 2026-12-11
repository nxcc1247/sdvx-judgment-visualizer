param(
    [switch]$Elevated,
    [switch]$ForceSetup,
    [switch]$NoLaunch,
    [string]$GameRoot,
    [string]$SpiceConfig
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$studio = Join-Path $root 'VoltexStudio.exe'
$recorderScript = Join-Path $root 'Enable-GameRecorder.ps1'
$bindingsScript = Join-Path $PSScriptRoot 'GameBindings.ps1'
$local = Join-Path $env:LOCALAPPDATA 'VoltexStudio'
$taskName = 'VoltexStudio Game Recorder'

if (!(Test-Path -LiteralPath $studio -PathType Leaf)) {
    Write-Host '[错误] 当前目录缺少 VoltexStudio.exe，请先完整解压压缩包后再运行。' -ForegroundColor Red
    Read-Host '按回车键退出'
    exit 1
}

. $bindingsScript

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Normalize-GameRoot([string]$candidate) {
    if ([string]::IsNullOrWhiteSpace($candidate)) { return $null }
    $p = $candidate.Trim().Trim('"')
    if (!(Test-Path -LiteralPath $p -PathType Container)) { return $null }
    $full = (Resolve-Path -LiteralPath $p).Path
    if (Test-Path -LiteralPath (Join-Path $full 'data\music') -PathType Container) { return $full }
    $sub = Join-Path $full 'contents'
    if (Test-Path -LiteralPath (Join-Path $sub 'data\music') -PathType Container) { return $sub }
    return $null
}

function Get-KnownGameRoot {
    foreach ($name in @('library.txt', 'library-auto.txt')) {
        $file = Join-Path $local $name
        if (Test-Path -LiteralPath $file -PathType Leaf) {
            $found = Normalize-GameRoot ([IO.File]::ReadAllText($file))
            if ($found) { return $found }
        }
    }
    return $null
}

function Test-HasApiPort([string]$xmlPath) {
    if (!$xmlPath -or !(Test-Path -LiteralPath $xmlPath -PathType Leaf)) { return $false }
    try {
        $xml = New-Object Xml.XmlDocument
        $xml.XmlResolver = $null
        $xml.Load($xmlPath)
        $api = $xml.SelectSingleNode("//game[@name='Sound Voltex']/options/option[@name='api']")
        if (!$api) { return $false }
        $port = 0
        return ([int]::TryParse($api.GetAttribute('value'), [ref]$port) -and $port -gt 0)
    } catch {
        return $false
    }
}

function Test-BackgroundRunning {
    try {
        $m = [Threading.Mutex]::OpenExisting('Local\VoltexStudio.AutomaticRecorder')
        $m.Dispose()
        return $true
    } catch [System.UnauthorizedAccessException] {
        return $true
    } catch {
        return $false
    }
}

function Get-RecorderTaskInfo {
    try {
        $svc = New-Object -ComObject 'Schedule.Service'
        $svc.Connect()
        $task = $svc.GetFolder('\').GetTask($taskName)
        if (!$task) { return $null }
        $acts = $task.Definition.Actions
        if ($acts.Count -ne 1) { return $null }
        $act = $acts.Item(1)
        if ($act.Type -ne 0) { return $null }
        return @{
            Execute   = [string]$act.Path
            Arguments = [string]$act.Arguments
            Enabled   = [bool]$task.Enabled
            Running   = ($task.State -eq 4)
        }
    } catch {
        return $null
    }
}

function Test-WorkbenchReady {
    try {
        $info = Get-RecorderTaskInfo
        if (!$info) { return $false }
        if (!$info.Enabled) { return $false }
        if ([IO.Path]::GetFullPath($info.Execute) -ne [IO.Path]::GetFullPath($studio)) { return $false }
        if ($info.Arguments -ne '--background') { return $false }
        if (!$info.Running -and !(Test-BackgroundRunning)) { return $false }

        $knownRoot = if ($GameRoot) { Normalize-GameRoot $GameRoot } else { Get-KnownGameRoot }
        if (!$knownRoot) { return $false }
        $cfg = if ($SpiceConfig -and (Test-Path -LiteralPath $SpiceConfig -PathType Leaf)) {
            (Resolve-Path -LiteralPath $SpiceConfig).Path
        } else {
            Find-VoltexBindings $knownRoot $local
        }
        if (!(Test-HasApiPort $cfg)) { return $false }

        $isX64 = (Test-Path -LiteralPath (Join-Path $knownRoot 'spice64.exe') -PathType Leaf) -and
                 (Test-Path -LiteralPath (Join-Path $knownRoot 'modules\soundvoltex.dll') -PathType Leaf)
        if ($isX64) {
            $receipt = Join-Path $local 'native-workbench-install.txt'
            $pkgDll = Join-Path $PSScriptRoot 'VoltexNativeWorkbench.dll'
            if (!(Test-Path -LiteralPath $receipt -PathType Leaf) -or !(Test-Path -LiteralPath $pkgDll -PathType Leaf)) { return $false }
            $lines = [IO.File]::ReadAllLines($receipt)
            if ($lines.Length -ne 3) { return $false }
            if (!(Test-Path -LiteralPath $lines[1] -PathType Leaf)) { return $false }
            $pkgHash = (Get-FileHash -LiteralPath $pkgDll -Algorithm SHA256).Hash
            $dstHash = (Get-FileHash -LiteralPath $lines[1] -Algorithm SHA256).Hash
            if ($dstHash -ne $pkgHash) { return $false }
        }
        return $true
    } catch {
        return $false
    }
}

function Start-WorkbenchApp {
    if ($NoLaunch) { return }
    Start-Process -FilePath $studio -WorkingDirectory $root
}

function Select-GameFolderDialog {
    Add-Type -AssemblyName System.Windows.Forms
    $owner = New-Object System.Windows.Forms.Form
    $owner.TopMost = $true
    $owner.StartPosition = 'CenterScreen'
    $owner.ShowInTaskbar = $false
    $owner.Size = New-Object System.Drawing.Size(1, 1)
    try {
        $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
        $dlg.Description = '请选择 SDVX 的 contents 目录（里面应包含 data\music 与 spice64.exe）'
        $dlg.ShowNewFolderButton = $false
        if ($dlg.ShowDialog($owner) -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dlg.SelectedPath
        }
        return $null
    } finally {
        $owner.Dispose()
    }
}

function Select-SpiceConfigDialog([string]$initialDir) {
    Add-Type -AssemblyName System.Windows.Forms
    $owner = New-Object System.Windows.Forms.Form
    $owner.TopMost = $true
    $owner.StartPosition = 'CenterScreen'
    $owner.ShowInTaskbar = $false
    $owner.Size = New-Object System.Drawing.Size(1, 1)
    try {
        $dlg = New-Object System.Windows.Forms.OpenFileDialog
        $dlg.Title = '请选择 spice2x 的 spicetools.xml 配置文件'
        $dlg.Filter = 'spice2x 配置文件 (spicetools.xml)|spicetools.xml|XML 文件 (*.xml)|*.xml|所有文件 (*.*)|*.*'
        $dlg.CheckFileExists = $true
        if ($initialDir -and (Test-Path -LiteralPath $initialDir -PathType Container)) {
            $dlg.InitialDirectory = $initialDir
        }
        if ($dlg.ShowDialog($owner) -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dlg.FileName
        }
        return $null
    } finally {
        $owner.Dispose()
    }
}

function Quote-Arg([string]$s) {
    return '"' + $s.Replace('"', '\"') + '"'
}

# Fast path: everything is already configured and running for this folder -> launch immediately without UAC!
if (!$ForceSetup -and !$Elevated -and (Test-WorkbenchReady)) {
    Write-Host 'VOLTEX STUDIO 已完成配置，正在启动工作台...' -ForegroundColor Cyan
    Start-WorkbenchApp
    exit 0
}

# Need admin privileges for first-time setup / migration / repair
if (!(Test-IsAdmin)) {
    Write-Host '========================================' -ForegroundColor Cyan
    Write-Host '  VOLTEX STUDIO 一键配置并启动' -ForegroundColor Cyan
    Write-Host '========================================' -ForegroundColor Cyan
    Write-Host '需要管理员权限完成自动配置（设置游戏联动、自动录制后台与独占全屏呼出）。'
    Write-Host '请在弹出的系统提示框中点击「是」...'
    Write-Host ''

    $argParts = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-STA',
        '-File', (Quote-Arg $PSCommandPath),
        '-Elevated'
    )
    if ($ForceSetup) { $argParts += '-ForceSetup' }
    if ($NoLaunch) { $argParts += '-NoLaunch' }
    if ($GameRoot) { $argParts += @('-GameRoot', (Quote-Arg $GameRoot)) }
    if ($SpiceConfig) { $argParts += @('-SpiceConfig', (Quote-Arg $SpiceConfig)) }

    try {
        $child = Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -PassThru -ArgumentList ($argParts -join ' ')
    } catch [System.ComponentModel.Win32Exception] {
        if ($_.Exception.NativeErrorCode -eq 1223) {
            Write-Host '[提示] 已取消管理员授权。将以仅查看本地曲库/谱面演示模式直接打开工作台...' -ForegroundColor Yellow
            Start-WorkbenchApp
            Start-Sleep -Seconds 1
            exit 0
        }
        throw
    }

    if ($child.ExitCode -eq 0) {
        # Launch the studio UI as the normal (non-elevated) user cleanly
        Start-WorkbenchApp
        exit 0
    }
    exit $child.ExitCode
}

# === Elevated auto-configuration ===
try {
    Write-Host '========================================' -ForegroundColor Cyan
    Write-Host '  VOLTEX STUDIO 一键配置向导' -ForegroundColor Cyan
    Write-Host '========================================' -ForegroundColor Cyan
    Write-Host ''

    if (!(Test-Path -LiteralPath $recorderScript -PathType Leaf)) {
        throw '缺少 Enable-GameRecorder.ps1，请重新完整解压压缩包。'
    }

    $null = New-Item -ItemType Directory -Path $local -Force

    # 1. Detect SDVX HDD contents folder
    Write-Host '[1/3] 正在查找本机 SDVX 曲库目录...' -ForegroundColor White
    $detected = $null
    $pickedManually = $false
    if ($GameRoot) {
        $detected = Normalize-GameRoot $GameRoot
        if (!$detected) { throw "指定的目录不是有效的 SDVX contents 目录（缺少 data\music）：$GameRoot" }
    }
    if (!$detected) {
        $detected = Get-KnownGameRoot
    }
    if (!$detected) {
        $detectProc = Start-Process -FilePath $studio -ArgumentList '--detect-library' -WindowStyle Hidden -PassThru -Wait
        if ($detectProc.ExitCode -eq 0) {
            $autoFile = Join-Path $local 'library-auto.txt'
            if (Test-Path -LiteralPath $autoFile -PathType Leaf) {
                $detected = Normalize-GameRoot ([IO.File]::ReadAllText($autoFile))
            }
        }
    }
    while (!$detected) {
        Write-Host '  未能自动识别 SDVX 目录，请在弹出窗口中选择游戏的 contents 目录...' -ForegroundColor Yellow
        $picked = Select-GameFolderDialog
        if (!$picked) {
            Write-Host '[提示] 未选择 SDVX 目录，将直接启动工作台（稍后可在工作台内点「曲库位置」手动指定）。' -ForegroundColor Yellow
            if (!$Elevated) { Start-WorkbenchApp }
            Start-Sleep -Seconds 2
            exit 0
        }
        $detected = Normalize-GameRoot $picked
        if (!$detected) {
            Write-Host "  所选目录中未找到 data\music，请重新选择 contents 目录（当前选择：$picked）。" -ForegroundColor Yellow
        } else {
            $pickedManually = $true
        }
    }
    Write-Host "  已找到游戏目录：$detected" -ForegroundColor Green

    $libFile = Join-Path $local 'library.txt'
    $savedLib = if (Test-Path -LiteralPath $libFile -PathType Leaf) { Normalize-GameRoot ([IO.File]::ReadAllText($libFile)) } else { $null }
    if ($pickedManually -or !$savedLib) {
        [IO.File]::WriteAllText($libFile, $detected, [Text.UTF8Encoding]::new($false))
    }

    # 2. Detect spice2x config
    Write-Host '[2/3] 正在查找 spice2x 手台配置文件...' -ForegroundColor White
    $cfgPath = $null
    if ($SpiceConfig) {
        if (!(Test-Path -LiteralPath $SpiceConfig -PathType Leaf)) {
            throw "指定的 spice2x 配置文件不存在：$SpiceConfig"
        }
        $cfgPath = (Resolve-Path -LiteralPath $SpiceConfig).Path
    } else {
        $cfgPath = Find-VoltexBindings $detected $local
    }
    if (!$cfgPath) {
        Write-Host '  未能自动找到 spicetools.xml，请在弹出窗口中手动选择...' -ForegroundColor Yellow
        $pickedCfg = Select-SpiceConfigDialog $detected
        if (!$pickedCfg) {
            Write-Host '[提示] 未选择 spice2x 配置（请先运行一次 spice2x 并保存按键设置）。将先为您启动工作台...' -ForegroundColor Yellow
            if (!$Elevated) { Start-WorkbenchApp }
            Start-Sleep -Seconds 2
            exit 0
        }
        $cfgPath = (Resolve-Path -LiteralPath $pickedCfg).Path
    }
    Write-Host "  已找到配置文件：$cfgPath" -ForegroundColor Green

    # 3. Run Enable-GameRecorder.ps1 with automatic migration + x64 NativeWorkbench
    Write-Host '[3/3] 正在配置自动录制后台与游戏联动...' -ForegroundColor White
    $recorderParams = @{
        GameRoot    = $detected
        SpiceConfig = $cfgPath
    }

    $oldTask = Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -eq $taskName } | Select-Object -First 1
    if ($oldTask) {
        $oldActions = @($oldTask.Actions)
        if ($oldActions.Count -eq 1 -and
            [IO.Path]::GetFileName($oldActions[0].Execute) -eq 'VoltexStudio.exe' -and
            $oldActions[0].Arguments -eq '--background' -and
            [IO.Path]::GetFullPath($oldActions[0].Execute) -ne [IO.Path]::GetFullPath($studio)) {
            if (Get-Process -Name 'spice64','spice' -ErrorAction SilentlyContinue) {
                throw '检测到工作台路径已变化，但 SDVX 正在运行。请先退出游戏，再重新双击「一键配置并启动.cmd」。'
            }
            Write-Host "  检测到旧目录后台，正在自动切换到当前目录..." -ForegroundColor Yellow
            $recorderParams['MigrateRecorder'] = $true
        }
    }

    $isX64 = (Test-Path -LiteralPath (Join-Path $detected 'spice64.exe') -PathType Leaf) -and
             (Test-Path -LiteralPath (Join-Path $detected 'modules\soundvoltex.dll') -PathType Leaf)
    if ($isX64) {
        $recorderParams['NativeWorkbench'] = $true
    }

    & $recorderScript @recorderParams

    Write-Host ''
    Write-Host '========================================' -ForegroundColor Green
    Write-Host '  [完成] 全部配置已完成！' -ForegroundColor Green
    Write-Host '========================================' -ForegroundColor Green
    Write-Host "  游戏目录：$detected"
    Write-Host "  手台配置：$cfgPath"
    if ($isX64) {
        Write-Host '  独占全屏内工作台：已启用（下次启动 SDVX 后生效）'
    } else {
        Write-Host '  独占全屏内工作台：未启用（未检测到 x64 spice64.exe，已使用标准窗口联动）'
    }
    Write-Host '  游戏内呼出快捷键：Ctrl + Shift + J（可在工作台「游戏联动」栏查看）'
    Write-Host ''
    if (!$NoLaunch) {
        Write-Host '正在为您打开 VOLTEX STUDIO 工作台...' -ForegroundColor Cyan
    }

    if (!$Elevated) {
        Start-WorkbenchApp
    }
    Start-Sleep -Milliseconds 1500
    exit 0
} catch {
    Write-Host ''
    Write-Host '[配置未完成] 发生错误：' -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host ''
    Read-Host '按回车键关闭窗口'
    exit 1
}
