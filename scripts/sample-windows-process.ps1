[CmdletBinding()]
param(
    [Parameter(Mandatory)][int]$ProcessId,
    [ValidateRange(1, 100000)][int]$Samples = 120,
    [ValidateRange(50, 60000)][int]$IntervalMs = 500
)

$ErrorActionPreference = 'Stop'
if (-not ('PinoraMeasurements' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PinoraMeasurements {
    [DllImport("user32.dll")]
    public static extern uint GetGuiResources(IntPtr process, uint flags);
}
'@
}

$process = Get-Process -Id $ProcessId
if ($process.ProcessName -ne 'Pinora') { throw 'Choose the Pinora process ID.' }
$clock = [Diagnostics.Stopwatch]::StartNew()
[double]$priorTime = 0
[double]$priorCpu = $process.TotalProcessorTime.TotalMilliseconds
for ($sample = 0; $sample -lt $Samples; $sample++) {
    Start-Sleep -Milliseconds $IntervalMs
    $process.Refresh()
    if ($process.HasExited) { break }
    $now = $clock.Elapsed.TotalMilliseconds
    $cpu = $process.TotalProcessorTime.TotalMilliseconds
    [pscustomobject]@{
        elapsed_ms = [math]::Round($now, 2)
        cpu_percent_one_core = [math]::Round(100 * ($cpu - $priorCpu) / ($now - $priorTime), 2)
        working_set_bytes = $process.WorkingSet64
        private_bytes = $process.PrivateMemorySize64
        handles = $process.HandleCount
        gdi_objects = [PinoraMeasurements]::GetGuiResources($process.Handle, 0)
        user_objects = [PinoraMeasurements]::GetGuiResources($process.Handle, 1)
    }
    $priorTime = $now
    $priorCpu = $cpu
}
