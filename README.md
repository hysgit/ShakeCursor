# 甩动鼠标放大指针

在 Windows 11 上运行 `ShakeCursor.exe` 后，快速左右或上下甩动鼠标，连续折返两次即可显示大箭头。继续移动时箭头跟随指针，停稳约 0.35 秒后消失。

工具在实际点击位置叠加可穿透的箭头，保留原有系统指针。箭头随显示器缩放，在右边和底边附近会转向屏幕内侧。系统隐藏指针时不显示箭头。

## 使用与移除

- 右击系统托盘中的白色箭头图标，可切换“登录时自动启动”或选择“退出”。
- 要彻底移除，先取消自动启动，再退出，删除 `%LOCALAPPDATA%\Programs\ShakeCursor` 文件夹。
- 启动项位于当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名为 `ShakeCursor`。

## 编译与测试

在此目录用 PowerShell 7 执行 `./build.ps1`，脚本使用系统自带的 .NET Framework 编译器生成 `bin\ShakeCursor.exe`，并运行手势和窗口测试。测试会在每个显示器上短暂显示箭头，不移动鼠标。更新程序时先退出旧版，再用新文件覆盖安装目录中的同名文件。
