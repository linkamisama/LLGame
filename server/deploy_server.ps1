# LLGame 服务端编译并部署工具
# 默认部署到当前项目的云服务器；可用参数覆盖。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File server\deploy_server.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File server\deploy_server.ps1 -SkipLocalBuild
#   powershell -NoProfile -ExecutionPolicy Bypass -File server\deploy_server.ps1 -ServerHost 1.2.3.4 -RemoteUser root
#
# 说明：
#   - 常规部署上传源码，数据库首次迁移使用 -DatabaseStep Install / Check / Cutover，迁移后使用 Verify。
#   - 远程编译成功后才会重启 llgame 服务；编译失败时服务继续跑旧二进制。
#   - 首次部署可加 -Bootstrap，会走 deploy.sh 安装依赖并注册 systemd。

[CmdletBinding()]
param(
    [string]$ServerHost = "106.52.75.214",
    [string]$RemoteUser = "ubuntu",
    [int]$SshPort = 22,
    [string]$RemoteDir = "/opt/LLGame",
    [string]$ServiceName = "llgame",
    [int]$GamePort = 9000,
    [string]$KeyPath = (Join-Path $HOME ".ssh\id_llgame"),
    [switch]$SkipLocalBuild,
    [switch]$SkipRestart,
    [switch]$Bootstrap,
    [ValidateSet("Install","Check","Cutover","Verify")]
    [string]$DatabaseStep,
    [string]$RegisterClientVersion,
    [string]$ReleaseNotes = "",
    [switch]$ForceClientUpdate
)

$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Text)
    Write-Host ""
    Write-Host "==> $Text" -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Text)
    Write-Host "    $Text" -ForegroundColor Green
}

function Invoke-Native {
    param(
        [string]$FilePath,
        [string[]]$ArgumentList,
        [string]$What
    )

    Write-Step $What
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "$What 失败（exit $LASTEXITCODE）"
    }
}

$repoRoot = Split-Path $PSScriptRoot -Parent
$serverDir = Join-Path $repoRoot "server"
$cmakeFile = Join-Path $serverDir "CMakeLists.txt"
$includeDir = Join-Path $serverDir "include"
$srcDir = Join-Path $serverDir "src"

if (-not (Test-Path $cmakeFile)) {
    throw "找不到 server\CMakeLists.txt，脚本应放在仓库的 server 目录下"
}

$sshExe = (Get-Command ssh.exe -ErrorAction SilentlyContinue).Source
if (-not $sshExe) {
    $fallback = Join-Path $env:WINDIR "System32\OpenSSH\ssh.exe"
    if (Test-Path $fallback) { $sshExe = $fallback }
}
if (-not $sshExe) { throw "找不到 ssh.exe，请安装 Windows OpenSSH Client" }

$scpExe = (Get-Command scp.exe -ErrorAction SilentlyContinue).Source
if (-not $scpExe) {
    $fallback = Join-Path $env:WINDIR "System32\OpenSSH\scp.exe"
    if (Test-Path $fallback) { $scpExe = $fallback }
}
if (-not $scpExe) { throw "找不到 scp.exe，请安装 Windows OpenSSH Client" }

$keyArgs = @()
if (Test-Path $KeyPath) {
    $keyArgs = @("-i", $KeyPath)
} else {
    Write-Host "[WARN] 找不到 SSH key: $KeyPath，将尝试使用 ssh-agent / 默认密钥" -ForegroundColor Yellow
}

$sshTarget = "$RemoteUser@$ServerHost"
$sshArgs = @(
    "-p", "$SshPort",
    "-o", "BatchMode=yes",
    "-o", "ConnectTimeout=10",
    "-o", "StrictHostKeyChecking=accept-new"
) + $keyArgs

$scpArgs = @(
    "-P", "$SshPort",
    "-o", "BatchMode=yes",
    "-o", "ConnectTimeout=10",
    "-o", "StrictHostKeyChecking=accept-new"
) + $keyArgs

Write-Host "LLGame 服务端编译部署" -ForegroundColor White
Write-Host "  目标: $sshTarget" -ForegroundColor DarkGray
Write-Host "  远程: $RemoteDir" -ForegroundColor DarkGray
Write-Host "  服务: $ServiceName (端口 $GamePort)" -ForegroundColor DarkGray

