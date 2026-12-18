$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$opts = @('/nologo','/optimize+','/codepage:65001','/r:System.Security.dll','/r:System.Web.Extensions.dll',"/r:$csc\WPF\PresentationCore.dll","/r:$csc\WPF\PresentationFramework.dll","/r:$csc\WPF\WindowsBase.dll",'/r:System.Xaml.dll','/resource:probe.py,probe.py')
& "$csc\csc.exe" @opts /define:LOCAL_TEST /main:Test /resource:Main.xaml,Main.xaml Test.cs App.cs Figure.cs Connection.cs Cameras.cs Updates.cs Network.cs Version.cs
if($LASTEXITCODE -ne 0){throw 'Test build failed'}
python -B test_probe.py
if($LASTEXITCODE -ne 0){throw 'Probe tests failed'}
python -B test_transport.py
if($LASTEXITCODE -ne 0){throw 'SSH test failed'}
