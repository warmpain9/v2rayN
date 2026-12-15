using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace v2rayN.Common;

public static class DisplayRefreshRateHelper
{
    private const int EnumCurrentSettings = -1;
    private const uint MonitorDefaultToNearest = 2;

    private static bool _initialized;
    private static int _maxRefreshRate = 60;
    private static readonly ConditionalWeakTable<Window, WindowDisplayState> _windowStates = new();

    private sealed class WindowDisplayState
    {
        public IntPtr LastMonitor { get; set; }
        public int RefreshRate { get; set; } = 60;
    }

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;

        try
        {
            _maxRefreshRate = GetMaxDisplayRefreshRate();
            Timeline.DesiredFrameRateProperty.OverrideMetadata(
                typeof(Timeline),
                new FrameworkPropertyMetadata { DefaultValue = _maxRefreshRate });
        }
        catch
        {
            _maxRefreshRate = 60;
        }
    }

    public static void Attach(Window window)
    {
        if (window == null)
        {
            return;
        }

        var state = _windowStates.GetOrCreateValue(window);
        state.RefreshRate = _maxRefreshRate;

        void OnSourceInitialized(object? s, EventArgs e) => UpdateWindowRefreshRate(window, force: true);
        void OnLocationChanged(object? s, EventArgs e) => UpdateWindowRefreshRate(window, force: false);
        void OnActivated(object? s, EventArgs e) => UpdateWindowRefreshRate(window, force: false);
        void OnDisplaySettingsChanged(object? s, EventArgs e)
        {
            _maxRefreshRate = GetMaxDisplayRefreshRate();
            window.Dispatcher.BeginInvoke(() => UpdateWindowRefreshRate(window, force: true));
        }

        window.SourceInitialized += OnSourceInitialized;
        window.LocationChanged += OnLocationChanged;
        window.Activated += OnActivated;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        window.Closed += (_, _) =>
        {
            window.SourceInitialized -= OnSourceInitialized;
            window.LocationChanged -= OnLocationChanged;
            window.Activated -= OnActivated;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        };
    }

    public static int GetWindowRefreshRate(Window? window)
    {
        if (window == null)
        {
            return _maxRefreshRate;
        }

        if (_windowStates.TryGetValue(window, out var state))
        {
            if (state.LastMonitor == IntPtr.Zero)
            {
                UpdateWindowRefreshRate(window, force: true);
            }
            return state.RefreshRate;
        }

        return _maxRefreshRate;
    }

    public static int GetMaxDisplayRefreshRate()
    {
        var maxHz = 0;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var hz = GetMonitorRefreshRate(hMonitor);
                if (hz > maxHz)
                {
                    maxHz = hz;
                }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            return 60;
        }

        return maxHz is >= 30 and <= 480 ? Math.Clamp(maxHz, 60, 360) : 60;
    }

    public static int GetMonitorRefreshRate(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
        {
            return 60;
        }

        try
        {
            var mi = new MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<MONITORINFOEX>(),
            };

            if (!GetMonitorInfoW(hMonitor, ref mi))
            {
                return 60;
            }

            var dm = new DEVMODE
            {
                dmSize = (ushort)Marshal.SizeOf<DEVMODE>(),
            };

            if (EnumDisplaySettingsW(mi.szDevice, EnumCurrentSettings, ref dm)
                && dm.dmDisplayFrequency is >= 30 and <= 480)
            {
                return (int)dm.dmDisplayFrequency;
            }
        }
        catch
        {
            return 60;
        }

        return 60;
    }

    private static void UpdateWindowRefreshRate(Window window, bool force)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var hMon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var state = _windowStates.GetOrCreateValue(window);
            if (!force && state.LastMonitor == hMon)
            {
                return;
            }

            state.LastMonitor = hMon;
            state.RefreshRate = GetMonitorRefreshRate(hMon);
        }
        catch
        {
            // Ignore transient window handle errors
        }
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
}
