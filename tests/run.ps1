param([string[]]$Music, [int]$SpicePort, [string]$ControllerFile, [string]$LibraryRoot, [switch]$AutoGame, [switch]$AutoGrades, [switch]$PracticeSlot, [string]$PracticeLibrary,[switch]$LiveGuard,[string]$StageLibrary,[string]$BackgroundLibrary,[string]$BindingLibrary)
$ErrorActionPreference='Stop'
$project=Split-Path $PSScriptRoot
$testDir=Join-Path ([IO.Path]::GetTempPath()) ('voltex-verify-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $testDir
try {
    $exe=Join-Path $testDir 'Verify.exe'
    $winmeta=@('Foundation','Globalization','Media','Graphics','Storage') | ForEach-Object {"/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd"}
    $facade=Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Runtime" -Filter System.Runtime.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName
    $sources=@('Model','StudioLog','SoftwareSettings','Maintenance','LaneCamera','PreviewChain','ReplayChain','ReplayLasers','LaserJudgment','PreviewHighway','GamePicture','WorkspaceGuard','GameWorkspace','NativeDeskSession','PracticeDialog','GameSkin','GameUi','GameControls','GameDialog','Motion','Readers','Spice','Display','Controller','Installation','Library','SongAudio','LocalTakes','AutoTake','LaneSpeedHud','GameSpeed','GameRecorder','GameGrades','GameChartTrace','PracticeChart','PracticeAudio','PracticeSlot','GlNative','GameScene','GameView','StageScene','StageBindings','StageMovie','StagePlayback','StageTimeline','StagePhysics','LiveModel','Cubism') | ForEach-Object { Join-Path $project "src\$_.cs" }
    Copy-Item -LiteralPath (Join-Path $project 'NAudio.dll') -Destination $testDir
    $vb=Get-ChildItem -LiteralPath (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\Microsoft.VisualBasic') -Filter Microsoft.VisualBasic.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @winmeta "/r:$facade" /nologo /utf8output /codepage:65001 /optimize+ "/out:$exe" /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Security.dll "/r:$vb" "/r:$testDir\NAudio.dll" @sources (Join-Path $project 'setup/LoopbackFilter.cs') (Join-Path $PSScriptRoot 'Verify.cs')
    if($LASTEXITCODE){throw 'Test compilation failed.'}
    if($BindingLibrary){& $exe --binding-library $BindingLibrary}elseif($BackgroundLibrary){& $exe --background-library $BackgroundLibrary}elseif($StageLibrary){& $exe --stage-library $StageLibrary}elseif($LiveGuard){& $exe --live-guard}elseif($PracticeLibrary){& $exe --practice-library $PracticeLibrary $testDir}elseif($PracticeSlot){& $exe --practice-slot $testDir}elseif($AutoGrades){& $exe --auto-grades $testDir}elseif($AutoGame){& $exe --auto-game $testDir}elseif($LibraryRoot){& $exe --library $LibraryRoot}elseif($ControllerFile){& $exe --controller $ControllerFile}elseif($SpicePort){& $exe --spice $SpicePort}else{& $exe $testDir @Music}
    if($LASTEXITCODE){throw 'Verification failed.'}
} finally {
    $absolute=[IO.Path]::GetFullPath($testDir)
    if(([IO.Path]::GetDirectoryName($absolute) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')) -and ([IO.Path]::GetFileName($absolute) -match '^voltex-verify-[0-9a-f]{32}$')){
        Remove-Item -LiteralPath $absolute -Recurse -Force
    }
}
