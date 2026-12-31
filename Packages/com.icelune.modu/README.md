# Modu

**Build games, module by module.**

适用于 Unity 2022.3 的模块化框架。安装包提供 Audio、Debug、Flow、Save、Scene 和 UI。调用示例保存在完整仓库的 `Assets/Examples` 目录中。

## 安装 Modu

在 Unity 的 **Window → Package Manager → + → Add package from git URL** 中使用安装器地址。

```text
https://github.com/IceLune/Modu.git?path=/Packages/com.icelune.modu.installer#v0.1.0
```

1. 安装器加载后会打开依赖检查窗口，也可选择 **Modu → 安装与依赖检查**。
2. 核对待装包和复用项，点击 **安装缺失的包**。Unity 会一次性添加核心包及缺少的依赖，已有的包不会被安装器升级或删除。
3. 等待重新编译完成。R3 和 YooAsset 都是可选项，由项目自行安装。

**本地安装**时，解压完整源码或离线安装包，保留 Packages 下的同级目录。选择 **Add package from disk** 并打开 `Packages/com.icelune.modu.installer/package.json`。Unity 会用本地路径引用这些包，安装后请保留目录。

**自行管理依赖**时，先准备 UniTask、VContainer、Google.Protobuf 及其 Unsafe 运行库，再使用核心包地址。单独导入核心 TGZ 同样需要这些依赖。

```text
https://github.com/IceLune/Modu.git?path=/Packages/com.icelune.modu#v0.1.0
```

## 依赖检查

| 依赖 | 验证版本 | 识别方式 |
| --- | --- | --- |
| UniTask | 2.5.0 | UniTask.asmdef |
| VContainer | 1.20.0 | VContainer.asmdef |
| Google.Protobuf | 3.37.1 | Google.Protobuf.dll |
| Unsafe | 6.0.0 | System.Runtime.CompilerServices.Unsafe.dll |

安装器会检查已注册的包、当前构建平台的源码程序集和插件设置。Git 安装时，新增包锁定到安装器的同一提交。已安装的依赖保留原始来源。

- 自动复用同主版本且不低于表中基准的已知版本。检测到其他版本、重复程序集或不适用的平台设置时会停止，并显示冲突。可自行验证兼容性后走核心包入口。
- 放在 Assets 下的同名源码程序集通常没有版本信息。安装器会标注“版本未知”，请在确认前自行核对 API。仅有 UniTask 或 VContainer DLL 的项目需先处理程序集引用，安装器不会再添加一份源码。
- 工程已有编译错误时，请先修复这些错误，确保编辑器能加载安装器。重复检查不会重新安装已有包。
- 若使用过内置依赖的本地预览包，请先备份工程。关闭 Unity，在 `Packages/manifest.json` 中将核心路径和四个依赖路径一起换成新版独立包，已有外部依赖保留原来源。不要让内置版和独立依赖同时参与编译。两种布局的预发布版本号均为 `0.1.0`。

## 运行仓库示例

下载完整仓库，用 Unity Hub 打开仓库根目录。打开 `Assets/Game/Scenes/Main.unity` 并进入播放模式，`FlowTest` 会自动运行流程示例，日志输出到 Console。Audio、Flow、Save 和 UI 的示例源码位于 `Assets/Examples`。

## 在自己的项目中使用

普通脚本可直接引用模块。使用自定义 asmdef 时，在 Assembly Definition References 中按需添加对应程序集。脚本直接使用 UniTask 或 VContainer 类型时也要引用对应程序集。

| 程序集 | 使用入口 |
| --- | --- |
| Modu.Audio | 通过 IAudioService 控制音乐、音效和语音 |
| Modu.Debug | 在 VContainer 根作用域调用 RegisterDebug()，使用反引号键切换控制台 |
| Modu.Flow | 注册 IFlowService 和 FlowService，在流程阶段中返回下一步 |
| Modu.Save | 创建 FileSaveStorage 和 SaveService，默认序列化格式为 Protobuf |
| Modu.Scene | 使用 UnitySceneProvider 和 SceneService 加载、切换和卸载场景 |
| Modu.UI | 创建 UIContext 子类，在创建 UIService 前用 Configure 指定视图提供者 |

自定义 asmdef 中直接使用 Protobuf 消息时，请在 Override References 的预编译引用中添加 Google.Protobuf.dll。使用 TextMesh Pro 控件时，按 Unity 提示导入 TMP Essential Resources。

## 可选的 R3

基础 UI 不依赖 R3。需要响应式数据绑定时，按 [R3 官方 Unity 安装说明](https://github.com/Cysharp/R3#unity) 配置 R3 核心库及其依赖，并安装 Unity 包 `com.cysharp.r3`。仅复制 R3.dll 不会触发包检测。开发工程使用 R3 1.3.1。

Unity 检测到该包后会编译 `Modu.UI.R3` 程序集。原有 `using Modu.UI;` 和 `Proxy<TModel>.Observe` 用法保持不变。使用自定义 asmdef 的业务代码需添加 `Modu.UI.R3` 引用。如果启用了 Override References，请按需引用 R3.dll。移除 R3 前请先移除依赖代理的代码及其程序集引用。

## 可选的 YooAsset

未安装 YooAsset 时，UI 使用本地预制体。在界面注册表中将 Package 留空，配置预制体，再把注册表 Build() 的结果传给上下文的 Configure。也可以直接使用 LocalViewProvider.Register 注册视图。

安装 `com.tuyoogame.yooasset` 后会启用 Audio 和 Scene 的适配程序集，UI 默认使用 YooAssetViewProvider。宿主项目负责初始化资源包并加载清单。若仍使用本地预制体，请显式传入本地提供者。开发工程使用 YooAsset 3.0.7。

## 依赖和许可

原创代码采用 [MIT 许可](LICENSE.md)。详见 [第三方声明](Third%20Party%20Notices.md)。

Unity 通过 package.json 解析 UGUI、TextMesh Pro 和内置模块。UniTask、VContainer、Protobuf 和 Unsafe 均为独立依赖。第三方许可仅适用于对应组件。
