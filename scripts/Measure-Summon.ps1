<#
.SYNOPSIS
    Reproducible cold-start & warm summon latency measurement script for D2X
    across all 4 surfaces (Quick Panel, Full Panel, Tray Menu, Output Wheel),
    with optional D2X_SUMMON_TRACE stage breakdown correlation and post-summon
    idle daemon PrivateMemorySize64 tracking.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AppDir,
    [string]$Label = 'baseline',
    [string]$OutReport = '',
    [int]$Warmup = 1,
    [int]$Runs = 5,
    [int]$IdleWaitMs = 4000,
    [switch]$EnableTrace,
    [switch]$KeepStage,
    [switch]$MeasureWarm
)

$ErrorActionPreference = 'Stop'

if ($Warmup -lt 0) { throw "Warmup must be >= 0 (got $Warmup)" }
if ($Runs -lt 1) { throw "Runs must be >= 1 (got $Runs)" }
if ($IdleWaitMs -lt 0) { throw "IdleWaitMs must be >= 0 (got $IdleWaitMs)" }

$resolvedApp = (Resolve-Path -LiteralPath $AppDir).Path
$daemonExeSrc = Join-Path $resolvedApp 'D2X.exe'
$uiExeSrc = Join-Path $resolvedApp 'D2X.UI.exe'
if (!(Test-Path -LiteralPath $daemonExeSrc -PathType Leaf)) {
    throw "D2X.exe not found in $resolvedApp"
}
if (!(Test-Path -LiteralPath $uiExeSrc -PathType Leaf)) {
    throw "D2X.UI.exe not found in $resolvedApp"
}

