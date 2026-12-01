param([int]$StudioId, [string]$PreviewPng)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class VoltexWindowTest {
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(IntPtr c,string t);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
'@
$project=Split-Path $PSScriptRoot
$studio=if($StudioId){Get-Process -Id $StudioId}else{Start-Process -FilePath (Join-Path $project 'VoltexStudio.exe') -PassThru}
$null=$studio.WaitForInputIdle(4000)
Start-Sleep -Milliseconds 250
$form=[Windows.Automation.AutomationElement]::FromHandle($studio.MainWindowHandle)
function FindControl([string]$name) {
    $form.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name))
}
function Press([string]$name) {
    $b=FindControl $name
    if(!$b){throw "Missing control $name"}
    $null=[VoltexWindowTest]::SendMessage([intptr]$b.Current.NativeWindowHandle,0xF5,[intptr]::Zero,[intptr]::Zero)
}
function Snapshot([intptr]$handle,[string]$path) {
    $r=[VoltexWindowTest+Rect]::new();$null=[VoltexWindowTest]::GetWindowRect($handle,[ref]$r)
    $bmp=[Drawing.Bitmap]::new($r.Right-$r.Left,$r.Bottom-$r.Top);$g=[Drawing.Graphics]::FromImage($bmp);$dc=$g.GetHdc()
    try {if(![VoltexWindowTest]::PrintWindow($handle,$dc,2)){throw 'PrintWindow failed'}} finally {$g.ReleaseHdc($dc);$g.Dispose()}
    try {$bmp.Save($path,[Drawing.Imaging.ImageFormat]::Png)}finally{$bmp.Dispose()}
}
try {
    Press '演示';Start-Sleep -Milliseconds 2100;Press '暂停';Start-Sleep -Milliseconds 130
    if(!(FindControl '播放')){throw 'Pause did not activate'}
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
    Press '键盘试打'; Start-Sleep -Milliseconds 100
    $h=$studio.MainWindowHandle
    $null=[VoltexWindowTest]::PostMessage($h,0x100,[intptr]68,[intptr]1)
    Start-Sleep -Milliseconds 35
    $null=[VoltexWindowTest]::PostMessage($h,0x101,[intptr]68,[intptr]1)
    Start-Sleep -Milliseconds 235
    $null=[VoltexWindowTest]::PostMessage($h,0x100,[intptr]74,[intptr]1)
    Start-Sleep -Milliseconds 40
    $null=[VoltexWindowTest]::PostMessage($h,0x101,[intptr]74,[intptr]1)
    Start-Sleep -Milliseconds 90
    $names=$form.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name}
    if(!($names -match 'BT-C\s+估算\s+[-+\d]+ ms')){throw ('Missing estimated hit. '+($names -join ' / '))}
    Press '结束试打';Start-Sleep -Milliseconds 100
    if(!(FindControl '保存本次估算记录…').Current.IsEnabled){throw 'Save disabled after input'}
    Press '打开悬浮窗';Start-Sleep -Milliseconds 300
    $null=$studio.CloseMainWindow(); if(!$studio.WaitForExit(4000)){throw 'Studio did not exit'}
    Start-Sleep -Milliseconds 350
    if([VoltexWindowTest]::FindWindow([intptr]::Zero,'SDVX 判定悬浮窗') -ne [intptr]::Zero){throw 'Orphan HUD'}
    Write-Output 'PASS: play/pause, keyboard to estimate, overlay open/close, pass-through, focus, owner exit.'
}finally{if(!$studio.HasExited){$null=$studio.CloseMainWindow()};$studio.Dispose()}
