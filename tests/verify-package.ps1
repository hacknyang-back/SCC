# Windows 배포본의 두 검증합과 파일 목록, 버전을 확인한다. 앱을 실행하거나 사용자 프로필을 열지 않는다.
param([Parameter(Mandatory)][string]$Zip, [string]$Sums, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$Zip = (Resolve-Path $Zip).Path
$name = Split-Path $Zip -Leaf
if ($name -notmatch '^HackNyang\.SCC-(.+)-win-x64\.zip$') { throw "ZIP 이름이 다릅니다: $name" }
$version = $Matches[1]
if ($Sums) {
    $rows = @(Get-Content -LiteralPath $Sums | Where-Object { $_.Trim() })
    if ($rows.Count -ne 2) { throw 'ZIP과 EXE 검증합 두 줄이 필요합니다.' }
    foreach ($file in $name, 'HackNyang.SCC.exe') {
        $pattern = '^[0-9a-f]{64}  ' + [regex]::Escape($file) + '$'
        $line = @($rows -match $pattern)
        if ($line.Count -ne 1) { throw "검증합 누락 또는 중복 $file" }
        if ($file -eq $name) {
            if ((Get-FileHash -LiteralPath $Zip).Hash -ne $line[0].Substring(0, 64)) { throw 'ZIP SHA-256 불일치' }
            Write-Host "  OK  SHA-256 $name"
        } else { $exeHash = $line[0].Substring(0, 64) }
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($Zip)
try {
    $expected = @('HackNyang.SCC.exe', 'README.md', 'CHANGELOG.md', 'LICENSE', 'NOTICE', 'THIRD-PARTY.txt')
    if (Compare-Object -CaseSensitive $expected @($archive.Entries.FullName)) { throw 'ZIP의 파일 목록이 다릅니다.' }
} finally { $archive.Dispose() }
if (Test-Path -LiteralPath $work) { throw '이미 있는 폴더에는 풀지 않습니다.' }
Expand-Archive -LiteralPath $Zip -DestinationPath $work
$exe = Join-Path $work 'HackNyang.SCC.exe'
if ($Sums) {
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $exeHash) { throw 'EXE SHA-256 불일치' }
    Write-Host '  OK  SHA-256 HackNyang.SCC.exe'
}
$pv = (Get-Item $exe).VersionInfo.ProductVersion
if ($pv -ne $version) { throw "EXE 제품 버전 $pv 이 ZIP 이름의 $version 과 다릅니다." }
$fv = (Get-Item $exe).VersionInfo.FileVersion
if ($fv -ne "$(($version -split '-')[0]).0") { throw "EXE 파일 버전 $fv 이 ZIP 이름의 $version 과 다릅니다." }
Write-Host "  OK  제품 버전 $pv / 파일 버전 $fv"
