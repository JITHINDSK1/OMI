# 3.0.0-rc.1 compared with 2.5.0

Measurements predate the keyboard Apply change. The packaged build was regression-tested separately. One signed demo preview per case in isolated directories. Run tests/bench_omi.ps1 -Exe <preview> -SteadySec 60 in Windows PowerShell. The same options disabled launch updates and Windows power synchronization, used a hidden launch flag and requested each mode. Three seconds of warm-up and 60 measured seconds on 16 logical processors. Window visibility was not independently confirmed. The CPU column is the process share of whole-host capacity. Memory and object counts are endpoint samples. I/O includes IPC and does not isolate physical storage.

| Version and requested mode | WS MiB | Private MiB | Peak WS MiB | CPU % | Page faults | Handles | Threads | GDI | Read ops / bytes | Write ops / bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2.5 background | 42.24 | 25.01 | 42.98 | 0.020 | 15183 | 440 | 19 | 24 | 12 / 48 | 0 / 0 |
| RC background | 42.78 | 25.62 | 43.52 | 0.033 | 13212 | 468 | 19 | 24 | 56 / 243 | 0 / 0 |
| 2.5 compact | 43.19 | 25.95 | 44.86 | 0.047 | 14568 | 466 | 19 | 24 | 40 / 167 | 0 / 0 |
| RC compact | 43.31 | 26.16 | 44.04 | 0.062 | 15690 | 478 | 19 | 24 | 56 / 250 | 0 / 0 |
| 2.5 dashboard | 216.72 | 204.60 | 222.71 | 0.155 | 96420 | 1083 | 26 | 45 | 16 / 112 | 3 / 124 |
| RC dashboard | 166.36 | 140.84 | 167.20 | 0.103 | 28298 | 1047 | 21 | 45 | 56 / 474 | 0 / 0 |

The RC stayed below 50 MiB in the first two modes. Background WS increased by 0.54 MiB and handles by 28. The compact workload added 0.53 MiB over the RC background sample. WPF consumed substantially more. Dashboard variance, other host activity and one trial per mode preclude a speedup, leak or long-term stability conclusion. An earlier candidate was also measured and superseded by the final startup changes. No new working-set trimming.

Separate hidden demo runs with compact overlay requested reached the exit event in 517 / 427 ms (baseline / RC). After four seconds both exited normally with status zero in 29 / 41 ms. IPC availability is an early startup marker, not time to visible UI.

Run tests/bench_sensors.ps1 -Exe <preview> in separate Windows PowerShell processes. With GPU sampling suspended and no engine binding, the worker used a 2 s interval after 4.5 s warm-up. Both returned 15 updates in 30 seconds. Worker plus harness CPU was 15.6 ms on baseline and 46.9 ms on RC. This short, timer-quantized result cannot isolate individual sensor latency or demonstrate an efficiency gain. The first harness failed to reference the .exe via Add-Type. Only completed runs using the corrected compiler reference are shown.

# OMI v2.5.0 signed preview

One 15-second sample per mode after a 3-second warm-up, 16 logical processors. Used the existing bench_omi.ps1 counters with demo firmware, launch updates and Windows power synchronization disabled. The harness requested the compact overlay and launched processes with the hidden-window flag. GUI visibility was not independently measured. CPU is a share of total host capacity. Reads and writes are process counts including IPC.

| Requested mode | Working set MiB | Peak MiB | Private MiB | CPU | Faults | Handles | Threads | GDI | Reads / writes |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Background | 42.02 | 43.11 | 25.25 | 0.013% | 3,112 | 447 | 23 | 24 | 8 / 0 |
| Compact overlay | 42.32 | 43.58 | 25.10 | 0.039% | 3,624 | 449 | 21 | 24 | 12 / 0 |
| Dashboard | 141.34 | 141.34 | 115.68 | 0.059% | 5,993 | 1,069 | 25 | 45 | 4 / 0 |

