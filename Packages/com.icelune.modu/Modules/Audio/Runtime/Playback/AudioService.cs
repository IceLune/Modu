using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer.Unity;

namespace Modu.Audio
{
    /// <summary>随作用域序列化的音频库、并发限制和语音混音配置。</summary>
    [Serializable]
    public sealed class AudioServiceSettings
    {
        [SerializeField] private AudioLibrary _library;
        [SerializeField, Min(1)] private int _capacity = 32;
        [SerializeField, Range(0, 1), InspectorName("语音期间音乐倍率")] private float _voiceMusicGain = 1;
        [SerializeField, Min(0), InspectorName("压低秒数")] private float _attack = 0.12f;
        [SerializeField, Min(0), InspectorName("恢复秒数")] private float _release = 0.4f;

        internal AudioLibrary Library => _library;
        internal int Capacity => Mathf.Max(1, _capacity);
        internal float VoiceMusicGain => Mathf.Clamp01(_voiceMusicGain);
        internal float Attack => _attack;
        internal float Release => _release;

        /// <summary>使用指定音频库和最大音源数，混音参数可在 Inspector 配置。</summary>
        public AudioServiceSettings(AudioLibrary library = null, int capacity = 32)
        {
            _library = library;
            _capacity = capacity;
        }
    }

    /// <summary>由容器驱动的音频服务。音源挂在宿主下，作用域释放时清空音源池。</summary>
    public sealed partial class AudioService : IAudioService, ITickable, IDisposable
    {
        private readonly Behaviour _host;
        private readonly AudioLibrary _library;
        private readonly int _capacity;
        private readonly float _voiceMusicGain;
        private readonly float _attack;
        private readonly float _release;
        private bool _disposed;
        private bool Available => !_disposed && _host && _host.isActiveAndEnabled;

        private float _musicGain = 1;
        private float _volume = 1;
        private bool _mute;
        private IAudioClipProvider _provider;
        private AudioPreloads _preloads;

        private readonly List<Playback> _active = new();
        private readonly Dictionary<AudioCue, double> _nextTime = new();
        private readonly Dictionary<AudioCue, int> _indices = new();
        private Dictionary<string, AudioCue> _index;
        private Dictionary<SoundID, string> _names;
        private AudioSourcePool _pool;
        private Channel[] _channels;

        /// <summary>更换加载器时释放旧包的预加载引用，加载器本身由宿主管理。</summary>
        public IAudioClipProvider Provider
        {
            get => _provider;
            set
            {
                if (ReferenceEquals(_provider, value))
                    return;
                _provider = value;
                ClearPreloads();
            }
        }

        /// <inheritdoc/>
        public float Volume
        {
            get => _volume;
            set
            {
                value = Mathf.Clamp01(value);
                if (_volume == value)
                    return;
                _volume = value;
                RefreshMix();
            }
        }

        /// <inheritdoc/>
        public bool Mute
        {
            get => _mute;
            set
            {
                if (_mute == value)
                    return;
                _mute = value;
                RefreshMix();
            }
        }

        private void RefreshMix()
        {
            foreach (var item in _active)
                item.Refresh();
        }

        /// <inheritdoc/>
        public UniTask PreloadAsync(SoundID sound, CancellationToken token = default)
        {
            if (token.IsCancellationRequested)
                return UniTask.FromCanceled(token);
            var cue = Resolve(ResolveName(sound));
            if (cue.Clips.Length > 0)
                return UniTask.CompletedTask;
            _preloads ??= new AudioPreloads(Provider ?? throw new InvalidOperationException("未设置音频加载器。"));
            return _preloads.LoadAsync(sound, cue.Addresses, token);
        }

        /// <inheritdoc/>
        public void Release(SoundID sound) => _preloads?.Release(sound);

        private void ClearPreloads()
        {
            var preloads = _preloads;
            _preloads = null;
            preloads?.Dispose();
        }

        /// <summary>当前播放、暂停和淡出的音源总数。</summary>
        public int ActiveCount => _active.Count;

        /// <summary>池内空闲音源数。</summary>
        public int IdleCount => _pool?.IdleCount ?? 0;

        /// <inheritdoc/>
        public IAudioChannel Music => GetChannel(AudioBus.Music);

        /// <inheritdoc/>
        public IAudioChannel Sfx => GetChannel(AudioBus.Sfx);

        /// <inheritdoc/>
        public IAudioChannel Voice => GetChannel(AudioBus.Voice);

        /// <inheritdoc/>
        public IAudioChannel this[AudioBus bus] => GetChannel(bus);

        #region 生命周期

