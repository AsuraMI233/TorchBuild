param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $options=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll',
        '/win32manifest:desktop\app.manifest','/win32icon:desktop\TorchBuild.ico',
        '/resource:native\portraits.zip,portraits.zip','/resource:native\Theme.xaml,Theme.xaml','/resource:native\catalog.gz,catalog.gz',
        '/r:System.IO.Compression.dll','/resource:native\items.zip,items.zip',
        '/resource:native\mechanics.json,mechanics.json','/resource:native\hero.gz,hero.gz','/resource:native\traits.zip,traits.zip')
    foreach($lib in 'PresentationCore','PresentationFramework','WindowsBase'){
        $options+="/r:$framework\WPF\$lib.dll"
    }
    $options+="/r:$framework\System.Xaml.dll"
    foreach($atlas in 'rehan','heroes','gear'){$options+="/resource:assets\$atlas.png,$atlas.png"}
    if($Test){
        New-Item -ItemType Directory -Force -Path .test | Out-Null
        $options+=@('/target:exe','/define:TEST','/out:.test\NativeTest.exe')
    }else{
        $options+=@('/target:winexe','/out:TorchBuild-2.4.exe')
    }
    & "$framework\csc.exe" @options 'native\*.cs'
    if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
    if($Test){
        & .\.test\NativeTest.exe
        if($LASTEXITCODE -ne 0){throw 'Tests failed'}
    }else{ Get-Item -LiteralPath 'TorchBuild-2.4.exe' | Select-Object FullName,Length }
} finally {Pop-Location}
