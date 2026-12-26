# 견줄 릴리스(tests/measure-against.txt)를 받아 검사값을 확인하고 새 폴더에 푼다. EXE 경로를 돌려준다.
param([string]$To = 'old')
$ErrorActionPreference = 'Stop'
$v = (Get-Content (Join-Path $PSScriptRoot 'measure-against.txt')).Trim(); $zip = "HackNyang.SCC-$v-win-x64.zip"
$base = "https://github.com/hacknyang-back/SCC/releases/download/v$v"
$dl = Join-Path ([IO.Path]::GetTempPath()) ('scc-old-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $dl | Out-Null
foreach ($f in $zip, 'SHA256SUMS.txt') { Invoke-WebRequest "$base/$f" -OutFile (Join-Path $dl $f) }
$want = (@(Get-Content (Join-Path $dl 'SHA256SUMS.txt')) -match [regex]::Escape($zip))[0].Split(' ')[0]
if ((Get-FileHash (Join-Path $dl $zip)).Hash -ne $want) { throw 'SHA-256 이 다릅니다.' }
Expand-Archive (Join-Path $dl $zip) $To
(Resolve-Path (Join-Path $To 'HackNyang.SCC.exe')).Path
