#if UNITY_EDITOR
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Audio;
using UnityEditor;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Test
{
    /// <summary>演示音乐、音效和语音的播放控制。</summary>
    public static class AudioTest
    {
        private static async UniTask RunAsync(IAudioService audio, AudioLibrary library, Transform target,
            CancellationToken token)
        {
            // 1. 播放本地音乐和音效，所属分组由 AudioLibrary 决定。
            Debug.Log("[Audio] 播放启航和提示音");
            var music = library.GetSound("启航");
            var handle = audio.Play(music);
            audio.Play("提示");
            await UniTask.Delay(1200, true, cancellationToken: token);

            // 2. 控制单次播放。达到并发限制时可能拿不到句柄。
            if (handle != null && handle.IsActive)
            {
                handle.Pause();
                await UniTask.Delay(400, true, cancellationToken: token);
                handle.Resume();
            }

            // 3. 总音量、分组音量和静音。索引器适合动态选择分组。
            audio.Volume = 0.8f;
            audio.Mute = false;
            audio.Music.Volume = 0.5f;
            audio.Sfx.Volume = 0.9f;
            audio[AudioBus.Voice].Mute = false;

            // 4. 在左侧播放声呐，再让提示音跟随目标。
            audio.Play("声呐", target.position - target.right * 2);
            var options = new AudioOptions().WithVolume(0.7f).WithPitch(1.2f).WithDelay(0.4f).Follow(target);
            audio.Play("提示", options: options);
            await UniTask.Delay(900, true, cancellationToken: token);

            // 5. 切歌时自动交叉淡化。PlayAsync 返回时，新曲刚开始播放。
            Debug.Log("[Audio] 从启航切换到夜航");
            var night = await audio.PlayAsync("夜航", token: token);
            await UniTask.Delay(1200, true, cancellationToken: token);

            // 6. 等对白播完。预加载对本地片段直接完成，对外部地址会持有资源。
            var voice = library.GetSound("通讯");
            await audio.PreloadAsync(voice, token);
            try
            {
                audio.Music.Paused = true;
                var dialogue = await audio.PlayAsync(voice, token: token);
                if (dialogue != null && await dialogue.WaitForCompletionAsync(token))
                    Debug.Log("[Audio] 通讯播放完毕");
            }
            finally
            {
                audio.Music.Paused = false;
                audio.Release(voice);
            }

            // 7. 单次淡出、分组停止和全部停止。
            night?.Stop(0.6f);
            audio.Voice.Stop();
            audio.Sfx.Stop(0.2f);
            if (night != null)
                await night.WaitForCompletionAsync(token);
            audio.StopAll();
            Debug.Log("[Audio] 示例结束");
        }

        /// <summary>在播放模式下使用 Project 窗口中选中的 AudioClip 运行示例。</summary>
        public static void Run()
        {
            var listener = Object.FindObjectOfType<AudioListener>();
            if (!Application.isPlaying || !listener || !listener.isActiveAndEnabled)
            {
                Debug.Log("请在有 AudioListener 的场景进入播放模式后运行。");
                return;
            }

            if (Selection.activeObject is not AudioClip clip)
            {
                Debug.Log("请先在 Project 窗口选中一个短音频片段。");
                return;
            }

            RunExampleAsync(listener, clip).Forget();
        }

        private static async UniTask RunExampleAsync(AudioListener listener, AudioClip clip)
        {
            var library = ScriptableObject.CreateInstance<AudioLibrary>();
            try
            {
                ConfigureLibrary(library, clip);
                using var scope = LifetimeScope.Create(builder => builder.RegisterEntryPoint<AudioService>()
                    .WithParameter<Behaviour>(listener)
                    .WithParameter(new AudioServiceSettings(library))
                    .WithParameter("provider", (object)null), "AudioTest");
                await RunAsync(scope.Container.Resolve<IAudioService>(), library, listener.transform,
                    listener.GetCancellationTokenOnDestroy());
            }
            finally
            {
                Object.Destroy(library);
            }
        }

        // 只在内存中创建示例配置，所有分组共用选中的片段，不修改源文件。
        private static void ConfigureLibrary(AudioLibrary library, AudioClip clip)
        {
            using var data = new SerializedObject(library);
            var entries = data.FindProperty("_entries");
            entries.arraySize = 5;
            SetEntry(0, "启航", AudioBus.Music);
            SetEntry(1, "夜航", AudioBus.Music);
            SetEntry(2, "声呐", AudioBus.Sfx);
            SetEntry(3, "提示", AudioBus.Sfx);
            SetEntry(4, "通讯", AudioBus.Voice);
            data.ApplyModifiedPropertiesWithoutUndo();

            void SetEntry(int index, string id, AudioBus bus)
            {
                var entry = entries.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("_key").stringValue = id;
                entry.FindPropertyRelative("Id").stringValue = id;
                entry.FindPropertyRelative("Bus").intValue = (int)bus;
                entry.FindPropertyRelative("Loop").boolValue = bus == AudioBus.Music;
                entry.FindPropertyRelative("Fade").floatValue = bus == AudioBus.Music ? 1 : 0;
                entry.FindPropertyRelative("Volume").floatValue = 1;
                var clips = entry.FindPropertyRelative("Clips");
                clips.arraySize = 1;
                clips.GetArrayElementAtIndex(0).objectReferenceValue = clip;
            }
        }
    }
}
#endif
