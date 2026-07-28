# WinUpdateGuard

[简体中文](README.md) | [English](README.en.md)

> Safe to pause. Easy to restore.

WinUpdateGuard 是一个面向 Windows 11 的开源自动更新控制工具。它提供两个明确的操作：关闭自动更新，以及按恢复快照重新开启自动更新。

项目使用 C#、.NET 10 和 WPF 编写，不需要账号、登录、付费模块或网络服务。仓库不包含原商业 EXE、Lenovo DLL、支付接口或原软件图片资源。

> [!IMPORTANT]
> 当前正式版本为 `1.0.0`，已经完成 Windows 11 实机验证。工具会修改 Windows Update 服务、系统目录和文件权限，使用前仍应完整阅读操作与恢复说明。

## 文档导航

- [功能概览](#功能概览)
- [软件截图](#软件截图)
- [快速开始](#快速开始)
- [关闭 Windows 11 自动更新](#关闭-windows-11-自动更新)
- [开启 Windows 11 自动更新](#开启-windows-11-自动更新)
- [故障处理](#故障处理)
- [构建和测试](#构建和测试)
- [发布前检查](#发布前检查)

## 功能概览

- 启动时只读检查 Windows Update 服务、下载目录、恢复快照和文件权限；
- 关闭前保存服务启动类型、运行状态、目录和文件的完整安全描述符；
- 停止 `wuauserv`，备份并阻断 `SoftwareDistribution\Download`；
- 只处理受信任系统路径下的 `MoUsoCoreWorker.exe`；
- 操作失败时尝试按快照自动回滚；
- 开启时恢复原目录、所有者、DACL 和服务启动类型；
- 识别并保守修复旧版工具留下的 `Downloadback` 和 Everyone 拒绝规则；
- 全程在界面中显示执行步骤、警告和错误信息。

## 软件截图

### 自动更新已关闭

![WinUpdateGuard 自动更新已关闭界面](docs/images/winupdateguard-disabled.png)

关闭完成后，界面会显示“自动更新已关闭”，并在执行记录中列出 Download 目录和 MoUso 文件的阻断状态。

### 自动更新已开启

![WinUpdateGuard 自动更新已开启界面](docs/images/winupdateguard-enabled.png)

恢复完成后，界面会显示“自动更新已开启”，执行记录会列出服务配置恢复、开启结果验证和快照归档状态。

### Windows 更新阻断效果

![关闭自动更新后的 Windows 更新页面](docs/images/windows-update-blocked.png)

在本次实机验证中，关闭自动更新后，Windows 设置的更新页面显示无法继续检查更新。重新开启自动更新并完成恢复后，可再次使用 Windows Update。

## 使用前须知

1. 本工具需要管理员权限，启动时会显示 Windows UAC 提示。
2. 关闭 Windows Update 会降低系统及时获得安全修复的能力，请自行评估风险。
3. 关闭成功后，不要手工删除 `%ProgramData%\WinUpdateGuard\state.json` 或 Windows Update 下载目录旁的备份目录。
4. 删除 WinUpdateGuard EXE 不会自动恢复 Windows Update。卸载或删除工具前，必须先在界面中执行“开启 Win11 系统自动更新”。
5. 当前发布文件未签名时，Windows SmartScreen 可能显示未知发布者。请先核对 SHA-256，不要关闭系统安全功能来绕过来源检查。
6. 首次使用前请完整阅读关闭、开启和故障处理步骤，并保留有效恢复快照。

## 快速开始

### 1. 下载发布文件

从项目的 GitHub Releases 页面下载同一版本的两个文件：

```text
WinUpdateGuard.exe
SHA256SUMS.txt
```

`WinUpdateGuard.exe` 是自包含的 Windows x64 单文件程序，正常使用不需要另外安装 .NET Runtime。

### 2. 校验文件完整性

在下载目录打开 PowerShell，计算 EXE 的 SHA-256：

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\WinUpdateGuard.exe).Hash
```

查看发布者提供的校验值：

```powershell
Get-Content -LiteralPath .\SHA256SUMS.txt
```

两个 SHA-256 必须完全一致。校验不一致时不要运行文件，应重新下载并检查 Release 来源。

### 3. 启动程序

双击 `WinUpdateGuard.exe`，或在 PowerShell 中运行：

```powershell
.\WinUpdateGuard.exe
```

确认 UAC 提示后，程序会先执行只读检查，不会因为启动程序就自动关闭或开启更新。

### 4. 理解状态提示

| 界面状态 | 含义 | 建议操作 |
| --- | --- | --- |
| 自动更新已开启 | 未检测到本工具管理的阻断规则 | 可以执行关闭操作 |
| 自动更新已关闭 | 找到有效快照和完整阻断状态 | 需要恢复时点击开启 |
| 自动更新已关闭 · 旧版状态 | 检测到旧版拒绝规则，但没有可靠快照 | 点击开启执行保守修复，并仔细查看警告 |
| 更新配置不完整 | 只检测到部分服务、目录或 ACL 阻断 | 先点击开启恢复，再重新检测 |
| 更新状态未知 | 服务或文件权限无法可靠读取 | 不要反复操作，先查看执行记录 |

“自动更新已开启”表示没有检测到 WinUpdateGuard 管理的阻断规则，不代表 `wuauserv` 在检查时一定处于 Running。Windows 可以按需停止或启动该服务。

## 关闭 Windows 11 自动更新

1. 启动程序并等待状态检测完成。
2. 确认界面没有显示“更新配置不完整”或“更新状态未知”。
3. 点击“关闭 Win11 系统自动更新”。
4. 等待进度完成，不要中途强制结束程序或重启电脑。
5. 查看“执行记录”，确认最终结果为“操作完成”。
6. 点击“重新检测”，确认状态显示为“自动更新已关闭”。

关闭过程中，程序会依次：

1. 保存 `wuauserv` 和 `TrustedInstaller` 的启动类型及运行状态；
2. 保存 Download 目录和 MoUso 文件的安全描述符；
3. 原子写入恢复快照；
4. 停止 Windows Update 服务；
5. 将原 Download 目录移动到工具专用备份目录；
6. 创建受控的 Download 阻断目录；
7. 停止路径经过校验的 `MoUsoCoreWorker.exe`；
8. 添加明确的 Everyone 拒绝规则；
9. 验证服务和文件阻断是否真正生效。

如果第 3 步之后发生异常，程序会尝试按照已保存的快照自动回滚，并保留失败快照供排查。

## 开启 Windows 11 自动更新

1. 启动程序并等待状态检测完成。
2. 点击“开启 Win11 系统自动更新”。
3. 等待目录、权限和服务恢复完成。
4. 查看“执行记录”中的警告或失败信息。
5. 点击“重新检测”，确认不再存在 Download 或 MoUso 拒绝规则。

开启过程中，程序会依次：

1. 读取并标记活动恢复快照；
2. 暂时停止 `wuauserv`，避免恢复期间文件被占用；
3. 移除本工具添加的拒绝规则；
4. 恢复保存的 MoUso 所有者和完整 SDDL；
5. 删除经过确认的阻断目录，并把备份 Download 移回原位置；
6. 恢复服务启动类型并启动 Windows Update；
7. 验证恢复结果；
8. 将已完成的快照移动到 `history` 目录。

## 卸载或删除程序

WinUpdateGuard 是单文件程序，不需要安装器。删除程序前必须完成以下检查：

1. 在界面中执行“开启 Win11 系统自动更新”；
2. 点击“重新检测”，确认没有活动快照和受控阻断状态；
3. 确认 Windows Update 下载目录已经恢复；
4. 再删除 `WinUpdateGuard.exe`。

如果开启操作失败，不要先删除 EXE、状态快照或备份目录。保留现场信息，按照“故障处理”章节排查。

## 恢复快照

活动快照保存在：

```text
%ProgramData%\WinUpdateGuard\state.json
```

界面中的“打开状态目录”可以直接打开该位置。快照包含恢复服务启动类型、Download 目录和文件安全描述符所需的信息。

工具会尝试将状态目录 ACL 收紧为仅 `SYSTEM` 和 `Administrators` 可修改。如果收紧失败，执行记录会明确警告，发布前应验证目录权限。开启成功后，活动快照会移动到：

```text
%ProgramData%\WinUpdateGuard\history\
```

如果检测到早期开发版 `%ProgramData%\Win11UpdateTool\state.json`，程序会在真正执行恢复时迁移并归档旧快照。`Download.win-update-tool.backup` 也会作为旧版备份名继续识别。

## 旧版工具状态

没有 WinUpdateGuard 快照，但检测到以下任一状态时，会标记为旧版状态：

- `SoftwareDistribution\Downloadback` 存在；
- Download 目录包含 Everyone 拒绝规则；
- `MoUsoCoreWorker.exe` 包含 Everyone 拒绝规则。

点击开启后，程序只移除能够确认的拒绝规则，并在条件安全时恢复 `Downloadback`。旧工具没有保存原始 SDDL，因此 WinUpdateGuard 无法凭空还原未知的历史所有者和权限，最终结果会明确显示警告。

## 故障处理

### 显示“存在未完成的状态快照”

不要重复执行关闭操作。先点击“开启 Win11 系统自动更新”，让程序使用现有快照恢复系统。

### 显示“更新配置不完整”

说明服务、Download、备份目录或 MoUso 权限只恢复了一部分。先执行开启操作，再点击“重新检测”。如果仍然失败，保留状态快照和完整执行记录。

### 提示备份目录已经存在

程序会停止操作，避免覆盖已有数据。不要直接删除以下目录，应先确认它来自哪次操作：

```text
Downloadback
Download.win-update-tool.backup
Download.win-update-guard.backup
```

如果同时存在多个备份目录，程序不会猜测恢复来源，需要人工检查。

### 服务启动或停止超时

Windows Update 可能正在执行任务或被其他系统组件占用。不要连续点击按钮。记录错误信息，等待系统任务结束或重启后先执行“重新检测”。

### ACL、所有者或安全描述符操作失败

确认程序以管理员权限运行。不要手工删除状态快照、Download 目录或备份目录。执行“开启”仍失败时，请保留错误代码，并按照 [安全策略](SECURITY.md) 中的要求删除个人信息后报告。

### Windows SmartScreen 提示未知发布者

当前正式版成品尚未签名。应从项目 Release 下载并核对 SHA-256；后续具备代码签名条件时，应使用项目自己的证书签名，不建议通过关闭 SmartScreen 解决来源问题。

## 项目不会做什么

- 不连接远程服务器，不上传遥测、状态快照或设备信息；
- 不包含账号、登录、授权码、支付、发票或广告模块；
- 不接收来自网络的命令、路径或脚本；
- 不修改注册表策略或计划任务；
- 不向 UUS 目录永久授予 Everyone 或普通 Users 完全控制；
- 不在没有快照或明确旧版特征时猜测原始权限。

## 工程结构

```text
src/
  WinUpdateGuard.App/       WPF 界面、管理员清单
  WinUpdateGuard.Core/      状态模型、操作接口、状态判定
  WinUpdateGuard.Windows/   服务、SDDL、目录和更新操作实现
tests/
  WinUpdateGuard.Tests/             无第三方测试框架的纯逻辑检查
  WinUpdateGuard.ReadOnlyChecks/    只读 Windows 集成检查
docs/
  architecture.md           架构、事务和恢复设计
build.ps1                   还原、构建、测试和发布脚本
test-readonly.ps1           本机只读检查入口
```

详细设计参见 [架构说明](docs/architecture.md)。

## 开发环境

- Windows 11 x64
- .NET 10 SDK
- PowerShell 5.1 或更高版本

仓库使用 `global.json` 固定 SDK 功能带。本机没有系统级 SDK 时，可以把 SDK 安装到 `%USERPROFILE%\.dotnet`，构建脚本会优先使用该位置。

## 构建和测试

在仓库根目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

该脚本会依次执行：

1. `dotnet restore`；
2. Release 构建；
3. `WinUpdateGuard.Tests` 纯逻辑检查。

只读取本机服务、目录和安全描述符的集成检查：

```powershell
powershell -ExecutionPolicy Bypass -File .\test-readonly.ps1
```

只读检查不会执行关闭或开启，但仍建议在受控测试环境运行并检查输出。

## 生成发布文件

执行自包含 Windows x64 发布：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Publish
```

输出文件：

```text
artifacts\win-x64\WinUpdateGuard.exe
artifacts\win-x64\SHA256SUMS.txt
```

`artifacts/`、`bin/` 和 `obj/` 不进入源码仓库。`WinUpdateGuard.exe` 超过 GitHub 普通仓库单文件限制时，应与 `SHA256SUMS.txt` 一起作为 GitHub Release 资产上传。

## 发布前检查

- 在目标 Windows 11 构建上验证只读检查；
- 在目标 Windows 11 实机上完整验证关闭、重复检测、开启和失败回滚；
- 验证旧版 `Downloadback` 和 Everyone 拒绝规则的保守恢复；
- 确认仓库中没有 `%ProgramData%\WinUpdateGuard` 状态文件；
- 重新生成并核对 `SHA256SUMS.txt`；
- 使用项目自己的代码签名证书签名正式 EXE；
- 确认版本号、Release 标签、EXE 文件版本和文档一致。

## 参与开发

提交修改时应保持系统操作可检查、可回滚，并优先补充不修改系统的自动化测试。涉及新的服务、目录、ACL、注册表或计划任务操作时，必须同时提供状态快照设计、恢复路径和 Windows 11 实机验证记录。

安全问题请遵循 [安全策略](SECURITY.md)，不要在公开 Issue 中粘贴利用细节、状态快照或未脱敏的本机路径。

## 许可证

本项目使用 [MIT License](LICENSE)。公开发布前，请确认你有权以 MIT 条款发布仓库中的全部源码和文档。
