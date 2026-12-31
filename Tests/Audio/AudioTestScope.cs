using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Modu.Audio.Checks
{
    /// <summary>为音频回归测试提供容器和序列化引用。</summary>
    public sealed class AudioTestScope : LifetimeScope
    {
        [SerializeField] private AudioServiceSettings _audioSettings = new();
        [SerializeField, InspectorName("启航")] private SoundID _dawn;
        [SerializeField, InspectorName("夜航")] private SoundID _night;
        [SerializeField, InspectorName("声呐")] private SoundID _ping;
        [SerializeField, InspectorName("提示")] private SoundID _notice;
        [SerializeField, InspectorName("通讯")] private SoundID _radio;

        [Inject] private AudioService _service;
        // 试听场景独立运行，由容器驱动音频服务。
        protected override void Configure(IContainerBuilder builder)
        {
            builder.RegisterEntryPoint<AudioService>()
                .AsSelf()
                .WithParameter<Behaviour>(this)
                .WithParameter(_audioSettings)
                .WithParameter("provider", (object)null);
            builder.RegisterBuildCallback(r => r.Inject(this));
        }

        // 禁用试听台时废弃在途播放请求。
        private void OnDisable() => _service?.Suspend();
    }
}
