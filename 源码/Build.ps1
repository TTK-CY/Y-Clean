[CmdletBinding()]
param([switch]$Check,[switch]$Preview)
$ErrorActionPreference='Stop'
$src=$PSScriptRoot
$folder=Split-Path -Parent $src
$test=Join-Path $folder '开发验证'
$net=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if(!(Test-Path -LiteralPath $net)){$net=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'}
$csc=Join-Path $net 'csc.exe'
$wpf=Join-Path $net 'WPF'
$common=@('/nologo','/codepage:65001','/utf8output','/optimize+','/debug-','/platform:anycpu','/r:System.Core.dll','/r:System.Xml.dll','/r:Microsoft.CSharp.dll')
$windows=@('/r:System.Xaml.dll','/r:System.Windows.Forms.dll',"/r:$wpf\WindowsBase.dll","/r:$wpf\PresentationCore.dll","/r:$wpf\PresentationFramework.dll")
$files=@('Core.cs','Scanner.cs','DataDrives.cs','Guard.cs','Shell.cs','BinMenu.cs','BinStore.cs')
$ui=@('App.cs','Rows.cs','Details.cs','BinDetails.cs','Selection.cs','DrivePicker.cs','AllDrives.cs','BatchSheet.cs','/resource:Window.xaml,Window.xaml','/resource:Logo.xaml,Logo.xaml','/win32manifest:App.manifest')
function Invoke-ClearDriveBuild([string[]]$CompilerArguments) {
  & $csc @CompilerArguments
  if($LASTEXITCODE -ne 0){throw 'Compilation failed.'}
}
Push-Location -LiteralPath $src
try {
    if(!(Test-Path -LiteralPath $test)){New-Item -ItemType Directory -Path $test | Out-Null}
    $iconBuild=Join-Path $test 'MakeIcon.exe'
    Invoke-ClearDriveBuild ($common+$windows+@("/out:$iconBuild",'/target:exe','MakeIcon.cs'))
    & $iconBuild 'Logo.xaml' 'App.ico'
    if($LASTEXITCODE -ne 0){throw 'Icon render failed.'}
    $exe=Join-Path $folder '逸清理.exe'
    Invoke-ClearDriveBuild ($common+$windows+@("/out:$exe",'/target:winexe','/win32icon:App.ico','/main:ClearDrive.AppEntry')+$ui+$files)
    Get-Item -LiteralPath $exe | Select-Object FullName,Length,LastWriteTime
    if($Check) {
        $runner=Join-Path $test 'UnitTests.exe'
        Invoke-ClearDriveBuild ($common+@("/out:$runner",'/define:TESTS',"/main:ClearDrive.TestSuite","$test\Tests.cs")+$files)
        & $runner
        if($LASTEXITCODE -ne 0){throw 'Tests failed.'}
        $flow=Join-Path $test 'Flow.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$flow",'/target:exe','/win32icon:App.ico','/main:ClearDrive.Flow','/define:TESTS',"$test\Flow.cs")+$ui+$files)
        & $flow
        if($LASTEXITCODE -ne 0){throw 'UI flow failed.'}
        $advice=Join-Path $test 'AdviceTests.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$advice",'/target:exe','/main:ClearDrive.AdviceTests','/define:TESTS',"$test\AdviceTests.cs")+$ui+$files)
        & $advice
        if($LASTEXITCODE -ne 0){throw 'Advice display tests failed.'}
        $drives=Join-Path $test 'DriveTests.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$drives",'/target:exe','/main:ClearDrive.DriveTests','/define:TESTS',"$test\DriveTests.cs")+$ui+$files)
        & $drives
        if($LASTEXITCODE -ne 0){throw 'Drive selection tests failed.'}
        $all=Join-Path $test 'AllDriveTests.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$all",'/target:exe','/main:ClearDrive.AllDriveTests','/define:TESTS',"$test\AllDriveTests.cs")+$ui+$files)
        & $all
        if($LASTEXITCODE -ne 0){throw 'All-drive tests failed.'}
        $selectionTests=Join-Path $test 'SelectionTests.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$selectionTests",'/target:exe','/main:ClearDrive.SelectionTests','/define:TESTS',"$test\DownloadTests.cs","$test\SelectionTests.cs","$test\BinTests.cs")+$ui+$files)
        & $selectionTests
        if($LASTEXITCODE -ne 0){throw 'Selection tests failed.'}
        $probe=Join-Path $test 'ScanProbe.exe'
        Invoke-ClearDriveBuild ($common+@("/out:$probe","$test\Probe.cs")+$files)
        & $probe
        if($LASTEXITCODE -ne 0){throw 'Scan failed.'}
    }
    if($Preview){
        $previewExe=Join-Path $test 'Preview.exe'
        Invoke-ClearDriveBuild ($common+$windows+@("/out:$previewExe",'/target:exe','/win32icon:App.ico','/main:ClearDrive.Preview',"/define:PREVIEW","$test\Preview.cs")+$ui+$files)
        & $previewExe
        if($LASTEXITCODE -ne 0){throw 'Preview failed.'}
    }
}finally{Pop-Location}
