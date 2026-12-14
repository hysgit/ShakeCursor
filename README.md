# 甩动鼠标放大指针

在 Windows 11 上运行 `ShakeCursor.exe` 后，快速、大幅地左右或上下甩动鼠标。在 0.55 秒内沿同一轴连续折返四次，且五段行程每段至少达到 160 个逻辑像素时，彩色箭头开始平滑放大。

触发后，甩动越快，箭头越大。减速时箭头逐渐缩小，持续慢移或停下都会恢复系统指针。缩小途中重新加速，箭头会从当前大小继续放大。工具按每段移动的路程测速，并平滑处理换向时的短暂波动。

工具使用置顶透明窗口绘制箭头，鼠标点击仍由下方应用接收。箭头随显示器缩放，始终朝左上，尖端对准点击位置。动画期间，工具检查置顶状态后临时隐藏原指针。若未能置顶、指向其他置顶窗口或靠近屏幕右边和底边，则保留原指针。动画结束或退出时恢复系统指针，原有光标方案保持不变。

## 使用与移除

- 右击系统托盘中的彩色箭头图标，可切换“登录时自动启动”或选择“退出”。
- 要彻底移除，先取消自动启动，再退出，删除 `%LOCALAPPDATA%\Programs\ShakeCursor` 文件夹。
- 启动项位于当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值名为 `ShakeCursor`。

## 编译与测试

从 GitHub 或 GitLab 任选一个仓库获取源码，然后进入克隆生成的目录。

- GitHub 用 `git clone git@github.com:hysgit/ShakeCursor.git`
- GitLab 用 `git clone git@gitlab.woslx.com:huangyue/shakecursor.git`

在此目录用 PowerShell 7 执行 `./build.ps1`，脚本使用系统自带的 .NET Framework 编译器生成 `bin\ShakeCursor.exe`，并运行手势和窗口测试。测试会在每个显示器上短暂显示箭头，不移动鼠标。更新程序时先退出旧版，再用新文件覆盖安装目录中的同名文件。
