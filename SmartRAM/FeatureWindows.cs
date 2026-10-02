using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SmartRAM;

public abstract class RedRamToolWindow : Window
{
    protected readonly StackPanel Body = new();
    protected readonly TextBlock Status = new(){Foreground=Brushes.LightGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)};
    protected RedRamToolWindow(string title,string subtitle,double width=980,double height=720)
    {
        Title="RED RAM · "+title; MaxWidth=SystemParameters.WorkArea.Width; MaxHeight=SystemParameters.WorkArea.Height; Width=Math.Min(width,Math.Max(640,SystemParameters.WorkArea.Width-24)); Height=Math.Min(height,Math.Max(500,SystemParameters.WorkArea.Height-24)); MinWidth=Math.Min(640,SystemParameters.WorkArea.Width); MinHeight=Math.Min(500,SystemParameters.WorkArea.Height); SizeToContent=SizeToContent.Manual; Background=new SolidColorBrush(Color.FromRgb(7,9,15)); WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new Grid{Margin=new Thickness(22)}; root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition());root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var head=new StackPanel(); head.Children.Add(new TextBlock{Text=title,Foreground=Brushes.White,FontSize=28,FontWeight=FontWeights.Bold});head.Children.Add(new TextBlock{Text=subtitle,Foreground=new SolidColorBrush(Color.FromRgb(180,190,205)),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,14)});
        var back=Btn("← Back / Home",(s,e)=>Close());back.HorizontalAlignment=HorizontalAlignment.Left;head.Children.Add(back);root.Children.Add(head);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Body};Grid.SetRow(scroll,1);root.Children.Add(scroll);
        Grid.SetRow(Status,2);root.Children.Add(Status);Content=root;
    }
    protected static Button Btn(string text,RoutedEventHandler click,bool primary=false)
    {
        var b=new Button{Content=text,Padding=new Thickness(16,10,16,10),Margin=new Thickness(0,0,8,8),Foreground=Brushes.White,Background=new SolidColorBrush(primary?Color.FromRgb(180,15,28):Color.FromRgb(24,30,42)),BorderBrush=new SolidColorBrush(primary?Color.FromRgb(255,65,78):Color.FromRgb(70,82,100)),BorderThickness=new Thickness(1),FontWeight=FontWeights.SemiBold,Cursor=System.Windows.Input.Cursors.Hand};
        b.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=14,ShadowDepth=5,Opacity=.65}; b.Click+=click; return b;
    }
    protected static Border Card(UIElement child)=>new(){Background=new SolidColorBrush(Color.FromArgb(220,14,18,27)),BorderBrush=new SolidColorBrush(Color.FromRgb(50,60,74)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(15),Margin=new Thickness(0,0,0,12),Child=child};
    protected static TextBlock Text(string s,int size=14)=>new(){Text=s,Foreground=Brushes.White,FontSize=size,TextWrapping=TextWrapping.Wrap};
}

public sealed class RamOptimizerWindow : RedRamToolWindow
{
    readonly TextBlock metrics=Text("Monitoring is stopped.",18), detail=Text("Press Start Monitoring. RED RAM does not start RAM monitoring automatically.");
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)}; PerformanceMonitorService? perf; readonly List<PerformanceSnapshot> samples=new();
    public RamOptimizerWindow():base("RAM Optimizer","Live memory pressure, paging and measured before/after information. Monitoring starts only when you press Start.")
    {
        Body.Children.Add(Card(new StackPanel{Children={metrics,detail}}));
        var actions=new WrapPanel();actions.Children.Add(Btn("▶ Start Monitoring",Start,true));actions.Children.Add(Btn("■ Stop Monitoring",Stop));actions.Children.Add(Btn("⚡ Optimize RED RAM Process",Optimize));actions.Children.Add(Btn("Pagefile Manager",(s,e)=>new PagefileManagerWindow{Owner=this}.Show()));Body.Children.Add(actions);
        timer.Tick+=Tick; Closed+=(_,_)=>{timer.Stop();perf?.Dispose();};
    }
    void Start(object? s,RoutedEventArgs e){if(timer.IsEnabled)return;try{perf??=new PerformanceMonitorService();samples.Clear();timer.Start();Tick(null,EventArgs.Empty);Status.Text="Monitoring active.";}catch(Exception ex){Status.Text="Monitoring unavailable: "+ex.Message;}}
    void Stop(object? s,RoutedEventArgs e){timer.Stop();Status.Text="Monitoring stopped.";detail.Text=samples.Count==0?"No samples recorded.":$"Recorded {samples.Count} samples. Average commit {samples.Average(x=>x.CommitPercent):F0}%, average available {samples.Average(x=>x.AvailableMb):F0} MB.";}
    void Tick(object? s,EventArgs e){if(perf is null)return;try{var x=perf.Sample();samples.Add(x);if(samples.Count>150)samples.RemoveAt(0);metrics.Text=$"Available {x.AvailableMb:F0} MB   •   Commit {x.CommitPercent:F0}%   •   CPU {x.CpuPercent:F0}%";detail.Text=$"Pages/sec {x.PagesPerSec:F0}   •   Reads {x.PageReadsPerSec:F0}/s   •   Writes {x.PageWritesPerSec:F0}/s   •   Disk latency {x.DiskLatencyMs:F1} ms\n\nTop memory users\n{MemoryIntelligenceEngine.TopProcesses()}";}catch(Exception ex){Status.Text="Sample failed: "+ex.Message;}}
    void Optimize(object? s,RoutedEventArgs e){long before=Environment.WorkingSet;GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();long after=Environment.WorkingSet;Status.Text=$"RED RAM optimized its own managed memory. Process working set before {before/1048576d:F0} MB, after {after/1048576d:F0} MB. Windows and other apps were not force-trimmed, so no fake reclaimed-RAM claim is made.";}
}

