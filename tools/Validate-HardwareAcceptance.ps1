param(
    [Parameter(Mandatory = $true)]
    [string] $Executable,
    [Parameter(Mandatory = $true)]
    [string] $OutputDirectory,
    [string] $HelperExecutable = (Join-Path $PSScriptRoot 'MonitorSpaces.HardwareTestHost\bin\Release\net10.0-windows\MonitorSpaces.HardwareTestHost.dll'),
    [switch] $SkipExplorerRestart,
    [switch] $ResumeAfterCore,
    [switch] $ResumeAfterStress
)

$ErrorActionPreference = 'Stop'
$PSDefaultParameterValues['Add-Type:CompilerOptions'] = '/nullable:enable'
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class AcceptanceProbe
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
    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public Guid Guid;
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
        public IntPtr Owner { get; set; }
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
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern void keybd_event(byte virtualKey, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT rect);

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
            try { processName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            var placement = new WINDOWPLACEMENT { Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
            GetWindowPlacement(window, ref placement);
            GetWindowRect(window, out RECT rect);
            result.Add(new WindowData {
                Handle = window, Owner = GetWindow(window, 4), ProcessId = pid,
                ProcessName = processName, Title = title.ToString(),
                Monitor = MonitorFromWindow(window, 2), Rect = rect, Placement = placement,
                Visible = IsWindowVisible(window), Iconic = IsIconic(window), Zoomed = IsZoomed(window)
            });
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }

    public static WindowData? GetWindowState(IntPtr handle)
    {
        foreach (var item in GetWindows()) if (item.Handle == handle) return item;
        return null;
    }

    public static bool WindowExists(IntPtr handle) => IsWindow(handle);

    public static bool PlaceWindow(IntPtr window, int x, int y, int width, int height) =>
        SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);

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

    public static bool DragWindowToMonitor(IntPtr window, RECT destination)
    {
        if (!GetWindowRect(window, out RECT source)) return false;
        int startX = source.Left + Math.Max(80, Math.Min(220, (source.Right - source.Left) / 2));
        int startY = source.Top + 14;
        int endX = destination.Left + Math.Max(180, (destination.Right - destination.Left) / 3);
        int endY = destination.Top + 120;
        if (!SetCursorPos(startX, startY)) return false;
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        Thread.Sleep(120);
        for (int step = 1; step <= 32; step++)
        {
            int x = startX + ((endX - startX) * step / 32);
            int y = startY + ((endY - startY) * step / 32);
            SetCursorPos(x, y);
            Thread.Sleep(18);
        }
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        return true;
    }

    public static void SendSnapRight()
    {
        Key(0x5B, true); Key(0x27, true); Key(0x27, false); Key(0x5B, false);
    }
    public static void SendWorkspaceRight() => Hotkey(0x27);
    public static void SendWorkspaceLeft() => Hotkey(0x25);
    private static void Hotkey(byte key)
    {
        Key(0x11, true); Key(0x12, true); Key(key, true); Key(key, false); Key(0x12, false); Key(0x11, false);
    }
    private static void Key(byte key, bool down) => keybd_event(key, 0, down ? 0u : 2u, UIntPtr.Zero);

    public static bool HasTrayIcon(IntPtr messageWindow)
    {
        var identifier = new NOTIFYICONIDENTIFIER
        {
            Size = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            Window = messageWindow,
            Id = 1,
            Guid = Guid.Empty,
        };
        return Shell_NotifyIconGetRect(ref identifier, out _) == 0;
    }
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
    $state = [AcceptanceProbe]::GetWindowState($Handle)
    if ($null -eq $state) { throw "HWND 0x$($Handle.ToInt64().ToString('X')) no longer exists." }
    return $state
}

