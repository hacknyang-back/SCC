# 세 소스의 벤치만 임시로 빌드한다. 격리용 합성 강의 하나를 같은 PC에서 함께 읽는다.
param([switch]$Writes)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$dir = (New-Item -ItemType Directory "$root/.local/stages-$([guid]::NewGuid().ToString('N'))").FullName
Write-Host $dir
$labels = 'c2a91b8','c812dc8','candidate'
foreach ($v in $labels) {
    $ref = if ($v -eq 'candidate') { 'HEAD' } else { $v }
    git -C $root archive $ref -o "$dir/$v.zip"
    if ($LASTEXITCODE) {throw 'archive'}
    Expand-Archive -LiteralPath "$dir/$v.zip" -DestinationPath "$dir/$v"
    $project = "$dir/$v/tests/HackNyang.SCC.Bench"
    $code = [IO.File]::ReadAllText("$project/Program.cs").Replace('static class Program','static partial class Program')
    $line = 'if (Arg("--memory")'
    if (!$code.Contains($line)) {throw 'bench'}
    $code = $code.Replace($line,'if (args is ["--stages", var dest, var ver, var round]) { StageCosts(dest, ver, int.Parse(round)); return 0; } ' + $line)
    [IO.File]::WriteAllText("$project/Program.cs",$code)
    Copy-Item -LiteralPath "$PSScriptRoot/StageCosts.cs" -Destination $project
    if ($Writes) {
        # 보관한 소스에는 손대지 않고 임시 사본의 디스크 쓰기 진입 지점에서만 기다린다.
        $path = "$dir/$v/src/HackNyang.SCC/Annotation/SceneSerializer.cs"
        $src = [IO.File]::ReadAllText($path).Replace("`r`n","`n")
        $start = "public static void SaveToFolder(Scene s, string folder)`n    {"
        if (!$src.Contains($start)) { throw 'save marker' }
        [IO.File]::WriteAllText($path,$src.Replace($start, "$start`n        if (TestDelay > 0) System.Threading.Thread.Sleep(TestDelay);").Replace('public static class SceneSerializer' + "`n{", "public static class SceneSerializer`n{`n    public static int TestDelay;"))
        $stub = [IO.File]::ReadAllText("$project/StageCosts.cs")
        $probe = [IO.File]::ReadAllText("$PSScriptRoot/WriteCosts.cs.inc")
        if (!$stub.Contains('        var folder = Path.Combine(root, "session");') -or !$probe.Contains('p.SaveScene(c);') -or !$probe.Contains('// wait here')) {throw 'write probe marker'}
        $stub = $stub.Replace('        var folder = Path.Combine(root, "session");', $probe + "`n        var folder = Path.Combine(root, `"session`");")
        if ($v -eq 'candidate') { $stub = $stub.Replace('p.SaveScene(c);','var flush = p.FlushAsync(respectDelay: true);').Replace('// wait here','flush.GetAwaiter().GetResult();') }
        [IO.File]::WriteAllText("$project/StageCosts.cs", $stub)
    }
    dotnet build $project -c Release -o "$dir/$v-bin" -p:NuGetAudit=false -v q
    if ($LASTEXITCODE) {throw "build $v"}
}
if ($Writes) {
    'version,round,trial,delayMs,returnMs,completeMs' | Set-Content "$dir/writes.csv" -Encoding ASCII
    foreach ($round in 1..3) {
        foreach ($v in $labels) {
            & "$dir/$v-bin/HackNyang.SCC.Bench.exe" --stages writes $v $round | Add-Content -Encoding ASCII "$dir/writes.csv"
            if ($LASTEXITCODE) {throw $v}
        }
        $labels = $labels[1],$labels[2],$labels[0]
    }
    return
}
'version,round,trial,metric,ms' | Set-Content "$dir/stages.csv" -Encoding ASCII
& "$dir/candidate-bin/HackNyang.SCC.Bench.exe" --stages $dir candidate 0
if ($LASTEXITCODE) {throw 'fixture'}
foreach ($round in 1..3) {
    foreach ($v in $labels) {
        & "$dir/$v-bin/HackNyang.SCC.Bench.exe" --stages $dir $v $round | Add-Content -Encoding ASCII "$dir/stages.csv"
        if ($LASTEXITCODE) {throw $v}
    }
    $labels = $labels[1],$labels[2],$labels[0]
}