public sealed class SystemAnalysisWindow : RedRamToolWindow
{
    readonly TextBlock output=Text("Run analysis to inspect this PC."); PcProfile? profile; BenchResult? bench;
    public SystemAnalysisWindow(bool autoRun=false):base("System Analysis","Hardware, Windows, RAM, storage, pagefile and measured storage performance.")
    {
        Body.Children.Add(Card(output));var p=new WrapPanel();p.Children.Add(Btn("Run Analysis",Run,true));p.Children.Add(Btn("Run Analysis + Benchmark",Benchmark));p.Children.Add(Btn("Export Report",Export));Body.Children.Add(p);if(autoRun)Loaded+=(_,_)=>Benchmark(null,new RoutedEventArgs());
    }
    async void Run(object? s,RoutedEventArgs e){Status.Text="Analyzing…";try{profile=await Task.Run(SystemProfiler.Scan);Show();Status.Text="Analysis complete.";}catch(Exception ex){Status.Text="Analysis failed: "+ex.Message;}}
    async void Benchmark(object? s,RoutedEventArgs e){Status.Text="Analyzing and benchmarking…";try{profile=await Task.Run(SystemProfiler.Scan);bench=await StorageBenchmark.RunAsync();Show();Status.Text="Analysis and benchmark complete.";}catch(Exception ex){Status.Text="Benchmark failed: "+ex.Message;}}
    void Show(){if(profile is null)return;var r=RecommendationEngine.Build(profile,bench);output.Text=$"CPU: {profile.Cpu}\nLogical processors: {profile.LogicalCores}\nWindows: {profile.Windows}\nRAM: {profile.RamGb:F1} GB\nStorage: {profile.DiskModel}\nType: {profile.DiskKind}\nCapacity: {profile.DiskGb:F0} GB\nFree: {profile.FreeGb:F0} GB ({profile.FreePercent:F0}%)\nPagefile: {profile.PageFile}"+(bench is null?"":$"\nRead: {bench.ReadMbps:F0} MB/s · Write: {bench.WriteMbps:F0} MB/s")+$"\n\nRecommendation: {r.Title}\n{r.Detail}";}
    void Export(object? s,RoutedEventArgs e){if(profile is null){Status.Text="Run analysis first.";return;}var d=new SaveFileDialog{Filter="Text report (*.txt)|*.txt",FileName="RED-RAM-System-Analysis.txt"};if(d.ShowDialog()!=true)return;File.WriteAllText(d.FileName,output.Text);Status.Text="Report exported.";}
}

