param([string]$Label = "Baseline", [string]$Exe = "$PSScriptRoot\..\preview\OMI.exe", [int]$SteadySec = 15)

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
[StructLayout(LayoutKind.Sequential)]
public struct IO_COUNTERS_B {
    public ulong ReadOperationCount;
    public ulong WriteOperationCount;
    public ulong OtherOperationCount;
    public ulong ReadTransferCount;
    public ulong WriteTransferCount;
    public ulong OtherTransferCount;
}
[StructLayout(LayoutKind.Sequential)]
public struct PROCESS_MEMORY_COUNTERS_EX_B {
    public uint cb;
    public uint PageFaultCount;
    public UIntPtr PeakWorkingSetSize;
    public UIntPtr WorkingSetSize;
    public UIntPtr QuotaPeakPagedPoolUsage;
    public UIntPtr QuotaPagedPoolUsage;
    public UIntPtr QuotaPeakNonPagedPoolUsage;
    public UIntPtr QuotaNonPagedPoolUsage;
    public UIntPtr PagefileUsage;
    public UIntPtr PeakPagefileUsage;
    public UIntPtr PrivateUsage;
}
public class ProcProbe {
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS_B lpIoCounters);
    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS_EX_B ppsmemCounters, uint cb);
}
"@

function Measure-Scenario($name, $argList) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process $Exe -WindowStyle Hidden -ArgumentList $argList -PassThru
    try {
    Start-Sleep -Milliseconds 3000
    $sw.Restart()
    $p.Refresh()
    $io1 = New-Object IO_COUNTERS_B
    if (![ProcProbe]::GetProcessIoCounters($p.Handle, [ref]$io1)) { throw "Process counter failed" }
    $mem1 = New-Object PROCESS_MEMORY_COUNTERS_EX_B
    $mem1.cb = [uint32][System.Runtime.InteropServices.Marshal]::SizeOf($mem1)
    if (![ProcProbe]::GetProcessMemoryInfo($p.Handle, [ref]$mem1, $mem1.cb)) { throw "Process counter failed" }
    $cpu1 = $p.TotalProcessorTime.TotalMilliseconds

    Start-Sleep -Seconds $SteadySec
    $p.Refresh()
    $io2 = New-Object IO_COUNTERS_B
    if (![ProcProbe]::GetProcessIoCounters($p.Handle, [ref]$io2)) { throw "Process counter failed" }
    $mem2 = New-Object PROCESS_MEMORY_COUNTERS_EX_B
    $mem2.cb = [uint32][System.Runtime.InteropServices.Marshal]::SizeOf($mem2)
    if (![ProcProbe]::GetProcessMemoryInfo($p.Handle, [ref]$mem2, $mem2.cb)) { throw "Process counter failed" }
    $sw.Stop()
    $cpu2 = $p.TotalProcessorTime.TotalMilliseconds

    $wsMb = [Math]::Round(([double]$mem2.WorkingSetSize.ToUInt64()) / 1MB, 2)
    $privMb = [Math]::Round(([double]$mem2.PrivateUsage.ToUInt64()) / 1MB, 2)
    $peakWsMb = [Math]::Round(([double]$mem2.PeakWorkingSetSize.ToUInt64()) / 1MB, 2)
    $pfDelta = $mem2.PageFaultCount - $mem1.PageFaultCount
    $cpuDeltaMs = [Math]::Round($cpu2 - $cpu1, 1)
    $wOpsDelta = $io2.WriteOperationCount - $io1.WriteOperationCount
    $wBytesDelta = $io2.WriteTransferCount - $io1.WriteTransferCount
    $rOpsDelta = $io2.ReadOperationCount - $io1.ReadOperationCount

    $cpuPct = [Math]::Round(100 * $cpuDeltaMs / $sw.Elapsed.TotalMilliseconds / [Environment]::ProcessorCount, 3)
    $gdi = [ProcProbe]::GetGuiResources($p.Handle, 0)
    Write-Output ("$Label | $name | WS=${wsMb}MB | Priv=${privMb}MB | PeakWS=${peakWsMb}MB | PF_Delta=$pfDelta | CPU_${SteadySec}s=${cpuDeltaMs}ms | Handles=$($p.HandleCount) | Threads=$($p.Threads.Count) | WriteOps=$wOpsDelta | WriteBytes=$wBytesDelta | ReadOps=$rOpsDelta ReadBytes=$($io2.ReadTransferCount-$io1.ReadTransferCount) CPU%=$cpuPct GDI=$gdi CPUs=$([Environment]::ProcessorCount)")
    } finally { if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() } }
    Start-Sleep -Milliseconds 800
}

$common = @("--demo","--set","SyncWinPower=false","--set","UpdateOnLaunch=false","--set","StartHidden=false")
Measure-Scenario "BackgroundIdle" ($common + @("--hidden","--set","OverlayShow=false"))
Measure-Scenario "WindowOpen" ($common + @("--set","OverlayShow=false"))
Measure-Scenario "Overlay" ($common + @("--hidden","--set","OverlayShow=true","--set","OverlayAllStats=false"))
