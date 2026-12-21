param([Parameter(Mandatory=$true)][string]$Exe, [int]$Seconds=30)
$ErrorActionPreference="Stop"
$path=(Resolve-Path $Exe).Path
[void][Reflection.Assembly]::LoadFrom($path)
$source=@"
using System;
using System.Diagnostics;
using System.Threading;
using Ohman;
public static class SensorBench {
    public static void Run(int seconds) {
        using(var process=Process.GetCurrentProcess())
        using(var sensor=new Sensors()) {
            sensor.SkipGpu=true;
            sensor.SetInterval(2000);
            int count=0;
            sensor.Updated += delegate(SensorSnapshot s) { Interlocked.Increment(ref count); };
            sensor.Start();
            Thread.Sleep(4500);
            int start=Volatile.Read(ref count);
            var cpu=process.TotalProcessorTime;
            var watch=Stopwatch.StartNew();
            Thread.Sleep(seconds*1000);
            var elapsed=watch.Elapsed.TotalSeconds;
            int samples=Volatile.Read(ref count)-start;
            Console.WriteLine("Sensor worker + harness {0:F1}s  samples={1} CPU={2:F1}ms",elapsed,samples,(process.TotalProcessorTime-cpu).TotalMilliseconds);
            if(samples==0) throw new Exception("No samples");
        }
    }
}
"@
$compiler=New-Object Microsoft.CSharp.CSharpCodeProvider
try {
    $options=New-Object System.CodeDom.Compiler.CompilerParameters
    $options.GenerateInMemory=$true
    [void]$options.ReferencedAssemblies.Add("System.dll")
    [void]$options.ReferencedAssemblies.Add($path)
    $result=$compiler.CompileAssemblyFromSource($options,$source)
    if($result.Errors.HasErrors){throw ($result.Errors | Out-String)}
    $result.CompiledAssembly.GetType("SensorBench").GetMethod("Run").Invoke($null,@($Seconds))
} finally { $compiler.Dispose() }
