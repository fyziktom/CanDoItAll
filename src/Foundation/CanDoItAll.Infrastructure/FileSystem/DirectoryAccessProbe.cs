using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CanDoItAll.Infrastructure.FileSystem;

public static class DirectoryAccessProbe {
    public static bool CanAccess(string path, bool write, Func<string, bool> mayUseParent) {
        var createDirectory = false;
        while (true) {
            try {
                var attributes = File.GetAttributes(path);
                return attributes.HasFlag(FileAttributes.Directory) && HasDirectoryRights(path, write, createDirectory);
            } catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException) {
                if (!write || Path.GetDirectoryName(path) is not { } parent || !mayUseParent(parent)) {
                    return false;
                }
                path = parent;
                createDirectory = true;
            }
        }
    }

    private static bool HasDirectoryRights(string path, bool write, bool createDirectory) {
        if (OperatingSystem.IsWindows()) {
            const uint listDirectory = 1;
            const uint addFile = 2;
            const uint addSubdirectory = 4;
            const uint openExisting = 3;
            const uint backupSemantics = 0x02000000;
            var desiredAccess = createDirectory ? addSubdirectory : write ? addFile : listDirectory;
            using var handle = OpenDirectory(path, desiredAccess, FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
            return !handle.IsInvalid;
        }
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD()) {
            const int read = 4;
            const int writeFile = 2;
            const int traverse = 1;
            return Access(path, (write ? writeFile : read) | traverse) == 0;
        }
        return false;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle OpenDirectory(string path, uint access, FileShare share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("libc", EntryPoint = "access", ExactSpelling = true)]
    private static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
}
