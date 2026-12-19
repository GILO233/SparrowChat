# Setup

Use Windows x64 with .NET Framework 4.8, Direct3D 11 and SteamVR. Start SparrowChat while SteamVR is running. Bind **Toggle keyboard** in SteamVR controller bindings. The overlay registers for automatic startup on first connection. Double-click the tray icon for settings. Enable OSC in VRChat to receive messages on localhost UDP port 9000 by default. The OSC destination port is configurable in the Keyboard settings.

Cloud features send the requested text, audio or selected image to the configured provider. Keys and saved phrases are stored in plain text in `%LOCALAPPDATA%\VRPinyinLite\options.json`. Do not share that file. Diagnostics are opt-in.

[中文安装与隐私说明](Tools/Installer/FirstRun.txt)

## Windows x64 源码构建

安装 Visual Studio 2022 或 Build Tools 的 C++ 桌面开发组件、Windows SDK、.NET Framework 4.8、.NET SDK、Python 3.11 或更高版本。使用可解压 7z 的 tar。在仓库根目录打开 PowerShell，依次运行以下命令。

```powershell
python Tools/Rime/install.py
.\Lite\build.ps1 -Destination BuildRelease
.\Lite\verify.ps1 -Destination BuildRelease
python Tools/Installer/package.py
```

第一步下载并校验 librime、万象词库、语法模型与许可证，编译词表及独立的引擎程序。可用 `--cache` 指定下载缓存目录。完整语法模型只用于开发和可选安装，默认发行包不含该模型。

主程序位于 `BuildRelease\SparrowChat.exe`，安装向导位于 `BuildInstaller`。程序运行时需要保留同目录的 DLL 和 Data 文件夹。请勿提交构建目录、个人配置或诊断日志。

The commands above prepare Rime data, compile the application, run tests and package the installer. Use the Visual Studio C++ desktop workload with Windows SDK, .NET Framework 4.8, .NET SDK, Python 3.11+ and a 7z-capable tar.
