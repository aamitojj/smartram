using System.IO;
using System.Text.Json;
namespace SmartRAM;
public record BaselineMetrics(DateTime CapturedAt,int Samples,double PeakPhysicalLoad,double AverageCommit,double PeakCommit,double AverageDiskLatency,double AveragePageReads);
public record ImpactComparison(BaselineMetrics Before,BaselineMetrics After,double CommitChange,double LatencyChange,double PageReadsChange,string Verdict);
public static class ImpactStore{
 static string Dir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SmartRAM");
 static string BeforePath=>Path.Combine(Dir,"baseline-before.json");
 public static void SaveBefore(BaselineMetrics m){Directory.CreateDirectory(Dir);File.WriteAllText(BeforePath,JsonSerializer.Serialize(m,new JsonSerializerOptions{WriteIndented=true}));}
 public static BaselineMetrics? LoadBefore(){try{return File.Exists(BeforePath)?JsonSerializer.Deserialize<BaselineMetrics>(File.ReadAllText(BeforePath)):null;}catch{return null;}}
 public static ImpactComparison Compare(BaselineMetrics b,BaselineMetrics a){
  double commit=a.AverageCommit-b.AverageCommit,lat=a.AverageDiskLatency-b.AverageDiskLatency,reads=a.AveragePageReads-b.AveragePageReads;
  int better=(commit<-3?1:0)+(lat<-2?1:0)+(reads<-5?1:0),worse=(commit>3?1:0)+(lat>2?1:0)+(reads>5?1:0);
  string verdict=better>worse?"Measured indicators improved":worse>better?"Measured indicators worsened":"No clear measured change";
  return new(b,a,commit,lat,reads,verdict);
 }
}
public sealed class MeasurementSession{
 readonly List<PerformanceSnapshot> samples=new();readonly List<double> loads=new();
 public bool Running{get;private set;}
 public void Start(){samples.Clear();loads.Clear();Running=true;}
 public void Add(PerformanceSnapshot s,double load){if(Running){samples.Add(s);loads.Add(load);}}
 public BaselineMetrics? Stop(){Running=false;if(samples.Count<5)return null;return new(DateTime.Now,samples.Count,loads.Max(),samples.Average(x=>x.CommitPercent),samples.Max(x=>x.CommitPercent),samples.Average(x=>x.DiskLatencyMs),samples.Average(x=>x.PageReadsPerSec));}
}