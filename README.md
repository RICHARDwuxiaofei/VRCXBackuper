# VRCX 备份助手

在 [GitHub Releases](../../releases/latest) 下载 `VRCXBackuper.exe`，双击即可在 Windows 10 或 11 上打开。

- **VRCX 数据目录**默认为当前 Windows 账户的 `%APPDATA%\VRCX`，通常是 `C:\Users\用户名\AppData\Roaming\VRCX`。点**更改目录…**可选择其他 VRCX 数据文件夹，或选择包含 `VRCX` 的 `Roaming` 文件夹。选择会保存在本机，可随时点**恢复默认**。
- **立即备份**把选定的数据目录压缩为带日期时间的 ZIP，保存在数据目录的上一级。用**选择保存位置…**可以直接备份到 U 盘或其他目录。
- **还原**时，把单个 ZIP 或 RAR 拖入窗口，启动器会先检查压缩包格式、目录结构和 `VRCX.sqlite3` 的数据表。也可粘贴完整文件路径后按回车，或通过**浏览…**选择文件，再点**还原并覆盖**。支持带 `VRCX` 外层目录的备份，也支持数据库文件直接位于压缩包根目录的备份。
- 启动器比较压缩包里和本机的数据库及设置文件时间，数据库时间也会考虑含有数据的 `VRCX.sqlite3-wal`。备份较旧、时间相同、无法判断或文件名没有完整 `VRCX` 字样时，会显示文件名和比较结果供确认。
- 备份和还原都需要先从系统托盘完全退出 VRCX。操作期间若检测到 VRCX 启动，操作会停止。
- 还原会先解压并检查，然后替换选定的数据目录。旧目录会保存在同级的 `目录名.previous-日期时间`，可在完全退出 VRCX 后通过重命名目录回退。旧目录需要自行清理。
- 如果同步程序使目录无法整体移动，启动器会逐项处理其中的文件和子目录。若具体文件无法移动，启动器会停止还原并尝试回退。

程序使用 Windows 自带的 .NET Framework、`tar.exe` 和 SQLite。修改源码后，在 Windows PowerShell 执行下列命令即可重新生成启动器。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```
