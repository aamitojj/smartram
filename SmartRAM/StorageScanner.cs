using System.IO;
namespace SmartRAM;
public enum FileSafety { Protected, Review, SafeToClean }
public record FileItem(string Path,long Bytes,string Category,FileSafety Safety,string Reason);
public record StorageScanResult(string Root,IReadOnlyList<FileItem> Files,long TotalBytes){
 public IEnumerable<IGrouping<string,FileItem>> Groups=>Files.GroupBy(x=>x.Category).OrderByDescending(g=>g.Sum(x=>x.Bytes));
 public long SafeBytes=>Files.Where(x=>x.Safety==FileSafety.SafeToClean).Sum(x=>x.Bytes);
}
public static class StorageScanner{
 static readonly HashSet<string> Video=new(StringComparer.OrdinalIgnoreCase){".mp4",".mkv",".avi",".mov",".wmv",".webm",".m4v"};
 static readonly HashSet<string> Images=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".gif",".webp",".bmp",".heic",".tiff"};
 static readonly HashSet<string> Audio=new(StringComparer.OrdinalIgnoreCase){".mp3",".wav",".flac",".aac",".m4a",".ogg",".wma"};
 static readonly HashSet<string> Docs=new(StringComparer.OrdinalIgnoreCase){".pdf",".doc",".docx",".xls",".xlsx",".ppt",".pptx",".txt",".csv",".rtf"};
 static readonly HashSet<string> Archives=new(StringComparer.OrdinalIgnoreCase){".zip",".rar",".7z",".tar",".gz",".iso"};
 static string Category(string ext)=>Video.Contains(ext)?"Videos":Images.Contains(ext)?"Images":Audio.Contains(ext)?"Audio":Docs.Contains(ext)?"Documents":Archives.Contains(ext)?"Archives":"Other";
 static (FileSafety,string) Safety(string path){
  var p=Path.GetFullPath(path);var win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);var pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
  if(p.StartsWith(win,StringComparison.OrdinalIgnoreCase)||p.StartsWith(pf,StringComparison.OrdinalIgnoreCase)||(!string.IsNullOrWhiteSpace(pf86)&&p.StartsWith(pf86,StringComparison.OrdinalIgnoreCase))||p.Contains("\\System Volume Information\\",StringComparison.OrdinalIgnoreCase)||p.Contains("\\Recovery\\",StringComparison.OrdinalIgnoreCase)||p.EndsWith("pagefile.sys",StringComparison.OrdinalIgnoreCase)||p.EndsWith("hiberfil.sys",StringComparison.OrdinalIgnoreCase)||p.EndsWith("swapfile.sys",StringComparison.OrdinalIgnoreCase))return(FileSafety.Protected,"Windows/application file");
  var temp=Path.GetTempPath();if(p.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||p.Contains("\\Temp\\",StringComparison.OrdinalIgnoreCase)||p.Contains("\\Cache\\",StringComparison.OrdinalIgnoreCase))return(FileSafety.SafeToClean,"Temporary/cache candidate");
  return(FileSafety.Review,"User review required");
 }
 public static async Task<StorageScanResult> ScanAsync(string root,IProgress<string>? progress=null,CancellationToken ct=default)=>await Task.Run(()=>{
  var list=new List<FileItem>();var pending=new Stack<string>();pending.Push(root);
  while(pending.Count>0){ct.ThrowIfCancellationRequested();var dir=pending.Pop();try{foreach(var d in Directory.EnumerateDirectories(dir)){try{var a=File.GetAttributes(d);if(!a.HasFlag(FileAttributes.ReparsePoint))pending.Push(d);}catch{}}foreach(var file in Directory.EnumerateFiles(dir)){ct.ThrowIfCancellationRequested();try{var i=new FileInfo(file);var s=Safety(file);list.Add(new(file,i.Length,Category(i.Extension),s.Item1,s.Item2));}catch{}}progress?.Report(dir);}catch(UnauthorizedAccessException){}catch(IOException){}}
  return new(root,list,list.Sum(x=>x.Bytes));},ct);
 public static bool CanDelete(FileItem item)=>item.Safety!=FileSafety.Protected;
 public static void DeleteToRecycleBin(FileItem item){if(!CanDelete(item))throw new InvalidOperationException("SmartRAM blocked deletion of a protected file.");Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);}
}