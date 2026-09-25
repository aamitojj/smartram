using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
namespace SmartRAM;
public partial class MainWindow : Window {
 readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)}; readonly List<double> history=new();
 public MainWindow(){InitializeComponent(); timer.Tick+=(_,_)=>Refresh(); timer.Start(); Refresh();}
 void Refresh(){var m=new MEMORYSTATUSEX(); m.dwLength=(uint)Marshal.SizeOf<MEMORYSTATUSEX>(); if(!GlobalMemoryStatusEx(ref m))return;
 double total=m.ullTotalPhys/1073741824d, avail=m.ullAvailPhys/1073741824d, used=total-avail, commit=m.ullTotalPageFile/1073741824d;
 RamText.Text=$"{total:F1} GB"; UsedText.Text=$"{used:F1} GB"; PressureText.Text=$"{m.dwMemoryLoad}%"; VirtualText.Text=$"{commit:F1} GB";
 history.Add(m.dwMemoryLoad); if(history.Count>90)history.RemoveAt(0); Draw(); StatusText.Text=m.dwMemoryLoad>=85?"High memory pressure — SmartRAM is monitoring":"System memory is within a normal range";
 }
 void Draw(){if(Chart.ActualWidth<2||Chart.ActualHeight<2)return; Chart.Children.Clear(); var p=new Polyline{Stroke=Brushes.DeepSkyBlue,StrokeThickness=3}; for(int i=0;i<history.Count;i++)p.Points.Add(new Point(i*Math.Max(1,Chart.ActualWidth/89),Chart.ActualHeight-(history[i]/100d*Chart.ActualHeight))); Chart.Children.Add(p);}
 void Chart_SizeChanged(object s,SizeChangedEventArgs e)=>Draw(); void Analyze_Click(object s,RoutedEventArgs e)=>Refresh();
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Auto)] struct MEMORYSTATUSEX{public uint dwLength,dwMemoryLoad;public ulong ullTotalPhys,ullAvailPhys,ullTotalPageFile,ullAvailPageFile,ullTotalVirtual,ullAvailVirtual,ullAvailExtendedVirtual;}
}