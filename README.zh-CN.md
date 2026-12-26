<div align="center">

<img src="docs/images/logo.png" width="128" alt="InputPilot">

# InputPilot

在 Windows 上，为每个程序、网站和终端自动换到合适的输入法。

[English](README.md) · **简体中文**

</div>

![程序页](docs/images/apps-zh.png)

给编辑器、聊天窗口或常去的网站各设一次，以后切过去就能直接打字，不用先看输入法对不对。灵感来自 macOS 上的 [Input Source Pro](https://github.com/runjuu/InputSourcePro)。

## 功能

- **按程序切换**：例如编辑器用英文，聊天软件用中文。没有规则的程序默认恢复上次的状态。
- **按网站切换**：例如 github.com 用英文。可以带路径、只匹配一个域名或用正则表达式，地址栏可以单独设置。
- **按终端里的程序切换**：例如在 Windows Terminal 里运行 claude 时用中文，回到命令行用英文，标签和分屏都支持。
- **不和手动切换抢**：规则只在进入时生效一次，之后你手动切换就保持，离开再回来才重新套用。
- **英文标点**：可以按程序开启，中文状态下也打出英文标点。
- **快捷键**：切到指定状态、轮换、暂停或恢复。可以是组合键，也可以单按或双击左右 Ctrl、Shift、Alt。
- **状态提示**：切换时在光标旁短暂显示当前状态，位置、大小、文字和颜色都能改。
- **管理员模式**：可选，默认关闭。打开后，规则对以管理员身份运行的窗口也有效。
- **其他**：同一语言的多个输入法可以分别指定，规则和设置可以导出和导入，界面有简体中文和英文。

## 安装

需要 64 位的 Windows 10 2004 或更新版本，不需要管理员权限（管理员模式除外）。

在 [Releases](https://github.com/shuiandy/InputPilot/releases/latest) 下载 `InputPilot-Setup-<版本>.exe` 并运行。同一页的 zip 和 `update.json` 是给自动更新用的，不用下载。

程序没有购买代码签名证书，Windows 可能提示"Windows 已保护你的电脑"，点"更多信息"再点"仍要运行"。

开着[智能应用控制](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)的 Windows 11 电脑可能会因此拦下 InputPilot，Windows 不能只为某一个程序放行。

之后会自动更新：在后台下载，核对签名后等电脑空闲时安装，新版本启动失败会换回旧版本。可以在设置里关掉。

**卸载**：在 Windows 设置的"已安装的应用"里卸载 InputPilot，会问你要不要同时删除设置和日志。

## 支持的输入法

支持多种中文输入法，包括微信输入法、微软拼音、微软五笔、搜狗、小狼毫（Rime）、百度和豆包，也支持微软韩文的韩文和英文切换。遇到问题请提 [issue](https://github.com/shuiandy/InputPilot/issues)，写上输入法的名称和版本。

## 隐私

- 键盘钩子只在用到英文标点、单按修饰键的快捷键或豆包时安装，不记录按键。
- 网址和终端内容只在本机内存里用来匹配规则，不保存，也不上传。
- 唯一的联网是到 GitHub 检查和下载更新。

## 已知限制

- 以管理员身份运行的窗口不接受普通程序的控制，要在设置里打开管理员模式，规则才对它们有效。
- WSL 和 SSH 里面的程序认不出来；不支持 VS Code 等内置终端和传统控制台窗口（conhost）。
- 微软日文输入法只在"以前版本的 Microsoft IME"上测过假名和英文切换，Windows 11 默认的新版还没有测过。
- 不支持讯飞输入法，它不报告中英文状态，也不接受切换。
- 同一语言的多个键盘布局（如美式和 Dvorak）不能分别指定。

各输入法的细节和更多限制见[开发文档](docs/development.md#已知限制)。

## 编译

需要 Windows 和 .NET 10 SDK。

    dotnet build src\InputPilot -c Release   # 输出在 artifacts\
    dotnet test tests\InputPilot.Core.Tests

实现原理、实机测试、发布和添加语言的方法见[开发文档](docs/development.md)。欢迎提 PR。

## 许可证

[MIT](LICENSE)。发布包里的第三方组件见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
