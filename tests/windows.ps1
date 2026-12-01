param([int]$StudioId, [string]$PreviewPng, [switch]$TestController, [switch]$TestLibrary, [switch]$Maximized)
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
}
'@
$null=[VoltexWindowTest]::SetThreadDpiAwarenessContext([intptr](-2))
$project=Split-Path $PSScriptRoot
$testProfile=$null
if($StudioId){$studio=Get-Process -Id $StudioId}else{
    $testProfile=Join-Path ([IO.Path]::GetTempPath()) ('voltex-window-'+[guid]::NewGuid().ToString('N'))
    $oldProfile=$env:VOLTEX_REPLAY_DIR
    try{$env:VOLTEX_REPLAY_DIR=$testProfile;$studio=Start-Process -FilePath (Join-Path $project 'VoltexStudio.exe') -PassThru}
    finally{$env:VOLTEX_REPLAY_DIR=$oldProfile}
}
$null=$studio.WaitForInputIdle(4000)
Start-Sleep -Milliseconds 250
$form=[Windows.Automation.AutomationElement]::FromHandle($studio.MainWindowHandle)
if($Maximized){$null=[VoltexWindowTest]::ShowWindow($studio.MainWindowHandle,3);if(![VoltexWindowTest]::IsZoomed($studio.MainWindowHandle)){throw "Window did not maximize"}}
function FindControl([string]$name) {
    $form.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name))
}
function Press([string]$name) {
    $b=FindControl $name
    if(!$b){throw "Missing control $name"}
    $reply=[intptr]::Zero
    if(![VoltexWindowTest]::SendMessageTimeout([intptr]$b.Current.NativeWindowHandle,0xF5,[intptr]::Zero,[intptr]::Zero,2,6000,[ref]$reply)){throw "Window stopped responding at $name"}
}
function Snapshot([intptr]$handle,[string]$path) {
    $r=[VoltexWindowTest+Rect]::new();$null=[VoltexWindowTest]::GetWindowRect($handle,[ref]$r)
    $bmp=[Drawing.Bitmap]::new($r.Right-$r.Left,$r.Bottom-$r.Top);$g=[Drawing.Graphics]::FromImage($bmp);$dc=$g.GetHdc()
    try {if(![VoltexWindowTest]::PrintWindow($handle,$dc,2)){throw 'PrintWindow failed'}} finally {$g.ReleaseHdc($dc);$g.Dispose()}
    try {$bmp.Save($path,[Drawing.Imaging.ImageFormat]::Png)}finally{$bmp.Dispose()}
}
try {
    if($TestLibrary){
        for($i=0;$i -lt 60 -and !(FindControl 'ALBIDA Powerless Mix');$i++){Start-Sleep -Milliseconds 100}
        if(!(FindControl 'ALBIDA Powerless Mix')){throw 'Expected installed ALBIDA chart in the song library'}
        $controls=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
        $edit=$controls | Where-Object {$_.Current.ClassName -like '*WindowsForms10.EDIT*'} | Select-Object -First 1
        $null=[VoltexWindowTest]::SetText([intptr]$edit.Current.NativeWindowHandle,12,[intptr]::Zero,'Powerless 0001')
        Start-Sleep -Milliseconds 180
        $names=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {$_.Current.Name}
        if(!($names -match '^1 / \d+ 首$')){throw 'Multiword music search failed'}
        $cat=FindControl '全部难度'
        $null=[VoltexWindowTest]::SendMessage([intptr]$cat.Current.NativeWindowHandle,0x100,[intptr]40,[intptr]1)
        $null=[VoltexWindowTest]::SendMessage([intptr]$cat.Current.NativeWindowHandle,0x101,[intptr]40,[intptr]1)
        Start-Sleep -Milliseconds 120
        if(!(FindControl 'NOV  5') -or (FindControl 'EXH  13')){throw 'Difficulty filter failed'}
        $grade=FindControl '全部等级'
        $gradeHandle=[intptr]$grade.Current.NativeWindowHandle
        for($i=1;$i -le 5;$i++){
            $null=[VoltexWindowTest]::SendMessage($gradeHandle,0x100,[intptr]40,[intptr]1)
            $null=[VoltexWindowTest]::SendMessage($gradeHandle,0x101,[intptr]40,[intptr]1)
            if($i -eq 1 -and !(FindControl '没有匹配的曲目，试试其他关键词或难度。')){throw 'Empty filtered result failed'}
        }
        if(!(FindControl 'NOV  5')){throw 'Matched level and difficulty expected'}
        Press '播放谱面';Start-Sleep -Milliseconds 700
        if(!(FindControl '暂停') -or (FindControl '本地曲库')){throw 'Song did not open in workbench'}
        Press '暂停';Start-Sleep -Milliseconds 120
        if(!(FindControl '播放')){throw 'Song pause failed'}
        Press '本地选曲';Start-Sleep -Milliseconds 400
        if($TestController){
            Press '手台试打';Start-Sleep -Milliseconds 800
            $names=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {$_.Current.Name}
            if(!($names -match '跟随音乐试打') -or !($names -match '已连接')){throw 'Controller-backed music practice failed'}
            $handle=[VoltexWindowTest]::Trackbar($studio.MainWindowHandle)
            if($handle -eq [intptr]::Zero){throw 'Missing practice playhead'}
            $start=[VoltexWindowTest]::SendMessage($handle,0x400,[intptr]::Zero,[intptr]::Zero).ToInt32()
            Start-Sleep -Milliseconds 550
            $end=[VoltexWindowTest]::SendMessage($handle,0x400,[intptr]::Zero,[intptr]::Zero).ToInt32()
            if($end -le $start){throw 'Practice playhead stopped advancing'}
            Press '结束试打';Start-Sleep -Milliseconds 150
            if(!(FindControl '播放')){throw 'End practice did not respond'}
            Press '本地选曲';Start-Sleep -Milliseconds 150
        }
    }
    if(FindControl '返回工作台'){Press '返回工作台'}
    Press '演示';Start-Sleep -Milliseconds 1680;Press '暂停';Start-Sleep -Milliseconds 130
    if(!(FindControl '播放')){throw 'Pause did not activate'}
    $range=[VoltexWindowTest]::Trackbar($studio.MainWindowHandle)
    $surface=[VoltexWindowTest]::TrackSurface($studio.MainWindowHandle)
    if($surface -eq [intptr]::Zero){throw 'Missing track surface'}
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
    $judge=FindControl '普通判定'
    if(!$judge){throw 'Missing judgment mode'}
    $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x100,[intptr]40,[intptr]1)
    $null=[VoltexWindowTest]::SendMessage([intptr]$judge.Current.NativeWindowHandle,0x101,[intptr]40,[intptr]1)
    if($testProfile -and (Get-Content -LiteralPath (Join-Path $testProfile 'judgment.txt')) -ne 'strict'){throw 'Strict setting did not persist'}
    if($testProfile){
        $side=FindControl '右侧'
        if(!$side){throw 'Missing input track side control'}
        $sideHandle=[intptr]$side.Current.NativeWindowHandle
        foreach($choice in @(@('Left',40),@('Hidden',40),@('Left',38),@('Right',38))){
            $null=[VoltexWindowTest]::SendMessage($sideHandle,0x100,[intptr]($choice[1]),[intptr]1)
            $null=[VoltexWindowTest]::SendMessage($sideHandle,0x101,[intptr]($choice[1]),[intptr]1)
            if((Get-Content -LiteralPath (Join-Path $testProfile 'input-side.txt')) -ne $choice[0]){throw 'Side choice did not persist'}
        }
    }
    $caption=FindControl 'HI-SPEED 倍率'
    if(!$caption){throw 'Game scroll mode missing'}
    $null=[VoltexWindowTest]::SendMessage([intptr]$caption.Current.NativeWindowHandle,0x100,[intptr]40,[intptr]1)
    $null=[VoltexWindowTest]::SendMessage([intptr]$caption.Current.NativeWindowHandle,0x101,[intptr]40,[intptr]1)
    if(!(FindControl '播放')){throw 'Paused scroll adjustment failed'}
    $null=[VoltexWindowTest]::SendMessage([intptr]$caption.Current.NativeWindowHandle,0x100,[intptr]38,[intptr]1)
    $null=[VoltexWindowTest]::SendMessage([intptr]$caption.Current.NativeWindowHandle,0x101,[intptr]38,[intptr]1)
    Start-Sleep -Milliseconds 100
    if($PreviewPng){Snapshot $studio.MainWindowHandle $PreviewPng}
    $prevFocus=[VoltexWindowTest]::GetForegroundWindow()
    Press '打开悬浮窗';Start-Sleep -Milliseconds 650
    $hwnd=[VoltexWindowTest]::FindWindow([intptr]::Zero,'SDVX 判定悬浮窗')
    if($hwnd -eq [IntPtr]::Zero){throw ('Missing overlay window: '+(($form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {$_.Current.Name}) -join ' / '))}
    $style=[VoltexWindowTest]::GetWindowLong($hwnd,-20)
    if(($style -band 0x08080028) -ne 0x08080028){throw 'HUD window styles'}
    if([VoltexWindowTest]::GetForegroundWindow() -ne $prevFocus){throw 'HUD stole foreground'}
    if([VoltexWindowTest]::SendMessage($hwnd,0x84,[intptr]::Zero,[intptr]::Zero).ToInt64() -ne -1){throw 'HUD hit test'}
    Press '关闭悬浮窗';Start-Sleep -Milliseconds 200
    if([VoltexWindowTest]::FindWindow([intptr]::Zero,'SDVX 判定悬浮窗') -ne [intptr]::Zero){throw 'HUD did not close'}
    if(FindControl '键盘试打'){throw 'Keyboard play is still available'}
    if($TestController){
        Press '控制器试打';Start-Sleep -Milliseconds 350
        $h=$studio.MainWindowHandle
        $null=[VoltexWindowTest]::PostMessage($h,0x100,[intptr]68,[intptr]1)
        $null=[VoltexWindowTest]::PostMessage($h,0x101,[intptr]68,[intptr]1)
        Start-Sleep -Milliseconds 120
        $names=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name}
        if(!($names -match '已连接') -or !($names -match '首组按键对时')){throw 'Controller unavailable or keyboard triggered the chart'}
        Press '结束试打';Start-Sleep -Milliseconds 130
    }
    Press '打开悬浮窗';Start-Sleep -Milliseconds 300
    $null=$studio.CloseMainWindow(); if(!$studio.WaitForExit(4000)){throw 'Studio did not exit'}
    Start-Sleep -Milliseconds 350
    if([VoltexWindowTest]::FindWindow([intptr]::Zero,'SDVX 判定悬浮窗') -ne [intptr]::Zero){throw 'Orphan HUD'}
    Write-Output "PASS: playback, wheel seek/fine seek, judgment setting, scroll speed, overlay pass-through and owner exit. Maximized=$Maximized Controller=$TestController Library=$TestLibrary"
}finally{
    if(!$studio.HasExited){$null=$studio.CloseMainWindow();$null=$studio.WaitForExit(4000)};$studio.Dispose()
    if($testProfile -and (Test-Path -LiteralPath $testProfile)){
        $takes=Join-Path $testProfile 'Replays'
        if(Test-Path -LiteralPath $takes){
            Get-ChildItem -LiteralPath $takes -Filter '*.take' -File | ForEach-Object {Remove-Item -LiteralPath $_.FullName}
            if(!(Get-ChildItem -LiteralPath $takes)){[IO.Directory]::Delete($takes)}
        }
        foreach($name in @('last-take.csv','speed.txt','judgment.txt','input-side.txt')){$f=Join-Path $testProfile $name;if(Test-Path -LiteralPath $f){Remove-Item -LiteralPath $f}}
        if(!(Get-ChildItem -LiteralPath $testProfile)){[IO.Directory]::Delete($testProfile)}
    }
}
