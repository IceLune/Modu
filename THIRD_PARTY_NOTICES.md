# 第三方组件声明

[MIT 许可证](LICENSE) 适用于本项目的原创代码。独立依赖包保留各自的许可，分发时请同时保留相关文件。

- [UniTask 2.5.0](Packages/com.cysharp.unitask/LICENSE) 和 [VContainer 1.20.0](Packages/jp.hadashikick.vcontainer/LICENSE.txt) 使用 MIT 许可。VContainer 的程序集配置根据 Unity 版本启用 UniTask 集成。
- [Google.Protobuf](Packages/com.icelune.modu.protobuf/Google.Protobuf.LICENSE.txt) 使用 BSD 3-Clause 许可。
- [System.Runtime.CompilerServices.Unsafe](Packages/com.icelune.modu.unsafe/Unsafe.LICENSE.txt) 使用 MIT 许可，另见[第三方声明](Packages/com.icelune.modu.unsafe/Unsafe.THIRD-PARTY-NOTICES.txt)。

## 开发工程

以下组件位于框架包目录之外。分发完整工程时请保留各组件的许可和署名。

- [Luban Unity 包](Packages/com.code-philosophy.luban/LICENSE)、[MessagePipe](Packages/com.cysharp.messagepipe/LICENSE.md)、[MessagePipe.VContainer](Packages/com.cysharp.messagepipe.vcontainer/LICENSE.md)、[R3](Packages/com.cysharp.r3/LICENSE.md) 和 [ZLinq](Packages/com.cysharp.zlinq/LICENSE.md) 使用 MIT 许可。R3 内的其他运行库声明见 [Runtime/Plugins](Packages/com.cysharp.r3/Runtime/Plugins) 下的相应目录。
- [YooAsset 3.0.7](Packages/com.tuyoogame.yooasset/LICENSE.md) 使用 Apache-2.0。此工程省略了上游可选示例资源，已在 [变更记录](Packages/com.tuyoogame.yooasset/CHANGELOG.md) 中注明。
- [TextMesh Pro](Packages/com.unity.textmeshpro/LICENSE.md) 适用 Unity Companion License。相关资源请同时参阅 [Liberation Sans 字体许可](Assets/TextMesh%20Pro/Fonts/LiberationSans%20-%20OFL.txt) 和 [EmojiOne 署名](Assets/TextMesh%20Pro/Sprites/EmojiOne%20Attribution.txt)。

本地 Luban 命令行工具及其依赖未纳入 Git。编辑器插件及 Unity 注册表依赖由开发工程的 Package Manager 解析。