# 只登记已发布的 Windows 客户端，不重启服务。默认部署流程保持原配置。
if ($DatabaseStep) {
    if ($ServerHost -ne '106.52.75.214' -or $RemoteDir -ne '/opt/LLGame' -or $ServiceName -ne 'llgame' -or $GamePort -ne 9000 -or $Bootstrap -or $RegisterClientVersion) {
        throw "Database steps require the configured LLGame target"
    }
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    if ($DatabaseStep -eq 'Install') {
        $script = Get-Content -LiteralPath (Join-Path $serverDir 'database/install.sh') -Raw -Encoding UTF8
        $script | & $sshExe @sshArgs $sshTarget "tr -d '\r' | sudo -n bash -se"
        if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL setup failed' }
        return
    }
    $stage = "/tmp/llgame-deploy-" + [Guid]::NewGuid().ToString("N")
    Invoke-Native $sshExe ($sshArgs + @($sshTarget, "mkdir -m 700 $stage && mkdir $stage/database $stage/src $stage/include")) 'Prepare private stage'
    $dbFiles = @('database.sh','schema.sql','migrate.py') | ForEach-Object { Join-Path $serverDir "database/$_" }
    Invoke-Native $scpExe ($scpArgs + $dbFiles + @("${sshTarget}:$stage/database/")) 'Upload DB tooling'
    if ($DatabaseStep -ne 'Verify') {
        $dbHeaders = @(Get-ChildItem $includeDir -Filter '*.h' -File | Where-Object Name -ne 'fish_catalog.h' | ForEach-Object { $_.FullName })
        $dbSources = @(Get-ChildItem $srcDir -Filter '*.cpp' -File | ForEach-Object { $_.FullName })
        Invoke-Native $scpExe ($scpArgs + @($cmakeFile, "${sshTarget}:$stage/")) 'Upload CMake'
        Invoke-Native $scpExe ($scpArgs + $dbHeaders + @("${sshTarget}:$stage/include/")) 'Upload headers'
        Invoke-Native $scpExe ($scpArgs + $dbSources + @("${sshTarget}:$stage/src/")) 'Upload sources'
    }
    Invoke-Native $sshExe ($sshArgs + @($sshTarget, "sed -i 's/\r$//' $stage/database/database.sh && bash $stage/database/database.sh $DatabaseStep")) "Database $DatabaseStep"
    return
}

if ($RegisterClientVersion) {
    if ($RegisterClientVersion -notmatch '^\d+\.\d+\.\d+$' -or $RemoteDir -ne '/opt/LLGame') {
        throw 'Invalid version or release directory'
    }
    if ($ReleaseNotes -match '[|\r\n]' -or $ReleaseNotes.Length -gt 500) { throw 'Invalid release notes' }
    $tag = "v$RegisterClientVersion"
    $name = "LLClient_" + $tag + "_win64.zip"
    $url = "https://github.com/linkamisama/LLGame/releases/download/$tag/$name"
    $release = Invoke-RestMethod "https://api.github.com/repos/linkamisama/LLGame/releases/tags/$tag" -TimeoutSec 20
    $asset = @($release.assets | Where-Object { $_.browser_download_url -ceq $url -and $_.state -eq 'uploaded' })
    if ($release.draft -or $release.prerelease -or $asset.Count -ne 1) { throw 'Missing public Windows release' }
    $package = Join-Path $repoRoot "ReleaseBuild\$name"
    $hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
    if ($asset[0].digest -ne "sha256:$hash") { throw 'Release hash mismatch' }
    $flag = [int]$ForceClientUpdate.IsPresent
    $record = "$RegisterClientVersion|$url|$ReleaseNotes|$flag"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($record))
    $sql = "WITH input AS (SELECT string_to_array(convert_from(decode('$encoded','base64'),'UTF8'),'|') AS f) " +
        "INSERT INTO client_releases(version,url,notes,forced) SELECT f[1],f[2],f[3],f[4]::boolean FROM input RETURNING version;"
    $saved = $sql | & $sshExe @sshArgs $sshTarget "sudo -n -u postgres psql -X -qAt -v ON_ERROR_STOP=1 -d llgame"
    if ($LASTEXITCODE -ne 0 -or $saved -cne $RegisterClientVersion) { throw 'Database version registration failed' }
    Write-Ok "Registered $tag in PostgreSQL, sha256 $hash"
    return
}

