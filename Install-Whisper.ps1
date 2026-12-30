# Optional local English recognition for the desktop. No administrator access needed.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Join-Path $env:LOCALAPPDATA 'JarvisDesktop\Models'
$null=New-Item -ItemType Directory -Path $root -Force
$file=Join-Path $root 'ggml-small.en.bin'
$expected='c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d'
if(Test-Path -LiteralPath $file){
    if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected){
        throw 'The existing Whisper model differs from the expected file. Move it aside before installing.'
    }
    Write-Output 'English Whisper is installed and verified.'
    return
}
$url='https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-small.en.bin'
$temp=Join-Path $root ('speech-'+[guid]::NewGuid().ToString('N')+'.partial')
try {
    Write-Output 'Downloading Whisper small.en (488 MB).'
    curl.exe --proto '=https' --proto-redir '=https' --location --fail --retry 2 --max-time 1200 --output $temp $url
    if($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $expected){
        throw 'Whisper download failed verification.'
    }
    [IO.File]::Move($temp,$file)
    Write-Output 'English Whisper installed. Select it under Settings > Voice & dictation.'
} finally {
    if(Test-Path -LiteralPath $temp -PathType Leaf){Remove-Item -LiteralPath $temp}
}
