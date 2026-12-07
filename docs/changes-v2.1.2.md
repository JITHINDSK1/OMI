# OMI v2.1.2

- Auto-Boost uses one Windows process snapshot per background scan and looks up all enabled triggers in that snapshot. Previously each trigger could take its own snapshot, so Windows process enumeration grew with the number of triggers. Foreground matches still take priority, and trigger names work with or without an `.exe` suffix.
- The running-app picker uses the same native enumeration. It builds the sorted list in the background and publishes it on the UI thread, avoiding managed `Process` wrappers for every entry.
- The main window combines pending engine-state refreshes. Applying a profile can raise several notifications in succession, and a queued refresh reads the latest engine state when it runs.
- Release tags now trigger both the Windows release and NuGet publication. Both workflows use full commit IDs resolved from upstream action tags. The package workflow stops if any of the four libraries fails to pack. The app, installer, and package metadata all use version 2.1.2.

The process and UI changes target repeated work identified in source. End-to-end CPU and latency gains have not been benchmarked. Physical HP firmware behavior still needs on-device verification.
