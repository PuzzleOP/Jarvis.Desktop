# Run all deterministic checks from the project root. Real model checks are opt-in.
[CmdletBinding()]
param([switch]$Live)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
function Invoke-JarvisCheck {
    param([Parameter(Mandatory)][string]$Program,[string[]]$Arguments)
    & $Program @Arguments
    if($LASTEXITCODE -ne 0){throw "Failed ($LASTEXITCODE) running $Program $Arguments"}
}
Push-Location $PSScriptRoot
try {
    Invoke-JarvisCheck dotnet @('build','Jarvis.slnx','-c','Release','--nologo')
    Invoke-JarvisCheck dotnet @('test','Tests/Jarvis.Tests.csproj','-c','Release','--no-build','--logger','console;verbosity=minimal')
    Invoke-JarvisCheck dotnet @('run','--project','Checks','-c','Release','--no-build')
    Invoke-JarvisCheck python @('-B','-m','unittest','discover','-s','Tools','-p','test_*.py','-v')
    Invoke-JarvisCheck dotnet @('publish','Desktop','-c','Release','-r','win-x64','--self-contained','false','-o','artifacts/test-publish','--nologo')
    foreach($file in 'Jarvis.Desktop.exe','Jarvis.Core.dll','System.Speech.dll','Whisper.net.dll','NAudio.WinMM.dll','runtimes/win-x64/whisper.dll','PdfSharp.dll','UglyToad.PdfPig.dll','Tools/import_chatgpt.py','Tools/prepare_archive.py'){
        if(!(Test-Path -LiteralPath (Join-Path 'artifacts/test-publish' $file) -PathType Leaf)){throw "Missing published file $file"}
    }
    if($Live){Invoke-JarvisCheck dotnet @('run','--project','Checks','-c','Release','--no-build','--','--live-reference')}
    Write-Output 'All requested Jarvis checks passed.'
} finally {
    Pop-Location
}
