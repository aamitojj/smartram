using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SmartRAM;

public static class NtfsDeletedFileRecovery
{
    public static async Task<FileRecoveryResult> RecoverNamedDeletedAsync(string drive, string destination, IProgress<RecoveryProgress>? progress, CancellationToken ct)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(destination));
        if (string.Equals(root, drive.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || DiskIdentity.SamePhysicalDisk(drive, destination))
            return new(false, "Named recovery refused: destination must be proven to be on a different physical disk.", 0, 0);
        var folder = Path.Combine(destination, "NTFS-Deleted");
        Directory.CreateDirectory(folder);
        try
        {
            using var handle = CreateFile(@"\\.\" + drive.TrimEnd('\\'), 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle.IsInvalid) return new(false, "Could not open the volume read-only for an NTFS name scan.", 0, 0);
            using var volume = new FileStream(handle, FileAccess.Read, 1024 * 1024, false);
            var boot = new byte[512];
            if (volume.Read(boot, 0, 512) != 512 || Encoding.ASCII.GetString(boot, 3, 8) != "NTFS    ")
                return new(false, "Named recovery needs a readable NTFS boot sector. Signature carving can still run.", 0, 0);
            int bps = BitConverter.ToUInt16(boot, 11);
            int spc = boot[13];
            if (bps < 512 || spc == 0) return new(false, "NTFS sector size is not usable.", 0, 0);
            long cluster = (long)bps * spc;
            long mftLcn = BitConverter.ToInt64(boot, 48);
            sbyte rs = unchecked((sbyte)boot[64]);
            int recordSize = rs > 0 ? rs * (int)cluster : 1 << -rs;
            if (recordSize < 512 || recordSize > 65536) return new(false, "NTFS record size is not usable.", 0, 0);
            var record0 = ReadRecord(volume, mftLcn * cluster, recordSize);
            if (record0 == null) return new(false, "Could not read the MFT record.", 0, 0);
            var runs = DataRuns(record0);
            if (runs.Count == 0) return new(false, "MFT data runs were not readable.", 0, 0);
            int files = 0; long bytes = 0; int scanned = 0;
            foreach (var rec in EnumerateRecords(volume, runs, cluster, recordSize, ct))
            {
                scanned++;
                if ((rec[22] & 1) != 0) continue;
                var name = FileName(rec);
                var data = await ReadDataAsync(volume, rec, cluster, 32 * 1024 * 1024, ct);
                if (name == null || data == null || data.Length == 0) continue;
                var safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
                if (safe.Length == 0) safe = "deleted";
                var path = Path.Combine(folder, $"{files:D5}-{safe}");
                await File.WriteAllBytesAsync(path, data, ct);
                files++; bytes += data.Length;
                if (files % 10 == 0) progress?.Report(new(scanned, 0, 0, $"NTFS deleted names · {files} recovered"));
                if (files >= 2000) break;
            }
            return new(true, $"NTFS name scan recovered {files} deleted file(s) with original names where the data was still present. {scanned} MFT records scanned.", files, bytes);
        }
        catch (OperationCanceledException) { return new(false, "Named recovery cancelled. Source was not written.", 0, 0); }
        catch (Exception ex) { return new(false, "Named recovery stopped safely: " + ex.Message, 0, 0); }
    }

    static byte[]? ReadRecord(FileStream volume, long offset, int size)
    {
        if (offset < 0) return null;
        var b = new byte[size];
        volume.Position = offset;
        if (volume.Read(b, 0, size) != size || b[0] != 'F' || b[1] != 'I' || b[2] != 'L' || b[3] != 'E') return null;
        int usa = BitConverter.ToUInt16(b, 4);
        int count = BitConverter.ToUInt16(b, 6);
        if (usa <= 0 || count < 2 || usa + count * 2 > b.Length) return b;
        ushort seq = BitConverter.ToUInt16(b, usa);
        for (int i = 1; i < count; i++)
        {
            int end = i * 512 - 2;
            if (end + 1 >= b.Length) break;
            if (BitConverter.ToUInt16(b, end) != seq) return null;
            b[end] = b[usa + i * 2];
            b[end + 1] = b[usa + i * 2 + 1];
        }
        return b;
    }

    static IEnumerable<byte[]> EnumerateRecords(FileStream volume, List<(long Lcn, long Clusters)> runs, long cluster, int recordSize, CancellationToken ct)
    {
        int yielded = 0;
        foreach (var run in runs)
        {
            for (long c = 0; c < run.Clusters && yielded < 200000; c++)
            {
                ct.ThrowIfCancellationRequested();
                long baseOff = (run.Lcn + c) * cluster;
                for (int o = 0; o + recordSize <= cluster && yielded < 200000; o += recordSize)
                {
                    var rec = ReadRecord(volume, baseOff + o, recordSize);
                    if (rec == null) continue;
                    yielded++;
                    yield return rec;
                }
            }
        }
    }

    static List<(long Lcn, long Clusters)> DataRuns(byte[] rec)
    {
        var runs = new List<(long, long)>();
        foreach (var a in Attributes(rec))
        {
            if (BitConverter.ToUInt32(a, 0) != 0x80 || a[8] == 0) continue;
            int map = BitConverter.ToUInt16(a, 32);
            long lcn = 0;
            for (int i = map; i < a.Length && a[i] != 0;)
            {
                int len = a[i] & 0x0F, off = a[i] >> 4; i++;
                if (len == 0 || i + len + off > a.Length) break;
                long clusters = ReadLe(a, i, len); i += len;
                long delta = off == 0 ? 0 : ReadSigned(a, i, off); i += off;
                if (off == 0) { runs.Add((-1, clusters)); continue; }
                lcn += delta; runs.Add((lcn, clusters));
            }
            break;
        }
        return runs;
    }

    static async Task<byte[]?> ReadDataAsync(FileStream volume, byte[] rec, long cluster, int cap, CancellationToken ct)
    {
        foreach (var a in Attributes(rec))
        {
            if (BitConverter.ToUInt32(a, 0) != 0x80) continue;
            if (a[8] == 0)
            {
                int len = BitConverter.ToInt32(a, 16), off = BitConverter.ToUInt16(a, 20);
                if (len <= 0 || off + len > a.Length || len > cap) return null;
                return a.AsSpan(off, len).ToArray();
            }
            long size = BitConverter.ToInt64(a, 48);
            if (size <= 0 || size > cap) return null;
            var data = new byte[size]; int filled = 0; long lcn = 0;
            int map = BitConverter.ToUInt16(a, 32);
            for (int i = map; i < a.Length && a[i] != 0 && filled < data.Length;)
            {
                int len = a[i] & 0x0F, off = a[i] >> 4; i++;
                if (i + len + off > a.Length) break;
                long clusters = ReadLe(a, i, len); i += len;
                long delta = off == 0 ? 0 : ReadSigned(a, i, off); i += off;
                long bytes = clusters * cluster;
                if (off == 0) { filled += (int)Math.Min(bytes, data.Length - filled); continue; }
                lcn += delta;
                volume.Position = lcn * cluster;
                int need = (int)Math.Min(bytes, data.Length - filled);
                int got = await volume.ReadAsync(data.AsMemory(filled, need), ct);
                filled += got;
                if (got < need) break;
            }
            return filled > 0 ? data[..filled] : null;
        }
        return null;
    }

    static string? FileName(byte[] rec)
    {
        string? win32 = null, any = null;
        foreach (var a in Attributes(rec))
        {
            if (BitConverter.ToUInt32(a, 0) != 0x30 || a[8] != 0) continue;
            int voff = BitConverter.ToUInt16(a, 20);
            if (voff + 66 > a.Length) continue;
            int nlen = a[voff + 64];
            int ns = a[voff + 65];
            if (nlen <= 0 || voff + 66 + nlen * 2 > a.Length) continue;
            var name = Encoding.Unicode.GetString(a, voff + 66, nlen * 2);
            any ??= name;
            if (ns == 1 || ns == 3) win32 = name;
        }
        return win32 ?? any;
    }

    static IEnumerable<byte[]> Attributes(byte[] rec)
    {
        int off = BitConverter.ToUInt16(rec, 20);
        while (off + 8 < rec.Length)
        {
            uint type = BitConverter.ToUInt32(rec, off);
            if (type == 0xFFFFFFFF) yield break;
            int len = BitConverter.ToInt32(rec, off + 4);
            if (len < 8 || off + len > rec.Length) yield break;
            var a = new byte[len]; Buffer.BlockCopy(rec, off, a, 0, len);
            yield return a;
            off += len;
        }
    }

    static long ReadLe(byte[] b, int o, int n) { long v = 0; for (int i = 0; i < n; i++) v |= (long)b[o + i] << (8 * i); return v; }
    static long ReadSigned(byte[] b, int o, int n) { long v = ReadLe(b, o, n); int bits = n * 8; if (n > 0 && (v & (1L << (bits - 1))) != 0) v -= 1L << bits; return v; }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
