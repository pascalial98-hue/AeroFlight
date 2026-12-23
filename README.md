<p align="center"><img src="assets/icon.png" width="112" alt="AeroFlight"></p>

# AeroFlight · 高级飞控

用鼠标或手柄驾驶飞行坐骑。想在急转时从另一侧翻过去？先压住一个大弯，再快速反打，滚转快慢仍然由你控制。

Steer a flying mount with a mouse or gamepad. Hold a steep turn and reverse sharply to roll over the top. You can slow down or reverse the roll at any point.

<p align="center"><img src="assets/guide.gif" width="460" alt="叠羽引导线 · Virtual stick guide"></p>

**国服 Dalamud API 15 · 独立运行**　可搭配 POV+ Enhanced 或 Parallax。无需相机插件。<br>
**FFXIV CN · Dalamud API 15**　Works on its own or with either POV+ Enhanced or Parallax.

## 安装 / Installation

1. 在卫月设置 → 实验性 → 自定义插件仓库中添加下方地址，点击「+」后保存。<br>
   Open Dalamud Settings → Experimental → Custom Plugin Repositories. Add the URL below with **+**, then save.
2. 打开插件安装器，搜索 **AeroFlight** 并安装。后续可以直接在卫月更新。<br>
   Search for **AeroFlight** in the plugin installer. Future updates use the same feed.

```text
https://raw.githubusercontent.com/pascalial98-hue/AeroFlight/main/repo.json
```

输入 `/afly` 打开设置。首次安装默认为经典操纵，坐骑姿态调整关闭。原本使用开发版的玩家，请先停用开发版再安装，避免重复加载。<br>
Use `/afly` to open settings. A fresh install starts in Classic mode with motion overrides off. If you have a development copy, disable it before installing from the feed.

## 起飞 / First flight

| 操作 / Input | 用途 / Effect |
| --- | --- |
| `/afly stick` | 启用或恢复虚拟摇杆。 / Enable or resume the virtual stick. |
| 左摇杆 / Left stick | 沿用游戏原有移动方式。 / Move as usual. |
| 右摇杆 / Right stick | 左右转向，上下控制俯仰。推得越远转得越快，回中停转。 / Push sideways to turn or up and down to pitch. Push farther to turn faster. Center to stop turning. |
| 按住 LB / L1 | 推右摇杆自由观察。松开肩键，让右摇杆回中再继续操纵。 / Hold and use the right stick to look around. Release the bumper and center the stick to resume steering. |
| `W` 或自动前进 / Autorun | 使用原有前进方式。 / Use your usual movement controls. |
| 按住右键 / Hold RMB | 在面板外按下。偏离中心越远，转向越快。松开回中，鼠标回到原位。 / Start outside the panel. Move farther from center to turn faster. Release to center the stick and restore the cursor. |
| 左键 / LMB | 自由观察。 / Look around freely. |
| `Scroll Lock` | 隐藏或恢复界面。隐藏期间仍可操纵和反打滚转。 / Toggle the HUD. You can keep steering and rolling while the UI is hidden. |
| `Alt` · `Esc` | 临时释放鼠标 · 操纵中暂停摇杆，点顶栏恢复。 / Release the cursor temporarily · Pause an active stick, then resume from the header. |
| `/afly classic` | 恢复原生操纵，保留已开启的侧倾。 / Switch to native controls and keep your motion settings. |
| `/afly off` | 当前预设切回经典，关闭姿态调整和实验性掉头。 / Switch the active preset to Classic and disable motion overrides and experimental turns. |

自己驾驶飞行坐骑，在第三人称或越肩下使用。叠羽箭头指示推杆方向和幅度，只有调整「控制半径」时才会显示外环。可以在预览区用左键试拖，曲线表示偏移量和转向输出的关系。搭配电影镜头已有准星时，可以关闭「显示中心点」。

