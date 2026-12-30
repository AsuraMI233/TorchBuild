param(
    [Parameter(Mandatory=$true)][string]$Artifacts,
    [switch]$Test,
    [string]$RustTargetDir=(Join-Path $env:LOCALAPPDATA 'TorchBuild\gnu\build\talent-budget-v1')
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$target='x86_64-pc-windows-gnu'
$toolchain="stable-$target"
$targetDir=[IO.Path]::GetFullPath($RustTargetDir)
if($targetDir -match '[^\x00-\x7F]'){throw 'GNU needs an ASCII intermediate path. Set -RustTargetDir.'}
$manifest=Join-Path $root 'rust/torchbuild-core/Cargo.toml'
$cargoArgs=@("--manifest-path",$manifest,"--target",$target,"--target-dir",$targetDir,"--offline","--locked")
$dll='tli_talent_budget_v1.dll'
$oldPath=$env:PATH
$oldCargo=$env:CARGO_HOME
$oldRustup=$env:RUSTUP_HOME
try {
    $prepared=Join-Path $env:LOCALAPPDATA 'TorchBuild\gnu'
    if(!$env:CARGO_HOME -and (Test-Path -LiteralPath (Join-Path $prepared 'cargo/bin/cargo.exe'))){
        $env:CARGO_HOME=Join-Path $prepared 'cargo'
    }
    if(!$env:RUSTUP_HOME -and (Test-Path -LiteralPath (Join-Path $prepared 'rustup'))){
        $env:RUSTUP_HOME=Join-Path $prepared 'rustup'
    }
    if($env:CARGO_HOME){$env:PATH="$(Join-Path $env:CARGO_HOME 'bin');$oldPath"}
    if($Test){
        & cargo "+$toolchain" test @cargoArgs
        if($LASTEXITCODE -ne 0){throw 'Rust tests failed'}
    }
    & cargo "+$toolchain" build --release @cargoArgs
    if($LASTEXITCODE -ne 0){throw 'Rust build failed'}
    $library=Join-Path $targetDir "$target/release/$dll"
    & py (Join-Path $PSScriptRoot 'reference.py') --dll $library
    if($LASTEXITCODE -ne 0){throw 'Python reference or DLL verification failed'}
    $damageArgs=@((Join-Path $root 'tools/dps/check_oracle.py'),'--dll',$library)
    if($Test){$damageArgs+='--test-oracle'}
    & py -B @damageArgs
    if($LASTEXITCODE -ne 0){throw 'DPS oracle or DLL verification failed'}
    $survivalArgs=@((Join-Path $root 'tools/survival/check_oracle.py'),'--dll',$library)
    if($Test){$survivalArgs+='--test-oracle'}
    & py -B @survivalArgs
    if($LASTEXITCODE -ne 0){throw 'Survival oracle or DLL verification failed'}
    $ready=New-Item -ItemType Directory -Force -Path (Join-Path $Artifacts 'native')
    Copy-Item -LiteralPath $library -Destination $ready.FullName
    if($Test){
        $stub=Join-Path $root 'rust/torchbuild-core/tests/backend_fixture.rs'
        foreach($mode in 'incompatible','unavailable'){
            $tempDll=Join-Path $targetDir "$mode/$dll"
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $tempDll) | Out-Null
            & rustc "+$toolchain" --target $target --edition 2021 --crate-type cdylib --cfg $mode $stub -o $tempDll
            if($LASTEXITCODE -ne 0){throw "Rust $mode test fixture failed"}
            $dir=New-Item -ItemType Directory -Force -Path (Join-Path $Artifacts $mode)
            Copy-Item -LiteralPath $tempDll -Destination $dir.FullName
        }
    }
} finally {
    $env:PATH=$oldPath
    $env:CARGO_HOME=$oldCargo
    $env:RUSTUP_HOME=$oldRustup
}
