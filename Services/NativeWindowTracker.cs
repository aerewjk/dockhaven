using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

public sealed class NativeWindowTracker : IDisposable
{
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectDestroy = 0x8001;
    private const uint EventObjectShow = 0x8002;
    private const uint EventObjectHide = 0x8003;
    private const uint EventObjectStateChange = 0x800A;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint EventObjectNameChange = 0x800C;
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventSystemAlert = 0x0002;
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventSkipOwnProcess = 0x0002;
    private const int ObjectWindow = 0;
    private const int ChildIdSelf = 0;
    private const int WindowOwner = 4;
    private const int GwlExStyle = -20;
    private const int GwlStyle = -16;
    private const long WsPopup = 0x80000000;
    private const long WsMinimizeBox = 0x00020000;
    private const long WsExAppWindow = 0x00040000;
    private const long WsExToolWindow = 0x00000080;
    private const uint GaRootOwner = 3;
    private const uint GaRoot = 2;
    private const uint WmClose = 0x0010;
    private const int ShowRestore = 9;
    private const int ShowMinimize = 6;
    private const uint WmSysCommand = 0x0112;
    private static readonly nint ScMinimize = 0xF020;
    private static readonly nint ScRestore = 0xF120;
    private static readonly nint ScClose = 0xF060;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private static readonly string WindowsSystemAppsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps") + Path.DirectorySeparatorChar;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _refreshTimer;
    private readonly WinEventDelegate _eventCallback;
    private readonly EnumWindowsDelegate _enumCallback;
    private readonly HashSet<nint> _notificationWindows = [];
    private nint _windowHook;
    private nint _nameChangeHook;
    private nint _systemEventHook;
    private nint _minimizeHook;
    private nint _locationHook;
    private nint _excludedWindow;
    private int _refreshQueued;
    private int _urgentRefresh;
    private bool _disposed;
    private nint _observedForeground;
    private bool _isFullScreen;
    private bool _fullScreenRefreshQueued;