Pilot your own mount in third-person or shoulder view. The feathered arrows show stick direction and travel. The outer ring appears only while adjusting **Radius**. Drag in the preview to try the response curve. Turn off **Center dot** if your camera already has a reticle.

## 手柄 / Gamepad

在 `/afly → 虚拟摇杆` 中开启虚拟摇杆。「手柄右摇杆」默认开启，无需按鼠标键。起飞后先让右摇杆回中，再推杆转向。经典模式保留游戏原有操作。<br>
Enable **Virtual stick** in `/afly`. **Gamepad right stick** is on by default. Center the right stick after takeoff, then steer without holding a mouse button. Classic mode keeps the game's original controls.

**飞控期间，所选肩键的原功能会被自由观察取代。** 默认使用 LB/L1，可按坐骑改为 RB/R1。选择「关闭」可保留两个肩键的原功能，同时继续用右摇杆操纵。<br>
**In flight, free look replaces the selected bumper's normal action.** The default is LB/L1. Choose RB/R1 for a particular mount or select **Off** to keep both bumper actions while steering with the right stick.

推右摇杆即可在设置页预览偏移量和转向输出。鼠标与手柄共用中心死区、响应曲线、转向缓入、水平与上下转速、上下反转和滚转设置。鼠标灵敏度与控制半径不影响手柄转速。<br>
Move the right stick to preview deflection and steering output. Mouse and gamepad share the dead zone, response curve, ease-in, turn rates, vertical inversion and roll settings. Mouse sensitivity and radius do not affect gamepad turn speed.

<p align="center"><img src="assets/stick.png" width="48%" alt="手柄右摇杆"><img src="assets/stick-en.png" width="48%" alt="Gamepad right stick"></p>

## 坐骑预设 / Mount presets

打开 `/afly → 坐骑预设`，为当前坐骑新建预设，或按游戏内名称或编号选择其他坐骑。新预设复制默认参数，修改自动保存。可以提前调好另一只坐骑，不影响正在使用的预设。<br>
Open **/afly → Presets** to create a preset for your current mount or search by in-game name or ID. New presets copy Default and save automatically. You can tune another mount without changing the one you are flying.

骑乘时自动切换。下坐骑、删除当前预设或骑上没有专属预设的坐骑时，使用默认预设。升级会保留原有飞控参数作为默认值。<br>
Mounting selects the matching preset. Dismounting, deleting the active preset or riding an unconfigured mount selects Default. Your existing flight settings become the default on upgrade.

<p align="center"><img src="assets/presets.png" width="64%" alt="坐骑预设 · Mount presets"></p>

## 侧倾与滚转 / Banking and rolls

**先开启游戏里的坐骑倾斜**，再打开「侧倾与滚转」和「大倾角反打滚转」。两种操纵方式都支持。经典模式下先关闭设置窗口。<br>
**Enable mount tilting in the game**, then turn on **Banking and roll** and **Roll on reversal**. Both modes work. Close the settings window before trying a roll in Classic mode.

- **试一个左转接右转。** 侧倾上限调到 90°，持续左转到倾角超过 60°，迅速推向右侧。坐骑会沿左倾方向越顶，最后收在右倾。缓慢换向仍会正常转弯。<br>
  **Try a left-to-right reversal.** Set the limit to 90°, hold a left bank past 60°, then steer sharply right. Your mount continues over the top to the left and settles into a right bank. A slow reversal gives a regular turn.
- **调节手感。** 回正时间默认 0.68 秒，设为 0 沿用游戏回正。滚速随输入变化，反推可制动，收杆后向较近的水平姿态回正。降低惯性会让动作更跟手。<br>
  **Tune the feel.** Return time defaults to 0.68 s. Set it to 0 for native recovery. Stick deflection controls roll rate. Steer back to brake or center to settle upright. Lower inertia gives a quicker response.
