<div align="center">

<img src="docs/images/logo.png" width="128" alt="InputPilot">

# InputPilot

Automatically switches to the right input method for every app, website and terminal on Windows.

**English** · [简体中文](README.zh-CN.md)

</div>

![Apps page](docs/images/apps-en.png)

Set it once for your editor, your chats or a website you visit a lot. After that you can just switch over and start typing, without checking which input method is on. Inspired by [Input Source Pro](https://github.com/runjuu/InputSourcePro) for macOS.

## Features

- **By app**: for example English in the editor and Chinese in chat. Apps without a rule go back to the state you last used there.
- **By website**: for example English on github.com. Rules can include a path, match a single domain or use a regular expression, and the address bar can have a state of its own.
- **By terminal program**: for example Chinese while claude runs in Windows Terminal and English back at the prompt. Works with tabs and panes.
- **Leaves manual changes alone**: a rule applies once, when you enter. If you switch by hand after that, it stays until you leave and come back.
- **English punctuation**: turn it on per app to type English punctuation while in Chinese mode.
- **Shortcuts**: switch to a state, cycle through states, pause or resume. Use a key combination, or tap or double-tap left or right Ctrl, Shift or Alt.
- **Indicator**: briefly shows the current state next to the text cursor. Position, size, text and colors can be changed.
- **Administrator mode**: optional and off by default. When it is on, rules also work in windows that run as administrator.
- **More**: several input methods of one language can be chosen separately, rules and settings can be exported and imported, and the interface comes in Simplified Chinese and English.

## Install

Requires 64-bit Windows 10 version 2004 or later. Administrator rights are not needed, except for administrator mode.

Download `InputPilot-Setup-<version>.exe` from [Releases](https://github.com/shuiandy/InputPilot/releases/latest) and run it. The zip and `update.json` on the same page are for automatic updates, you do not need them.

The program has no code signing certificate, so Windows may say "Windows protected your PC". Click "More info", then "Run anyway".

On Windows 11 PCs where [Smart App Control](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions) is turned on, InputPilot may be blocked for the same reason. Windows does not let you make an exception for a single program.

After that it updates itself: it downloads new versions in the background, checks their signature, and installs them while the PC is idle. If a new version does not start, the previous one is put back. You can turn this off in the settings.

**Uninstall**: uninstall InputPilot under "Installed apps" in the Windows settings. It asks whether to delete your settings and logs too.

## Supported input methods

Many Chinese input methods are supported, including WeChat Input, Microsoft Pinyin, Microsoft Wubi, Sogou, Weasel (Rime), Baidu and Doubao. Microsoft's Korean input method can be switched between Hangul and English too. If something does not work, please open an [issue](https://github.com/shuiandy/InputPilot/issues) with the name and version of your input method.

## Privacy

- A keyboard hook is installed only for English punctuation, single-modifier shortcuts and Doubao. Keys are never recorded.
- Website addresses and terminal contents are matched against your rules in memory on your PC. They are not saved or uploaded.
- The only network access is to GitHub, to check for and download updates.

## Known limitations

- Windows running as administrator do not accept control from ordinary programs. Turn on administrator mode in the settings to make rules work there.
- Programs inside WSL and SSH are not recognized. Built-in terminals such as the one in VS Code and classic console windows (conhost) are not supported.
- For Japanese, switching between kana and English was tested only with the previous version of Microsoft IME, not with the current one that Windows 11 uses by default.
- iFlytek (讯飞) is not supported: it neither reports its state nor accepts changes.
- Several keyboard layouts of one language, such as US and Dvorak, cannot be chosen separately.

The [development notes](docs/development.md) (in Chinese) list more details for each input method.

## Build

Requires Windows and the .NET 10 SDK.

    dotnet build src\InputPilot -c Release   # output goes to artifacts\
    dotnet test tests\InputPilot.Core.Tests

The [development notes](docs/development.md) (in Chinese) explain how it works, how to test with real typing, how to release and how to add a language. Pull requests are welcome.

## License

[MIT](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the components in the release package.
