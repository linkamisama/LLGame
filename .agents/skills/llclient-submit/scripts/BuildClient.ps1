[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
$root = 'D:\LLClient'
Set-Location -LiteralPath $root
if ((git rev-parse --show-toplevel) -ne 'D:/LLClient') { throw 'Wrong LLClient checkout' }
$base = git rev-parse HEAD
$tree = git write-tree
if ($LASTEXITCODE -ne 0 -or !$tree) { throw 'Cannot snapshot the Git index' }
$target = git rev-parse "$($tree):client/LLClient"
if ($LASTEXITCODE -ne 0 -or !$target) { throw 'Missing client project' }
$run = Get-Date -Format 'yyyyMMdd-HHmmss'
$stage = Join-Path $root ".tmp\submit-$run"
$proj = Join-Path $stage 'Project'
$log = Join-Path $stage 'build.log'
$null = New-Item -ItemType Directory -Path $proj
Write-Host "Snapshot $tree at $stage"
# Export only the staged Unity project. No user Library, Temp, build cache or untracked files.
$archive = Join-Path $stage 'source.tar'
git archive --format=tar --output="$archive" $target Assets Packages ProjectSettings
if ($LASTEXITCODE -ne 0) { throw 'git archive failed' }
tar.exe -xf $archive -C $proj
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item -LiteralPath $archive
Copy-Item -LiteralPath "$PSScriptRoot\LLSubmitBuild.cs" -Destination "$proj\Assets\Editor\LLSubmitBuild.cs"
$ver = (Select-String -Path "$proj\ProjectSettings\ProjectSettings.asset" -Pattern '^\s*bundleVersion:\s*(\S+)' | Select-Object -First 1).Matches[0].Groups[1].Value
$code = Get-Content -LiteralPath "$proj\Assets\Script\GameClient.cs" -Raw
if ($ver -notmatch '^\d+\.\d+\.\d+$' -or !$code.Contains(('ClientVersion = "' + $ver + '"'))) { throw 'Version mismatch' }
$editor = (Get-Content -LiteralPath "$proj\ProjectSettings\ProjectVersion.txt" -First 1).Split(' ')[1]
$unity = "C:\Program Files\$editor\Editor\Unity.exe"
if (!(Test-Path -LiteralPath $unity)) { throw "Missing editor $unity" }
$out = Join-Path $stage "Player"
$null = New-Item -ItemType Directory -Path $out
$env:LL_SUBMIT_OUT = $out
Write-Host "Unity $editor | $out | $log"
# On a high-core machine Bee may terminate with a heap error during initial
# ScriptAssemblies compilation. Rebuild that exact graph once with limited workers.
for ($attempt = 0; $attempt -lt 2; $attempt++) {
    $proc = Start-Process -FilePath $unity -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode','-nographics','-job-worker-count','4','-quit','-projectPath',$proj,'-buildTarget','Win64','-executeMethod','LLSubmitBuild.BuildWindows','-logFile',$log)
    $proc.WaitForExit()
    if ($proc.ExitCode -eq 0 -and (Select-String -LiteralPath $log -SimpleMatch '[LLSubmit] OK' -Quiet)) { break }
    $pattern = 'Starting: .*bee_backend\.exe .*--dagfile="(Library/Bee/[A-Za-z0-9_-]+\.dag)".* ScriptAssemblies$'
    $line = Select-String -LiteralPath $log -Pattern $pattern | Select-Object -Last 1
    if ($attempt -gt 0 -or !$line -or !(Select-String -LiteralPath $log -SimpleMatch 'ExitCode: -1073740940' -Quiet)) {
        throw "Unity failed ($($proc.ExitCode)). Read $log"
    }
    $graph = $line.Matches[0].Groups[1].Value
    $bee = Join-Path (Split-Path -Parent $unity) 'Data\bee_backend.exe'
    Push-Location -LiteralPath $proj
    try {
        & $bee --threads=3 "--dagfile=$graph" --continue-on-failure "--dagfilejson=$graph.json" ScriptAssemblies > "$stage\bee.log" 2>&1
        if ($LASTEXITCODE) { throw "Bee failed. Read $stage\bee.log" }
    } finally {
        Pop-Location
    }
    $log = Join-Path $stage 'build-retry.log'
}
foreach ($file in @('LLClient.exe','UnityPlayer.dll','LLClient_Data\Managed\Assembly-CSharp.dll','LLClient_Data\globalgamemanagers','version.txt')) {
    if ((Get-Item -LiteralPath (Join-Path $out $file)).Length -le 0) { throw "Empty $file" }
}
if ((Get-Content "$out\version.txt" -Raw).Trim() -ne $ver) { throw 'Build version mismatch' }
if ((git write-tree) -ne $tree -or (git rev-parse HEAD) -ne $base) { throw 'Git index or HEAD changed during build' }
& "$PSScriptRoot\PublishLocalBuild.ps1" -Stage $stage
$out = Join-Path $root "LocalBuild"
[pscustomobject]@{ Base=$base; Tree=$tree; Version=$ver; Output=$out; Log=$log } | ConvertTo-Json | Set-Content "$stage\result.json" -Encoding utf8
Get-Content -LiteralPath "$stage\result.json"
