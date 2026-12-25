# InputPilot

Windows 上按程序、网站和终端里的程序自动切换输入法状态。C# / .NET 10 / WinUI 3，不打包。功能见 `README.zh-CN.md`，命令、实现原理和已知限制见 `docs/development.md`，动手前先读。

## 结构

- `src/InputPilot.Core`：全部逻辑，不含界面。`Ime` 读写输入法状态，`Input` 键盘钩子、快捷键和英文标点，`Browser` 网址，`Terminal` 终端分屏，`Engine` 决定何时切换，`Config` 设置，`Update` 下载、校验和替换程序，`Languages` 界面文字。
- `src/InputPilot`：WinUI 界面、托盘和状态提示。
- `tests/InputPilot.Core.Tests`：单元测试。
- `tools/ImeProbe`、`tools/*.ps1`：实机测试和重启脚本。`tools/setup.iss` 是安装包。

## 在哪里能做什么

- 编译界面、实机测试和运行都需要一台登录着桌面的 Windows，并装有中文输入法。
- 云端 Linux 会话适合读代码、改逻辑和写单元测试。项目目标框架是 `net10.0-windows`，在 Linux 上编译要加 `-p:EnableWindowsTargeting=true` 并用 `-p:InputPilotBuildRoot=<目录>/` 指定输出位置。能编译 Core 和跑单元测试，其中 3 项依赖 Windows 会失败（读进程、读注册表、文件占用）；界面只能在 Windows 上编译。
- 没有在 Windows 上实机测过的改动，要在 PR 里写明"未实机测试"和需要跑哪几项。

## 改动时

- 涉及输入法、按键或标点的改动，单元测试和读回状态都不够，必须用 `ImeProbe` 真的打字验证。`docs/development.md` 里列出的做法都来自实测，改掉之前先重测。
- 实机测试会占用键盘焦点，一次只能跑一个，用 `tools/probe-all.ps1`，它会等电脑空闲。偶发失败要循环量出错率，不能重跑通过就算。
- 测试用单独的编译目录（`-p:InputPilotBuildRoot=...`）和设置目录（环境变量 `INPUTPILOT_DATA`），不要动正在使用的实例和它的设置。
- 改完用 `tools/relaunch.ps1` 编译，装到安装目录并重新启动。从 Claude 桌面应用里运行时，要在它的终端面板里执行，否则设置会写进应用的私有目录。
- 发布用 `tools/release.ps1`，发布前先问仓库所有者。
- 键盘钩子里不能做慢操作，不记录按键内容。
- `.ps1` 文件只用 ASCII。
- 界面文字不直接写在代码里：在 `src/InputPilot.Core/Languages/` 的每个 JSON 里各加一条，代码用 `Texts.Get("键")`，XAML 用 `{local:Text Key=键}`。
- `README.md` 是英文，`README.zh-CN.md` 是中文，改一份时同时改另一份。其他文档用中文。提交信息、PR 标题和 PR 说明用英文。界面文字、文档和提交信息都不用破折号，提交信息不加 AI 署名。
