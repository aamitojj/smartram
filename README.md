# RED RAM

RED RAM is a Windows performance, storage and disk-rescue application for everyday PCs, including older and low-RAM machines.

**Product:** Memory Optimizer + PC Health Analyzer + Storage Manager + File Organizer + Virtual Memory Manager + Disk Diagnostic / Rescue / Repair / File Recovery.

The GitHub repository may still be named `smartram`. The product name is **RED RAM**.

## What it does

- Starts monitoring only after **Start RED RAM** (not automatically).
- Low-memory mode on PCs around 2–4 GB (slower sampling, smaller buffers).
- Live RAM, commit, paging, disk latency and process pressure.
- Pagefile analysis with 4–64 GB bounds, free-space reserve, backup and rollback.
- Storage scan by category, duplicate keepers, safe-to-clean flags.
- File organizer with undo.
- Disk rescue Simple Mode: the 13-step automatic workflow (diagnose first, image failing disks, repair only when verified, recover only to another disk).
- Never formats or initialises a damaged source. Never bypasses BitLocker.
- Outcomes are explicit: Diagnosed, RefusedUnsafe, VerifiedRepair, Failed, PartialRecovery — a button click is not reported as a successful repair.

## Safety

System-changing pagefile edits require analysis, confirmation and administrator permission. Disk metadata writes require a validated backup and a reread. Sessions are stored under `%LocalAppData%\RED RAM`.

## Build

```
dotnet publish SmartRAM/SmartRAM.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Or run **Actions → Windows Build**. Current assembly version: 0.9.1.

## Vision coverage

Implemented now: monitoring-on-start, low-RAM mode, pagefile manager, storage cleaner/duplicates, organizer, diagnostic + gated NTFS boot/MFT repair, imaging, file carving, Simple/Advanced recovery UI, session reports.

Still later work: resumable sparse imaging map UX, physical-disk clone wizard, full deleted-file NTFS enumerator, high-DPI polish, installer version aligned with 0.9.1.


## Safety actually enforced
- No format and no initialize of the source.
- File recovery and imaging refuse a destination on the same volume, and refuse the same physical disk when Windows returns disk extents.
- NTFS boot/MFT writes run only after a validated backup, and the written bytes are reread.
- BitLocker is never bypassed.
- Windows 7 is not supported. The app targets .NET 8 on 64-bit Windows.

## Not yet a finished rescue suite
GPT repair, physical clone wizard, full directory rebuild, and a results browser are still incomplete. A green build does not prove a damaged disk was repaired.
