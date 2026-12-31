using System;
using UnityEngine;
using UnityEngine.Pool;

namespace Modu.Audio
{
    // 只复用音源，播放句柄始终属于单次请求。
    internal sealed class AudioSourcePool : IDisposable
    {
        private readonly Transform _host;
        private readonly ObjectPool<AudioSource> _pool;

        internal int IdleCount => _pool.CountInactive;

        internal AudioSourcePool(Transform host, int capacity)
        {
            _host = host;
            _pool = new ObjectPool<AudioSource>(Create, actionOnDestroy: Destroy, maxSize: capacity);
        }

        internal AudioSource Rent(AudioCue cue, AudioClip clip, Vector3? position, AudioOptions options)
        {
            var source = _pool.Get();
            while (!source)
                source = _pool.Get();
            try
            {
                source.transform.position = options.Tracking ? options.Target.position : position ?? _host.position;
                source.spatialBlend = position.HasValue || options.Tracking ? 1 : 0;
                source.pitch = options.Pitch;
                source.outputAudioMixerGroup = cue.Output;
                source.clip = clip;
                source.loop = cue.Loop && cue.StartTime == 0 && cue.EndTime == 0;
                source.priority = cue.Priority;
                return source;
            }
            catch
            {
                Release(source);
                throw;
            }
        }

        internal void Release(AudioSource source)
        {
            source.Stop();
            source.clip = null;
            source.outputAudioMixerGroup = null;
            _pool.Release(source);
        }

        private AudioSource Create()
        {
            var child = new GameObject("AudioSource");
            child.transform.SetParent(_host, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            return source;
        }

        private static void Destroy(AudioSource source)
        {
            if (source)
                UnityEngine.Object.Destroy(source.gameObject);
        }

        public void Dispose() => _pool.Dispose();
    }
}