Add-Type @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class D2XSummonNative {
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_BASIC_INFORMATION {
        public IntPtr Reserved1, PebBaseAddress, Reserved2_0, Reserved2_1, UniqueProcessId, InheritedFromUniqueProcessId;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct UNICODE_STRING {
        public ushort Length, MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    const int DWMWA_CLOAKED = 14;
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20;
    const uint SPI_GETWORKAREA = 0x0030;
    const uint WM_CLOSE = 0x0010;
    const uint WM_CANCELMODE = 0x001F;
    const byte VK_ESCAPE = 0x1B;
    const uint KEYEVENTF_KEYUP = 0x0002;

    public const string WheelTitle = "D2X \u00B7 \u8F93\u51FA\u8F6E\u76D8";

    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, out PROCESS_BASIC_INFORMATION pbi, int len, out int ret);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, out RECT rect, uint flags);
    [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    static bool dpiInitialized;

    public static void EnsurePerMonitorDpi() {
        if (!dpiInitialized) {
            dpiInitialized = true;
            try {
                if (!SetProcessDpiAwarenessContext((IntPtr)(-4))) {
                    SetProcessDpiAwarenessContext((IntPtr)(-3));
                }
            } catch {
                try { SetProcessDPIAware(); } catch { }
            }
        }
        try {
            SetThreadDpiAwarenessContext((IntPtr)(-4));
        } catch { }
    }

    public static double GetCoordinateScale(IntPtr hwnd) {
        try {
            int awareness = GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());
            if (awareness == 2) {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi == 0) dpi = 96;
                return dpi / 96.0;
            }
            if (awareness == 1) {
                uint sysDpi = GetDpiForSystem();
                if (sysDpi == 0) sysDpi = 96;
                return sysDpi / 96.0;
            }
            return 1.0;
        } catch {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi == 0) dpi = 96;
            return dpi / 96.0;
        }
    }

    public static RECT GetPrimaryWorkArea() {
        EnsurePerMonitorDpi();
        IntPtr mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, 1);
        if (mon != IntPtr.Zero) {
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf<MONITORINFO>();
            if (GetMonitorInfo(mon, ref mi)) {
                return mi.rcWork;
            }
        }
        RECT r = new RECT();
        if (!SystemParametersInfoW(SPI_GETWORKAREA, 0, out r, 0)) {
            r.Left = 0; r.Top = 0; r.Right = 1280; r.Bottom = 720;
        }
        return r;
    }

    public static int GetParentPid(int pid) {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return -1;
        try {
            PROCESS_BASIC_INFORMATION pbi;
            int ret;
            if (NtQueryInformationProcess(h, 0, out pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out ret) == 0)
                return pbi.InheritedFromUniqueProcessId.ToInt32();
        } catch { }
        finally { CloseHandle(h); }
        return -1;
    }

    public static string GetProcessImagePath(int pid) {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return "";
        try {
            var sb = new StringBuilder(512);
            int size = sb.Capacity;
            if (QueryFullProcessImageNameW(h, 0, sb, ref size))
                return sb.ToString();
        } catch { }
        finally { CloseHandle(h); }
        return "";
    }

    public static string GetCommandLine(Process p) {
        try {
            int len = 0;
            NtQueryInformationProcess(p.Handle, 60, IntPtr.Zero, 0, out len);
            if (len <= 0) return "";
            IntPtr buf = Marshal.AllocHGlobal(len);
            try {
                if (NtQueryInformationProcess(p.Handle, 60, buf, len, out len) == 0) {
                    var us = (UNICODE_STRING)Marshal.PtrToStructure(buf, typeof(UNICODE_STRING));
                    if (us.Buffer != IntPtr.Zero && us.Length > 0)
                        return Marshal.PtrToStringUni(us.Buffer, us.Length / 2);
                }
            } finally { Marshal.FreeHGlobal(buf); }
        } catch { }
        return "";
    }

    public static bool IsPidInStage(int pid, int daemonPid, string stageDir, Dictionary<int, bool> cache) {
        bool owned;
        if (cache.TryGetValue(pid, out owned)) return owned;
        if (pid == daemonPid) {
            cache[pid] = true;
            return true;
        }
        string img = GetProcessImagePath(pid);
        if (!string.IsNullOrEmpty(img) && img.StartsWith(stageDir, StringComparison.OrdinalIgnoreCase)) {
            cache[pid] = true;
            return true;
        }
        int ppid = GetParentPid(pid);
        if (ppid == daemonPid) {
            cache[pid] = true;
            return true;
        }
        cache[pid] = false;
        return false;
    }

    public static IntPtr FindWindowInPid(int pid, string exactTitle) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) => {
            int p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.ToString() == exactTitle) {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindAnyVisibleStageWindow(int daemonPid, string stageDir) {
        var cache = new Dictionary<int, bool>();
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) => {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            int p;
            GetWindowThreadProcessId(h, out p);
            if (!IsPidInStage(p, daemonPid, stageDir, cache)) return true;
            var title = new StringBuilder(256);
            GetWindowText(h, title, title.Capacity);
            if (title.ToString() == "D2X.Daemon.Shell") return true;
            RECT rc;
            if (!GetClientRect(h, out rc) || rc.Right <= 0 || rc.Bottom <= 0) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public sealed class SummonResult {
        public bool Found;
        public long T0Ticks;
        public long TVisibleTicks;
        public long Frequency;
        public IntPtr Hwnd;
        public int OwnerPid;
        public string OwnerExe;
        public string WindowTitle;
        public string WindowClass;
        public int WidthPx;
        public int HeightPx;
        public double LogicalWidth;
        public double LogicalHeight;
    }

    static bool MatchesSurface(IntPtr h, int pid, int daemonPid, string surface, out string titleOut, out string clsOut,
        out int wPx, out int hPx, out double logW, out double logH) {
        titleOut = "";
        clsOut = "";
        wPx = 0;
        hPx = 0;
        logW = 0;
        logH = 0;

        if (!IsWindowVisible(h) || IsIconic(h)) return false;

        RECT client;
        if (!GetClientRect(h, out client) || client.Right <= 0 || client.Bottom <= 0) return false;

        RECT outer;
        if (!GetWindowRect(h, out outer)) return false;
        wPx = outer.Right - outer.Left;
        hPx = outer.Bottom - outer.Top;
        if (wPx <= 0 || hPx <= 0) return false;

        int cloaked = 0;
        int hr = DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, 4);
        if (hr == 0 && cloaked != 0) return false;

        double scale = GetCoordinateScale(h);
        logW = wPx / scale;
        logH = hPx / scale;

        var tb = new StringBuilder(256);
        GetWindowText(h, tb, tb.Capacity);
        titleOut = tb.ToString();

        var cb = new StringBuilder(128);
        GetClassName(h, cb, cb.Capacity);
        clsOut = cb.ToString();

        if (surface == "quick") {
            return titleOut == "D2X" && logW >= 340.0 && logW <= 620.0 && logH >= 400.0;
        }
        if (surface == "full") {
            return titleOut == "D2X" && logW >= 700.0 && logH >= 450.0;
        }
        if (surface == "wheel") {
            return titleOut == WheelTitle && logW >= 500.0 && logH >= 300.0;
        }
        if (surface == "tray-menu") {
            if (titleOut == "D2X" && logW >= 160.0 && logW <= 340.0 && logH >= 140.0 && logH <= 340.0) {
                return true;
            }
            if (pid == daemonPid) {
                if (titleOut == "D2X.Daemon.Shell") return false;
                if (clsOut == "#32768") return true;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                if ((ex & WS_EX_TRANSPARENT) != 0) return false;
                return logW >= 120.0 && logH >= 120.0;
            }
        }
        return false;
    }

    public static SummonResult TriggerAndWait(IntPtr shellHwnd, uint msg, IntPtr wParam, IntPtr lParam,
        int daemonPid, string stageDir, string surface, int timeoutMs) {
        EnsurePerMonitorDpi();
        var pidCache = new Dictionary<int, bool>();
        var res = new SummonResult();
        res.Frequency = Stopwatch.Frequency;
        res.T0Ticks = Stopwatch.GetTimestamp();

        PostMessage(shellHwnd, msg, wParam, lParam);

        long deadline = res.T0Ticks + (long)(timeoutMs * (res.Frequency / 1000.0));
        while (Stopwatch.GetTimestamp() < deadline) {
            IntPtr matched = IntPtr.Zero;
            int matchedPid = 0;
            string mTitle = "", mCls = "";
            int mw = 0, mh = 0;
            double mlw = 0, mlh = 0;

            EnumWindows((h, _) => {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                var tb = new StringBuilder(64);
                GetWindowText(h, tb, tb.Capacity);
                string t = tb.ToString();
                if (surface == "quick" || surface == "full") {
                    if (t != "D2X") return true;
                } else if (surface == "wheel") {
                    if (t != WheelTitle) return true;
                }
                int p;
                GetWindowThreadProcessId(h, out p);
                if (!IsPidInStage(p, daemonPid, stageDir, pidCache)) return true;

                string tOut, cOut;
                int wp, hp;
                double lw, lh;
                if (MatchesSurface(h, p, daemonPid, surface, out tOut, out cOut, out wp, out hp, out lw, out lh)) {
                    matched = h;
                    matchedPid = p;
                    mTitle = tOut;
                    mCls = cOut;
                    mw = wp;
                    mh = hp;
                    mlw = lw;
                    mlh = lh;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (matched != IntPtr.Zero) {
                res.TVisibleTicks = Stopwatch.GetTimestamp();
                res.Found = true;
                res.Hwnd = matched;
                res.OwnerPid = matchedPid;
                res.OwnerExe = System.IO.Path.GetFileName(GetProcessImagePath(matchedPid));
                res.WindowTitle = mTitle;
                res.WindowClass = mCls;
                res.WidthPx = mw;
                res.HeightPx = mh;
                res.LogicalWidth = mlw;
                res.LogicalHeight = mlh;
                return res;
            }
            Thread.Sleep(1);
        }

        res.TVisibleTicks = Stopwatch.GetTimestamp();
        res.Found = false;
        return res;
    }

    public static bool DismissWindowAndWaitHide(IntPtr hwnd, IntPtr shellHwnd, string windowClass, int timeoutMs) {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd)) return true;

        PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        if (windowClass == "#32768" && shellHwnd != IntPtr.Zero) {
            PostMessage(shellHwnd, WM_CANCELMODE, IntPtr.Zero, IntPtr.Zero);
        }

        long start = Stopwatch.GetTimestamp();
        long freq = Stopwatch.Frequency;
        long deadline = start + (long)(timeoutMs * (freq / 1000.0));
        bool sentEsc = false;

        while (Stopwatch.GetTimestamp() < deadline) {
            if (!IsWindow(hwnd) || !IsWindowVisible(hwnd)) return true;
            double elapsedMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / freq;
            if (!sentEsc && elapsedMs > 350.0) {
                sentEsc = true;
                PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                keybd_event(VK_ESCAPE, 0, 0, UIntPtr.Zero);
                keybd_event(VK_ESCAPE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            Thread.Sleep(15);
        }
        return !IsWindow(hwnd) || !IsWindowVisible(hwnd);
    }
}
'@

[D2XSummonNative]::EnsurePerMonitorDpi()

function Test-MutexExists {
    param([string]$Name)
    $m = $null
    try {
        if ([System.Threading.Mutex]::TryOpenExisting($Name, [ref]$m)) {
            if ($null -ne $m) { $m.Dispose() }
            return $true
        }
    } catch { }
    return $false
}

function Get-StageProcesses {
    param([int]$RootPid, [string]$StageDir)
    $all = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -in @('D2X', 'D2X.UI') })
    $owned = [System.Collections.Generic.HashSet[int]]::new()
    if ($RootPid -gt 0 -and ($all.Id -contains $RootPid)) {
        [void]$owned.Add($RootPid)
    }
    $pathMap = @{}
    $ppidMap = @{}
    foreach ($proc in $all) {
        $pathMap[$proc.Id] = [D2XSummonNative]::GetProcessImagePath($proc.Id)
        $ppidMap[$proc.Id] = [D2XSummonNative]::GetParentPid($proc.Id)
    }
    $changed = $true
    while ($changed) {
        $changed = $false
        foreach ($proc in $all) {
            if ($owned.Contains($proc.Id)) { continue }
            $ppid = $ppidMap[$proc.Id]
            $img = $pathMap[$proc.Id]
            if (($ppid -gt 0 -and $owned.Contains($ppid)) -or
                (!string]::IsNullOrEmpty($img) -and $img.StartsWith($StageDir, [StringComparison]::OrdinalIgnoreCase))) {
                [void]$owned.Add($proc.Id)
                $changed = $true
            }
        }
    }
    $rows = @()
    foreach ($proc in ($all | Where-Object { $owned.Contains($_.Id) } | Sort-Object Id)) {
        try {
            $proc.Refresh()
            $rows += [PSCustomObject]@{
                Id           = $proc.Id
                Name         = $proc.ProcessName
                ImagePath    = $pathMap[$proc.Id]
                PrivateBytes = [int64]$proc.PrivateMemorySize64
                WorkingSet   = [int64]$proc.WorkingSet64
                PrivateMiB   = [math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
                WorkingMiB   = [math]::Round($proc.WorkingSet64 / 1MB, 2)
            }
        } catch { }
    }
    return $rows
}

function Get-StageUiProcesses {
    param([int]$RootPid, [string]$StageDir)
    return @(Get-StageProcesses -RootPid $RootPid -StageDir $StageDir | Where-Object { $_.Name -eq 'D2X.UI' })
}

function Wait-UiExit {
    param([int]$RootPid, [string]$StageDir, [int]$TimeoutMs = 10000)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $ui = @(Get-StageUiProcesses -RootPid $RootPid -StageDir $StageDir)
        if ($ui.Count -eq 0) {
            return $sw.Elapsed.TotalMilliseconds
        }
        Start-Sleep -Milliseconds 50
    }
    $left = @(Get-StageUiProcesses -RootPid $RootPid -StageDir $StageDir)
    $desc = ($left | ForEach-Object { "PID=$($_.Id)" }) -join ', '
    throw "Timed out after ${TimeoutMs}ms waiting for D2X.UI.exe to exit ($desc)."
}

