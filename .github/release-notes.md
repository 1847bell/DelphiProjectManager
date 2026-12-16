## Delphi 项目管理器

### v1.2.0 更新

- 新增独立的 TKCode.Arc（Avalonia）版，缩小界面字体、表格行高和留白。同样大小的窗口可显示更多项目、分支、未提交文件和日志。
- 原生 WinForms 版继续从 `main` 分支提供。两个版本均包含项目管理、Git 仓库和可选的 MCP 接口。

### 两个版本共有的功能

- 主窗口分为 **项目管理** 和 **Git仓库** 两个标签页。Git 页显示本地分支、与上游相差的提交数和当前未提交的文件。
- Git 仓库页支持 Fetch、快进更新、切换分支、提交、推送、合并和变基。使用前请安装 Git for Windows，并将 `git.exe` 加入 PATH。
- 有未提交文件时可提交或贮藏后恢复。右键可放弃单个文件的更改，切换分支时可放弃全部更改。这两种放弃操作都需要再次确认。
- **偏好项目树**一次最多展开一个文件夹。打开另一个时，当前文件夹自动收起。
- **可选 MCP 接口**可在 **设置 → MCP** 中启用。复制客户端配置后，AI 客户端可查询已登记项目和项目详情，并按配置和平台发起编译。日志实时显示在主窗口，也可从主窗口取消编译。
- MCP 默认关闭。启用后，接口仅供同一 Windows 用户在本机使用。通过 MCP 编译会使用已保存的项目设置，有未保存修改时会提示先在界面处理。

### 下载与运行

| 版本 | 附件 | 运行要求 | 源码分支 |
| --- | --- | --- | --- |
| 原生 WinForms | `DelphiBuilder-win-x64.zip` | [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0/runtime) | `main` |
| TKCode.Arc（Avalonia） | `DelphiBuilder-TKCodeArc-win-x64.zip` | [.NET 10 Runtime x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0/runtime) | `TKCodeArc` |

下载所需版本，将 ZIP 完整解压到可写目录后运行 `DelphiBuilder.exe`。同时使用两个版本时，请解压到不同目录。编译功能需要自行安装 Delphi XE7 / BDS 15.0。

ZIP 不包含 .NET 运行时或用户数据库。升级前退出程序并备份 `delphi-builder.db`，覆盖应用文件时保留该数据库。

兼容性：已验证 Delphi XE7 / BDS 15.0 的 **Win32 编译**。Win64 目标需要 `DCC64.exe`，兼容性尚未完成验证；其他 Delphi 版本暂不支持。

### 源码与许可

Copyright (C) 2026 AlexNiu。项目采用 **GPL-3.0-only**，完整许可证随 ZIP 一并提供；软件不附带担保。第三方依赖和素材保留其各自权利，MIT/Apache-2.0 许可和素材归属见随包分发的 `THIRD-PARTY-NOTICES.txt`。

[WinForms 源码与说明](https://github.com/1847bell/DelphiProjectManager/tree/main) · [TKCode.Arc 源码与说明](https://github.com/1847bell/DelphiProjectManager/tree/TKCodeArc) · [GPLv3 全文](https://github.com/1847bell/DelphiProjectManager/blob/main/LICENSE)
