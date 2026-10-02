using System.IO;
using System.Text;
using System.Windows;

namespace SmartRAM;

public enum RecoveryUiMode { Automatic, DeletedFiles, InaccessibleDisk, DiskImage }

public partial class DiskRecoveryWindow : Window
{
    CancellationTokenSource? cts;
    DiskRecoveryAssessment? assessment;

    readonly RecoveryUiMode mode;

    public DiskRecoveryWindow() : this(RecoveryUiMode.Automatic) { }

    public DiskRecoveryWindow(RecoveryUiMode mode)
    {
        this.mode = mode;
        InitializeComponent();
        DriveBox.ItemsSource = DiskRecoveryEngine.CandidateDrives();
        if (DriveBox.Items.Count > 0) DriveBox.SelectedIndex = 0;
        SimpleMode.Checked += (_, _) => AdvancedPanel.Visibility = Visibility.Collapsed;
        SimpleMode.Unchecked += (_, _) => AdvancedPanel.Visibility = Visibility.Visible;
        Loaded += (_, _) => ConfigureMode();
    }

    void ConfigureMode()
    {
        switch (mode)
        {
            case RecoveryUiMode.DeletedFiles:
                Title = "RED RAM · Deleted File Recovery"; Headline.Text = "Deleted File Recovery"; Details.Text = "Choose the source, then Recover named + carved files. RED RAM requires a destination on another physical disk."; Status.Text = "Deleted-file mode · source stays read-only during recovery."; ScanButton.Visibility = Visibility.Collapsed; ImageButton.Visibility = Visibility.Collapsed; FilesButton.Content = "Choose Destination & Recover Files"; SimpleMode.IsChecked = true; break;
            case RecoveryUiMode.InaccessibleDisk:
                Title = "RED RAM · Inaccessible / RAW Disk"; Headline.Text = "Repair Inaccessible Disk"; Details.Text = "RED RAM diagnoses first. A metadata write is allowed only when the replacement structure is independently validated; otherwise use imaging or file recovery."; Status.Text = "Select the inaccessible drive, then run validated automatic diagnosis."; FilesButton.Visibility = Visibility.Collapsed; SimpleMode.IsChecked = true; break;
            case RecoveryUiMode.DiskImage:
                Title = "RED RAM · Create Recovery Image"; Headline.Text = "Create Disk Image"; Details.Text = "Create a read-only rescue image on another physical disk. Existing partial images can resume where supported."; Status.Text = "Select the source, then Create Image."; ScanButton.Visibility = Visibility.Collapsed; FilesButton.Visibility = Visibility.Collapsed; ImageButton.Content = "Choose Destination & Create Image"; SimpleMode.IsChecked = true; break;
            default:
                Title = "RED RAM · Automatic Disk Rescue"; Status.Text = "Select a drive, then run automatic recovery. Diagnosis is read-only before any validated repair."; break;
        }
    }

