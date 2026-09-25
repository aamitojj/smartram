using System.IO;using System.Windows;using System.Windows.Controls;
namespace SmartRAM;
public partial class StorageWindow:Window{
 CancellationTokenSource? cts;StorageScanResult? result;
 public StorageWindow(){InitializeComponent();DriveBox.ItemsSource=DriveInfo.GetDrives().Where(d=>d.IsReady).Select(d=>$"{d.Name}  {d.VolumeLabel}  {d.AvailableFreeSpace/1073741824d:F0} GB free").ToList();DriveBox.SelectedIndex=0;}
 string Root()=>DriveBox.SelectedItem?.ToString()?.Split(' ')[0]??"C:\\";
 async void Scan_Click(object s,RoutedEventArgs e){cts?.Cancel();cts=new();Status.Text="Scanning…";try{result=await StorageScanner.ScanAsync(Root(),new Progress<string>(p=>Status.Text="Scanning "+p),cts.Token);Categories.ItemsSource=result.Groups.Select(g=>new CategoryRow(g.Key,g.Count(),g.Sum(x=>x.Bytes))).ToList();Status.Text=$"Found {result.Files.Count:N0} files · {result.TotalBytes/1073741824d:F1} GB";}catch(OperationCanceledException){Status.Text="Scan stopped.";}}
 void Stop_Click(object s,RoutedEventArgs e)=>cts?.Cancel();
 void Categories_Changed(object s,SelectionChangedEventArgs e){if(result is null||Categories.SelectedItem is not CategoryRow row)return;FilesGrid.ItemsSource=result.Files.Where(x=>x.Category==row.Name).OrderByDescending(x=>x.Bytes);}
 void Delete_Click(object s,RoutedEventArgs e){var items=FilesGrid.SelectedItems.Cast<FileItem>().ToList();if(items.Count==0)return;if(MessageBox.Show($"Move {items.Count} selected file(s) to the Recycle Bin?","SmartRAM",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;foreach(var i in items){try{StorageScanner.DeleteToRecycleBin(i.Path);}catch{}}Status.Text="Selected files moved to Recycle Bin. Rescan to refresh totals.";}
 record CategoryRow(string Name,int Files,long Bytes){public override string ToString()=>$"{Name}   {Files:N0} files   {Bytes/1073741824d:F1} GB";}
}