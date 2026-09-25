using System.IO;
using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Principal;
namespace SmartRAM;
public record PagefileBackup(bool Automatic,string PagingFiles);
public static class VirtualMemoryManager {
 const string MM=@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
 public static bool IsAdministrator(){using var id=WindowsIdentity.GetCurrent();return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);}
 public static PagefileBackup Capture(){using var k=Registry.LocalMachine.OpenSubKey(MM);bool auto=true;try{using var c=new System.Management.ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem");foreach(System.Management.ManagementObject x in c.Get())auto=Convert.ToBoolean(x["AutomaticManagedPagefile"]);}catch{} var a=k?.GetValue("PagingFiles") as string[];return new(auto,a is null?"":string.Join("|",a));}
 public static void SaveBackup(PagefileBackup b){var d=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SmartRAM");Directory.CreateDirectory(d);File.WriteAllLines(Path.Combine(d,"pagefile-backup.txt"),new[]{b.Automatic.ToString(),b.PagingFiles});}
 public static PagefileBackup? LoadBackup(){var p=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SmartRAM","pagefile-backup.txt");if(!File.Exists(p))return null;var l=File.ReadAllLines(p);return l.Length>=2?new(bool.Parse(l[0]),l[1]):null;}
 public static void Apply(double gb){if(!IsAdministrator())throw new UnauthorizedAccessException("Administrator permission is required."); var b=Capture();SaveBackup(b);SetAutomatic(false);int mb=(int)Math.Round(gb*1024);using var k=Registry.LocalMachine.OpenSubKey(MM,true)??throw new InvalidOperationException("Memory Management registry key unavailable.");k.SetValue("PagingFiles",new[]{$"C:\\pagefile.sys {mb} {mb}"},RegistryValueKind.MultiString);}
 public static void Restore(){if(!IsAdministrator())throw new UnauthorizedAccessException("Administrator permission is required.");var b=LoadBackup()??throw new InvalidOperationException("No SmartRAM backup exists.");SetAutomatic(b.Automatic);using var k=Registry.LocalMachine.OpenSubKey(MM,true)??throw new InvalidOperationException("Memory Management registry key unavailable.");var vals=b.PagingFiles.Split('|',StringSplitOptions.RemoveEmptyEntries);if(vals.Length>0)k.SetValue("PagingFiles",vals,RegistryValueKind.MultiString);}
 static void SetAutomatic(bool value){using var cs=new System.Management.ManagementClass("Win32_ComputerSystem");foreach(System.Management.ManagementObject o in cs.GetInstances()){o["AutomaticManagedPagefile"]=value;o.Put();break;}}
 public static void RelaunchAsAdmin(){var psi=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas"};Process.Start(psi);Environment.Exit(0);}
}