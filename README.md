# SDVX Judgment Visualizer

Windows x64 上的 SDVX 判定可视化工作台，包含独立悬浮窗。可通过 spice2x 观察 BT / FX 按键相对谱面的早晚偏差，也可导入逐音符判定 CSV 复盘。

## 换电脑后使用

在新电脑上登录有此私有仓库访问权限的 GitHub 账户，用 GitHub Desktop 克隆仓库，或运行下面的命令。

```sh
git clone https://github.com/nxcc1247/sdvx-judgment-visualizer.git
```

在克隆目录中双击 `VoltexStudio.exe` 即可进入本地曲库。新电脑首次使用时，点「曲库位置」选择游戏的 `contents` 目录。工作台会在后台读取歌曲资料、曲绘、试听和谱面。游戏资源保存在各自电脑上。`VoltexOverlay.exe` 需要与主程序放在同一目录。

可以按曲名、艺人、ID 搜索，也可以按难度类别和等级筛选。点一首歌会显示对应曲绘并试听，选好谱面点「播放谱面」或「手台试打」。手台使用本机 spice2x 的绑定，音乐随谱面播放，独立悬浮窗同步显示六键和左右旋钮。详见[使用说明](使用说明.md)。

源码位于 `src/`，测试位于 `tests/`，在 Windows x64 上运行 `build.ps1` 可重新生成两个程序。

![工作台演示画面](界面预览.png)
