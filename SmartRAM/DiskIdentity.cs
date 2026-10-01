using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SmartRAM;

public record VolumeExtent(int DiskNumber, long StartingOffset, long ExtentLength);
public record VolumeIdentity(string Drive, bool Native, IReadOnlyList<VolumeExtent> Extents, string Detail);

public static class DiskIdentity
{
    const uint GenericRead = 0x80000000, ShareRead = 1, ShareWrite = 2, OpenExisting = 3;
    const uint IoctlVolumeGetDiskExtents = 0x00560000;

    public static VolumeIdentity Identify(string drive)
    {
        var letter = drive.TrimEnd('\\');
        try
        {
            using var h = CreateFile(@"\\.\" + letter, GenericRead, ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (h.IsInvalid) return new(letter, false, Array.Empty<VolumeExtent>(), "Native volume open failed; same-disk check will use the volume letter only.");
            int size = Marshal.SizeOf<VolumeDiskExtents>() + Marshal.SizeOf<DiskExtent>() * 8;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (!DeviceIoControl(h, IoctlVolumeGetDiskExtents, IntPtr.Zero, 0, buf, (uint)size, out _, IntPtr.Zero))
                    return new(letter, false, Array.Empty<VolumeExtent>(), "Disk extents were not returned.");
                int count = Marshal.ReadInt32(buf);
                var list = new List<VolumeExtent>();
                int off = 8;
                for (int i = 0; i < count && i < 8; i++)
                {
                    int disk = Marshal.ReadInt32(buf, off);
                    long start = Marshal.ReadInt64(buf, off + 8);
                    long len = Marshal.ReadInt64(buf, off + 16);
                    list.Add(new(disk, start, len));
                    off += 24;
                }
                return new(letter, true, list, list.Count == 0 ? "No extents." : "Physical disk " + string.Join(",", list.Select(e => e.DiskNumber)));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch (Exception ex) { return new(letter, false, Array.Empty<VolumeExtent>(), ex.Message); }
    }

    public static bool SamePhysicalDisk(string sourceDrive, string destinationPath)
    {
        var destRoot = Path.GetPathRoot(Path.GetFullPath(destinationPath));
        if (string.IsNullOrWhiteSpace(destRoot)) return true;
        if (string.Equals(destRoot.TrimEnd('\\'), sourceDrive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
        var src = Identify(sourceDrive);
        var dst = Identify(destRoot);
        if (!src.Native || !dst.Native || src.Extents.Count == 0 || dst.Extents.Count == 0) return false;
        return src.Extents.Select(e => e.DiskNumber).Intersect(dst.Extents.Select(e => e.DiskNumber)).Any();
    }

    [StructLayout(LayoutKind.Sequential)] struct DiskExtent { public int DiskNumber; public long StartingOffset; public long ExtentLength; }
    [StructLayout(LayoutKind.Sequential)] struct VolumeDiskExtents { public int NumberOfDiskExtents; public DiskExtent First; }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, uint inSize, IntPtr output, uint outSize, out uint returned, IntPtr overlapped);
}