function Get-Stats {
    param([double[]]$Values)
    if ($null -eq $Values -or $Values.Count -eq 0) {
        return [PSCustomObject]@{ Count = 0; Min = $null; Median = $null; P95 = $null; Max = $null }
    }
    $sorted = @($Values | Sort-Object)
    $n = $sorted.Count
    $min = $sorted[0]
    $max = $sorted[$n - 1]
    if ($n % 2 -eq 1) {
        $median = $sorted[[int](($n - 1) / 2)]
    } else {
        $median = ($sorted[($n / 2) - 1] + $sorted[$n / 2]) / 2.0
    }
    $pos = 0.95 * ($n - 1)
    $lo = [int][math]::Floor($pos)
    $hi = [int][math]::Ceiling($pos)
    $frac = $pos - $lo
    $p95 = $sorted[$lo] + ($sorted[$hi] - $sorted[$lo]) * $frac
    return [PSCustomObject]@{
        Count  = $n
        Min    = [math]::Round($min, 2)
        Median = [math]::Round($median, 2)
        P95    = [math]::Round($p95, 2)
        Max    = [math]::Round($max, 2)
    }
}

function Read-LinesShared {
    param([string]$Path)
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return @() }
    try {
        $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        try {
            $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
            try {
                $list = [System.Collections.Generic.List[string]]::new()
                while ($null -ne ($line = $sr.ReadLine())) {
                    $list.Add($line)
                }
                return $list.ToArray()
            } finally { $sr.Dispose() }
        } finally { $fs.Dispose() }
    } catch {
        return @()
    }
}

function Read-TraceSnapshot {
    param([string]$TraceDir, [int]$DaemonPid)
    $state = @{
        DaemonLines = 0
        UiLines     = @{}
    }
    if ([string]::IsNullOrEmpty($TraceDir) -or !(Test-Path -LiteralPath $TraceDir)) {
        return $state
    }
    $daemonFile = Join-Path $TraceDir "daemon-$DaemonPid.tsv"
    if (Test-Path -LiteralPath $daemonFile) {
        $state.DaemonLines = @(Read-LinesShared -Path $daemonFile).Count
    }
    foreach ($f in Get-ChildItem -LiteralPath $TraceDir -Filter 'ui-*.tsv' -File -ErrorAction SilentlyContinue) {
        $state.UiLines[$f.FullName] = @(Read-LinesShared -Path $f.FullName).Count
    }
    return $state
}

