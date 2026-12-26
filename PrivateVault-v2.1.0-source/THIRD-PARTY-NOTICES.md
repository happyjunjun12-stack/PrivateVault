# 第三方依赖与声明

| 组件 | 用途与许可 |
| --- | --- |
| VeraCrypt | 使用者自行获得并安装的外部程序。项目未附带其 EXE、驱动或商标图标。VeraCrypt 本身采用 Apache 2.0 和 TrueCrypt 3.0 等上游许可，详见官方许可证。 |
| VeraCrypt 驱动接口 | Windows 只读查询所用的接口常量和数据布局参照 VeraCrypt 1.26.31 的 Apidrvr.h。项目使用独立 C# P/Invoke 代码；未移植密码、加密或驱动实现。 |
| .NET 10 / Windows Desktop / WinForms | 框架依赖。自包含包含 Microsoft 的运行时与宿主组件。项目 MIT 许可不替代这些组件的许可，发布物随附 NuGet 包内的原版许可证及第三方声明。 |
| NuGet / SDK | 项目无显式 PackageReference；构建可自动还原 SDK 运行时包和 Microsoft.NET.ILLink.Tasks 10.0.11 构建依赖。ILLink 是构建组件，项目未开启 trimming，也不把工具当作应用组件分发。 |
| Windows 字体与界面资源 | 使用系统自带 Segoe UI、Segoe MDL2 Assets 及字体回退；项目不附带这些字体文件。 |

- [VeraCrypt 许可](https://veracrypt.io/en/VeraCrypt%20License.html)
- [VeraCrypt 1.26.31 驱动接口定义](https://github.com/veracrypt/VeraCrypt/blob/VeraCrypt_1.26.31/src/Common/Apidrvr.h)
- [.NET 许可说明](https://github.com/dotnet/core/blob/main/license-information.md)
- [Windows Forms 许可](https://github.com/dotnet/winforms/blob/main/LICENSE.TXT)
