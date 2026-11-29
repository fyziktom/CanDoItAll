using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using CanDoItAll.Installer.Core;

namespace CanDoItAll.Installer.Cli;

[SupportedOSPlatform("windows")]
internal static class WindowsHostProcess {
    private const uint UseStandardHandles = 0x100;
    private const uint UnicodeEnvironment = 0x400;
    private const uint ExtendedStartupInfo = 0x80000;
    private const uint CreateNoWindow = 0x08000000;
    private static readonly nint HandleList = 0x20002;

    public static Process Start(ProcessStartInfo info, string logs) {
        Directory.CreateDirectory(InstallationFiles.Physical(logs));
        using var input = CreateFile("NUL", 0x80000000, 3, 0, 3, 0, 0);
        if (input.IsInvalid) {
            throw new Win32Exception();
        }
        var log = InstallationFiles.Physical(Path.Combine(logs, "web.log"));
        if (File.Exists(log)) {
            File.Move(log, InstallationFiles.Physical(Path.Combine(logs, "web.previous.log")), overwrite: true);
        }
        using var output = OpenLog(log);
        var handles = new[] { input.DangerousGetHandle(), output.DangerousGetHandle() };
        foreach (var handle in handles) {
            if (!SetHandleInformation(handle, 1, 1)) {
                throw new Win32Exception();
            }
        }
        nuint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        var attributes = Marshal.AllocHGlobal(checked((nint)size));
        var list = Marshal.AllocHGlobal(IntPtr.Size * handles.Length);
        var block = (string.Join('\0', info.Environment.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Key + "=" + p.Value)) + "\0\0").ToCharArray();
        var environment = GCHandle.Alloc(block, GCHandleType.Pinned);
        bool initialized = false;
        try {
            if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size)) {
                throw new Win32Exception();
            }
            initialized = true;
            Marshal.Copy(handles, 0, list, handles.Length);
            if (!UpdateProcThreadAttribute(attributes, 0, HandleList, list, (nuint)(IntPtr.Size * handles.Length), 0, 0)) {
                throw new Win32Exception();
            }
            var startup = new ExtendedStartup {
                Startup = new StartupInfo {
                    Size = (uint)Marshal.SizeOf<ExtendedStartup>(), Flags = UseStandardHandles,
                    StdIn = handles[0], StdOut = handles[1], StdErr = handles[1]
                }, Attributes = attributes
            };
            // Only the null input and the instance-owned log survive the CLI process.
            if (!CreateProcess(info.FileName, new StringBuilder('"' + info.FileName + '"'), 0, 0, true,
                    UnicodeEnvironment | ExtendedStartupInfo | CreateNoWindow, environment.AddrOfPinnedObject(), info.WorkingDirectory,
                    ref startup, out var child)) {
                throw new Win32Exception();
            }
            try {
                return Process.GetProcessById((int)child.ProcessId);
            } finally {
                CloseHandle(child.Thread);
                CloseHandle(child.Process);
            }
        } finally {
            if (initialized) {
                DeleteProcThreadAttributeList(attributes);
            }
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(attributes);
            Array.Clear(block);
            environment.Free();
        }
    }

    private static SafeFileHandle OpenLog(string path) =>
        File.OpenHandle(InstallationFiles.Physical(path), FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo {
        public uint Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, Columns, Rows, FillAttribute, Flags;
        public ushort ShowWindow, ReservedBytes;
        public nint Reserved2, StdIn, StdOut, StdErr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedStartup {
        public StartupInfo Startup;
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint attributes, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(nint handle, uint mask, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nuint size, nint previous, nint returned);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder command, nint processAttributes, nint threadAttributes,
        bool inherit, uint flags, nint environment, string workingDirectory, ref ExtendedStartup startup, out ProcessInformation process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
