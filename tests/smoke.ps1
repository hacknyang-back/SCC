<#
  배포 ZIP 시험: 새 폴더에 풀어 실제로 켜고, 명령줄로 주요 화면을 연 뒤 끈다.
  시험용 프로필(SCC_PROFILE)을 쓰므로 쓰는 중인 SCC 와 설정을 건드리지 않는다.
  사용: pwsh -File tests\smoke.ps1 -Zip <ZIP 경로> [-Sums <SHA256SUMS.txt 경로>]
#>
param([Parameter(Mandatory)][string]$Zip, [string]$Sums)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class SmokeWin {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r);
  public static void QueryEndSession(int pid) {
    var all = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid) all.Add(h); return true; }, IntPtr.Zero);
    foreach (var h in all) { IntPtr r; SendMessageTimeout(h, 0x11, IntPtr.Zero, new IntPtr(unchecked((int)0x80000000)), 2, 5000, out r); }
  }
  public static string[] Titles(int pid) {
    var r = new List<string>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { var s = new StringBuilder(256); GetWindowText(h, s, 256); if (s.Length > 0) r.Add(s.ToString()); } return true; }, IntPtr.Zero);
    return r.ToArray();
  }
}
'@
function Wait-For([string]$what, [scriptblock]$cond, [int]$seconds = 30) {
    for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $cond) { Write-Host "  OK  $what"; return }; Start-Sleep -Milliseconds 200 }
    if (Test-Path $log) { Get-Content $log -Encoding UTF8 | Write-Host }
    throw "실패: $what"
}

$Zip = (Resolve-Path $Zip).Path
$name = Split-Path $Zip -Leaf
if ($name -notmatch '^HackNyang\.SCC-(.+)-win-x64\.zip$') { throw "ZIP 이름이 다릅니다: $name" }
$version = $Matches[1]
$work = Join-Path ([IO.Path]::GetTempPath()) ('scc-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$env:SCC_PROFILE = 'Smoke'
$data = Join-Path $env:LOCALAPPDATA 'HackNyang\SCC-Smoke'
$log = Join-Path $data 'logs\scc.log'
if (Test-Path $data) { Remove-Item -Recurse -Force $data }

Expand-Archive $Zip $work
$exe = Join-Path $work 'HackNyang.SCC.exe'
foreach ($f in 'HackNyang.SCC.exe', 'README.md', 'CHANGELOG.md') { if (-not (Test-Path (Join-Path $work $f))) { throw "ZIP 에 $f 가 없습니다." } }
if ($Sums) {
    foreach ($line in Get-Content $Sums) {
        if (-not $line.Trim()) { continue }
        $hash, $file = $line -split '  ', 2
        $path = if ($file -eq $name) { $Zip } else { Join-Path $work $file }
        if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $hash) { throw "SHA-256 이 다릅니다: $file" }
        Write-Host "  OK  SHA-256 $file"
    }
}
$pv = (Get-Item $exe).VersionInfo.ProductVersion
if ($pv -ne $version) { throw "EXE 제품 버전 $pv 이 ZIP 이름의 $version 과 다릅니다." }
Write-Host "  OK  제품 버전 $pv"

$app = Start-Process $exe -PassThru
try {
    Wait-For '첫 실행: 안내 창' { [SmokeWin]::Titles($app.Id) -contains 'HackNyang SCC' }
    Wait-For '설정 파일 생성' { Test-Path (Join-Path $data 'settings.json') }
    Start-Process $exe '--settings' -Wait
    Wait-For '설정 창' { [SmokeWin]::Titles($app.Id) -match '^설정' }
    Start-Process $exe '--sessions' -Wait
    Wait-For '강의 세션 관리 창' { [SmokeWin]::Titles($app.Id) -match '^강의 세션 관리' }
    Start-Process $exe '--freeze' -Wait
    Wait-For '정지 판서 화면' { (Get-Content $log -Encoding UTF8) -match '정지 화면 표시' }
    Start-Process $exe '--finish' -Wait
    Start-Sleep -Seconds 1
    Start-Process $exe '--live' -Wait
    Wait-For '실시간 판서 도구 모음' { [SmokeWin]::Titles($app.Id) -contains 'SCC Live Toolbar' }
    Start-Process $exe '--live' -Wait
    Wait-For '실시간 판서 끝' { [SmokeWin]::Titles($app.Id) -notcontains 'SCC Live Toolbar' }
    Start-Process $exe '--exit' -Wait
    Wait-For '종료' { $app.HasExited }
}
finally { if (-not $app.HasExited) { $app.Kill() } }

# Windows 로그오프: 강의 세션을 켠 채 꺼도 세션이 저장되고 앱이 끝나야 한다.
$projects = Join-Path $work 'projects'
$settings = Get-Content (Join-Path $data 'settings.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$settings.general.firstRunDone = $true
$settings.session.startOnLaunch = $true
$settings.session.projectsFolder = $projects
[IO.File]::WriteAllText((Join-Path $data 'settings.json'), ($settings | ConvertTo-Json -Depth 20))
$app = Start-Process $exe -PassThru
try {
    Wait-For '켤 때 강의 세션 자동 시작' { Get-ChildItem $projects -Recurse -Filter project.json -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 1
    [SmokeWin]::QueryEndSession($app.Id)
    Wait-For '로그오프 알림에 앱 종료' { $app.HasExited }
}
finally { if (-not $app.HasExited) { $app.Kill() } }
$doc = Get-Content (Get-ChildItem $projects -Recurse -Filter project.json).FullName -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $doc.endedAt) { throw '로그오프할 때 강의 세션이 끝난 것으로 저장되지 않았습니다.' }
Write-Host '  OK  로그오프할 때 강의 세션 저장'

$errors = @(Get-Content $log -Encoding UTF8) -match '\[ERROR\]'
if ($errors) { $errors | Write-Host; throw '로그에 오류가 있습니다.' }
Write-Host '  OK  로그에 오류 없음'
Remove-Item -Recurse -Force $work, $data
Write-Host "배포 ZIP 시험 통과: $name"
