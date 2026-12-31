using System;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Audio;
using UnityEngine;
using VContainer;
using Object = UnityEngine.Object;

// 只在临时验证工程中编译。
internal sealed class AudioChecks : IAudioClipProvider
{
    private readonly UniTaskCompletionSource<AudioLease> _pending = new();
    private int _released;
    private int _loads;

    /// <summary>模拟延迟加载。</summary>
    public UniTask<AudioLease> LoadAsync(string address, CancellationToken token)
    {
        _loads++;
        return _pending.Task;
    }

    // 加载并发、预加载释放和使用中的租约相互独立。
    private static async UniTask CheckCache(AudioClip clip)
    {
        var provider = new AudioChecks();
        using var cache = new AudioClipCache(provider);
        var preload = cache.PreloadAsync("clip");
        var request = cache.LoadAsync("clip");
        provider._pending.TrySetResult(new AudioLease(clip, () => provider._released++));
        await preload;
        var first = await request;
        first.Dispose();
        Check(cache.Count == 1 && provider._released == 0, "预加载持有");
        var second = await cache.LoadAsync("clip");
        cache.Release("clip");
        Check(provider._loads == 1 && provider._released == 0, "缓存复用和在用保护");
        second.Dispose();
        Check(provider._released == 1 && cache.Count == 0, "缓存回收");

        var late = new AudioChecks();
        using var other = new AudioClipCache(late);
        var pending = other.PreloadAsync("late");
        other.Release("late");
        late._pending.TrySetResult(new AudioLease(clip, () => late._released++));
        await pending;
        Check(late._released == 1 && other.Count == 0, "预加载晚到");

        var shared = new AudioChecks();
        using var sharedCache = new AudioClipCache(shared);
        using var cancel = new CancellationTokenSource();
        var cancelled = sharedCache.LoadAsync("shared", cancel.Token).SuppressCancellationThrow();
        var remaining = sharedCache.LoadAsync("shared");
        cancel.Cancel();
        Check(cancelled.Status.IsCompleted() && (await cancelled).IsCanceled, "单独取消等待");
        shared._pending.TrySetResult(new AudioLease(clip, () => shared._released++));
        var lease = await remaining;
        Check(shared._loads == 1 && shared._released == 0, "取消不影响共享加载");
        lease.Dispose();
        Check(shared._released == 1 && sharedCache.Count == 0, "共享加载归还一次");

        var abandoned = new AudioChecks();
        using var abandonedCache = new AudioClipCache(abandoned);
        using var stop = new CancellationTokenSource();
        var preloadCancelled = abandonedCache.PreloadAsync("late", stop.Token).SuppressCancellationThrow();
        stop.Cancel();
        Check(preloadCancelled.Status.IsCompleted() && await preloadCancelled, "取消预加载立即返回");
        abandoned._pending.TrySetResult(new AudioLease(clip, () => abandoned._released++));
        Check(abandoned._released == 1 && abandonedCache.Count == 0, "取消预加载后归还迟到资源");
    }

    // 任意断言失败时让批处理返回错误。
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    // 测试注入不改变正式场景和公共接口。
    private static void Set(object owner, string name, object value) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(owner, value);

