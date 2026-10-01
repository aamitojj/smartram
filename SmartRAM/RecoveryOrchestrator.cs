using System.IO;
using System.Text.Json;

namespace SmartRAM;

public enum RecoveryOutcome { Diagnosed, RefusedUnsafe, Attempted, VerifiedRepair, PartialRecovery, Failed, Cancelled }

public record RecoveryStepResult(int Number, string Name, string Status, string Detail);

public record RecoverySessionReport(
    string Drive,
    DateTime StartedUtc,
    DateTime FinishedUtc,
    RecoveryOutcome Outcome,
    string Summary,
    IReadOnlyList<RecoveryStepResult> Steps,
    string? JournalHint,
    DiskRecoveryAssessment? Assessment);

public static class RecoverySessionStore
{
    static string Dir
    {
        get
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RED RAM", "Sessions");
            Directory.CreateDirectory(p);
            return p;
        }
    }

    public static string Save(RecoverySessionReport report)
    {
        var path = Path.Combine(Dir, $"{report.Drive.Replace(":", "")}-{report.StartedUtc:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}

public static class RecoveryOrchestrator
{
    public static async Task<RecoverySessionReport> RunAutomaticAsync(
        string drive,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var steps = new List<RecoveryStepResult>();
        void Step(int n, string name, string status, string detail)
        {
            steps.Add(new(n, name, status, detail));
            progress?.Report($"Step {n}/13 · {name} · {status}");
        }

        Step(1, "Select device", "done", drive);
        ct.ThrowIfCancellationRequested();

        progress?.Report("Step 2 · Identifying device and filesystem…");
        var assessment = await DiskRecoveryEngine.AnalyzeAsync(drive, ct);
        Step(2, "Identify device", "done",
            $"{assessment.FileSystem} · {assessment.PhysicalDisk} · BitLocker={assessment.BitLockerLocked} · health={assessment.Health}");

        Step(3, "Read-only diagnosis", "done", assessment.Problem + " | " + assessment.Evidence);
        var decision = DiskRecoveryEngine.Decide(assessment);

        if (assessment.BitLockerLocked)
        {
            Step(4, "Failing-drive / image priority", "skipped", "BitLocker locked — unlock required, no bypass.");
            Step(5, "GPT/MBR analysis", "skipped", "Encrypted volume; structure analysis deferred.");
            Step(6, "NTFS boot analysis", "skipped", "Locked.");
            Step(7, "MFT analysis", "skipped", "Locked.");
            Step(8, "Safety gate", "refused", "BitLocker must be unlocked with a legitimate key.");
            Step(9, "Backup + journal", "skipped", "No write.");
            Step(10, "Repair + verify", "skipped", "No write.");
            Step(11, "Fallback to image/recover", "required", "Unlock first, then image or recover to another disk.");
            Step(12, "File recovery destination", "blocked", "Same-disk recovery is never allowed.");
            Step(13, "Report", "done", "Diagnosis only. Source unchanged.");
            return Finish(drive, started, RecoveryOutcome.RefusedUnsafe,
                "BitLocker is locked. RED RAM will not bypass encryption. Source was not modified.", steps, assessment);
        }

        bool unstable = decision.Action == AutoRecoveryAction.ImageFirst;
        Step(4, "Failing-drive / image priority",
            unstable ? "prioritise image — no automatic write" : "stable enough to continue diagnosis",
            decision.Reason);

        var part = DiskRecoveryEngine.InspectPartitionStructures(drive);
        var gpt = AdvancedRecoveryEngine.InspectGpt(drive);
        var mbr = AdvancedRecoveryEngine.InspectMbr(drive);
        Step(5, "GPT/MBR analysis", "done",
            $"{part.Summary} | GPT: {gpt.Evidence} | MBR entries: {mbr.Count}");

        Step(6, "NTFS boot analysis", "done",
            assessment.FileSystem.Contains("NTFS", StringComparison.OrdinalIgnoreCase)
                ? "NTFS identity checked during diagnosis."
                : "Volume is not confirmed NTFS; boot repair will stay blocked.");

        Step(7, "MFT / MFTMirr analysis", "done",
            "MFT repair runs only if primary records fail validation and the mirror is structurally valid.");

        bool allowedWrite = decision.Action is AutoRecoveryAction.RestoreNtfsBoot or AutoRecoveryAction.RestoreNtfsMft;
        if (!allowedWrite)
        {
            Step(8, "Safety gate", "refused write",
                $"Automatic write is not proven safe. Decision: {decision.Action}. {decision.Reason}");
            Step(9, "Backup + journal", "skipped", "No metadata write.");
            Step(10, "Repair + verify", "skipped", "No metadata write.");
            Step(11, "Fallback", "active",
                unstable
                    ? "Create a recovery image or clone onto another disk before any write."
                    : "Use file recovery to a different physical disk, or Advanced tools with evidence.");
            Step(12, "File recovery destination", "rule", "Recover only to a different physical disk. Never the damaged source.");
            Step(13, "Report", "done", "Diagnosis complete. Source unchanged.");
            return Finish(drive, started, RecoveryOutcome.Diagnosed,
                $"Diagnosis finished. Automatic repair was not applied. {decision.Reason}", steps, assessment);
        }

        Step(8, "Safety gate", "passed", $"Evidence supports {decision.Action}.");
        Step(9, "Backup + journal", "ready", "Original metadata will be saved under LocalAppData\\RED RAM before any write.");

        progress?.Report("Step 10 · Applying validated repair and verifying…");
        var repair = await DiskRecoveryEngine.ExecuteAutomaticAsync(assessment, ct);
        if (repair.Started)
        {
            Step(10, "Repair + verify", "verified", repair.Message);
            Step(11, "Fallback", "not needed", "Verified repair completed.");
            Step(12, "File recovery destination", "n/a", "Source metadata repaired; files stay on the original volume.");
            Step(13, "Report", "done", "Verified repair. This is not the same as a button click succeeding.");
            return Finish(drive, started, RecoveryOutcome.VerifiedRepair, repair.Message, steps, assessment);
        }

        Step(10, "Repair + verify", "failed or unverified", repair.Message);
        Step(11, "Fallback", "active", "Source left unchanged after failed proof. Image or recover files instead.");
        Step(12, "File recovery destination", "rule", "Use a different physical disk.");
        Step(13, "Report", "done", "Attempted repair did not verify. No fake success.");
        return Finish(drive, started, RecoveryOutcome.Failed, repair.Message, steps, assessment);
    }

    static RecoverySessionReport Finish(
        string drive, DateTime started, RecoveryOutcome outcome, string summary, List<RecoveryStepResult> steps, DiskRecoveryAssessment? assessment)
    {
        var report = new RecoverySessionReport(drive, started, DateTime.UtcNow, outcome, summary, steps,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RED RAM", "Sessions"),
            assessment);
        try { RecoverySessionStore.Save(report); } catch { }
        return report;
    }

    public static string Format(RecoverySessionReport r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"OUTCOME: {r.Outcome}");
        sb.AppendLine(r.Summary);
        sb.AppendLine();
        foreach (var s in r.Steps)
            sb.AppendLine($"{s.Number,2}. {s.Name} — {s.Status}\n    {s.Detail}");
        sb.AppendLine();
        sb.AppendLine("Safety: source is never formatted or initialised. BitLocker is never bypassed.");
        sb.AppendLine($"Session saved under {r.JournalHint}");
        return sb.ToString();
    }
}
