using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Clikstp.App.Tray;

/// <summary>
/// The notification-area icon, straight on the Windows API (no Windows Forms, so the app stays a plain .NET 10 app). It
/// owns a hidden window on its own thread, which receives the icon's clicks:
/// <list type="bullet">
/// <item>left click: <see cref="TrayCommand.Open"/>; right click: the menu (<see cref="TrayModel.Menu"/>);</item>
/// <item>Explorer restarting (the "TaskbarCreated" message): the icon is added again;</item>
/// <item><see cref="Refresh"/> (any thread): tooltip, icon and menu are redrawn from the state on the tray's thread.</item>
/// </list>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NativeTray : IDisposable
{
    private const uint WM_APP = 0x8000;
    private const uint WM_TRAY = WM_APP + 1;      // the icon's mouse messages
    private const uint WM_REFRESH = WM_APP + 2;   // Refresh() from another thread
    private const uint WM_CLOSE = 0x0010, WM_DESTROY = 0x0002, WM_COMMAND = 0x0111, WM_NULL = 0x0000;
    private const uint WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;
    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    private const int SM_CXSMICON = 49, SM_CYSMICON = 50;

    private readonly Func<TrayState> _state;
    private readonly Action<TrayCommand> _command;
    private readonly string _iconPath, _stoppedIconPath;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly WndProc _wndProc;   // kept alive: Windows holds a pointer to it
    private IntPtr _hwnd, _icon, _stoppedIcon;
    private uint _taskbarCreated;
    private bool _added;
    private Exception? _startError;

    /// <param name="state">The app as it is now; called on the tray's thread.</param>
    /// <param name="command">A menu item or click; called on the tray's thread, so it must not block for long.</param>
    public NativeTray(Func<TrayState> state, Action<TrayCommand> command, string iconPath, string stoppedIconPath)
    {
        _state = state;
        _command = command;
        _iconPath = iconPath;
        _stoppedIconPath = stoppedIconPath;
        _wndProc = Proc;
        _thread = new Thread(Loop) { IsBackground = true, Name = "CLIKSTP tray" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Show the icon. Throws when Windows refuses (the reason is in the exception).</summary>
    public void Start()
    {
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(10));
        if (_startError is not null) throw _startError;
    }

    /// <summary>Redraw the tooltip and icon from the current state. Any thread.</summary>
    public void Refresh()
    {
        if (_hwnd != IntPtr.Zero) PostMessage(_hwnd, WM_REFRESH, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero) PostMessage(_hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(3));
    }

    // --- The tray's thread ----------------------------------------------------------------------------

    private void Loop()
    {
        try
        {
            var cls = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = GetModuleHandle(null),
                lpszClassName = "ClikstpTrayWindow",
            };
            if (RegisterClassEx(ref cls) == 0 && Marshal.GetLastWin32Error() != 1410 /* class already exists */)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't register the tray window class");
            // A hidden top-level window rather than a message-only one: only top-level windows hear "TaskbarCreated".
            _hwnd = CreateWindowEx(0, "ClikstpTrayWindow", "CLIKSTP", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, cls.hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't create the tray window");
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

            int cx = GetSystemMetrics(SM_CXSMICON), cy = GetSystemMetrics(SM_CYSMICON);
            _icon = LoadImage(IntPtr.Zero, _iconPath, IMAGE_ICON, cx, cy, LR_LOADFROMFILE);
            _stoppedIcon = LoadImage(IntPtr.Zero, _stoppedIconPath, IMAGE_ICON, cx, cy, LR_LOADFROMFILE);
            if (_icon == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), $"Couldn't load the tray icon {_iconPath}");
            if (_stoppedIcon == IntPtr.Zero) _stoppedIcon = _icon;

            AddIcon();
        }
        catch (Exception ex) { _startError = ex; }
        finally { _ready.Set(); }
        if (_startError is not null) return;

        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_TRAY)
            {
                uint mouse = (uint)(lParam.ToInt64() & 0xFFFF);
                if (mouse == WM_LBUTTONUP) _command(TrayCommand.Open);
                else if (mouse is WM_RBUTTONUP or WM_CONTEXTMENU) ShowMenu();
                return IntPtr.Zero;
            }
            if (msg == WM_REFRESH) { UpdateIcon(); return IntPtr.Zero; }
            if (msg == _taskbarCreated && _taskbarCreated != 0) { _added = false; AddIcon(); return IntPtr.Zero; }
            if (msg == WM_CLOSE) { RemoveIcon(); DestroyWindow(hwnd); return IntPtr.Zero; }
            if (msg == WM_DESTROY) { PostQuitMessage(0); return IntPtr.Zero; }
        }
        catch { /* a bad state read must never take the tray down */ }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var items = TrayModel.Menu(_state());
        IntPtr menu = CreatePopupMenu();
        try
        {
            foreach (var item in items)
            {
                if (item.Command is not { } command) { AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null); continue; }
                uint flags = MF_STRING | (item.Enabled ? 0 : MF_GRAYED) | (item.Checked ? MF_CHECKED : 0);
                AppendMenu(menu, flags, (UIntPtr)(uint)command, item.Text);
                if (item.Bold) SetMenuDefaultItem(menu, (uint)command, 0);
            }
            GetCursorPos(out var pt);
            // Without this the menu doesn't close when you click elsewhere (a documented Windows quirk).
            SetForegroundWindow(_hwnd);
            uint chosen = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (chosen != 0 && Enum.IsDefined(typeof(TrayCommand), (int)chosen)) _command((TrayCommand)chosen);
        }
        finally { DestroyMenu(menu); }
    }

    private void AddIcon()
    {
        var data = Data();
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
    }

    private void UpdateIcon()
    {
        if (!_added) { AddIcon(); return; }
        var data = Data();
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private void RemoveIcon()
    {
        if (!_added) return;
        var data = Data();
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _added = false;
    }

    private NOTIFYICONDATA Data()
    {
        var state = _state();
        return new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            hIcon = state.Running ? _icon : _stoppedIcon,
            szTip = TrayModel.Tooltip(state),
        };
    }

    // --- Windows API --------------------------------------------------------------------------------------

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX cls);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int cx, int cy, uint load);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
}
