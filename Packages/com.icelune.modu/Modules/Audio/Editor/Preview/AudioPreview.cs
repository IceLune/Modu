using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Modu.Audio.Editor
{
    // 使用 Unity 编辑器原生预览通道，不创建场景对象。
    [InitializeOnLoad]
    internal static class AudioPreview
    {
        private static readonly Type _audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        private static readonly Action<AudioClip, int, bool> _play = Bind<Action<AudioClip, int, bool>>(
            "PlayPreviewClip", typeof(AudioClip), typeof(int), typeof(bool));
        private static readonly Action _stop = Bind<Action>("StopAllPreviewClips");
        private static readonly Func<bool> _playing = Bind<Func<bool>>("IsPreviewClipPlaying");
        private static readonly Func<float> _position = Bind<Func<float>>("GetPreviewClipPosition");
        private static AudioClip _current;
        private static double _started;
        private static float _from;
        private static float _to;
        private static double _stopAt;

        internal static bool Available => _play != null && _stop != null && _playing != null;
        internal static AudioClip Current => _current;

        // 优先读取原生播放头，缺少接口或设备尚未开始输出时按编辑器时钟估算。
        internal static float Position
        {
            get
            {
                if (!_current)
                    return 0;
                var value = _position?.Invoke() ?? 0;
                return Mathf.Clamp(value > 0 && value >= _from ? value :
                    _from + (float)(EditorApplication.timeSinceStartup - _started), _from, _to);
            }
        }

        static AudioPreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                    Stop();
            };
        }

        // 内部 API 在其他 Unity 版本可能缺失，届时禁用试听按钮。
        private static T Bind<T>(string name, params Type[] parameters) where T : Delegate
        {
            var method = _audioUtil?.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, parameters, null);
            return method == null ? null : Delegate.CreateDelegate(typeof(T), method, false) as T;
        }

        // 只在编辑模式播放一个原始片段。
        internal static void Play(AudioClip clip) => PlayRange(clip, 0, clip ? clip.length : 0);

        // 原生预览按采样点定位，选区末尾在编辑器更新时停止。
        internal static void PlayRange(AudioClip clip, float from, float to)
        {
            if (!Available || !clip || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            from = Mathf.Max(0, from);
            to = Mathf.Min(clip.length, to);
            if (to <= from)
                return;
            Stop();
            _play(clip, Mathf.Min(clip.samples - 1, Mathf.FloorToInt(from * clip.frequency)), false);
            _from = from;
            _to = to;
            _started = EditorApplication.timeSinceStartup;
            _stopAt = _started + to - from;
            _current = clip;
            EditorApplication.update += CheckEnd;
        }

        // 片段自然结束后解除轮询。
        private static void CheckEnd()
        {
            if (!_current || !_playing() || EditorApplication.timeSinceStartup >= _stopAt)
                Stop();
        }

        // 只在本工具发起了预览时调用停止。
        internal static void Stop()
        {
            EditorApplication.update -= CheckEnd;
            if (_current && _playing())
                _stop();
            _current = null;
        }
    }
}
