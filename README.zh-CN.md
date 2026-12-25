# TaskRoom Free

**每件事放在自己的 Windows 桌面上，按一个快捷键就到。**

[English](README.md) · 简体中文

![TaskRoom 的切换框：列出全部桌面的名字、编号和留言，上面可以直接打字](docs/images/switcher.png)

### [下载（Windows 11）](https://github.com/taskroom-app/taskroom/releases/latest)

免费，开源。支持 Windows 11 24H2 及以后的版本，64 位 Intel 或 AMD 电脑。不用注册，没有广告，不联网。

## 解决什么问题

Windows 11 自带多桌面，但几件最常做的事都要好几步：

| 想做的事 | 只用 Windows | 用 TaskRoom Free |
|---|---|---|
| 从第 1 个桌面到第 4 个 | 按三次 `Win+Ctrl+→`，或者打开任务视图 | `Ctrl+Alt+4` |
| 回到刚才那个桌面 | 自己记着在左边还是右边 | `Ctrl+Alt+\`，再按一次又切回来 |
| 把窗口挪到别的桌面 | 打开任务视图，拖过去 | `Ctrl+Alt+Shift+\` |
| 挪错了 | 找到窗口，再拖回来 | `Ctrl+Alt+Shift+Z` |
| 看看自己在哪个桌面 | 打开任务视图 | 屏幕角落的小标签一直写着 |
| 想起来刚才做到哪了 | | 切回来时显示你的留言 |

TaskRoom 用的就是 Windows 自己的桌面。`Win+Tab`、`Win+Ctrl+←/→` 照样能用。哪天不用 TaskRoom 了，桌面和窗口都还在原处。

## 能做什么

**切换。** 回到上一次用的桌面、按编号跳、切到上一个或下一个。也可以打开列表，打几个字再按 Enter；打一个还没有的名字，就新建一个桌面。

**挪窗口。** 把当前窗口送走，自己留在原地；带着窗口一起过去；或者勾选几个开着的窗口一起挪。音乐这类程序，可以让它在所有桌面都显示。

**知道自己在哪。** 小标签上写着桌面的编号和名字。可以给桌面留一句话，例如「等小王的数据」，下次切回来就会看到。

**不想让别人看到的收起来。** 选好程序，例如聊天软件，按一个快捷键，它们的窗口全部收走并且静音，再按一次都放回来。共享屏幕之前，另一个快捷键只留当前窗口。

**顺手的小功能。** 给程序贴一张便签，用到那个程序时它就出现。显示器拔掉再插回来，窗口回到原来的位置。有窗口突然跳到最前面，可以查是哪个程序。

![贴在程序窗口上的便签，和列着常用快捷键的小卡片](docs/images/notes.png)

### 快捷键

| 快捷键 | 作用 |
|---|---|
| `Ctrl+Alt+Enter` | 列出全部桌面，查找或新建 |
| `Ctrl+Alt+\` | 回到上一次用的桌面，再按一次切回来 |
| `Ctrl+Alt+1` … `9` | 按编号跳到那个桌面 |
| `Ctrl+Alt+[` 和 `]` | 上一个、下一个桌面 |
| `Ctrl+Alt+Shift+\` | 把当前窗口送到上一次用的桌面，自己留在原地 |
| `Ctrl+Alt+Shift+[` 和 `]` | 带着当前窗口去上一个、下一个桌面 |
| `Ctrl+Alt+Shift+Z` | 撤销上一次挪窗口 |
| `Ctrl+Alt+X` | 收起选好的程序并静音，再按一次放回来 |
| `Ctrl+Alt+Shift+X` | 共享屏幕前只留当前窗口，再按一次放回来 |
| `Ctrl+Alt+Shift+M` | 给当前程序贴便签 |

一开始只记两个就够：`Ctrl+Alt+Enter` 和 `Ctrl+Alt+\`。改名、删除、写留言、挑窗口这些都在列表里做，按 `F1` 能看到全部按键。表里的快捷键都可以在设置里改。

在 Word 和 WPS 里，`Ctrl+Alt+1` 到 `3` 是设置标题用的，所以它们在最前面时，TaskRoom 会把数字键让出来。

**快捷键被别的程序占了怎么办？** TaskRoom 会自动换成备用的，实际用的是哪个，看托盘菜单或设置。很多欧洲键盘用 AltGr（等于 `Ctrl+Alt`）打 `@`、`€` 这些字，TaskRoom 会查你装了哪些键盘，不去抢这些组合；数字键会整组换成 `Ctrl+Alt+Shift+1` … `9`，或者 `Ctrl+Alt+Win+1` … `9`。

## 免费版和完整版

管理桌面要用的，免费版都有。没有使用期限，没有点不了的按钮，也不弹窗；只在托盘菜单里和设置的最下面放了完整版的链接。微软商店里的完整版多两样东西，适合同时做好几个项目、或者按小时收费的人。

| | TaskRoom Free | [TaskRoom 完整版](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github) |
|---|:---:|:---:|
| 切换、新建、改名、删除桌面 | ✓ | ✓ |
| 送走窗口、带窗口过去、撤销 | ✓ | ✓ |
| 桌面标签、留言、便签 | ✓ | ✓ |
| 收起不想让别人看到的程序，共享屏幕前清场 | ✓ | ✓ |
| 重新接上显示器后，窗口回到原位 | ✓ | ✓ |
| 改快捷键，用命令行控制 | ✓ | ✓ |
| **一键开工**：一次打开一个桌面的全部程序、文件夹和网页，也可以让某个程序总是开在某个桌面 | | ✓ |
| **桌面用时**：按天、按月看每个桌面用了多久，补上开会的时间，填每小时收费，导出 Excel | | ✓ |
| 安装 | 在这里下载，没有代码签名 | 微软商店，有签名 |
| 更新 | 自己下载新版本 | 自动更新 |
| 源代码 | 公开，GPL-3.0 | 不公开 |
| 价格 | 免费 | £5.99，买一次一直用，先免费试用 30 天 |

其他国家和地区的价格以商店里显示的为准。

![只有完整版才有：一个月里每个桌面的用时和金额、每小时收费、导出 Excel 的按钮](docs/images/hours.png)

*桌面用时，图里是示例数据。这个窗口只有完整版才有，TaskRoom Free 里没有。*

**[在微软商店免费试用完整版 30 天](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github)**

*2026 年 12 月：完整版的公开版还在等微软审核。商店页面暂时打不开的话，过几天再试。*

两个版本用的是同一批 Windows 桌面，所以换到哪一个，桌面和名字都在。留言、便签和设置各存各的，不会带过去。两个不要同时开，会抢快捷键：打开完整版之前，先退出 TaskRoom Free。忘了也没关系，TaskRoom Free 过几秒会自己退出，这时把完整版重新打开一次，它的快捷键就齐了。

## 安装

1. 到[最新版本](https://github.com/taskroom-app/taskroom/releases/latest)下载安装程序 `TaskRoom-Free-Setup-…-x64.exe`。它只装给当前用户，不需要管理员权限。不想安装的话，下载 zip，解压后双击 `TaskRoomFree.exe`。
2. 核对文件。在下载文件夹里打开 PowerShell，运行：

   ```powershell
   Get-FileHash .\TaskRoom-Free-*-x64.*
   ```

   结果要和发布页上 `SHA256SUMS.txt` 里同名文件的那一行一样，大小写不用管。对不上就删掉重新下载。
3. 双击运行。第一次打开有一分钟的引导，直接用你自己的窗口试最重要的几个键。截图是英文界面，中文 Windows 上打开就是中文。

   <img src="docs/images/tour.png" width="560" alt="引导的第一页，有「花 1 分钟试一下」和跳过两个按钮">

**Windows 多半会弹出警告。** 这里的文件没有代码签名，Windows 不知道是谁做的，所以 SmartScreen 可能提示「Windows 已保护你的电脑」。这个提醒是对的：先核对 SHA-256，再决定要不要用。确定要用，就点「更多信息」，再点「仍要运行」。如果开着「智能应用控制」，Windows 可能直接拦下来，没有继续的选项。请不要为此关掉它，微软商店里的[完整版](https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=github)是有签名的。

**更新。** TaskRoom Free 不联网，所以不会告诉你有新版本。想收到通知，可以在 GitHub 上点 **Watch** → **Custom** → **Releases**。更新时直接运行新的安装程序，设置和留言都会保留。

**卸载。** 在 Windows 的「设置 → 应用」里卸载。收起的窗口会先放回来，然后问你要不要把设置也删掉。用 zip 的话，先在托盘菜单里取消「开机自动启动」，再点「退出」，然后删掉文件夹。

## 系统要求

- Windows 11 24H2 或更新的版本（内部版本 26100 起）。按 `Win+R` 输入 `winver` 就能看到。
- 64 位 Intel 或 AMD 处理器，不支持 Arm 版 Windows。
- 不用另外安装 .NET。
- 界面有中文、英语、日语、韩语和泰语，默认跟着 Windows 走。

## 隐私

TaskRoom Free 不联网，不用注册，没有广告，也没有任何统计。完整版的链接，你点了才会打开商店或浏览器。

它只在你的电脑上保存这些内容，位置是 `%LOCALAPPDATA%\TaskRoom Free`：

- 设置、桌面名字、留言、便签，以及你选的哪些程序要收起来、哪些要在所有桌面显示
- 哪个开着的窗口属于哪个桌面，只记 Windows 给的编号
- 程序收着的时候：收了哪些窗口、原来在哪、静音了哪些程序
- 查问题用的日志：时间、出错信息、桌面切换、按过的 TaskRoom 快捷键，以及被挪动或跳到最前面的程序名。最后一项可以关掉

窗口标题只在列表里显示，不保存。日志里没有你打的字。想全部删掉，先退出程序，再删这个文件夹。

两个版本共有的部分，[完整版的隐私政策](https://taskroom-app.github.io/privacy/)也是这么写的。

## 原理和限制

新建桌面、把别的程序的窗口挪到另一个桌面，Windows 没有给程序提供公开的办法。TaskRoom 和其他同类工具一样，用的是 Windows 内部没有公开的接口，所以：

- **Windows 大更新以后可能用不了。** TaskRoom 每次启动都会先检查这些接口和预期的一不一样，再把读到的内容和 Windows 自己的记录对一遍。对不上就告诉你，什么都不动，也不启动。这时要等 TaskRoom 出新版本。
- 开发和测试用的是 26H2（内部版本 26300）。24H2 和 25H2 用的是同一套接口，但没有逐个测过，遇到问题请[告诉我](https://github.com/taskroom-app/taskroom/issues)。
- 以管理员身份运行的程序，窗口挪不了。
- 收起来的程序还是可能弹出 Windows 通知，介意的话打开「请勿打扰」。它们的窗口放在一个临时桌面上，按 `Win+Tab` 能看到。
- 计算器这类商店应用共用一个外框程序，不能单独收起某一个。
- 浏览器只能整个收起，不能只收一个网页。

TaskRoom 不会关闭你的程序。退出时，收起来的窗口会先全部放回来。

## 命令行

`taskroomctl.exe` 和程序在同一个文件夹里，可以在脚本里用，例如配合 AutoHotkey：

```powershell
taskroomctl switch 写周报        # 切到这个桌面，没有就新建
taskroomctl goto 2               # 按编号
taskroomctl back
taskroomctl note . "登录接口改到一半"    # 给当前桌面留言
taskroomctl private on
taskroomctl help                 # 全部命令
```

只有这台电脑上你自己的 Windows 账户能用它。

## 自己编译

需要 Windows 11 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
git clone https://github.com/taskroom-app/taskroom.git
cd taskroom
dotnet build TaskRoom.slnx -c Release
dotnet run --project tests/TaskRoom.Tests
.\src\TaskRoom.App\bin\Release\net10.0-windows\TaskRoomFree.exe
```

`installer\build.ps1` 用来做 zip 和安装程序。

## 参与

欢迎报告问题、改翻译、写代码，用中文就行。写代码之前请先看 [CONTRIBUTING.md](CONTRIBUTING.md)（英文）：你提交的内容也可能用在收费的完整版里，提交时要勾选同意。安全问题请按 [SECURITY.md](SECURITY.md) 里的地址发邮件，不要发到公开的 issue。每个版本改了什么，见[更新记录](CHANGELOG.md)。

有问题可以[提 issue](https://github.com/taskroom-app/taskroom/issues)，或者写信到 taskroomapp@outlook.com。

## 许可

Copyright © 2026 Henri Wang。TaskRoom Free 按 [GNU 通用公共许可证第 3 版](LICENSE)发布，只限第 3 版（GPL-3.0-only）。TaskRoom 这个名字和图标不在许可范围内：发布你自己改的版本时，请换一个名字和图标。

桌面接口的定义来自 [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop)（MIT 许可），见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