function Parse-TraceEvents {
    param([string[]]$Lines)
    $events = [System.Collections.Generic.List[object]]::new()
    foreach ($line in $Lines) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "`t"
        if ($parts.Count -lt 5) { continue }
        [long]$ticks = 0
        [long]$freq = 0
        [int]$pidVal = 0
        if ([long]::TryParse($parts[0], [ref]$ticks) -and
            [long]::TryParse($parts[1], [ref]$freq) -and
            [int]::TryParse($parts[2], [ref]$pidVal)) {
            $events.Add([PSCustomObject]@{
                Ticks   = $ticks
                Freq    = $freq
                Pid     = $pidVal
                Surface = $parts[3]
                Stage   = $parts[4]
            })
        }
    }
    return $events
}

function Get-TraceBreakdown {
    param(
        [string]$TraceDir,
        [int]$DaemonPid,
        $BeforeState,
        [long]$T0Ticks,
        [long]$FallbackFreq
    )
    if ([string]::IsNullOrEmpty($TraceDir) -or !(Test-Path -LiteralPath $TraceDir)) {
        return $null
    }

    $daemonEvents = @()
    $daemonFile = Join-Path $TraceDir "daemon-$DaemonPid.tsv"
    if (Test-Path -LiteralPath $daemonFile) {
        $allLines = @(Read-LinesShared -Path $daemonFile)
        if ($allLines.Count -gt $BeforeState.DaemonLines) {
            $newLines = $allLines[$BeforeState.DaemonLines..($allLines.Count - 1)]
            $daemonEvents = @(Parse-TraceEvents -Lines $newLines | Where-Object { $_.Ticks -ge ($T0Ticks - [long]($FallbackFreq * 0.05)) })
        }
    }

    $uiEvents = @()
    $uiPid = $null
    foreach ($f in (Get-ChildItem -LiteralPath $TraceDir -Filter 'ui-*.tsv' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)) {
        $prevCount = if ($BeforeState.UiLines.ContainsKey($f.FullName)) { [int]$BeforeState.UiLines[$f.FullName] } else { 0 }
        $allUi = @(Read-LinesShared -Path $f.FullName)
        if ($allUi.Count -gt $prevCount) {
            $newUi = $allUi[$prevCount..($allUi.Count - 1)]
            $parsed = @(Parse-TraceEvents -Lines $newUi | Where-Object { $_.Ticks -ge ($T0Ticks - [long]($FallbackFreq * 0.05)) })
            if ($parsed.Count -gt 0) {
                $uiEvents = $parsed
                $uiPid = $parsed[0].Pid
                break
            }
        }
    }

    if ($daemonEvents.Count -eq 0 -and $uiEvents.Count -eq 0) {
        return $null
    }

    $dMap = @{}
    foreach ($ev in $daemonEvents) {
        if (-not $dMap.ContainsKey($ev.Stage)) { $dMap[$ev.Stage] = $ev }
    }
    $uMap = @{}
    foreach ($ev in $uiEvents) {
        if (-not $uMap.ContainsKey($ev.Stage)) { $uMap[$ev.Stage] = $ev }
    }

    $freq = $FallbackFreq
    if ($daemonEvents.Count -gt 0 -and $daemonEvents[0].Freq -gt 0) { $freq = $daemonEvents[0].Freq }
    elseif ($uiEvents.Count -gt 0 -and $uiEvents[0].Freq -gt 0) { $freq = $uiEvents[0].Freq }

    function DeltaMs {
        param($A, $B)
        if ($null -eq $A -or $null -eq $B) { return $null }
        return [math]::Round((($B.Ticks - $A.Ticks) * 1000.0) / $freq, 2)
    }

    return [PSCustomObject]@{
        UiPid              = $uiPid
        t_spawn_ms         = DeltaMs $dMap['spawn_start'] $dMap['spawn_returned']
        t_main_ms          = if ($dMap.ContainsKey('spawn_start')) { DeltaMs $dMap['spawn_start'] $uMap['main_enter'] } else { DeltaMs $dMap['trigger_received'] $uMap['main_enter'] }
        t_app_ctor_ms      = DeltaMs $uMap['main_enter'] $uMap['app_ctor_done']
        t_pipe_connect_ms  = DeltaMs $uMap['pipe_connect_start'] $uMap['pipe_connected_verified']
        t_verify_ms        = DeltaMs $dMap['pipe_accept'] $dMap['verify_client_done']
        t_snapshot_rx_ms   = DeltaMs $uMap['pipe_connected_verified'] $uMap['snapshot_received']
        t_window_create_ms = DeltaMs $uMap['snapshot_received'] $uMap['window_created']
        t_first_show_ms    = DeltaMs $uMap['window_created'] $uMap['first_show_called']
        t_first_render_ms  = DeltaMs $uMap['first_show_called'] $uMap['first_render_frame']
        t_native_menu_ms   = DeltaMs $dMap['trigger_received'] $dMap['tray_menu_shown']
    }
}

# --- Upfront single-instance mutex & running-process guard ---
$existingProcs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -in @('D2X', 'D2X.UI') })
$hasDesktopMutex = Test-MutexExists 'Local\D2X.Desktop'
$hasLegacyMutex = Test-MutexExists 'Local\ControllerHelper.Desktop'
if ($hasDesktopMutex -or $hasLegacyMutex -or $existingProcs.Count -gt 0) {
    $procDesc = if ($existingProcs.Count -gt 0) {
        ($existingProcs | ForEach-Object {
            $pPath = [D2XSummonNative]::GetProcessImagePath($_.Id)
            "$($_.ProcessName)[PID=$($_.Id)] ($pPath)"
        }) -join '; '
    } else { 'none' }
    throw "Cannot start isolated measurement: an existing D2X instance or mutex is active (Local\D2X.Desktop=$hasDesktopMutex, Local\ControllerHelper.Desktop=$hasLegacyMutex, Processes=$procDesc). Exit the existing D2X instance before running Measure-Summon.ps1."
}

