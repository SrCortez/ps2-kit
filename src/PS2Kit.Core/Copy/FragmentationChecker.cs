using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PS2Kit.Core.Copy;

/// <summary>Counts the physical extents of a file (1 = contiguous) using FSCTL_GET_RETRIEVAL_POINTERS.</summary>
public static class FragmentationChecker
{
    private const uint FsctlGetRetrievalPointers = 0x00090073;
    private const int ErrorHandleEof = 38;
    private const int ErrorMoreData = 234;
    private const int HeaderSize = 16;   // ExtentCount (4) + padding (4) + StartingVcn (8)
    private const int ExtentSize = 16;   // NextVcn (8) + Lcn (8)

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code,
        byte[] inBuffer, int inSize, byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

    /// <summary>
    /// Number of extents. A file with no allocated clusters (empty, or small data stored inside the
    /// NTFS record: ERROR_HANDLE_EOF) counts as 0 extents. On non-Windows systems returns 1 (unknown, assumed contiguous).
    /// </summary>
    public static int CountExtents(string path)
    {
        if (!OperatingSystem.IsWindows()) return 1;

        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        var output = new byte[64 * 1024];
        var input = new byte[8];
        long startVcn = 0;
        int total = 0;
        while (true)
        {
            BinaryPrimitives.WriteInt64LittleEndian(input, startVcn);
            bool ok = DeviceIoControl(handle, FsctlGetRetrievalPointers, input, input.Length,
                output, output.Length, out _, IntPtr.Zero);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            if (err == ErrorHandleEof) return total;
            if (!ok && err != ErrorMoreData)
                throw new IOException($"Não consegui conferir a fragmentação do arquivo (erro do Windows {err}).");

            int count = BinaryPrimitives.ReadInt32LittleEndian(output);
            total += count;
            if (ok || count == 0) return total;
            // More extents remain: continue from where the last returned extent ends.
            startVcn = BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(HeaderSize + (count - 1) * ExtentSize));
        }
    }
}
