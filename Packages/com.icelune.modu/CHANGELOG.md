# 更新记录

## 0.1.0

- 提供独立的 Modu 安装器，识别项目已有依赖，按需补装缺少的包。核心包不再内置 UniTask、VContainer、Protobuf 和 Unsafe。
- R3 改为可选依赖，使用 `Proxy<TModel>` 的自定义程序集需引用 `Modu.UI.R3`。
- 提供可通过 Git URL 安装的 Unity 2022.3 包，包含六个框架模块及 Flow、UI 源码生成器。
- Audio、Flow、Save 和 UI 示例统一放在开发工程的 `Assets/Examples` 中，安装包不包含示例。
- 未安装 YooAsset 时可使用本地 UI 预制体。
