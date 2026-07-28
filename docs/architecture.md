# 架构说明

本文档说明 WinUpdateGuard 的模块边界、系统修改事务、恢复策略和安全约束。项目的首要原则不是“尽可能多地阻止更新”，而是让每一次修改都可以检查、记录和恢复。

## 设计目标

- 用户界面只暴露“关闭更新”和“开启更新”两个主要操作；
- 程序启动时只读取状态，不自动修改系统；
- 修改前保存服务、目录和文件的恢复信息；
- 任何删除动作必须有已验证的备份或明确的工具管理标记；
- 服务操作等待真实状态，不解析本地化命令行文本；
- 旧版状态没有可信快照时，只恢复能够确认的内容；
- 不引入账号、网络、授权、支付或遥测功能。

## 模块结构

```text
WinUpdateGuard.App
  WPF 界面、状态展示、进度记录、管理员清单
          |
          v
WinUpdateGuard.Core
  IUpdateController、状态模型、快照模型、状态判定
          |
          v
WinUpdateGuard.Windows
  WindowsUpdateController
    |- ServiceManager             Windows SCM API
    |- SecurityDescriptorService Win32 SDDL 与所有者恢复
    |- StateStore                 原子 JSON 快照
    |- CommandRunner              受控调用 takeown/icacls
    `- WindowsUpdatePaths         系统路径发现与边界
