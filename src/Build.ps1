# Close the desktop application before rebuilding in place, using Windows .NET Framework 4.8.
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try{
 $fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
 $compiler="$fx\csc.exe"
 & $compiler /nologo /platform:x64 /optimize+ /out:..\ListenCore.exe /r:..\sherpa-onnx.dll Engine.cs Refine.cs
 if($LASTEXITCODE){throw 'Engine build failed'}
 if(Test-Path ..\cuda\ListenCore.exe){ Copy-Item ..\ListenCore.exe ..\cuda\ListenCore.exe -Force }
 & $compiler /nologo /platform:x64 /target:winexe /optimize+ /out:..\..\听笺.exe /win32icon:app.ico /resource:Main.xaml,Main.xaml /resource:NAudio.dll,NAudio.dll /r:NAudio.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\PresentationFramework.dll" Main.cs Pipeline.cs
 if($LASTEXITCODE){throw 'Desktop build failed'}
} finally {Pop-Location}
