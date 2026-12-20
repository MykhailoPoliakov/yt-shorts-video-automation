# Windows x64. Download pinned tools into yt_automation only, not into PATH.
$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path -Parent $PSScriptRoot) 'Tools'
[void][IO.Directory]::CreateDirectory($root)
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
function Get-VerifiedMediaFile($name, $url, $hash) {
    $target = Join-Path $root $name
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $hash) { return $target }
    $partial = $target + '.part'
    $client = New-Object Net.WebClient
    try {
        $client.DownloadFile($url, $partial)
        if ((Get-FileHash -LiteralPath $partial).Hash -ne $hash) { throw "Checksum mismatch: $name" }
        Move-Item -LiteralPath $partial -Destination $target -Force
    } finally { $client.Dispose() }
    return $target
}
function Expand-KadrMediaBinary($path, $pattern, $rename) {
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.Name -match $pattern) {
                $name = if ($rename) { $rename } else { $entry.Name }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $root $name), $true)
            }
        }
    } finally { $zip.Dispose() }
}
$ff = Get-VerifiedMediaFile 'ff.zip' 'https://files.pythonhosted.org/packages/d9/07/73b19acba7237928a8199c5526d9370b842bf51db457c4cbe835d7d2b9cd/imageio_ffmpeg-0.8.2-py3-none-win_amd64.whl' 'c5d528e1daa9c17c71d7a600c31e1a0983ca739a20dd014159b2b7431b0b1ea7'
Expand-KadrMediaBinary $ff '^ffmpeg-.*\.exe$' 'ffmpeg.exe'
$whisper = Get-VerifiedMediaFile 'whisper.zip' 'https://github.com/ggml-org/whisper.cpp/releases/download/v1.8.2/whisper-bin-x64.zip' 'b1514ebc099765e39fa37eb780b92a140a94c86bb0b3b3d98226b38825979732'
Expand-KadrMediaBinary $whisper '^whisper-cli\.exe$|\.dll$' ''
$null = Get-VerifiedMediaFile 'ggml-base.bin' 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin' '60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe'
Write-Output "FFmpeg and whisper.cpp installed in $root"
