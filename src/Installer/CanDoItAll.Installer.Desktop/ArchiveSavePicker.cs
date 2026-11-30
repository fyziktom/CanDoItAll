using System.Runtime.InteropServices;

namespace CanDoItAll.Installer.Desktop;

internal static class ArchiveSavePicker {
    // WinRT FileSavePicker creates an empty file. The worker must create the ZIP only after the plan is confirmed.
    internal static string? Choose(nint owner) {
        const int capacity = 32768;
        var buffer = Marshal.AllocCoTaskMem(capacity * sizeof(char));
        try {
            var suggested = "CanDoItAll-workspace.zip\0".ToCharArray();
            Marshal.Copy(suggested, 0, buffer, suggested.Length);
            var dialog = new OpenFileName {
                Size = Marshal.SizeOf<OpenFileName>(), Owner = owner,
                Filter = "Portable workspace (*.zip)\0*.zip\0\0", FilterIndex = 1,
                File = buffer, MaxFile = capacity, Title = "Export to a new portable workspace ZIP", DefaultExtension = "zip",
                Flags = DialogFlags.Explorer | DialogFlags.NoChangeDirectory | DialogFlags.PathMustExist | DialogFlags.NoTestFileCreate
            };
            if (GetSaveFileNameW(ref dialog)) {
                return Marshal.PtrToStringUni(buffer);
            }
            var error = CommDlgExtendedError();
            return error == 0 ? null : throw new InvalidOperationException($"The archive picker failed with Windows dialog code {error}.");
        } finally {
            Marshal.FreeCoTaskMem(buffer);
        }
    }

    [Flags]
    private enum DialogFlags : uint {
        NoChangeDirectory = 0x8, PathMustExist = 0x800, NoTestFileCreate = 0x10000, Explorer = 0x80000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName {
        public int Size;
        public nint Owner, Instance;
        public string Filter;
        public nint CustomFilter;
        public int MaxCustomFilter, FilterIndex;
        public nint File;
        public int MaxFile;
        public nint FileTitle;
        public int MaxFileTitle;
        public nint InitialDirectory;
        public string Title;
        public DialogFlags Flags;
        public ushort FileOffset, FileExtension;
        public string DefaultExtension;
        public nint CustomData, Hook, TemplateName, Reserved;
        public int ReservedFlags, ExtendedFlags;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSaveFileNameW(ref OpenFileName dialog);

    [DllImport("comdlg32.dll", ExactSpelling = true)]
    private static extern uint CommDlgExtendedError();
}
