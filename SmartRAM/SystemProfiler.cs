using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.Management;
namespace SmartRAM;
public record PcProfile(string Cpu,string Windows,double RamGb,string DiskModel,string DiskKind,double DiskGb,double FreeGb,string PageFile,double PageFileGb,int LogicalCores,double FreePercent);
public static class SystemProfiler {
 public static PcProfile Scan(){
  string cpu=Q("Win32_Processor","Name"), os=Environment.OSVersion.VersionString;
  double ram=0; try{ram=Convert.ToDouble(Q("Win32_ComputerSystem","TotalPhysicalMemory"))/1073741824d;}catch{}
  var root=Path.GetPathRoot(Environment.SystemDirectory)!; var di=new DriveInfo(root);
  string model="Unknown",kind="Unknown";
  try{using var s=new ManagementObjectSearcher("SELECT Model,MediaType,InterfaceType,PNPDeviceID FROM Win32_DiskDrive"); foreach(ManagementObject d in s.Get()){model=$"{d["Model"]}"; var all=($"{d["Model"]} {d["MediaType"]} {d["InterfaceType"]} {d["PNPDeviceID"]}").ToUpperInvariant(); kind=all.Contains("NVME")?"NVMe SSD":all.Contains("SSD")?"SSD":all.Contains("USB")?"USB storage":all.Contains("FIXED")?"Fixed disk":"Disk"; break;}}catch{}
  double pf=0; string pfText="System managed / not reported";
  try{using var s=new ManagementObjectSearcher("SELECT Name,AllocatedBaseSize FROM Win32_PageFileUsage"); var parts=new List<string>(); foreach(ManagementObject p in s.Get()){double mb=Convert.ToDouble(p["AllocatedBaseSize"]??0);pf+=mb/1024d;parts.Add($"{p["Name"]} ({mb/1024d:F1} GB)");} if(parts.Count>0)pfText=string.Join(", ",parts);}catch{}
  double disk=di.TotalSize/1073741824d, free=di.AvailableFreeSpace/1073741824d; return new(cpu,os,ram,model,kind,disk,free,pfText,pf,Environment.ProcessorCount,disk>0?free/disk*100:0);
 }
 static string Q(string cls,string prop){try{using var s=new ManagementObjectSearcher($"SELECT {prop} FROM {cls}"); foreach(ManagementObject x in s.Get())return $"{x[prop]}".Trim();}catch{} return "Unknown";}
}
public record BenchResult(double WriteMbps,double ReadMbps);
public static class StorageBenchmark {
 public static async Task<BenchResult> RunAsync(){
  var path=Path.Combine(Path.GetTempPath(),"redram-bench.tmp"); const int size=64*1024*1024; byte[] buf=new byte[1024*1024]; new Random(42).NextBytes(buf);
  try{
   var root=Path.GetPathRoot(path)!;var di=new DriveInfo(root);if(di.AvailableFreeSpace<512L*1024*1024)throw new InvalidOperationException("Benchmark blocked because the temporary drive has less than 512 MB free.");
   var sw=Stopwatch.StartNew(); await using(var fs=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,buf.Length,FileOptions.SequentialScan|FileOptions.WriteThrough)){for(int i=0;i<64;i++)await fs.WriteAsync(buf); await fs.FlushAsync();} sw.Stop(); double w=64/sw.Elapsed.TotalSeconds;
   sw.Restart(); await using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,buf.Length,FileOptions.SequentialScan)){while(await fs.ReadAsync(buf)>0){}} sw.Stop(); return new(w,64/sw.Elapsed.TotalSeconds);
  }finally{try{if(File.Exists(path))File.Delete(path);}catch{}}
 }
}
public record Recommendation(string Title,string Detail,double SuggestedGb);
public static class RecommendationEngine {
 public static Recommendation Build(PcProfile p,BenchResult? b){
  if(p.FreePercent<10)return new("Free disk space first","System drive has less than 10% free space. SmartRAM will not recommend a larger pagefile until more storage is available.",0);
  if(p.RamGb>=32)return new("Windows-managed memory recommended","This PC already has substantial physical RAM. RED RAM recommends monitoring first and changing virtual memory only if measured commit pressure requires it.",0);
  double target=p.RamGb<=4?Math.Min(16,p.FreeGb*.10):p.RamGb<=8?Math.Min(24,p.FreeGb*.12):Math.Min(16,p.FreeGb*.08);
  if(b is {ReadMbps:<150})return new("Hardware upgrade preferred","Storage appears relatively slow for heavy paging. Keep Windows pagefile enabled; additional physical RAM is likely the better upgrade.",0);
  if(target<4)return new("Keep Windows defaults","Free storage is too limited for SmartRAM to recommend a larger SSD-backed allocation safely.",0);
  return new("Good candidate for adaptive virtual memory",$"Based on {p.RamGb:F0} GB RAM, {p.DiskKind}, {p.FreeGb:F0} GB free storage{(b is null?"":$" and measured {b.ReadMbps:F0} MB/s sequential read")}, RED RAM can test up to about {target:F0} GB of virtual-memory capacity. This increases memory headroom, not physical RAM speed.",Math.Round(target));
 }
}