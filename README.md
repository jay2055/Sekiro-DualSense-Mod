# Sekiro DualSense Mod

为 PC《只狼：影逝二度》提供 DualSense 自适应扳机、脚步反馈和战斗音效触觉。安装一次后随游戏启动。此版本由 jay2055 在 Sonny-lyc 的 DualSense 音效触觉工具上开发，沿用 wanshuai12138 贡献的逐音效触觉引擎。

[下载最新版本（v0.3.9）](https://github.com/jay2055/Sekiro-DualSense-Mod/releases/latest) · [安装与使用](QUICKSTART.md) · [English](README.en.md)

## 本项目新增功能

在上游音效触觉项目基础上，jay2055 为《只狼》开发并实测了以下功能：

- **L2 钩绳自适应扳机**：可钩时提前产生阻力，发射和钩中后保留相应震动与阻尼。
- **R2 忍具自适应扳机**：根据当前装备切换阻力，覆盖十类忍具及升级型，共 40 个装备编号。
- **移动与战斗动作震动**：脚步与落脚音效同步并左右交替；加入起跳、踩敌反弹、蹬墙和落地反馈。
- **一键安装与还原**：通过安装器部署到游戏目录，也可以还原原版文件。

上游音效触觉引擎及第三方组件的来源和署名见下文。

## 手柄反馈

| 操作 | 手感 |
| --- | --- |
| L2 钩绳 | 绿点可钩时提前上阻力，发射时短震，拉动期间保持阻尼。 |
| R2 忍具 | 开始扣扳机前就按当前装备设置阻力。覆盖手里剑、爆竹、吹火筒、机关斧、雾鸦、锈丸、机关伞、神隐、机关长枪、口哨，共 40 个基础和升级装备编号。 |
| 移动 | 石地、地面、木板和雪地跟游戏的落脚音效同步，脚步交替输出到左右握把。起跳、踩敌反弹、蹬墙和落地各有独立反馈。面板可调力度或关闭。 |
| 战斗 | 沿用 v0.3.6 的攻击、弹刀、格挡和处决触觉。 |
| 葫芦 | 伤药葫芦和三种抗性葫芦在实际消耗一口时产生低频震动，支持站立、蹲下、游泳、潜水和连续喝。 |
| 增益道具 | 五种糖和五种降灵实际消耗后轻敲两下，神之飞雪附刀时从左握把扫到右握把。 |
| 回生与踩头 | 回生起身时两下低频心跳，踩敌反弹先重踏再轻弹。 |
| 雷返 | 空中接雷时左右握把交替震动，挥出雷电或落地时收住。 |
| 吸钱 | 长按默认拾取键时，钱到账才有短震，多笔连续到账会有一串轻敲。 |

## 安装

Windows x64，Steam 版《只狼》1.06，标准 DualSense 通过 USB 连接。完整解压发行包，退出游戏后打开安装器，选中游戏目录并点「安装到游戏」。之后正常从 Steam 启动。详细操作见[安装与使用](QUICKSTART.md)。

「震动设置」支持实时调节六类力度，九个试听按钮可以在游戏内外使用。支持轻柔、标准、沉浸、自定义四组预设。开启战斗优先后，战斗期间会短暂减弱脚步与吸钱震动。

v0.3.9 在「安装与设备」页分别显示扳机和握把震动状态，并校验游戏内的两个模块是否与安装包匹配。游戏会检查扳机后台的启动结果，后台意外退出时自动重试。USB 断开后重新连接手柄即可恢复。

游戏启动后，代理在首次播放声音时启动同一目录下的 `SekiroDualSense.exe`。后台程序只读识别当前存档的装备、钩绳动作和前台游戏画面，通过 Steam 自带的 SDL3 发送 USB 手柄指令。退出游戏时释放扳机。绿点识别以默认 HUD 为基准，部分画面模式、HUD 替换或游戏版本可能需要适配。

## 构建与验证

在 Windows x64 安装 Visual Studio 2022 C++ Build Tools（x64 C++、MASM、Windows SDK）、CMake 和 .NET 8 SDK，运行：

```powershell
.\build-mod.ps1
```

打包脚本编译 FMOD 代理、扳机后台程序、试听模块和控制面板，输出到 `dist/SekiroDualSense-v0.3.9-win-x64.zip`。回归检查可使用自己游戏的原版音频引擎和已知上游代理作为只读样本。测试在临时目录建立模拟游戏目录。

```powershell
.\tests\verify-mod.ps1 -OriginalEngine 'C:\Path\To\Sekiro\fmodex64_orig.dll'
```

## 来源与署名

- [Sonny-lyc 的原项目](https://github.com/Sonny-lyc/dualsense-sfx-haptics) 提供音效代理、控制面板和安装流程。原项目 README 声明 MIT。
- [wanshuai12138 的音效引擎](https://github.com/wanshuai12138/dualsense-sfx-haptics) 提供逐通道 DSP、触觉整形及空间化。
- 忍具装备与背包布局参考 [sekiro-battle-instinct](https://github.com/dec32/sekiro-battle-instinct) 和 [sekiro 库的数据结构](https://docs.rs/sekiro/0.14.0/src/sekiro/sprj/player_game_data.rs.html)。手柄输出格式参考 [SDL 的 DualSense 实现](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_ps5.c)。
- 可选 Mod Engine 和 PS5 图标的作者、来源及分发说明见[第三方说明](assets/iconmod/CREDITS.txt)。《只狼》及其素材版权属于其权利人。

## 许可

本项目基于上游 README 所声明的 MIT 许可发布。具体许可文本和代码来源说明见 [LICENSE](LICENSE)；可选图标模组及其他第三方组件仍按各自的许可和分发说明处理。