    public NativeWindowTracker(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(60)
        };
        _refreshTimer.Tick += RefreshTimer_Tick;
        _eventCallback = OnWinEvent;
        _enumCallback = CollectWindow;
    }

    public event EventHandler<IReadOnlyList<TrackedWindow>>? WindowsChanged;

    public event Action<nint>? ForegroundWindowChanged;

    internal event Action<bool>? ForegroundFullScreenChanged;
    internal bool FullScreenEventsAvailable => _systemEventHook != 0 && _locationHook != 0 && _minimizeHook != 0;

    public IReadOnlyList<TrackedWindow> Snapshot { get; private set; } = [];
    internal IReadOnlyList<TrackedWindow> OtherDesktopWindows { get; private set; } = [];
    private bool _includeOtherDesktops;

    internal void TrackOtherDesktops(bool include)
    {
        if (_includeOtherDesktops == include) return;
        _includeOtherDesktops = include;
        QueueRefresh(urgent: true);
    }

    public bool NotificationsAvailable => _systemEventHook != 0;

    public void Start(nint excludedWindow)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _excludedWindow = excludedWindow;
        _windowHook = SetWinEventHook(EventObjectCreate, EventObjectHide, 0, _eventCallback, 0, 0, WineventSkipOwnProcess);
        if (_windowHook == 0)
        {
            throw new InvalidOperationException("Windows pencere bildirimleri dinlenemedi.");
        }

        _nameChangeHook = SetWinEventHook(EventObjectNameChange, EventObjectNameChange, 0, _eventCallback, 0, 0, WineventSkipOwnProcess);
        if (_nameChangeHook == 0)
        {
            UnhookWinEvent(_windowHook);
            _windowHook = 0;
            throw new InvalidOperationException("Pencere başlığı değişiklikleri dinlenemedi.");
        }

        var trackFullScreen = ForegroundFullScreenChanged is not null;
        // Fullscreen evaluation also needs the focus transition from an external app to Dockhaven.
        _systemEventHook = SetWinEventHook(EventSystemAlert, EventSystemForeground, 0, _eventCallback, 0, 0,
            trackFullScreen ? 0u : WineventSkipOwnProcess);
        _minimizeHook = SetWinEventHook(trackFullScreen ? EventSystemMinimizeStart : EventSystemMinimizeEnd,
            EventSystemMinimizeEnd, 0, _eventCallback, 0, 0, WineventSkipOwnProcess);
        if (trackFullScreen)
            _locationHook = SetWinEventHook(EventObjectStateChange, EventObjectLocationChange, 0, _eventCallback, 0, 0, WineventSkipOwnProcess);
        RefreshWindows();
        RefreshForegroundFullScreen();
        var foregroundWindow = GetForegroundWindow();
        if (foregroundWindow != 0)
        {
            ForegroundWindowChanged?.Invoke(foregroundWindow);
        }
    }

    private void OnWinEvent(nint hook, uint eventType, nint windowHandle, int objectId, int childId, uint eventThread, uint eventTime)
    {
        if (_disposed)
        {
            return;
        }

        if (eventType is EventSystemMinimizeStart or EventSystemMinimizeEnd)
        {
            QueueFullScreenRefresh();
            if (eventType == EventSystemMinimizeEnd) QueueRefresh();
            return;
        }

        if (ForegroundFullScreenChanged is not null && eventType is (EventSystemAlert or EventSystemForeground))
        {
            if (eventType == EventSystemForeground) QueueFullScreenRefresh();
            GetWindowThreadProcessId(windowHandle, out var process);
            if (process == (uint)Environment.ProcessId) return;
        }

        if (ForegroundFullScreenChanged is not null && objectId == ObjectWindow && childId == ChildIdSelf
            && eventType is (EventObjectStateChange or EventObjectLocationChange or EventObjectShow or EventObjectHide or EventObjectDestroy)
            && windowHandle != 0 && windowHandle == _observedForeground)
            QueueFullScreenRefresh();

        if (eventType == EventSystemAlert && windowHandle != 0)
        {
            _notificationWindows.Add(windowHandle);
            QueueRefresh();
            return;
        }

        if (eventType == EventSystemForeground && windowHandle != 0)
        {
            _notificationWindows.Remove(windowHandle);
            QueueRefresh(urgent: true);
            _lastReportedForeground = windowHandle;
            ForegroundWindowChanged?.Invoke(windowHandle);
            return;
        }

        if (objectId != ObjectWindow || childId != ChildIdSelf
            || eventType is not (EventObjectCreate or EventObjectDestroy or EventObjectShow or EventObjectHide or EventObjectNameChange))
        {
            return;
        }

        // Apps (Electron, browsers) create, show and rename child and helper windows constantly; only
        // top-level windows, or ones already in the dock, can change what the dock shows.
        var tracked = Snapshot.Any(window => window.Handle == windowHandle)
            || OtherDesktopWindows.Any(window => window.Handle == windowHandle);
        if (!tracked && (eventType == EventObjectDestroy || GetAncestor(windowHandle, GaRoot) != windowHandle))
        {
            return;
        }

        if (!tracked && eventType is EventObjectNameChange or EventObjectHide or EventObjectCreate)
        {
            // An untracked top-level window that is renamed, hidden or created (not yet shown) is
            // picked up by its EVENT_OBJECT_SHOW; a low-priority refresh covers late titles.
            if (eventType != EventObjectNameChange || !IsWindowVisible(windowHandle)) return;
        }

        QueueRefresh(urgent: eventType is EventObjectShow or EventObjectDestroy);
    }

    internal void QueueFullScreenRefresh()
    {
        if (_fullScreenRefreshQueued || ForegroundFullScreenChanged is null) return;
        _fullScreenRefreshQueued = true;
        _dispatcher.InvokeAsync(() =>
        {
            _fullScreenRefreshQueued = false;
            if (!_disposed) RefreshForegroundFullScreen();
        }, DispatcherPriority.Input);
    }

    private void RefreshForegroundFullScreen()
    {
        if (ForegroundFullScreenChanged is null) return;
        _observedForeground = GetForegroundWindow();
        var fullScreen = IsExternalFullScreen(_observedForeground);
        if (fullScreen == _isFullScreen) return;
        _isFullScreen = fullScreen;
        ForegroundFullScreenChanged.Invoke(fullScreen);
    }

    internal static bool IsExternalFullScreen(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out var process) == 0 || process == (uint)Environment.ProcessId
            || !IsWindowVisible(window) || IsIconic(window) || WindowPlacement.IsZoomed(window) || IsCloaked(window)) return false;
        var name = new StringBuilder(64);
        if (GetClassName(window, name, name.Capacity) == 0
            || name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!Displays.TryGetAreas(Displays.MonitorFromWindow(window, 0), out var monitor, out var work)) return false;
        return CoversFullScreen(Displays.VisibleBounds(window), monitor, work);
    }

    internal static bool CoversFullScreen(Int32Rect frame, Int32Rect monitor, Int32Rect work) =>
        !frame.IsEmpty && !monitor.IsEmpty && (work == monitor || frame != work)
        && frame.X <= monitor.X && frame.Y <= monitor.Y
        && frame.X + frame.Width >= monitor.X + monitor.Width
        && frame.Y + frame.Height >= monitor.Y + monitor.Height;

    private void QueueRefresh(bool urgent = false)
    {
        if (urgent) Interlocked.Exchange(ref _urgentRefresh, 1);
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
        {
            return;
        }

        _dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (!_disposed)
            {
                if (Interlocked.Exchange(ref _urgentRefresh, 0) != 0)
                {
                    FlushRefresh();
                }
                else if (!_refreshTimer.IsEnabled)
                {
                    // Bound the wait from the first event; later events must not postpone discovery.
                    _refreshTimer.Start();
                }
            }
        }, DispatcherPriority.Input);
    }

    private void RefreshTimer_Tick(object? sender, EventArgs e)
    {
        FlushRefresh();
    }

    private void FlushRefresh()
    {
        _refreshTimer.Stop();
        var changed = RefreshWindows();
        // Only report real changes; every report repositions the dock window.
        var foreground = GetForegroundWindow();
        if (!changed && foreground == _lastReportedForeground) return;
        _lastReportedForeground = foreground;
        ForegroundWindowChanged?.Invoke(foreground);
    }

    private nint _lastReportedForeground;

    internal int RefreshCount { get; private set; }

    private bool RefreshWindows()
    {
        RefreshCount++;
        var windows = new List<TrackedWindow>();
        var otherDesktops = new List<TrackedWindow>();
        var previousWindows = Snapshot.Concat(OtherDesktopWindows).ToDictionary(window => window.Handle);
        var state = GCHandle.Alloc(new WindowCollectionState(windows, otherDesktops, previousWindows));
        try
        {
            EnumWindows(_enumCallback, GCHandle.ToIntPtr(state));
        }
        finally
        {
            state.Free();
        }

        _notificationWindows.RemoveWhere(windowHandle => !IsWindow(windowHandle));
        var otherChanged = !OtherDesktopWindows.SequenceEqual(otherDesktops);
        OtherDesktopWindows = otherDesktops;

        if (!otherChanged && Snapshot.SequenceEqual(windows))
        {
            return false;
        }

        Snapshot = windows;
        WindowsChanged?.Invoke(this, windows);
        return true;
    }

    private bool CollectWindow(nint windowHandle, nint state)
    {
        if (windowHandle == _excludedWindow || !IsWindowVisible(windowHandle))
        {
            return true;
        }

        GetWindowThreadProcessId(windowHandle, out var id);
        if (id == Environment.ProcessId) return true;
        var extendedStyle = (long)(uint)ReadWindowStyle(windowHandle, GwlExStyle);
        if ((extendedStyle & WsExToolWindow) != 0 && (extendedStyle & WsExAppWindow) == 0)
        {
            return true;
        }

        // Owned windows are dialogs of another window, except when they ask for a taskbar button or their
        // owner is hidden: many business programs (WinForms, Delphi) keep a hidden main window that owns
        // every screen they show, and those screens are the program as far as the user can see.
        var owner = GetWindow(windowHandle, WindowOwner);
        if (owner != 0 && (extendedStyle & WsExAppWindow) == 0
            && (IsWindowVisible(owner) || ((long)(uint)ReadWindowStyle(windowHandle, GwlStyle) & WsPopup) != 0))
        {
            return true;
        }

        var titleLength = GetWindowTextLength(windowHandle);
        if (titleLength <= 0)
        {
            return true;
        }

        var title = new StringBuilder(Math.Min(titleLength + 1, 1024));
        GetWindowText(windowHandle, title, title.Capacity);
        var value = title.ToString().Trim();
        if (value.Length > 0)
        {
            if (GCHandle.FromIntPtr(state).Target is WindowCollectionState collection)
            {
                collection.Previous.TryGetValue(windowHandle, out var previous);
                var cloaked = IsCloaked(windowHandle);
                if (cloaked && (!_includeOtherDesktops || VirtualDesktops.TryIsOnCurrent(windowHandle) != false))
                {
                    return true;
                }

                var appId = previous?.AppId;
                var executablePath = previous?.ExecutablePath;
                if (previous is null)
                {
                    executablePath = GetExecutablePath(windowHandle, true, out appId);
                    if (string.Equals(Path.GetFileName(executablePath), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                        executablePath = ResolveFrameHost(windowHandle, out appId);
                }
                if (executablePath == string.Empty || IsWindowsSystemApp(executablePath))
                {
                    return true;
                }

                if (IsExplorerShellWindow(executablePath, windowHandle))
                {
                    return true;
                }

                var target = cloaked ? collection.OtherDesktops : collection.Windows;
                if (previous is not null)
                {
                    target.Add(previous with
                    {
                        Title = value,
                        HasNotification = _notificationWindows.Contains(windowHandle)
                    });
                }
                else
                {
                    target.Add(new TrackedWindow(windowHandle, value,
                        executablePath, _notificationWindows.Contains(windowHandle), appId));
                }
            }
        }

        return true;
    }

    public static bool Activate(nint windowHandle)
    {
        if (!IsWindow(windowHandle))
        {
            return false;
        }

        if (IsIconic(windowHandle))
        {
            if (IsElevated(windowHandle)) PostMessage(windowHandle, WmSysCommand, ScRestore, 0); // Windows blocks ShowWindow into an elevated program such as Task Manager
            else ShowWindow(windowHandle, ShowRestore);
        }

        var targetThread = GetWindowThreadProcessId(windowHandle, out _);
        var currentThread = GetCurrentThreadId();
        var attached = targetThread != 0 && targetThread != currentThread
            && AttachThreadInput(currentThread, targetThread, true);
        try
        {
            BringWindowToTop(windowHandle);
            if (IsElevated(windowHandle)) { SwitchToThisWindow(windowHandle, true); return true; }
            return SetForegroundWindow(windowHandle);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }
        }
    }

    public static nint GetForegroundApplicationWindow()
    {
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var processId);
        if (foreground == 0 || processId == Environment.ProcessId) return 0;
        var root = GetAncestor(foreground, GaRootOwner);
        return root != 0 ? root : foreground;
    }

    /// <summary>
    /// The window a dock click should minimize: the foreground window when it belongs to the clicked
    /// app, otherwise 0 (the click should bring the app forward instead).
    /// </summary>
    public static nint GetMinimizeTarget(nint windowHandle, string executablePath, nint? foregroundAtPress = null)
    {
        var foregroundWindow = foregroundAtPress ?? GetForegroundApplicationWindow();
        if (foregroundWindow == 0)
        {
            return 0;
        }

        var foregroundRoot = GetAncestor(foregroundWindow, GaRootOwner);
        if (foregroundRoot == 0 || !IsWindowVisible(foregroundRoot))
        {
            // A program whose hidden main window owns its screens: the screen itself, not the hidden window.
            foregroundRoot = GetAncestor(foregroundWindow, GaRoot) is var root and not 0 ? root : foregroundWindow;
        }

        // A window without a minimize button is not minimized from the dock either: programs made that way
        // (tills, kiosks) often close the screen when it is minimized.
        if (((long)(uint)ReadWindowStyle(foregroundRoot, GwlStyle) & WsMinimizeBox) == 0)
        {
            return 0;
        }

        return IsWindow(foregroundRoot) && !IsIconic(foregroundRoot)
            && (foregroundRoot == windowHandle
                || string.Equals(GetExecutablePath(foregroundRoot), executablePath, StringComparison.OrdinalIgnoreCase))
            ? foregroundRoot
            : 0;
    }

    public static bool IsMinimized(nint windowHandle) => IsWindow(windowHandle) && IsIconic(windowHandle);

    /// <summary>True for a window of a program running with more rights than Dockhaven (Task Manager): most window commands cannot reach it.</summary>
    public static bool IsElevated(nint windowHandle)
    {
        GetWindowThreadProcessId(windowHandle, out var processId);
        if (processId == 0) return false;
        var handle = OpenProcess(ProcessQueryInformation, false, processId);
        if (handle == 0) return true;
        CloseHandle(handle);
        return false;
    }

    internal static string? ExecutablePathOf(nint windowHandle) => GetExecutablePath(windowHandle);

    public static bool ToggleActivation(nint windowHandle, string executablePath, nint? foregroundAtPress = null)
    {
        if (!IsWindow(windowHandle))
        {
            return false;
        }

        var minimizeTarget = GetMinimizeTarget(windowHandle, executablePath, foregroundAtPress);
        if (minimizeTarget != 0 && IsElevated(minimizeTarget)) return PostMessage(minimizeTarget, WmSysCommand, ScMinimize, 0);
        return minimizeTarget != 0 ? ShowWindowAsync(minimizeTarget, ShowMinimize) : Activate(windowHandle);
    }

    public static bool RequestClose(nint windowHandle)
    {
        if (!IsWindow(windowHandle)) return false;
        return IsElevated(windowHandle) ? PostMessage(windowHandle, WmSysCommand, ScClose, 0) : PostMessage(windowHandle, WmClose, 0, 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_minimizeHook != 0) UnhookWinEvent(_minimizeHook);
        if (_locationHook != 0) UnhookWinEvent(_locationHook);
        _refreshTimer.Stop();
        _refreshTimer.Tick -= RefreshTimer_Tick;
        if (_windowHook != 0)
        {
            UnhookWinEvent(_windowHook);
            _windowHook = 0;
        }

        if (_nameChangeHook != 0)
        {
            UnhookWinEvent(_nameChangeHook);
            _nameChangeHook = 0;
        }

        if (_systemEventHook != 0)
        {
            UnhookWinEvent(_systemEventHook);
            _systemEventHook = 0;
        }
    }

    private delegate void WinEventDelegate(nint hook, uint eventType, nint windowHandle, int objectId, int childId, uint eventThread, uint eventTime);
    private delegate bool EnumWindowsDelegate(nint windowHandle, nint state);

    private sealed record WindowCollectionState(List<TrackedWindow> Windows, List<TrackedWindow> OtherDesktops,
        IReadOnlyDictionary<nint, TrackedWindow> Previous);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint eventHookModule, WinEventDelegate callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsDelegate callback, nint state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint windowHandle);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint windowHandle, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint windowHandle, StringBuilder text, int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(nint windowHandle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint windowHandle, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private static string? GetExecutablePath(nint windowHandle) => GetExecutablePath(windowHandle, false, out _);

    private static string? GetExecutablePath(nint windowHandle, bool readAppId, out string? appId)
    {
        appId = null;
        var threadId = GetWindowThreadProcessId(windowHandle, out var processId);
        if (threadId == 0 || processId == 0)
        {
            return null;
        }

        var processHandle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (processHandle == 0)
        {
            return null;
        }

        try
        {
            if (readAppId)
            {
                uint appIdLength = 0;
                if (GetApplicationUserModelId(processHandle, ref appIdLength, null) == 122 /* ERROR_INSUFFICIENT_BUFFER */)
                {
                    var id = new StringBuilder((int)appIdLength);
                    if (GetApplicationUserModelId(processHandle, ref appIdLength, id) == 0) appId = id.ToString();
                }
            }
            var path = new StringBuilder(32768);
            var length = (uint)path.Capacity;
            return QueryFullProcessImageName(processHandle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(processHandle);
        }
    }

    /// <summary>Suspended or virtual-desktop windows are cloaked; Windows' own taskbar hides them too.</summary>
    private static bool IsCloaked(nint windowHandle) =>
        DwmGetWindowAttribute(windowHandle, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>
    /// Store apps (Settings, Calculator…) live inside ApplicationFrameHost.exe, which has no icon of its own.
    /// Use the hosted app's process instead, or an empty path (skipped) when the app is not attached yet.
    /// </summary>
    internal static string ResolveFrameHost(nint windowHandle, out string? appId)
    {
        GetWindowThreadProcessId(windowHandle, out var hostProcessId);
        nint child = 0;
        while ((child = FindWindowEx(windowHandle, child, "Windows.UI.Core.CoreWindow", null)) != 0)
        {
            GetWindowThreadProcessId(child, out var childProcessId);
            if (childProcessId != 0 && childProcessId != hostProcessId)
            {
                return GetExecutablePath(child, true, out appId) ?? string.Empty;
            }
        }

        appId = null;
        return string.Empty;
    }

    private const int DwmwaCloaked = 14;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint windowHandle, int attribute, out int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint childAfter, string? className, string? windowName);

    private static bool IsWindowsSystemApp(string? executablePath)
    {
        return executablePath is not null
            && executablePath.StartsWith(WindowsSystemAppsDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExplorerShellWindow(string? executablePath, nint windowHandle)
    {
        if (!string.Equals(Path.GetFileName(executablePath), "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var className = new StringBuilder(256);
        var length = GetClassName(windowHandle, className, className.Capacity);
        return length <= 0 || className.ToString() is not ("CabinetWClass" or "ExploreWClass");
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int ReadWindowStyle(nint windowHandle, int index);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint windowHandle, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint windowHandle, StringBuilder className, int maximumCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint windowHandle, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint threadIdAttach, uint threadIdAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(nint process, ref uint length, StringBuilder? id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint processHandle, uint flags, StringBuilder executablePath, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(nint windowHandle, [MarshalAs(UnmanagedType.Bool)] bool altTab);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint windowHandle, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint windowHandle, int command);
}
