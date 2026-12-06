param(
    [Parameter(Mandatory = $true)]
    [string] $Executable,
    [Parameter(Mandatory = $true)]
    [string] $OutputDirectory,
    [string] $ChromeTitlePattern = '*',
    [string] $TargetProcessName = 'chrome'
)

$ErrorActionPreference = 'Stop'
$PSDefaultParameterValues['Add-Type:CompilerOptions'] = '/nullable:enable'
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$testFile = Join-Path $OutputDirectory 'snap-observer.txt'
Set-Content -LiteralPath $testFile -Value 'MonitorSpaces disposable snap-state observer.' -Encoding utf8

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class IsolationProbe
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public uint Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public uint Length, Flags, ShowCommand;
        public POINT MinPosition, MaxPosition;
        public RECT NormalPosition, DevicePosition;
    }
    public sealed class MonitorData
    {
        public IntPtr Handle { get; set; }
        public string Device { get; set; } = "";
        public RECT Bounds { get; set; }
        public bool Primary { get; set; }
    }
    public sealed class WindowData
    {
        public IntPtr Handle { get; set; }
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; } = "";
        public string Title { get; set; } = "";
        public IntPtr Monitor { get; set; }
        public RECT Rect { get; set; }
        public WINDOWPLACEMENT Placement { get; set; }
        public bool Visible { get; set; }
        public bool Iconic { get; set; }
        public bool Zoomed { get; set; }
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    private delegate bool WindowProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maximum);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern void keybd_event(byte virtualKey, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string title);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);

    public static MonitorData[] GetMonitors()
    {
        var result = new List<MonitorData>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, rect, data) =>
        {
            var info = new MONITORINFOEX { Size = (uint)Marshal.SizeOf<MONITORINFOEX>(), Device = "" };
            if (GetMonitorInfo(monitor, ref info))
                result.Add(new MonitorData { Handle = monitor, Device = info.Device, Bounds = info.Monitor, Primary = (info.Flags & 1) != 0 });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }

    public static WindowData[] GetWindows()
    {
        var result = new List<WindowData>();
        EnumWindows((window, data) =>
        {
            var title = new StringBuilder(1024);
            GetWindowText(window, title, title.Capacity);
            GetWindowThreadProcessId(window, out uint pid);
            string processName = "";
            try { processName = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }
            var placement = new WINDOWPLACEMENT { Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            GetWindowPlacement(window, ref placement);
            GetWindowRect(window, out RECT rect);
            result.Add(new WindowData {
                Handle = window, ProcessId = pid, ProcessName = processName, Title = title.ToString(),
                Monitor = MonitorFromWindow(window, 2), Rect = rect, Placement = placement,
                Visible = IsWindowVisible(window), Iconic = IsIconic(window), Zoomed = IsZoomed(window)
            });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }

    public static WindowData? GetWindow(IntPtr handle)
    {
        foreach (var item in GetWindows()) if (item.Handle == handle) return item;
        return null;
    }

    public static bool MoveForTest(IntPtr window, RECT bounds)
    {
        int width = Math.Max(500, (bounds.Right - bounds.Left) / 2);
        int height = Math.Max(500, (bounds.Bottom - bounds.Top) * 3 / 4);
        return SetWindowPos(window, IntPtr.Zero, bounds.Left + 80, bounds.Top + 80, width, height, 0x0004 | 0x0010);
    }

    public static bool ClickWindowCenter(IntPtr window)
    {
        if (!GetWindowRect(window, out RECT rect)) return false;
        int x = rect.Left + Math.Max(1, rect.Right - rect.Left) / 2;
        int y = rect.Top + Math.Max(1, rect.Bottom - rect.Top) / 2;
        if (!SetCursorPos(x, y)) return false;
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        return true;
    }

    public static void SendSnapLeft()
    {
        Key(0x5B, true); Key(0x25, true); Key(0x25, false); Key(0x5B, false);
    }
    public static void SendWorkspaceRight() { Hotkey(0x27); }
    public static void SendWorkspaceLeft() { Hotkey(0x25); }
    private static void Hotkey(byte key)
    {
        Key(0x11, true); Key(0x12, true); Key(key, true); Key(key, false); Key(0x12, false); Key(0x11, false);
    }
    private static void Key(byte key, bool down) { keybd_event(key, 0, down ? 0u : 2u, UIntPtr.Zero); }
}
'@

function Wait-Until([scriptblock] $Condition, [string] $Failure, [int] $TimeoutMilliseconds = 10000) {
    $deadline = [Environment]::TickCount64 + $TimeoutMilliseconds
    while ([Environment]::TickCount64 -lt $deadline) {
        $value = & $Condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 100
    }
    throw $Failure
}

function Get-State([IntPtr] $Handle) {
    $state = [IsolationProbe]::GetWindow($Handle)
    if ($null -eq $state) { throw "HWND $Handle no longer exists." }
    return $state
}

function State-Fingerprint($State) {
    return [ordered]@{
        Handle = $State.Handle.ToInt64()
        Monitor = $State.Monitor.ToInt64()
        Visible = $State.Visible
        Iconic = $State.Iconic
        Zoomed = $State.Zoomed
        Rect = @($State.Rect.Left, $State.Rect.Top, $State.Rect.Right, $State.Rect.Bottom)
        ShowCommand = $State.Placement.ShowCommand
        PlacementFlags = $State.Placement.Flags
        NormalRect = @(
            $State.Placement.NormalPosition.Left,
            $State.Placement.NormalPosition.Top,
            $State.Placement.NormalPosition.Right,
            $State.Placement.NormalPosition.Bottom)
    }
}

function Assert-SameState($Expected, $Actual, [string] $Message) {
    $left = (State-Fingerprint $Expected | ConvertTo-Json -Compress)
    $right = (State-Fingerprint $Actual | ConvertTo-Json -Compress)
    if ($left -ne $right) { throw "$Message`nExpected $left`nActual   $right" }
}

function Set-TestForeground([IntPtr] $Handle, [string] $Name) {
    [IsolationProbe]::SetForegroundWindow($Handle) | Out-Null
    Start-Sleep -Milliseconds 200
    if ([IsolationProbe]::GetForegroundWindow() -ne $Handle) {
        [IsolationProbe]::ClickWindowCenter($Handle) | Out-Null
    }
    Wait-Until {
        [IsolationProbe]::GetForegroundWindow() -eq $Handle
    } "Could not give foreground to $Name (HWND 0x$($Handle.ToInt64().ToString('X')))." | Out-Null
}

$app = $null
$observer = $null
$result = [ordered]@{ StartedUtc = [DateTimeOffset]::UtcNow; Passed = $false; Checks = @() }
try {
    $monitors = [IsolationProbe]::GetMonitors()
    if ($monitors.Count -lt 2) { throw "At least two active HMONITOR values are required; found $($monitors.Count)." }

    $env:INDEPENDENT_DESKTOPS_DATA_DIR = $OutputDirectory
    $observer = Start-Process -FilePath 'notepad.exe' -ArgumentList ('"' + $testFile + '"') -PassThru
    $observerWindow = Wait-Until {
        [IsolationProbe]::GetWindows() | Where-Object { $_.Visible -and $_.Title -like '*snap-observer*Notepad*' } | Select-Object -First 1
    } 'Disposable Notepad observer did not appear.'

    $currentWindows = [IsolationProbe]::GetWindows()
    $chromeWindows = @($currentWindows | Where-Object {
        $_.Visible -and $_.ProcessName -eq $TargetProcessName -and $_.Title -like $ChromeTitlePattern
    })
    $targetChrome = $null
    $targetMonitor = $null
    $observerMonitor = $null
    foreach ($monitor in $monitors) {
        $candidate = $chromeWindows | Where-Object { $_.Monitor -eq $monitor.Handle } | Select-Object -First 1
        $other = $monitors | Where-Object { $_.Handle -ne $monitor.Handle } | Select-Object -First 1
        if ($candidate -and $other) {
            $targetChrome = $candidate
            $targetMonitor = $monitor
            $observerMonitor = $other
            break
        }
    }
    if (-not $targetChrome) { throw "No visible '$TargetProcessName' target window matched '$ChromeTitlePattern'." }

    [IsolationProbe]::MoveForTest($observerWindow.Handle, $observerMonitor.Bounds) | Out-Null
    Set-TestForeground $observerWindow.Handle 'the snapped Notepad observer'
    [IsolationProbe]::SendSnapLeft()
    Start-Sleep -Milliseconds 700

    # Adopt the test windows only after their physical placement is final. A
    # programmatic SetWindowPos raises LOCATIONCHANGE, not the user-level
    # MOVESIZEEND signal that production uses for live monitor reassignment.
    $app = Start-Process -FilePath $Executable -ArgumentList '--debug' -PassThru
    Wait-Until { [IsolationProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops') } 'Application message window did not appear.' | Out-Null
    Start-Sleep -Milliseconds 300

    $observerBefore = Get-State $observerWindow.Handle
    $chromeBefore = Get-State $targetChrome.Handle
    if ($observerBefore.Monitor -ne $observerMonitor.Handle) { throw 'Observer was not placed on the non-target monitor.' }
    if ($chromeBefore.Monitor -ne $targetMonitor.Handle) { throw 'Chrome target moved before validation.' }
    Set-TestForeground $observerWindow.Handle 'the snapped Notepad observer'
    $foregroundBefore = [IsolationProbe]::GetForegroundWindow()

    [IsolationProbe]::SetCursorPos(
        [int](($targetMonitor.Bounds.Left + $targetMonitor.Bounds.Right) / 2),
        [int](($targetMonitor.Bounds.Top + $targetMonitor.Bounds.Bottom) / 2)) | Out-Null
    [IsolationProbe]::SendWorkspaceRight()
    Start-Sleep -Milliseconds 800

    $observerWhileTargetHidden = Get-State $observerWindow.Handle
    $chromeHidden = Get-State $targetChrome.Handle
    Assert-SameState $observerBefore $observerWhileTargetHidden 'Observer monitor changed while the other monitor switched.'
    if ($chromeHidden.Visible) { throw 'Target Chrome window was not hidden.' }
    $foregroundAfter = [IsolationProbe]::GetForegroundWindow()
    if ($foregroundAfter -ne $foregroundBefore) {
        throw "Foreground changed on the non-target monitor. Expected HWND 0x$($foregroundBefore.ToInt64().ToString('X')); actual HWND 0x$($foregroundAfter.ToInt64().ToString('X'))."
    }
    $result.Checks += 'Target monitor switched: observer snapped Notepad placement/state/focus unchanged; target Chrome hidden.'

    [IsolationProbe]::SendWorkspaceLeft()
    Start-Sleep -Milliseconds 800
    $observerAfterTargetRestore = Get-State $observerWindow.Handle
    $chromeRestored = Get-State $targetChrome.Handle
    Assert-SameState $observerBefore $observerAfterTargetRestore 'Observer changed when target monitor restored.'
    Assert-SameState $chromeBefore $chromeRestored 'Chrome did not restore with identical placement/state.'
    $result.Checks += 'Target monitor restored: Chrome and observer exact native state fingerprints matched.'

    # Reverse direction. Keep Chrome foreground on its monitor and switch the
    # monitor containing snapped Notepad; Chrome must receive no mutation.
    Set-TestForeground $targetChrome.Handle 'the Chrome isolation target'
    $chromeReverseBefore = Get-State $targetChrome.Handle
    $observerReverseBefore = Get-State $observerWindow.Handle
    $reverseForeground = [IsolationProbe]::GetForegroundWindow()
    [IsolationProbe]::SetCursorPos(
        [int](($observerMonitor.Bounds.Left + $observerMonitor.Bounds.Right) / 2),
        [int](($observerMonitor.Bounds.Top + $observerMonitor.Bounds.Bottom) / 2)) | Out-Null
    [IsolationProbe]::SendWorkspaceRight()
    Start-Sleep -Milliseconds 800
    $observerReverseHidden = Get-State $observerWindow.Handle
    $chromeReverseWhileHidden = Get-State $targetChrome.Handle
    if ($observerReverseHidden.Visible) { throw 'Snapped observer was not hidden on its target monitor.' }
    Assert-SameState $chromeReverseBefore $chromeReverseWhileHidden 'Chrome changed while the other monitor switched.'
    $reverseForegroundAfter = [IsolationProbe]::GetForegroundWindow()
    if ($reverseForegroundAfter -ne $reverseForeground) {
        throw "Foreground Chrome changed during reverse isolation test. Expected HWND 0x$($reverseForeground.ToInt64().ToString('X')); actual HWND 0x$($reverseForegroundAfter.ToInt64().ToString('X'))."
    }

    [IsolationProbe]::SendWorkspaceLeft()
    Start-Sleep -Milliseconds 800
    $observerReverseRestored = Get-State $observerWindow.Handle
    $chromeReverseAfter = Get-State $targetChrome.Handle
    Assert-SameState $observerReverseBefore $observerReverseRestored 'Snapped Notepad did not restore identically.'
    Assert-SameState $chromeReverseBefore $chromeReverseAfter 'Chrome changed during reverse restore.'
    $result.Checks += 'Reverse monitor switch: Chrome unchanged; snapped Notepad hid/restored with exact state.'

    # Repeat the first direction twice to exercise event ordering and suppression.
    [IsolationProbe]::SetCursorPos(
        [int](($targetMonitor.Bounds.Left + $targetMonitor.Bounds.Right) / 2),
        [int](($targetMonitor.Bounds.Top + $targetMonitor.Bounds.Bottom) / 2)) | Out-Null
    foreach ($iteration in 1..2) {
        $observerStable = Get-State $observerWindow.Handle
        [IsolationProbe]::SendWorkspaceRight(); Start-Sleep -Milliseconds 450
        Assert-SameState $observerStable (Get-State $observerWindow.Handle) "Observer changed on repeated switch $iteration."
        [IsolationProbe]::SendWorkspaceLeft(); Start-Sleep -Milliseconds 450
        Assert-SameState $observerStable (Get-State $observerWindow.Handle) "Observer changed on repeated restore $iteration."
    }
    $result.Checks += 'Two repeated away/back cycles preserved the non-target snapped observer exactly.'

    $result.Passed = $true
    $result.TargetMonitor = $targetMonitor.Device
    $result.ObserverMonitor = $observerMonitor.Device
    $result.TargetChrome = $targetChrome.Title
    $result.Observer = $observerWindow.Title
}
finally {
    $messageWindow = [IsolationProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops')
    if ($messageWindow -ne [IntPtr]::Zero) {
        [IsolationProbe]::PostMessage($messageWindow, 0x800C, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        if ($app) { $app.WaitForExit(10000) | Out-Null }
    }
    if ($observerWindow) {
        [IsolationProbe]::PostMessage($observerWindow.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    }
    $result.CompletedUtc = [DateTimeOffset]::UtcNow
    $result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'hardware-isolation-result.json') -Encoding utf8
}

$result | ConvertTo-Json -Depth 8