    async void Scan_Click(object s, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is not string drive) return;
        cts?.Cancel();
        cts = new();
        SetBusy(true);
        Status.Text = "Looking for a proven repair that does not format the disk…";
        Output.Text = "";
        try
        {
            var progress = new Progress<string>(t => Status.Text = t);
            var report = await RecoveryOrchestrator.RunAutomaticAsync(drive, progress, cts.Token);
            assessment = report.Assessment;
            Headline.Text = $"{report.Drive} · {report.Outcome}";
            Details.Text = report.Summary;
            Output.Text = RecoveryOrchestrator.Format(report);
            RepairButton.IsEnabled = assessment?.CanUseWindowsRepair == true && SimpleMode.IsChecked != true;
            Status.Text = report.Outcome switch
            {
                RecoveryOutcome.VerifiedRepair => "Metadata restored and verified. Disk was not formatted. If Windows asks to format, click Cancel, then reopen the drive.",
                RecoveryOutcome.RefusedUnsafe => "Write refused. Source unchanged.",
                RecoveryOutcome.Failed => "Repair did not verify. Source left unchanged.",
                RecoveryOutcome.Cancelled => "Cancelled.",
                _ => "Diagnosis complete. This is not a verified repair unless the outcome says so."
            };
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Cancelled. No further disk changes were made.";
            Headline.Text = "Cancelled";
        }
        catch (Exception ex)
        {
            Status.Text = "Stopped safely.";
            Output.Text = ex.Message;
        }
        finally { SetBusy(false); }
    }

    async void Structure_Click(object s, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is not string drive) return;
        cts?.Cancel();
        cts = new();
        SetBusy(true);
        try
        {
            var basic = DiskRecoveryEngine.InspectPartitionStructures(drive);
            var gpt = AdvancedRecoveryEngine.InspectGpt(drive);
            var mbr = AdvancedRecoveryEngine.InspectMbr(drive);
            var progress = new Progress<RecoveryProgress>(p => UpdateProgress(p));
            var hits = await AdvancedRecoveryEngine.DeepPartitionScanAsync(drive, progress, cts.Token);
            var sb = new StringBuilder();
            sb.AppendLine(basic.Summary);
            sb.AppendLine(gpt.Evidence);
            foreach (var p in mbr)
                sb.AppendLine($"MBR {p.Index}: type 0x{p.Type:X2}, start LBA {p.StartLba}, sectors {p.SectorCount}");
            foreach (var h in hits)
                sb.AppendLine($"Candidate: {h.FileSystem} at {h.Offset} · {h.Score}% · {h.Evidence}");
            Output.Text = sb.ToString();
            Headline.Text = $"{drive} · partition scan (read-only)";
            Status.Text = $"Partition analysis complete · {hits.Count} candidate(s) · source unchanged.";
        }
        catch (OperationCanceledException) { Status.Text = "Partition scan cancelled."; }
        finally { SetBusy(false); }
    }

    void Files_Click(object s, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is not string drive) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Choose a destination on a DIFFERENT physical disk",
            Filter = "Recovery destination marker (*.redram)|*.redram",
            FileName = "Recovered-Files.redram"
        };
        if (dlg.ShowDialog() != true) return;
        var destRoot = Path.GetPathRoot(dlg.FileName);
        var srcRoot = drive.EndsWith("\\") ? drive : drive + "\\";
        if (string.Equals(destRoot, srcRoot, StringComparison.OrdinalIgnoreCase) || DiskIdentity.SamePhysicalDisk(drive, dlg.FileName))
        {
            MessageBox.Show("Recovered files cannot be written to the same physical disk as the damaged source.", "RED RAM");
            return;
        }
        var recoveryFolder = Path.Combine(Path.GetDirectoryName(dlg.FileName)!, "RED-RAM-Recovered-Files");
        cts?.Cancel();
        cts = new();
        SetBusy(true);
        var p = new Progress<RecoveryProgress>(x => UpdateProgress(x));
        _ = RunFilesAsync(drive, recoveryFolder, p, cts.Token);
    }

    async Task RunFilesAsync(string drive, string dest, IProgress<RecoveryProgress> p, CancellationToken ct)
    {
        try
        {
            var r = await DiskRecoveryEngine.DeepRecoverFilesAsync(drive, dest, p, ct);
            Output.Text = r.Message;
            Headline.Text = r.Completed ? $"{drive} · partial or completed file recovery" : $"{drive} · file recovery stopped";
            Status.Text = r.Completed ? "File recovery finished. Check the destination disk." : "Recovery stopped safely.";
        }
        finally { SetBusy(false); }
    }

    void Image_Click(object s, RoutedEventArgs e)
    {
        if (DriveBox.SelectedItem is not string drive) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save RED RAM recovery image on another disk",
            Filter = "Raw disk image (*.img)|*.img",
            FileName = $"RED-RAM-{drive.Replace(":", "")}-recovery.img"
        };
        if (dlg.ShowDialog() != true) return;
        if (DiskIdentity.SamePhysicalDisk(drive, dlg.FileName))
        {
            MessageBox.Show("The image cannot be saved on the same physical disk as the source.", "RED RAM");
            return;
        }
        cts?.Cancel();
        cts = new();
        SetBusy(true);
        var progress = new Progress<RecoveryProgress>(p => UpdateProgress(p));
        _ = RunImageAsync(drive, dlg.FileName, progress, cts.Token);
    }

    async Task RunImageAsync(string drive, string path, IProgress<RecoveryProgress> progress, CancellationToken ct)
    {
        try
        {
            var r = await AdvancedRecoveryEngine.RescueImageAsync(drive, path, progress, ct);
            Output.Text = r.Message;
            Headline.Text = r.Completed ? "Image created · source read-only" : "Imaging stopped";
            Status.Text = r.Completed ? "Recovery image completed. Source remained read-only." : "Imaging stopped safely.";
        }
        catch (Exception ex) { Output.Text = ex.Message; Status.Text = "Imaging stopped safely."; }
        finally { SetBusy(false); }
    }

    void UpdateProgress(RecoveryProgress p)
    {
        Progress.IsIndeterminate = p.TotalBytes <= 0;
        if (p.TotalBytes > 0) Progress.Value = Math.Clamp(p.BytesProcessed * 100d / p.TotalBytes, 0, 100);
        ProgressText.Text = p.TotalBytes > 0 ? $"{p.Stage} · {p.BytesProcessed/1048576d:F0}/{p.TotalBytes/1048576d:F0} MB · read errors {p.ReadErrors}" : p.Stage;
        Status.Text = p.Stage;
    }

    void Cancel_Click(object s, RoutedEventArgs e)
    {
        cts?.Cancel();
        CancelButton.IsEnabled = false;
        Status.Text = "Stopping safely…";
    }

    void Repair_Click(object s, RoutedEventArgs e)
    {
        if (assessment is null || !assessment.CanUseWindowsRepair) return;
        if (MessageBox.Show($"Run Windows CHKDSK /f on {assessment.Drive}?\nThis writes filesystem metadata.",
                "Advanced repair", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { Status.Text = DiskRecoveryEngine.StartWindowsRepair(assessment.Drive).Message; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Disk Recovery"); }
    }

    void SetBusy(bool busy)
    {
        ScanButton.IsEnabled = !busy;
        ImageButton.IsEnabled = !busy;
        FilesButton.IsEnabled = !busy;
        StructureButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        if (!busy) Progress.IsIndeterminate = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        cts?.Cancel();
        cts?.Dispose();
        base.OnClosed(e);
    }
}
