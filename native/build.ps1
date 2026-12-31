param([switch]$Test,[switch]$Rust,[switch]$GameData,[string]$RustTargetDir,[string]$PackageDir)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $exe='TorchBuild-2.22.1.exe'
    $artifacts=Join-Path (Get-Location).Path '.test/interop'
    $dll='tli_talent_budget_v1.dll'
    $gameDataDb=Join-Path (Get-Location).Path '.test/game-data/heroes.sqlite'
    $patchesDb=Join-Path (Get-Location).Path '.test/game-data/patches.sqlite'
    if($GameData){
        if($Test){
            & py -B -m unittest discover -s tools/game_data -p 'test_*.py'
            if($LASTEXITCODE -ne 0){throw 'Game data Python tests failed'}
            & py -B tools/game_data/catalog.py --db $gameDataDb package
            if($LASTEXITCODE -ne 0){throw 'Game data packaging failed'}
            & py -B tools/game_data/patches.py --db $patchesDb package
            if($LASTEXITCODE -ne 0){throw 'Patch catalog packaging failed'}
        }
    }
    if($Rust){
        $interop=@{Artifacts=$artifacts;Test=$Test}
        if($RustTargetDir){$interop.RustTargetDir=$RustTargetDir}
        & .\tools\talent_budget\build.ps1 @interop
    }
    $options=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll',
        '/win32manifest:desktop\app.manifest','/win32icon:desktop\TorchBuild.ico',
        '/resource:native\portraits.zip,portraits.zip','/resource:native\Theme.xaml,Theme.xaml','/resource:native\catalog.gz,catalog.gz',
        '/r:System.IO.Compression.dll','/resource:native\items.zip,items.zip',
        '/resource:native\pactspirits.gz,pactspirits.gz','/resource:native\destinies.gz,destinies.gz',
        '/resource:native\steam-ids.json,steam-ids.json','/resource:native\public-guide-ids.json,public-guide-ids.json',
        '/resource:tools\game_data\patches-ss13-ss14.json,patches.json',
        '/resource:native\mechanics.json,mechanics.json','/resource:native\hero.gz,hero.gz','/resource:native\traits.zip,traits.zip')
    foreach($lib in 'PresentationCore','PresentationFramework','WindowsBase'){
        $options+="/r:$framework\WPF\$lib.dll"
    }
    $options+="/r:$framework\System.Xaml.dll"
    foreach($atlas in 'rehan','heroes','gear'){$options+="/resource:assets\$atlas.png,$atlas.png"}
    if($Test){
        New-Item -ItemType Directory -Force -Path .test | Out-Null
        $options+='/resource:tools\talent_budget\golden.csv,talent-budget-golden.csv'
        $options+='/resource:tools\dps\golden.csv,dps-golden.csv'
        $options+='/resource:tools\survival\golden.csv,survival-golden.csv'
        $options+=@('/target:exe','/define:TEST','/out:.test\NativeTest.exe')
    }else{
        if($PackageDir -or $Rust -or $GameData){
            $package=if($PackageDir){$PackageDir}elseif($Rust -and $GameData){'dist/survivability'}elseif($Rust){'dist/interop'}else{'dist/game-data'}
            New-Item -ItemType Directory -Force -Path $package | Out-Null
            $exe=Join-Path $package $exe
        }
        if($GameData){
            $catalogDir=New-Item -ItemType Directory -Force -Path (Join-Path $package 'data')
            $catalogPath=Join-Path $catalogDir.FullName 'heroes.sqlite'
            & py -B tools/game_data/catalog.py --db $catalogPath package
            if($LASTEXITCODE -ne 0){throw 'Game data release packaging failed'}
            & py -B tools/game_data/patches.py --db (Join-Path $catalogDir.FullName 'patches.sqlite') package
            if($LASTEXITCODE -ne 0){throw 'Patch catalog release packaging failed'}
        }
        $options+=@('/target:winexe',"/out:$exe")
    }
    & "$framework\csc.exe" @options 'native\*.cs'
    if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
    if($Test){
        $modes=@('managed')
        if($Rust){$modes+=@('native','incompatible','unavailable')}
        foreach($mode in $modes){
            $folder=New-Item -ItemType Directory -Force -Path (Join-Path $artifacts $mode)
            if($mode -eq 'managed' -and (Test-Path -LiteralPath (Join-Path $folder.FullName $dll))){
                throw "Remove the unexpected DLL from the isolated managed test directory $folder"
            }
            $variant=if($GameData){'with-catalog'}else{'without-catalog'}
            $runDir=New-Item -ItemType Directory -Force -Path (Join-Path $folder.FullName $variant)
            $testExe=Join-Path $runDir.FullName 'NativeTest.exe'
            $dataFolder=Join-Path $runDir.FullName 'data'
            if($mode -ne 'managed'){Copy-Item -LiteralPath (Join-Path $folder.FullName $dll) -Destination $runDir.FullName}
            $testArgs=@($mode)
            if($GameData){
                New-Item -ItemType Directory -Force -Path $dataFolder | Out-Null
                Copy-Item -LiteralPath $gameDataDb -Destination (Join-Path $dataFolder 'heroes.sqlite')
                Copy-Item -LiteralPath $patchesDb -Destination (Join-Path $dataFolder 'patches.sqlite')
                $testArgs+='--game-data'
            }
            Copy-Item -LiteralPath .\.test\NativeTest.exe -Destination $testExe
            & $testExe @testArgs
            if($LASTEXITCODE -ne 0){throw "Tests failed ($mode)"}
        }
    }else{
        if($Rust){Copy-Item -LiteralPath (Join-Path $artifacts "native/$dll") -Destination (Split-Path -Parent $exe)}
        Get-Item -LiteralPath $exe | Select-Object FullName,Length
    }
} finally {Pop-Location}
