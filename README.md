# 蓝电兽 BBPet

BBPet 是一个 Windows 11 x64 桌面宠物，用来查看蓝牙设备的电量。第一次点击宠物会展开设备电量球，再点一次，宠物会按显示顺序吃掉电量球。

## 下载与使用

从 [GitHub Releases](https://github.com/niu-hb/BBPet/releases) 下载 `BBPet-win-x64.zip`，解压后运行 `BBPet.exe`。压缩包自带 .NET 10 桌面运行时，请保留解压目录内的文件。

- 优先使用 Windows 设备电量属性。属性读不到时，对已连接的 BLE 设备尝试标准 GATT 电池服务。
- 可以显示全部配对设备或仅显示已连接设备。离线设备的上次读数最多保留 24 小时，未知电量可按设置显示为问号或隐藏。
- 将鼠标悬停在电量球上可查看读数时间。「设置 → 蓝牙设备」可查看读数来源、静音单台设备和调整低电量 Windows 通知。
- 拖动宠物可调整位置。右键宠物或托盘图标可隐藏、刷新、打开设置或退出。
- 默认按 `Ctrl + Alt + W` 开始散步，按 `Ctrl + Alt + S` 停在原地卧趴，按 `Ctrl + Alt + H` 回到主屏幕右下角。「快捷键与全屏」可修改、禁用或恢复默认快捷键。宠物和托盘右键菜单也提供对应操作。
- 其他应用处于前台全屏时，宠物默认暂停散步并暂时隐藏。退出全屏后在原位恢复，手动隐藏状态会保留。可在「快捷键与全屏」关闭此行为。
- 托盘菜单的「开机自启」可以切换登录 Windows 时自动启动。「帮助」会打开设置中的帮助页。

## 数据与自定义形象

设置和运行数据保存在 `%AppData%\BBPet`。同一 Windows 用户从不同目录启动 BBPet 时会使用这份共享数据，同一登录会话仍只运行一份。

从另一目录启动时，若已有副本在运行，会唤出宠物并显示该副本的路径。若没有正在运行的副本，且上次使用的程序文件仍在，可以选择「在此启动」或「取消」。原文件已移除时可直接启动。

| 路径 | 内容 |
| --- | --- |
| `config.json` | 外观、窗口位置、设备排序、别名、电量缓存与提醒状态 |
| `pets/` | 用户添加的宠物形象 |
| `logs/` | 运行日志 |

旧版使用同级 `data/` 时，升级后请先从原目录启动一次新版。BBPet 会一次性导入该目录下的配置和自定义形象，并将 AppData 中被替换的文件备份到 `backup-before-portable-import/`。原 `data/` 目录会保留。如果启用了开机自启，该设置由当前 Windows 用户的注册表管理。

内置机甲猫和机甲狐，默认使用机甲猫。可以在「设置 → 宠物外观」切换，托盘图标会同步更新。

自定义形象放在 `%AppData%\BBPet\pets\<形象 ID>\`。每个形象包含 `config.json` 和同尺寸 PNG 帧，支持 `idle`、`eat` 和 `burp` 动画。`id` 要与文件夹名一致，可参考 [内置机甲猫配置](Assets/Pets/mecha/config.json)。修改形象文件后，可在设置中重新扫描。
可添加 `walk` 散步动画和 `lie` 卧趴动画。缺少 `walk` 时沿用待机帧，缺少 `lie` 时优先使用 `sleep`，再回退到待机帧。散步帧默认朝左，向右走时程序会镜像显示。各动画可用 `frameRate` 指定播放帧率，省略时沿用形象配置的帧率。
可以提供带透明背景的 `tray.png` 作为托盘头像，省略时使用待机首帧。

## 本地构建

使用 Windows x64、PowerShell 7 和 .NET 10 SDK。打包还需要与 SDK 匹配的 .NET 10 桌面运行时。
`global.json` 会在已安装的稳定版 .NET 10 SDK 中选择最新版本。

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
```

用 `dotnet run -c Debug` 调试时，宠物窗口会显示半透明蓝色背景，方便观察窗口边界。Debug 版使用 `%AppData%\BBPet.Debug` 和独立的单实例标识，且不注册托盘图标、不记录启动路径、不管理开机自启。可以通过宠物右键菜单退出。

生成免安装 ZIP 和校验文件。

```powershell
./scripts/Publish-Portable.ps1
Get-FileHash ./dist/BBPet-win-x64.zip -Algorithm SHA256
```

校验值应与 `dist/BBPet-win-x64.zip.sha256` 中的值一致。

## CI 与发版

[构建与发布工作流](.github/workflows/build-release.yml) 会在面向 `main` 的 PR、推送 `main` 或手动运行时构建免安装包。推送 `v*` 标签时，工作流会验证 ZIP 校验值并创建 GitHub Release，附上 ZIP 和 SHA-256 校验文件。例如，`v1.0.0` 发布正式版，`v1.0.0-rc.1` 发布预发行版。

本项目使用 SHA-256 Git 对象格式。配置新的远端仓库时请选择相同的对象格式。
