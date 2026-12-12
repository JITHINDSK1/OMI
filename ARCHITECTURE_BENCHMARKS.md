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
