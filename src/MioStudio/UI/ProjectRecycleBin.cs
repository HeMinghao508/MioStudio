using System.Runtime.InteropServices;
using MioStudio.Core;

namespace MioStudio.UI;

// Ask the shell to recycle one exact file. Never retry a failure with File.Delete.
internal static class ProjectRecycleBin
{
    private static readonly Guid ShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    public static bool Move(string path, nint owner)
    {
        if (!ProjectStore.Local(path) || !Path.GetExtension(path).Equals(".miostudio", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(path) || (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            return false;

        const uint recycleOnDelete = 0x00080000, addUndoRecord = 0x20000000, warnOnPermanentDelete = 0x4000;
        const uint noConnectedFiles = 0x2000, noConfirmation = 0x10, silent = 0x4;
        var operation = (IFileOperation)new FileOperation();
        try
        {
            operation.SetOwnerWindow(owner);
            operation.SetOperationFlags(recycleOnDelete | addUndoRecord | warnOnPermanentDelete |
                                        noConnectedFiles | noConfirmation | silent);
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(Path.GetFullPath(path), 0, in ShellItem, out var item));
            try { operation.DeleteItem(item, 0); }
            finally { Marshal.Release(item); }
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            return !aborted && !File.Exists(path);
        }
        finally { Marshal.ReleaseComObject(operation); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);

    [ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
    private class FileOperation { }

    // IFileOperation must retain the native vtable order, including unused slots.
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint text);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint hwnd);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint folder, nint name, nint sink);
        void MoveItems(nint items, nint folder);
        void CopyItem(nint item, nint folder, nint name, nint sink);
        void CopyItems(nint items, nint folder);
        void DeleteItem(nint item, nint sink);
        void DeleteItems(nint items);
        void NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
