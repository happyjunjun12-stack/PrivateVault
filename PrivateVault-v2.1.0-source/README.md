# PrivateVault · 私人保险箱

PrivateVault 是一个 Windows 桌面工具，用来管理本机 VeraCrypt 文件容器。解密、认证与实际挂载均由单独安装的 VeraCrypt 执行。本项目不实现密码算法、不附带 VeraCrypt，也不隶属于或代表 VeraCrypt 官方。

**English:** PrivateVault is a Windows WinForms front end for an independently installed copy of VeraCrypt. It manages one local file container, offers idle locking and cautious crash recovery, and does not implement encryption itself.

![PrivateVault 主窗口，使用虚构容器名称和模拟状态](docs/main-window.png)

## 功能

- 原生 VeraCrypt 密码窗口、手动解锁与非强制锁定。
- 默认闲置 5 分钟锁定，托盘操作和安全退出拦截。
- 使用 Windows 盘符映射与 VeraCrypt 驱动身份核验。异常退出后重新核实，符合条件时仍需手动确认。
- 密码修改入口提供操作指引并打开 VeraCrypt。密码与结果均由 VeraCrypt 管理。

## 安装和使用

1. 准备 Windows 11 x64，从 [VeraCrypt 官网](https://veracrypt.io/en/Downloads.html) 安装并验证其来源。卷身份查询以 1.26.31 的驱动接口为基线；实际接口不兼容时按归属未知处理。
2. 按 [编译说明](BUILD.md) 生成 Windows x64 自包含程序，运行生成的 PrivateVault.exe。
3. 确认 O: 空闲。首次启动时选择安装好的 VeraCrypt.exe，然后选择已有的本地文件容器。程序不会创建容器。公开版固定使用 O:，容器须放在其他本地盘上。
4. 点击「解锁保险箱」，仅在 VeraCrypt 输入密码。关闭占用卷的应用后点击「立即锁定」。在「安全设置」修改闲置时间。
5. 若需更换配置，先安全退出，然后在 PowerShell 执行 .\PrivateVault.exe --configure。程序仅在 O: 已确认空闲时允许进入配置流程。

配置保存到 %LOCALAPPDATA%\PrivateVaultOpenSource。目录含路径配置、闲置设置、恢复记录和事件日志，不含密码。profile.example.json 使用虚构路径。请勿上传本地配置、卷、日志或真实卷截图。请避免多个工具同时管理 O:。

## 架构与编译

C#、.NET 10、WinForms。VaultForm/VaultTheme 管理界面，VaultController 管理状态，VeraCrypt.cs 调用外部程序和只读驱动查询，RecoveryStore 写入状态记录，VaultProfile 管理首次配置。请安装 .NET 10 SDK，然后参见 [编译说明](BUILD.md)。

## 常见问题

- **O: 被占用或归属未知**：用 VeraCrypt 或 Windows 核实该盘的来源。程序拒绝卸载归属未确认的卷。
- **文件占用导致锁定失败**：关闭应用和资源管理器标签页后重试。不要强制卸载正在写入的卷。
- **原窗口异常退出**：重新启动并复查。确认实际容器路径后才使用恢复锁定。
- **VeraCrypt 被移动**：在 O: 空闲后使用 --configure 重新选择可信的 VeraCrypt.exe。
- **修改密码**：通过软件引导打开 VeraCrypt 主程序，选定已卸载的容器，并使用 VeraCrypt 的「更改卷密码」。

## 安全、许可证与免责声明

缓存清理由 VeraCrypt 执行，作用于该驱动中的共享密码缓存。身份检查和外部卸载是两个步骤，请勿同时用其他程序替换 O: 映射。挂载状态下，拥有相应 Windows 权限的程序可以访问卷内容。此工具未经过独立安全审计，默认不提供任何安全保证或适用性担保。

项目代码采用 [MIT License](LICENSE)。外部依赖及运行时继续遵循各自许可证，见 [第三方声明](THIRD-PARTY-NOTICES.md)。漏洞报告见 [安全政策](SECURITY.md)。

