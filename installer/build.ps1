param([string]$PackageDir='dist/torchbuild-2.22',[switch]$Test,[switch]$Live)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $csc=Join-Path $framework 'csc.exe'
    $version='2.22.0'
    $app='TorchBuild-2.22.exe'
    $package=(Resolve-Path -LiteralPath $PackageDir).Path
    $zip=Join-Path $package "TorchBuild-$version-win-x64.zip"
    $files=@($app,'tli_talent_budget_v1.dll','data/heroes.sqlite','data/patches.sqlite')
    if((Get-Item -LiteralPath (Join-Path $package $app)).VersionInfo.FileVersion -ne "$version.0"){throw 'Unexpected application FileVersion'}
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $temp="$zip.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $archive=[IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach($file in $files){
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $package $file),$file)
            }
        } finally {$archive.Dispose()}
        if(Test-Path -LiteralPath $zip){[IO.File]::Replace($temp,$zip,[NullString]::Value)}
        else {[IO.File]::Move($temp,$zip)}
    } finally {if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
    $digest=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $buildDir=(New-Item -ItemType Directory -Force -Path ".test/installer/run-$([guid]::NewGuid().ToString('N'))").FullName
    $metadata=Join-Path $buildDir 'package.txt'
    Set-Content -LiteralPath $metadata -Value @($version,$digest) -Encoding Ascii
    $launcher=Join-Path $package 'Launcher.exe'
    $setup=Join-Path $package 'Setup.exe'
    $options=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll',
        '/r:System.Net.Http.dll','/r:System.IO.Compression.dll','/r:System.Windows.Forms.dll')
    $shared=@('native\ReleasePackage.cs','native\WindowsInstall.cs')
    $shell=$options+@('/target:winexe','/win32manifest:desktop\app.manifest','/win32icon:desktop\TorchBuild.ico')
    & $csc @shell "/out:$launcher" @shared 'installer\ShellInstall.cs' 'installer\Launcher.cs'
    if($LASTEXITCODE -ne 0){throw 'Launcher compilation failed'}
    & $csc @shell "/out:$setup" "/resource:$metadata,package.txt" "/resource:$zip,package.zip" "/resource:$launcher,Launcher.exe" @shared 'installer\ShellInstall.cs' 'installer\Setup.cs'
    if($LASTEXITCODE -ne 0){throw 'Setup compilation failed'}
    Get-Item -LiteralPath $zip,$setup,$launcher | Select-Object Name,Length
    Write-Output "ZIP SHA-256 $digest"
    if($Test -or $Live){
        $harness=Join-Path $buildDir 'InstallTests.exe'
        & $csc @options '/target:exe' "/out:$harness" @shared 'installer\ShellInstall.cs' 'installer\InstallTests.cs'
        if($LASTEXITCODE -ne 0){throw 'Installer tests compilation failed'}
        if($Test){
            $previous=(Resolve-Path -LiteralPath 'dist/torchbuild-2.21').Path
            & $harness $setup $zip $previous
            if($LASTEXITCODE -ne 0){throw 'Installer tests failed'}
        }
        if($Live){
            & $harness '--latest'
            if($LASTEXITCODE -ne 0){throw 'Live GitHub check failed'}
        }
    }
} finally {Pop-Location}
