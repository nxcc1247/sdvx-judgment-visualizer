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
    [IO.File]::WriteAllText((Join-Path $profileDir 'software-options.txt'),'volume=0')
    $view=if(!$Perspective){'0'}elseif($code.Contains('bool InputOnly')){'2'}else{'1'}
    [IO.File]::WriteAllLines((Join-Path $profileDir 'workspace-options.txt'),@('0',$view))
    if($Replay){
        $folder=if($priorProfile){$priorProfile}else{Join-Path $env:LOCALAPPDATA 'VoltexStudio'}
        $take=Get-ChildItem (Join-Path $folder 'Replays') -Filter '*  游戏  *.take' | Sort-Object Name -Descending | Select-Object -First 1
        if(!$take){throw 'No local recorded stage available'}
        Copy-Item -LiteralPath $take.FullName -Destination (Join-Path $profileDir 'Replays')
    }
    $fixture=Join-Path $PSScriptRoot 'fixtures/judgments.csv'
    $proc=if($Replay){Start-Process (Join-Path $temp 'VoltexStudio.exe') -PassThru}
          else{Start-Process (Join-Path $temp 'VoltexStudio.exe') -ArgumentList ('"'+$fixture+'"') -PassThru}
    $null=$proc.WaitForInputIdle(5000)
    # The process can go idle before its main window exists, so the script waits for the window itself.
    $appear=[DateTime]::Now.AddSeconds(10)
    while($proc.Refresh() -or $proc.MainWindowHandle -eq [IntPtr]::Zero){
        if($proc.HasExited -or [DateTime]::Now -gt $appear){throw 'Studio window did not appear'}
        Start-Sleep -Milliseconds 50
    }
    $form=[Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    $button=$null
    for($attempt=0;$attempt -lt 50 -and !$button;$attempt++){
        $button=$form.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,'播放'))
        if(!$button){Start-Sleep -Milliseconds 150}
    }
    if(!$button){throw 'Missing playback button'}
    $null=[TimingClick]::SendMessage([intptr]$button.Current.NativeWindowHandle,0xf5,0,0)
    $expected=1
    for($i=0;$i -lt 80 -and @(Get-ChildItem $temp -Filter '*.timing').Count -lt $expected;$i++){Start-Sleep -Milliseconds 150}
    $logs=@(Get-ChildItem $temp -Filter '*.timing')
    $logs | ForEach-Object {Get-Content -LiteralPath $_.FullName}
    if($logs.Count -ne $expected){throw ('Missing painted frames: '+($logs.Name -join ', '))}
}finally{
    $env:VOLTEX_REPLAY_DIR=$priorProfile
    # The measured copy is closed, and ended if it does not close in time, so no test window stays on screen.
    if($proc -and !$proc.HasExited){$null=$proc.CloseMainWindow();if(!$proc.WaitForExit(4500)){$proc.Kill();$null=$proc.WaitForExit(2000)}}
    $target=[IO.Path]::GetFullPath($temp)
    # Its --workspace-guard helper runs from the same folder and exits within about a second of the studio, releasing the
    # program and NAudio.dll; the folder is removed after every process started from it has exited.
    $until=[DateTime]::Now.AddSeconds(5)
    while(@(Get-Process -Name VoltexStudio -ErrorAction SilentlyContinue | Where-Object {$_.Path -and $_.Path.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){
        if([DateTime]::Now -gt $until){throw "Processes started from $target are still running"}
        Start-Sleep -Milliseconds 100
    }
    if([IO.Path]::GetDirectoryName($target) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and
        [IO.Path]::GetFileName($target) -match '^voltex-frame-[0-9a-f]{32}$'){Remove-Item -LiteralPath $target -Recurse -Force}
}