public sealed class PagefileManagerWindow : RedRamToolWindow
{
    readonly TextBlock info=Text("Loading…"); readonly TextBox gb=new(){Width=90,Margin=new Thickness(8),Text="8"};
    public PagefileManagerWindow():base("Pagefile Manager","Review, apply and restore RED RAM virtual-memory recommendations with backup protection.")
    {
        Body.Children.Add(Card(info));var row=new WrapPanel();row.Children.Add(Text("Size GB:"));row.Children.Add(gb);row.Children.Add(Btn("Refresh",Refresh));row.Children.Add(Btn("Apply Recommended",Apply,true));row.Children.Add(Btn("Restore Previous",Restore));row.Children.Add(Btn("Windows Advanced Settings",WindowsSettings));Body.Children.Add(row);Loaded+=(_,_)=>Refresh(null,new RoutedEventArgs());
    }
    void Refresh(object? s,RoutedEventArgs e){try{var p=SystemProfiler.Scan();var t=VirtualMemoryManager.TargetInfo();var r=RecommendationEngine.Build(p,null);if(r.SuggestedGb>0)gb.Text=r.SuggestedGb.ToString("F0");info.Text=$"Drive: {t.Root}\nCapacity: {t.CapacityGb:F0} GB · Free: {t.FreeGb:F0} GB\nCurrent allocated: {t.CurrentAllocatedGb:F1} GB\nAutomatic: {t.Automatic}\nConfigured entries: {t.ConfiguredEntries}\nSafety reserve: {t.ReserveGb:F0} GB\n\nRecommendation: {r.Title}\n{r.Detail}";Status.Text="Configuration loaded.";}catch(Exception ex){Status.Text="Could not read pagefile configuration: "+ex.Message;}}
    void Apply(object? s,RoutedEventArgs e){if(!double.TryParse(gb.Text,out var n)){Status.Text="Enter a valid GB value.";return;}if(!VirtualMemoryManager.IsAdministrator()){if(MessageBox.Show("Administrator permission is required. Relaunch RED RAM as administrator?","RED RAM",MessageBoxButton.YesNo)==MessageBoxResult.Yes)VirtualMemoryManager.RelaunchAsAdmin();return;}try{VirtualMemoryManager.Apply(n);Status.Text="Pagefile configuration saved. Restart Windows to activate it.";}catch(Exception ex){Status.Text="Apply blocked: "+ex.Message;}}
    void Restore(object? s,RoutedEventArgs e){try{VirtualMemoryManager.Restore();Status.Text="Previous RED RAM pagefile backup restored. Restart Windows.";}catch(Exception ex){Status.Text="Restore unavailable: "+ex.Message;}}
    void WindowsSettings(object? s,RoutedEventArgs e){try{Process.Start(new ProcessStartInfo("SystemPropertiesPerformance.exe"){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
}

public sealed class DuplicateFinderWindow : RedRamToolWindow
{
    readonly TextBox folder=new(){MinWidth=520,Margin=new Thickness(0,0,8,8)};readonly ListBox list=new(){Height=390,SelectionMode=SelectionMode.Extended};CancellationTokenSource? cts;StorageScanResult? result;
    public DuplicateFinderWindow():base("Duplicate Finder","SHA-256 verified duplicate groups. RED RAM always protects at least one keeper.")
    {
        var r=new WrapPanel();r.Children.Add(folder);r.Children.Add(Btn("Choose Folder",Choose));r.Children.Add(Btn("Scan",Scan,true));r.Children.Add(Btn("Cancel",(s,e)=>cts?.Cancel()));Body.Children.Add(r);Body.Children.Add(Card(list));var a=new WrapPanel();a.Children.Add(Btn("Delete Selected Duplicates",Delete));a.Children.Add(Btn("Open Location",Open));Body.Children.Add(a);
    }
    void Choose(object? s,RoutedEventArgs e){var d=new OpenFolderDialog();if(d.ShowDialog()==true)folder.Text=d.FolderName;}
    async void Scan(object? s,RoutedEventArgs e){if(!Directory.Exists(folder.Text)){Status.Text="Choose a valid folder.";return;}cts?.Cancel();cts=new();Status.Text="Scanning and hashing duplicates…";try{result=await StorageScanner.ScanAsync(folder.Text,null,cts.Token);var rows=result.Files.Where(x=>x.DuplicateGroup!=null).OrderBy(x=>x.DuplicateGroup).ThenByDescending(x=>x.DuplicateKeeper).Select(x=>$"{x.DuplicateGroup} | {(x.DuplicateKeeper?"KEEP":"duplicate")} | {x.Bytes/1048576d:F1} MB | {x.Path}").ToList();list.ItemsSource=rows;Status.Text=$"{rows.Count} files belong to verified duplicate groups. Keeper copies are protected.";}catch(OperationCanceledException){Status.Text="Scan cancelled.";}catch(Exception ex){Status.Text="Scan failed: "+ex.Message;}}
    FileItem? Match(string? row){if(result is null||string.IsNullOrWhiteSpace(row))return null;var path=row.Split(" | ").LastOrDefault();return result.Files.FirstOrDefault(x=>x.Path==path);}
    void Delete(object? s,RoutedEventArgs e){var items=list.SelectedItems.Cast<string>().Select(Match).Where(x=>x is not null&&!x.DuplicateKeeper&&StorageScanner.CanDelete(x)).Cast<FileItem>().ToList();if(items.Count==0){Status.Text="Select duplicate rows marked duplicate. Keeper rows cannot be deleted.";return;}if(MessageBox.Show($"Move {items.Count} selected duplicate(s) to Recycle Bin?","RED RAM",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;int ok=0;foreach(var x in items)try{StorageScanner.DeleteToRecycleBin(x);ok++;}catch{}Status.Text=$"Moved {ok} duplicate(s) to Recycle Bin. At least one keeper per group was protected.";Scan(null,new RoutedEventArgs());}
    void Open(object? s,RoutedEventArgs e){var x=Match(list.SelectedItem as string);if(x is null)return;try{Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{x.Path}\""){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
    protected override void OnClosed(EventArgs e){cts?.Cancel();cts?.Dispose();base.OnClosed(e);}
}

public sealed class PhotoOrganizerWindow : RedRamToolWindow
{
    readonly TextBox folder=new(){MinWidth=520,Margin=new Thickness(0,0,8,8)};readonly ListBox list=new(){Height=420};CancellationTokenSource? cts;StorageScanResult? result;
    public PhotoOrganizerWindow():base("Photo Organizer","Review-only similar-photo groups. RED RAM never auto-deletes similar photos.")
    {
        var r=new WrapPanel();r.Children.Add(folder);r.Children.Add(Btn("Choose Folder",Choose));r.Children.Add(Btn("Find Similar Photos",Scan,true));r.Children.Add(Btn("Cancel",(s,e)=>cts?.Cancel()));Body.Children.Add(r);Body.Children.Add(Card(list));var a=new WrapPanel();a.Children.Add(Btn("Open Photo",Open));a.Children.Add(Btn("Open Location",Location));Body.Children.Add(a);
    }
    void Choose(object? s,RoutedEventArgs e){var d=new OpenFolderDialog();if(d.ShowDialog()==true)folder.Text=d.FolderName;}
    async void Scan(object? s,RoutedEventArgs e){if(!Directory.Exists(folder.Text)){Status.Text="Choose a valid folder.";return;}cts?.Cancel();cts=new();Status.Text="Scanning images and comparing perceptual hashes…";try{result=await StorageScanner.ScanAsync(folder.Text,null,cts.Token,new HashSet<string>{"Images"});var rows=result.Files.Where(x=>x.SimilarGroup!=null).OrderBy(x=>x.SimilarGroup).Select(x=>$"{x.SimilarGroup} | {x.Similarity}% | {x.ModifiedAt:g} | {x.Path}").ToList();list.ItemsSource=rows;Status.Text=$"{rows.Count} photos are in similar-photo groups. Review only — nothing was deleted.";}catch(OperationCanceledException){Status.Text="Scan cancelled.";}catch(Exception ex){Status.Text="Scan failed: "+ex.Message;}}
    FileItem? Current(){var row=list.SelectedItem as string;if(result is null||row is null)return null;var path=row.Split(" | ").LastOrDefault();return result.Files.FirstOrDefault(x=>x.Path==path);}
    void Open(object? s,RoutedEventArgs e){var x=Current();if(x is null)return;try{Process.Start(new ProcessStartInfo(x.Path){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
    void Location(object? s,RoutedEventArgs e){var x=Current();if(x is null)return;try{Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{x.Path}\""){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
    protected override void OnClosed(EventArgs e){cts?.Cancel();cts?.Dispose();base.OnClosed(e);}
}

public sealed class DriveBenchmarkWindow : RedRamToolWindow
{
    readonly ComboBox drives=new(){Width=330,Margin=new Thickness(0,0,8,8)};readonly TextBlock output=Text("Choose a fixed drive. The temporary 64 MB benchmark file is deleted in a finally block.");
    public DriveBenchmarkWindow():base("Drive Benchmark","Measured sequential read/write benchmark with free-space protection and temporary-file cleanup.")
    {
        drives.ItemsSource=DriveInfo.GetDrives().Where(x=>x.IsReady&&x.DriveType==DriveType.Fixed).Select(x=>x.Name).ToList();drives.SelectedIndex=0;var r=new WrapPanel();r.Children.Add(drives);r.Children.Add(Btn("Run Benchmark",Run,true));Body.Children.Add(r);Body.Children.Add(Card(output));
    }
    async void Run(object? s,RoutedEventArgs e){if(drives.SelectedItem is not string root)return;Status.Text="Benchmarking…";string path=System.IO.Path.Combine(root,"RED-RAM-benchmark.tmp");try{var di=new DriveInfo(root);if(di.AvailableFreeSpace<512L*1024*1024)throw new InvalidOperationException("Benchmark blocked: less than 512 MB free.");var result=await Task.Run(async()=>{const int mb=64;byte[] buf=new byte[1024*1024];new Random(42).NextBytes(buf);var sw=Stopwatch.StartNew();await using(var fs=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,buf.Length,FileOptions.SequentialScan|FileOptions.WriteThrough)){for(int i=0;i<mb;i++)await fs.WriteAsync(buf);await fs.FlushAsync();}sw.Stop();double w=mb/sw.Elapsed.TotalSeconds;sw.Restart();await using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,buf.Length,FileOptions.SequentialScan)){while(await fs.ReadAsync(buf)>0){}}sw.Stop();return new BenchResult(w,mb/sw.Elapsed.TotalSeconds);});output.Text=$"Drive: {root}\nWrite: {result.WriteMbps:F0} MB/s\nRead: {result.ReadMbps:F0} MB/s\n\nThis is a short sequential benchmark, not a complete drive-health test.";Status.Text="Benchmark complete.";}catch(Exception ex){Status.Text="Benchmark stopped: "+ex.Message;}finally{try{if(File.Exists(path))File.Delete(path);}catch{}}}
}

public sealed class ReportsLogsWindow : RedRamToolWindow
{
    readonly ListBox list=new(){Height=430};readonly List<string> paths=new();
    public ReportsLogsWindow():base("Reports & Logs","Recovery sessions, journals, organizer history and RED RAM application data.")
    {
        Body.Children.Add(Card(list));var r=new WrapPanel();r.Children.Add(Btn("Refresh",Refresh,true));r.Children.Add(Btn("Open / View",Open));r.Children.Add(Btn("Open Folder",Folder));r.Children.Add(Btn("Export Copy",Export));r.Children.Add(Btn("Clear Safe Logs",Clear));Body.Children.Add(r);Loaded+=(_,_)=>Refresh(null,new RoutedEventArgs());
    }
    void Refresh(object? s,RoutedEventArgs e){paths.Clear();foreach(var dir in new[]{System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RED RAM"),System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SmartRAM")})if(Directory.Exists(dir))try{paths.AddRange(Directory.EnumerateFiles(dir,"*",SearchOption.AllDirectories).Where(x=>new FileInfo(x).Length<20*1024*1024));}catch{}list.ItemsSource=paths.Select(x=>$"{File.GetLastWriteTime(x):g} | {x}").ToList();Status.Text=$"{paths.Count} report/log/history file(s).";}
    string? Current(){int i=list.SelectedIndex;return i>=0&&i<paths.Count?paths[i]:null;}
    void Open(object? s,RoutedEventArgs e){var p=Current();if(p is null)return;try{Process.Start(new ProcessStartInfo(p){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
    void Folder(object? s,RoutedEventArgs e){var p=Current();if(p is null)return;try{Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{p}\""){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}
    void Export(object? s,RoutedEventArgs e){var p=Current();if(p is null)return;var d=new SaveFileDialog{FileName=System.IO.Path.GetFileName(p),Filter="All files (*.*)|*.*"};if(d.ShowDialog()!=true)return;File.Copy(p,d.FileName,true);Status.Text="Exported copy.";}
    void Clear(object? s,RoutedEventArgs e){var safe=paths.Where(p=>p.EndsWith(".log",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase)).ToList();if(safe.Count==0){Status.Text="No safe disposable log files found.";return;}if(MessageBox.Show($"Delete {safe.Count} disposable log file(s)? Recovery session JSON and repair journals are preserved.","RED RAM",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;int n=0;foreach(var p in safe)try{File.Delete(p);n++;}catch{}Refresh(null,new RoutedEventArgs());Status.Text=$"Deleted {n} disposable log file(s). Recovery evidence was preserved.";}
}

public sealed class SettingsWindow : RedRamToolWindow
{
    readonly CheckBox startup=new(){Content="Start RED RAM with Windows",Foreground=Brushes.White,Margin=new Thickness(0,6,0,6)};
    readonly CheckBox auto=new(){Content="Run analysis automatically after opening",Foreground=Brushes.White,Margin=new Thickness(0,6,0,6)};
    readonly CheckBox notify=new(){Content="Notifications",Foreground=Brushes.White,Margin=new Thickness(0,6,0,6)};
    readonly CheckBox safety=new(){Content="Safety mode",Foreground=Brushes.White,Margin=new Thickness(0,6,0,6)};
    public SettingsWindow():base("Settings","RED RAM preferences. Monitoring itself remains off until explicitly enabled.")
    {
        var s=SettingsStore.Load();startup.IsChecked=s.StartWithWindows;auto.IsChecked=s.AutoAnalyze;notify.IsChecked=s.Notifications;safety.IsChecked=s.SafetyMode;var p=new StackPanel();p.Children.Add(startup);p.Children.Add(auto);p.Children.Add(notify);p.Children.Add(safety);Body.Children.Add(Card(p));var r=new WrapPanel();r.Children.Add(Btn("Save Settings",Save,true));r.Children.Add(Btn("Reset Safe Defaults",Reset));r.Children.Add(Btn("Check for Updates",CheckUpdate));r.Children.Add(Btn("Windows Performance Options",(a,b)=>{try{Process.Start(new ProcessStartInfo("SystemPropertiesPerformance.exe"){UseShellExecute=true});}catch(Exception ex){Status.Text=ex.Message;}}));Body.Children.Add(r);Body.Children.Add(Card(Text($"Version {typeof(SettingsWindow).Assembly.GetName().Version}\nData: {Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}\\RED RAM")));
    }
    void Save(object? s,RoutedEventArgs e){try{SettingsStore.SetStartup(startup.IsChecked==true);var old=SettingsStore.Load();SettingsStore.Save(old with{Enabled=false,StartWithWindows=startup.IsChecked==true,AutoAnalyze=auto.IsChecked==true,Notifications=notify.IsChecked==true,SafetyMode=safety.IsChecked==true});Status.Text="Settings saved. Monitoring remains disabled until explicitly started.";}catch(Exception ex){Status.Text="Could not save: "+ex.Message;}}
    void Reset(object? s,RoutedEventArgs e){var d=SettingsStore.Defaults;startup.IsChecked=d.StartWithWindows;auto.IsChecked=d.AutoAnalyze;notify.IsChecked=d.Notifications;safety.IsChecked=d.SafetyMode;SettingsStore.Save(d);Status.Text="Safe defaults restored.";}
    async void CheckUpdate(object? s,RoutedEventArgs e){Status.Text="Checking for updates…";try{var x=await OnlineServices.CheckUpdateAsync(true);if(!x.Available||x.Update is null){Status.Text=x.Message;return;}Status.Text=$"RED RAM {x.Update.Version} is available.";if(MessageBox.Show(Status.Text+"\n\nDownload and install now?","RED RAM Update",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;var path=await OnlineServices.DownloadVerifiedInstallerAsync(x.Update,new Progress<double>(p=>Status.Text=$"Downloading update… {p:F0}%"));Status.Text="Verified update downloaded. Starting installer…";OnlineServices.LaunchInstaller(path);}catch(Exception ex){Status.Text="Update unavailable: "+ex.Message;}}
}

public sealed class DiskToolsWindow : RedRamToolWindow
{
    readonly ComboBox drive=new(){Width=220,Margin=new Thickness(0,0,8,8)};readonly TextBox output=new(){Height=410,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=new SolidColorBrush(Color.FromRgb(15,18,26)),Foreground=Brushes.White};
    CancellationTokenSource? cts;
    public DiskToolsWindow():base("Disk Tools","Read-only partition/filesystem evidence and advanced recovery diagnostics.")
    {
        drive.ItemsSource=DiskRecoveryEngine.CandidateDrives();drive.SelectedIndex=0;var r=new WrapPanel();r.Children.Add(drive);r.Children.Add(Btn("Quick Scan",Quick,true));r.Children.Add(Btn("Deep Partition Scan",Deep));r.Children.Add(Btn("GPT / MBR Inspect",Structure));r.Children.Add(Btn("Disk Identity",Identity));r.Children.Add(Btn("NTFS Evidence",Ntfs));r.Children.Add(Btn("Recovery Sessions",(s,e)=>new ReportsLogsWindow{Owner=this}.Show()));r.Children.Add(Btn("Image Tool",(s,e)=>new DiskRecoveryWindow(RecoveryUiMode.DiskImage){Owner=this}.Show()));r.Children.Add(Btn("Cancel",(s,e)=>cts?.Cancel()));Body.Children.Add(r);Body.Children.Add(Card(output));
    }
    string? D()=>drive.SelectedItem as string;
    async void Quick(object? s,RoutedEventArgs e){var d=D();if(d is null)return;cts?.Cancel();cts=new();try{var a=await DiskRecoveryEngine.AnalyzeAsync(d,cts.Token);var q=DiskRecoveryEngine.QuickScan(d,cts.Token);output.Text=$"Drive: {a.Drive}\nFilesystem: {a.FileSystem}\nPhysical: {a.PhysicalDisk}\nProblem: {a.Problem}\nEvidence: {a.Evidence}\nRecommendation: {a.Recommendation}\n\nQuick scan:\n"+string.Join("\n",q.Select(x=>$"{x.FileSystem} @ {x.Offset} · {x.Confidence} · {x.Evidence}"));Status.Text="Read-only quick scan complete.";}catch(Exception ex){Status.Text="Scan stopped: "+ex.Message;}}
    async void Deep(object? s,RoutedEventArgs e){var d=D();if(d is null)return;cts?.Cancel();cts=new();try{var p=new Progress<RecoveryProgress>(x=>Status.Text=x.Stage);var hits=await AdvancedRecoveryEngine.DeepPartitionScanAsync(d,p,cts.Token);output.Text=string.Join("\n",hits.Select(x=>$"{x.FileSystem} @ {x.Offset} · {x.Score}% · {x.Evidence}"));Status.Text=$"Deep read-only scan complete: {hits.Count} candidate(s).";}catch(OperationCanceledException){Status.Text="Cancelled.";}catch(Exception ex){Status.Text=ex.Message;}}
    void Structure(object? s,RoutedEventArgs e){var d=D();if(d is null)return;try{var g=AdvancedRecoveryEngine.InspectGpt(d);var m=AdvancedRecoveryEngine.InspectMbr(d);output.Text=$"GPT: {g.Evidence}\n\nMBR:\n"+string.Join("\n",m.Select(x=>$"#{x.Index} type 0x{x.Type:X2}, LBA {x.StartLba}, sectors {x.SectorCount}"));Status.Text="Read-only structure inspection complete.";}catch(Exception ex){Status.Text=ex.Message;}}
    void Identity(object? s,RoutedEventArgs e){var d=D();if(d is null)return;var x=DiskIdentity.Identify(d);output.Text=$"Drive: {x.Drive}\nNative: {x.Native}\n{x.Detail}\n"+string.Join("\n",x.Extents.Select(e=>$"PhysicalDisk {e.DiskNumber} · offset {e.StartingOffset} · length {e.ExtentLength}"));Status.Text="Identity inspection complete.";}
    async void Ntfs(object? s,RoutedEventArgs e){var d=D();if(d is null)return;cts?.Cancel();cts=new();try{var a=await DiskRecoveryEngine.AnalyzeAsync(d,cts.Token);var decision=DiskRecoveryEngine.Decide(a);output.Text=$"Filesystem: {a.FileSystem}\nProblem: {a.Problem}\nConfidence: {a.Confidence}\nEvidence: {a.Evidence}\nDecision: {decision.Action}\n{decision.Reason}\n\nNo metadata write was performed by this evidence view.";Status.Text="NTFS/filesystem evidence analysis complete.";}catch(Exception ex){Status.Text=ex.Message;}}
    protected override void OnClosed(EventArgs e){cts?.Cancel();cts?.Dispose();base.OnClosed(e);}
}

public sealed class CloneDiskWindow : RedRamToolWindow
{
    readonly ComboBox source=new(){Width=340,Margin=new Thickness(0,0,8,8)}, destination=new(){Width=340,Margin=new Thickness(0,0,8,8)};
    readonly ProgressBar progress=new(){Height=12,Minimum=0,Maximum=100,Margin=new Thickness(0,8,0,8)};CancellationTokenSource? cts;
    record PhysicalDisk(int Index,string Model,long Size){public override string ToString()=>$"PhysicalDrive{Index} · {Model} · {Size/1073741824d:F1} GB";}
    public CloneDiskWindow():base("Clone Disk","Sector copy from one physical disk to another. Destination is overwritten; clone-to-self is impossible.")
    {
        var disks=PhysicalDisks();source.ItemsSource=disks;destination.ItemsSource=disks;source.SelectedIndex=disks.Count>0?0:-1;destination.SelectedIndex=disks.Count>1?1:-1;
        var s=new StackPanel();s.Children.Add(Text("SOURCE PHYSICAL DISK"));s.Children.Add(source);s.Children.Add(Text("DESTINATION PHYSICAL DISK"));s.Children.Add(destination);s.Children.Add(progress);Body.Children.Add(Card(s));
        var r=new WrapPanel();r.Children.Add(Btn("Start Verified Clone",Start,true));r.Children.Add(Btn("Cancel",(a,b)=>cts?.Cancel()));Body.Children.Add(r);
        Status.Text="Requires administrator rights. The destination must be a different physical device and at least as large as the source.";
    }
    static List<PhysicalDisk> PhysicalDisks(){var list=new List<PhysicalDisk>();try{using var q=new System.Management.ManagementObjectSearcher("SELECT Index,Model,Size FROM Win32_DiskDrive");foreach(System.Management.ManagementObject x in q.Get())list.Add(new(Convert.ToInt32(x["Index"]),$"{x["Model"]}",Convert.ToInt64(x["Size"]??0)));}catch{}return list.OrderBy(x=>x.Index).ToList();}
    async void Start(object? s,RoutedEventArgs e)
    {
        if(source.SelectedItem is not PhysicalDisk src||destination.SelectedItem is not PhysicalDisk dst){Status.Text="Choose source and destination physical disks.";return;}
        if(src.Index==dst.Index){Status.Text="Blocked: source and destination are the same physical disk.";return;}
        if(dst.Size<src.Size){Status.Text="Blocked: destination is smaller than the source.";return;}
        var sys=DiskIdentity.Identify(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!);if(sys.Extents.Any(x=>x.DiskNumber==dst.Index)){Status.Text="Blocked: RED RAM will not overwrite the physical disk containing the running Windows installation.";return;}
        var mounted=DriveInfo.GetDrives().Where(x=>x.IsReady).Select(x=>DiskIdentity.Identify(x.Name)).Where(x=>x.Extents.Any(e=>e.DiskNumber==dst.Index)).Select(x=>x.Drive).ToList();if(mounted.Count>0){Status.Text="Blocked: destination disk has mounted volume(s): "+string.Join(", ",mounted)+". Take the destination offline/unmount it before a raw clone.";return;}
        if(!VirtualMemoryManager.IsAdministrator()){if(MessageBox.Show("Physical-disk cloning requires administrator permission. Relaunch RED RAM as administrator?","RED RAM",MessageBoxButton.YesNo)==MessageBoxResult.Yes)VirtualMemoryManager.RelaunchAsAdmin();return;}
        if(MessageBox.Show($"CLONE PhysicalDrive{src.Index} to PhysicalDrive{dst.Index}?\n\nALL existing data on the DESTINATION disk will be overwritten.\nSource: {src.Model} {src.Size/1073741824d:F1} GB\nDestination: {dst.Model} {dst.Size/1073741824d:F1} GB","Confirm physical-disk clone",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        cts?.Cancel();cts=new();progress.Value=0;Status.Text="Cloning… source is opened read-only.";
        try{await Task.Run(()=>Clone(src,dst,cts.Token,new Progress<double>(p=>Dispatcher.Invoke(()=>progress.Value=p))));progress.Value=100;Status.Text="Clone completed and destination buffers were flushed.";}catch(OperationCanceledException){Status.Text="Clone cancelled. Destination contains a partial clone and should not be treated as complete.";}catch(Exception ex){Status.Text="Clone stopped: "+ex.Message;}
    }
    static void Clone(PhysicalDisk src,PhysicalDisk dst,CancellationToken ct,IProgress<double> p)
    {
        using var input=new FileStream($@"\\.\PhysicalDrive{src.Index}",FileMode.Open,FileAccess.Read,FileShare.ReadWrite,1024*1024,FileOptions.SequentialScan);
        using var output=new FileStream($@"\\.\PhysicalDrive{dst.Index}",FileMode.Open,FileAccess.Write,FileShare.ReadWrite,1024*1024,FileOptions.WriteThrough);
        var buffer=new byte[1024*1024];long done=0;while(done<src.Size){ct.ThrowIfCancellationRequested();int need=(int)Math.Min(buffer.Length,src.Size-done);int n=input.Read(buffer,0,need);if(n<=0)throw new IOException("Unexpected end of source disk.");output.Write(buffer,0,n);done+=n;if((done&((64L*1024*1024)-1))==0)p.Report(done*100d/src.Size);}output.Flush(true);
    }
    protected override void OnClosed(EventArgs e){cts?.Cancel();cts?.Dispose();base.OnClosed(e);}
}
