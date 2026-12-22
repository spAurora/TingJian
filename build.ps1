[CmdletBinding()]
param([switch]$Installer, [switch]$Test)
$ErrorActionPreference = 'Stop'
$cache = Join-Path $PSScriptRoot '.cache'
$stage = Join-Path $PSScriptRoot 'build'
$app = Join-Path $stage 'app'
$engine = Join-Path $app 'Engine'
$dist = Join-Path $PSScriptRoot 'dist'
if (Test-Path $app) { throw 'Move or remove the previous build/app folder before rebuilding.' }
New-Item -ItemType Directory -Force -Path $cache,$stage,$dist | Out-Null

function Expand-Verified($name, $url, $sha, $strip = 0) {
    $file = Join-Path $cache $name
    $out = Join-Path $stage ([IO.Path]::GetFileNameWithoutExtension($name))
    if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $sha) {
        Write-Host "Downloading $name"
        & curl.exe -fsSL --retry 3 --connect-timeout 30 -H 'Accept: application/octet-stream' $url -o "$file.part"
        if ($LASTEXITCODE -or (Get-FileHash "$file.part").Hash -ne $sha) { throw "Download or SHA-256 check failed: $name" }
        Move-Item -LiteralPath "$file.part" -Destination $file -Force
    }
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    & tar.exe -xf $file -C $out --strip-components $strip
    if ($LASTEXITCODE) { throw "Extraction failed: $name" }
    return $out
}

$nuget = 'https://api.nuget.org/v3-flatcontainer'
$assets = 'https://api.github.com/repos/k2-fsa/sherpa-onnx/releases/assets'
$managed = Expand-Verified sherpa.zip "$nuget/org.k2fsa.sherpa.onnx/2.0.4/org.k2fsa.sherpa.onnx.2.0.4.nupkg" '899d99b2d6dac47490771872c9317238077fd2a931b2df705d82620ee820687d'
$native = Expand-Verified native.zip "$nuget/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg" '0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d'
$audio = Expand-Verified audio.zip "$nuget/naudio/1.10.0/naudio.1.10.0.nupkg" 'e4a80eed41dad794695f9c114432de4667d20bdfa80825aa94d159708cf29217'
$xasr = Expand-Verified 460927283.tar.bz2 "$assets/460927283" '8a6fca056e1a342546edd78be4d50274e2c01898e7b8ae8fc336f6410319c399' 1
$qwen = Expand-Verified 390698077.tar.bz2 "$assets/390698077" '393f8a14e2f5fb96746aaab342997a40641001fbd5bf9592a080a8329178ee96' 1
if ($Installer) {
    $inno = Expand-Verified inno.zip "$nuget/tools.innosetup/7.1.1/tools.innosetup.7.1.1.nupkg" '116cc1548c861f2f9bb9aef9b3017ed834e49804b6435853a8b6ba2e8f76ba67'
}

New-Item -ItemType Directory -Path "$engine\model","$engine\qwen\tokenizer","$engine\Source" -Force | Out-Null
Copy-Item "$PSScriptRoot\LICENSE","$PSScriptRoot\docs\使用说明.txt" $app
Copy-Item "$PSScriptRoot\licenses" $engine -Recurse
foreach ($f in 'Build.ps1','app.ico','Engine.cs','Refine.cs','Pipeline.cs','Main.cs','Main.xaml') {
    Copy-Item "$PSScriptRoot\src\$f" "$engine\Source"
}
Copy-Item "$audio\lib\net35\NAudio.dll" "$engine\Source"
Copy-Item "$managed\lib\net45\sherpa-onnx.dll" $engine
Copy-Item "$native\runtimes\win-x64\native\*.dll" $engine
foreach ($f in 'encoder.int8.onnx','decoder.onnx','joiner.int8.onnx','tokens.txt') { Copy-Item "$xasr\$f" "$engine\model" }
foreach ($f in 'conv_frontend.onnx','encoder.int8.onnx','decoder.int8.onnx') { Copy-Item "$qwen\$f" "$engine\qwen" }
foreach ($f in 'merges.txt','tokenizer_config.json','vocab.json') { Copy-Item "$qwen\tokenizer\$f" "$engine\qwen\tokenizer" }
& "$engine\Source\Build.ps1"
if ($Test) { & "$PSScriptRoot\scripts\Smoke.ps1" -Engine $engine -Wav "$xasr\test_wavs\0.wav" }
if ($Installer) {
    Copy-Item "$PSScriptRoot\installer\Setup.iss" $stage -Force
    & "$inno\tools\ISCC.exe" /Qp "/O$dist" "$stage\Setup.iss"
    if ($LASTEXITCODE) { throw 'Inno Setup failed' }
    Get-FileHash "$dist\TingJian-1.1.0-Windows-x64.exe" | Format-List
}
