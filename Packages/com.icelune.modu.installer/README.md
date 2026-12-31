# Modu Installer

## 安装 Modu

在 Unity 的 **Window → Package Manager → + → Add package from git URL** 中使用安装器地址。

```text
https://github.com/IceLune/Modu.git?path=/Packages/com.icelune.modu.installer#v0.1.0
```

1. 安装器加载后会打开依赖检查窗口，也可选择 **Modu → 安装与依赖检查**。
2. 上面的 v0.1.0 发布版使用 **安装缺失的包**。要使用新版插件管理界面，请从当前源码的完整 Packages 目录通过 **Add package from disk** 选择 `com.icelune.modu.installer/package.json`。
3. 在新版中点击单行 **安装**，或勾选多项后点击 **安装所选**。初次打开会预选缺失的框架包。只需要可选插件时可先点 **清空**，也可直接使用行内按钮。安装器会列出需要同时安装的依赖，保留已有包。

**常用组合** 可保存当前勾选，或保存本项目已安装的目录项。在本机另一个项目中载入后，确认勾选并点击 **安装所选**。组合记录包名，不复制项目的版本、路径和注册表。**+ Git 地址** 可单独安装受信任的 HTTPS Git 包，不加入常用组合。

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

安装器检查已注册的包、当前构建平台的源码程序集和插件设置。Modu 仓库中的包从安装器的 Git 提交或本地同级目录获取。单独嵌入安装器时，缺少的同级包使用 Modu v0.1.0 的固定提交。

可选目录包括 R3、YooAsset、MessagePipe、MessagePipe.VContainer、PrimeTween、ZLinq 和 Luban。MessagePipe 及其适配包来自 Cysharp 同一固定提交。PrimeTween 从 npm 下载并校验 SHA-512，请随项目保留生成的 `Packages/com.kyrylokuzyk.primetween-1.5.3.tgz`。已有的注册表安装会直接复用。

- 自动复用同主版本且不低于表中基准的已知版本。检测到其他版本、重复程序集或不适用的平台设置时会停止，并显示冲突。可自行验证兼容性后走核心包入口。
- 放在 Assets 下的同名源码程序集通常没有版本信息。安装器会标注“版本未知”，请在确认前自行核对 API。仅有 UniTask 或 VContainer DLL 的项目需先处理程序集引用，安装器不会再添加一份源码。
- 工程已有编译错误时，请先修复这些错误，确保编辑器能加载安装器。重复检查不会重新安装已有包。
- 若使用过内置依赖的本地预览包，请先备份工程。关闭 Unity，在 `Packages/manifest.json` 中将核心路径和四个依赖路径一起换成新版独立包，已有外部依赖保留原来源。不要让内置版和独立依赖同时参与编译。两种布局的预发布版本号均为 `0.1.0`。

## 许可

安装器采用 [MIT 许可](LICENSE.md)。每项依赖保留自己的许可。
