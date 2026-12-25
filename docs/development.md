# 开发文档

## 行为细节

- 网站规则里更具体的优先，正则规则最优先，匹配的是"域名/路径?参数"。
- 终端规则里，命令行（如 pwsh）的规则在运行没有规则的程序时也生效。
- 光标离开地址栏后，恢复网站或浏览器的规则。在新标签页里输入网址时不会提前套用网站规则。
- 开英文标点时如果正在打拼音，会先上屏再打标点。
- 关闭自动切换后，状态提示和快捷键照常使用。
- 状态提示找不到光标时改在窗口底部。设为一直显示时，全屏时隐藏。单独给某个状态选过的颜色不受颜色方案影响。
- 导入前的设置留在 `config.json.before-import`。启动时只跳过设置文件里无效的那几项，并打开窗口说明，原文件留在 `config.json.bad`。
- 可选的状态来自检测到的输入法，没装的不列出。状态提示的简称"中""英"在英文界面里也保持不变。

## 编译和运行

需要 .NET 10 SDK。编译输出在 `artifacts\`，可以用环境变量 `InputPilotBuildRoot` 改到别处，值要以 `\` 结尾。

    pwsh tools\relaunch.ps1                  # 编译 Release，装到安装目录并重新启动
    dotnet test tests\InputPilot.Core.Tests  # 单元测试

设置保存在 `%LOCALAPPDATA%\InputPilot\config.json`，错误日志是同目录的 `error.log`。程序装在 `%LOCALAPPDATA%\Programs\InputPilot`，自动更新和 `relaunch.ps1` 都写到这里。

## 发布和自动更新

    pwsh tools\release.ps1 -NewKey    # 只做一次：在这台电脑上生成签名密钥，公钥写进仓库
    pwsh tools\release.ps1            # 只打包签名，不发布，用来检查
    pwsh tools\release.ps1 -Publish   # 打包签名并发布到 GitHub Releases

版本号取自 `InputPilot.csproj`，发布前先改好并合并到 `main`。发布的包自带 .NET 和 Windows App SDK，不需要另外安装。打包还需要 [Inno Setup 7](https://jrsoftware.org/isdl.php)：`winget install -e --id JRSoftware.InnoSetup.7`。

- `InputPilot-Setup-<版本>.exe` 给用户第一次安装，也能盖在旧版本上装，脚本是 `tools\setup.iss`。它装到固定的目录，因为自动更新会整个替换这个目录；卸载程序因此放在旁边的 `InputPilot.setup`。
- 安装和卸载前通过事件 `InputPilot.Exit` 让正在运行的程序退出。更早的版本不认识这个事件，会提示用户自己退出。
- "已安装的应用"里显示的版本号由程序启动时更新，见 `UpdateInstall.ReportStarted`。
- 自动更新不用安装包，由 zip 里的 `InputPilot.exe --install` 完成，也可以解压后手动运行。

- 自动更新用三个文件：`InputPilot-<版本>.zip`、写着版本号和 SHA-256 的 `update.json`、它的签名 `update.json.sig`。程序先用内置公钥核对签名，再核对大小和哈希，都对才解压。版本号也在签名里，旧包不能冒充新版本。
- 私钥在维护者电脑的 Windows 密钥库里，不能导出。丢了就换新密钥，已安装的版本要手动装一次。
- 安装由新版本自己完成：等旧版本退出，换掉安装目录，启动后确认正常。60 秒内没有正常启动就换回旧版本，这个版本不再自动重试。见 `UpdateInstall.cs`。

## 实机测试

单看读回的状态会误判，所以 `tools\ImeProbe` 会真的打字并检查结果。它等电脑空闲 15 秒后才开始，只往自己打开的窗口里输入。在沙盒这类较慢的环境里，用环境变量 `IMEPROBE_WAIT`（毫秒）让它晚一点再读结果。

    ImeProbe 3                        # 文本框、Chrome、Windows Terminal 各跑 3 轮
    ImeProbe features win32           # 英文标点和快捷键；也可以是 chrome 或 terminal
    ImeProbe features methods         # 同一语言的两个中文输入法之间切换，需要微信输入法和另一个都已启用
    ImeProbe features taps            # 单按、双击修饰键，轮换，大写锁定
    ImeProbe features fast            # 极快连打 60 次，标点顺序不能错
    ImeProbe features focus           # 切到窗口后焦点马上又变，状态提示也要显示
    ImeProbe features firefox         # Firefox 里的英文标点
    ImeProbe features chromefast      # 浏览器里两个词之间的标点，统计丢失和错位
    ImeProbe cold                     # 刚启动的程序里第一次切换后立刻打字
    ImeProbe states                   # 从各种状态切到中文和英文，包括手动按过 Shift 和从英文键盘回来
    ImeProbe terminal panes           # 终端规则；single 测启动和退出程序
    ImeProbe claude <目录> [ask]      # 真正的 Claude Code 会话，目录要已被它信任；加 ask 会发两句短消息，测回答期间的状态
    ImeProbe wechat                   # 已登录的微信，只在搜索框里打字，不按回车
    ImeProbe engine 3                 # 引擎端到端：切窗口、切标签页、地址栏、手动切换
    ImeProbe engine <浏览器 exe> 3    # 换一个浏览器
    ImeProbe features chrome pinyin   # 改用微软拼音测，它和另一个中文输入法都要启用；其他项目也能加，还可以是 wetype、sogou、weasel、baidu 或 doubao
    pwsh tools\ui-check.ps1 -Exe <InputPilot.exe> -Out <目录>   # 界面和托盘
    pwsh tools\language-check.ps1 -Exe <InputPilot.exe> -Out <目录>   # 切换界面语言，每页截图
    pwsh tools\probe-all.ps1 -BuildRoot <编译目录>            # 依次跑全部，电脑空闲时才跑，期间暂停正在运行的实例

## 添加一种语言

界面文字都在 `src\InputPilot.Core\Languages\`，每种语言一个 JSON 文件，文件名是语言代码。

1. 复制 `en.json`，改名为新的语言代码，如 `ja.json` 或 `zh-Hant.json`。
2. 翻译每一行的值，保留 `{0}` 这样的占位符；`language.name` 写这种语言自己的名称。
3. 在 `tools\setup.iss` 的 `[Languages]` 和 `[CustomMessages]` 里各加上这种语言。
4. 编译。新语言会自动出现在"设置"页，不用改代码。

单元测试会检查各语言的条目和占位符是否一致、界面用到的文字是否都有，以及代码里有没有直接写中文。

## 输入法的差异

不同中文输入法用不同信号表示中英文，见 `ImeController.cs`：

| 输入法 | 英文状态 |
|---|---|
| 微信输入法 | 开关状态为关；转换模式没有意义 |
| 微软拼音 | 转换模式为 0，开关状态保持开；只去掉 NATIVE 位会自己变回中文 |
| 搜狗 | 开关状态为关；和微信输入法一样，从英文键盘切回来后转换模式不可信 |
| 小狼毫（Rime） | 转换模式没有 NATIVE 位；开关状态每变一次，它就在中英文之间切换一次，开和关本身没有意义 |
| 百度 | 开关状态为关，或转换模式没有 NATIVE 位；从外面写转换模式只改报告，不改实际状态。每次由关变开都从中文开始 |
| 豆包 | 开关状态为关，或它自己的模式是英文。自己的模式每个窗口各记一份，只有它的 Shift 键能改；写转换模式只改报告 |
| 其他 | 按开关状态处理，未实测 |

小狼毫每次被切换过来都重新从中文开始，但第一次按键之前报告的还是以前的状态。所以 `ImeController.Settle` 会在它刚切过来时连切两次，让报告变准，状态不变。它有一个改变开关状态含义的设置（注册表 `HKCU\Software\Rime\weasel` 的 `ToggleImeOnOpenClose`），设为 `yes` 时按"其他"处理，这种情况没有实测。

`InputMethods.cs` 负责列出输入法、判断正在用哪个、切到指定的一个。实测得到的两点：

- Windows 按线程记住当前输入法，没有窗口的线程看不到别处的切换（如 Win + 空格），所以每次都用新线程去问。
- 从英文键盘切到某个中文输入法时，如果它上次就在用，Windows 会忽略切换请求，所以先切语言再切输入法。

## 英文标点的实现

`PunctuationFilter.cs` 用低级键盘钩子，只在开了这项的程序处于中文状态时安装，不记录按键。实测得到的几点：

- 打拼音时直接送标点会丢掉拼音，所以先送空格上屏。
- 输入法异步上屏，要等候选窗口消失再送标点；这段时间按的键先排队，再按原顺序放出。
- 按键被拦下后，Chrome 和终端里的输入法会把松开 Shift 当成单按 Shift 而切到英文，所以先送一个 F24。
- 搜狗和小狼毫有自己的候选窗口，按窗口类名识别。小狼毫切换中英文后也用这个窗口显示约一秒的提示，所以打过字母才算在打拼音。
- 在 Edge 里，标点后面紧跟着字母时，小狼毫和百度会丢标点（20 次里 19 次和 2 次），微软拼音会丢那个字母（20 次里 17 次）。所以这三个输入法送出标点后停 60 毫秒，再放出排队的按键。
- 百度的状态栏和候选窗口是同一个窗口类，按标题 `inputBar` 区分。豆包的两种窗口分不出来，所以只按按键推断是不是在打拼音。
- 刚放行的 Shift，系统可能还没记下，下一个键就到了钩子里，所以 50 毫秒内以钩子自己记的为准。否则"？"偶尔会变成"/"，百度还会因此切到英文。
- 微软拼音把 Shift + 空格当成全角切换，送空格上屏时要先临时松开 Shift。它的候选窗口由系统显示，按窗口层级识别。

## 单按修饰键的实现

`HotkeyListener.cs` 只在设了这类快捷键时安装低级键盘钩子。按下到松开超过 350 毫秒、中间按了别的键或点了鼠标都不算。

- 松开前先送一个 F24，否则 Shift 会让输入法自己切换，Alt 会打开菜单。
- 双击的第二下不送：第一下已经触发过输入法或菜单，要靠第二下抵消。
- 轮换按"按键之前"的状态计算，不受输入法自己切换的影响。

## 终端规则的实现

见 `src\InputPilot.Core\Terminal\`。Windows Terminal 不公开分屏里运行的是什么，做法是：

- 每个分屏有一个隐藏的控制台窗口（`PseudoConsoleWindow`），归终端窗口所有，由它找到 shell 进程。
- 有多个分屏时，把焦点分屏上的文字和各个控制台的内容比对，对上后记住。读控制台需要附加上去，而关标签会结束所有附加的进程，所以放在一次性的子进程里（`--read-consoles`）。
- 从 shell 往下找到第一个不是 shell 的程序，不看它自己启动的子进程。

## 已知限制

- 以管理员身份运行的窗口不接受普通权限程序的控制，规则对它们无效。
- WSL 和 SSH 里面的程序认不出来，只能看到 `wsl` 或 `ssh`；VS Code 等内置终端不支持。
- 传统控制台窗口（conhost）里所有规则都无效：它报告的线程不是真正管输入的线程。
- 微信输入法在拼音后面直接打 @、#、% 等符号时，会把拼音当作字母留下（如 nihao@）。这是它自己的混合输入，要先按空格上屏。
- 刚启动的程序里，从微信输入法第一次切到微软拼音后，30 毫秒内按的键会变成字母。正常打字碰不到。
- 微信里开英文标点时，出现过 1 次标点前多出看不见的字符（共 52 次），原因还不清楚。
- 用方向键或翻页键选过候选后，紧接着的那个标点交给输入法处理，会是中文标点。
- 豆包在自己按 Shift 切到英文后，规则或快捷键要切回中文，只能替用户按一次左 Shift。只在目标窗口在前面、没有按着修饰键时才按；其他监听单按 Shift 的程序也会收到这一下。
- 豆包用数字键只选了一部分拼音，或以大写字母开头时，紧接着的标点可能处理不对。
- 百度会拦下单按的 Alt，所以单按 Alt 的快捷键在百度里无效；Alt + Shift + F12 也实测无效。
- 讯飞输入法不支持：它不报告中英文状态，也不接受切换。需要英文时请用"英文键盘"。
- 只在微信输入法 3.0.4、微软拼音、搜狗 16.11、小狼毫 0.18.0、百度 6.2.1、豆包 1.2.1 和英文键盘上实测过，浏览器测过 Chrome 和 Firefox；搜狗、小狼毫、百度和豆包只在 Windows 沙盒里测过文本框和 Edge，没测 Windows Terminal；微软五笔不用适配，测过切换；中英文以外的键盘只有单元测试。
- 同一语言的多个键盘布局（如美式和 Dvorak）不能分别指定，多个输入法可以。
- F1 到 F12 是功能键还是媒体键由键盘固件决定，程序改不了，所以没有做这个切换。
