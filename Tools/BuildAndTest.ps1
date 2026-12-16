param(
    [string]$Unity = 'C:/Program Files/Unity/Hub/Editor/6000.3.24f1/Editor/Unity.exe',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$output = Join-Path $project 'Verification'
New-Item -ItemType Directory -Force -Path $output | Out-Null

if (!$SkipBuild) {
    $buildLog = Join-Path $output 'UnityBuild.log'
    & unity --non-interactive build $project --target StandaloneWindows64 --execute-method DistrictBuilder.BuildWindows --editor-path $Unity --log-file $buildLog --allow-dirty-build --no-tail --timeout 240
    if ($LASTEXITCODE -ne 0) { throw "Unity build failed. See $buildLog" }
}

$player = Join-Path $project 'Builds/Windows/MargallaDrive.exe'
$playerLog = Join-Path $output 'Player.log'
$report = Join-Path $output 'PlayerSmoke.txt'
if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
$arguments = "-screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile `"$playerLog`" -margalla-smoke `"$output`""
$run = Start-Process -FilePath $player -ArgumentList $arguments -PassThru
if (!$run.WaitForExit(95000)) {
    $run.Kill()
    throw "Windows player test timed out. See $playerLog"
}
if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
if ($run.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) { throw "Windows player test failed. See $playerLog" }
