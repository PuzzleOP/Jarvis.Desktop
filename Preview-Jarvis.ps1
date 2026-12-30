# Windows development preview. No installer or startup task.
[CmdletBinding()]
param([switch]$Watch)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class JarvisPreviewPlacement {
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd,int state);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
}
'@
function Show-JarvisPreviewWindow([System.Diagnostics.Process]$App) {
    $screen=[System.Windows.Forms.Screen]::AllScreens | Sort-Object { $_.Bounds.Right } -Descending | Select-Object -First 1
    $area=$screen.WorkingArea
    $limit=[datetime]::UtcNow.AddSeconds(12)
    do {
        $App.Refresh()
        if($App.HasExited){throw 'Jarvis exited before the window opened.'}
        $handle=$App.MainWindowHandle
        if($handle -eq [IntPtr]::Zero){Start-Sleep -Milliseconds 160}
    } while($handle -eq [IntPtr]::Zero -and [datetime]::UtcNow -lt $limit)
    if($handle -eq [IntPtr]::Zero){throw 'No Jarvis window detected.'}
    $width=[Math]::Min(1320,$area.Width-64)
    $height=[Math]::Min(908,$area.Height-64)
    $x=[int]($area.Left+($area.Width-$width)/2)
    $y=[int]($area.Top+($area.Height-$height)/2)
    $null=[JarvisPreviewPlacement]::ShowWindow($handle,9)
    $null=[JarvisPreviewPlacement]::SetWindowPos($handle,[IntPtr]::Zero,$x,$y,$width,$height,0x0040)
    Start-Sleep -Milliseconds 350
    $actual=[System.Windows.Forms.Screen]::FromHandle($handle)
    if($actual.DeviceName -ne $screen.DeviceName -or [JarvisPreviewPlacement]::IsIconic($handle)){throw 'Could not verify rightmost display.'}
    Write-Output ("Jarvis visible on rightmost screen "+$actual.DeviceName)
}
function Get-JarvisSourceVersion {
    $files=foreach($project in 'Core','Desktop','Tools'){
        Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $project) -File |
            Where-Object { $_.Extension -in '.cs','.csproj','.xaml','.manifest','.py' }
    }
    $files+=Get-Item -LiteralPath (Join-Path $PSScriptRoot 'Directory.Build.props')
    ($files | Sort-Object FullName | ForEach-Object { $_.Name+'='+$_.LastWriteTimeUtc.Ticks }) -join '|'
}
function Start-JarvisPreviewBuild {
    param([string]$OutputRoot)
    $old=@(Get-Process -Name 'Jarvis.Desktop' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith((Join-Path $PSScriptRoot 'artifacts\'),[StringComparison]::OrdinalIgnoreCase) } |
        Sort-Object StartTime)
    $slot=0
    do {
        $destination=Join-Path $OutputRoot ("slot-"+$slot)
        $exe=Join-Path $destination 'Jarvis.Desktop.exe'
        $slot++
    } while($old | Where-Object { $_.Path -eq $exe })
    $log=Join-Path $OutputRoot 'build.log'
    & dotnet publish (Join-Path $PSScriptRoot 'Desktop') -c Release -r win-x64 --self-contained false -o $destination --nologo *> $log
    if($LASTEXITCODE -ne 0){throw "Preview build failed. See $log"}
    # Finish the build before asking any existing window to close. Only target this checkout.
    foreach($prior in $old){
        if($prior.HasExited){continue}
        try {
            $signal=[System.Threading.EventWaitHandle]::OpenExisting('Local\Jarvis.Desktop.Replace.'+$prior.Id)
            try { $null=$signal.Set() } finally { $signal.Dispose() }
        } catch [System.Threading.WaitHandleCannotBeOpenedException] {
            if(!$prior.HasExited -and !$prior.CloseMainWindow()){throw 'A prior Jarvis window could not close normally.'}
        }
        # Modal editors finish before their owner exits. No replacement opens while an old window remains.
        while(!$prior.WaitForExit(1000)){
            if(!$prior.Responding){throw 'Waiting for the previous window to respond. Retry the preview after it recovers.'}
        }
    }
    $newApp=Start-Process -FilePath $exe -WorkingDirectory $destination -WindowStyle Normal -ArgumentList '--preview' -PassThru
    $null=$newApp.WaitForInputIdle(10000)
    Show-JarvisPreviewWindow $newApp | Out-Host
    $newApp
}

$root=Join-Path $PSScriptRoot 'artifacts\live-preview'
$null=New-Item -ItemType Directory -Path $root -Force
$lockPath=Join-Path $root 'watch.lock'
$signalPath=Join-Path $root 'refresh.request'
try {
    $lock=[System.IO.File]::Open($lockPath,'OpenOrCreate','ReadWrite','None')
} catch [System.IO.IOException] {
    Set-Content -LiteralPath $signalPath -Value ([DateTime]::UtcNow.Ticks)
    Write-Output 'Requested a new build from the running preview.'
    return
}
try {
    $version=Get-JarvisSourceVersion
    $last=if(Test-Path -LiteralPath $signalPath){[IO.File]::ReadAllText($signalPath)}else{''}
    $app=Start-JarvisPreviewBuild $root
    if(!$Watch){return}
    while(!$app.HasExited){
        Start-Sleep -Milliseconds 950
        $next=Get-JarvisSourceVersion
        $refresh=if(Test-Path -LiteralPath $signalPath){[IO.File]::ReadAllText($signalPath)}else{''}
        if($version -eq $next -and $last -eq $refresh){continue}
        Start-Sleep -Milliseconds 1100
        if((Get-JarvisSourceVersion) -ne $next){continue}
        $version=$next
        $last=$refresh
        if($app.HasExited){break}
        try { $app=Start-JarvisPreviewBuild $root }
        catch { Write-Warning $_.Exception.Message }
    }
} finally {
    $lock.Dispose()
}
