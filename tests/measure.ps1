<#
  실제로 켜서 재기: 시작 시간, 쉴 때 CPU 와 메모리, 멈춘 화면이 뜰 때까지, EXE 크기.
  화면을 멈추므로 쓰는 중인 PC 에서 돌리지 않는다. GitHub 의 Windows 에서 돈다(.github/workflows/measure.yml).
  두 버전을 견줄 때는 번갈아 켜서, 그 PC 가 그때 바빴던 탓이 한쪽에만 몰리지 않게 한다.
  사용: pwsh -File tests\measure.ps1 -Exe '0.1.3=C:\a\HackNyang.SCC.exe','새것=C:\b\HackNyang.SCC.exe' [-Rounds 9] [-Out 결과.json]
#>
param([Parameter(Mandatory)][string[]]$Exe, [int]$Rounds = 9, [string]$Out)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw '화면을 멈추는 재기입니다. 쓰는 중인 PC 가 아니라 GitHub 의 Windows 에서 돌리세요.' }
$env:SCC_PROFILE = 'Measure'
$data = Join-Path $env:LOCALAPPDATA 'HackNyang\SCC-Measure'
$log = Join-Path $data 'logs\scc.log'
$pictures = Join-Path ([IO.Path]::GetTempPath()) 'scc-measure'
$names = [ordered]@{
    handles = '핸들'; threads = '스레드'; gdi = 'GDI'; user = 'USER'; writes = '유휴 기록 바이트'
    start = '켜서 쓸 수 있을 때까지 (ms)'; idleCpu = '쉴 때 CPU (한 코어의 %)'; idlePrivate = '쉴 때 확보한 메모리 (MB)'; idleWorking = '쉴 때 실제로 쓰는 메모리 (MB)'
    firstFreeze = '첫 멈춘 화면 (ms)'; freeze = '그다음 멈춘 화면 (ms)'; afterPrivate = '여섯 번 멈춘 뒤 확보한 메모리 (MB)'; size = 'EXE 크기 (MB)'
}
function Read-Log { if (Test-Path $log) { @(Get-Content $log -Encoding UTF8) } else { @() } }
function Wait-Until([string]$what, [scriptblock]$cond) {
    for ($i = 0; $i -lt 300; $i++) { if (& $cond) { return }; Start-Sleep -Milliseconds 100 }
    Read-Log | Write-Host; throw "시간 초과: $what"
}
function Get-Median($v) { $s = @($v | Sort-Object); $n = $s.Count; ($s[[math]::Floor(($n - 1) / 2)] + $s[[math]::Floor($n / 2)]) / 2 }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SccMeasure {
    [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr p, int kind);
    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr p, [Out] ulong[] data);
    public static long Writes(IntPtr p) { var data = new ulong[6]; if (!GetProcessIoCounters(p, data)) throw new InvalidOperationException(); return (long)data[4]; }
}
'@
$targets = @(foreach ($e in $Exe) { $label, $path = $e -split '=', 2; [pscustomobject]@{ Label = $label; Path = (Resolve-Path $path).Path; Runs = [Collections.Generic.List[object]]::new() } })
foreach ($round in 0..$Rounds) {   # 0 번째는 파일이 아직 메모리에 없을 때라 버린다
    $order = if ($round % 2) { $targets } else { $targets[($targets.Count - 1)..0] }
    foreach ($t in $order) {
        if (Test-Path $data) { Remove-Item -Recurse -Force $data }
        New-Item -ItemType Directory -Force $data | Out-Null
        @{ schemaVersion = 1; general = @{ firstRunDone = $true }; save = @{ folder = $pictures } } | ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8NoBOM
        $app = Start-Process $t.Path -PassThru
        try {
            Wait-Until '켜기' { (Read-Log) -match '\] 시작 ' }
            $ready = [datetime]::ParseExact(((Read-Log) -match '\] 시작 ')[0].Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', $null)
            $r = [ordered]@{ start = ($ready - $app.StartTime).TotalMilliseconds }
            Start-Sleep -Seconds 6
            $app.Refresh(); $cpu = $app.TotalProcessorTime.TotalMilliseconds; $w = [Diagnostics.Stopwatch]::StartNew()
            $writes = [SccMeasure]::Writes($app.Handle)
            Start-Sleep -Seconds 10
            $app.Refresh(); $r.idleCpu = ($app.TotalProcessorTime.TotalMilliseconds - $cpu) / $w.ElapsedMilliseconds * 100
            $r.writes = [SccMeasure]::Writes($app.Handle) - $writes
            $r.handles = $app.HandleCount
            $r.threads = $app.Threads.Count
            $r.gdi = [SccMeasure]::GetGuiResources($app.Handle, 0)
            $r.user = [SccMeasure]::GetGuiResources($app.Handle, 1)
            $r.idlePrivate = $app.PrivateMemorySize64 / 1MB; $r.idleWorking = $app.WorkingSet64 / 1MB
            $shown = @(foreach ($i in 1..6) {
                Start-Process $t.Path '--freeze' -Wait
                Wait-Until "멈춘 화면 $i" { @((Read-Log) -match '정지 화면 표시').Count -ge $i }
                Start-Sleep -Milliseconds 400
                Start-Process $t.Path '--finish' -Wait
                Start-Sleep -Milliseconds 300
                if (@((Read-Log) -match '정지 화면 표시')[$i - 1] -match '표시 (\d+)ms') { [double]$Matches[1] }
            })
            $r.firstFreeze = $shown[0]; $r.freeze = Get-Median $shown[1..5]
            Start-Sleep -Seconds 4
            $app.Refresh(); $r.afterPrivate = $app.PrivateMemorySize64 / 1MB
            $r.size = (Get-Item $t.Path).Length / 1MB
            Start-Process $t.Path '--exit' -Wait
            Wait-Until '끄기' { $app.HasExited }
            if ($round) { $t.Runs.Add($r) }
        }
        finally { if (-not $app.HasExited) { $app.Kill() } }
        if ((Read-Log) -match '\[ERROR\]') { Read-Log | Write-Host; throw '로그에 오류가 있습니다.' }
    }
}
$result = [ordered]@{ date = (Get-Date -Format 'yyyy-MM-dd'); where = 'GitHub windows-latest'; cpus = [Environment]::ProcessorCount; rounds = $Rounds; targets = @(foreach ($t in $targets) {
    $m = [ordered]@{}
    foreach ($k in $names.Keys) {
        $v = @($t.Runs | ForEach-Object { $_.$k }); $range = $v | Measure-Object -Minimum -Maximum
        $sorted = @($v | Sort-Object)
        $m[$k] = [ordered]@{ p95 = $sorted[[math]::Ceiling(.95 * $sorted.Count) - 1]; median = [math]::Round((Get-Median $v), 2); min = [math]::Round($range.Minimum, 2); max = [math]::Round($range.Maximum, 2) }
    }
    [ordered]@{ label = $t.Label; metrics = $m; raw = $t.Runs }
}) }
if ($Out) { $result | ConvertTo-Json -Depth 6 | Set-Content $Out -Encoding utf8NoBOM }
$table = @("| 무엇 | $(($targets.Label) -join ' | ') |", "|---$('|---' * $targets.Count)|")
foreach ($k in $names.Keys) {
    $cells = foreach ($x in $result.targets) { $y = $x.metrics[$k]; "$($y.median) ($($y.min)~$($y.max))" }
    $table += "| $($names[$k]) | $($cells -join ' | ') |"
}
$table | Write-Host
if ($env:GITHUB_STEP_SUMMARY) { $table | Add-Content $env:GITHUB_STEP_SUMMARY }
Remove-Item -Recurse -Force $data