- **滚转缓动** 默认 70%。持续推杆时缓慢起势，中段加速，末段放缓。调至 0% 恢复旧版节奏。悬停在机翼图上可预览当前设置。<br>
  **Roll easing** defaults to 70%. Hold the stick to build speed, roll faster through the middle and slow down at the end. Set it to 0% for the previous feel. Hover over the wings to preview your settings.
- **无法触发时。** 检查「坐骑侧倾」里的本次峰值。触发门槛是上限的 80%，最低 40°、最高 60°。上限低于 40° 时无法触发。<br>
  **If rolls do not trigger**, check the peak in **Banking**. The threshold is 80% of the limit, clamped to 40–60°. Limits below 40° prevent rolls.

<p align="center"><img src="assets/bank.png" width="48%" alt="坐骑侧倾 · Banking"><img src="assets/roll.png" width="48%" alt="滚转 · Roll"></p>

## A+D 原地掉头（实验） / A+D turn (experimental)

**默认关闭。** 在 `/afly → 操纵方式` 中为所选预设开启。飞行时快速同时按下 A 和 D，坐骑会短暂停下并掉头。保持前进或自动前进即可沿新方向继续飞，按 Esc 可中断。<br>
**Off by default.** Enable it for the selected preset in **/afly → Controls**. Press A and D together in flight to pause briefly and turn around. Keep holding forward or leave autorun on to resume in the new direction. Press Esc to cancel.

空翻与运镜可以分别关闭。前冲和翻越是本机动画，其他玩家仍能看到实际的停顿和转向。不同坐骑的姿态可能有差异，建议先在空旷处试用。<br>
The flip and camera movement have separate toggles. The forward surge and flip are local visuals. Other players can see the actual pause and change of heading. Poses vary by mount, so try it in open air first.

## 兼容性 / Compatibility

- 侧倾和滚转仅调整本机坐骑动画，其他玩家看到的姿态可能不同。前进、升降、速度、碰撞和飞行边界由游戏处理。<br>
  Banking and rolls affect the local mount animation. Other players may see a different pose. The game handles movement, altitude, speed, collision and flight limits.
- 本版侧倾与滚转适配国服 `2026.11.25.0000.0000`。客户端版本或坐骑动作不匹配时保留原生姿态。其他模组改动同一组侧倾参数时，插件可能暂停调整。<br>
  Banking and rolls target CN client `2026.11.25.0000.0000`. Unrecognized clients and unsupported mounts keep native motion. Conflicting changes from other mods may suspend adjustments.
- 落地、第一人称、乘客、切区、失焦或输入文字时会释放摇杆。使用手柄导航菜单或按住 LT/L2、RT/R2 时，游戏优先处理手柄输入。恢复后让右摇杆回中并松开自由观察键，或重新按下鼠标右键。<br>
  The stick releases on landing, entering first-person view, riding as a passenger, zoning, losing focus or typing. Menu navigation and LT/L2 or RT/R2 take priority over gamepad steering. To resume, center the right stick and release the free look button, or press the right mouse button again.

## 构建 / Building

Windows x64 · .NET SDK 10 · 国服 Dalamud 15.0.4.2。依赖目录可用 `-p:DalamudLibPath=...` 指定。<br>
Use Windows x64, .NET SDK 10 and CN Dalamud 15.0.4.2. Override the reference directory with `-p:DalamudLibPath=...` if needed.

```powershell
dotnet build AeroFlight.csproj -c Release
dotnet run --project checks/AeroFlight.Checks.csproj -c Release
pwsh -File ./package.ps1
```

图示为离线界面预览。离线检查涵盖输入、回中、侧倾、滚转与恢复，实际手感需在游戏中确认。<br>
Images are offline UI previews. The offline checks cover steering, centering, banking, rolling and recovery. Verify the feel in game.

[AGPL-3.0-or-later](LICENSE.md) · [致谢 / Credits](NOTICE.md) · [版本下载 / Releases](https://github.com/pascalial98-hue/AeroFlight/releases)
