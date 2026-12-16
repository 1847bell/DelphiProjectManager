# Delphi Project Manager · Delphi 项目管理器

Windows 桌面工具，用于集中管理、配置和编译 Delphi 项目。界面使用中文，基于 C#、WinForms 和 .NET 10。

[源代码](https://github.com/1847bell/DelphiProjectManager) · [下载与发行说明](https://github.com/1847bell/DelphiProjectManager/releases) · [问题反馈](https://github.com/1847bell/DelphiProjectManager/issues) · [GPL-3.0 许可](LICENSE)

## 主要功能

- 按工作区扫描 `.dproj`、筛选项目并整理偏好。
- 按配置和平台管理版本号与输出路径，使用 Delphi XE7 编译并查看实时日志。
- 在 Git 仓库页查看分支和未提交文件，执行常用 Git 操作。
- 通过可选的本机 MCP 接口查询项目和发起编译。

## 程序截图

### 项目管理

![项目管理页，显示工作区、偏好、项目列表和编译设置](docs/screenshots/project-management.png)

### Git 仓库

![Git 仓库页，显示当前分支、其他分支和未提交文件](docs/screenshots/git-repository.png)

## 下载与安装

### 运行要求

- Windows x64。
- 运行程序需要 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。
- 编译项目需要自行安装 Delphi XE7 / BDS 15.0。使用 Git 功能需要 [Git for Windows](https://gitforwindows.org/) 并将 `git.exe` 加入 `PATH`。

### 安装步骤

1. 从 GitHub Releases 下载原生 WinForms 版 `DelphiBuilder-win-x64.zip`。TKCode.Arc 版附件为 `DelphiBuilder-TKCodeArc-win-x64.zip`，源码位于 `TKCodeArc` 分支。[GitHub Releases](https://github.com/1847bell/DelphiProjectManager/releases)
2. 将 ZIP 完整解压到可写目录，运行 `DelphiBuilder.exe`。

### 快速开始

1. 点击 **添加工作区**，选择包含 Delphi 项目的目录。
2. 在项目列表中选择项目，确认配置、平台、版本号和输出路径。
3. 如需修改版本或输出路径，编辑后点击 **保存修改**。
4. 点击 **设置**，确认 XE7 编译器和资源工具路径。
5. 点击 **编译**，在日志区查看进度和结果。

## 使用

### 工作区与项目过滤

1. 点击 **添加工作区** 并选择目录。程序会扫描该目录及其子目录中的 `.dproj` 文件。
2. 在项目列表上方输入名称筛选项目。匹配忽略大小写，搜索的文字须连续出现。
3. 项目文件有增减时，点击 **更新工作区文件**。点击 **移除** 可从程序中移除工作区，磁盘上的文件会保留。

### 工作区 Git

在 **Git仓库** 标签页选择已登记的工作区。`★` 表示当前分支。点击 **Fetch** 获取远端状态，**更新**列用 `↓2` 表示落后上游两个提交，用 `↑2` 表示领先两个提交。

- 点击分支行可切换分支、快进更新、提交、推送、合并或变基。快进更新以当前分支的上游为目标。合并和变基以选中的分支为目标，选中当前分支时使用它的上游。
- 有未提交文件时，可选择 **提交** 或 **贮藏并恢复**。提交会纳入当前仓库的全部更改，包括未跟踪文件。
- 右键文件可 **放弃更改**，切换分支时可 **放弃所有更改**。两种操作都需再次确认，会撤销相应的暂存及工作树更改，并删除相应的未跟踪文件。

### 设置项目的版本和输出路径

1. 在项目列表或偏好列表中选择项目，再选择配置和平台。这两个选项会成为该项目的当前编译目标。
2. 编辑版本号和输出路径，点击 **保存修改**。修改只写入当前配置和平台。

版本号可填写 1 至 4 段数字，每段范围为 `0–65535`。相对输出路径以 `.dproj` 所在目录为基准，`.` 表示项目目录。

### 偏好项目

在当前工作区的偏好列表中 **新建文件夹**，选中项目后点击 **添加偏好**。选中文件夹或项目可通过 **上移**、**下移**调整顺序。移除偏好会保留原项目文件。

### 编译与日志

1. 打开 **设置**，确认 XE7 编译器和资源工具路径。
2. 选好项目、配置和平台后点击 **编译**，在日志区查看输出和结果。
3. 需要中止时，点击 **取消编译**。

### 通过 MCP 让 AI 编译

1. 打开 **设置 → MCP**，勾选 **启用 MCP** 并保存设置。该选项默认关闭。
2. 点击 **复制 MCP 配置**，将配置合并到支持 `stdio` MCP 的客户端中，然后重新连接。
3. 保持主窗口运行，并在界面添加和扫描工作区。客户端可以查询已登记的项目并发起编译。

以下配置演示 `stdio` 调用方式，请使用设置页生成的实际路径。

```json
{
  "mcpServers": {
    "delphi-builder": {
      "command": "D:\\Tools\\DelphiBuilder\\DelphiBuilder.exe",
      "args": ["--mcp"]
    }
  }
}
```

| MCP 工具 | 参数与用途 |
| --- | --- |
| `list_projects` | 无参数；列出所有工作区已登记项目及 `projectId`、路径、当前配置/平台 |
| `get_project` | `projectId`；读取项目配置列表、版本、输出路径及警告 |
| `build_project` | `projectId`，可选 `configuration`、`platform`（`Win32` / `Win64`）、`rebuild`；编译并返回结果 |

- 未指定配置或平台时，编译使用该项目的当前目标和磁盘中已保存的 `.dproj`。有未保存的编辑或主窗口正忙时，请先在界面处理后重试。
- `build_project` 返回编译结果、退出码、日志和可用的产物路径。可从主窗口或 MCP 客户端取消编译。
- 接口只供本机当前 Windows 用户使用。移动程序目录后，请重新从设置页复制配置。

## 设置

| 选项 | 说明 |
| --- | --- |
| Delphi 版本 | 当前仅 XE7 / BDS 15.0 |
| Win32 编译器 | `DCC32.exe`；留空尝试自动发现 |
| Win64 编译器 | `DCC64.exe`；目标机器需实际安装此工具 |
| 环境脚本 | `rsvars.bat`；留空尝试从工具链发现 |
| 资源编译器 | `BRCC32.exe`；资源项目需要此工具 |
| 资源处理 | 创建/编译资源并同步版本信息，默认开启 |
| 启用 MCP | 默认关闭；允许同一 Windows 用户通过 stdio MCP 查询项目和编译，配置可在 MCP 页复制 |
| 输出路径历史数量 | 每项目保留 1–15 项，默认 5 |
| 输出编码 | 系统 ANSI 代码页、CP936、UTF-8 |
| 额外 DCC 参数 | **每行一个完整参数**，不按空格拆分；主源由程序添加 |
| 环境变量 | 在发现的 BDS 环境之后覆盖，变量名大小写不敏感 |

## 兼容性与限制

- 当前支持 Delphi XE7 / BDS 15.0。已验证 **Win32** 编译。Win64 需要 `DCC64.exe`，兼容性尚未完成验证。
- 编译直接调用 DCC。依赖 MSBuild 导入、自定义目标或编译事件的项目，请使用 Delphi IDE 或对应的 MSBuild 工具链。

## 数据、备份与升级

工作区、项目偏好、设置和历史记录保存在程序目录的 `delphi-builder.db`。工作区使用绝对路径，移动项目目录后请重新添加相应的工作区。

备份或升级前先退出程序，再复制 `delphi-builder.db`。升级时解压新版本覆盖应用文件，保留原数据库。

## 从源码构建

需要 Windows 和 .NET 10 SDK，在仓库根目录执行：

```sh
dotnet restore DelphiBuilder.slnx
dotnet build DelphiBuilder.slnx -c Release
dotnet test DelphiBuilder.Tests/DelphiBuilder.Tests.csproj -c Release --no-build
dotnet run --project DelphiBuilder/DelphiBuilder.csproj

dotnet publish DelphiBuilder/DelphiBuilder.csproj -c Release -p:PublishProfile=Portable
```

`Portable` 配置将发布文件写入 `artifacts/publish/DelphiBuilder-win-x64/`，运行时需要已安装的 .NET 10 Desktop Runtime。

## 版权与开源许可

**Copyright (C) 2026 AlexNiu**

本项目采用 **GPL-3.0-only**。第三方依赖和素材遵循各自的许可条款。[完整许可证](LICENSE) · [第三方许可与归属](THIRD-PARTY-NOTICES.txt)

## 问题反馈

报告问题时，请附上应用、Windows 和 Delphi 版本，以及复现步骤和相关日志。报告编译问题时，请同时注明配置和平台。提交前请移除日志中的敏感路径、凭据和业务信息。[GitHub Issues](https://github.com/1847bell/DelphiProjectManager/issues)