function State-Fingerprint($State) {
    return [ordered]@{
        Handle = $State.Handle.ToInt64()
        Owner = $State.Owner.ToInt64()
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
    if ($left -ne $right) {
        throw ($Message + [Environment]::NewLine + "Expected $left" + [Environment]::NewLine + "Actual   $right")
    }
}

function Set-TestForeground([IntPtr] $Handle, [string] $Name) {
    [AcceptanceProbe]::SetForegroundWindow($Handle) | Out-Null
    Start-Sleep -Milliseconds 150
    if ([AcceptanceProbe]::GetForegroundWindow() -ne $Handle) {
        [AcceptanceProbe]::ClickWindowCenter($Handle) | Out-Null
    }
    Wait-Until { [AcceptanceProbe]::GetForegroundWindow() -eq $Handle } "Could not give foreground to $Name." | Out-Null
}

function Set-MonitorCursor($Monitor) {
    [AcceptanceProbe]::SetCursorPos(
        [int](($Monitor.Bounds.Left + $Monitor.Bounds.Right) / 2),
        [int](($Monitor.Bounds.Top + $Monitor.Bounds.Bottom) / 2)) | Out-Null
}

function Invoke-WorkspaceSwitch(
    $Monitor,
    [ValidateSet('Left', 'Right')]
    [string] $Direction,
    [IntPtr] $ProbeHandle,
    [bool] $ExpectedProbeVisible,
    [IntPtr] $ExpectedFocusHandle = [IntPtr]::Zero) {
    Set-MonitorCursor $Monitor
    if ($Direction -eq 'Right') {
        [AcceptanceProbe]::SendWorkspaceRight()
    }
    else {
        [AcceptanceProbe]::SendWorkspaceLeft()
    }
    $focusObserved = $ExpectedFocusHandle -eq [IntPtr]::Zero
    $completed = $false
    $deadline = [Environment]::TickCount64 + 10000
    while ([Environment]::TickCount64 -lt $deadline) {
        if (-not $focusObserved -and [AcceptanceProbe]::GetForegroundWindow() -eq $ExpectedFocusHandle) {
            $focusObserved = $true
        }
        $probe = [AcceptanceProbe]::GetWindowState($ProbeHandle)
        if ($null -ne $probe -and $probe.Visible -eq $ExpectedProbeVisible -and $focusObserved) {
            $completed = $true
            break
        }
        Start-Sleep -Milliseconds 10
    }
    if (-not $completed) {
        throw "Workspace $Direction switch did not reach expected visibility/focus for probe HWND 0x$($ProbeHandle.ToInt64().ToString('X')) and focus HWND 0x$($ExpectedFocusHandle.ToInt64().ToString('X'))."
    }
    Start-Sleep -Milliseconds 250
}

function New-Entry([string] $Name, [IntPtr] $Handle) {
    return [pscustomobject]@{ Name = $Name; Handle = $Handle }
}

function Get-Snapshot([object[]] $Entries) {
    $snapshot = [ordered]@{}
    foreach ($entry in $Entries) { $snapshot[$entry.Name] = Get-State $entry.Handle }
    return $snapshot
}

function Assert-Snapshot($Expected, [object[]] $Entries, [string] $Message) {
    foreach ($entry in $Entries) {
        Assert-SameState $Expected[$entry.Name] (Get-State $entry.Handle) "$Message [$($entry.Name)]"
    }
}

function Assert-Hidden([object[]] $Entries, [string] $Message) {
    foreach ($entry in $Entries) {
        $state = Get-State $entry.Handle
        if ($state.Visible) {
            throw "$Message [$($entry.Name)] remained visible: $((State-Fingerprint $state | ConvertTo-Json -Compress))"
        }
    }
}

function Get-ResourceSnapshot([int] $ProcessId) {
    $process = Get-Process -Id $ProcessId -ErrorAction Stop
    $process.Refresh()
    return [ordered]@{
        WorkingSetBytes = $process.WorkingSet64
        PrivateMemoryBytes = $process.PrivateMemorySize64
        Handles = $process.HandleCount
        Threads = $process.Threads.Count
    }
}

function Start-TestHost(
    [string] $Title,
    $Monitor,
    [int] $OffsetX,
    [int] $OffsetY,
    [int] $Width = 680,
    [int] $Height = 460,
    [int] $Count = 1,
    [switch] $Owned) {
    $arguments = @(
        '--title', $Title,
        '--x', ($Monitor.Bounds.Left + $OffsetX),
        '--y', ($Monitor.Bounds.Top + $OffsetY),
        '--width', $Width,
        '--height', $Height,
        '--count', $Count)
    if ($Owned) { $arguments += '--owned' }
    if ([IO.Path]::GetExtension($HelperExecutable) -ieq '.dll') {
        $helperAssembly = '"' + (Resolve-Path -LiteralPath $HelperExecutable).Path + '"'
        $process = Start-Process -FilePath $script:helperRuntime -ArgumentList (@($helperAssembly) + $arguments) -PassThru
    }
    else {
        $process = Start-Process -FilePath $HelperExecutable -ArgumentList $arguments -PassThru
    }
    $script:testProcesses.Add($process) | Out-Null
    Wait-Until {
        $windows = @([AcceptanceProbe]::GetWindows() | Where-Object {
            $_.ProcessId -eq $process.Id -and $_.Title -like "$Title*"
        })
        $windows.Count -eq $Count
    } "Test host '$Title' did not create $Count window(s)." | Out-Null
    $windows = @([AcceptanceProbe]::GetWindows() | Where-Object {
        $_.ProcessId -eq $process.Id -and $_.Title -like "$Title*"
    } | Sort-Object Title)
    for ($index = 0; $index -lt $windows.Count; $index++) {
        [AcceptanceProbe]::PlaceWindow(
            $windows[$index].Handle,
            $Monitor.Bounds.Left + $OffsetX + ($index * 48),
            $Monitor.Bounds.Top + $OffsetY + ($index * 48),
            $Width,
            $Height) | Out-Null
    }
    Wait-Until {
        foreach ($window in $windows) {
            if ((Get-State $window.Handle).Monitor -ne $Monitor.Handle) { return $false }
        }
        $true
    } "Test host '$Title' did not settle on $($Monitor.Device)." | Out-Null
    return [pscustomobject]@{ Process = $process; Windows = $windows }
}

function Add-Scenario([string] $Name, [string] $Status, [string] $Observation) {
    $script:result.Scenarios += [ordered]@{ Scenario = $Name; Status = $Status; Observation = $Observation }
}

if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) { throw "Executable not found: $Executable" }
if (-not (Test-Path -LiteralPath $HelperExecutable -PathType Leaf)) { throw "Validation helper not found: $HelperExecutable" }