    // 使用场景真实配置检查音源复用，再切换到测试音频库。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        var code = 1;
        try
        {
            await UniTask.NextFrame();
            var scope = Object.FindObjectOfType<Modu.Audio.Checks.AudioTestScope>();
            var audio = scope.Container.Resolve<AudioService>();
            var sound = (SoundID)scope.GetType().GetField("_ping", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(scope);
            Check(sound.Library && sound.Equals(sound.Library.GetSound("声呐")), "场景稳定标识");
            var service = scope.Container.Resolve<IAudioService>();
            Check(service.Music == audio[AudioBus.Music] && service.Sfx == audio[AudioBus.Sfx] &&
                  service.Voice == audio[AudioBus.Voice], "分组快捷属性共享同一实例");
            Check(ReferenceEquals(audio, service), "同一作用域共享音频服务");
            var voiceId = sound.Library.GetSound("通讯");
            await service.PreloadAsync(voiceId);
            service.Release(voiceId);
            var localRequest = service.PlayAsync(voiceId);
            Check(localRequest.Status == UniTaskStatus.Succeeded, "本地声音在调用返回时已完成播放请求");
            var typedVoice = await localRequest;
            Check(typedVoice.IsActive, "强类型异步播放");
            var stopped = typedVoice.WaitForCompletionAsync();
            typedVoice.Stop();
            Check(!await stopped && !await typedVoice.WaitForCompletionAsync(), "手动停止与重复等待");
            var ping = service.Play(sound, Vector3.left);
            Check(ping.IsActive && audio.Play("声呐") == null, "冷却");
            var source = scope.GetComponentInChildren<AudioSource>();
            Check(source.spatialBlend == 1 && source.transform.position == Vector3.left, "空间位置");
            ping.Stop();
            var first = audio.Play("提示");
            var clip = source.clip;
            service.Volume = 0.5f;
            service.Sfx.Volume = 0.4f;
            Check(Mathf.Approximately(source.volume, 0.2f), "总音量与分组相乘");
            service.Mute = true;
            Check(source.mute && !service.Sfx.Mute, "全局静音保留分组状态");
            service.Sfx.Mute = true;
            service.Mute = false;
            Check(source.mute, "解除全局静音保留组静音");
            service.Sfx.Mute = false;
            service.Sfx.Volume = 1;
            service.Volume = 1;
            ping.Stop();
            Check(first.IsActive && source.spatialBlend == 0 && audio.IdleCount == 0, "旧句柄和空间重置");
            first.Stop();
            await CheckCache(clip);
            var target = new GameObject("音源跟随测试");
            var options = new AudioOptions().Follow(target.transform).WithDelay(0.2f).WithPitch(1.2f).WithVolume(0.4f);
            var delayed = audio.Play("通讯", options: options);
            delayed.Pause();
            using (var tokenSource = new CancellationTokenSource())
            {
                var wait = delayed.WaitForCompletionAsync(tokenSource.Token).SuppressCancellationThrow();
                tokenSource.Cancel();
                Check((await wait).IsCanceled && delayed.IsActive, "取消等待不停止声音");
            }
            target.transform.position = Vector3.right;
            await UniTask.Delay(250, true);
            Check(delayed.IsActive && !source.isPlaying && source.transform.position == Vector3.right, "暂停延迟与跟随");
            delayed.Resume();
            await UniTask.Delay(300, true);
            Check(source.isPlaying && Mathf.Abs(source.pitch - 1.2f) < 0.01f &&
                  Mathf.Abs(source.volume - 0.4f) < 0.01f, "延迟启动和单次参数");
            Object.Destroy(target);
            await UniTask.NextFrame();
            await UniTask.NextFrame();
            Check(!delayed.IsActive, "目标销毁后回收");
            audio.Play("提示");
            Check(source.pitch == 1 && source.volume == 1 && source.spatialBlend == 0, "复用后参数重置");
            Check(source.clip != clip, "顺序播放");
            audio.Play("提示");
            audio.Play("提示");
            Check(audio.Play("提示") == null && audio.ActiveCount == 3, "并发");
            audio.StopAll();
            var voice = audio.Play("通讯");
            service.Voice.Stop(.2f);
            Check(voice.IsActive, "分组淡出保留播放实例");
            Check(audio.Play("通讯") == null, "淡出仍占用并发");
            await UniTask.Delay(300, true);
            Check(!voice.IsActive, "分组淡出结束后归还音源");
            var scheduled = audio.Play("提示", options: new AudioOptions().WithDelay(2));
            var paused = audio.Play("提示");
            paused.Pause();
            service.Sfx.Stop(0.5f);
            Check(!scheduled.IsActive && !paused.IsActive, "分组淡出立即取消预约和暂停的声音");
            audio.StopAll();
            var music = audio.Play("启航");
            Check(audio.Play("启航") == music, "音乐去重");
            var group = audio[AudioBus.Music];
            group.Paused = true;
            music.Pause();
            group.Paused = false;
            await UniTask.NextFrame();
            Check(music.IsActive, "独立暂停");
            music.Resume();
            await UniTask.Delay(160, true);
            var live = music.IsActive;
            var next = audio.Play("夜航");
            if (live)
            {
                Check(audio.ActiveCount == 2, "换曲重叠");
                await UniTask.Delay(1200, true);
                Check(!music.IsActive && next.IsActive && audio.ActiveCount == 1, "淡出回收");
                var pendingMusic = audio.Play("启航", options: new AudioOptions().WithDelay(2));
                Check(next.IsActive && pendingMusic.IsActive, "延迟切歌保留旧曲");
                Check(audio.Play("夜航") == next && !pendingMusic.IsActive, "重复请求取消预约");
                var track = Array.Find(scope.GetComponentsInChildren<AudioSource>(), item => item.isPlaying);
                var radio = audio.Play("通讯");
                await UniTask.Delay(220, true);
                Check(track.volume < 0.4f && group.Volume == 1, "语音压低背景音乐");
#if UNITY_EDITOR
                var meter = audio.Measure(AudioBus.Music);
                for (var i = 0; i < 5 && meter.peak <= 0; i++)
                {
                    await UniTask.Delay(40, true);
                    meter = audio.Measure(AudioBus.Music);
                }
                Check(meter.count == 1 && meter.gain < 0.4f && !meter.muted && meter.peak > 0, "压低时的音乐电平");
                Debug.Log($"AUDIO_METER_PEAK {meter.peak:F5}");
                group.Mute = true;
                meter = audio.Measure(AudioBus.Music);
                Check(meter.muted && meter.peak == 0, "静音电平");
                group.Mute = false;
                Debug.Log("AUDIO_METER_PASS");
#endif
                radio.Stop();
                await UniTask.Delay(500, true);
                Check(track.volume > 0.95f, "音乐自动恢复");
            }
            Debug.Log($"Audio crossfade device check: {live}");
            scope.enabled = false;
            Check(audio.ActiveCount == 0, "禁用清理");
            var library = ScriptableObject.CreateInstance<AudioLibrary>();
            var remote = new AudioCue { Id = "remote", Bus = AudioBus.Music, Addresses = new[] { "clip" }, Priority = 10 };
            Set(remote, "_key", "remote-key");
            Set(library, "_entries", new[]
            {
                remote,
                new AudioCue { Id = "local", Bus = AudioBus.Music, Clips = new[] { clip }, Priority = 10 },
                new AudioCue { Id = "weak", Clips = new[] { clip }, Priority = 200 },
                new AudioCue { Id = "trim", Clips = new[] { sound.Library.CreateIndex()["启航"].Clips[0] },
                    StartTime = 0.7f, EndTime = 1.1f, FadeOut = 0.3f }
            });
            scope.DisposeCore();
            await UniTask.NextFrame();
            Check(!source && audio.IdleCount == 0, "释放旧容器清理音源池");
            Set(scope, "_audioSettings", new AudioServiceSettings(library, 1));
            scope.Build();
            scope.enabled = true;
            audio = scope.Container.Resolve<AudioService>();
            group = audio[AudioBus.Music];
            var trimmed = audio.Play("trim");
            var completed = trimmed.WaitForCompletionAsync();
            await UniTask.Delay(250, true);
            var segment = Array.Find(scope.GetComponentsInChildren<AudioSource>(), item => item.isPlaying);
            Check(segment && segment.time >= 0.7f && segment.volume < 1, "起始位置与末尾淡出");
            await UniTask.Delay(300, true);
            Check(!trimmed.IsActive && await completed, "区间自然截止");
            var remoteId = library.GetSound("remote");
            var rejected = false;
            try
            {
                audio.Play(remoteId);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }
            Check(rejected && audio.ActiveCount == 0, "同步拒绝外部地址且不占用音源");
            var warm = new AudioChecks();
            audio.Provider = warm;
            var preload = audio.PreloadAsync(remoteId);
            var duplicate = audio.PreloadAsync(remoteId);
            warm._pending.TrySetResult(new AudioLease(clip, () => warm._released++));
            await preload;
            await duplicate;
            var cached = await audio.PlayAsync(remoteId);
            audio.Release(remoteId);
            Check(warm._loads == 1 && warm._released == 0 && cached.IsActive, "重复预加载与播放共享租约");
            cached.Stop();
            Check(warm._released == 1, "释放预加载后由最后的播放归还");
            var abandoned = new AudioChecks();
            audio.Provider = abandoned;
            var pending = audio.PreloadAsync(remoteId).SuppressCancellationThrow();
            audio.Release(remoteId);
            Check(pending.Status.IsCompleted() && await pending, "撤销在途预加载");
            abandoned._pending.TrySetResult(new AudioLease(clip, () => abandoned._released++));
            Check(abandoned._released == 1, "撤销后归还迟到资源");
            for (var i = 0; i < 5; i++)
            {
                var provider = new AudioChecks();
                audio.Provider = provider;
                using var cancel = new CancellationTokenSource();
                var task = audio.PlayAsync(remoteId, token: cancel.Token);
                Check(task.Status == UniTaskStatus.Pending && provider._loads == 1, "外部声音等待资源就绪");
                if (i == 0)
                    audio.Play("local");
                if (i == 1)
                    group.Stop(0.5f);
                if (i == 2)
                {
                    cancel.Cancel();
                    Check(task.Status.IsCompleted(), "资源返回前结束播放等待");
                }
                if (i == 3)
                {
                    scope.enabled = false;
                    scope.enabled = true;
                }
                provider._pending.TrySetResult(new AudioLease(clip, () => provider._released++));
                var (cancelled, result) = await task.SuppressCancellationThrow();
                Check(cancelled == (i == 2), "取消");
                if (i == 0)
                    Check(audio.ActiveCount == 1 && audio.Play("weak") == null, "过期请求和优先级");
                if (i == 4)
                {
                    Check(result.IsActive && provider._released == 0, "持有资源");
                    result.Stop();
                    result.Stop();
                }
                else
                    Check(result == null, "过期结果");
                scope.enabled = true;
                audio.StopAll();
                Check(provider._released == 1, "恰好释放一次");
            }
            var late = new AudioChecks();
            audio.Provider = late;
            var request = audio.PlayAsync("remote");
            scope.DisposeCore();
            late._pending.TrySetResult(new AudioLease(clip, () => late._released++));
            Check(await request == null && late._released == 1, "释放后归还迟到的音频资源");
            Object.Destroy(library);
            Debug.Log("AUDIO_PASS");
            code = 0;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }
}