```

### WinUpdateGuard.App

- 创建并持有 `WindowsUpdateController`；
- 启动后调用 `InspectAsync()` 读取当前状态；
- 把控制器返回的进度和警告显示在“执行记录”中；
- 不直接修改服务、目录或 ACL；
- 通过管理员清单请求 `requireAdministrator`。

### WinUpdateGuard.Core

- 定义界面和 Windows 实现之间的操作接口；
- 保存服务、路径、操作结果和系统检查模型；
- 使用 `UpdateStateEvaluator` 根据服务状态、备份和拒绝规则判断整体状态；
- 不引用 WPF 或 Windows P/Invoke，纯逻辑可以独立测试。

### WinUpdateGuard.Windows

- 实现所有 Windows 专用操作；
- 使用 SCM API 查询、启动、停止服务和恢复启动类型；
- 保存完整 SDDL，而不是只记录单个 ACE；
- 用 SID 表示 Everyone、SYSTEM 和 Administrators，避免依赖系统显示语言；
- 只终止完整路径位于受信任 Windows UUS 根目录中的 `MoUsoCoreWorker.exe`。

## 状态检查

`InspectAsync()` 只执行读取：

1. 查询 `wuauserv` 启动类型和运行状态；
2. 检查活动快照；
3. 检查 Download 目录及已知备份目录；
4. 检查 Download 和 MoUso 文件是否包含 Everyone 拒绝规则；
5. 计算 Enabled、Disabled、PartiallyDisabled 或 Unknown 状态。

Enabled 表示没有本工具管理的阻断规则，不表示 `wuauserv` 此刻一定处于 Running。Windows 可以按需停止该服务。

## 关闭事务

关闭操作由单个 `SemaphoreSlim` 串行化，避免同一进程中重复执行关闭或开启。

1. 检查管理员权限和当前状态；
2. 拒绝覆盖已有活动快照；
3. 保存 `wuauserv` 和 `TrustedInstaller` 状态；
4. 保存 Download 与 MoUso 的所有者和完整 SDDL；
5. 使用临时文件和原子移动写入快照；
6. 尝试收紧状态目录 ACL；
7. 停止 `wuauserv`；
8. 把原 Download 移动到工具专用备份路径；
9. 创建新的受控 Download 目录并添加拒绝规则；
10. 停止受信任路径下的 MoUso 进程；
11. 对发现的 MoUso 文件添加受控拒绝规则；
12. 验证服务、Download 和 MoUso 阻断；
13. 把快照阶段标记为 Disabled。

第 5 步之后发生异常时，控制器会尝试自动回滚。失败快照不会静默删除，以便后续恢复和排查。

## 开启事务

1. 加载活动快照；
2. 把快照阶段标记为 Enabling；
3. 停止 `wuauserv`，避免文件恢复期间被占用；
4. 移除本工具管理的 MoUso 拒绝规则；
5. 恢复保存的 MoUso 所有者和完整 SDDL；
6. 验证当前 Download 确实是受控阻断目录；
7. 删除受控目录并把备份移动回原位置；
8. 恢复 Download 的原始 SDDL；
9. 恢复保存的服务启动类型；
10. 启动 `wuauserv`；
11. 验证 Download 和服务配置；
12. 把完成的快照归档到 `history`。

如果备份不存在，但原 Download 仍存在，程序不会删除该目录，只恢复能够确认的安全描述符并给出警告。如果当前 Download 不含本工具拒绝规则，程序会认为它可能已被其他程序替换，并停止删除操作。

## 快照持久化

活动快照路径：

```text
%ProgramData%\WinUpdateGuard\state.json
```

`StateStore` 的写入流程：

1. 在同一目录创建带随机名称的临时文件；
2. 使用 `WriteThrough` 写入 JSON；
3. 刷新文件内容；
4. 原子移动临时文件覆盖活动快照；
5. 在 finally 中清理残留临时文件。

恢复成功后，活动快照会移动到带 UTC 时间和随机标识的历史文件，避免覆盖既有记录。

## 目录安全约束

- 原 Download 只在备份路径不存在冲突时移动；
- 当前 Download 只在备份存在且目录仍含本工具拒绝规则时递归删除；
- 同时存在多个旧版备份目录时停止恢复，不猜测来源；
- 不删除无法证明由本工具创建或管理的目录；
- 不给 `C:\ProgramData\Microsoft\Windows\UUS` 永久授予宽泛完全控制；
- 所有者和 ACL 使用快照中的完整 SDDL 恢复。

## 旧版兼容恢复

旧版状态没有可信快照，无法恢复未知的原所有者和完整 ACL。兼容恢复只执行以下保守操作：

- 移除能够确认的 Everyone 拒绝 ACE；
- 只有一个备份候选时才恢复 Download；
- `wuauserv` 为 Disabled 时调整为 Manual；
- 启动 Windows Update 服务；
- 明确返回“带警告的成功”。

早期开发版快照 `%ProgramData%\Win11UpdateTool\state.json` 会在真正执行恢复时迁移并归档。

## 信任边界

- 程序只接受界面中的固定操作，不接受网络命令或外部脚本内容；
- `takeown.exe` 和 `icacls.exe` 使用 `Environment.SystemDirectory` 下的绝对路径；
- 命令参数通过 `ProcessStartInfo.ArgumentList` 传递，不拼接 shell 命令；
- MoUso 进程终止前必须验证可执行文件完整路径位于受信任根目录；
- 状态快照属于本机管理数据，不应上传到公开 Issue 或仓库。

## 非目标

- 不实现账号、登录、许可证校验、支付、广告或遥测；
- 不提供远程控制或局域网管理；
- 不修改注册表组策略和计划任务；
- 不承诺永久阻止所有未来 Windows Update 实现；
- 不在缺少快照时推测并重建未知历史权限。

## 测试边界

当前自动检查覆盖：

- 状态判定纯逻辑；
- 操作结果语义；
- 快照默认值；
- 本机服务、目录和安全描述符只读检查。

`1.0.0` 正式版已经完成 Windows 11 实机验证。后续修改系统操作时，必须重新执行以下实机回归：

- 完整关闭、检测和开启闭环；
- 每个事务步骤的故障注入和回滚；
- 不同 Windows 11 构建中的 UUS 路径差异；
- 旧版 `Downloadback` 和权限残留；
- 重启、服务占用和 Windows Update 正在运行时的行为。
