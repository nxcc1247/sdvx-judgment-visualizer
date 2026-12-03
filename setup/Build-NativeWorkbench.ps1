param([string]$Zig='zig',[string]$SdkHeader)
$ErrorActionPreference='Stop'
$revision='37f947b57f36afc93ac8126561855d2b1fbc3597'
$work=Join-Path ([IO.Path]::GetTempPath()) ('voltex-native-build-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
$header=Join-Path $work 'spicesdk.h'
if($SdkHeader){[IO.File]::Copy((Resolve-Path -LiteralPath $SdkHeader).Path,$header)}
else{Invoke-WebRequest -UseBasicParsing "https://raw.githubusercontent.com/spice2x/spice2x.github.io/$revision/src/spice2x/sdk/include/spicesdk.h" -OutFile $header}
if((Get-FileHash -LiteralPath $header).Hash -ne '1E292D9ECE962F91D1020FF79381EADA06CCD5736A9F0F69496F25DFAB2D2109'){throw 'Unexpected SDK header.'}
$out=Join-Path $work 'VoltexNativeWorkbench.dll'
& $Zig cc -O2 -s -shared -target x86_64-windows-gnu -I $work (Join-Path $PSScriptRoot 'native/WorkbenchOverlay.c') -o $out -luser32 -ld3d9
if($LASTEXITCODE){throw 'Native workbench build failed.'}
[IO.File]::Copy($out,(Join-Path $PSScriptRoot 'VoltexNativeWorkbench.dll'),$true)