        /// <summary>创建作用域内的服务，宿主提供音源父节点和启用状态。</summary>
        public AudioService(Behaviour host, AudioServiceSettings settings, IAudioClipProvider provider = null)
        {
            _host = host ? host : throw new ArgumentNullException(nameof(host));
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            _library = settings.Library;
            _capacity = settings.Capacity;
            _voiceMusicGain = settings.VoiceMusicGain;
            _attack = settings.Attack;
            _release = settings.Release;
            Provider = provider;
        }

        // 首次访问时创建分组，禁用后保留音量等设置。
        private Channel GetChannel(AudioBus bus)
        {
            _channels ??= new[]
            {
                new Channel(this, AudioBus.Sfx),
                new Channel(this, AudioBus.Music),
                new Channel(this, AudioBus.Voice)
            };
            return _channels[(int)bus];
        }

        // 按需初始化，便于独立场景使用。
        private AudioCue Resolve(string id)
        {
            if (!Available || !_library)
                throw new InvalidOperationException("请启用音频服务并配置音频库。");
            _index ??= _library.CreateIndex();
            if (!_index.TryGetValue(id, out var cue))
                throw new KeyNotFoundException($"未注册音频：{id}");
            return cue;
        }

        // 首次使用强类型入口时建立映射，不在每次播放时扫描音频库。
        private string ResolveName(SoundID sound)
        {
            if (!Available || !_library || sound.Library != _library)
                throw new InvalidOperationException("请启用音频服务并选择相同音频库中的声音。");
            if (_names == null)
            {
                _index ??= _library.CreateIndex();
                _names = new Dictionary<SoundID, string>(_index.Count);
                foreach (var cue in _index.Values)
                    if (!string.IsNullOrEmpty(cue.Key))
                        _names.Add(new SoundID(_library, cue.Key), cue.Id);
            }
            if (!_names.TryGetValue(sound, out var id))
                throw new KeyNotFoundException("音频引用已失效，请重新选择。");
            return id;
        }

        /// <summary>由 VContainer 更新播放、淡化和语音压低。</summary>
        public void Tick()
        {
            if (!Available)
                return;
            var delta = Time.unscaledDeltaTime;
            var duckingEnabled = _voiceMusicGain < 1;
            var speaking = false;
            Playback started = null;
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var item = _active[i];
                var waiting = item.Waiting;
                item.Tick(delta);
                if (!item.IsActive)
                    continue;
                if (waiting && !item.Waiting && item.Cue.Bus == AudioBus.Music)
                    started = item;
                if (duckingEnabled && !speaking)
                    speaking = item.IsAudibleVoice;
            }
            // 遍历结束后再移除旧曲，避免同帧重复更新其他音源。
            if (started != null)
                StopChannel(started.Channel, started.Cue.Fade, replacingMusic: true, keep: started);
            if (!duckingEnabled)
                return;
            var duration = speaking ? _attack : _release;
            var target = speaking ? _voiceMusicGain : 1;
            var gain = duration > 0
                ? Mathf.MoveTowards(_musicGain, target, delta * (1 - _voiceMusicGain) / duration)
                : target;
            if (_musicGain == gain)
                return;
            _musicGain = gain;
            foreach (var item in _active)
                if (item.Cue.Bus == AudioBus.Music)
                    item.Refresh();
        }

        /// <summary>宿主禁用时停止播放并废弃在途请求，保留分组设置。</summary>
        public void Suspend()
        {
            StopAll();
            ClearPreloads();
            _nextTime.Clear();
            _indices.Clear();
            _index = null;
            _names = null;
            _musicGain = 1;
        }

