# Modu Installer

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

## 许可

安装器采用 [MIT 许可](LICENSE.md)。每项依赖保留自己的许可。
