<#
  배포 ZIP 시험: 새 폴더에 풀어 실제로 켜고, 명령줄로 주요 화면을 연 뒤 끈다.
  시험용 프로필(SCC_PROFILE)을 쓰므로 쓰는 중인 SCC 와 설정을 건드리지 않는다.
  -Planted 를 주면 Windows DLL 과 이름이 같은 시험용 DLL(tests/planted.c)을 EXE 옆에 놓고 같은 시험을 한다.
  먼저 한 번 그냥 켜서 앱이 System32 에서 싣는 DLL 의 이름을 모으고, 아래에 적은 이름과 함께 놓는다. 하나라도 실리면 실패다. gcc 가 필요하다(GitHub 의 Windows 러너에는 들어 있다).
  사용: pwsh -File tests\smoke.ps1 -Zip <ZIP 경로> [-Sums <SHA256SUMS.txt 경로>] [-Planted]
#>
param([Parameter(Mandatory)][string]$Zip, [string]$Sums, [switch]$Planted)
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
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibraryW(string path);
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
    if ($Planted -and $marker -and (Test-Path $marker)) { Write-Host "EXE 옆에서 실린 DLL: $((Get-Content $marker | Sort-Object -Unique) -join ', ')" }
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
foreach ($f in 'HackNyang.SCC.exe', 'README.md', 'CHANGELOG.md', 'LICENSE', 'NOTICE', 'THIRD-PARTY.txt') { if (-not (Test-Path (Join-Path $work $f))) { throw "ZIP 에 $f 가 없습니다." } }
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

if ($Planted) {
    $marker = Join-Path $work 'planted.txt'
    $dll = Join-Path $work 'control.dll'
    $env:SCC_PLANT = $marker
    gcc -shared -O1 -o $dll (Join-Path $PSScriptRoot 'planted.c')
    if ($LASTEXITCODE -ne 0) { throw '시험용 DLL 을 만들지 못했습니다.' }
    # 시험용 DLL 이 정말 표시를 남기는지 먼저 본다. 남기지 못하면 아래 시험은 언제나 통과해 버린다.
    if ([SmokeWin]::LoadLibraryW($dll) -eq [IntPtr]::Zero -or -not (Test-Path $marker)) { throw '시험용 DLL 이 표시를 남기지 않습니다.' }
    Remove-Item $marker
    $names = @(
        # .NET 의 CoreLib 이 이름만으로 찾는 것
        'advapi32 bcrypt crypt32 kernel32 normaliz ntdll ole32 oleaut32 secur32 shell32 ucrtbase user32'
        # SCC, WPF, Windows Forms 와 그것들이 부르는 것
        'comctl32 comdlg32 cryptbase d3d9 dwmapi dwrite dxcore gdi32 imm32 msctf powrprof profapi propsys shcore shlwapi urlmon uxtheme version windowscodecs winmm winsta wtsapi32'
        'bcryptprimitives cfgmgr32 clbcatq combase cryptsp iphlpapi kernelbase msvcrt ncrypt rpcrt4 sechost sspicli userenv win32u wintrust wldp ws2_32'
        # .NET 실행 환경이 찾을 수 있는 것
        'clrjit coreclr hostfxr hostpolicy icu icuuc mscoree System.Globalization.Native') -split ' '
    $names = $names | ForEach-Object { "$_.dll" }
    # Windows 의 DLL 이 스스로 부르는 DLL 은 손으로 적은 목록에 빠지기 쉽다. 실제로 실린 것을 모아 더한다.
    $clean = Start-Process $exe -PassThru
    Wait-For 'DLL 이름을 모으려고 먼저 켬' { [SmokeWin]::Titles($clean.Id) -contains 'HackNyang SCC' }
    Start-Process $exe '--settings' -Wait
    Wait-For '설정 창(이름 모으기)' { [SmokeWin]::Titles($clean.Id) -match '^설정' }
    $clean.Refresh()
    $system = Join-Path $env:windir 'System32\'
    $seen = @($clean.Modules | Where-Object { $_.FileName -like "$system*" } | ForEach-Object { Split-Path $_.FileName -Leaf })
    Start-Process $exe '--exit' -Wait
    Wait-For '종료(이름 모으기)' { $clean.HasExited }
    if ($seen -notcontains 'kernel32.dll') { throw '실린 DLL 의 이름을 모으지 못했습니다.' }
    Remove-Item -Recurse -Force $data
    $names = @($names) + $seen | ForEach-Object { $_.ToLowerInvariant() } | Sort-Object -Unique
    foreach ($n in $names) { Copy-Item $dll (Join-Path $work $n) }
    Write-Host "  OK  시험용 DLL $($names.Count)개를 EXE 옆에 놓음"
}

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
if ($Planted) {
    if (Test-Path $marker) { throw "EXE 옆의 DLL 을 실었습니다: $((Get-Content $marker | Sort-Object -Unique) -join ', ')" }
    Write-Host '  OK  EXE 옆에 놓은 DLL 을 하나도 싣지 않음'
}
Remove-Item -Recurse -Force $work, $data -ErrorAction $(if ($Planted) { 'SilentlyContinue' } else { 'Stop' }) # 이 창이 실은 control.dll 은 지울 수 없다
Write-Host "배포 ZIP 시험 통과: $name"
