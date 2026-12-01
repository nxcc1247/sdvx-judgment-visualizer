# SDVX Judgment Visualizer

Windows x64 上的 SDVX 判定可视化工作台，包含独立悬浮窗。可通过 spice2x 观察 BT / FX 按键相对谱面的早晚偏差，也可导入逐音符判定 CSV 复盘。

## 换电脑后使用

在新电脑上登录有此私有仓库访问权限的 GitHub 账户，用 GitHub Desktop 克隆仓库，或运行下面的命令。

```sh
git clone https://github.com/nxcc1247/sdvx-judgment-visualizer.git
```

在克隆目录中双击 `VoltexStudio.exe`，点「打开悬浮窗」即可查看演示。`VoltexOverlay.exe` 需要与主程序放在同一目录。

接上手台，点「绑定文件…」选择这台电脑上 spice2x 正在使用的 `spicetools.xml`，再点「控制器试打」。两个窗口会同步显示六键输入和左右旋钮状态，按示例的第一颗 BT-A 即可开始。右侧「谱面流速」可在 0.50× 到 4.00× 之间调节。跟随游戏时，选择相应曲目和难度的 VOX，填写本机的 SpiceAPI 端口和密码，点「连接 spice2x」。详见[使用说明](使用说明.md)。

源码位于 `src/`，测试位于 `tests/`，在 Windows x64 上运行 `build.ps1` 可重新生成两个程序。

![工作台演示画面](界面预览.png)
