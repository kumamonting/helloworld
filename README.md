# HelloWorld

一个使用 Swift（AppKit + CoreLocation）开发的原生 macOS 菜单栏（Menu Bar）天气应用，常驻系统顶部菜单栏，自动通过本机定位获取当前所在城市并显示对应的天气 emoji 与实时气温。

## 功能特性

- **常驻菜单栏无窗口打扰**：后台菜单栏模式运行（`LSUIElement`），不占用程序坞（Dock）位置，菜单栏实时显示天气 emoji、城市名与当前温度（如 `☀️ 香港 21°C`）。
- **本机定位与城市解析**：通过系统 `CoreLocation` 获取当前位置并反地理编码为中文城市名称。
- **实时天气详情**：调用 Open-Meteo 实时天气接口（免 API Key），点击菜单栏条目可展开查看 `hello world! 😄` 问候、天气状态、今日高低温、体感温度、湿度、风速及更新时间。
- **自动与手动刷新**：每 30 分钟自动更新天气，也支持在菜单中点击「刷新天气」手动刷新或点击「退出 HelloWorld」退出。

## 本地打包与运行

需要本机已安装 Xcode Command Line Tools（如未安装，可先运行 `xcode-select --install`）。

```bash
./build.sh
open HelloWorld.app
```

首次打开时，请在系统弹窗中允许 **HelloWorld** 访问定位服务，应用随后会出现在屏幕右上角菜单栏中。

## GitHub Actions（手动打包）

`.github/workflows/build.yml` 已关闭 `push` 自动触发，仅保留 `workflow_dispatch` 手动触发。如需通过 GitHub Actions 生成 `HelloWorld-macOS.zip`，可在仓库的 **Actions** 页面手动运行工作流。

## 项目文件说明

- `main.swift`：应用源码（菜单栏 UI、CoreLocation 定位与 Open-Meteo 天气查询）
- `build.sh`：本机一键编译、打包 `HelloWorld.app` 并执行本地签名的脚本
- `AppIcon.icns` / `AppIcon.png`：应用图标资源
- `.github/workflows/build.yml`：可选的手动 CI 打包工作流
