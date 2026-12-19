<img src="Lite/SparrowChat.png" width="84" alt="雀语输入法">

# 雀语输入法 · SparrowChat

在 SteamVR 中用手柄输入中文

![雀语主界面演示：左手螺旋选词，右手射线指向蜂窝键盘](docs/media/sparrowchat-vr.png)

本项目的初衷旨在解决VRChat玩家在VR中使用传统虚拟键盘输入效率低下的问题，「雀」取自"麻雀虽小，五脏俱全"，输入法将在保持轻量、降低开销的同时，容纳更多游戏中常用的功能。「雀语」象征着麻雀叽叽喳喳可以高效表达的自由，愿所有在VRChat中喜欢文字交流的玩家都能被朋友温柔相待。

[下载 Windows x64 安装包](https://github.com/GILO233/SparrowChat/releases/latest) · [安装与按键设置](Tools/Installer/FirstRun.txt) · [English](README.en.md)

## 主要功能

- **更适合VR手柄的输入方式**

  本项目调研了许多输入方案在VR中的实际体验，最终保留了四种键盘布局，包括借鉴了Aeviou小蜜蜂输入法的蜂窝滑动布局以及摇杆选词布局，筷字输入法的原版布局，以及小鹤的双拼布局。

  **蜂窝·摇杆**

  ![蜂窝摇杆演示，点击 h 后用右摇杆依次选 a 和 hao](docs/media/honeycomb-stick.gif)

  **蜂窝·滑动**

  ![蜂窝滑动演示](docs/media/honeycomb.gif)

  **筷字布局**

  ![筷字布局滑行演示](docs/media/kuaizi.gif)

  **双拼布局（小鹤双拼）**

  ![小鹤双拼点按演示](docs/media/xiaohe.gif)

- **语音输入**　支持调用Windows自带的语音输入，也可配置API Key使用云端语音识别，或通过自定义快捷键调用本地的其他语音输入工具。
- **发送翻译**　支持将待发送的文本通过云端模型翻译为指定的语言。
- **截屏翻译**　框选游戏画面中的文本，通过Windows OCR或调用云端视觉模型翻译为指定的语言。

## 特色功能

- **输入状态**　可选在VRChat中显示正在输入，避免了对着空气比比划划的尴尬。
- **常用文本**　保存常用语或网页链接，一键粘贴到文本框或复制到系统剪贴板。
- **自定按键**　可将复制、粘贴、取消和退格等常用操作绑定到手柄按键。
- **自由拖放**　支持握柄键拖动键盘位置，同时按住两侧握柄键调整键盘大小。

[从源码构建](BUILD.md) · [GPL-3.0-only](LICENSE) · [第三方组件](THIRD_PARTY.md)
