<#
  새 버전으로 바꾸기 시험: 공개된 이전 버전으로 설정을 바꾸고 강의를 기록한 뒤, 새 EXE 로 그 설정과 강의를 연다.
  진짜 키보드 Esc 로 원래 화면에 돌아오는지, 새 버전이 만든 강의를 이전 버전이 다시 여는지, 망가진 파일이 있어도 켜지는지도 본다.
  화면을 멈추고 마우스를 움직이므로 GitHub 의 Windows 에서만 돌린다.
  사용: pwsh -File tests\upgrade.ps1 -Old <이전 EXE> -Zip <새 ZIP>
#>
param([Parameter(Mandatory)][string]$Old, [Parameter(Mandatory)][string]$Zip)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw '화면을 멈추는 시험입니다. GitHub 의 Windows 에서 돌리세요.' }
Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public static class UpWin {
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  public static uint Front() { uint p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return p; }
  public static void Esc() { keybd_event(0x1B, 0, 0, IntPtr.Zero); Thread.Sleep(40); keybd_event(0x1B, 0, 2, IntPtr.Zero); Thread.Sleep(200); }
  public static void Drag(int x, int y, int x2, int y2) {
    SetCursorPos(x, y); mouse_event(1, 0, 0, 0, IntPtr.Zero); Thread.Sleep(60); mouse_event(2, 0, 0, 0, IntPtr.Zero); Thread.Sleep(60);
    for (int i = 1; i <= 10; i++) { SetCursorPos(x + (x2 - x) * i / 10, y + (y2 - y) * i / 10); mouse_event(1, 0, 0, 0, IntPtr.Zero); Thread.Sleep(30); }
    mouse_event(4, 0, 0, 0, IntPtr.Zero); Thread.Sleep(200);
  }
  public static string[] Titles(int pid) {
    var r = new List<string>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { var s = new StringBuilder(256); GetWindowText(h, s, 256); if (s.Length > 0) r.Add(s.ToString()); } return true; }, IntPtr.Zero);
    return r.ToArray();
  }
}
'@
$env:SCC_PROFILE = 'Upgrade'
$data = Join-Path $env:LOCALAPPDATA 'HackNyang\SCC-Upgrade'; $log = Join-Path $data 'logs\scc.log'; $settings = Join-Path $data 'settings.json'
$work = Join-Path ([IO.Path]::GetTempPath()) ('scc-upgrade-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$projects = Join-Path $work '강의'; $pictures = Join-Path $work '그림'
if (Test-Path $data) { Remove-Item -Recurse -Force $data }
New-Item -ItemType Directory $data, $projects, $pictures | Out-Null
Expand-Archive $Zip (Join-Path $work '새 폴더')
$new = Join-Path $work '새 폴더\HackNyang.SCC.exe'
$Old = (Resolve-Path $Old).Path

function Read-Log { if (Test-Path $log) { @(Get-Content $log -Encoding UTF8) } else { @() } }
function Wait-For([string]$what, [scriptblock]$cond) {
    for ($i = 0; $i -lt 150; $i++) { if (& $cond) { Write-Host "  OK  $what"; return }; Start-Sleep -Milliseconds 200 }
    Read-Log | Select-Object -Last 40 | Write-Host; throw "실패: $what"
}
function Start-Scc([string]$exe) {
    $n = @((Read-Log) -match '\] 시작 ').Count
    $p = Start-Process $exe -PassThru
    Wait-For "$(Split-Path (Split-Path $exe) -Leaf) 켜기" { @((Read-Log) -match '\] 시작 ').Count -gt $n }
    $p
}
function Stop-Scc($p, [string]$exe) { Start-Process $exe '--exit' -Wait; Wait-For '끄기' { $p.HasExited } }
function Test-Frozen($p) { [UpWin]::Titles($p.Id) -contains 'HackNyang SCC' }
# 멈추고, 한 획 긋고, 진짜 Esc 한 번으로 돌아온다.
function Invoke-Drawing($p, [string]$exe) {
    $before = [UpWin]::Front()
    Start-Process $exe '--freeze' -Wait
    Wait-For '정지 화면이 앞에 뜸' { (Test-Frozen $p) -and [UpWin]::Front() -eq $p.Id }
    Start-Sleep -Milliseconds 500
    [UpWin]::Drag(200, 300, 420, 340)
    [UpWin]::Esc()
    Wait-For 'Esc 한 번에 원래 화면' { -not (Test-Frozen $p) }
    if ($before -ne 0 -and $before -ne $p.Id) { Wait-For '쓰던 창으로 돌아옴' { [UpWin]::Front() -eq $before } }
}
function Get-Scenes { @(Get-ChildItem $projects -Recurse -Filter scene.json | Sort-Object FullName) }

$app = $null
try {
    Write-Host '== 이전 버전으로 설정과 강의를 만든다'
    @{ schemaVersion = 1; general = @{ firstRunDone = $true }; pen = @{ widthDip = 7; color = '#13579B' }; save = @{ folder = $pictures; autoSave = $true }
        session = @{ startOnLaunch = $true; projectsFolder = $projects }; hotkeys = @{ annotation = @{ undo = 'U' } } } | ConvertTo-Json -Depth 5 | Set-Content $settings -Encoding utf8NoBOM
    $app = Start-Scc $Old
    Invoke-Drawing $app $Old; Invoke-Drawing $app $Old
    Stop-Scc $app $Old
    if ((Get-Scenes).Count -ne 2) { throw "이전 버전이 만든 장면이 $((Get-Scenes).Count)개입니다." }
    $made = Get-Scenes | ForEach-Object { [pscustomobject]@{ Path = $_.FullName; Hash = (Get-FileHash $_.FullName).Hash } }

    Write-Host '== 새 버전으로 연다'
    $app = Start-Scc $new
    $s = Get-Content $settings -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($s.pen.widthDip -ne 7 -or $s.pen.color -ne '#13579B' -or $s.hotkeys.annotation.undo -ne 'U' -or $s.save.folder -ne $pictures) { throw '이전 설정이 바뀌었습니다.' }
    if (Get-ChildItem $data -Filter 'settings.*-*.json') { throw '멀쩡한 이전 설정을 망가진 것으로 보았습니다.' }
    Write-Host '  OK  이전 설정 그대로'
    Invoke-Drawing $app $new
    Start-Process $new '--sessions' -Wait
    Wait-For '강의 세션 관리 창' { [UpWin]::Titles($app.Id) -match '^강의 세션 관리' }
    Start-Sleep -Seconds 2
    foreach ($m in $made) { if ((Get-FileHash $m.Path).Hash -ne $m.Hash) { throw '보기만 했는데 이전 강의 파일이 바뀌었습니다.' } }
    Stop-Scc $app $new
    if ((Get-Scenes).Count -ne 3) { throw '새 버전이 장면을 저장하지 않았습니다.' }

    Write-Host '== 새 버전이 만든 것을 이전 버전이 연다'
    $app = Start-Scc $Old
    Start-Process $Old '--sessions' -Wait
    Wait-For '강의 세션 관리 창' { [UpWin]::Titles($app.Id) -match '^강의 세션 관리' }
    Start-Sleep -Seconds 2
    Stop-Scc $app $Old
    if ((Read-Log) -match '\[ERROR\]|장면 열기 실패|손상') { Read-Log | Write-Host; throw '기록에 오류가 있습니다.' }
    Write-Host '  OK  기록에 오류 없음'
    if (@(Get-ChildItem $pictures -Filter *.png).Count -ne 3) { throw '자동 저장한 그림 수가 다릅니다.' }

    Write-Host '== 망가진 설정과 강의가 있어도 켜진다'
    foreach ($bad in '', '{', '[]', '{"schemaVersion":1,"pen":5}', ('{"a":' * 200)) {
        Set-Content $settings $bad -Encoding utf8NoBOM -NoNewline
        $app = Start-Scc $new
        if (-not (Get-ChildItem $data -Filter 'settings.corrupt-*.json')) { throw "망가진 설정을 남겨 두지 않았습니다: $bad" }
        Stop-Scc $app $new
        Remove-Item (Join-Path $data 'settings.corrupt-*.json')
    }
    $s = Get-Content $settings -Raw -Encoding UTF8 | ConvertFrom-Json
    $s.general.firstRunDone = $true; $s.session.projectsFolder = $projects; $s.save.folder = $pictures
    $s | ConvertTo-Json -Depth 20 | Set-Content $settings -Encoding utf8NoBOM
    $scenes = Get-Scenes
    Set-Content $scenes[0].FullName '{' -Encoding utf8NoBOM
    Remove-Item (Join-Path $scenes[1].DirectoryName 'original.png')
    Set-Content (Join-Path $scenes[2].Directory.Parent.Parent.FullName 'project.json') 'null' -Encoding utf8NoBOM
    $app = Start-Scc $new
    Start-Process $new '--sessions' -Wait
    Wait-For '망가진 강의가 있어도 관리 창이 열림' { [UpWin]::Titles($app.Id) -match '^강의 세션 관리' }
    Invoke-Drawing $app $new
    Stop-Scc $app $new
    if ((Read-Log) -match '처리되지 않은 오류|치명적') { Read-Log | Write-Host; throw '처리하지 못한 오류가 있습니다.' }
}
finally { if ($app -and -not $app.HasExited) { $app.Kill() } }
Remove-Item -Recurse -Force $work, $data
Write-Host '새 버전으로 바꾸기 시험 통과'
