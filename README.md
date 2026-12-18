# HelloWorld

一个使用 Swift（AppKit + CoreLocation）开发的原生 macOS 桌面应用，在主窗口中显示问候语（`hello world! 😄`）并通过本机定位获取当前所在城市的实时天气信息。

## 功能特性

- **原生窗口与自定义图标**：独立的 macOS 主窗口，内置自定义应用图标（`AppIcon.icns` / `AppIcon.png`）。
- **本机定位与城市解析**：通过系统 `CoreLocation` 获取当前位置并反地理编码为中文城市名称。
- **实时天气展示**：调用 Open-Meteo 实时天气接口（免 API Key），展示当前温度、天气状态图标、今日高低温、体感温度、湿度及风速。
- **快捷操作**：支持点击「刷新天气」或按 `⌘R` 重新获取天气，按 `⌘Q` 或关闭窗口退出。

## 本地打包与运行

需要本机已安装 Xcode Command Line Tools（如未安装，可先运行 `xcode-select --install`）。

```bash
./build.sh
open HelloWorld.app
```

首次打开时，请在系统弹窗中允许 **HelloWorld** 访问定位服务，以便获取所在城市并显示天气。

## GitHub Actions（手动打包）

`.github/workflows/build.yml` 已关闭 `push` 自动触发，仅保留 `workflow_dispatch` 手动触发。如需通过 GitHub Actions 生成 `HelloWorld-macOS.zip`，可在仓库的 **Actions** 页面手动运行工作流。

## 项目文件说明

- `main.swift`：应用源码（主窗口 UI、CoreLocation 定位与 Open-Meteo 天气查询）
- `build.sh`：本机一键编译、打包 `HelloWorld.app` 并执行本地签名的脚本
- `AppIcon.icns` / `AppIcon.png`：应用图标资源
- `.github/workflows/build.yml`：可选的手动 CI 打包工作流
