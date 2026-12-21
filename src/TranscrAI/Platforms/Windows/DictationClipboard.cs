using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TranscrAI.Services;

// WinRT's clipboard can reject writes while another app has focus. Publish
// plain Unicode text immediately, so it remains pasteable after TranscrAI exits.
internal static partial class DictationClipboard
{
    internal static async Task SetTextAsync(string text)
    {
        if (Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window window)
            throw new InvalidOperationException();
        var owner = WinRT.Interop.WindowNative.GetWindowHandle(window);
        using var buffer = CreateBuffer(text);
        // Clipboard managers can briefly hold the lock. Never block the UI
        // thread or hold the clipboard open across an await.
        for (var attempt = 0; OpenClipboard(owner) == 0; attempt++)
        {
            if (attempt == 4)
                throw new IOException();
            await Task.Delay(25);
        }
        try
        {
            const uint unicodeText = 13;
            if (EmptyClipboard() == 0 || SetClipboardData(unicodeText, buffer) == 0)
                throw new IOException();
            buffer.SetHandleAsInvalid(); // Windows now owns the allocation.
        }
        finally { CloseClipboard(); }
    }

    private static unsafe GlobalMemory CreateBuffer(string text)
    {
        // The entire allocation is shared, including any padding after the text.
        const uint movable = 0x0002, zeroInit = 0x0040;
        var memory = GlobalAlloc(movable | zeroInit, ((nuint)text.Length + 1) * sizeof(char));
        if (memory.IsInvalid)
            throw new IOException();
        var pointer = GlobalLock(memory);
        if (pointer == 0)
        {
            memory.Dispose();
            throw new IOException();
        }
        try
        {
            var chars = new Span<char>((void*)pointer, text.Length + 1);
            text.CopyTo(chars);
            chars[^1] = '\0';
        }
        finally { GlobalUnlock(memory); }
        return memory;
    }

    private sealed class GlobalMemory() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => GlobalFree(handle) == 0;
    }

    [LibraryImport("kernel32.dll")]
    private static partial GlobalMemory GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(GlobalMemory memory);
    [LibraryImport("kernel32.dll")]
    private static partial int GlobalUnlock(GlobalMemory memory);
    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalFree(nint memory);
    [LibraryImport("user32.dll")]
    private static partial int OpenClipboard(nint owner);
    [LibraryImport("user32.dll")]
    private static partial int EmptyClipboard();
    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint format, GlobalMemory memory);
    [LibraryImport("user32.dll")]
    private static partial int CloseClipboard();
}
