# MiniMap for DKAS · 行动小队小地图

《破门而入：行动小队》的 Windows 小地图。在本地关卡中显示玩家、存活敌人、人质和楼层结构，顶栏指示最近敌人的方向。支持全图和跟随两种视图。

**[下载 v1.0.0 使用包](https://github.com/1813644081/MiniMap-For-DKAS/releases/download/v1.0.0/MiniMap-For-DKAS-v1.0.0-Build8023066.zip)** · [发布说明](https://github.com/1813644081/MiniMap-For-DKAS/releases/tag/v1.0.0) · [使用说明](使用说明.txt) · [校验值](release/SHA256SUMS.txt)

适配 Windows 版 Steam **Build 8023066**，需要 .NET Framework 4.8。程序校验 `ActionSquad.exe` 的 SHA-256，只读游戏状态。联网模式下小地图自动隐藏。

| 全图 | 跟随 |
| :---: | :---: |
| ![1-1 全图模式](docs/images/overview.png) | ![1-1 跟随模式](docs/images/follow.png) |

预览图由第一关实测角色坐标和本机关卡地形绘制。青色箭头代表玩家，红点代表敌人，黄色菱形代表人质。白色弧线标出直线距离最近的敌人。跟随模式下，地图边缘的红箭头指向范围外的敌人。

## 开始使用

1. 下载并解压 [Windows 使用包](https://github.com/1813644081/MiniMap-For-DKAS/releases/download/v1.0.0/MiniMap-For-DKAS-v1.0.0-Build8023066.zip)，双击 `行动小队小地图.exe`。已启动游戏时会自动连接，否则会尝试通过 Steam 启动游戏。
2. 进入本地关卡，小地图默认出现在右上角。建议使用窗口化或无边框全屏。无需将文件复制到游戏目录。
3. 右键点击系统托盘里的小地图图标可调整背景深浅或单独退出。关闭游戏后，小地图会自动退出。

| 快捷键 | 游戏处于前台时的功能 |
| --- | --- |
| F6 | 显示或隐藏小地图 |
| F7 | 切换全图和跟随 |
| F8 | 循环切换三档尺寸 |
| F9 | 切换屏幕角落 |
| F10 | 显示或隐藏人质标记 |

## 验证范围

- 第一关实机采样确认了角色位置、移动、朝向、生命值、门窗变化及任务结算状态。
- 离线检查覆盖 84 张战役地图、4 种分辨率和 2 种视图。另完成 1,500 帧屏幕外透明窗口测试。详见 [检查记录](verification/checks.txt)。
- 最终版在游戏中叠加显示、快捷键和切关表现还需实机确认。特殊模式与第三方关卡未专门验证。

## 构建

在 Windows PowerShell 或 PowerShell 7 中切换到解压目录，执行下面的命令。使用随 .NET Framework 4.8 安装的 C# 编译器，不依赖 NuGet、额外游戏 SDK 或在线服务。

    .\build.ps1

输出位于 out\SquadMap.exe。正式包将它命名为“行动小队小地图.exe”。在托盘菜单中可以修改设置，详见使用说明.txt。

## 本地测试

重新生成离线测试数据需要 Python 3.9 或更高版本和本机的游戏目录。脚本只读游戏文件。根据实际安装位置替换路径。

    .\build.ps1 -Test -GamePath 'E:\SteamLibrary\steamapps\common\Door Kickers - Action Squad'

这会读取 missions.xml 中列出的地图，生成 out\maps.tsv。它只给离线测试提供地形和出生点。正式 EXE 不包含这份表，运行时直接读取关卡中的活跃对象。

如需额外测试图层，进入 out 目录执行以下命令。测试在桌面范围外使用与主程序相同的窗口类，检查原生位置、尺寸、显隐、窗口样式和 GDI 资源。它不会启动或控制游戏。

    .\Check.exe .\maps.tsv --layer

运行下面的可选诊断命令时，请先自行进入本地任务。检查器会在 out 目录输出两张小地图 PNG，并统计 120 帧读取与绘制耗时。

    .\Check.exe live

主程序支持 --wait 和 --diagnostics。后者只等待游戏，采用默认设置，不修改偏好，在 EXE 目录记录本地状态日志和最多 28 张小地图位图。日志可能包含关卡号与角色坐标。常规运行不会生成这些文件。

## 代码

- src/GameFeed.cs 校验构建，以只读权限打开游戏，检查本地关卡状态、角色类型、当前生命、朝向、隐藏状态和地形。每帧二次核对列表，切关时丢弃不一致的帧。没有写入游戏进程或安装组件的逻辑。
- src/Model.cs 负责过滤对象，计算最近敌人和有效地图范围。坐标基于关卡左上角，纵轴朝下。
- src/Renderer.cs 负责地图投影和绘制。全图模式裁掉空白，跟随模式投影画外方向。
- src/OverlayWindow.cs 通过 UpdateLayeredWindow 显示预乘透明位图，复用 DIB，并保持鼠标穿透。
- src/Hotkeys.cs 只在游戏处于前台时注册 F6 至 F10。src/Program.cs 负责连接、托盘菜单、自动退出和 Steam 启动。src/Options.cs 管理本地偏好。
- tests 目录提供可控的字段回放、跨地图投影检查与窗口压力测试。TEST_FIXTURES 条件编译代码只用于测试程序。
- maptools/extract_maps.py 可从用户本机的 .dkas 文件提取对照数据。发行包和源码包都未附带游戏文件或玩家存档。
