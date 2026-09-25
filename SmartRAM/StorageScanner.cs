using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
namespace SmartRAM;
public enum FileSafety { Protected, Review, SafeToClean }
public record FileItem(string Path,long Bytes,string Category,FileSafety Safety,string Reason,DateTime CreatedAt,DateTime ModifiedAt,bool CloudOnly=false,string? DuplicateGroup=null,bool DuplicateKeeper=false,string? Owner=null,string? Ownership=null){ public string Extension=>System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant(); }
public record ScanProgress(long Files,long Bytes,long Folders,long Skipped,string Phase,string Current,double Percent);
public record StorageScanResult(string Root,IReadOnlyList<FileItem> Files,long TotalBytes,long Skipped){
 public IEnumerable<IGrouping<string,FileItem>> Groups=>Files.GroupBy(x=>x.Category).OrderByDescending(g=>g.Sum(x=>x.Bytes));
 public long SafeBytes=>Files.Where(x=>x.Safety==FileSafety.SafeToClean&&!x.CloudOnly).Sum(x=>x.Bytes);
 public long DuplicateRecoverableBytes=>Files.Where(x=>x.DuplicateGroup!=null&&!x.DuplicateKeeper).Sum(x=>x.Bytes);
}
public static class StorageScanner{
 record InstalledApp(string Name,string Root);
 static List<InstalledApp> InstalledApps(){var apps=new List<InstalledApp>();foreach(var hive in new[]{Registry.LocalMachine,Registry.CurrentUser})foreach(var keyPath in new[]{@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"})try{using var k=hive.OpenSubKey(keyPath);if(k is null)continue;foreach(var n in k.GetSubKeyNames())try{using var a=k.OpenSubKey(n);var name=a?.GetValue("DisplayName")?.ToString();var loc=a?.GetValue("InstallLocation")?.ToString();if(!string.IsNullOrWhiteSpace(name)&&!string.IsNullOrWhiteSpace(loc)&&Directory.Exists(loc))apps.Add(new(name,Path.GetFullPath(loc)));}catch{}}catch{}return apps.OrderByDescending(x=>x.Root.Length).ToList();}
 static (string? owner,string ownership) Ownership(string path,List<InstalledApp> apps){foreach(var a in apps)if(Under(path,a.Root))return(a.Name,"Installed application");var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);var pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);if(Under(path,pf)||Under(path,pf86))return(null,"Application area — owner not confirmed");if(Under(path,Environment.GetFolderPath(Environment.SpecialFolder.Windows)))return("Windows","Windows system");return(null,"User/other file");}
 static int KeeperScore(FileItem f){int s=0;var p=f.Path;if(f.CloudOnly)s-=40;if(f.Safety==FileSafety.SafeToClean)s-=50;if(p.Contains(@"\Temp\",StringComparison.OrdinalIgnoreCase))s-=40;if(p.Contains(@"\Downloads\",StringComparison.OrdinalIgnoreCase))s-=10;if(p.Contains(@"\Documents\",StringComparison.OrdinalIgnoreCase)||p.Contains(@"\Pictures\",StringComparison.OrdinalIgnoreCase)||p.Contains(@"\Videos\",StringComparison.OrdinalIgnoreCase)||p.Contains(@"\Music\",StringComparison.OrdinalIgnoreCase))s+=30;if(f.Owner is not null)s+=20;return s;}
 static readonly HashSet<string> Video=new(StringComparer.OrdinalIgnoreCase){".mp4",".mkv",".avi",".mov",".wmv",".webm",".m4v"};
 static readonly HashSet<string> Images=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".gif",".webp",".bmp",".heic",".tiff"};
 static readonly HashSet<string> Audio=new(StringComparer.OrdinalIgnoreCase){".mp3",".wav",".flac",".aac",".m4a",".ogg",".wma"};
 static readonly HashSet<string> Docs=new(StringComparer.OrdinalIgnoreCase){".pdf",".doc",".docx",".xls",".xlsx",".ppt",".pptx",".txt",".csv",".rtf"};
 static readonly HashSet<string> Archives=new(StringComparer.OrdinalIgnoreCase){".zip",".rar",".7z",".tar",".gz",".iso"};
 static string Category(string ext)=>Video.Contains(ext)?"Videos":Images.Contains(ext)?"Images":Audio.Contains(ext)?"Audio":Docs.Contains(ext)?"Documents":Archives.Contains(ext)?"Archives":"Other";
 static bool Under(string path,string root){if(string.IsNullOrWhiteSpace(root))return false;var p=Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;var r=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;return p.StartsWith(r,StringComparison.OrdinalIgnoreCase);}
 static (FileSafety,string) Safety(string path,bool cloud){
  var p=Path.GetFullPath(path);var win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);var pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
  if(Under(p,win)||Under(p,pf)||Under(p,pf86)||p.Contains("\\System Volume Information\\",StringComparison.OrdinalIgnoreCase)||p.Contains("\\Recovery\\",StringComparison.OrdinalIgnoreCase)||new[]{"pagefile.sys","hiberfil.sys","swapfile.sys"}.Any(n=>Path.GetFileName(p).Equals(n,StringComparison.OrdinalIgnoreCase)))return(FileSafety.Protected,"Windows/application file");
  if(cloud)return(FileSafety.Review,"Cloud-only — content not read or downloaded");
  var temp=Path.GetTempPath();if(Under(p,temp))return(FileSafety.SafeToClean,"Windows temporary-file candidate");
  return(FileSafety.Review,"User review required");
 }
 static bool Cloud(FileAttributes a)=>a.HasFlag(FileAttributes.Offline)||((int)a&0x00040000)!=0||((int)a&0x00400000)!=0;
 public static async Task<StorageScanResult> ScanAsync(string root,IProgress<ScanProgress>? progress=null,CancellationToken ct=default,HashSet<string>? categories=null,long minBytes=0,long maxBytes=long.MaxValue,ManualResetEventSlim? pause=null)=>await Task.Run(()=>{
  var apps=InstalledApps();var list=new List<FileItem>();var pending=new Stack<string>();pending.Push(root);long files=0,bytes=0,seenBytes=0,folders=0,skipped=0;long usedBytes=1;try{var d=new DriveInfo(Path.GetPathRoot(root)!);usedBytes=Math.Max(1,d.TotalSize-d.AvailableFreeSpace);}catch{}
  while(pending.Count>0){ct.ThrowIfCancellationRequested();pause?.Wait(ct);var dir=pending.Pop();folders++;try{
   foreach(var d in Directory.EnumerateDirectories(dir)){ct.ThrowIfCancellationRequested();try{if(!File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint))pending.Push(d);else skipped++;}catch{skipped++;}}
   foreach(var file in Directory.EnumerateFiles(dir)){ct.ThrowIfCancellationRequested();pause?.Wait(ct);try{var i=new FileInfo(file);seenBytes+=Math.Max(0,i.Length);var attrs=i.Attributes;var cloud=Cloud(attrs);var cat=Category(i.Extension);if(i.Length<minBytes||i.Length>maxBytes||(categories is not null&&categories.Count>0&&!categories.Contains(cat)))continue;var s=Safety(file,cloud);var own=Ownership(file,apps);list.Add(new(file,i.Length,cat,s.Item1,s.Item2,i.CreationTime,i.LastWriteTime,cloud,null,false,own.owner,own.ownership));files++;bytes+=i.Length;}catch{skipped++;}}
   progress?.Report(new(files,bytes,folders,skipped,"Scanning files",dir,Math.Min(99,seenBytes*100d/usedBytes)));
  }catch(UnauthorizedAccessException){skipped++;}catch(IOException){skipped++;}}
  MarkDuplicates(list,ct,progress,ref skipped,pause);progress?.Report(new(files,bytes,folders,skipped,"Complete",root,100));return new StorageScanResult(root,list,list.Sum(x=>x.Bytes),skipped);},ct);
 static void MarkDuplicates(List<FileItem> files,CancellationToken ct,IProgress<ScanProgress>? progress,ref long skipped,ManualResetEventSlim? pause){
  var matchedFiles=files.Count;var matchedBytes=files.Sum(x=>x.Bytes);
  var candidates=files.Select((f,i)=>(f,i)).Where(x=>x.f.Bytes>0&&!x.f.CloudOnly&&x.f.Safety!=FileSafety.Protected).GroupBy(x=>x.f.Bytes).Where(g=>g.Count()>1).ToList();long done=0,total=candidates.Sum(g=>g.Count());
  foreach(var group in candidates){var pre=new Dictionary<string,List<(FileItem f,int i)>>(StringComparer.OrdinalIgnoreCase);
   foreach(var x in group){ct.ThrowIfCancellationRequested();pause?.Wait(ct);try{var h=HashPrefix(x.f.Path,64*1024,ct);if(!pre.TryGetValue(h,out var l))pre[h]=l=new();l.Add(x);}catch{skipped++;}done++;progress?.Report(new(matchedFiles,matchedBytes,0,skipped,"Checking duplicates",x.f.Path,total==0?100:done*100d/total));}
   foreach(var pg in pre.Values.Where(v=>v.Count>1)){var full=new Dictionary<string,List<int>>(StringComparer.OrdinalIgnoreCase);foreach(var x in pg){ct.ThrowIfCancellationRequested();pause?.Wait(ct);try{var h=HashFile(x.f.Path,ct);if(!full.TryGetValue(h,out var l))full[h]=l=new();l.Add(x.i);}catch{skipped++;}}foreach(var pair in full.Where(x=>x.Value.Count>1)){var id=pair.Key[..12];var keeper=pair.Value.Select(idx=>(idx,item:files[idx])).OrderByDescending(x=>KeeperScore(x.item)).ThenBy(x=>x.item.ModifiedAt).First().idx;foreach(var idx in pair.Value)files[idx]=files[idx] with{DuplicateGroup=id,DuplicateKeeper=idx==keeper};}}
  }}
 static string HashPrefix(string path,int limit,CancellationToken ct){using var fs=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var b=new byte[64*1024];int left=limit,n;while(left>0&&(n=fs.Read(b,0,Math.Min(b.Length,left)))>0){ct.ThrowIfCancellationRequested();h.AppendData(b,0,n);left-=n;}return Convert.ToHexString(h.GetHashAndReset());}
 static string HashFile(string path,CancellationToken ct){using var fs=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var b=new byte[1024*1024];int n;while((n=fs.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();h.AppendData(b,0,n);}return Convert.ToHexString(h.GetHashAndReset());}
 public static bool CanDelete(FileItem item)=>item.Safety!=FileSafety.Protected&&!item.DuplicateKeeper;
 public static void DeleteToRecycleBin(FileItem item){if(!CanDelete(item))throw new InvalidOperationException("SmartRAM blocked deletion of a protected file.");Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);}
}