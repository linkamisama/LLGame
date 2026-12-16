---
name: llclient-submit
description: 当用户在 LLClient 项目明确要求“一键提交”或要求本地打包并同步 GitHub 和游戏服务器时使用。执行 Windows 客户端构建、Git 分支提交推送和 llgame 服务端编译部署。咨询流程、仅提交、仅打包或只改代码时按用户限定的范围操作。
---

# LLClient 一键提交

从 `D:\LLClient` 工作，先读根目录 AGENTS.md。用户明确说“一键提交”即要求执行下述三个步骤，向用户说明重启期间玩家会短暂断线。按用户当次要求缩小范围。不要把讨论触发词或编写说明视为发布指令。

1. 核对 Git 分支、状态、暂存区、未推送的历史和 origin。仅向 `https://github.com/linkamisama/LLGame.git` 推当前工作分支，若在 main 则先建 fix/ 或 feat/ 分支。按本次任务列出文件并暂存，含必要的 Unity .meta。保留无关改动，避免把个人文件、账号数据、工具安装目录、构建产物或密钥加入提交。若已有无关暂存，使用独立临时索引保留原暂存内容。检查 `git diff --cached --check`。默认保持源码版本，不自动写标签或创建 GitHub Release。
2. 在仓库根目录运行 `pwsh -NoProfile -File .agents/skills/llclient-submit/scripts/BuildClient.ps1`。脚本按 Git 暂存树导出独立项目，用项目对应版本的 Unity 打包 SampleScene，输出到 `D:\LLClient\LocalBuild\LLClient.exe`。构建通过后直接替换根目录中的客户端文件，保留 MapQA 和其他本地文件，不在 LocalBuild 下创建版本子目录。旧的 `_buildsrc` 可能过期。核对本次日志、result.json、版本和文件。同时在根目录用现有 CMake 工具链编译 server，可用 `build.bat` 或已有的独立 CMake 构建目录。失败先定位修复，若客户端输入变化则重新打包。
3. 确认结果中的 Tree 仍与 `git write-tree` 相同。按本次改动写提交说明并提交，若无差异且有待推送提交则复用。确认 HEAD 的树与构建一致，使用 `git push -u origin HEAD:refs/heads/<当前分支>`，再用 `git ls-remote --heads origin refs/heads/<当前分支>` 核对提交哈希。不要强推、覆盖 main、推送无关标签。连接中断后先核验远端是否已收到。
4. 检查实际部署的 server/CMakeLists.txt、include/*.h、src/*.cpp 和部署脚本与本次提交一致，排除未跟踪源码。仅用 `pwsh -NoProfile -File server/deploy_server.ps1 -SkipLocalBuild` 将已在本地编译通过的服务端部署至 `ubuntu@106.52.75.214` 的 `/opt/LLGame`。保留账号、存档及更新配置。远端编译成功才重启 llgame。核验服务 active 和游戏端口 9000 的监听，必要时用只读 SSH 检查。结果不明时先查看状态，避免重复重启。
5. 某一步被外部权限或网络阻断时保留已完成结果，继续不依赖该步骤且已获授权的工作。重试时优先复用已验证的构建和提交。报告本地 exe 位置及版本、GitHub 分支与提交链接、线上服务状态和未完成项。
