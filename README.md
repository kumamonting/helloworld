# HelloWorld

一个简单的 macOS 原生弹窗应用，打开一个对话窗口显示 `hello world!`。

## 本地编译与运行

```bash
swiftc main.swift -o HelloWorld
./HelloWorld
```

## GitHub Actions 编译

推送到 GitHub 后，`.github/workflows/build.yml` 会自动在 `macos-latest` 上编译生成 `HelloWorld.app` 并上传构建产物 `HelloWorld-macOS.zip`。
