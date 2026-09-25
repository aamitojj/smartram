using System.IO;
namespace SmartRAM;
public record FileItem(string Path,long Bytes,string Category);
public record StorageScanResult(string Root,IReadOnlyList<FileItem> Files,long TotalBytes){
 public IEnumerable<IGrouping<string,FileItem>> Groups=>Files.GroupBy(x=>x.Category).OrderByDescending(g=>g.Sum(x=>x.Bytes));
}
public static class StorageScanner{
 static readonly HashSet<string> Video=new(StringComparer.OrdinalIgnoreCase){".mp4",".mkv",".avi",".mov",".wmv",".webm",".m4v"};
 static readonly HashSet<string> Images=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".gif",".webp",".bmp",".heic",".tiff"};
 static readonly HashSet<string> Audio=new(StringComparer.OrdinalIgnoreCase){".mp3",".wav",".flac",".aac",".m4a",".ogg",".wma"};
 static readonly HashSet<string> Docs=new(StringComparer.OrdinalIgnoreCase){".pdf",".doc",".docx",".xls",".xlsx",".ppt",".pptx",".txt",".csv",".rtf"};
 static readonly HashSet<string> Archives=new(StringComparer.OrdinalIgnoreCase){".zip",".rar",".7z",".tar",".gz",".iso"};
 static string Category(string ext)=>Video.Contains(ext)?"Videos":Images.Contains(ext)?"Images":Audio.Contains(ext)?"Audio":Docs.Contains(ext)?"Documents":Archives.Contains(ext)?"Archives":"Other";
 public static async Task<StorageScanResult> ScanAsync(string root,IProgress<string>? progress=null,CancellationToken ct=default)=>await Task.Run(()=>{
  var list=new List<FileItem>();var pending=new Stack<string>();pending.Push(root);
  while(pending.Count>0){ct.ThrowIfCancellationRequested();var dir=pending.Pop();try{foreach(var d in Directory.EnumerateDirectories(dir)){try{var a=File.GetAttributes(d);if(!a.HasFlag(FileAttributes.ReparsePoint))pending.Push(d);}catch{}}foreach(var f in Directory.EnumerateFiles(dir)){ct.ThrowIfCancellationRequested();try{var i=new FileInfo(f);list.Add(new(f,i.Length,Category(i.Extension)));}catch{}}progress?.Report(dir);}catch(UnauthorizedAccessException){}catch(IOException){}}
  return new StorageScanResult(root,list,list.Sum(x=>x.Bytes));},ct);
 public static void DeleteToRecycleBin(string path){Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);}
}