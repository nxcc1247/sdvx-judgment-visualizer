# SDVX Judgment Visualizer

为 Windows x64 上的 SDVX / spice2x 提供本地曲库、谱面演示、游戏片段练习和按键复盘。玩家在 SDVX 里用手台打歌。工作台负责选片段、显示谱面和观看记录。

## 开始使用

1. 从私有仓库克隆项目，把 `VoltexStudio.exe`、`VoltexOverlay.exe` 和 `NAudio.dll` 保存在同一目录。
2. 双击 **VoltexStudio.exe**。首次使用可在 **本地选曲 → 曲库位置** 选择游戏的 `contents` 目录。曲库支持搜索、曲绘、试听及难度和等级筛选。
3. 要使用自动录制和游戏内呼出，在管理员 Windows PowerShell 中运行一次 `.\Enable-GameRecorder.ps1`。自定义绑定文件可通过 `-SpiceConfig '实际路径\spicetools.xml'` 指定。无边框设置在下次正常启动游戏时生效。
4. 在游戏中按 **Ctrl + Alt + F10** 呼出工作台，再按一次收起。完成一局后打开工作台会显示最近一次游戏回放。**我的回放** 可选以前的记录。

## 片段练习

在曲库选好歌曲和难度后点 **游戏内练习**，选开始小节和结束小节。**演示此段** 播放所选谱面和音乐；**应用到游戏** 把片段写入本机独立练习曲目 **!! WORKBENCH PRACTICE**。首次添加后重启 SDVX，让游戏登记曲目。在游戏选曲页按 FX-L 打开分类，进入 LEVEL 1，选带 A/B 封面的练习曲，用手台确认开始。之后可回到选曲页更换片段。工作台的 **查看游戏原画** 可显示当前 SDVX 游戏窗口。

游戏练习使用本机启用的 IFS LayeredFS 和自己的曲库。个人回放使用当前 Windows 用户和本机密钥保护。仓库同步程序、源码和依赖。详细的回放操作、部署条件与测试方法见[使用说明](使用说明.md)。

音频处理使用 NAudio 1.10.0，随附[许可文本](third-party/NAudio/LICENSE.txt)。

![工作台回放画面](界面预览.png)
