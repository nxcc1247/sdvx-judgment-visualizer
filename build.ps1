$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$reference = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Microsoft.VisualBasic.dll'
if (!(Test-Path -LiteralPath $reference)) {
    $reference = Get-ChildItem -LiteralPath (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\Microsoft.VisualBasic') -Filter Microsoft.VisualBasic.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName
}
$shared = @('Model.cs','LaneCamera.cs','PreviewChain.cs','ReplayChain.cs','ReplayLasers.cs','LaserJudgment.cs','PreviewHighway.cs','Display.cs') | ForEach-Object { Join-Path $PSScriptRoot "src\$_" }
$icon = Join-Path $PSScriptRoot 'assets\logo\VoltexStudio.ico'
$common = @('/nologo','/optimize+','/platform:x64','/target:winexe','/utf8output','/codepage:65001','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',"/win32icon:$icon")
$overlay = Join-Path $PSScriptRoot 'VoltexOverlay.exe'
& $compiler @common "/out:$overlay" @shared (Join-Path $PSScriptRoot 'src\Overlay.cs')
if ($LASTEXITCODE) { throw 'Overlay build failed.' }
$studio = Join-Path $PSScriptRoot 'VoltexStudio.exe'
$winmeta=@('Foundation','Globalization','Media','Graphics','Storage') | ForEach-Object {"/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd"}
$facade=Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Runtime" -Filter System.Runtime.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName
$appSources = @('Studio.cs','StudioLog.cs','SoftwareSettings.cs','Maintenance.cs','StudioPage.cs','Readers.cs','Spice.cs','Controller.cs','Installation.cs','Library.cs','SongBrowser.cs','SongAudio.cs','LocalTakes.cs','AutoTake.cs','GameChartTrace.cs','LaneSpeedHud.cs','GameSpeed.cs','GameRecorder.cs','GameGrades.cs','WorkspaceGuard.cs','GameWorkspace.cs','NativeDeskSession.cs','NativeDesk.cs','GamePicture.cs','PracticeDialog.cs','PracticeChart.cs','PracticeAudio.cs','PracticeSlot.cs','GameSkin.cs','GlNative.cs','GameScene.cs','StageScene.cs','StageBindings.cs','StageMovie.cs','StagePlayback.cs','StageTimeline.cs','StagePhysics.cs','LiveModel.cs','Cubism.cs','GameView.cs','GameUi.cs','GameControls.cs','GameDialog.cs','ListDialogs.cs','ReplayData.cs','ReplayUi.cs','ShutterTransition.cs','Motion.cs','SongList.cs') | ForEach-Object { Join-Path $PSScriptRoot "src\$_" }
# Fingerprint shipped files so maintenance can leave edited and unrelated files alone.
$manifest=[IO.Path]::GetTempFileName()
try{
    $items=foreach($rel in [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'setup/package-files.txt'))){
        $path=Join-Path $PSScriptRoot $rel
        if($rel -ne 'VoltexStudio.exe' -and (Test-Path -LiteralPath $path -PathType Leaf)){
            $hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
            $hash+' '+$rel
            if([IO.Path]::GetExtension($rel) -in '.md','.c','.cs','.inl','.ps1','.cmd','.py','.svg','.txt','.csv','.gitignore' -or $rel -eq '.gitignore'){
                # Git ZIP downloads and Windows checkouts can use different line endings.
                $raw=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($path))
                $lf=$raw.Replace("`r`n","`n")
                $sha=[Security.Cryptography.SHA256]::Create()
                try{
                    foreach($text in @($lf,$lf.Replace("`n","`r`n"))){
                        $alternate=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','')
                        if($alternate -ne $hash){$alternate+' '+$rel}
                    }
                }finally{$sha.Dispose()}
            }
        }
    }
    [IO.File]::WriteAllLines($manifest,[string[]]$items,[Text.UTF8Encoding]::new($false))
& $compiler @common @winmeta "/resource:$manifest,VoltexStudio.Files" "/r:$facade" "/out:$studio" "/resource:$icon,VoltexStudio.ico" '/r:System.Web.Extensions.dll' '/r:System.Security.dll' "/r:$reference" "/r:$PSScriptRoot\NAudio.dll" @shared @appSources (Join-Path $PSScriptRoot 'setup/LoopbackFilter.cs')
if ($LASTEXITCODE) { throw 'Studio build failed.' }
}finally{Remove-Item -LiteralPath $manifest}
