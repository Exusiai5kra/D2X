<#
.SYNOPSIS
    Reproducible RAM measurement script for D2X across the 5 canonical scenarios
    plus optional Checks-build `--smoke --perf-check`.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AppDir,
    [string]$ChecksDir = '',
    [string]$Dotnet = 'dotnet',
    [string]$Label = 'baseline',
    [string]$OutReport = '',
    [switch]$KeepStage
)

$ErrorActionPreference = 'Stop'
$resolvedApp = (Resolve-Path -LiteralPath $AppDir).Path
if (!(Test-Path -LiteralPath (Join-Path $resolvedApp 'D2X.exe'))) {
    throw "D2X.exe not found in $resolvedApp"
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class D2XMeasureNative {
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
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, out PROCESS_BASIC_INFORMATION pbi, int len, out int ret);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);

    public static int GetParentPid(Process p) {
        try {
            PROCESS_BASIC_INFORMATION pbi;
            int ret;
            if (NtQueryInformationProcess(p.Handle, 0, out pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out ret) == 0)
                return pbi.InheritedFromUniqueProcessId.ToInt32();
        } catch { }
        return -1;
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

    public static IntPtr FindMainWindow(int pid, string exactTitle) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) => {
            int p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, 256);
            if (sb.ToString() == exactTitle) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindWindowInPids(int[] pids, string exactTitle) {
        var set = new HashSet<int>(pids);
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) => {
            int p;
            GetWindowThreadProcessId(h, out p);
            if (!set.Contains(p)) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, 256);
            if (sb.ToString() == exactTitle) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@

function Get-TreeProcesses {
    param([int]$RootPid, [string]$StageDir)
    $all = @(Get-Process | Where-Object { $_.ProcessName -in @('D2X', 'D2X.UI') })
    $parentMap = @{}
    $cmdMap = @{}
    $pathMap = @{}
    foreach ($proc in $all) {
        try {
            $parentMap[$proc.Id] = [D2XMeasureNative]::GetParentPid($proc)
            $cmdMap[$proc.Id] = [D2XMeasureNative]::GetCommandLine($proc)
            $pathMap[$proc.Id] = try { $proc.MainModule.FileName } catch { '' }
        } catch { }
    }
    $owned = [System.Collections.Generic.HashSet[int]]::new()
    if ($RootPid -gt 0 -and $all.Id -contains $RootPid) {
        [void]$owned.Add($RootPid)
    }
    $changed = $true
    while ($changed) {
        $changed = $false
        foreach ($proc in $all) {
            if ($owned.Contains($proc.Id)) { continue }
            $ppid = $parentMap[$proc.Id]
            $exePath = $pathMap[$proc.Id]
            if (($ppid -and $owned.Contains($ppid)) -or ($exePath -and $exePath.StartsWith($StageDir, [StringComparison]::OrdinalIgnoreCase))) {
                [void]$owned.Add($proc.Id)
                $changed = $true
            }
        }
    }
    $rows = @()
    foreach ($proc in $all | Where-Object { $owned.Contains($_.Id) } | Sort-Object Id) {
        $proc.Refresh()
        $cmd = $cmdMap[$proc.Id]
        $role = if ($proc.ProcessName -eq 'D2X.UI') { 'D2X.UI' }
                elseif ($cmd -match '--gamebar-monitor') { 'gamebar-monitor' }
                elseif ($cmd -match '--filter-guard') { 'filter-guard' }
                elseif ($cmd -match '--gallery') { 'gallery' }
                else { 'daemon/main' }
        $rows += [PSCustomObject]@{
            Id          = $proc.Id
            Name        = $proc.ProcessName
            Role        = $role
            PrivateBytes = [int64]$proc.PrivateMemorySize64
            WorkingSet   = [int64]$proc.WorkingSet64
            PrivateMiB  = [math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
            WorkingMiB  = [math]::Round($proc.WorkingSet64 / 1MB, 2)
            Handles     = [int]$proc.HandleCount
            Threads     = [int]$proc.Threads.Count
            CommandLine = $cmd
        }
    }
    return $rows
}

function Sample-Scenario {
    param([string]$Scenario, [int]$RootPid, [string]$StageDir, [string]$WindowTitle = 'D2X', [string]$Notes = '')
    $rows = @(Get-TreeProcesses -RootPid $RootPid -StageDir $StageDir)
    $pids = @($rows | ForEach-Object { $_.Id })
    $hwnd = if ($pids.Count -gt 0) { [D2XMeasureNative]::FindWindowInPids($pids, $WindowTitle) } else { [IntPtr]::Zero }
    $visible = $false
    $iconic = $false
    $sizeStr = '-'
    if ($hwnd -ne [IntPtr]::Zero) {
        $visible = [D2XMeasureNative]::IsWindowVisible($hwnd)
        $iconic = [D2XMeasureNative]::IsIconic($hwnd)
        $rect = New-Object D2XMeasureNative+RECT
        if ([D2XMeasureNative]::GetWindowRect($hwnd, [ref]$rect)) {
            $sizeStr = "$($rect.Right - $rect.Left)x$($rect.Bottom - $rect.Top)"
        }
    }
    $privSum = ($rows | Measure-Object -Property PrivateBytes -Sum).Sum
    $wsSum = ($rows | Measure-Object -Property WorkingSet -Sum).Sum
    $handleSum = ($rows | Measure-Object -Property Handles -Sum).Sum
    $threadSum = ($rows | Measure-Object -Property Threads -Sum).Sum
    return [PSCustomObject]@{
        Scenario      = $Scenario
        ProcessCount  = $rows.Count
        PrivateMiB    = [math]::Round($privSum / 1MB, 2)
        WorkingMiB    = [math]::Round($wsSum / 1MB, 2)
        Handles       = $handleSum
        Threads       = $threadSum
        WindowVisible = $visible
        WindowMinimized = $iconic
        WindowSize    = $sizeStr
        Breakdown     = ($rows | ForEach-Object { "$($_.Role)[$($_.Id)]: $($_.PrivateMiB) MiB priv / $($_.WorkingMiB) MiB ws / $($_.Handles) h / $($_.Threads) t" }) -join '; '
        Notes         = $Notes
        RawProcesses  = $rows
    }
}

function Invoke-UiaButton {
    param([IntPtr]$Hwnd, [string]$AutomationIdOrName)
    if ($Hwnd -eq [IntPtr]::Zero) { return $false }
    try {
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($Hwnd)
        if ($null -eq $root) { return $false }
        $cond = New-Object System.Windows.Automation.OrCondition(
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationIdOrName)),
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $AutomationIdOrName))
        )
        $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if ($null -eq $el) { return $false }
        $pattern = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $pattern.Invoke()
        return $true
    } catch {
        return $false
    }
}

