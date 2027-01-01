param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Folder).Path
$expected = @('Compose 설정 저장','아직 이전 포트로 동작','적용 후 다시 확인')
$commands = @('docker compose config','docker compose ps web',"docker compose up -d web`ndocker compose ps web")
$md = (Get-Content -LiteralPath "$root/README.md" -Encoding UTF8 -Raw).Replace("`r","")
$html = Get-Content -LiteralPath "$root/index.html" -Encoding UTF8 -Raw
$hashes = @(Get-Content -LiteralPath "$root.sha256")
$data = @((([regex]::Match($html, 'var DATA = (\[.*\]);')).Groups[1].Value | ConvertFrom-Json))
if ($data.Count -ne 3 -or $hashes.Count -ne 3 -or ($md + $html) -match 'PRIVATE-SCC-NOTE|LAB-ONLY-SECRET|original.png|scene.json') { throw '장면 수 또는 공개 범위 오류' }
$allow = @('README.md','index.html')
$last = -1
foreach ($i in 0..2) {
    $n = $i + 1
    $file = "images/{0:000}.png" -f $n
    $frame = "images/{0:000}_01.png" -f $n
    $allow += $file,$frame
    $s = $data[$i]
    if ($s.final -cne $file -or $s.title -cne $expected[$i] -or $s.command -cne $commands[$i] -or ($s.frames -join ',') -cne "$frame,$file") { throw "HTML $n" }
    foreach ($t in @("## $n. $($s.title)",$s.description,$s.command,"![$($s.title)]($file)")) {
        $pos = $md.IndexOf($t, $last + 1, [StringComparison]::Ordinal)
        if (!$t -or $pos -le $last) { throw "README $n" }
        $last = $pos
    }
    $hash = (Get-FileHash -LiteralPath "$root/$file" -Algorithm SHA256).Hash
    if ($hashes[$i] -cne "$hash  $file") { throw "PNG $n" }
    "$file $hash"
}
$actual = @(Get-ChildItem -LiteralPath $root -File -Recurse -Force | ForEach-Object { $_.FullName.Substring($root.Length+1).Replace('\','/') })
if (Compare-Object $actual $allow) { throw '배포 파일 목록 오류' }
