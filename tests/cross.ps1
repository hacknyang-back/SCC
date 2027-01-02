param([int]$Rounds = 3, [int]$First = 11)
$ErrorActionPreference = 'Stop'
# 합성 벤치만 실행한다. 비교 대상의 앱 코드는 고치지 않는다.
$root = (Resolve-Path "$PSScriptRoot/..").Path
$dir = Join-Path $root ('.local/cross-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory $dir | Out-Null
Write-Output $dir
$utf = [Text.UTF8Encoding]::new($false)
$labels = @('c2a91b8','c812dc8','candidate')
foreach ($v in $labels) {
    if ($v -ne 'candidate') {
        git -C $root archive $v -o "$dir/$v.zip"
        if ($LASTEXITCODE) {throw 'archive'}
        Expand-Archive -LiteralPath "$dir/$v.zip" -DestinationPath "$dir/$v"
        $project = "$dir/$v/tests/HackNyang.SCC.Bench"
        $lecture = [IO.File]::ReadAllText("$PSScriptRoot/HackNyang.SCC.Bench/Lecture.cs")
        if ($v -eq 'c2a91b8') {
            $lecture = $lecture.Replace('PixelTools.FromGdi','PixelTools.FromMemory').Replace('Take(8)','Take(count)')
        }
        [IO.File]::WriteAllText("$project/Lecture.cs",$lecture,$utf)
        $code = [IO.File]::ReadAllText("$project/Program.cs")
        if ($v -eq 'c2a91b8') {
            $code = $code.Replace('static class Program','static partial class Program').Replace('if (Arg("--memory")', 'if (args.Contains("--first")) { First(); return 0; } if (Arg("--lecture") is { } count) { Lecture(int.Parse(count)); return 0; } if (Arg("--memory")')
        }
        $code = $code.Replace('values.Sort();','if (Environment.GetEnvironmentVariable("SCC_BENCH_RAW") is { Length: > 0 } raw) File.AppendAllText(raw, JsonSerializer.Serialize(new { name, unit, values }) + Environment.NewLine); values.Sort();')
        [IO.File]::WriteAllText("$project/Program.cs",$code,$utf)
    } else { $project = "$PSScriptRoot/HackNyang.SCC.Bench" }
    dotnet build $project -c Release -o "$dir/$v-bin" -p:NuGetAudit=false -v q
    if ($LASTEXITCODE) { throw "build $v" }
}
function Invoke-SccBench([string]$version,[string[]]$options) {
    & "$dir/$version-bin/HackNyang.SCC.Bench.exe" @options
    if ($LASTEXITCODE) { throw "bench $version" }
}
foreach ($i in 1..$First) {
    foreach ($v in $labels) {
        $ms = Invoke-SccBench $v @('--first')
        "$i,$v,$ms" | Add-Content "$dir/first.csv" -Encoding ASCII
    }
    $labels = @($labels[1],$labels[2],$labels[0])
}
foreach ($round in 1..$Rounds) {
    foreach ($v in $labels) {
        foreach ($count in 30,100,300) {
            $lines = Invoke-SccBench $v @('--lecture',"$count")
            "$round $v $($lines -join ' ')" | Add-Content "$dir/lecture.txt" -Encoding UTF8
        }
        $env:SCC_BENCH_RAW = "$dir/$v-$round.jsonl"
        try { Invoke-SccBench $v @('--repeat','5','--out',"$dir/$v-$round.json") }
        finally { Remove-Item Env:SCC_BENCH_RAW }
    }
    $labels = @($labels[1],$labels[2],$labels[0])
}