        /// <summary>先归还在用资源，再销毁池中音源。</summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Suspend();
            _pool?.Dispose();
            _pool = null;
            Provider = null;
        }

        #endregion

        #region 播放请求

        /// <inheritdoc/>
        public IAudioHandle Play(SoundID sound, Vector3? position = null, AudioOptions options = default) =>
            Play(ResolveName(sound), position, options);

        /// <inheritdoc/>
        public UniTask<IAudioHandle> PlayAsync(SoundID sound, Vector3? position = null, CancellationToken token = default,
            AudioOptions options = default) =>
            PlayAsync(ResolveName(sound), position, token, options);

        /// <inheritdoc/>
        public IAudioHandle Play(string id, Vector3? position = null, AudioOptions options = default) =>
            PlayLocal(Resolve(id), position, options);

        private IAudioHandle PlayLocal(AudioCue cue, Vector3? position, AudioOptions options)
        {
            if (cue.Clips.Length == 0)
                throw new InvalidOperationException($"{cue.Id} 使用外部地址，请调用 PlayAsync。");
            var channel = GetChannel(cue.Bus);
            channel.BeginRequest(cue);
            if (!CanPlay(cue, out var existing))
                return existing;
            return StartPlayback(cue, channel, cue.Clips[SelectIndex(cue, cue.Clips.Length)], position, null, options);
        }

        /// <inheritdoc/>
        public UniTask<IAudioHandle> PlayAsync(string id, Vector3? position = null, CancellationToken token = default,
            AudioOptions options = default)
        {
            // 只取消调用者的等待，核心请求继续负责归还迟到的租约。
            var request = PlayCoreAsync(id, position, token, options);
            return request.Status.IsCompleted() ? request : request.AttachExternalCancellation(token);
        }

        private async UniTask<IAudioHandle> PlayCoreAsync(string id, Vector3? position, CancellationToken token,
            AudioOptions options)
        {
            token.ThrowIfCancellationRequested();
            var cue = Resolve(id);
            if (cue.Clips.Length > 0)
                return PlayLocal(cue, position, options);
            var provider = Provider ?? throw new InvalidOperationException("未设置音频加载器。");
            var channel = GetChannel(cue.Bus);
            var version = channel.BeginRequest(cue);
            if (!CanPlay(cue, out var existing))
                return existing;

            var address = cue.Addresses[SelectIndex(cue, cue.Addresses.Length)];
            AudioLease lease;
            try
            {
                lease = await (_preloads?.Cache ?? provider).LoadAsync(address, token);
            }
            catch (ObjectDisposedException) when (!Available || version != channel.Version || !ReferenceEquals(provider, Provider))
            {
                token.ThrowIfCancellationRequested();
                return null;
            }
            try
            {
                token.ThrowIfCancellationRequested();
                if (!Available || version != channel.Version || !ReferenceEquals(provider, Provider))
                    return null;
                if (!CanPlay(cue, out existing))
                    return existing;
                var playback = StartPlayback(cue, channel, lease.Clip, position, lease, options);
                if (playback != null)
                    lease = null;
                return playback;
            }
            finally
            {
                lease?.Dispose();
            }
        }

        // 顺序按请求分配，避免异步完成顺序改变片段选择。
        private int SelectIndex(AudioCue cue, int count)
        {
            if (cue.Order == ClipOrder.Random)
                return UnityEngine.Random.Range(0, count);
            var index = _indices.GetValueOrDefault(cue);
            _indices[cue] = (index + 1) % count;
            return index;
        }

        // 加载前与开始播放前都检查，避免多个异步请求同时越过限制。
        private bool CanPlay(AudioCue cue, out Playback existing)
        {
            existing = null;
            var count = 0;
            foreach (var item in _active)
            {
                if (item.Cue != cue || (cue.Bus == AudioBus.Music && item.FadingOut))
                    continue;
                if (cue.Bus == AudioBus.Music)
                {
                    existing = item;
                    return false;
                }
                count++;
            }
            return (cue.Limit == 0 || count < cue.Limit) &&
                   Time.unscaledTimeAsDouble >= _nextTime.GetValueOrDefault(cue);
        }

        // 满载时音乐优先替换旧曲，其余按优先级和播放顺序抢占。
        private Playback SelectVictim(AudioCue cue, Channel channel)
        {
            Playback victim = null;
            foreach (var item in _active)
            {
                if (cue.Bus == AudioBus.Music && item.Channel == channel)
                    return item;
                if (item.Cue.Priority >= cue.Priority && (victim == null || item.Cue.Priority > victim.Cue.Priority))
                    victim = item;
            }
            return victim;
        }

        private Playback StartPlayback(AudioCue cue, Channel channel, AudioClip clip, Vector3? position,
            AudioLease lease, AudioOptions options)
        {
            if (options.Tracking && !options.Target)
                return null;
            if (!clip || clip.loadState == AudioDataLoadState.Failed || !cue.Fits(clip))
                throw new InvalidOperationException($"无效音频：{cue.Id}");
            if (_active.Count >= _capacity)
            {
                var victim = SelectVictim(cue, channel);
                if (victim == null)
                    return null;
                victim.Stop();
            }

            if (cue.Bus == AudioBus.Music && options.Delay <= 0)
                StopChannel(channel, cue.Fade, replacingMusic: true);

            _pool ??= new AudioSourcePool(_host.transform, _capacity);
            var source = _pool.Rent(cue, clip, position, options);
            Playback playback;
            try
            {
                playback = new Playback(this, channel, cue, source, lease, options);
            }
            catch
            {
                _pool.Release(source);
                throw;
            }
            _active.Add(playback);
            _nextTime[cue] = Time.unscaledTimeAsDouble + cue.Cooldown;
            return playback;
        }

        /// <inheritdoc/>
        public void StopAll()
        {
            if (_channels == null)
                return;
            foreach (var channel in _channels)
                channel.Stop();
        }

        // 快速切歌只保留一条淡出轨道。
        private void StopChannel(Channel channel, float fade, bool replacingMusic = false, Playback keep = null)
        {
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var item = _active[i];
                if (item.Channel == channel && item != keep)
                    item.Stop(replacingMusic && item.FadingOut ? 0 : fade);
            }
        }

        #endregion
    }
}
