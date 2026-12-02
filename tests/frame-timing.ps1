param([string]$Revision,[switch]$Replay,[switch]$Perspective)
$ErrorActionPreference='Stop'
$project=Split-Path $PSScriptRoot
$temp=Join-Path ([IO.Path]::GetTempPath()) ('voltex-frame-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $temp
$proc=$null
$priorProfile=$env:VOLTEX_REPLAY_DIR
try {
    if($Revision){
        $archive=Join-Path $temp 'sources.zip'
        $paths=@('src','build.ps1')
        if(git -C $project ls-tree --name-only $Revision -- assets/logo/VoltexStudio.ico){$paths+='assets/logo/VoltexStudio.ico'}
        git -C $project archive -o $archive $Revision -- @paths
        if($LASTEXITCODE){throw 'Revision not found'}
        Expand-Archive -LiteralPath $archive -DestinationPath $temp
    }else{
        Copy-Item -LiteralPath (Join-Path $project 'src') -Destination $temp -Recurse
        Copy-Item -LiteralPath (Join-Path $project 'build.ps1') -Destination $temp
        $null=New-Item -ItemType Directory -Path (Join-Path $temp 'assets\logo')
        Copy-Item -LiteralPath (Join-Path $project 'assets\logo\VoltexStudio.ico') -Destination (Join-Path $temp 'assets\logo')
    }
    Copy-Item -LiteralPath (Join-Path $project 'NAudio.dll') -Destination $temp
    $display=Join-Path $temp 'src\Display.cs'
    $code=[IO.File]::ReadAllText($display)
    $time=if($code.Contains('double ScreenTime')){'Current.ScreenTime'}else{'Current.Time'}
    $method='protected override void OnPaint(PaintEventArgs e){'
    $probe=@'
static class FrameProbe {
    static long first,last;static double old=-1;static bool finished;
    static readonly System.Collections.Generic.List<double> intervals=new System.Collections.Generic.List<double>();
    public static void Measure(double t){
        if(finished || t<=.2 || t==old)return;
        old=t;long stamp=System.Diagnostics.Stopwatch.GetTimestamp();
        double hz=System.Diagnostics.Stopwatch.Frequency;
        if(first==0)first=stamp;
        if(last>0)intervals.Add((stamp-last)*1000/hz);last=stamp;
        if(stamp-first<hz*4)return;
        finished=true;intervals.Sort();
        string name=System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".timing"),
            string.Format("{0}: {1:0.0} distinct painted positions/s, p95 {2:0.0} ms",name,intervals.Count*hz/(stamp-first),intervals[(int)(intervals.Count*.95)]));
    }
}
'@
    $code=$code.Replace('internal class Highway : Control {',$probe+"`n    internal class Highway : Control {")
    $mainTrack=if($code.Contains('bool InputOnly')){'!InputOnly && '}else{''}
    [IO.File]::WriteAllText($display,$code.Replace($method,$method+"if("+$mainTrack+"Current!=null && Current.Moving)FrameProbe.Measure("+$time+");"))
    $gameView=Join-Path $temp 'src\GameView.cs'
    if(Test-Path -LiteralPath $gameView){
        $gameCode=[IO.File]::ReadAllText($gameView)
        [IO.File]::WriteAllText($gameView,$gameCode.Replace('GL.SwapBuffers(dc);','GL.SwapBuffers(dc);if(current!=null && current.Moving)FrameProbe.Measure(current.ScreenTime);'))
    }
    if($Replay){
        $studioFile=Join-Path $temp 'src\Studio.cs'
        $source=[IO.File]::ReadAllText($studioFile).Replace('void TogglePlay(){','void TogglePlay(){if(!running){WindowState=FormWindowState.Maximized;baseTime=Math.Min(26,Duration/2);}')
        [IO.File]::WriteAllText($studioFile,$source)
    }
    & (Join-Path $temp 'build.ps1')
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    Add-Type 'using System;using System.Runtime.InteropServices;public class TimingClick{[DllImport("user32.dll")]public static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);}'
    $profileDir=Join-Path $temp 'profile'
    $null=New-Item -ItemType Directory -Path (Join-Path $profileDir 'Replays') -Force
    $env:VOLTEX_REPLAY_DIR=$profileDir
    $view=if(!$Perspective){'0'}elseif($code.Contains('bool InputOnly')){'2'}else{'1'}
    [IO.File]::WriteAllLines((Join-Path $profileDir 'workspace-options.txt'),@('0',$view))
    if($Replay){
        $folder=if($priorProfile){$priorProfile}else{Join-Path $env:LOCALAPPDATA 'VoltexStudio'}
        $take=Get-ChildItem (Join-Path $folder 'Replays') -Filter '*  游戏  *.take' | Sort-Object Name -Descending | Select-Object -First 1
        if(!$take){throw 'No local recorded stage available'}
        Copy-Item -LiteralPath $take.FullName -Destination (Join-Path $profileDir 'Replays')
    }
    $proc=Start-Process (Join-Path $temp 'VoltexStudio.exe') -PassThru
    $null=$proc.WaitForInputIdle(5000);Start-Sleep -Milliseconds 350
    $form=[Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    $actions=if($Replay){@('播放')}else{@('返回工作台','设置','打开悬浮窗','演示')}
    foreach($name in $actions){
        $button=$null
        for($attempt=0;$attempt -lt 50 -and !$button;$attempt++){
            $button=$form.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name))
            if(!$button -and $name -eq '设置' -and $attempt -ge 6){break}
            if(!$button){Start-Sleep -Milliseconds 150}
        }
        if(!$button -and $name -eq '设置'){continue} # landscape windows show the settings column without a toggle
        if(!$button){throw "Missing $name"}
        $null=[TimingClick]::SendMessage([intptr]$button.Current.NativeWindowHandle,0xf5,0,0)
        Start-Sleep -Milliseconds 150
    }
    $expected=if($Replay){1}else{2}
    for($i=0;$i -lt 80 -and @(Get-ChildItem $temp -Filter '*.timing').Count -lt $expected;$i++){Start-Sleep -Milliseconds 150}
    $logs=@(Get-ChildItem $temp -Filter '*.timing')
    $logs | ForEach-Object {Get-Content -LiteralPath $_.FullName}
    if($logs.Count -ne $expected){throw ('Missing painted frames: '+($logs.Name -join ', '))}
}finally{
    $env:VOLTEX_REPLAY_DIR=$priorProfile
    if($proc -and !$proc.HasExited){$null=$proc.CloseMainWindow();$null=$proc.WaitForExit(4500)}
    Start-Sleep -Milliseconds 350
    $target=[IO.Path]::GetFullPath($temp)
    if([IO.Path]::GetDirectoryName($target) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and
        [IO.Path]::GetFileName($target) -match '^voltex-frame-[0-9a-f]{32}$'){Remove-Item -LiteralPath $target -Recurse -Force}
}
