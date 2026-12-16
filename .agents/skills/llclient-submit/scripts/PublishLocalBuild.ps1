[CmdletBinding()]
param([Parameter(Mandatory)][string]$Stage)
$ErrorActionPreference = 'Stop'
$stageDir = Get-Item -LiteralPath $Stage
if ($stageDir.Parent.FullName -ne 'D:\LLClient\.tmp' -or $stageDir.Name -notmatch '^submit-\d{8}-\d{6}$' -or
    $stageDir.LinkType -or $stageDir.Parent.LinkType) { throw 'Unexpected build staging directory' }
$player = Join-Path $stageDir.FullName 'Player'
$previous = Join-Path $stageDir.FullName 'PreviousPlayer'
$local = 'D:\LLClient\LocalBuild'
$null = New-Item -ItemType Directory -Path $local -Force
if ((Get-Item -LiteralPath $player).LinkType -or (Get-Item -LiteralPath $local).LinkType) {
    throw 'Cannot publish through directory links'
}
if (Get-Process -Name LLClient -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $local 'LLClient.exe') }) {
    throw "Close the running LocalBuild client before publishing $player"
}

# Replace only the Unity player. Keep MapQA and any user files in LocalBuild.
$items = @(Get-ChildItem -LiteralPath $player -Force)
foreach ($name in 'LLClient_Data','MonoBleedingEdge','UnityPlayer.dll','LLClient.exe','version.txt') {
    if ($name -notin $items.Name) { throw "Incomplete player: $name" }
}
foreach ($item in $items) {
    $existing = Get-Item -LiteralPath (Join-Path $local $item.Name) -Force -ErrorAction SilentlyContinue
    if ($item.LinkType -or $existing.LinkType) { throw "Unexpected link: $($item.Name)" }
}
$null = New-Item -ItemType Directory -Path $previous
$installed = @()
try {
    foreach ($item in $items) {
        $old = Join-Path $local $item.Name
        if (Test-Path -LiteralPath $old) { Move-Item -LiteralPath $old -Destination $previous }
    }
    foreach ($item in $items) {
        Move-Item -LiteralPath $item.FullName -Destination $local
        $installed += $item.Name
    }
} catch {
    foreach ($name in $installed) {
        Move-Item -LiteralPath (Join-Path $local $name) -Destination $player
    }
    foreach ($old in Get-ChildItem -LiteralPath $previous -Force) {
        Move-Item -LiteralPath $old.FullName -Destination $local
    }
    throw
}
Write-Host "Local client: $local\LLClient.exe"
