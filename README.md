<div align="center">

<img src="docs/images/logo.png" width="128" alt="InputPilot">

# InputPilot

Windows 上按程序、网站和终端里的程序自动切换输入法中英文状态。

**简体中文** · [English](README.en.md)

</div>

![程序页](docs/images/apps-zh.png)

写代码时是英文，切到聊天窗口就是中文，不用再按 Shift 试。思路来自 macOS 的 [Input Source Pro](https://github.com/runjuu/InputSourcePro)。

## 功能

- **按程序切换**：例如编辑器用英文，聊天软件用中文。没有规则的程序默认恢复上次的状态。
- **按网站切换**：例如 github.com 用英文。可以带路径、只匹配一个域名或用正则表达式，地址栏可以单独设置。
- **按终端里的程序切换**：例如在 Windows Terminal 里运行 claude 时用中文，回到命令行用英文，标签和分屏都支持。
- **不和手动切换抢**：规则只在进入时生效一次，之后你手动切换就保持，离开再回来才重新套用。
- **英文标点**：可以按程序开启，中文状态下也打出英文标点。
- **快捷键**：切到指定状态、轮换、暂停或恢复。可以是组合键，也可以单按或双击左右 Ctrl、Shift、Alt。
- **状态提示**：切换时在光标旁短暂显示当前状态，位置、大小、文字和颜色都能改。
- **其他**：同一语言的多个输入法可以分别指定，规则和设置可以导出和导入，界面有简体中文和英文。

## 安装

需要 64 位的 Windows 10 2004 或更新版本，不需要管理员权限。

1. 在 [Releases](https://github.com/shuiandy/InputPilot/releases/latest) 下载 `InputPilot-<版本>.zip` 并解压到一个新文件夹。
2. 在这个文件夹里打开终端，运行 `.\InputPilot.exe --install`。它会装到 `%LOCALAPPDATA%\Programs\InputPilot` 并启动，解压出来的文件夹之后可以删除。

程序没有购买代码签名证书，Windows 可能提示"Windows 已保护你的电脑"，点"更多信息"再点"仍要运行"。

之后会自动更新：在后台下载，核对签名后等电脑空闲时安装，新版本启动失败会换回旧版本。可以在设置里关掉。

**卸载**：在设置里关掉"开机时启动"，从托盘图标退出，再删除 `%LOCALAPPDATA%\Programs\InputPilot` 和 `%LOCALAPPDATA%\InputPilot`（设置和日志）。

## 支持的输入法

| 输入法 | 实测版本 | 说明 |
|---|---|---|
| 微信输入法 | 3.0.4 | |
| 微软拼音 | Windows 自带 | |
| 微软五笔 | Windows 自带 | 只测过切换 |
| 搜狗 | 16.11 | 只在 Windows 沙盒里测过 |
| 小狼毫（Rime） | 0.18.0 | 只在 Windows 沙盒里测过 |
| 百度 | 6.2.1 | 只在 Windows 沙盒里测过；单按 Alt 的快捷键无效 |
| 豆包 | 1.2.1 | 只在 Windows 沙盒里测过；有时要替你按一次 Shift 才能切回中文 |
| 讯飞 | | 不支持，它不报告状态也不接受切换 |

其他中文输入法按通用方式处理，没有实测。浏览器测过 Chrome、Edge 和 Firefox。

## 隐私

- 键盘钩子只在用到英文标点、单按修饰键的快捷键或豆包时安装，不记录按键。
- 网址和终端内容只在本机内存里用来匹配规则，不保存，也不上传。
- 唯一的联网是到 GitHub 检查和下载更新。

## 已知限制

- 以管理员身份运行的窗口不接受普通程序的控制，规则对它们无效。
- WSL 和 SSH 里面的程序认不出来；不支持 VS Code 等内置终端和传统控制台窗口（conhost）。
- 同一语言的多个键盘布局（如美式和 Dvorak）不能分别指定。

各输入法的细节和更多限制见[开发文档](docs/development.md#已知限制)。

## 编译

需要 Windows 和 .NET 10 SDK。

    dotnet build src\InputPilot -c Release   # 输出在 artifacts\
    dotnet test tests\InputPilot.Core.Tests

实现原理、实机测试、发布和添加语言的方法见[开发文档](docs/development.md)。欢迎提 issue 和 PR，报告输入法问题时请写上输入法的名称和版本。

## 许可证

[MIT](LICENSE)。发布包里的第三方组件见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