# 1. 本地编译检查：先在本机把 C++ 编一遍，避免把语法错误传上去。
if (-not $SkipLocalBuild -and -not $env:PostgreSQL_ROOT -and -not (Get-Command pg_config.exe -ErrorAction SilentlyContinue)) {
    Write-Host "[INFO] No Windows libpq SDK configured; building on target before restart."
    $SkipLocalBuild = $true
}
if (-not $SkipLocalBuild) {
    $buildBat = Join-Path $repoRoot "build.bat"
    if (Test-Path $buildBat) {
        Invoke-Native "cmd.exe" @("/c", "`"$buildBat`"") "本地编译检查（build.bat）"
        Write-Ok "本地编译通过"
    } else {
        Write-Host "[WARN] 没找到 build.bat，跳过本地编译检查" -ForegroundColor Yellow
    }
}

# 2. 检查 SSH 和免密 sudo。
Invoke-Native $sshExe ($sshArgs + @($sshTarget, "echo __LLGAME_SSH_OK__; sudo -n true")) "检查 SSH / sudo"
Write-Ok "SSH 与 sudo 正常"

$remoteTmp = "/tmp/llgame-deploy-" + [Guid]::NewGuid().ToString("N")

# 3. 准备远程临时目录并上传源码。
Invoke-Native $sshExe ($sshArgs + @($sshTarget, "mkdir -m 700 $remoteTmp && mkdir $remoteTmp/include $remoteTmp/src")) "准备远程临时目录"

Invoke-Native $scpExe ($scpArgs + @($cmakeFile, "${sshTarget}:$remoteTmp/CMakeLists.txt")) "上传 CMakeLists.txt"

$headers = @(Get-ChildItem -Path $includeDir -Filter "*.h" -File | Where-Object Name -ne "fish_catalog.h" | ForEach-Object { $_.FullName })
if ($headers.Count -eq 0) { throw "server\include 下没有 .h 文件" }
Invoke-Native $scpExe ($scpArgs + $headers + @("${sshTarget}:$remoteTmp/include/")) "上传 include/*.h"

$sources = @(Get-ChildItem -Path $srcDir -Filter "*.cpp" -File | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw "server\src 下没有 .cpp 文件" }
Invoke-Native $scpExe ($scpArgs + $sources + @("${sshTarget}:$remoteTmp/src/")) "上传 src/*.cpp"

# 4. 首次部署：上传 deploy.sh，交给它装依赖 + 注册 systemd。
if ($Bootstrap) {
    Invoke-Native $sshExe ($sshArgs + @($sshTarget, "mkdir $remoteTmp/database")) 'Prepare bootstrap schema'
    $bootDb = @('install.sh','schema.sql') | ForEach-Object { Join-Path $serverDir "database/$_" }
    Invoke-Native $scpExe ($scpArgs + $bootDb + @("${sshTarget}:$remoteTmp/database/")) 'Upload bootstrap schema'
    $deploySh = Join-Path $serverDir "deploy.sh"
    if (-not (Test-Path $deploySh)) { throw "找不到 server\deploy.sh" }
    Invoke-Native $scpExe ($scpArgs + @($deploySh, "${sshTarget}:$remoteTmp/deploy.sh")) "上传 deploy.sh"

    $bootstrapCmd = @(
        "set -e",
        "sed -i 's/\r$//' $remoteTmp/deploy.sh $remoteTmp/database/install.sh",
        "chmod +x $remoteTmp/deploy.sh",
        "sudo -n bash $remoteTmp/deploy.sh $GamePort"
    ) -join "`n"

    Invoke-Native $sshExe ($sshArgs + @($sshTarget, $bootstrapCmd)) "首次部署（deploy.sh）"
    Write-Ok "首次部署完成"
    return
}

# 5. 覆盖远程源码，保留 accounts.txt / profiles.txt / update.txt。
$remoteLines = @(
    "set -e",
    "sudo -n mkdir -p $RemoteDir/include $RemoteDir/src",
    "sudo -n cp -f $remoteTmp/CMakeLists.txt $RemoteDir/CMakeLists.txt",
    "sudo -n cp -f $remoteTmp/include/*.h $RemoteDir/include/",
    "sudo -n cp -f $remoteTmp/src/*.cpp $RemoteDir/src/",
    "cd $RemoteDir",
    "if [ -f build/game_server ]; then sudo -n cp -f build/game_server build/game_server.prev; fi",
    "sudo -n -u llgame psql -X -v ON_ERROR_STOP=1 -d llgame -c 'SELECT version FROM schema_migrations' >/dev/null",
    "sudo -n cmake -S . -B build -DCMAKE_BUILD_TYPE=Release",
    'sudo -n cmake --build build -j$(nproc)'
)

if (-not $SkipRestart) {
    $remoteLines += @(
        "sudo -n -u llgame ./build/game_server --check-db",
        "sudo -n systemctl restart $ServiceName",
        "sleep 1",
        "sudo -n systemctl is-active --quiet $ServiceName",
        "sudo -n systemctl --no-pager --full status $ServiceName | head -n 20 || true",
        "sudo -n journalctl -u $ServiceName -n 20 --no-pager || true"
    )
}

$remoteCmd = $remoteLines -join "`n"
Invoke-Native $sshExe ($sshArgs + @($sshTarget, $remoteCmd)) "远程编译并重启服务"

Write-Host ""
Write-Ok "部署完成"
Write-Host "  客户端连接: $ServerHost`:$GamePort" -ForegroundColor DarkGray
Write-Host "  查看日志:   ssh $sshTarget 'sudo journalctl -u $ServiceName -f'" -ForegroundColor DarkGray
Write-Host "  存储: PostgreSQL llgame" -ForegroundColor DarkGray
