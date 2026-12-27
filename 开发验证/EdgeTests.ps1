param([switch]$Bulk)
$ErrorActionPreference='Stop'
$net='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $net 'csc.exe'
$draft=Split-Path -Parent $PSScriptRoot
$runner=Join-Path $draft '开发验证\EdgeTests.exe'
$log=Join-Path $PSScriptRoot ("检查记录\"+'扩展测试.log')
$win=@('/nologo','/codepage:65001','/utf8output','/r:System.Xaml.dll','/r:System.Windows.Forms.dll',"/r:$net\WPF\WindowsBase.dll","/r:$net\WPF\PresentationCore.dll","/r:$net\WPF\PresentationFramework.dll")
$files=@('Core.cs','Scanner.cs','DataDrives.cs','Shell.cs','BinMenu.cs','BinStore.cs','Guard.cs','App.cs','Details.cs','BinDetails.cs','Selection.cs','Rows.cs','DrivePicker.cs','AllDrives.cs','BatchSheet.cs',"/resource:Window.xaml,Window.xaml","/resource:Logo.xaml,Logo.xaml")
Push-Location -LiteralPath (Join-Path $draft '源码')
try{
  & $csc @win '/target:exe' '/define:TESTS' '/main:ClearDrive.EdgeTests' "/out:$runner" (Join-Path $PSScriptRoot 'EdgeTests.cs') @files
  if($LASTEXITCODE -ne 0){throw 'Build error'}
  if($Bulk){ & $runner bulk | Tee-Object -FilePath (Join-Path $PSScriptRoot ("检查记录\"+'批量测试.log')) }
  else{ & $runner | Tee-Object -FilePath $log }
  if($LASTEXITCODE -eq 2){throw 'Unexpected test failure'}
}finally{Pop-Location}

