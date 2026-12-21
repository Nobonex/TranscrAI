using System.Runtime.InteropServices;
using Microsoft.Maui.Platform;
using Microsoft.UI.Windowing;
using Xaml = Microsoft.UI.Xaml;

namespace TranscrAI.WinUI;

// Only the hidden workspace owns an icon. The floating controls have their
// own windows and can bring the workspace back without using the tray.
internal sealed partial class SystemTray
{
    private const uint Callback = 0x8000 + 1; // WM_APP + 1
    private const uint IconId = 1;
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private Xaml.Window? _hidden;
    internal bool Exiting { get; private set; }

    internal void Hide(Xaml.Window window)
    {
        if (_taskbarCreated == 0 || !AddIcon(window))
        {
            // Never strand a hidden app if Explorer is unavailable.
            (window.AppWindow.Presenter as OverlappedPresenter)?.Minimize();
            return;
        }
        _hidden = window;
        window.AppWindow.Hide();
    }

    internal void RemoveIcon()
    {
        if (_hidden is not { } window)
            return;
        _hidden = null;
        Notify(Delete, WinRT.Interop.WindowNative.GetWindowHandle(window));
    }

    internal void Open(Xaml.Window window)
    {
        if (!window.AppWindow.IsVisible)
            window.AppWindow.Show();
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        if (_hidden == window)
            RemoveIcon();
        window.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    }

    internal void OnPlatformMessage(Xaml.Window window, WindowsPlatformMessageEventArgs args)
    {
        if (_hidden != window)
            return;
        if (args.MessageId == _taskbarCreated)
        {
            if (!AddIcon(window))
                Open(window);
            return;
        }

        // NOTIFYICON_VERSION_4 packs the icon id and event into lParam.
        if (args.MessageId != Callback || (ushort)(args.LParam >> 16) != IconId)
            return;
        const ushort select = 0x400, keySelect = 0x401, contextMenu = 0x7B;
        switch ((ushort)args.LParam)
        {
            case select or keySelect:
                Open(window);
                break;
            case contextMenu:
                ShowMenu(window, args.Hwnd, (short)args.WParam, (short)(args.WParam >> 16));
                break;
        }
    }

    private void ShowMenu(Xaml.Window window, nint handle, int x, int y)
    {
        const uint open = 1, exit = 2, returnCommand = 0x100, rightButton = 2;
        var menu = CreatePopupMenu();
        if (menu == 0)
            return;
        uint command;
        try
        {
            AppendMenu(menu, 0, open, "Openen");
            AppendMenu(menu, 0, exit, "Afsluiten");
            SetForegroundWindow(handle);
            command = TrackPopupMenu(menu, returnCommand | rightButton, x, y, 0, handle, 0);
            PostMessage(handle, 0, 0, 0); // Let Explorer dismiss the menu on the next click.
        }
        finally { DestroyMenu(menu); }

        if (command is not (open or exit) || _hidden != window)
            return;
        Open(window);
        if (command == exit)
        {
            // WM_CLOSE enters the same recording, edit and dictation checks as ×.
            // Limit the bypass to this request, including when a dialog cancels it.
            Exiting = true;
            try { SendMessage(handle, 0x10, 0, 0); }
            finally { Exiting = false; }
        }
    }

    private static bool AddIcon(Xaml.Window window)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        // Borrow the workspace's small icon (WM_GETICON, ICON_SMALL2).
        var icon = SendMessage(handle, 0x7F, 2, 0);
        if (icon == 0 || (!Notify(Add, handle, icon) && !Notify(Modify, handle, icon)))
            return false;
        if (Notify(SetVersion, handle))
            return true;
        Notify(Delete, handle);
        return false;
    }

    private static unsafe bool Notify(uint action, nint handle, nint icon = 0)
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData), Window = handle, Id = IconId,
            Flags = 1 | 2 | 4 | 0x80, // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP
            Message = Callback, Icon = icon, Version = 4
        };
        "TranscrAI".AsSpan().CopyTo(new Span<char>(data.Tip, 128));
        return ShellNotifyIcon(action, &data) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct NotifyIconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, Message;
        internal nint Icon;
        internal fixed char Tip[128];
        internal uint State, StateMask;
        internal fixed char Info[256];
        internal uint Version;
        internal fixed char InfoTitle[64];
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static unsafe partial int ShellNotifyIcon(uint action, NotifyIconData* data);
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint handle, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint handle, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint handle);
    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenu(nint menu, uint flags, nuint id, string label);
    [LibraryImport("user32.dll")]
    private static partial uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint handle, nint rect);
    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint menu);
}