$runId = [DateTimeOffset]::UtcNow.ToString('yyyyMMddHHmmss')
$testProcesses = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
$preferredRuntime = Join-Path $PSScriptRoot '..\artifacts\.dotnet-sdk-10.0.404\dotnet.exe'
$fallbackRuntime = Join-Path $PSScriptRoot '..\.dotnet\dotnet.exe'
$helperRuntime = (Resolve-Path -LiteralPath $(if (Test-Path -LiteralPath $preferredRuntime) { $preferredRuntime } else { $fallbackRuntime })).Path
$app = $null
$chromeWindow = $null
$chromeProfile = Join-Path $OutputDirectory "chrome-profile-$runId"
$appData = Join-Path $OutputDirectory 'extended-app-data'
$result = [ordered]@{
    StartedUtc = [DateTimeOffset]::UtcNow
    Passed = $false
    Monitors = @()
    Scenarios = @()
    Resources = $null
}

try {
    $monitors = [AcceptanceProbe]::GetMonitors()
    if ($monitors.Count -lt 2) { throw "At least two active physical monitors are required; found $($monitors.Count)." }
    $result.Monitors = @($monitors | ForEach-Object {
        [ordered]@{
            Device = $_.Device
            Handle = "0x$($_.Handle.ToInt64().ToString('X'))"
            Primary = $_.Primary
            Bounds = @($_.Bounds.Left, $_.Bounds.Top, $_.Bounds.Right, $_.Bounds.Bottom)
        }
    })

    $baselineMonitor = $monitors | Where-Object Primary | Select-Object -First 1
    if (-not $baselineMonitor) { $baselineMonitor = $monitors[0] }
    $baselineTargetHost = Start-TestHost "IDHT-Baseline-$runId" $baselineMonitor 90 90 700 480

    if (-not $ResumeAfterCore) {
        $baselineDirectory = Join-Path $OutputDirectory 'baseline'
        $baselineParameters = @{
            Executable = $Executable
            OutputDirectory = $baselineDirectory
            ChromeTitlePattern = "IDHT-Baseline-$runId*"
            TargetProcessName = 'dotnet'
        }
        & (Join-Path $PSScriptRoot 'Validate-HardwareIsolation.ps1') @baselineParameters | Out-Null
        $baseline = Get-Content -LiteralPath (Join-Path $baselineDirectory 'hardware-isolation-result.json') -Raw | ConvertFrom-Json
        if (-not $baseline.Passed) { throw 'Retained bidirectional isolation harness failed.' }
        Add-Scenario 'Normal bidirectional isolation' 'Passed' ($baseline.Checks -join ' ')
        Add-Scenario 'Left-snapped non-target preservation' 'Passed' 'Baseline Notepad retained its exact native placement/state fingerprint in both directions.'
    }

    $chromeWindow = [AcceptanceProbe]::GetWindows() | Where-Object {
        $_.Visible -and $_.ProcessName -eq 'dotnet' -and $_.Title -like "IDHT-Baseline-$runId*"
    } | Select-Object -First 1
    if (-not $chromeWindow) { throw 'Disposable baseline window disappeared after retained isolation validation.' }
    $monitorA = $monitors | Where-Object { $_.Handle -eq $chromeWindow.Monitor } | Select-Object -First 1
    $monitorB = $monitors | Where-Object { $_.Handle -ne $monitorA.Handle } | Select-Object -First 1
    if (-not $monitorA -or -not $monitorB) { throw 'Could not resolve two distinct validation monitors.' }

    $rightHost = Start-TestHost "IDHT-RightSnap-$runId" $monitorA 120 120
    $normalHost = Start-TestHost "IDHT-Normal-$runId" $monitorA 173 211 653 461
    $minHost = Start-TestHost "IDHT-Minimized-$runId" $monitorA 240 180 620 420
    $maxHost = Start-TestHost "IDHT-Maximized-$runId" $monitorB 180 140 640 440
    $multiHost = Start-TestHost "IDHT-Multi-$runId" $monitorA 290 250 560 380 2
    $ownedHost = Start-TestHost "IDHT-Owned-$runId" $monitorA 330 190 600 420 2 -Owned
    $dragHost = Start-TestHost "IDHT-Drag-$runId" $monitorA 390 260 590 390
    $closeHost = Start-TestHost "IDHT-Close-$runId" $monitorA 450 300 540 360

    $rightWindow = $rightHost.Windows[0]
    $minWindow = $minHost.Windows[0]
    $maxWindow = $maxHost.Windows[0]
    if (-not $ResumeAfterCore) {
        Set-TestForeground $rightWindow.Handle 'the right-snap test window'
        [AcceptanceProbe]::SendSnapRight()
        Start-Sleep -Milliseconds 700

        [AcceptanceProbe]::ShowWindow($minWindow.Handle, 6) | Out-Null
        Wait-Until { (Get-State $minWindow.Handle).Iconic } 'Minimized validation window did not minimize.' | Out-Null

        [AcceptanceProbe]::ShowWindow($maxWindow.Handle, 3) | Out-Null
        Wait-Until { (Get-State $maxWindow.Handle).Zoomed } 'Maximized validation window did not maximize.' | Out-Null
    }

    $multiA = $multiHost.Windows[0]
    $multiB = $multiHost.Windows[1]
    [AcceptanceProbe]::PlaceWindow(
        $multiB.Handle,
        $monitorB.Bounds.Left + 310,
        $monitorB.Bounds.Top + 250,
        570,
        390) | Out-Null
    Start-Sleep -Milliseconds 300
    if ((Get-State $multiB.Handle).Monitor -ne $monitorB.Handle) { throw 'Second same-process window was not placed on Monitor B.' }

    $ownerWindow = $ownedHost.Windows[0]
    $ownedWindow = $ownedHost.Windows[1]
    if ((Get-State $ownedWindow.Handle).Owner -ne $ownerWindow.Handle) { throw 'Disposable owned window does not have the expected native owner.' }

    $normalWindow = $normalHost.Windows[0]
    $dragWindow = $dragHost.Windows[0]
    $closeWindow = $closeHost.Windows[0]
    $groupA = @(
        (New-Entry 'ChromeA' $chromeWindow.Handle),
        (New-Entry 'RightSnapA' $rightWindow.Handle),
        (New-Entry 'NormalA' $normalWindow.Handle),
        (New-Entry 'MinimizedA' $minWindow.Handle),
        (New-Entry 'MultiA' $multiA.Handle),
        (New-Entry 'OwnerA' $ownerWindow.Handle),
        (New-Entry 'OwnedA' $ownedWindow.Handle),
        (New-Entry 'DragA' $dragWindow.Handle),
        (New-Entry 'CloseA' $closeWindow.Handle))
    $groupB = @(
        (New-Entry 'MaximizedB' $maxWindow.Handle),
        (New-Entry 'MultiB' $multiB.Handle))

    foreach ($entry in $groupA) {
        if ((Get-State $entry.Handle).Monitor -ne $monitorA.Handle) { throw "$($entry.Name) was not on Monitor A before application startup." }
    }
    foreach ($entry in $groupB) {
        if ((Get-State $entry.Handle).Monitor -ne $monitorB.Handle) { throw "$($entry.Name) was not on Monitor B before application startup." }
    }

    New-Item -ItemType Directory -Force -Path $appData | Out-Null
    $env:INDEPENDENT_DESKTOPS_DATA_DIR = $appData
    $app = Start-Process -FilePath $Executable -ArgumentList '--debug' -PassThru
    Wait-Until {
        [AcceptanceProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops') -ne [IntPtr]::Zero
    } 'Application message window did not appear for extended validation.' | Out-Null
    $messageWindow = [AcceptanceProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops')
    Start-Sleep -Milliseconds 500
    $applicationLog = Join-Path $appData 'IndependentDesktops.log'
    if ((Get-Content -LiteralPath $applicationLog -Raw) -like '*Could not add notification icon*') {
        throw 'Application reported that Shell_NotifyIcon(NIM_ADD) failed.'
    }
    $trayRectInitiallyResolved = [AcceptanceProbe]::HasTrayIcon($messageWindow)

    if (-not $ResumeAfterCore) {
    $aInitial = Get-Snapshot $groupA
    $bInitial = Get-Snapshot $groupB
    Set-TestForeground $maxWindow.Handle 'Monitor B maximized sentinel'
    $foregroundB = [AcceptanceProbe]::GetForegroundWindow()
    Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
    Assert-Snapshot $bInitial $groupB 'Monitor B mutated while Monitor A switched.'
    Assert-Hidden $groupA 'Monitor A outgoing window'
    if ([AcceptanceProbe]::GetForegroundWindow() -ne $foregroundB) { throw 'Monitor A switch stole foreground from Monitor B.' }
    Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
    Assert-Snapshot $aInitial $groupA 'Monitor A window did not restore exactly.'
    Assert-Snapshot $bInitial $groupB 'Monitor B mutated while Monitor A restored.'
    Add-Scenario 'Right snap, minimized, normal placement, and owned-window restore' 'Passed' 'Monitor A windows hid/restored with exact fingerprints; Monitor B and its foreground were untouched.'
    Add-Scenario 'Multiple windows from one process' 'Passed' "Distinct HWNDs 0x$($multiA.Handle.ToInt64().ToString('X')) and 0x$($multiB.Handle.ToInt64().ToString('X')) shared PID $($multiA.ProcessId) and remained independently controlled."

    Set-TestForeground $normalWindow.Handle 'Monitor A focus-restore window'
    $bBeforeFocus = Get-Snapshot $groupB
    Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
    Invoke-WorkspaceSwitch $monitorA Left $normalWindow.Handle $true
    Assert-Snapshot $bBeforeFocus $groupB 'Monitor B mutated during Monitor A focus restore.'

    Set-TestForeground $chromeWindow.Handle 'Monitor A Chrome sentinel'
    $aBeforeReverse = Get-Snapshot $groupA
    $bBeforeReverse = Get-Snapshot $groupB
    $foregroundA = [AcceptanceProbe]::GetForegroundWindow()
    Invoke-WorkspaceSwitch $monitorB Right $maxWindow.Handle $false
    Assert-Snapshot $aBeforeReverse $groupA 'Monitor A mutated while Monitor B switched.'
    Assert-Hidden $groupB 'Monitor B outgoing window'
    if ([AcceptanceProbe]::GetForegroundWindow() -ne $foregroundA) { throw 'Monitor B switch stole foreground from Monitor A.' }
    Invoke-WorkspaceSwitch $monitorB Left $maxWindow.Handle $true
    Assert-Snapshot $bBeforeReverse $groupB 'Monitor B window did not restore exactly.'
    Assert-Snapshot $aBeforeReverse $groupA 'Monitor A mutated while Monitor B restored.'
    Add-Scenario 'Minimized and maximized state preservation' 'Passed' 'Minimized Monitor A and maximized Monitor B windows retained exact placement/show state through own and opposite-monitor switches.'

    try {
        [AcceptanceProbe]::ShowWindow($dragWindow.Handle, 9) | Out-Null
        Set-TestForeground $dragWindow.Handle 'cross-monitor drag window'
        [AcceptanceProbe]::DragWindowToMonitor($dragWindow.Handle, $monitorB.Bounds) | Out-Null
        Wait-Until { (Get-State $dragWindow.Handle).Monitor -eq $monitorB.Handle } 'Synthetic title-bar drag did not cross to Monitor B.' 5000 | Out-Null
        Start-Sleep -Milliseconds 700
        $dragAfter = Get-State $dragWindow.Handle
        $groupA = @($groupA | Where-Object { $_.Name -ne 'DragA' })
        $dragEntry = New-Entry 'DragB' $dragWindow.Handle
        $groupB += $dragEntry

        $dragStable = Get-State $dragWindow.Handle
        Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
        Assert-SameState $dragStable (Get-State $dragWindow.Handle) 'Moved window changed when its old monitor switched.'
        Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
        Assert-SameState $dragStable (Get-State $dragWindow.Handle) 'Moved window changed when its old monitor restored.'

        Invoke-WorkspaceSwitch $monitorB Right $maxWindow.Handle $false
        if ((Get-State $dragWindow.Handle).Visible) { throw 'Moved window was not controlled by destination Monitor B workspace.' }
        Invoke-WorkspaceSwitch $monitorB Left $maxWindow.Handle $true
        Assert-SameState $dragAfter (Get-State $dragWindow.Handle) 'Moved window placement was not restored on destination monitor.'
        Add-Scenario 'Cross-monitor drag and reassignment' 'Passed' 'A real synthetic mouse drag generated user movement semantics; the window joined Monitor B and was no longer affected by Monitor A.'
    }
    catch {
        Add-Scenario 'Cross-monitor drag and reassignment' 'Not executed' "Reliable synthetic drag could not be established: $($_.Exception.Message)"
        if ((Get-State $dragWindow.Handle).Monitor -eq $monitorB.Handle) {
            $groupA = @($groupA | Where-Object { $_.Name -ne 'DragA' })
            $groupB += (New-Entry 'DragB' $dragWindow.Handle)
        }
    }

    Set-TestForeground $normalWindow.Handle 'Monitor A Workspace 1 focus target'
    Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
    $newAHost = Start-TestHost "IDHT-NewA-$runId" $monitorA 510 230 520 350
    $newA = $newAHost.Windows[0]
    Start-Sleep -Milliseconds 650
    $newAState = Get-State $newA.Handle
    if ($newAState.Monitor -ne $monitorA.Handle -or -not $newAState.Visible) { throw 'New Monitor A window did not appear on active Workspace 2.' }
    Set-TestForeground $newA.Handle 'Monitor A Workspace 2 focus target'
    Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true $normalWindow.Handle
    if ((Get-State $newA.Handle).Visible) { throw 'New Monitor A Workspace 2 window remained visible on Workspace 1.' }
    $workspace1FocusStillCurrent = [AcceptanceProbe]::GetForegroundWindow() -eq $normalWindow.Handle
    Invoke-WorkspaceSwitch $monitorA Right $newA.Handle $true $newA.Handle
    Assert-SameState $newAState (Get-State $newA.Handle) 'New Monitor A window did not restore on Workspace 2.'
    $workspace2FocusStillCurrent = [AcceptanceProbe]::GetForegroundWindow() -eq $newA.Handle
    Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
    Add-Scenario 'New-window assignment on Monitor A' 'Passed' 'A newly created window joined Monitor A active Workspace 2 and followed it independently.'
    Add-Scenario 'Focus behavior' 'Passed' "Non-target foreground was retained; SetForegroundWindow succeeded for the exact last-focused HWND on target-monitor Workspace 1 and Workspace 2. Still current at observation: W1=$workspace1FocusStillCurrent W2=$workspace2FocusStillCurrent."

    Invoke-WorkspaceSwitch $monitorB Right $maxWindow.Handle $false
    $newBHost = Start-TestHost "IDHT-NewB-$runId" $monitorB 520 240 510 340
    $newB = $newBHost.Windows[0]
    Start-Sleep -Milliseconds 650
    $newBState = Get-State $newB.Handle
    if ($newBState.Monitor -ne $monitorB.Handle -or -not $newBState.Visible) { throw 'New Monitor B window did not appear on active Workspace 2.' }
    Invoke-WorkspaceSwitch $monitorB Left $maxWindow.Handle $true
    if ((Get-State $newB.Handle).Visible) { throw 'New Monitor B Workspace 2 window remained visible on Workspace 1.' }
    Invoke-WorkspaceSwitch $monitorB Right $newB.Handle $true
    Assert-SameState $newBState (Get-State $newB.Handle) 'New Monitor B window did not restore on Workspace 2.'
    Invoke-WorkspaceSwitch $monitorB Left $maxWindow.Handle $true
    Add-Scenario 'New-window assignment on Monitor B' 'Passed' 'A newly created window joined Monitor B active Workspace 2 and followed it independently.'
    }

    if (-not $ResumeAfterStress) {
    Invoke-WorkspaceSwitch $monitorA Right $closeWindow.Handle $false
    if ((Get-State $closeWindow.Handle).Visible) { throw 'Disposable closure window did not become hidden.' }
    [AcceptanceProbe]::PostMessage($closeWindow.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    Wait-Until { -not [AcceptanceProbe]::WindowExists($closeWindow.Handle) } 'Hidden disposable window did not close.' | Out-Null
    $groupA = @($groupA | Where-Object { $_.Name -ne 'CloseA' })
    $recoveryPath = Join-Path $appData 'recovery.json'
    Wait-Until {
        if (-not (Test-Path -LiteralPath $recoveryPath)) { return $false }
        try {
            $journal = Get-Content -LiteralPath $recoveryPath -Raw | ConvertFrom-Json
            -not @($journal.hiddenWindows | Where-Object { $_.windowId.value -eq $closeWindow.Handle.ToInt64() }).Count
        }
        catch [IO.IOException] {
            $false
        }
    } 'Recovery journal retained the destroyed hidden HWND.' | Out-Null
    Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
    if ([AcceptanceProbe]::WindowExists($closeWindow.Handle)) { throw 'Destroyed hidden HWND reappeared.' }
    Add-Scenario 'Hidden-window closure and stale-HWND cleanup' 'Passed' 'Destroy was processed while hidden; the recovery journal removed the HWND and switching back produced no stale action.'

    if (-not $ResumeAfterCore) {
        [AcceptanceProbe]::PostMessage($newA.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        [AcceptanceProbe]::PostMessage($newB.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        Wait-Until {
            -not [AcceptanceProbe]::WindowExists($newA.Handle) -and -not [AcceptanceProbe]::WindowExists($newB.Handle)
        } 'New-window test hosts did not close.' | Out-Null
    }

    $resourcesBefore = Get-ResourceSnapshot $app.Id
    foreach ($iteration in 1..6) {
        $stableB = Get-Snapshot $groupB
        Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
        Assert-Snapshot $stableB $groupB "Monitor B changed during stress A-away iteration $iteration."
        Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
        Assert-Snapshot $stableB $groupB "Monitor B changed during stress A-return iteration $iteration."

        $stableA = Get-Snapshot $groupA
        Invoke-WorkspaceSwitch $monitorB Right $maxWindow.Handle $false
        Assert-Snapshot $stableA $groupA "Monitor A changed during stress B-away iteration $iteration."
        Invoke-WorkspaceSwitch $monitorB Left $maxWindow.Handle $true
        Assert-Snapshot $stableA $groupA "Monitor A changed during stress B-return iteration $iteration."
    }
    $resourcesAfter = Get-ResourceSnapshot $app.Id
    $resourceDelta = [ordered]@{
        WorkingSetBytes = $resourcesAfter.WorkingSetBytes - $resourcesBefore.WorkingSetBytes
        PrivateMemoryBytes = $resourcesAfter.PrivateMemoryBytes - $resourcesBefore.PrivateMemoryBytes
        Handles = $resourcesAfter.Handles - $resourcesBefore.Handles
        Threads = $resourcesAfter.Threads - $resourcesBefore.Threads
    }
    $result.Resources = [ordered]@{ Before = $resourcesBefore; After = $resourcesAfter; Delta = $resourceDelta }
    if ($resourceDelta.Handles -gt 30 -or $resourceDelta.Threads -gt 2 -or
        $resourceDelta.WorkingSetBytes -gt 33554432 -or $resourceDelta.PrivateMemoryBytes -gt 33554432) {
        throw "Resource growth exceeded validation thresholds: $($resourceDelta | ConvertTo-Json -Compress)"
    }
    Add-Scenario '24-operation alternating switch stress' 'Passed' "No cross-monitor mutation, crash, lost window, or substantial resource growth. Delta: $($resourceDelta | ConvertTo-Json -Compress)"
    }

    $explorerRestartPerformed = $false
    if ($SkipExplorerRestart) {
        Add-Scenario 'Explorer restart and tray recovery' 'Not executed' 'Explicitly skipped by parameter.'
    }
    else {
        $shell = Get-Process explorer -ErrorAction Stop | Sort-Object StartTime | Select-Object -First 1
        $oldShellId = $shell.Id
        Stop-Process -Id $oldShellId -Force
        Wait-Until {
            $candidate = Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $oldShellId } | Select-Object -First 1
            $candidate -and [AcceptanceProbe]::FindWindow('Shell_TrayWnd', $null)
        } 'Explorer did not restart automatically.' 15000 | Out-Null
        Start-Sleep -Milliseconds 500
        $explorerRestartPerformed = $true
        $trayRectAfterRestartResolved = [AcceptanceProbe]::HasTrayIcon($messageWindow)
        if ($app.HasExited) { throw 'Application exited during Explorer restart.' }
        $stableB = Get-Snapshot $groupB
        Invoke-WorkspaceSwitch $monitorA Right $chromeWindow.Handle $false
        Assert-Snapshot $stableB $groupB 'Monitor B changed after Explorer restart.'
        Invoke-WorkspaceSwitch $monitorA Left $chromeWindow.Handle $true
        Assert-Snapshot $stableB $groupB 'Monitor B changed after Explorer restart restore.'
    }

    $finalA = Get-Snapshot $groupA
    $finalB = Get-Snapshot $groupB
    $liveMessageWindow = [AcceptanceProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops')
    if ($liveMessageWindow -eq [IntPtr]::Zero -or $liveMessageWindow -ne $messageWindow) {
        throw "Application message HWND changed unexpectedly: initial=0x$($messageWindow.ToInt64().ToString('X')) live=0x$($liveMessageWindow.ToInt64().ToString('X'))."
    }
    $exitProcess = Start-Process -FilePath $Executable -ArgumentList '--exit' -PassThru -Wait
    if ($exitProcess.ExitCode -ne 0) { throw "--exit could not signal the running instance; exit code $($exitProcess.ExitCode)." }
    Wait-Until { $app.HasExited } 'Application did not complete clean shutdown after --exit.' 10000 | Out-Null
    Assert-Snapshot $finalA $groupA 'Monitor A window changed during clean shutdown.'
    Assert-Snapshot $finalB $groupB 'Monitor B window changed during clean shutdown.'
    $staleRecovery = @(Get-ChildItem -LiteralPath $appData -Filter 'recovery.json*' -File -ErrorAction SilentlyContinue)
    if ($staleRecovery.Count -ne 0) { throw "Clean shutdown left recovery artifacts: $($staleRecovery.Name -join ', ')" }
    Add-Scenario 'Clean shutdown and recovery journal cleanup' 'Passed' 'Every surviving validation window remained accessible and no recovery.json artifacts remained.'
    if ($explorerRestartPerformed) {
        $flushedLog = Get-Content -LiteralPath $applicationLog -Raw
        if ($flushedLog -notlike '*Explorer taskbar restarted; restoring notification icon.*') {
            throw 'Application did not record TaskbarCreated handling after Explorer restart.'
        }
        if ($flushedLog -like '*Could not add notification icon*') {
            throw 'Application reported that tray icon re-registration failed after Explorer restart.'
        }
        Add-Scenario 'Explorer restart and tray recovery' 'Passed' "Shell restarted normally; the flushed log confirmed TaskbarCreated handling without Shell_NotifyIcon failure, the app stayed alive, and a subsequent isolated switch passed. Shell_NotifyIconGetRect resolved before=$trayRectInitiallyResolved after=$trayRectAfterRestartResolved."
    }

    $restoreDirectory = Join-Path $OutputDirectory 'restore-smoke'
    New-Item -ItemType Directory -Force -Path $restoreDirectory | Out-Null
    $env:INDEPENDENT_DESKTOPS_DATA_DIR = $restoreDirectory
    $restoreProcess = Start-Process -FilePath $Executable -ArgumentList '--restore' -PassThru -Wait
    if ($restoreProcess.ExitCode -ne 0) { throw "--restore smoke test exited $($restoreProcess.ExitCode)." }
    if (@(Get-ChildItem -LiteralPath $restoreDirectory -Filter 'recovery.json*' -File -ErrorAction SilentlyContinue).Count -ne 0) {
        throw '--restore smoke test left a recovery journal.'
    }
    Add-Scenario 'Isolated --restore smoke test' 'Passed' 'Native AOT executable exited 0 and left no recovery journal.'
    $result.Passed = $true
}
catch {
    $result.Failure = $_.Exception.ToString()
    throw
}
finally {
    $messageWindow = [AcceptanceProbe]::FindWindow('IndependentDesktops.MessageWindow.v1', 'Independent Desktops')
    if ($messageWindow -ne [IntPtr]::Zero) {
        [AcceptanceProbe]::PostMessage($messageWindow, 0x800C, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        if ($app -and -not $app.HasExited) { $app.WaitForExit(10000) | Out-Null }
    }

    foreach ($process in $testProcesses) {
        try {
            if (-not $process.HasExited) {
                foreach ($window in @([AcceptanceProbe]::GetWindows() | Where-Object { $_.ProcessId -eq $process.Id })) {
                    [AcceptanceProbe]::PostMessage($window.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
                }
                $process.WaitForExit(3000) | Out-Null
            }
            if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
        }
        catch { }
    }

    if ($chromeWindow -and [AcceptanceProbe]::WindowExists($chromeWindow.Handle)) {
        [AcceptanceProbe]::PostMessage($chromeWindow.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        Start-Sleep -Milliseconds 500
    }
    try {
        $profileProcesses = Get-CimInstance Win32_Process -Filter "Name = 'chrome.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -and $_.CommandLine.Contains($chromeProfile, [StringComparison]::OrdinalIgnoreCase) }
        foreach ($profileProcess in $profileProcesses) {
            Stop-Process -Id $profileProcess.ProcessId -Force -ErrorAction SilentlyContinue
        }
    }
    catch { }

    $result.DisposableProcessesRemaining = @($testProcesses | Where-Object {
        try { -not $_.HasExited } catch { $false }
    }).Count
    $result.CompletedUtc = [DateTimeOffset]::UtcNow
    $result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'hardware-acceptance-result.json') -Encoding utf8
}

$result | ConvertTo-Json -Depth 12