$rootWork = Join-Path (Split-Path $PSScriptRoot -Parent) 'work'
New-Item -ItemType Directory -Path $rootWork -Force | Out-Null
$stage = Join-Path $rootWork ("summon-stage-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null

$daemonProc = $null
$daemonPid = 0
$runRecords = [System.Collections.Generic.List[object]]::new()
$surfaceSummaries = [System.Collections.Generic.List[object]]::new()
$traceDir = ''
$baselineDaemonStats = $null

try {
    Copy-Item "$resolvedApp\*" -Destination $stage -Recurse
    New-Item -ItemType File -Path (Join-Path $stage 'portable.flag') -Force | Out-Null

    $dataDir = Join-Path $stage 'Data'
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    # Exact GeneralOptions & Shortcut[15] schema from src/D2X.Core/Shortcuts.cs & GeneralOptions.cs:
    # Pause=0 (Ctrl+Alt+F12: Modifiers=3, Key=123), Full=2 (Ctrl+Alt+Shift+F9: Modifiers=7, Key=120),
    # Wheel=4 (Ctrl+Alt+Shift+F10: Modifiers=7, Key=121).
    $bindings = @()
    for ($i = 0; $i -lt 15; $i++) {
        $bindings += [PSCustomObject]@{ Modifiers = 0; Key = 0 }
    }
    $bindings[0] = [PSCustomObject]@{ Modifiers = 3; Key = 123 }
    $bindings[2] = [PSCustomObject]@{ Modifiers = 7; Key = 120 }
    $bindings[4] = [PSCustomObject]@{ Modifiers = 7; Key = 121 }
    $generalCfg = [PSCustomObject]@{
        Silent   = $true
        Bindings = $bindings
    }
    $generalJson = $generalCfg | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText((Join-Path $dataDir 'general.json'), $generalJson, [System.Text.UTF8Encoding]::new($false))

    if ($EnableTrace) {
        $traceDir = Join-Path $stage 'trace'
        New-Item -ItemType Directory -Path $traceDir -Force | Out-Null
    }

    $stageDaemonExe = Join-Path $stage 'D2X.exe'
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $stageDaemonExe
    $psi.Arguments = '--tray'
    $psi.WorkingDirectory = $stage
    $psi.UseShellExecute = $false
    if ($EnableTrace) {
        $psi.EnvironmentVariables['D2X_SUMMON_TRACE'] = $traceDir
    }

    $daemonProc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $daemonProc) {
        throw "Failed to start $stageDaemonExe --tray"
    }
    $daemonPid = $daemonProc.Id

    # Wait up to 6s for D2X.Daemon.Shell message window.
    $shellHwnd = [IntPtr]::Zero
    $bootSw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($bootSw.ElapsedMilliseconds -lt 6000) {
        if ($daemonProc.HasExited) {
            if ($daemonProc.ExitCode -eq 32) {
                throw "Daemon exited with code 32 (Local\D2X.Desktop single-instance mutex conflict with another D2X process outside '$stage')."
            }
            throw "Daemon exited prematurely with code $($daemonProc.ExitCode) during startup."
        }
        $shellHwnd = [D2XSummonNative]::FindWindowInPid($daemonPid, 'D2X.Daemon.Shell')
        if ($shellHwnd -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 50
    }
    if ($shellHwnd -eq [IntPtr]::Zero) {
        throw "Timed out after 6000ms waiting for D2X.Daemon.Shell window in daemon PID $daemonPid."
    }

    # Wait briefly to observe if HasTray == false spawned an initial UI window, dismiss if needed, then wait >= $IdleWaitMs.
    Start-Sleep -Milliseconds 800
    $initialHwnd = [D2XSummonNative]::FindAnyVisibleStageWindow($daemonPid, $stage)
    if ($initialHwnd -ne [IntPtr]::Zero) {
        [void][D2XSummonNative]::DismissWindowAndWaitHide($initialHwnd, $shellHwnd, '', 2000)
    }

    Start-Sleep -Milliseconds $IdleWaitMs
    if ($daemonProc.HasExited) {
        throw "Daemon PID $daemonPid exited unexpectedly during idle verification (exit code $($daemonProc.ExitCode))."
    }

    $strayUi = @(Get-StageUiProcesses -RootPid $daemonPid -StageDir $stage)
    if ($strayUi.Count -gt 0) {
        $uiDesc = ($strayUi | ForEach-Object { "PID=$($_.Id) ($($_.PrivateMiB) MiB)" }) -join ', '
        throw "HasTray == false: D2X.UI.exe remained alive after dismissing initial UI and waiting ${IdleWaitMs}ms ($uiDesc). In environments blocking Shell_NotifyIcon (e.g. non-Explorer sandbox), D2X falls back to keeping D2X.UI.exe resident and never triggers the 3-second idle exit; post-idle cold-start latency cannot be measured."
    }

    # Verify Full/Wheel hotkeys registered cleanly (check Data\helper.log if created).
    $helperLog = Join-Path $dataDir 'helper.log'
    if (Test-Path -LiteralPath $helperLog) {
        $hotkeyErrPattern = [regex]::Unescape('\u5FEB\u6377\u952E\u4E0D\u53EF\u7528\uFF1A(\u5B8C\u6574\u9762\u677F|\u8F93\u51FA\u8F6E\u76D8)')
        $hkErrors = @(Read-LinesShared -Path $helperLog | Where-Object { $_ -match $hotkeyErrPattern })
        if ($hkErrors.Count -gt 0) {
            throw "Global shortcut registration failed in daemon: $($hkErrors -join '; ')"
        }
    }

    $daemonRows = @(Get-StageProcesses -RootPid $daemonPid -StageDir $stage | Where-Object { $_.Id -eq $daemonPid })
    if ($daemonRows.Count -eq 1) {
        $baselineDaemonStats = $daemonRows[0]
        Write-Host ("Baseline idle daemon PID {0}: {1} MiB private / {2} MiB ws (HasTray=true verified)" -f $daemonPid, $baselineDaemonStats.PrivateMiB, $baselineDaemonStats.WorkingMiB)
    }

    # Position cursor cleanly inside primary work area (bottom-right inset) for Tray Menu & Shell.Place.
    $work = [D2XSummonNative]::GetPrimaryWorkArea()
    $cursorX = [math]::Max($work.Left + 100, $work.Right - 120)
    $cursorY = [math]::Max($work.Top + 100, $work.Bottom - 60)

    # Exact triggers from DaemonShell.cs & Shortcuts.cs:
    # Quick: 0x8041, wParam=1, lParam=0x202
    # Full: WM_HOTKEY (0x0312), wParam=1509 + 2 * 2 = 1513
    # TrayMenu: 0x8041, wParam=1, lParam=0x205
    # Wheel: WM_HOTKEY (0x0312), wParam=1509 + 2 * 4 = 1517
    $surfaces = @(
        [PSCustomObject]@{ Name = 'quick';     Display = 'Quick Panel';      Msg = [uint32]0x8041; WParam = [IntPtr]1;    LParam = [IntPtr]0x202 }
        [PSCustomObject]@{ Name = 'full';      Display = 'Full Panel';       Msg = [uint32]0x0312; WParam = [IntPtr]1513; LParam = [IntPtr]0 }
        [PSCustomObject]@{ Name = 'tray-menu'; Display = 'Tray Menu';        Msg = [uint32]0x8041; WParam = [IntPtr]1;    LParam = [IntPtr]0x205 }
        [PSCustomObject]@{ Name = 'wheel';     Display = 'Output Wheel';     Msg = [uint32]0x0312; WParam = [IntPtr]1517; LParam = [IntPtr]0 }
    )

    function Invoke-SingleMeasure {
        param(
            [Parameter(Mandatory)]$SurfaceSpec,
            [Parameter(Mandatory)][string]$Phase, # warmup | cold | warm
            [Parameter(Mandatory)][int]$Index
        )
        [void][D2XSummonNative]::SetCursorPos($cursorX, $cursorY)

        $beforeTrace = $null
        if ($EnableTrace) {
            $beforeTrace = Read-TraceSnapshot -TraceDir $traceDir -DaemonPid $daemonPid
        }

        $res = [D2XSummonNative]::TriggerAndWait(
            $shellHwnd,
            $SurfaceSpec.Msg,
            $SurfaceSpec.WParam,
            $SurfaceSpec.LParam,
            $daemonPid,
            $stage,
            $SurfaceSpec.Name,
            15000
        )
        if (-not $res.Found) {
            throw "Timed out waiting for $($SurfaceSpec.Display) ($Phase #$Index) to become visible and uncloaked."
        }

        $visibleMs = [math]::Round((($res.TVisibleTicks - $res.T0Ticks) * 1000.0) / $res.Frequency, 2)

        $traceBreakdown = $null
        if ($EnableTrace) {
            # Allow first_render_frame / tray_menu_shown to flush to TSV before dismissing.
            $waitTraceSw = [System.Diagnostics.Stopwatch]::StartNew()
            while ($waitTraceSw.ElapsedMilliseconds -lt 450) {
                $traceBreakdown = Get-TraceBreakdown -TraceDir $traceDir -DaemonPid $daemonPid -BeforeState $beforeTrace -T0Ticks $res.T0Ticks -FallbackFreq $res.Frequency
                if ($null -ne $traceBreakdown -and ($null -ne $traceBreakdown.t_first_render_ms -or $null -ne $traceBreakdown.t_native_menu_ms)) {
                    break
                }
                Start-Sleep -Milliseconds 25
            }
        }

        $hidden = [D2XSummonNative]::DismissWindowAndWaitHide($res.Hwnd, $shellHwnd, $res.WindowClass, 3000)
        if (-not $hidden) {
            throw "Failed to dismiss $($SurfaceSpec.Display) window (HWND=$($res.Hwnd)) within 3000ms."
        }

        return [PSCustomObject]@{
            Surface       = $SurfaceSpec.Name
            Display       = $SurfaceSpec.Display
            Phase         = $Phase
            RunIndex      = $Index
            VisibleMs     = $visibleMs
            OwnerExe      = $res.OwnerExe
            OwnerPid      = $res.OwnerPid
            SizePx        = "$($res.WidthPx)x$($res.HeightPx)"
            LogicalSize   = "$([math]::Round($res.LogicalWidth, 0))x$([math]::Round($res.LogicalHeight, 0))"
            Trace         = $traceBreakdown
        }
    }

    foreach ($spec in $surfaces) {
        # Ensure clean cold state before this surface
        [void](Wait-UiExit -RootPid $daemonPid -StageDir $stage -TimeoutMs 10000)
        Start-Sleep -Milliseconds 450

        # Cold warmup runs (discarded from cold stats)
        for ($w = 1; $w -le $Warmup; $w++) {
            $rec = Invoke-SingleMeasure -SurfaceSpec $spec -Phase 'warmup' -Index $w
            $runRecords.Add($rec)
            Write-Host ("  [{0}] warmup #{1}: {2} ms ({3}, {4})" -f $spec.Name, $w, $rec.VisibleMs, $rec.OwnerExe, $rec.SizePx)
            $uiBefore = @(Get-StageUiProcesses -RootPid $daemonPid -StageDir $stage)
            if ($uiBefore.Count -gt 0) {
                [void](Wait-UiExit -RootPid $daemonPid -StageDir $stage -TimeoutMs 10000)
            }
            Start-Sleep -Milliseconds 450
        }

        # Measured cold runs
        $coldValues = [System.Collections.Generic.List[double]]::new()
        $coldTraces = [System.Collections.Generic.List[object]]::new()
        for ($r = 1; $r -le $Runs; $r++) {
            $uiCheck = @(Get-StageUiProcesses -RootPid $daemonPid -StageDir $stage)
            if ($uiCheck.Count -gt 0) {
                throw "Cold run precondition violated for $($spec.Name) #${r}: D2X.UI.exe is still alive before trigger."
            }
            $rec = Invoke-SingleMeasure -SurfaceSpec $spec -Phase 'cold' -Index $r
            $runRecords.Add($rec)
            $coldValues.Add($rec.VisibleMs)
            if ($null -ne $rec.Trace) { $coldTraces.Add($rec.Trace) }
            Write-Host ("  [{0}] cold #{1}: {2} ms ({3}, {4})" -f $spec.Name, $r, $rec.VisibleMs, $rec.OwnerExe, $rec.SizePx)

            $uiAfter = @(Get-StageUiProcesses -RootPid $daemonPid -StageDir $stage)
            if ($uiAfter.Count -gt 0) {
                $exitMs = Wait-UiExit -RootPid $daemonPid -StageDir $stage -TimeoutMs 10000
                if ($exitMs -lt 2500) {
                    Write-Verbose "D2X.UI.exe exited in $([math]::Round($exitMs, 0)) ms"
                }
            }
            Start-Sleep -Milliseconds 450
        }

        # Sample post-summon idle daemon PrivateMemorySize64 after UI exit
        $dRows = @(Get-StageProcesses -RootPid $daemonPid -StageDir $stage | Where-Object { $_.Id -eq $daemonPid })
        $postDaemonPriv = if ($dRows.Count -eq 1) { $dRows[0].PrivateMiB } else { $null }
        $postDaemonWs = if ($dRows.Count -eq 1) { $dRows[0].WorkingMiB } else { $null }

        $coldStats = Get-Stats -Values $coldValues.ToArray()

        $traceMedians = $null
        if ($EnableTrace -and $coldTraces.Count -gt 0) {
            $stageNames = @(
                't_spawn_ms', 't_main_ms', 't_app_ctor_ms', 't_pipe_connect_ms',
                't_verify_ms', 't_snapshot_rx_ms', 't_window_create_ms',
                't_first_show_ms', 't_first_render_ms', 't_native_menu_ms'
            )
            $traceMedians = [ordered]@{}
            foreach ($sn in $stageNames) {
                $vals = @($coldTraces | ForEach-Object { $_.$sn } | Where-Object { $null -ne $_ })
                $traceMedians[$sn] = if ($vals.Count -gt 0) { (Get-Stats -Values $vals).Median } else { $null }
            }
        }

        $surfaceSummaries.Add([PSCustomObject]@{
            Surface                  = $spec.Name
            Display                  = $spec.Display
            Mode                     = 'cold'
            Count                    = $coldStats.Count
            MinMs                    = $coldStats.Min
            MedianMs                 = $coldStats.Median
            P95Ms                    = $coldStats.P95
            MaxMs                    = $coldStats.Max
            PostIdleDaemonPrivateMiB = $postDaemonPriv
            PostIdleDaemonWorkingMiB = $postDaemonWs
            TraceMedians             = $traceMedians
        })

        # Optional warm runs (< 2s after hide)
        if ($MeasureWarm) {
            $warmCount = [math]::Max(1, [math]::Min($Runs, 3))
            # Prime UI once so D2X.UI.exe is alive in-process (if this surface uses D2X.UI.exe)
            $prime = Invoke-SingleMeasure -SurfaceSpec $spec -Phase 'warm-prime' -Index 0
            $runRecords.Add($prime)
            Start-Sleep -Milliseconds 500

            $warmValues = [System.Collections.Generic.List[double]]::new()
            for ($wr = 1; $wr -le $warmCount; $wr++) {
                $rec = Invoke-SingleMeasure -SurfaceSpec $spec -Phase 'warm' -Index $wr
                $runRecords.Add($rec)
                $warmValues.Add($rec.VisibleMs)
                Write-Host ("  [{0}] warm #{1}: {2} ms ({3}, {4})" -f $spec.Name, $wr, $rec.VisibleMs, $rec.OwnerExe, $rec.SizePx)
                Start-Sleep -Milliseconds 500
            }
            $warmStats = Get-Stats -Values $warmValues.ToArray()
            $surfaceSummaries.Add([PSCustomObject]@{
                Surface                  = $spec.Name
                Display                  = $spec.Display
                Mode                     = 'warm'
                Count                    = $warmStats.Count
                MinMs                    = $warmStats.Min
                MedianMs                 = $warmStats.Median
                P95Ms                    = $warmStats.P95
                MaxMs                    = $warmStats.Max
                PostIdleDaemonPrivateMiB = $null
                PostIdleDaemonWorkingMiB = $null
                TraceMedians             = $null
            })

            # Wait for UI to idle-exit cleanly before next surface
            $uiWarmLeft = @(Get-StageUiProcesses -RootPid $daemonPid -StageDir $stage)
            if ($uiWarmLeft.Count -gt 0) {
                [void](Wait-UiExit -RootPid $daemonPid -StageDir $stage -TimeoutMs 10000)
            }
        }
    }

    Write-Host ""
    Write-Host "=== D2X Summon Latency Summary ($Label) ==="
    if ($null -ne $baselineDaemonStats) {
        Write-Host ("Baseline Idle D2X.exe: {0} MiB Private / {1} MiB Working Set" -f $baselineDaemonStats.PrivateMiB, $baselineDaemonStats.WorkingMiB)
    }
    $surfaceSummaries | Select-Object Surface, Mode, Count, MinMs, MedianMs, P95Ms, MaxMs, PostIdleDaemonPrivateMiB | Format-Table -AutoSize

    if ($EnableTrace) {
        Write-Host "=== Trace Stage Medians (Cold Runs, ms) ==="
        foreach ($s in ($surfaceSummaries | Where-Object { $_.Mode -eq 'cold' -and $null -ne $_.TraceMedians })) {
            $pairs = @($s.TraceMedians.GetEnumerator() | Where-Object { $null -ne $_.Value } | ForEach-Object { "$($_.Key)=$($_.Value)" })
            if ($pairs.Count -gt 0) {
                Write-Host "$($s.Surface): $($pairs -join ', ')"
            }
        }
    }

    if ($OutReport) {
        $outParent = Split-Path $OutReport -Parent
        if ($outParent) { New-Item -ItemType Directory -Path $outParent -Force | Out-Null }

        if ($OutReport.EndsWith('.tsv', [StringComparison]::OrdinalIgnoreCase)) {
            $tsv = [System.Text.StringBuilder]::new()
            [void]$tsv.AppendLine("label`tsurface`tmode`tcount`tmin_ms`tmedian_ms`tp95_ms`tmax_ms`tpost_idle_daemon_priv_mib`tpost_idle_daemon_ws_mib`tt_spawn_ms`tt_main_ms`tt_app_ctor_ms`tt_pipe_connect_ms`tt_verify_ms`tt_snapshot_rx_ms`tt_window_create_ms`tt_first_show_ms`tt_first_render_ms`tt_native_menu_ms")
            foreach ($s in $surfaceSummaries) {
                $tm = $s.TraceMedians
                $cols = @(
                    $Label, $s.Surface, $s.Mode, $s.Count,
                    $s.MinMs, $s.MedianMs, $s.P95Ms, $s.MaxMs,
                    $(if ($null -ne $s.PostIdleDaemonPrivateMiB) { $s.PostIdleDaemonPrivateMiB } else { '' }),
                    $(if ($null -ne $s.PostIdleDaemonWorkingMiB) { $s.PostIdleDaemonWorkingMiB } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_spawn_ms']) { $tm['t_spawn_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_main_ms']) { $tm['t_main_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_app_ctor_ms']) { $tm['t_app_ctor_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_pipe_connect_ms']) { $tm['t_pipe_connect_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_verify_ms']) { $tm['t_verify_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_snapshot_rx_ms']) { $tm['t_snapshot_rx_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_window_create_ms']) { $tm['t_window_create_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_first_show_ms']) { $tm['t_first_show_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_first_render_ms']) { $tm['t_first_render_ms'] } else { '' }),
                    $(if ($null -ne $tm -and $null -ne $tm['t_native_menu_ms']) { $tm['t_native_menu_ms'] } else { '' })
                )
                [void]$tsv.AppendLine(($cols -join "`t"))
            }
            [System.IO.File]::WriteAllText($OutReport, $tsv.ToString(), [System.Text.UTF8Encoding]::new($false))
        } else {
            $sb = [System.Text.StringBuilder]::new()
            [void]$sb.AppendLine("# D2X Summon Latency Measurement ($Label)")
            [void]$sb.AppendLine("Timestamp: $(Get-Date -Format o)")
            [void]$sb.AppendLine("AppDir: $resolvedApp")
            [void]$sb.AppendLine("Warmup: $Warmup | Runs: $Runs | IdleWaitMs: $IdleWaitMs | EnableTrace: $([bool]$EnableTrace) | HasTray: true")
            if ($null -ne $baselineDaemonStats) {
                [void]$sb.AppendLine("Baseline Idle D2X.exe: $($baselineDaemonStats.PrivateMiB) MiB private / $($baselineDaemonStats.WorkingMiB) MiB ws")
            }
            [void]$sb.AppendLine("")
            [void]$sb.AppendLine("## Surface Summary")
            [void]$sb.AppendLine("")
            [void]$sb.AppendLine("| Surface | Mode | N | Min (ms) | Median (ms) | P95 (ms) | Max (ms) | Post-Idle D2X.exe Priv (MiB) |")
            [void]$sb.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |")
            foreach ($s in $surfaceSummaries) {
                $privCell = if ($null -ne $s.PostIdleDaemonPrivateMiB) { "$($s.PostIdleDaemonPrivateMiB)" } else { '-' }
                [void]$sb.AppendLine("| $($s.Display) (``$($s.Surface)``) | $($s.Mode) | $($s.Count) | $($s.MinMs) | $($s.MedianMs) | $($s.P95Ms) | $($s.MaxMs) | $privCell |")
            }

            if ($EnableTrace) {
                $traceRows = @($surfaceSummaries | Where-Object { $_.Mode -eq 'cold' -and $null -ne $_.TraceMedians })
                if ($traceRows.Count -gt 0) {
                    [void]$sb.AppendLine("")
                    [void]$sb.AppendLine("## Trace Stage Breakdown (Cold Medians, ms)")
                    [void]$sb.AppendLine("")
                    [void]$sb.AppendLine("| Surface | t_spawn | t_main | t_app_ctor | t_pipe_connect | t_verify | t_snapshot_rx | t_window_create | t_first_show | t_first_render | t_native_menu |")
                    [void]$sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |")
                    foreach ($s in $traceRows) {
                        $tm = $s.TraceMedians
                        $fmt = { param($k) if ($null -ne $tm[$k]) { "$($tm[$k])" } else { '-' } }
                        [void]$sb.AppendLine("| $($s.Surface) | $(& $fmt 't_spawn_ms') | $(& $fmt 't_main_ms') | $(& $fmt 't_app_ctor_ms') | $(& $fmt 't_pipe_connect_ms') | $(& $fmt 't_verify_ms') | $(& $fmt 't_snapshot_rx_ms') | $(& $fmt 't_window_create_ms') | $(& $fmt 't_first_show_ms') | $(& $fmt 't_first_render_ms') | $(& $fmt 't_native_menu_ms') |")
                    }
                }
            }

            [void]$sb.AppendLine("")
            [void]$sb.AppendLine("## Raw Runs")
            [void]$sb.AppendLine("")
            [void]$sb.AppendLine("| Surface | Phase | # | Visible (ms) | Owner | Size (px) | Logical |")
            [void]$sb.AppendLine("| --- | --- | ---: | ---: | --- | --- | --- |")
            foreach ($r in $runRecords) {
                [void]$sb.AppendLine("| $($r.Surface) | $($r.Phase) | $($r.RunIndex) | $($r.VisibleMs) | $($r.OwnerExe) [$($r.OwnerPid)] | $($r.SizePx) | $($r.LogicalSize) |")
            }

            [System.IO.File]::WriteAllText($OutReport, $sb.ToString(), [System.Text.UTF8Encoding]::new($false))
        }
        Write-Host "Report written to $OutReport"
    }
} finally {
    Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ProcessName -in @('D2X', 'D2X.UI') -and
        ([D2XSummonNative]::GetProcessImagePath($_.Id)).StartsWith($stage, [StringComparison]::OrdinalIgnoreCase)
    } | Stop-Process -Force -ErrorAction SilentlyContinue
    if (!$KeepStage -and (Test-Path -LiteralPath $stage)) {
        Start-Sleep -Milliseconds 300
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
