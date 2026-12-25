<#
  HackNyang SCC 빌드 스크립트

  하는 일: 복원 → 자동 테스트 → win-x64 자체 포함 단일 EXE 게시 → ZIP → SHA-256 기록.
  결과는 artifacts\<버전>\ 아래에 쌓이고, 이전 버전 폴더는 지우지 않는다(되돌리기용).
  같은 버전 폴더가 이미 있으면 덮어쓰지 않고 멈춘다. 버전은 Directory.Build.props 의 SccVersion.

  사용: powershell -ExecutionPolicy Bypass -File .\build.ps1 [-SkipTests]
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Encoding UTF8
$version = ($props.Project.PropertyGroup | ForEach-Object { $_.SccVersion } | Where-Object { $_ } | Select-Object -First 1).Trim()
if (-not $version) { throw 'Directory.Build.props 에서 SccVersion 을 찾지 못했습니다.' }

$outDir = Join-Path $root "artifacts\$version"
if (Test-Path $outDir) { throw "artifacts\$version 이 이미 있습니다. 이전 빌드를 보존하려면 버전을 올리세요(Directory.Build.props, CHANGELOG.md)." }

Write-Host "== HackNyang SCC $version =="

if (-not $SkipTests) {
    Write-Host '-- 자동 테스트'
    dotnet test (Join-Path $root 'SCC.slnx') -c Release -nologo
    if ($LASTEXITCODE -ne 0) { throw '자동 테스트 실패 — 빌드를 멈춥니다.' }
}

# EXE 내부 압축은 끈다. 켜면 EXE 는 절반이 되지만 실행할 때마다 메모리에 풀어 대기 메모리와 시작 시간이 늘어난다. ZIP 크기는 거의 같다.
Write-Host '-- 게시(win-x64, 자체 포함, 단일 파일)'
$publish = Join-Path $root "publish\$version"
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish (Join-Path $root 'src\HackNyang.SCC\HackNyang.SCC.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true `
    -p:DebugType=none -p:GenerateDocumentationFile=false -o $publish -nologo
if ($LASTEXITCODE -ne 0) { throw '게시 실패' }

$exe = Join-Path $publish 'HackNyang.SCC.exe'
if (-not (Test-Path $exe)) { throw 'EXE 가 만들어지지 않았습니다.' }
$fv = (Get-Item $exe).VersionInfo
Write-Host ("   파일 버전 {0} / 제품 버전 {1}" -f $fv.FileVersion, $fv.ProductVersion)

New-Item -ItemType Directory -Force $outDir | Out-Null
$stage = Join-Path $outDir 'stage'
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $exe $stage
foreach ($f in 'README.md', 'CHANGELOG.md', 'LICENSE', 'NOTICE', 'THIRD-PARTY.txt') { Copy-Item (Join-Path $root $f) $stage }

$zipName = "HackNyang.SCC-$version-win-x64.zip"
$zip = Join-Path $outDir $zipName
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Copy-Item $exe $outDir
Remove-Item -Recurse -Force $stage

$lines = foreach ($f in @($zip, (Join-Path $outDir 'HackNyang.SCC.exe'))) {
    $h = (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant()
    "$h  $(Split-Path $f -Leaf)"
}
$lines | Out-File (Join-Path $outDir 'SHA256SUMS.txt') -Encoding ascii
Write-Host '-- 완료'
Get-ChildItem $outDir | ForEach-Object { '   {0,-45} {1,12:N0} bytes' -f $_.Name, $_.Length }
$lines | ForEach-Object { "   $_" }
