param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SourceDirectory,
    [string]$Zig
)
$ErrorActionPreference='Stop'
$revision='e38252b728ab6b3214d92e0bc789c85e32d42e32'
$build=New-Item -ItemType Directory (Join-Path $env:TEMP ('VoltexGrades-'+[guid]::NewGuid().ToString('N')))
$dest=(New-Item -Force -ItemType Directory $OutputDirectory).FullName
if (!$SourceDirectory) {
    $SourceDirectory=Join-Path $build.FullName 'provider'
    git clone -q https://github.com/Blasetvrt/sdvx_accuracy.git $SourceDirectory
    if ($LASTEXITCODE) {throw 'Could not fetch sdvx_accuracy'}
    git -C $SourceDirectory checkout -q --detach $revision
    if ($LASTEXITCODE) {throw 'Could not check out the supported provider revision'}
}
$provider=(Resolve-Path -LiteralPath $SourceDirectory).Path
$head=git -C $provider rev-parse HEAD
if ($LASTEXITCODE -or $head -ne $revision) {throw 'Unsupported sdvx_accuracy revision'}
git -C $provider diff --quiet HEAD -- sdvx_accuracy.cpp imgui spicesdk.h
if ($LASTEXITCODE) {throw 'The provider checkout contains local source edits'}
$source=[IO.File]::ReadAllText((Join-Path $provider 'sdvx_accuracy.cpp')).Replace("`r`n","`n")
function Insert-Bridge([string]$token,[string]$replacement) {
    if ($script:source.IndexOf($token) -lt 0 -or $script:source.IndexOf($token) -ne $script:source.LastIndexOf($token)) {
        throw "Unsupported provider source at $token"
    }
    $script:source=$script:source.Replace($token,$replacement)
}
$include=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'accuracy/WorkbenchGrades.inl'))
Insert-Bridge 'static bool is_readable(const void* ptr, size_t bytes = 8)' 'static bool is_readable(const void* ptr, size_t bytes = 8, MEMORY_BASIC_INFORMATION* region = nullptr)'
Insert-Bridge 'return (addr + bytes) <= region_end;' "if (addr >= region_end || bytes > region_end - addr) return false;`n    if (region) *region = mbi;`n    return true;"
Insert-Bridge 'static void load_chart_and_notes_locked(' ($include+"`nstatic void load_chart_and_notes_locked(")
$syncBegin='static void sync_referee_judgements_locked(void* referee) {'
Insert-Bridge $syncBegin ($syncBegin+"`n    workbench::ReadableRanges is_readable;")
Insert-Bridge 'g_state.last_world = world;' "workbench::begin();`n    g_state.last_world = world;"
Insert-Bridge 'g_state.current_time_sec = ref_now;' "g_state.current_time_sec = ref_now;`n        workbench::clock(ref_now);"
Insert-Bridge 'sync_referee_judgements_locked(referee);' "sync_referee_judgements_locked(referee);`n        if (g_state.stats.total_ticks == g_state.stats.judged_ticks) workbench::publish();"
Insert-Bridge "if (res) {`n        std::lock_guard<std::mutex> lock(g_state.mutex);" "if (res) {`n        std::lock_guard<std::mutex> lock(g_state.mutex);`n        workbench::publish();"
Insert-Bridge "g_state.in_result_scene = true;`n    }`n    log_msg" "g_state.in_result_scene = true;`n        workbench::publish();`n    }`n    log_msg"
# A repeated selection of the same difficulty may reuse the provider's world and vector addresses.
Insert-Bridge "g_state.in_result_scene = false;`n    }`n    log_msg" "g_state.in_result_scene = false;`n        g_state.last_world = nullptr;`n    }`n    log_msg"
# Chart load initialises the counts. Keep them exact when grades are revised or
# previously unknown ticks appear, without recounting the whole song every frame.
$assign='tk.grade = (r.grade <= 10) ? r.grade : 0;'
Insert-Bridge $assign ("const auto old_grade = tk.grade;`n                        "+$assign+"`n                        if (!old_grade && tk.grade) ++g_state.stats.judged_ticks;`n                        if (old_grade && !tk.grade) --g_state.stats.judged_ticks;")
Insert-Bridge 'size_t new_idx = g_state.ticks.size();' "++g_state.stats.judged_ticks;`n                        size_t new_idx = g_state.ticks.size();"
$endOfSync="    recompute_stats_locked();`n}`n`nusing WorldUpdateFn"
$counts=@'
    g_state.stats.total_ticks = static_cast<uint32_t>(g_state.ticks.size());
}

using WorldUpdateFn
'@
Insert-Bridge $endOfSync ($counts.Replace("`r`n","`n"))
# The workbench handles all presentation. Do not register the report HUD or its shortcuts.
Insert-Bridge 'if (g_spice_sdk.register_d3d9) {' 'if (false) {'
Insert-Bridge 'if (g_spice_sdk.add_toast) {' 'if (false) {'
$cpp=Join-Path $build.FullName 'WorkbenchGrades.cpp'
[IO.File]::WriteAllText($cpp,$source,[Text.UTF8Encoding]::new($false))
$sources=@($cpp)+@('imgui','imgui_draw','imgui_tables','imgui_widgets','imgui_impl_dx9') |
    ForEach-Object {if ($_ -eq $cpp){$_}else{Join-Path $provider "imgui/$_.cpp"}}
$output=Join-Path $build.FullName 'VoltexGradeProvider.dll'
Push-Location $build.FullName
try {
    if ($Zig) {
        & $Zig c++ -target x86_64-windows-gnu -std=c++20 -O2 -g0 -shared -DNOMINMAX -DWIN32_LEAN_AND_MEAN "-I$provider" "-I$provider/imgui" @sources -o $output -ld3d9 -luser32 -lgdi32 -limm32 -ldwmapi
    } else {
        & cl.exe /nologo /std:c++20 /EHsc /utf-8 /O2 /MT /DNOMINMAX /DWIN32_LEAN_AND_MEAN "/I$provider" "/I$provider/imgui" @sources /LD "/Fe:$output" /link d3d9.lib user32.lib gdi32.lib imm32.lib dwmapi.lib
    }
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $output)) {throw 'Grade provider build failed'}
    Copy-Item -LiteralPath $output -Destination $dest -Force
} finally {Pop-Location}
