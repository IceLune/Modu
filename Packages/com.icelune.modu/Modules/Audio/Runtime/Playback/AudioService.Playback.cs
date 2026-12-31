using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.Audio
{
    public sealed partial class AudioService
    {
        // 音乐请求互斥，普通音效仅在整组停止时失效。
        private sealed class Channel : IAudioChannel
        {
            private readonly AudioService _owner;
            private readonly AudioBus _bus;
            private float _volume = 1;
            private bool _mute;
            private bool _paused;

            internal int Version { get; private set; }

            internal Channel(AudioService owner, AudioBus bus)
            {
                _owner = owner;
                _bus = bus;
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
                    Refresh();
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
                    Refresh();
                }
            }

            /// <inheritdoc/>
            public bool Paused
            {
                get => _paused;
                set
                {
                    if (_paused == value)
                        return;
                    _paused = value;
                    Refresh();
                }
            }

            // 为请求记录所属分组的版本。
            internal int BeginRequest(AudioCue cue)
            {
                if (_bus != AudioBus.Music)
                    return Version;
                Version++;
                // 重新选择当前曲目时，也要取消此前预约的其他曲目。
                for (var i = _owner._active.Count - 1; i >= 0; i--)
                {
                    var item = _owner._active[i];
                    if (item.Channel == this && item.Waiting && item.Cue != cue)
                        item.Stop();
                }
                return Version;
            }

            /// <inheritdoc/>
            public void Stop() => Stop(0);

            /// <inheritdoc/>
            public void Stop(float fade)
            {
                Version++;
                _owner.StopChannel(this, fade);
            }

            // 修改分组后立即同步到现有音源。
            private void Refresh()
            {
                foreach (var item in _owner._active)
                    if (item.Channel == this)
                        item.Refresh();
            }
        }

        // 句柄不进入对象池，归还后彻底断开与音源的连接。
        private sealed class Playback : IAudioHandle
        {
            private AudioService _owner;
            private AudioLease _lease;
            private AudioSource _source;
            private bool _paused;
            private bool _suspended;
            private bool _completed;
            private float _gain;
            private float _speed;
            private AudioOptions _options;
            private float _delay;
            private readonly float _end;
            private float _tail = 1;

            internal bool Waiting => _delay > 0;
            internal bool IsAudibleVoice => Cue.Bus == AudioBus.Voice && !Waiting && !_suspended &&
                                            !_source.mute && _source.volume > 0 && _source.isPlaying;
            internal AudioCue Cue { get; private set; }
            internal Channel Channel { get; private set; }
            internal bool FadingOut => _speed < 0;
#if UNITY_EDITOR
            // 最大采样幅度仅用于编辑器显示，不改变音源或混音器参数。
            internal float ReadPeak(float[] samples)
            {
                if (!_source || !_source.clip || Waiting || _suspended || !_source.isPlaying || _source.volume <= 0)
                    return 0;
                var peak = 0f;
                var channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : Mathf.Min(2, _source.clip.channels);
                for (var channel = 0; channel < channels; channel++)
                {
                    _source.GetOutputData(samples, channel);
                    for (var i = 0; i < samples.Length; i++)
                        peak = Mathf.Max(peak, Mathf.Abs(samples[i]));
                }
                return peak;
            }

            internal string Description => $"{Cue.Bus}  ·  {Cue.Id}    {(_suspended ? "暂停" : Waiting ? "等待" : FadingOut ? "淡出" : "播放")}    " +
                                           $"{_source.clip.name}    {_source.time:F1} 秒    音量 {(_source.mute ? 0 : _source.volume):P0}";
#endif
            /// <inheritdoc/>
            public bool IsActive => _source;

            /// <inheritdoc/>
            public async UniTask<bool> WaitForCompletionAsync(CancellationToken token = default)
            {
                token.ThrowIfCancellationRequested();
                // 在播放器更新之外恢复业务，避免停止回调重入正在遍历的播放列表。
                if (IsActive)
                    await UniTask.WaitWhile(() => IsActive, cancellationToken: token);
                return _completed;
            }

            internal Playback(AudioService owner, Channel channel, AudioCue cue, AudioSource source, AudioLease lease,
                AudioOptions options)
            {
                _owner = owner;
                Channel = channel;
                Cue = cue;
                _source = source;
                _lease = lease;
                _options = options;
                _delay = options.Delay;
                _end = cue.EndTime > 0 ? cue.EndTime : source.clip.length;
                if (!Waiting)
                    Begin();
                Refresh();
            }

            // 每轮从裁剪起点开始，原始文件保持不变。
            private void Begin()
            {
                var cue = Cue;
                _tail = 1;
                _gain = cue.Fade > 0 ? 0 : 1;
                _speed = cue.Fade > 0 ? 1 / cue.Fade : 0;
                ApplyVolume();
                if (cue.StartTime > 0)
                    _source.time = cue.StartTime;
                _source.Play();
            }

            /// <inheritdoc/>
            public void Pause()
            {
                _paused = true;
                Refresh();
            }

            /// <inheritdoc/>
            public void Resume()
            {
                _paused = false;
                Refresh();
            }

            // 仅在组合暂停状态发生变化时调用 Unity。
            internal void Refresh()
            {
                if (!_source)
                    return;
                ApplyVolume();
                var paused = _paused || Channel.Paused;
                if (_suspended == paused)
                    return;
                _suspended = paused;
                if (Waiting)
                    return;
                if (paused)
                    _source.Pause();
                else
                    _source.UnPause();
            }

            // 合并片段、分组与过渡音量。
            private void ApplyVolume()
            {
                var music = Cue.Bus == AudioBus.Music ? _owner._musicGain : 1;
                _source.volume = _owner.Volume * Cue.Volume * Channel.Volume * _gain * _options.Volume * _tail * music;
                _source.mute = _owner.Mute || Channel.Mute;
            }

            // 排除暂停和后台加载，避免误判自然结束。
            internal void Tick(float delta)
            {
                if (!_source || (_options.Tracking && !_options.Target))
                {
                    Stop();
                    return;
                }
                if (_options.Tracking)
                    _source.transform.position = _options.Target.position;
                if (_suspended || AudioListener.pause)
                    return;
                if (Waiting)
                {
                    _delay -= delta;
                    if (!Waiting)
                        Begin();
                    return;
                }
                if (_source.clip.loadState == AudioDataLoadState.Loading)
                    return;
                if (!_source.isPlaying || (Cue.EndTime > 0 && _source.time >= _end))
                {
                    if (Cue.Loop && !_source.loop && !FadingOut && _source.clip.loadState == AudioDataLoadState.Loaded)
                    {
                        _source.Stop();
                        Begin();
                    }
                    else
                    {
                        _completed = !FadingOut && !Cue.Loop && _source.clip.loadState == AudioDataLoadState.Loaded;
                        Stop();
                    }
                    return;
                }
                if (Cue.FadeOut > 0)
                {
                    _tail = Mathf.Clamp01((_end - _source.time) / Cue.FadeOut);
                    ApplyVolume();
                }
                if (_speed == 0)
                    return;
                _gain = Mathf.Clamp01(_gain + _speed * delta);
                if (_gain == 0 && FadingOut)
                    Stop();
                else
                {
                    ApplyVolume();
                    if (_gain >= 1 && !FadingOut)
                        _speed = 0;
                }
            }

            /// <inheritdoc/>
            public void Stop(float fade = 0)
            {
                if (ReferenceEquals(_source, null))
                    return;
                if (_source && fade > 0 && _gain > 0 && !_suspended)
                {
                    _speed = -_gain / fade;
                    return;
                }

                var source = _source;
                _source = null;
                _owner._active.Remove(this);
                if (source)
                    _owner._pool.Release(source);
                // 即使调用者长期保存旧句柄，也不再引用场景和音频库。
                var lease = _lease;
                _lease = null;
                _options = default;
                _owner = null;
                Channel = null;
                Cue = null;
                lease?.Dispose();
            }
        }
    }
}
