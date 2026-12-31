# Modu

**Build games, module by module.**

Unity 2022.3.62f3c1 示例工程，包含流程、场景、界面、音频、存档和调试六个模块。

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

参阅[安装器说明](Packages/com.icelune.modu.installer/README.md)和[核心包文档](Packages/com.icelune.modu/README.md)。

## 运行开发工程

1. 用 Unity Hub 打开仓库根目录。
2. 打开 [Main.unity](Assets/Game/Scenes/Main.unity)，进入播放模式。场景里的 `FlowTest` 会自动运行流程示例，结果输出到 Console。

编辑器和开发构建中，默认用反引号键打开调试控制台。

## 从哪里读代码

[GameLifetimeScope.cs](Assets/Game/Bootstrap/GameLifetimeScope.cs) 负责组装服务。[Examples](Assets/Examples) 提供调用示例，[Tests](Tests) 存放独立验证工程使用的脚本和测试数据。

| 模块 | 主要用途 |
| --- | --- |
| [Flow](Packages/com.icelune.modu/Modules/Flow) | 启动流程、切换阶段、等待退出清理 |
| [Scene](Packages/com.icelune.modu/Modules/Scene) | 预加载、激活、替换和卸载场景 |
| [UI](Packages/com.icelune.modu/Modules/UI) | 管理页面栈、弹窗、视图缓存和资源绑定 |
| [Audio](Packages/com.icelune.modu/Modules/Audio) | 管理音频库、音源池和分组音量 |
| [Save](Packages/com.icelune.modu/Modules/Save) | 使用 Protobuf 读写存档，校验主档并在需要时恢复备份 |
| [Debug](Packages/com.icelune.modu/Modules/Debug) | 注册命令、查询日志和显示性能数据 |

## 生成器和测试

工程已包含 Flow 和 UI 的生成器 DLL。修改 [Generators](Generators) 下的源码后，在仓库根目录使用 .NET SDK 重新构建对应项目。构建会将 DLL 复制到相应模块的 Generators 目录。

```powershell
dotnet build ./Generators/Flow -c Release
dotnet build ./Generators/UI -c Release
```

在 Windows 上运行需要构建 Player 的检查前，安装对应版本的 Windows 构建支持。将下面的路径换成本机 Unity 编辑器路径，在 PowerShell 中运行。

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
./Tests/Run-PackageChecks.ps1 -Unity $unity
./Tests/Run-FlowChecks.ps1 -Unity $unity
./Tests/Run-AudioChecks.ps1 -Unity $unity
```

仓库不附带音频。运行 Audio 示例时，在 Project 窗口选中自己的短 AudioClip，示例将用同一片段演示不同分组。自动化测试只在临时工程中生成测试信号。

`Run-PackageChecks` 在临时目录中验证 Git 安装、重复安装、程序集及示例隔离。通过 `-Scenario` 选择 Fresh、Partial、Existing、Conflict、Direct 或 Disk。测试使用独立工程和本地 Git 仓库，不向外部推送内容。

## 维护依赖

开发工程在 Packages 下保留安装器、核心包和四个独立依赖包。发布时请保留所有包的目录名称及其许可。独立安装器只依赖 Unity Editor API。VContainer 的 UniTask 集成通过 Unity 版本条件开启。

## 许可

原创代码采用 [MIT 许可](LICENSE)。第三方组件见 [许可和署名清单](THIRD_PARTY_NOTICES.md)。本地 Luban 命令行工具不随仓库分发。
