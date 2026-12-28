# Kimi Code 用量小窗

一个简洁的 Kimi Code 本机用量统计小工具：桌面小窗点击标签切换 **近 7 天 / 近 30 天**，显示输入 tokens、输出 tokens、缓存命中率、按 DeepSeek V4.1 Flash 官方价格折算的等效费用（等效DSF），以及 ODG（OpenDesign）5 小时 / 7 天额度。

## 直接使用（推荐）

下载仓库里的 `KimiUsageWidget.exe`，双击运行即可。

- 单文件 exe，约 24 KB，依赖 Windows 10/11 自带的 .NET Framework 4.8，无需安装 Python
- 读取 `%USERPROFILE%\.kimi-code\sessions\` 下的 `usage.record`（设置过 `KIMI_CODE_HOME` 时读取该目录）
- Token 统计只在本机读取和计算，不读取对话正文或 API Key；ODG 额度通过本机 `%USERPROFILE%\.amr\config.json` 里的登录凭据请求 OpenDesign 官方接口获取（无凭据时显示未登录）
- 顶部一行：`等效DSF：¥x.xx`、`更新于 HH:mm:ss` 和刷新图标 `↻`（点击手动刷新）
- 中间卡片：点击 `近 7 天` / `近 30 天` 标签切换数据，显示输入 tokens、输出 tokens、缓存命中率、请求次数
- 底部一行：`ODG：5h xx.x% · 7d xx.x%`（悬停查看重置时间）
- 窗口置顶、紧凑宽度（约 305px），每 60 秒自动刷新
- 点击关闭按钮会缩到系统托盘，单击/双击托盘图标恢复显示，托盘右键菜单「退出」才真正结束程序
- 标题栏只有关闭按钮（无最小化/最大化）

首次打开若 Windows 提示缺少 .NET Framework，请安装 .NET Framework 4.8（Windows 10/11 一般已内置）。

## 统计口径

- **输入 tokens**：总输入 = 未命中缓存输入 + 缓存读取 + 缓存创建
- **输出 tokens**：模型输出
- **缓存命中率**：全部请求的缓存读取 token ÷ 总输入 token（token 加权，不是按请求数简单平均）
- **ODG 额度**：显示 OpenDesign 的 5 小时 / 7 天剩余百分比（`ODG：5h xx.x% · 7d xx.x%`），悬停可看重置时间；凭据来自 `%USERPROFILE%\.amr\config.json`（OpenDesign/vela 登录后生成）
- **等效DSF**：按 DeepSeek 官方 `deepseek-flash`（DeepSeek-V4.1-Flash-1214）人民币价格估算
  - 缓存未命中输入：高峰 ¥2 / 空闲 ¥1 每百万 tokens
  - 缓存命中输入：高峰 ¥0.04 / 空闲 ¥0.02 每百万 tokens
  - 输出：高峰 ¥8 / 空闲 ¥4 每百万 tokens
  - 高峰时段：北京时间周一至周五 9:00–12:00、14:00–18:00；Web 端节假日规则未纳入，节假日白天会按高峰价略多算一点

## 目录结构

```text
.
├── KimiUsageWidget.exe   可直接运行的单文件程序
├── KimiUsageWidget.cs    主程序源码
├── app.manifest          DPI 感知清单
├── kimi_usage.ico        窗口/托盘图标
├── README.md
└── python/               早期 Python 版（可选）
```

使用 Windows 自带的 .NET Framework 4.8 C# 编译器构建：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe ^
  -out:KimiUsageWidget.exe ^
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll -r:System.Core.dll ^
  -win32manifest:app.manifest -win32icon:kimi_usage.ico ^
  -resource:kimi_usage.ico,kimi_usage.ico KimiUsageWidget.cs
```

## Python 版（旧版，可选）

`python/` 目录保留了早期 Python 版：`kimi_usage_simple.py`、`打开用量.bat`、`kimi_usage.ico`，需要本机安装 Python 3 并带 Tkinter。Python 版只包含本地用量统计（不含 ODG 额度），推荐优先使用 exe。

## 许可

个人自用工具，无官方关联。DeepSeek 价格以官方页面为准，估算结果仅供参考。