The background and compact modes were below 50 MiB in this run. The WPF dashboard exceeded that target. Periodic working-set eviction is removed. The following historical numbers used different builds and trimming policies. These short samples do not establish sustained ceilings or rule out leaks.

---

# Architecture measurements · 2026-12-12

> Historical beta results. For stable v2.4.4 see [release verification](docs/changes-v2.4.4.md). The full experimental suite is preserved at the [beta 2 tag](https://github.com/JITHINDSK1/OMI/tree/v2.5.0-beta.2/tests).

## Recovered evidence

Task 7079 (baseline) and task 7178 (interrupted build) used 3 s warm-up and 15 s sampling. Task 7074 lacked valid memory values. The older SSD report measured a different 10 s workload. None contained a matched compact-overlay and GDI comparison.

|Recovered run|WS / private MiB|CPU ms|Faults|Handles / threads|Reads / writes (write B)|
|---|---:|---:|---:|---:|---:|
|7079 hidden|5.95 / 24.85|140.6|20,503|431 / 23|12 / 0 (0)|
|7178 hidden|43.55 / 43.99|46.9|4,188|403 / 19|0 / 4 (302)|
|7079 window|19.82 / 136.55|281.2|56,625|1,211 / 29|16 / 0 (0)|
|7178 window|188.80 / 156.78|187.5|12,269|1,189 / 27|0 / 6 (435)|

## Matched comparison

Each pair runs from v2.4.3 (3cad727) to the hardened preview after restoring the hidden working-set check. The subsequent release build adjusted shutdown, stale CPU handling and setup extraction. These timings describe the measured preview. Run Windows PowerShell tests/bench_omi.ps1 -Exe <isolated preview path> -Label <build> for each build. Use empty, writable folders. Same Windows host, 16 logical CPUs, x64 optimized preview, demo mode, updates off, one 15 s interval per scenario after 3 s warm-up. The harness terminates its own process. Graceful exit was tested separately.

|Metric, before → after|Background|Compact overlay requested|Window open|
|---|---:|---:|---:|
|Working set MiB|0.14 → 4.09|5.41 → 7.80|22.11 → 159.16|
|Peak working set MiB|34.63 → 41.86|37.26 → 41.26|252.17 → 159.22|
|Private MiB|24.72 → 44.10|24.79 → 44.20|267.31 → 136.18|
|CPU ms|78.1 → 46.9|140.6 → 62.5|1171.9 → 187.5|
|CPU % of host|0.032 → 0.019|0.059 → 0.026|0.488 → 0.078|
|Page faults|16,898 → 18,050|28,930 → 24,548|163,725 → 6,623|
|Handles|425 → 408|433 → 413|1,597 → 1,030|
|Threads|23 → 19|21 → 18|25 → 22|
|GDI objects|24 → 24|24 → 24|48 → 45|
|Read operations / bytes|8 / 35 → 0 / 0|12 / 51 → 0 / 0|17 / 420 → 0 / 0|
|Write operations / bytes|1 / 71 → 4 / 280|1 / 70 → 4 / 280|5 / 253 → 4 / 280|

The first matched hardened run without periodic trimming measured 44.18 and 43.74 MiB resident in the two hidden modes, with 4,016 and 5,166 faults. Restoring the existing 1.2 s hidden check lowered endpoint residency at a page-fault cost. The open panel no longer forces periodic eviction. The 0.14 MiB baseline illustrates how much trim timing affects a snapshot.

The 5/8 MiB working-set and 0.5% CPU goals were met at these endpoints only. Private memory rose substantially in both hidden modes. CPU and handle counts fell in these samples. No sustained memory guarantee or leak-free claim follows from one interval. Demo firmware still permits Windows sensor queries. CPU includes background polling, with no separate attribution or child-process accounting. GetProcessIoCounters includes IPC. Physical disk traffic and hard faults were not isolated. The benchmark requests the compact overlay without checking visibility. Native lifecycle coverage is separate.
