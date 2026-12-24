# InputPilot

Windows 上按程序和网站自动切换输入法中英文状态的小工具，思路来自 macOS 的 [Input Source Pro](https://github.com/runjuu/InputSourcePro)。

## 功能

- **按程序切换**：例如终端用英文，聊天软件用中文。
- **按网站切换**：例如 github.com 用英文；可以带路径，更具体的规则优先。地址栏可以单独设置。
- **不和手动切换抢**：规则只在进入程序或网站时生效一次，之后你手动切换就保持，离开再回来才重新套用。
- **没有规则的程序**：默认恢复上次在那里的状态，也可以改成固定状态或不处理。
- **按终端里的程序切换**：例如运行 claude 时用中文，回到命令行用英文。
- **英文标点**：可以按程序开启，中文状态下也打出英文标点。正在打拼音时会先上屏再打标点。
- **快捷键**：切到中文、英文、英文键盘，暂停或恢复自动切换。默认都没有设置，至少要两个修饰键。
- **状态提示**：切换时在光标旁短暂显示"中"、"英"或"EN"。

三种状态：中文；英文（中文输入法里的英文模式）；英文键盘（切到英文键盘布局）。

## 编译和运行

需要 .NET 10 SDK。编译输出在仓库外的 `%USERPROFILE%\ClaudeOutputs-local\build\InputPilot\`。

    pwsh tools\relaunch.ps1                  # 编译 Release 并替换正在运行的实例
    dotnet test tests\InputPilot.Core.Tests  # 单元测试

设置保存在 `%LOCALAPPDATA%\InputPilot\config.json`，错误日志是同目录的 `error.log`。

## 实机测试

单看读回的状态会误判，所以 `tools\ImeProbe` 会真的打字并检查结果。它等电脑空闲 15 秒后才开始，只往自己打开的窗口里输入。

    ImeProbe 3                        # 文本框、Chrome、Windows Terminal 各跑 3 轮
    ImeProbe features win32           # 英文标点和快捷键；也可以是 chrome 或 terminal
    ImeProbe terminal panes           # 终端规则；single 测启动和退出程序
    ImeProbe engine 3                 # 引擎端到端：切窗口、切标签页、地址栏、手动切换
    ImeProbe engine <浏览器 exe> 3    # 换一个浏览器
    pwsh tools\ui-check.ps1 -Exe <InputPilot.exe> -Out <目录>   # 界面和托盘

## 输入法的差异

不同中文输入法用不同信号表示中英文，见 `ImeController.cs`：

| 输入法 | 英文状态 |
|---|---|
| 微信输入法 | 开关状态为关；转换模式没有意义 |
| 微软拼音 | 转换模式去掉 NATIVE 位，开关状态保持开 |
| 其他 | 按开关状态处理，未实测 |

## 英文标点的实现

`PunctuationFilter.cs` 用低级键盘钩子，只在开了这项的程序处于中文状态时安装，不记录按键。实测得到的三点：

- 打拼音时直接送标点会丢掉拼音，所以先送空格上屏。
- 微信输入法异步上屏，要等候选窗口消失再送标点；这段时间按的键先排队，再按原顺序放出。
- 按键被拦下后，Chrome 和终端里的输入法会把松开 Shift 当成单按 Shift 而切到英文，所以先送一个 F24。

## 终端规则的实现

见 `src\InputPilot.Core\Terminal\`。Windows Terminal 不公开分屏里运行的是什么，做法是：

- 每个分屏有一个隐藏的控制台窗口（`PseudoConsoleWindow`），归终端窗口所有，由它找到 shell 进程。
- 有多个分屏时，把焦点分屏上的文字和各个控制台的内容比对，对上后记住。读控制台需要附加上去，而关标签会结束所有附加的进程，所以放在一次性的子进程里（`--read-consoles`）。
- 从 shell 往下找到第一个不是 shell 的程序，不看它自己启动的子进程。

## 已知限制

- 以管理员身份运行的窗口不接受普通权限程序的控制，规则对它们无效。
- WSL 和 SSH 里面的程序认不出来，只能看到 `wsl` 或 `ssh`；VS Code 等内置终端不支持。
- 传统控制台窗口（conhost）里所有规则都无效：它报告的线程不是真正管输入的线程。
- 用方向键或翻页键选过候选后，紧接着的那个标点交给输入法处理，会是中文标点。
- 只在微信输入法 3.0.4 上实测过。