function Stop-StageProcesses {
    param([int]$RootPid, [string]$StageDir)
    $rows = @(Get-TreeProcesses -RootPid $RootPid -StageDir $StageDir)
    foreach ($r in $rows) {
        Stop-Process -Id $r.Id -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Milliseconds 400
}

$rootWork = Join-Path (Split-Path $PSScriptRoot -Parent) 'work'
New-Item -ItemType Directory -Path $rootWork -Force | Out-Null
$stage = Join-Path $rootWork ("ram-stage-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null

$results = [System.Collections.Generic.List[object]]::new()
$perfLines = @()
$perfNotes = ''

try {
    Copy-Item "$resolvedApp\*" -Destination $stage -Recurse
    New-Item -ItemType File -Path "$stage\portable.flag" -Force | Out-Null
    $exe = Join-Path $stage 'D2X.exe'

    # --- Scenarios 1, 2, 3, 5 ---
    $p = Start-Process -FilePath $exe -WorkingDirectory $stage -ArgumentList '--tray' -PassThru
    Start-Sleep -Seconds 5
    $rowsInit = @(Get-TreeProcesses -RootPid $p.Id -StageDir $stage)
    $pidsInit = @($rowsInit | ForEach-Object { $_.Id })
    $hwnd = if ($pidsInit.Count -gt 0) { [D2XMeasureNative]::FindWindowInPids($pidsInit, 'D2X') } else { [IntPtr]::Zero }
    $s1Visible5 = ($hwnd -ne [IntPtr]::Zero) -and [D2XMeasureNative]::IsWindowVisible($hwnd)
    $s1Note5 = if ($s1Visible5) { 'HasTray=false fallback opened Quick panel via D2X.UI.exe (sandbox blocks Shell_NotifyIcon)' } else { 'Tray hidden (HasTray=true, daemon-only)' }
    $results.Add((Sample-Scenario -Scenario '1a_tray_cold_5s' -RootPid $p.Id -StageDir $stage -Notes $s1Note5))

    Start-Sleep -Seconds 10
    $results.Add((Sample-Scenario -Scenario '1b_tray_cold_15s' -RootPid $p.Id -StageDir $stage -Notes $s1Note5))

    # Scenario 2: Compact panel open & idle
    $rowsNow = @(Get-TreeProcesses -RootPid $p.Id -StageDir $stage)
    $pidsNow = @($rowsNow | ForEach-Object { $_.Id })
    $hwndNow = [D2XMeasureNative]::FindWindowInPids($pidsNow, 'D2X')
    if ($hwndNow -ne [IntPtr]::Zero -and -not [D2XMeasureNative]::IsWindowVisible($hwndNow)) {
        [void][D2XMeasureNative]::PostMessage($hwndNow, 0x8041, [IntPtr]1, [IntPtr]0x202)
        Start-Sleep -Seconds 5
    } elseif ($hwndNow -eq [IntPtr]::Zero) {
        # Two-process daemon: launch UI via tray click or fresh non-tray launch if needed
        Stop-StageProcesses -RootPid $p.Id -StageDir $stage
        $p = Start-Process -FilePath $exe -WorkingDirectory $stage -PassThru
        Start-Sleep -Seconds 5
    } else {
        # Already visible at Compact (426x530) due to HasTray=false fallback
        Start-Sleep -Seconds 2
    }
    $results.Add((Sample-Scenario -Scenario '2_compact_open_idle' -RootPid $p.Id -StageDir $stage -Notes 'Compact panel open & idle'))

    # Scenario 3: Full panel open (Overview + Settings)
    $rowsNow = @(Get-TreeProcesses -RootPid $p.Id -StageDir $stage)
    $pidsNow = @($rowsNow | ForEach-Object { $_.Id })
    $hwndNow = [D2XMeasureNative]::FindWindowInPids($pidsNow, 'D2X')
    $uiaFullOk = Invoke-UiaButton -Hwnd $hwndNow -AutomationIdOrName 'Full'
    if (-not $uiaFullOk) {
        # When HasTray=false, WM_CLOSE on Compact calls HideQuick() -> ShowFull()
        [void][D2XMeasureNative]::PostMessage($hwndNow, 0x0010, [IntPtr]0, [IntPtr]0)
        $s3Note = 'UIA blocked in sandbox; transitioned Compact->Full via WM_CLOSE (HideQuick HasTray=false -> ShowFull)'
    } else {
        $s3Note = 'Transitioned Compact->Full via UIA Invoke(Full)'
    }
    Start-Sleep -Seconds 4
    $results.Add((Sample-Scenario -Scenario '3a_full_overview' -RootPid $p.Id -StageDir $stage -Notes $s3Note))

    $uiaPrefsOk = Invoke-UiaButton -Hwnd $hwndNow -AutomationIdOrName 'Preferences'
    if ($uiaPrefsOk) {
        Start-Sleep -Seconds 3
        $results.Add((Sample-Scenario -Scenario '3b_full_settings' -RootPid $p.Id -StageDir $stage -Notes 'Settings opened via UIA Invoke(Preferences)'))
    } else {
        $results.Add((Sample-Scenario -Scenario '3b_full_settings_skipped' -RootPid $p.Id -StageDir $stage -Notes 'UIA Preferences invoke unavailable under sandbox; Full Overview state retained'))
    }

    # Scenario 5: Return to tray idle (10s post-close)
    $uiaCloseOk = Invoke-UiaButton -Hwnd $hwndNow -AutomationIdOrName 'ClosePanel'
    if (-not $uiaCloseOk) {
        [void][D2XMeasureNative]::PostMessage($hwndNow, 0x0010, [IntPtr]0, [IntPtr]0)
        $s5Note = 'Closed Full panel via WM_CLOSE (HasTray=false minimizes instead of hiding)'
    } else {
        $s5Note = 'Closed Full panel via UIA Invoke(ClosePanel)'
    }
    Start-Sleep -Seconds 10
    $results.Add((Sample-Scenario -Scenario '5_return_to_tray_10s' -RootPid $p.Id -StageDir $stage -Notes $s5Note))

    Stop-StageProcesses -RootPid $p.Id -StageDir $stage

    # Scenario 4: --gallery open & browsing
    $pg = Start-Process -FilePath $exe -WorkingDirectory $stage -ArgumentList '--gallery' -PassThru
    Start-Sleep -Seconds 5
    $gRows = @(Get-TreeProcesses -RootPid $pg.Id -StageDir $stage)
    $gPids = @($gRows | ForEach-Object { $_.Id })
    $ghwnd = if ($gPids.Count -gt 0) { [D2XMeasureNative]::FindWindowInPids($gPids, 'D2X   /   Gallery') } else { [IntPtr]::Zero }
    $uiaBrowse = $false
    if ($ghwnd -ne [IntPtr]::Zero) {
        $uiaBrowse = Invoke-UiaButton -Hwnd $ghwnd -AutomationIdOrName '输出与方案'
        if ($uiaBrowse) { Start-Sleep -Seconds 2 }
    }
    $gNote = if ($uiaBrowse) { 'Gallery opened & browsed via UIA' } else { 'Gallery opened idle (UIA category browse unavailable under sandbox)' }
    $results.Add((Sample-Scenario -Scenario '4_gallery_open' -RootPid $pg.Id -StageDir $stage -WindowTitle 'D2X   /   Gallery' -Notes $gNote))
    Stop-StageProcesses -RootPid $pg.Id -StageDir $stage

    # Optional Checks --smoke --perf-check
    if ($ChecksDir) {
        $resolvedChecks = (Resolve-Path -LiteralPath $ChecksDir).Path
        $checksStage = Join-Path $stage 'checks-stage'
        New-Item -ItemType Directory -Path $checksStage -Force | Out-Null
        Copy-Item "$resolvedChecks\*" -Destination $checksStage -Recurse
        New-Item -ItemType File -Path "$checksStage\portable.flag" -Force | Out-Null
        $checksExe = if (Test-Path "$checksStage\D2X.UI.exe") { Join-Path $checksStage 'D2X.UI.exe' } else { Join-Path $checksStage 'D2X.exe' }
        $pc = Start-Process -FilePath $checksExe -WorkingDirectory $checksStage -ArgumentList '--smoke --perf-check' -PassThru
        [void]$pc.WaitForExit(180000)
        if ($pc.ExitCode -ne 0 -and (Test-Path "$checksStage\smoke-error.txt")) {
            $errText = Get-Content "$checksStage\smoke-error.txt" -Raw
            if ($errText -match 'SetShownInSwitchers') {
                Remove-Item "$checksStage\smoke-error.txt", "$checksStage\performance.tsv" -ErrorAction SilentlyContinue
                $pc2 = Start-Process -FilePath $checksExe -WorkingDirectory $checksStage -ArgumentList '--smoke --perf-check --morph-probe' -PassThru
                [void]$pc2.WaitForExit(180000)
                $perfNotes = 'Used --morph-probe fallback because AppWindow.IsShownInSwitchers throws E_NOTIMPL under sandbox'
            }
        }
        if (Test-Path "$checksStage\performance.tsv") {
            $perfLines = Get-Content "$checksStage\performance.tsv" -Encoding UTF8
        }
    }

    Write-Host "=== D2X RAM Measurement ($Label) ==="
    $results | Select-Object Scenario, ProcessCount, PrivateMiB, WorkingMiB, Handles, Threads, WindowVisible, WindowMinimized, WindowSize, Notes | Format-Table -AutoSize
    Write-Host "=== Per-Process Breakdown ==="
    foreach ($r in $results) {
        Write-Host "$($r.Scenario): $($r.Breakdown)"
    }
    if ($perfLines.Count -gt 0) {
        Write-Host "=== Checks --smoke --perf-check ($perfNotes) ==="
        $perfLines | ForEach-Object { Write-Host $_ }
    }

    if ($OutReport) {
        $outParent = Split-Path $OutReport -Parent
        if ($outParent) { New-Item -ItemType Directory -Path $outParent -Force | Out-Null }
        $sb = [System.Text.StringBuilder]::new()
        [void]$sb.AppendLine("# D2X RAM Measurement ($Label)")
        [void]$sb.AppendLine("Timestamp: $(Get-Date -Format o)")
        [void]$sb.AppendLine("AppDir: $resolvedApp")
        [void]$sb.AppendLine("")
        [void]$sb.AppendLine("| Scenario | Procs | Private (MiB) | Working Set (MiB) | Handles | Threads | Visible | Min | Size | Breakdown | Notes |")
        [void]$sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | --- | --- | --- | --- | --- |")
        foreach ($r in $results) {
            [void]$sb.AppendLine("| $($r.Scenario) | $($r.ProcessCount) | $($r.PrivateMiB) | $($r.WorkingMiB) | $($r.Handles) | $($r.Threads) | $($r.WindowVisible) | $($r.WindowMinimized) | $($r.WindowSize) | $($r.Breakdown) | $($r.Notes) |")
        }
        if ($perfLines.Count -gt 0) {
            [void]$sb.AppendLine("")
            [void]$sb.AppendLine("## Checks ``--smoke --perf-check``")
            if ($perfNotes) { [void]$sb.AppendLine("Note: $perfNotes") }
            [void]$sb.AppendLine('```tsv')
            foreach ($line in $perfLines) { [void]$sb.AppendLine($line) }
            [void]$sb.AppendLine('```')
        }
        Set-Content -LiteralPath $OutReport -Value $sb.ToString() -Encoding UTF8
        Write-Host "Report written to $OutReport"
    }
} finally {
    Get-Process | Where-Object {
        $_.ProcessName -in @('D2X', 'D2X.UI') -and
        ($(try { $_.MainModule.FileName } catch { '' })).StartsWith($stage, [StringComparison]::OrdinalIgnoreCase)
    } | Stop-Process -Force -ErrorAction SilentlyContinue
    if (!$KeepStage -and (Test-Path -LiteralPath $stage)) {
        Start-Sleep -Milliseconds 300
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
