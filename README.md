<p align="center">
  <img src="assets/logo/banner.svg" alt="VOLTEX STUDIO 判定工作台" width="880">
</p>

<p align="center">
  为 Windows x64 上的 SDVX 与 spice2x 提供本地曲库、谱面演示、游戏内片段练习和按键复盘。
</p>

<p align="center">
  <img src="docs/images/replay.png" alt="回放页：左侧为本局判定与问题操作，中间为游戏视角回放，右侧为游玩设置与游戏联动" width="880">
</p>

## 主要功能

- **本地曲库**　自动识别本机 SDVX，读取歌曲、曲绘和难度。可按曲名、艺术家或编号搜索，按难度类别和等级筛选，并可试听和演示谱面。
- **片段练习**　选定开始小节和结束小节后写入游戏曲库，在游戏选曲页直接游玩这一段。
- **自动录制**　后台按游玩和结算场景记录手台输入，结算完成后即可在工作台查看最近一局。
- **判定复盘**　回放标注 NEAR 和 MISS，有可用偏差时显示早晚毫秒数。全曲偏差进度条和问题操作列表均可跳转定位。
- **游戏视角**　使用本机游戏素材绘制回放画面，也可切换为俯视直轨。
- **游戏内呼出**　用快捷键在游戏和工作台之间切换，工作台打开期间可锁定手台并静音游戏。

## 快速开始

1. 克隆或下载本仓库。`VoltexStudio.exe`、`VoltexOverlay.exe` 和 `NAudio.dll` 须位于同一目录。
2. 双击 `VoltexStudio.exe`，点 **本地选曲**。工作台会自动查找本机 SDVX，游戏关闭时也可识别。装有多个版本时，可通过 **曲库位置** 指定。
3. 需要自动录制和游戏内呼出时，以管理员身份打开 Windows PowerShell，在程序目录运行一次：

   ```powershell
   .\Enable-GameRecorder.ps1
   ```

4. 正常启动 SDVX 后按 **Ctrl + Shift + J** 打开工作台，再按一次返回游戏。该组合与 spice2x 的按键绑定冲突时会改用其他组合，实际快捷键显示在 **游戏联动** 一栏。

片段练习、回放复盘和部署条件详见[使用说明](使用说明.md)。

## 文档

| 文档 | 内容 |
|---|---|
| [使用说明](使用说明.md) | 选曲、片段练习、游戏联动、回放复盘和部署 |
| [开发与验证](docs/开发与验证.md) | 目录结构、编译、测试和适配验证记录 |
| [标识与图标](docs/标识与图标.md) | LOGO 文件、重新生成方法和接入方式 |

## 声明

- 游戏画面所用的贴图和字体均在运行时从本机游戏读取，仓库不附带游戏素材文件。界面截图中的游戏画面由截图所用电脑上的游戏素材绘制。
- SOUND VOLTEX 是 KONAMI 的商标。本项目为玩家自制工具，与 KONAMI 无关。
- 音频处理使用 NAudio 1.10.0（Microsoft Public License），许可文本见 [third-party/NAudio/LICENSE.txt](third-party/NAudio/LICENSE.txt)。
