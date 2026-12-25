<div align="center">

<img src="docs/images/logo.png" width="128" alt="InputPilot">

# InputPilot

Switches your Chinese input method between Chinese and English on Windows, by app, website and terminal program.

[简体中文](README.md) · **English**

</div>

![Apps page](docs/images/apps-en.png)

English in your editor, Chinese in your chat window, without pressing Shift to find out which one is on. Inspired by [Input Source Pro](https://github.com/runjuu/InputSourcePro) for macOS.

## Features

- **By app**: for example English in the editor and Chinese in chat. Apps without a rule go back to the state you last used there.
- **By website**: for example English on github.com. Rules can include a path, match a single domain or use a regular expression, and the address bar can have a state of its own.
- **By terminal program**: for example Chinese while claude runs in Windows Terminal and English back at the prompt. Works with tabs and panes.
- **Leaves manual changes alone**: a rule applies once, when you enter. If you switch by hand after that, it stays until you leave and come back.
- **English punctuation**: turn it on per app to type English punctuation while in Chinese mode.
- **Shortcuts**: switch to a state, cycle through states, pause or resume. Use a key combination, or tap or double-tap left or right Ctrl, Shift or Alt.
- **Indicator**: briefly shows the current state next to the text cursor. Position, size, text and colors can be changed.
- **More**: several input methods of one language can be chosen separately, rules and settings can be exported and imported, and the interface comes in Simplified Chinese and English.

## Install

Requires 64-bit Windows 10 version 2004 or later. Administrator rights are not needed.

1. Download `InputPilot-<version>.zip` from [Releases](https://github.com/shuiandy/InputPilot/releases/latest) and unpack it into a new folder.
2. Open a terminal in that folder and run `.\InputPilot.exe --install`. This installs it to `%LOCALAPPDATA%\Programs\InputPilot` and starts it. You can then delete the unpacked folder.

The program has no code signing certificate, so Windows may say "Windows protected your PC". Click "More info", then "Run anyway".

After that it updates itself: it downloads new versions in the background, checks their signature, and installs them while the PC is idle. If a new version does not start, the previous one is put back. You can turn this off in the settings.

**Uninstall**: turn off "Start with Windows" in the settings, exit from the tray icon, then delete `%LOCALAPPDATA%\Programs\InputPilot` and `%LOCALAPPDATA%\InputPilot` (settings and log).

## Supported input methods

| Input method | Tested version | Notes |
|---|---|---|
| WeChat Input (微信输入法) | 3.0.4 | |
| Microsoft Pinyin | Built into Windows | |
| Microsoft Wubi | Built into Windows | Only switching was tested |
| Sogou (搜狗) | 16.11 | Tested only in Windows Sandbox |
| Weasel (小狼毫, Rime) | 0.18.0 | Tested only in Windows Sandbox |
| Baidu (百度) | 6.2.1 | Tested only in Windows Sandbox; shortcuts that tap Alt alone do not work |
| Doubao (豆包) | 1.2.1 | Tested only in Windows Sandbox; going back to Chinese sometimes takes a simulated Shift key press |
| iFlytek (讯飞) | | Not supported: it neither reports its state nor accepts changes |

Other Chinese input methods are handled in a generic way and have not been tested. Tested browsers are Chrome, Edge and Firefox.

## Privacy

- A keyboard hook is installed only for English punctuation, single-modifier shortcuts and Doubao. Keys are never recorded.
- Website addresses and terminal contents are matched against your rules in memory on your PC. They are not saved or uploaded.
- The only network access is to GitHub, to check for and download updates.

## Known limitations

- Windows running as administrator do not accept control from ordinary programs, so rules have no effect there.
- Programs inside WSL and SSH are not recognized. Built-in terminals such as the one in VS Code and classic console windows (conhost) are not supported.
- Several keyboard layouts of one language, such as US and Dvorak, cannot be chosen separately.

The [development notes](docs/development.md) (in Chinese) list more details for each input method.

## Build

Requires Windows and the .NET 10 SDK.

    dotnet build src\InputPilot -c Release   # output goes to artifacts\
    dotnet test tests\InputPilot.Core.Tests

The [development notes](docs/development.md) (in Chinese) explain how it works, how to test with real typing, how to release and how to add a language. Issues and pull requests are welcome. When you report a problem with an input method, please include its name and version.

## License

[MIT](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the components in the release package.
