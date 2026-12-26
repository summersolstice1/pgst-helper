# 酒鬼女神助手 · PGST Helper

**仅供娱乐。** 这是为《酒鬼女神的酒诡》（PUKEY GODDESS SHOT TRICK）制作的非官方单机助手。可以在剧情分支前备份进度，探索时查找黑兔和灵魂，对局中比较三杯酒的胜负概率。

**[下载 Windows x64 稳定版 · v1.0.0](https://github.com/summersolstice1/pgst-helper/releases/download/v1.0.0/PGST-Helper.exe)**　·　[发布记录](https://github.com/summersolstice1/pgst-helper/releases)　·　[使用说明](docs/使用说明.md)　·　[游戏商店页](https://store.steampowered.com/app/4150720/)

当前源码为 **v2.1.0 通用版**，含[实时修改、锁定与对局小窗](docs/实时修改.md)。上方下载链接和下方截图仍对应 v1.0.0 存档版。通用版可在本地单独构建。

![数据总览，查看剧情阶段、硬币、醉酒度上限和剩余探索次数](docs/screenshots/overview.png)

## 开始使用

1. 在 Windows x64 上安装 [.NET 8 桌面运行时](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)，选择 **.NET Desktop Runtime** 的 x64 版本。
2. 打开助手，核对自动读取的存档时间和角色数据。首次使用建议在“存档管理”创建一份命名快照。
3. 修改或恢复前请退出游戏，等待 Steam 云同步完成，再点“重新读取”。确认写入前，助手会备份当前进度。
4. 对局时按 **Ctrl + F8** 切换置顶小窗。若快捷键被占用，也可点击右上角的“对局小窗”。

通用版按游戏的类和属性识别实时字段，按存档结构识别可编辑项。版本号变化时会重新判断可用功能。游戏更新后请先核对读数。助手不修改游戏安装文件，实时更改可能被游戏自动保存。

## 界面预览

以下截图使用演示数据。点击图片可查看大图。

| 数值修改 | 存档管理 |
| :---: | :---: |
| [![六项可修改数值](docs/screenshots/editor.png)](docs/screenshots/editor.png) | [![创建命名快照和恢复备份](docs/screenshots/backups.png)](docs/screenshots/backups.png) |
| 调整硬币、醉酒度上限、永久加成、残机、手牌和探索次数 | 保存剧情分支，恢复前自动备份当前进度 |
| **探索透视** | **收集进度** |
| [![黑兔、笔记和灵魂点位](docs/screenshots/exploration.png)](docs/screenshots/exploration.png) | [![钥匙、笔记、酒类和灵魂](docs/screenshots/collection.png)](docs/screenshots/collection.png) |
| 显示最近一次存档中的黑兔和灵魂位置 | 查看历史钥匙、已读笔记、酒类编号和灵魂数量 |

### 如何选杯

手动录入双方醉酒度、上限和洗牌前三杯的度数。用过「查验」后，在对应位置填写已知度数，其余留空。

例如下图中，自己再喝 4 点就会出局，梵再喝 5 点就会出局。三杯是 5、5、1，已知左杯是 1。选左杯后，梵只能喝到 5。

![对局辅助根据查验结果推荐左杯](docs/screenshots/duel.png)

<details>
<summary>查看置顶小窗</summary>

![对局辅助置顶小窗](docs/screenshots/mini.png)

</details>

概率按随机洗牌、梵等概率选择剩余一杯计算，仅适用于双方各喝一杯的普通回合。超醉列显示奖励触发概率。特殊规则和额外饮用可能改变结果。

## 存档与兼容性

- 备份保存在 `%LOCALAPPDATA%\PgstHelper\Backups`。请保留备份的原文件名，恢复时会校验 SHA-256。
- 等级和经验只读。使用第 19 版存档副本和模拟的第 27 版存档验证了六项修改与恢复。存档版本或 UE 小版本不同的快照不能整档恢复。
- 已在游戏 1.0.2.3104 的程序文件上识别七项实时属性和读杯字段。实时读写仅通过两套布局的独立模拟进程测试，未在真实游戏中连接或修改。引擎布局、字段含义或结算规则变化时仍可能需要适配。
- 如果 Steam 出现云同步冲突，请先核对本地和云端的时间。详细操作见[备份与恢复说明](docs/使用说明.md)。

## 从源码构建

在安装了 .NET 8 SDK 的 Windows 电脑上，从仓库根目录执行以下命令。

```powershell
dotnet publish src -c Release -o release/v2.1.0
dotnet run --project tests -c Release
dotnet run --project tests -c Release -- "D:\Saves\GameData.sav"
```

构建输出为 `release\v2.1.0\酒鬼女神助手.exe`。默认测试使用合成存档，传入存档路径可额外在临时副本上验证写入和恢复。测试不会启动游戏。

GitHub Releases 中 [v1.0.0 稳定版 PGST-Helper.exe](https://github.com/summersolstice1/pgst-helper/releases/download/v1.0.0/PGST-Helper.exe) 的 SHA-256 校验值为

```text
17F5E28C4DF5054EEE95E69DFEFFC72AF98267FD83D67F53BAF9230C3FBEC209
```
