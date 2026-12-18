param([switch]$Preview)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$opts = @('/nologo','/optimize+','/codepage:65001','/r:System.Security.dll','/r:System.Web.Extensions.dll',"/r:$csc\WPF\PresentationCore.dll","/r:$csc\WPF\PresentationFramework.dll","/r:$csc\WPF\WindowsBase.dll",'/r:System.Xaml.dll','/resource:probe.py,probe.py','/resource:Main.xaml,Main.xaml')
if ($Preview) {
    & "$csc\csc.exe" @opts /define:PREVIEW /out:Preview.exe App.cs Connection.cs Figure.cs Cameras.cs Updates.cs Network.cs Version.cs
    if($LASTEXITCODE -eq 0) { .\Preview.exe }
} else {
    & "$csc\csc.exe" @opts /target:winexe /win32icon:Robot.ico /out:..\WLRobot.exe App.cs Connection.cs Figure.cs Cameras.cs Updates.cs Network.cs Version.cs
}
if($LASTEXITCODE -ne 0){throw "Build failed ($LASTEXITCODE)"}
if (!$Preview) {
    # Keep the original update asset and web SSH helper alongside the display-name build.
    $name = (Get-Item -LiteralPath '..\WLRobot.exe').VersionInfo.FileDescription
    Copy-Item -LiteralPath '..\WLRobot.exe' -Destination (Join-Path '..' ($name + '.exe')) -ErrorAction Stop
}
