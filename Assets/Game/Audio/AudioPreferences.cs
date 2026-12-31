using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Audio;
using Modu.Save;
using Google.Protobuf.WellKnownTypes;

namespace Game.Audio
{
    /// <summary>当前存档槽的玩家音量偏好，由业务在进入游戏和确认设置时读写。</summary>
    public sealed class AudioPreferences
    {
        private const string Key = "audio_preferences";
        private readonly IAudioService _audio;
        private readonly ISaveService _save;

        public AudioPreferences(IAudioService audio, ISaveService save)
        {
            _audio = audio;
            _save = save;
        }

        /// <summary>确认设置时保存，不记录暂停、淡化和语音压低等临时状态。</summary>
        public UniTask SaveAsync()
        {
            var data = new Struct();
            Write(data, "master", _audio.Volume, _audio.Mute);
            Write(data, "music", _audio.Music.Volume, _audio.Music.Mute);
            Write(data, "sfx", _audio.Sfx.Volume, _audio.Sfx.Mute);
            Write(data, "voice", _audio.Voice.Volume, _audio.Voice.Mute);
            return _save.SaveAsync(Key, data);
        }

        /// <summary>在开放设置界面和播放首段声音之前调用。首次进入保留当前设置。</summary>
        public async UniTask LoadAsync(CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var data = await _save.LoadAsync<Struct>(Key);
            token.ThrowIfCancellationRequested();
            if (data == null)
                return;
            (_audio.Volume, _audio.Mute) = Read(data, "master", _audio.Volume, _audio.Mute);
            Restore(data, "music", _audio.Music);
            Restore(data, "sfx", _audio.Sfx);
            Restore(data, "voice", _audio.Voice);
        }

        private static void Write(Struct data, string name, float volume, bool mute)
        {
            data.Fields[name + "Volume"] = Value.ForNumber(volume);
            data.Fields[name + "Mute"] = Value.ForBool(mute);
        }

        private static void Restore(Struct data, string name, IAudioChannel channel) =>
            (channel.Volume, channel.Mute) = Read(data, name, channel.Volume, channel.Mute);

        private static (float volume, bool mute) Read(Struct data, string name, float volume, bool mute)
        {
            if (data.Fields.TryGetValue(name + "Volume", out var level) &&
                level.KindCase == Value.KindOneofCase.NumberValue && level.NumberValue is >= 0 and <= 1)
                volume = (float)level.NumberValue;
            if (data.Fields.TryGetValue(name + "Mute", out var flag) && flag.KindCase == Value.KindOneofCase.BoolValue)
                mute = flag.BoolValue;
            return (volume, mute);
        }
    }
}
