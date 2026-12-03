param([int]$StudioId, [string]$PreviewPng, [Alias('TestController')][switch]$TestPreview, [switch]$TestLibrary, [switch]$Maximized,[switch]$TestGameView)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class VoltexWindowTest {
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h,int m,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
    delegate bool Visitor(IntPtr h, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,Visitor callback,IntPtr param);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    public static IntPtr TrackSurface(IntPtr parent){
        IntPtr best=IntPtr.Zero;int left=int.MaxValue;
        EnumChildWindows(parent,delegate(IntPtr h,IntPtr arg){
            Rect r;if(!IsWindowVisible(h) || !GetWindowRect(h,out r))return true;
            if(r.Right-r.Left>=300 && r.Right-r.Left<=980 && r.Bottom-r.Top>=230 && r.Left<left){best=h;left=r.Left;}
            return true;
        },IntPtr.Zero);return best;
    }
    public static IntPtr Trackbar(IntPtr parent){
        IntPtr result=IntPtr.Zero;
        EnumChildWindows(parent,delegate(IntPtr h,IntPtr arg){
            var n=new StringBuilder(256);GetClassName(h,n,256);
            if(IsWindowVisible(h) && n.ToString().IndexOf("trackbar",StringComparison.OrdinalIgnoreCase)>=0){result=h;return false;}
            return true;
        },IntPtr.Zero);return result;
    }
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageW")] public static extern IntPtr SetText(IntPtr h,int m,IntPtr w,string value);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(IntPtr c,string t);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
    public struct Point { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window,uint id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object value);
    public static string Description(IntPtr window){
        Guid iid=new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");object value;
        if(AccessibleObjectFromWindow(window,0xFFFFFFFC,ref iid,out value)!=0)return "";
        try{return (string)value.GetType().InvokeMember("accDescription",System.Reflection.BindingFlags.GetProperty,null,value,new object[]{0});}
        finally{Marshal.ReleaseComObject(value);}
    }
    // True when no sibling page covers the centre of the window h.
    public static bool Uncovered(IntPtr h){
        Rect r;if(!IsWindowVisible(h) || !GetWindowRect(h,out r))return false;
        return WindowFromPoint(new Point{X=(r.Left+r.Right)/2,Y=(r.Top+r.Bottom)/2})==h;
    }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    // True when the window h lies wholly on its monitor (a maximized window's frame hangs off the edges; its content must not).
    public static bool OnMonitor(IntPtr h){
        Rect r;if(!GetWindowRect(h,out r))return false;
        var info=new MonitorInfo{Size=Marshal.SizeOf(typeof(MonitorInfo))};
        if(!GetMonitorInfo(MonitorFromWindow(h,2),ref info))return false;
        return r.Left>=info.Monitor.Left && r.Top>=info.Monitor.Top && r.Right<=info.Monitor.Right && r.Bottom<=info.Monitor.Bottom;
    }
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor callback,IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int command);
    // True while the page-change shutter is on screen: a visible layered, click-through window owned by the studio.
    public static bool ShutterOpen(IntPtr owner){
        bool found=false;
        EnumWindows(delegate(IntPtr h,IntPtr arg){
            if(IsWindowVisible(h) && GetWindow(h,4)==owner && (GetWindowLong(h,-20)&0x80020)==0x80020){found=true;return false;} // GW_OWNER; WS_EX_LAYERED | WS_EX_TRANSPARENT
            return true;
        },IntPtr.Zero);return found;
    }
}
'@
$null=[VoltexWindowTest]::SetThreadDpiAwarenessContext([intptr](-2))
$project=Split-Path $PSScriptRoot
$testProfile=$null
if($StudioId){$studio=Get-Process -Id $StudioId}else{
    $testProfile=Join-Path ([IO.Path]::GetTempPath()) ('voltex-window-'+[guid]::NewGuid().ToString('N'))
    $oldProfile=$env:VOLTEX_REPLAY_DIR
    $null=New-Item -ItemType Directory -Path $testProfile
    $savedReplayView=if($TestGameView){1}else{0}
    $savedPreviewView=if($TestGameView){1}else{0} # Legacy workbench perspective or straight.
    [IO.File]::WriteAllText((Join-Path $testProfile 'workspace-options.txt'),"0`n$savedReplayView`n$savedPreviewView")
    [IO.File]::WriteAllText((Join-Path $testProfile 'judgment.txt'),'strict')
    try{$env:VOLTEX_REPLAY_DIR=$testProfile;$studio=Start-Process -FilePath (Join-Path $project 'VoltexStudio.exe') -ArgumentList ('"'+(Join-Path $PSScriptRoot 'fixtures/judgments.csv')+'"') -PassThru}
    finally{$env:VOLTEX_REPLAY_DIR=$oldProfile}
}
$null=$studio.WaitForInputIdle(4000)
$appear=[DateTime]::Now.AddSeconds(10)
while($studio.Refresh() -or $studio.MainWindowHandle -eq [IntPtr]::Zero){if([DateTime]::Now -gt $appear){throw 'Studio window did not appear'};Start-Sleep -Milliseconds 50}
Start-Sleep -Milliseconds 250
$form=[Windows.Automation.AutomationElement]::FromHandle($studio.MainWindowHandle)
# Painted WinForms buttons ignore simulated clicks while another window covers them, so the studio stays in front during the test.
$null=[VoltexWindowTest]::SetWindowPos($studio.MainWindowHandle,[intptr](-1),0,0,0,0,0x13)
if($Maximized){$null=[VoltexWindowTest]::ShowWindow($studio.MainWindowHandle,3);if(![VoltexWindowTest]::IsZoomed($studio.MainWindowHandle)){throw "Window did not maximize"}}
function FindControl([string]$name) {
    $form.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name))
}
function CheckTrackFullscreen([bool]$side) {
    $previous=$form.Current.BoundingRectangle
    Press '全屏'
    $name=if(FindControl '游戏画面回放'){'游戏画面回放'}else{'谱面与实际按键双轨'}
    if(!(FindControl $name) -or (FindControl '我的回放') -or (FindControl '问题操作') -or (FindControl '本局概览') -or (FindControl '播放') -or (FindControl '暂停')){throw 'Fullscreen must contain only the main track and optional input track'}
    $inputTrack=FindControl '独立实际按键副轨'
    if(([bool]$inputTrack) -ne $side){throw 'Fullscreen input track visibility differs from selection'}
    $main=(FindControl $name).Current.BoundingRectangle
    if($name -eq '游戏画面回放' -and [Math]::Abs($main.Width-$main.Height*9/16) -gt 1.1){throw 'Fullscreen cropped the native 9:16 game composition'}
    if($side){
        $inset=$inputTrack.Current.BoundingRectangle
        if($inset.Height -gt $main.Height*.33+1 -or $inset.Width -gt $main.Width*.245+1){throw 'Floating input track is too large'}
    }
    $barHandle=[VoltexWindowTest]::Trackbar($studio.MainWindowHandle)
    if($barHandle -eq [intptr]::Zero){throw 'Fullscreen timeline is missing'}
    $bounds=[Windows.Automation.AutomationElement]::FromHandle($barHandle).Current.BoundingRectangle
    if($bounds.Top -lt $main.Bottom-1 -or $bounds.Bottom -gt $form.Current.BoundingRectangle.Bottom+1 -or
        $bounds.Height -lt 26 -or $bounds.Width -lt $form.Current.BoundingRectangle.Width*.85 -or
        ($side -and $bounds.Top -lt $inset.Bottom-1)){throw 'Fullscreen timeline overlaps the game, floats above the bottom or is too small'}
    $startAt=[VoltexWindowTest]::SendMessage($barHandle,0x400,0,0).ToInt32()
    $point={param([double]$f) [intptr](([int]($bounds.Height*.6) -shl 16) -bor [int]($bounds.Width*$f))}
    $a=&$point .24;$b=&$point .67
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x201,1,$a)
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x202,0,$a)
    $clicked=[VoltexWindowTest]::SendMessage($barHandle,0x400,0,0).ToInt32()
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x201,1,$a)
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x200,1,$b)
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x202,0,$b)
    Start-Sleep -Milliseconds 250
    $dragged=[VoltexWindowTest]::SendMessage($barHandle,0x400,0,0).ToInt32()
    if($clicked -lt 2100 -or $clicked -gt 2700 -or $dragged -lt 6450 -or $dragged -gt 7250){throw "Fullscreen click or drag did not seek: $clicked / $dragged"}
    $restore=&$point ($startAt/10000.0)
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x201,1,$restore)
    $null=[VoltexWindowTest]::SendMessage($barHandle,0x202,0,$restore)
    $handle=[intptr]$studio.MainWindowHandle
    if(([VoltexWindowTest]::GetWindowLong($handle,-16) -band 0xC00000) -ne 0){throw 'Fullscreen kept its window caption'}
    $null=[VoltexWindowTest]::PostMessage($handle,0x100,[intptr]27,[intptr]1)
    $null=[VoltexWindowTest]::PostMessage($handle,0x101,[intptr]27,[intptr]1)
    $deadline=[DateTime]::UtcNow.AddSeconds(3)
    do{Start-Sleep -Milliseconds 40}while(!(FindControl '全屏') -and [DateTime]::UtcNow -lt $deadline)
    if(!(FindControl '我的回放') -or $form.Current.BoundingRectangle -ne $previous){throw 'Esc failed to restore the original window'}
}
function Press([string]$name) {
    $b=FindControl $name
    if(!$b){throw "Missing control $name"}
    $reply=[intptr]::Zero
    if(![VoltexWindowTest]::SendMessageTimeout([intptr]$b.Current.NativeWindowHandle,0xF5,[intptr]::Zero,[intptr]::Zero,2,6000,[ref]$reply)){throw "Window stopped responding at $name"}
}
# Page changes run under the shutter, a window owned by the studio that closes about a second after the click. A UI Automation
# search that runs while it closes can stop early and miss controls that are on the page, so the test waits until it has closed.
function WaitForShutter {
    $until=[DateTime]::Now.AddSeconds(5)
    while([VoltexWindowTest]::ShutterOpen($studio.MainWindowHandle)){
        if([DateTime]::Now -gt $until){throw 'Page transition did not finish'}
        Start-Sleep -Milliseconds 30
    }
}
function StepView([string]$groupName,[int]$key) {
    for($i=0;$i -lt 30;$i++){
        $group=FindControl $groupName
        if($group){break}
        Start-Sleep -Milliseconds 100
    }
    if(!$group){throw ("Missing $groupName. Visible controls: "+(($form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name}) -join ' / '))}
    $option=$group.FindFirst([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)
    $handle=[intptr]$option.Current.NativeWindowHandle
    $null=[VoltexWindowTest]::SendMessage($handle,0x100,[intptr]$key,[intptr]1)
    $null=[VoltexWindowTest]::SendMessage($handle,0x101,[intptr]$key,[intptr]1)
}
function Snapshot([intptr]$handle,[string]$path) {
    $r=[VoltexWindowTest+Rect]::new();$null=[VoltexWindowTest]::GetWindowRect($handle,[ref]$r)
    $bmp=[Drawing.Bitmap]::new($r.Right-$r.Left,$r.Bottom-$r.Top);$g=[Drawing.Graphics]::FromImage($bmp);$dc=$g.GetHdc()
    try {if(![VoltexWindowTest]::PrintWindow($handle,$dc,2)){throw 'PrintWindow failed'}} finally {$g.ReleaseHdc($dc);$g.Dispose()}
    try {$bmp.Save($path,[Drawing.Imaging.ImageFormat]::Png)}finally{$bmp.Dispose()}
}
# The minimize, maximize and close buttons are drawn inside the client area and must stay above every page.
function Description($item) {
    if(!$item){return ''}
    [VoltexWindowTest]::Description([intptr]$item.Current.NativeWindowHandle)
}
function AssertWindowButtons([string]$page) {
    $buttons=FindControl '窗口按钮'
    if(!$buttons -or ![VoltexWindowTest]::Uncovered([intptr]$buttons.Current.NativeWindowHandle)){throw "Window buttons hidden on $page"}
    if(![VoltexWindowTest]::OnMonitor([intptr]$buttons.Current.NativeWindowHandle)){throw "Window buttons off screen on $page"}
}
try {
    if(FindControl '演示'){throw 'Unexpected sample demo entry'}
    Press '播放';Start-Sleep -Milliseconds 1680;Press '暂停';Start-Sleep -Milliseconds 130
    if(!(FindControl '播放')){throw 'Pause did not activate'}
    $range=[VoltexWindowTest]::Trackbar($studio.MainWindowHandle)
    $track=FindControl '谱面轨道'
    if(!$track){throw 'Missing track surface'}
    $surface=[intptr]$track.Current.NativeWindowHandle
    $box=[VoltexWindowTest+Rect]::new();$null=[VoltexWindowTest]::GetWindowRect($surface,[ref]$box)
    function Playhead { [VoltexWindowTest]::SendMessage($range,0x400,[intptr]::Zero,[intptr]::Zero).ToInt32() }
    function Wheel([int]$delta,[int]$keys=0,[double]$part=.5) {
        $point=[intptr]((([int]($box.Left+($box.Right-$box.Left)*$part)) -band 65535) -bor (([int](($box.Top+$box.Bottom)/2) -band 65535) -shl 16))
        if(![VoltexWindowTest]::PostMessage($surface,0x20a,[intptr](($delta -shl 16) -bor $keys),$point)){throw 'Wheel post failed'}
        Start-Sleep -Milliseconds 130
    }
    $at=Playhead;Wheel 120;$before=Playhead;Wheel -120 0 .75;$after=Playhead;Wheel 120 4 .75;$fine=Playhead
    if($before -ge $at -or [Math]::Abs($at-$after) -gt 1 -or $fine -ge $after -or $fine -le $before){throw "Wheel seek failed $at/$before/$after/$fine"}
    Press '播放';Start-Sleep -Milliseconds 150;Wheel 120
    if(!(FindControl '播放')){throw 'Wheel did not pause playback'}
    $drawer=FindControl '设置'
    if(!$drawer -or (FindControl '跟随游戏')){throw 'Settings should be hidden until opened'}
    Press '设置';Start-Sleep -Milliseconds 300
    $judge=FindControl '不显示 S-CRITICAL'
    if(!$judge -or !(FindControl '显示 S-CRITICAL')){throw 'Missing S-CRITICAL display options'}
    if($testProfile){
        $summary=FindControl '本局概览'
        if(!$summary){$summary=FindControl '本局判定'}
        if((Description $summary) -notmatch 'S-CRITICAL 2，CRITICAL 1'){throw 'Existing display preference was not restored'}
        $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x100,[intptr]38,[intptr]1)
        $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x101,[intptr]38,[intptr]1)
        $counts=Description $summary
        if($counts -match 'S-CRITICAL' -or $counts -notmatch 'CRITICAL 3，NEAR 1，ERROR 1'){throw 'Hidden S-CRITICAL counts did not combine'}
        if((Get-Content -LiteralPath (Join-Path $testProfile 'judgment.txt')) -ne 'normal'){throw 'Hidden setting did not persist'}
    }
    $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x100,[intptr]40,[intptr]1)
    $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x101,[intptr]40,[intptr]1)
    if($testProfile -and (Get-Content -LiteralPath (Join-Path $testProfile 'judgment.txt')) -ne 'strict'){throw 'Strict setting did not persist'}
    if($testProfile){
        if(!$summary -or (Description $summary) -notmatch 'S-CRITICAL 2，CRITICAL 1，NEAR 1，ERROR 1'){throw 'Strict recap did not separate both CRITICAL rings'}
        if($TestGameView){
            if((FindControl '等速斜轨') -or !(FindControl '游戏画面回放')){throw 'Retired replay view was not migrated to game view'}
            StepView '回放轨道' 38
            if(FindControl '游戏画面回放'){throw 'Straight replay should use the workbench track'}
            StepView '回放轨道' 40
            if(!(FindControl '游戏画面回放') -or !(FindControl '独立实际按键副轨')){throw 'Missing game replay or its independent input track'}
        }
        CheckTrackFullscreen $true
        $side=FindControl '右侧'
        if(!$side){throw 'Missing input track side control'}
        $sideHandle=[intptr]$side.Current.NativeWindowHandle
        foreach($choice in @(@('Left',40),@('Hidden',40),@('Left',38),@('Right',38))){
            $null=[VoltexWindowTest]::SendMessage($sideHandle,0x100,[intptr]($choice[1]),[intptr]1)
            $null=[VoltexWindowTest]::SendMessage($sideHandle,0x101,[intptr]($choice[1]),[intptr]1)
            if((Get-Content -LiteralPath (Join-Path $testProfile 'input-side.txt')) -ne $choice[0]){throw 'Side choice did not persist'}
            if($choice[0] -eq 'Hidden'){CheckTrackFullscreen $false}
            if($TestGameView){
                $inputTrack=FindControl '独立实际按键副轨'
                if($choice[0] -eq 'Hidden'){
                    if($inputTrack){throw 'Input track did not hide'}
                }else{
                    if(!$inputTrack){throw 'Missing input track'}
                    $mainBox=(FindControl '游戏画面回放').Current.BoundingRectangle
                    $sideBox=$inputTrack.Current.BoundingRectangle
                    if(($choice[0] -eq 'Left' -and $sideBox.Right -gt $mainBox.Left) -or ($choice[0] -eq 'Right' -and $sideBox.Left -lt $mainBox.Right)){throw 'Input track overlaps the game view'}
                }
            }
        }
    }
    if(!(FindControl '本地回放设置') -or (FindControl '演示轨道') -or (FindControl '打开悬浮窗') -or (FindControl '悬浮窗位置')){throw 'Unexpected replay settings'}
    StepView '流速来源' 40
    if($testProfile -and (Get-Content -LiteralPath (Join-Path $testProfile 'replay-speed.txt'))[0] -ne 'manual'){throw 'Custom replay speed did not persist'}
    Press '收起设置';Start-Sleep -Milliseconds 300
    if(FindControl '跟随游戏'){throw 'Settings failed to close'}
    Start-Sleep -Milliseconds 100
    if($PreviewPng){Snapshot $studio.MainWindowHandle $PreviewPng}
    if($TestLibrary){
        Press '本地选曲';WaitForShutter
        for($i=0;$i -lt 60 -and !(FindControl 'ALBIDA Powerless Mix');$i++){Start-Sleep -Milliseconds 100}
        if(!(FindControl 'ALBIDA Powerless Mix')){throw 'Expected installed ALBIDA chart in the song library'}
        AssertWindowButtons 'song select'
        $controls=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
        $edit=$controls | Where-Object {$_.Current.ClassName -like '*WindowsForms10.EDIT*'} | Select-Object -First 1
        $editHandle=[intptr]$edit.Current.NativeWindowHandle
        $null=[VoltexWindowTest]::SetText($editHandle,12,[intptr]::Zero,'IX')
        for($i=0;$i -lt 20 -and !(FindControl 'IX');$i++){Start-Sleep -Milliseconds 50}
        if(!(FindControl 'IX')){throw 'Exact title IX was not the selected song'}
        $null=[VoltexWindowTest]::SetText($editHandle,12,[intptr]::Zero,'HE4VEN')
        $levels=[intptr](FindControl '全部等级').Current.NativeWindowHandle
        $null=[VoltexWindowTest]::SendMessage($levels,0x100,[intptr]35,[intptr]1)
        $null=[VoltexWindowTest]::SendMessage($levels,0x101,[intptr]35,[intptr]1)
        if(!(FindControl 'Lv. 20') -or (Description (FindControl '演示谱面')) -notmatch 'MXM\s+20'){throw 'Lv. 20 did not select MXM'}
        Press 'NOV  7'
        if((FindControl '游戏内练习') -or (Description (FindControl '片段演示')) -notmatch 'NOV\s+7' -or (Description (FindControl '演示谱面')) -notmatch 'NOV\s+7'){throw 'Expected only whole-chart and section preview for the selected lower difficulty'}
        $null=[VoltexWindowTest]::SendMessage($levels,0x100,[intptr]36,[intptr]1)
        $null=[VoltexWindowTest]::SendMessage($levels,0x101,[intptr]36,[intptr]1)
        $null=[VoltexWindowTest]::SetText($editHandle,12,[intptr]::Zero,'Powerless 0001')
        Start-Sleep -Milliseconds 180
        $names=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {$_.Current.Name}
        if(!($names -match '^1 / \d+ 首$')){throw 'Multiword music search failed'}
        $cat=FindControl '全部难度'
        $null=[VoltexWindowTest]::SendMessage([intptr]$cat.Current.NativeWindowHandle,0x100,[intptr]40,[intptr]1)
        $null=[VoltexWindowTest]::SendMessage([intptr]$cat.Current.NativeWindowHandle,0x101,[intptr]40,[intptr]1)
        Start-Sleep -Milliseconds 120
        if(!(FindControl 'NOV  5') -or !(FindControl 'EXH  13')){throw 'Difficulty filter failed'}
        $grade=FindControl '全部等级'
        $gradeHandle=[intptr]$grade.Current.NativeWindowHandle
        for($i=1;$i -le 5;$i++){
            $null=[VoltexWindowTest]::SendMessage($gradeHandle,0x100,[intptr]40,[intptr]1)
            $null=[VoltexWindowTest]::SendMessage($gradeHandle,0x101,[intptr]40,[intptr]1)
            if($i -eq 1 -and !(FindControl '没有匹配的曲目，试试其他关键词或难度。')){throw 'Empty filtered result failed'}
        }
        if(!(FindControl 'NOV  5')){throw 'Matched level and difficulty expected'}
        $plate=FindControl 'EXH  13'
        if(!$plate){throw 'Level filter hid alternative chart'}
        Press 'EXH  13'
        Press '演示谱面';WaitForShutter
        if(!(FindControl '暂停') -or (FindControl '本地曲库')){throw 'Song did not open in workbench'}
        if($Maximized -and (Description (FindControl '本局概览')) -notmatch 'EXH 13'){throw 'Preview did not open the chosen alternative chart'}
        AssertWindowButtons 'replay'
        CheckTrackFullscreen $false
        Press '暂停';Start-Sleep -Milliseconds 120
        if(!(FindControl '播放')){throw 'Song pause failed'}
        if($TestGameView){
            $gamePreview=FindControl '游戏画面回放'
            $inputPreview=FindControl '独立实际按键副轨'
            if(!$gamePreview -or $inputPreview){throw "Expected game preview without an input track. Game=$([bool]$gamePreview) Input=$([bool]$inputPreview) Workbench=$([bool](FindControl '谱面与实际按键双轨'))"}
            Press '设置'
            if(!(FindControl '谱面演示设置') -or (FindControl '回放轨道') -or (FindControl '显示 S-CRITICAL') -or (FindControl '不显示 S-CRITICAL') -or (FindControl '打开悬浮窗')){throw 'Unexpected preview settings'}
            if((Get-Content -LiteralPath (Join-Path $testProfile 'replay-speed.txt'))[0] -ne 'manual' -or (Test-Path (Join-Path $testProfile 'preview-speed.txt'))){throw 'Replay speed leaked into preview'}
            if(FindControl '工作台斜轨'){throw 'Retired perspective preview is still selectable'}
            StepView '演示轨道' 38
            if((Get-Content -LiteralPath (Join-Path $testProfile 'workspace-options.txt'))[2] -ne '0'){throw 'Straight preview was not persisted'}
            if((FindControl '游戏画面回放') -or !(FindControl '谱面与实际按键双轨')){throw 'Straight preview did not select the workbench renderer'}
            StepView '演示轨道' 40
            if(!(FindControl '游戏画面回放') -or (Get-Content -LiteralPath (Join-Path $testProfile 'workspace-options.txt'))[2] -ne '2'){throw 'Game preview did not return directly from straight view'}
            Press '收起设置'
        }
        Press '本地选曲';WaitForShutter
        AssertWindowButtons 'song select after replay'
        if($TestPreview){
            $pick=FindControl '片段演示'
            if(!$pick -or (FindControl '游戏内练习') -or (FindControl '手台试打')){throw 'Unexpected gameplay entry in library'}
            $null=[VoltexWindowTest]::PostMessage([intptr]$pick.Current.NativeWindowHandle,0xf5,0,0)
            $dialog=$null
            for($i=0;$i -lt 40 -and !$dialog;$i++){
                Start-Sleep -Milliseconds 100
                $dialog=FindControl '演示此段'
            }
            if(!$dialog -or (FindControl '游戏内片段练习') -or (FindControl '应用到游戏') -or (FindControl '切到游戏')){throw 'Expected a local-only preview range picker'}
            $null=[VoltexWindowTest]::PostMessage([intptr]$dialog.Current.NativeWindowHandle,0xf5,0,0)
            Start-Sleep -Milliseconds 450
            if(!(FindControl '暂停')){throw 'Segment preview did not start'}
            Press '暂停';Press '本地选曲';WaitForShutter
        }
    }
    if(FindControl '键盘试打'){throw 'Keyboard play is still available'}
    if((FindControl '控制器试打') -or (FindControl '连接 spice2x')){throw 'Workbench still exposes local gameplay'}

    $null=$studio.CloseMainWindow(); if(!$studio.WaitForExit(4000)){throw 'Studio did not exit'}
    Write-Output "PASS: mode-specific settings, replay, wheel seek, filter and alternative difficulty, preview. Maximized=$Maximized Preview=$TestPreview Library=$TestLibrary"
}finally{
    if(!$studio.HasExited){$null=$studio.CloseMainWindow();$null=$studio.WaitForExit(4000)};$studio.Dispose()
    if($testProfile -and (Test-Path -LiteralPath $testProfile)){
        $takes=Join-Path $testProfile 'Replays'
        if(Test-Path -LiteralPath $takes){
            Get-ChildItem -LiteralPath $takes -Filter '*.take' -File | ForEach-Object {Remove-Item -LiteralPath $_.FullName}
            if(!(Get-ChildItem -LiteralPath $takes)){[IO.Directory]::Delete($takes)}
        }
        foreach($name in @('last-take.csv','speed.txt','judgment.txt','input-side.txt','replay-speed.txt','preview-speed.txt','workspace-options.txt')){$f=Join-Path $testProfile $name;if(Test-Path -LiteralPath $f){Remove-Item -LiteralPath $f}}
        if(!(Get-ChildItem -LiteralPath $testProfile)){[IO.Directory]::Delete($testProfile)}
    }
}
