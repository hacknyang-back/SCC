# 무입력 검사. 설정과 강의 모두 이번 실행에서 별도로 만든 사본만 쓴다.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$dir = (New-Item -ItemType Directory "$root/.local/compat-$([guid]::NewGuid().ToString('N'))").FullName
Write-Host $dir
foreach ($v in 'c2a91b8','c812dc8','HEAD') {
    git -C $root archive $v -o "$dir/$v.zip"
    if ($LASTEXITCODE) {throw 'archive'}
    Expand-Archive -LiteralPath "$dir/$v.zip" -DestinationPath "$dir/$v"
    $project = "$dir/$v/tests/HackNyang.SCC.Bench"
    $code = [IO.File]::ReadAllText("$project/Program.cs").Replace('static class Program','static partial class Program')
    $line = 'AppInfo.DataFolder = Path.Combine(Temp, "data");'
    if (!$code.Contains($line)) {throw 'bench'}
    $code = $code.Replace($line, $line + ' if (args is ["--compat", var input, var phase, var bar]) { Compatibility(input, phase, bar == "c812dc8"); return 0; }')
    [IO.File]::WriteAllText("$project/Program.cs",$code)
    $extra = [IO.File]::ReadAllText("$PSScriptRoot/Compatibility.cs")
    if ($v -eq 'c2a91b8') { $extra = "#define V020`n" + $extra }
    [IO.File]::WriteAllText("$project/Compatibility.cs",$extra)
    dotnet build $project -c Release -o "$dir/$v-bin" -p:NuGetAudit=false -v q
    if ($LASTEXITCODE) {throw "build $v"}
}
function Invoke-CompatibilityCase($runner, $folder, $phase, $version) {
    & "$dir/$runner-bin/HackNyang.SCC.Bench.exe" --compat $folder $phase $version
    if ($LASTEXITCODE) {throw "$runner $phase"}
}
foreach ($v in 'c2a91b8','c812dc8') {
    Write-Host "$v -> HEAD -> $v"
    $original = "$dir/$v-original"
    $work = "$dir/$v-copy"
    Invoke-CompatibilityCase $v $original make $v
    Copy-Item -LiteralPath $original -Recurse -Destination $work
    $png = (Get-ChildItem $work -Recurse -Filter original.png).FullName
    $hash = (Get-FileHash -LiteralPath $png).Hash
    Invoke-CompatibilityCase HEAD $work edit $v
    Invoke-CompatibilityCase HEAD $work edited $v
    Invoke-CompatibilityCase $v $work edited $v
    if ((Get-FileHash -LiteralPath $png).Hash -ne $hash) {throw 'original changed'}
    Copy-Item -LiteralPath $original -Recurse -Destination "$dir/$v-restore"
    Invoke-CompatibilityCase $v "$dir/$v-restore" restored $v
}
