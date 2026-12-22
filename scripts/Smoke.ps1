# Exercise both binary protocols with the public sample bundled in the pinned X-ASR archive.
param([Parameter(Mandatory)][string]$Engine, [Parameter(Mandatory)][string]$Wav)
$ErrorActionPreference = 'Stop'
$bytes = [IO.File]::ReadAllBytes($Wav)
if ([BitConverter]::ToInt32($bytes,24) -ne 16000 -or [BitConverter]::ToUInt16($bytes,22) -ne 1 -or [BitConverter]::ToUInt16($bytes,34) -ne 16) { throw 'Expected mono PCM16, 16 kHz' }
$pos = 12
while ($pos + 8 -le $bytes.Length -and [Text.Encoding]::ASCII.GetString($bytes,$pos,4) -ne 'data') {
    $len = [BitConverter]::ToUInt32($bytes,$pos+4)
    $pos += 8 + $len + ($len % 2)
}
$size = [BitConverter]::ToUInt32($bytes,$pos+4)
$pos += 8
if ($size -gt 1600000 -or $pos+$size -gt $bytes.Length) { throw 'Invalid test clip' }
function Read-Line($process) {
    $task = $process.StandardOutput.ReadLineAsync()
    if (!$task.Wait(120000) -or !$task.Result) { throw 'Recognition worker failed or timed out' }
    return $task.Result
}
foreach ($mode in 'cpu','cpu qwen') {
    $si = [Diagnostics.ProcessStartInfo]::new("$Engine\ListenCore.exe",$mode)
    $si.WorkingDirectory = $Engine
    $si.UseShellExecute = $false
    $si.CreateNoWindow = $true
    $si.RedirectStandardInput = $true
    $si.RedirectStandardOutput = $true
    $si.StandardOutputEncoding = [Text.Encoding]::UTF8
    $p = [Diagnostics.Process]::Start($si)
    try {
        if ((Read-Line $p) -notlike 'READY CPU*') { throw 'Unexpected worker' }
        $writer = [IO.BinaryWriter]::new($p.StandardInput.BaseStream)
        $step = if ($mode -eq 'cpu') { 5120 } else { $size }
        $text = ''
        for ($i=0; $i -lt $size; $i+=$step) {
            $n = [int][Math]::Min([int]$step,[int]($size-$i))
            $writer.Write($n); $writer.Write($bytes,($pos+$i),$n); $writer.Flush()
            $line = Read-Line $p
            if ($line.StartsWith('F')) { $text += $line.Substring(1) }
        }
        if ($mode -eq 'cpu') {
            $writer.Write([int]0); $writer.Flush()
            $line = Read-Line $p
            if (!$line.StartsWith('F')) { throw 'Missing final line' }
            $text += $line.Substring(1)
        }
        if (!$text.Trim()) { throw "Empty transcript: $mode" }
        Write-Host "$mode OK: $text"
        $writer.Write([int]-1); $writer.Flush()
        if (!$p.WaitForExit(15000) -or $p.ExitCode) { throw 'Worker did not exit cleanly' }
    } finally {
        if (!$p.HasExited) { $p.Kill() }
        $p.Dispose()
    }
}
