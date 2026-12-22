# TingJian 1.1.0 optional CUDA 13 support. No elevation, PATH or driver changes.
[CmdletBinding()]
param(
    [string]$AppDir = "$env:LOCALAPPDATA\Programs\TingJian",
    [string]$OfflineCache
)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitProcess) { throw '请使用 64 位 PowerShell。' }
$engine = (Resolve-Path -LiteralPath (Join-Path $AppDir 'Engine')).ProviderPath
foreach ($name in 'ListenCore.exe','sherpa-onnx.dll') {
    if (!(Test-Path -LiteralPath "$engine\$name" -PathType Leaf)) { throw '请先安装听笺 1.1.0，并指定正确的安装目录。' }
}
if (Test-Path -LiteralPath "$engine\cuda") { throw '已存在 Engine\cuda。为避免覆盖，请先退出听笺并移走旧组件。' }
if (Get-Process -Name '听笺' -ErrorAction SilentlyContinue) { throw '请先关闭听笺。' }
if (!(Test-Path "$env:windir\System32\nvcuda.dll")) { throw '未检测到 NVIDIA 驱动。通用版无需此组件。' }
Write-Host '仅适用于支持 CUDA 13 的 NVIDIA 显卡和驱动；还需 Microsoft Visual C++ x64 运行库。'
Write-Host 'NVIDIA 组件适用其各自的软件许可，不属于听笺 MIT 授权。请先阅读：'
Write-Host 'https://docs.nvidia.com/cuda/eula/  https://docs.nvidia.com/deeplearning/cudnn/latest/reference/eula.html'
if (!$OfflineCache) {
    if ((Read-Host '将从 GitHub 和 PyPI 下载约 2.1 GB。请确认有权使用上述组件并输入 Y 继续，其他输入取消') -ne 'Y') { return }
}
$work = Join-Path $engine ('cuda-stage-' + [guid]::NewGuid().ToString('N'))
$target = Join-Path $work 'runtime'
$assets = 'https://api.github.com/repos/k2-fsa/sherpa-onnx/releases/assets'
$packages = @(
    ,@('https://files.pythonhosted.org/packages/bc/0f/8982a363ab246d22876f3eb8baccce81f0da6304d39f86d63b67389c5457/nvidia_cublas-13.4.1.3-py3-none-win_amd64.whl', '7e7f780caf07bde7b36b0d25bdad29e8ccbacfc4b75066907bdb601af1e6d4aa')
    ,@('https://files.pythonhosted.org/packages/d5/29/cd9a6b112fd3f50042f1044784b996aa510adf8ee6d5c1b638125945f32f/nvidia_cuda_nvrtc-13.1.115-py3-none-win_amd64.whl', 'f3e2bade7aa27bffe59ea507a2d7dbe65cdf8cb4a8f545c781cd5e6c9e9f5a91')
    ,@('https://files.pythonhosted.org/packages/d7/c2/737165823dd0c7717d02faf892bd697f517dd017b9044e5d663f4e03b979/nvidia_cuda_runtime-13.1.80-py3-none-win_amd64.whl', '00db7158108d3ec7fe213fa78e2640d664b5b1b6b85485007dde29ccaa6abef6')
    ,@('https://files.pythonhosted.org/packages/78/39/21507455b1bca8b5702a9e9fc6ce73735f216f558dac2c9ede58e4d456b8/nvidia_cudnn_cu13-9.20.0.48-py3-none-win_amd64.whl', 'af8139732b99c0118be65ea5aac97f0d46018f8c552889e49d2fb0c6261a4a24')
    ,@('https://files.pythonhosted.org/packages/a4/7a/fb6ce0578677621f4388c0267d91f79a9e5aaaf02da7315b7cbcbfd89907/nvidia_cufft-12.1.0.78-py3-none-win_amd64.whl', '46ba83a139d5839f47d63301e7c8e216258d49ed22cd5cfe0528b32b905a582e')
    ,@('https://files.pythonhosted.org/packages/09/e6/65384028da2fb92c29a5a33fd6fc119c24b70a166e563c3805729ae3b944/nvidia_nvjitlink-13.1.115-py3-none-win_amd64.whl', '86bd63de57a2e74d7591af49d411556dc71ff93846eb351b7b86a937c7ad1617')

)
function Expand-Package($url, $file, $sha, $strip) {
    Write-Host "校验并解压 $file"
    $archive = Join-Path $work $file
    if ($OfflineCache) {
        $archive = Join-Path $OfflineCache $file
    } else {
        & curl.exe -fsSL --retry 3 --connect-timeout 30 -H 'Accept: application/octet-stream' $url -o $archive
        if ($LASTEXITCODE) { throw "下载失败: $file" }
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $sha) { throw "SHA-256 校验失败: $file" }
    $dir = Join-Path $work ([guid]::NewGuid().ToString('N').Substring(0,8))
    New-Item -Type Directory -Path $dir | Out-Null
    if ($file.EndsWith('.whl')) {
        # Exclude unused SDK headers (some exceed the Windows PowerShell path limit).
        & tar.exe -xf $archive -C $dir '*.dll' '*/licenses/License.txt'
    } else {
        & tar.exe -xf $archive -C $dir --strip-components $strip
    }
    if ($LASTEXITCODE) { throw "解压失败: $file" }
    return $dir
}
try {
    New-Item -Type Directory -Path "$target\model","$target\licenses" -Force | Out-Null
    $asr = Expand-Package "$assets/460927447" '460927447.tar.bz2' '342764b59446de0a52cbc51c5b135d767b62f552bc0f26fc5b21ddd80027d16a' 1
    foreach ($file in 'encoder.onnx','decoder.onnx','joiner.onnx','tokens.txt') { Copy-Item "$asr\$file" "$target\model" }
    $gpu = Expand-Package "$assets/855199139" '855199139.tar.bz2' '7d8fb59ccf774a79c3718f93e7fa96ff0444d1f3bc5615dee238245651f5187a' 1
    foreach ($file in 'onnxruntime.dll','onnxruntime_providers_cuda.dll','onnxruntime_providers_shared.dll','sherpa-onnx-c-api.dll') {
        Copy-Item "$gpu\lib\$file" $target
    }
    foreach ($pkg in $packages) {
        $name = $pkg[0].Split('/')[-1]
        $dir = Expand-Package $pkg[0] $name $pkg[1] 0
        Get-ChildItem $dir -Recurse -File -Filter '*.dll' | Where-Object { $_.Name -notmatch '^(nvblas|cufftw)' } | Copy-Item -Destination $target
        Copy-Item "$dir\*.dist-info\licenses\License.txt" "$target\licenses\$name.txt"
    }
    Copy-Item "$engine\ListenCore.exe","$engine\sherpa-onnx.dll" $target
    # Check for an active CUDA context before making the new folder visible to the app.
    $si = [Diagnostics.ProcessStartInfo]::new("$target\ListenCore.exe",'cuda')
    $si.WorkingDirectory = $target
    $si.UseShellExecute = $false
    $si.CreateNoWindow = $true
    $si.RedirectStandardInput = $true
    $si.RedirectStandardOutput = $true
    $si.StandardOutputEncoding = [Text.Encoding]::UTF8
    $p = [Diagnostics.Process]::Start($si)
    try {
        $p.StandardInput.Close()
        if (!$p.WaitForExit(90000)) { $p.Kill(); $p.WaitForExit(); throw 'CUDA 启动超时。' }
        $msg = $p.StandardOutput.ReadLine()
        if ($p.ExitCode -ne 0 -or $msg -notlike 'READY *') { throw 'CUDA 自检失败。请检查显卡、驱动和 VC++ 运行库。CPU 版不受影响。' }
    } finally { $p.Dispose() }
    # A scanner can temporarily lock the worker's working directory. Copy into a new
    # folder and publish ListenCore.exe last; its presence enables GPU detection.
    $dest = Join-Path $engine 'cuda'
    New-Item -Path $dest -ItemType Directory -ErrorAction Stop | Out-Null
    try {
        Get-ChildItem -LiteralPath $target | Where-Object Name -ne 'ListenCore.exe' | Copy-Item -Destination $dest -Recurse
        Copy-Item -LiteralPath "$target\ListenCore.exe" -Destination $dest
    } catch {
        if ((Split-Path $dest -Parent) -eq $engine -and (Split-Path $dest -Leaf) -eq 'cuda') {
            Remove-Item -LiteralPath $dest -Recurse -Force
        }
        throw
    }
    Write-Host "安装成功：$msg。请重新启动听笺。"
} finally {
    # Only remove this invocation's randomly named staging directory, never the cache or user records.
    if ((Split-Path $work -Parent) -eq $engine -and (Split-Path $work -Leaf) -match '^cuda-stage-[a-f0-9]{32}$' -and (Test-Path -LiteralPath $work)) {
        try { Remove-Item -LiteralPath $work -Recurse -Force } catch { Write-Warning "临时目录未清理完整：$work" }
    }
}
