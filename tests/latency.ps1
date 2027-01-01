# GitHub가 새로 만든 Windows에서만 쓴다. 원본 소스나 설치본은 건드리지 않는다.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'isolated GitHub runner required' }
Set-DisplayResolution -Width 1920 -Height 1080 -Force
$labels = 'c2a91b8','c812dc8','candidate'
$trial = $env:SCC_SETTLE_TRIAL -eq 'true'
if ($trial) { $labels = 'candidate','trial' }
$dir = (New-Item -ItemType Directory latency).FullName
foreach ($label in $labels) {
    $ref = if ($label -in 'candidate','trial') { 'HEAD' } else { $label }
    if ($trial) { $ref = '72af42e93135fca82065cffebf4a2fbf756537fe' }
    git archive $ref --output="$label.zip"
    if ($LASTEXITCODE) { throw 'archive' }
    Expand-Archive -LiteralPath "$label.zip" -DestinationPath "$label"
    Copy-Item -LiteralPath "$PSScriptRoot/Latency.cs" -Destination "./$label/tests/HackNyang.SCC.GuiTests/"
    $file = (Resolve-Path "./$label/src/HackNyang.SCC/AppController.cs").Path
    $s = [IO.File]::ReadAllText($file)
    $s = $s.Replace('private async void StartCapture(', 'public static long ProbeStart, ProbeCapture, ProbePrepared, ProbeRendered, ProbeLeft, ProbeRecall, ProbeSettle, ProbeReturned; private async void StartCapture(')
    $s = $s.Replace('long perfStart = Stopwatch.GetTimestamp();','long perfStart = ProbeStart = Stopwatch.GetTimestamp();')
    $s = $s.Replace('OpenFreeze(NewScene(cap), monitor, mode, returnTo, windows, perfStart);','ProbeCapture = Stopwatch.GetTimestamp(); var measured = NewScene(cap); ProbePrepared = Stopwatch.GetTimestamp(); OpenFreeze(measured, monitor, mode, returnTo, windows, perfStart);')
    $s = $s.Replace('if (perfStart != 0) w.ContentRendered', 'if (perfStart != 0) w.ContentRendered += (_, _) => System.Threading.Interlocked.CompareExchange(ref ProbeRendered, Stopwatch.GetTimestamp(), 0); if (perfStart != 0) w.ContentRendered')
    if (!$s.Contains('ProbeCapture = Stopwatch') -or !$s.Contains('ref ProbeRendered')) { throw 'probe mismatch' }
    $s = $s.Replace("`r`n","`n")
    $s = $s.Replace("public void OnSceneLeft(Scene scene)`n    {","public void OnSceneLeft(Scene scene)`n    { ProbeLeft = Stopwatch.GetTimestamp();")
    $s = $s.Replace('bool saved = scene.AutoSavedPath', 'ProbeRecall = Stopwatch.GetTimestamp(); bool saved = scene.AutoSavedPath')
    $s = $s.Replace('if (!scene.Pixels.IsSettled &&', 'ProbeSettle = Stopwatch.GetTimestamp(); if (!scene.Pixels.IsSettled &&')
    if ($trial -and $label -eq 'trial') {
        $s = $s.Replace('PixelTools.RunInBackground(scene.Pixels.Settle);', '_app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => PixelTools.RunInBackground(scene.Pixels.Settle)));')
    }
    $end = "    }`n`n    public bool CopyImage("
    if (!$s.Contains($end) -or !$s.Contains('ProbeLeft = Stopwatch') -or !$s.Contains('ProbeSettle = Stopwatch')) { throw 'settle marker' }
    $s = $s.Replace($end, "        ProbeReturned = Stopwatch.GetTimestamp();`n" + $end)
    [IO.File]::WriteAllText($file, $s)
    dotnet build "./$label/tests/HackNyang.SCC.GuiTests" -c Release -v q
    if ($LASTEXITCODE) { throw 'build' }
}
$rounds = if ($trial) { 4 } else { 3 }
foreach ($round in 1..$rounds) {
    foreach ($label in $labels) {
        $env:SCC_LATENCY = "$dir/$label-$round.csv"
        dotnet test "./$label/tests/HackNyang.SCC.GuiTests" -c Release --no-build --filter FullyQualifiedName~Latency.Observe --logger "console;verbosity=normal"
        if ($LASTEXITCODE) { throw "trial $label" }
    }
    $labels = $labels[1..($labels.Count-1)] + $labels[0]
}
