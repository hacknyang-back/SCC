# 격리 Windows에서 이번에 시작한 SCC PID의 창과 자원 수만 기록한다.
param([Parameter(Mandatory)][string[]]$Exe, [string]$Out = 'footprint.csv')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'isolated GitHub runner required' }
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class OwnWindows {
    private delegate bool EachWindow(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr p, int kind);
    public static int Count(int pid, bool close) {
        int count = 0;
        EnumWindows((h,l) => {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var s = new StringBuilder(256);
            if (GetWindowText(h,s,256) == 0) return true;
            count++;
            if (close && (s.ToString().StartsWith("설정") || s.ToString().StartsWith("강의 세션 관리")))
                PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return count;
    }
}
'@
function Wait-SccState([scriptblock]$Ready) {
    for ($i=0; $i -lt 200; $i++) { if (& $Ready) {return}; Start-Sleep -Milliseconds 100 }
    throw 'SCC state timeout'
}
function Write-SccSample($app, $stage, $round, $label, $path) {
    $app.Refresh()
    if ($app.HasExited) { throw 'unexpected exit' }
    $cpu = $app.TotalProcessorTime.TotalMilliseconds
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds 4
    $app.Refresh()
    $delta = ($app.TotalProcessorTime.TotalMilliseconds - $cpu) / $timer.ElapsedMilliseconds * 100
    $tcp = @(Get-NetTCPConnection | Where-Object OwningProcess -eq $app.Id).Count
    $udp = @(Get-NetUDPEndpoint | Where-Object OwningProcess -eq $app.Id).Count
    [pscustomobject]@{
        label=$label; round=$round; stage=$stage; cpu=$delta; private=$app.PrivateMemorySize64
        working=$app.WorkingSet64; handles=$app.HandleCount; threads=$app.Threads.Count
        gdi=[OwnWindows]::GetGuiResources($app.Handle,0); user=[OwnWindows]::GetGuiResources($app.Handle,1)
        visible=[OwnWindows]::Count($app.Id,$false); tcp=$tcp; udp=$udp
        exe=(Get-Item $path).Length; zip=(Get-ChildItem (Split-Path $path) -Filter '*.zip').Length
    } | Export-Csv -Path $Out -NoTypeInformation -Append
}
foreach ($round in 1..3) {
    foreach ($entry in $Exe) {
        $label,$path = $entry -split '=',2
        $env:SCC_PROFILE = 'Audit' + [guid]::NewGuid().ToString('N').Substring(0,8)
        $folder = Join-Path $env:LOCALAPPDATA ("HackNyang/SCC-" + $env:SCC_PROFILE)
        New-Item -ItemType Directory -Path $folder | Out-Null
        @{schemaVersion=1;general=@{firstRunDone=$true};session=@{projectsFolder="$folder/projects"};save=@{folder="$folder/png"}} | ConvertTo-Json -Depth 4 | Set-Content "$folder/settings.json" -Encoding utf8NoBOM
        $app = Start-Process $path -PassThru
        try {
            Wait-SccState { (Test-Path "$folder/logs/scc.log") -and ((Get-Content "$folder/logs/scc.log") -match '\] 시작 ') }
            Start-Sleep -Seconds 6
            Write-SccSample $app tray $round $label $path
            Start-Process $path '--settings' -Wait
            Start-Process $path '--sessions' -Wait
            Wait-SccState { [OwnWindows]::Count($app.Id,$false) -ge 2 }
            Start-Process $path '--freeze' -Wait
            Wait-SccState { (Get-Content "$folder/logs/scc.log") -match '정지 화면 표시' }
            Write-SccSample $app opened $round $label $path
            Start-Process $path '--finish' -Wait
            Start-Sleep -Seconds 1
            [void][OwnWindows]::Count($app.Id,$true)
            Wait-SccState { [OwnWindows]::Count($app.Id,$false) -eq 0 }
            Start-Sleep -Seconds 10
            Write-SccSample $app returned $round $label $path
            Start-Process $path '--exit' -Wait
            Wait-SccState { $app.HasExited }
            if ((Get-Content "$folder/logs/scc.log") -match '\[ERROR\]') { throw 'application error' }
        }
        finally { if (!$app.HasExited) { $app.Kill() }; $app.Dispose() }
    }
    $Exe = $Exe[1],$Exe[2],$Exe[0]
}
