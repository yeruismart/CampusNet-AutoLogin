# 图标素材

- `app-icon-1024.png`：最终透明母版（RGBA，1024×1024）。
- `app.ico`：Windows 多尺寸图标，内含 16、20、24、32、40、48、64、128、256 px，八档小尺寸与 256 px 均为保留透明度的 PNG 帧。
- `app-icon-256.png`：用于 README 和发布说明的 256 px 预览。

图标由 WorkBuddy 的 ImageGen 于 2026-12-31 生成（蓝色圆角方形、Wi‑Fi 信号、盾牌、闭锁与循环箭头）。WorkBuddy 清除了生成图右下角的一处杂点；随后由本地脚本移除了圆角之外的白色背景，保留原始白蓝渐变和抗锯齿边缘。`app-icon-1024.png` 是本仓库保留的最终透明母版，不含原始残点。

`build.ps1` 通过 `/win32icon:assets\app.ico` 把图标嵌入 EXE，设置窗口的资源管理器标题栏也使用该图标。运行应用不需要 Pillow；仅维护图标时可执行 `python tools/make_icon.py` 从母版重建 `app.ico` 与 256 px PNG（测试环境 Pillow 12.3）。
