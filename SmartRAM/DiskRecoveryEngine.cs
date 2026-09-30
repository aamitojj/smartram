using System.Diagnostics;
using System.IO;
using System.Management;

namespace SmartRAM;

public enum RecoveryConfidence { Low, Medium, High }
public record DiskRecoveryAssessment(string Drive,string FileSystem,string VolumeLabel,long Capacity,long Free,bool Accessible,string Health,string Problem,RecoveryConfidence Confidence,string Evidence,string Recommendation,bool CanUseWindowsRepair,bool BitLockerLocked);
public record DiskRepairResult(bool Started,string Message);

public static class DiskRecoveryEngine {
 public static List<string> CandidateDrives(){
  var drives=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var d in DriveInfo.GetDrives())try{if(d.DriveType is DriveType.Fixed or DriveType.Removable)drives.Add(d.Name[..2]);}catch{}
  try{using var q=new ManagementObjectSearcher("SELECT DeviceID FROM Win32_LogicalDisk WHERE DriveType=2 OR DriveType=3");foreach(ManagementObject d in q.Get()){var id=$"{d["DeviceID"]}";if(id.Length>=2)drives.Add(id[..2]);}}catch{}
  return drives.OrderBy(x=>x).ToList();
 }
 public static Task<DiskRecoveryAssessment> AnalyzeAsync(string drive,CancellationToken ct)=>Task.Run(()=>{
  ct.ThrowIfCancellationRequested();drive=drive.Trim().TrimEnd('\\');if(drive.Length==1)drive+=":";string fs="Unknown",label="",health="Unknown";long cap=0,free=0;bool accessible=false,bitLockerLocked=false;var evidence=new List<string>();
  try{var di=new DriveInfo(drive+"\\");if(di.IsReady){accessible=true;fs=di.DriveFormat;label=di.VolumeLabel;cap=di.TotalSize;free=di.AvailableFreeSpace;evidence.Add("Windows can mount and read the volume.");}else evidence.Add("Windows reports the volume is not ready.");}catch(Exception ex){evidence.Add("Windows cannot mount the volume: "+ex.Message);}
  try{using var q=new ManagementObjectSearcher($"SELECT FileSystem,VolumeName,Size,FreeSpace FROM Win32_LogicalDisk WHERE DeviceID='{drive}'");foreach(ManagementObject d in q.Get()){fs=$"{d["FileSystem"]}".Trim();label=$"{d["VolumeName"]}".Trim();long.TryParse($"{d["Size"]}",out cap);long.TryParse($"{d["FreeSpace"]}",out free);}}catch{}
  try{using var q=new ManagementObjectSearcher("SELECT Status,Model FROM Win32_DiskDrive");var states=new List<string>();foreach(ManagementObject d in q.Get())states.Add($"{d["Model"]}: {d["Status"]}");if(states.Count>0){health=string.Join("; ",states);evidence.Add("Windows disk status: "+health);}}catch{}
  try{var psi=new ProcessStartInfo("manage-bde.exe",$"-status {drive}"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};using var p=Process.Start(psi);if(p!=null){var o=p.StandardOutput.ReadToEnd();p.WaitForExit(5000);bitLockerLocked=o.Contains("Lock Status:",StringComparison.OrdinalIgnoreCase)&&o.Contains("Locked",StringComparison.OrdinalIgnoreCase);if(o.Contains("BitLocker",StringComparison.OrdinalIgnoreCase))evidence.Add(bitLockerLocked?"BitLocker volume is locked.":"BitLocker status detected; volume is not reported locked.");}}catch{} var raw=string.IsNullOrWhiteSpace(fs)||fs.Equals("RAW",StringComparison.OrdinalIgnoreCase);string problem;RecoveryConfidence confidence;bool repair;
  if(bitLockerLocked){problem="The selected volume is BitLocker locked. Repair is blocked until the owner unlocks it with the recovery key or password.";confidence=RecoveryConfidence.High;repair=false;} else if(accessible&&!raw){problem="Volume is readable; a non-destructive filesystem scan is appropriate before any repair.";confidence=RecoveryConfidence.High;repair=true;}
  else if(raw){problem="Filesystem is RAW or unrecognized. SmartRAM will not format it or run write-based CHKDSK automatically.";confidence=health.Contains("OK",StringComparison.OrdinalIgnoreCase)?RecoveryConfidence.Medium:RecoveryConfidence.Low;repair=false;evidence.Add("RAW/unrecognized filesystems require recovery-first handling because filesystem repair may alter metadata.");}
  else{problem="Volume is inaccessible or not ready.";confidence=RecoveryConfidence.Low;repair=false;}
  var rec=repair?"Run a read-only Windows filesystem scan. If corruption is confirmed, SmartRAM can launch the supported repair step after confirmation.":"Do not format or initialize this drive. Recover or image the source first; write-based repair is blocked by SmartRAM.";
  return new DiskRecoveryAssessment(drive,fs,label,cap,free,accessible,health,problem,confidence,string.Join(Environment.NewLine,evidence),rec,repair,bitLockerLocked);
 },ct);
 public static async Task<string> ScanFileSystemAsync(string drive,CancellationToken ct){
  var psi=new ProcessStartInfo("chkdsk.exe",$"{drive}"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
  using var p=Process.Start(psi)??throw new InvalidOperationException("Could not start Windows disk scan.");var output=await p.StandardOutput.ReadToEndAsync(ct);var err=await p.StandardError.ReadToEndAsync(ct);await p.WaitForExitAsync(ct);return string.IsNullOrWhiteSpace(err)?output:output+Environment.NewLine+err;
 }
 public static DiskRepairResult StartWindowsRepair(string drive){
  if(!VirtualMemoryManager.IsAdministrator())return new(false,"Administrator permission is required for filesystem repair.");
  var psi=new ProcessStartInfo("chkdsk.exe",$"{drive} /f"){UseShellExecute=true,Verb="runas"};Process.Start(psi);return new(true,"Windows filesystem repair started. Do not interrupt it.");
 }
}
