using System.IO;
using Cysharp.Threading.Tasks;
using Modu.Audio;
using Modu.Diagnostics;
using Modu.Flow;
using Modu.Save;
using Modu.Scenes;
using Modu.UI;
using Game.Audio;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Bootstrap
{
    /// <summary>项目的依赖组装入口。各框架只提供服务和接口。</summary>
    public sealed class GameLifetimeScope : LifetimeScope
    {
        [SerializeField] private AudioServiceSettings _audioSettings = new();
        private AudioService _audio;
        private ISaveService _save;

        // 启动场景只创建一次，后续场景共享同一容器。
        protected override void Awake()
        {
            DontDestroyOnLoad(gameObject);
            base.Awake();
        }

        // 业务应在退出前等待 SaveAsync 成功。退出回调只发起会话关闭。
        private void OnApplicationQuit() => _save?.CloseAsync().Forget(Debug.LogException);

        private void OnDisable() => _audio?.Suspend();

        // 业务阶段和项目自定义实现也在这里注册。
        protected override void Configure(IContainerBuilder builder)
        {
            builder.Register<IFlowService, FlowService>(Lifetime.Singleton);

            builder.Register<ISceneProvider, UnitySceneProvider>(Lifetime.Singleton);
            builder.Register<ISceneService, SceneService>(Lifetime.Singleton);

            var saveRoot = Path.Combine(Application.persistentDataPath, "Saves");
            builder.RegisterInstance<ISaveStorage>(new FileSaveStorage(saveRoot, "local"));
            builder.RegisterInstance(new SaveMigration());
            builder.Register(resolver => new SaveService(resolver.Resolve<ISaveStorage>(),
                    migration: resolver.Resolve<SaveMigration>()), Lifetime.Singleton)
                .As<ISaveService, ISaveDiagnostics>();
            builder.RegisterBuildCallback(container => _save = container.Resolve<ISaveService>());

            builder.RegisterComponentInHierarchy<MainUIContext>()
                .UnderTransform(transform)
                .As<IUIContext>();
            builder.Register<IUIService, UIService>(Lifetime.Singleton);

            builder.RegisterEntryPoint<AudioService>()
                .WithParameter<Behaviour>(this)
                .WithParameter(_audioSettings)
                .WithParameter("provider", (object)null);
            builder.RegisterBuildCallback(container => _audio = container.Resolve<IAudioService>() as AudioService);
            builder.Register<AudioPreferences>(Lifetime.Singleton);

            builder.RegisterDebug();
        }
    }
}
