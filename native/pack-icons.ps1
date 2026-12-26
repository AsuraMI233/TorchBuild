# Optional refresh on Windows with PowerShell 7 and WIC WebP. The regular build uses the local archive.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem,PresentationCore
$index=Join-Path $PSScriptRoot 'icons.json'
$set=Get-Content -LiteralPath $index -Raw -Encoding UTF8 | ConvertFrom-Json
$work=Join-Path (Split-Path $PSScriptRoot -Parent) '.test\icons'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$out=Join-Path $work 'items.zip'
if(Test-Path -LiteralPath $out){throw 'Archive already exists in .test/icons'}
$zip=[IO.Compression.ZipFile]::Open($out,[IO.Compression.ZipArchiveMode]::Create)
try {
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$index,'icons.json') | Out-Null
    for($i=0;$i -lt $set.urls.Count;$i++){
        $path=Join-Path $work "$i.webp"
        if(!(Test-Path -LiteralPath $path)){
            if($set.urls[$i] -notmatch '^https://cdn\.tlidb\.com/'){throw 'Invalid icon source'}
            Invoke-WebRequest -UseBasicParsing -Uri $set.urls[$i] -OutFile $path
        }
        $webp=[System.Windows.Media.Imaging.BitmapDecoder]::Create([uri]$path,[System.Windows.Media.Imaging.BitmapCreateOptions]::IgnoreImageCache,[System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
        $frame=$webp.Frames[0]
        if($frame.PixelWidth -le 8 -or $frame.PixelHeight -le 8){throw "Invalid image: $path"}
        $png=New-Object System.Windows.Media.Imaging.PngBitmapEncoder
        $png.Frames.Add($frame)
        $buffer=New-Object IO.MemoryStream
        $png.Save($buffer)
        $entry=$zip.CreateEntry("$i.png",[IO.Compression.CompressionLevel]::NoCompression).Open()
        try{$buffer.WriteTo($entry)}finally{$buffer.Dispose();$entry.Dispose()}
    }
} finally {$zip.Dispose()}
Copy-Item -LiteralPath $out -Destination (Join-Path $PSScriptRoot 'items.zip')
Get-Item -LiteralPath $out | Select-Object Name,Length
