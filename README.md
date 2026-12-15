# LocalZH Patcher

<img src="LocalZH.png" width="88" alt="LocalZH">

Android ARM64 汉化安装器。自行准备正版单体 APK，或在手机上安装原版。此仓库不提供游戏本体。

- 支持像素深渊和 Muvluv。安装器 1.1.0 起启动时自动检查新版，可跳过。选择更新后会下载并校验，再由系统确认安装。
- Muvluv：点游戏内「译」打开设置，可拖动。剧情、主数据和 UI 均使用在线词库，首次加载需联网。感谢 MuvluvMod 原作者及 Benson、LCS 等 v6.2 汉化团队，详见 [UI 词典](games/muvluv/ui/)。已在 1.0.80 维护页验证悬浮球和部分 UI，完整剧情与战斗待验。
- [下载安装器](https://github.com/qiqiqiren39/LocalZH-Patches/releases?q=installer-v) 后打开，选择「手机应用」中的原版或用「手机文件」选择单体 APK，等待匹配补丁，点「生成并安装汉化版」。系统询问时允许安装并确认。
- 在线下载不可用时，从 [补丁发布区](https://github.com/qiqiqiren39/LocalZH-Patches/releases?q=patch-) 下载对应的 `LocalZH-Offline.zip`，在安装器中导入。请勿解压或导入单独的 `LocalZH.zip`。
- 生成的游戏带有「【Patcher】」前缀，与原版和旧汉化版并存，不迁移账号或存档。使用修改过的游戏客户端存在账号风险。
- 更新模组时重新打开安装器，使用原版 APK 再次封装并覆盖安装。不要卸载原有 Patcher 游戏。换机或卸载安装器前，请备份游戏签名密钥并保管好密码。
- 原作者在线词库仍是默认来源。镜像每天北京时间 04:17 计划同步，失败时保留最后一个完整快照。只有维护者发布切换默认源的补丁并重新封装后才迁移，手动指定的地址保留。
- 像素深渊：补丁 1.0.2 起，点游戏内「译」调整设置，拖动可换位置。「本次运行关闭悬浮球」仅隐藏至下次启动。要长期关闭，退出游戏后在 `UserData/AbyssMod.cfg` 设置 `EnableFloatingWindow = false`。
- 未知 Unity 版本可能需要联网获取对应的依赖。即使有离线包也不代表游戏或依赖可完全离线使用。
- 安装器基于 LemonManager / Morphe Manager，模组基于 AbyssMod 和 MuvluvMod。许可和声明见 `notices/`，对应版本源码与构建说明见各版本发布页。
