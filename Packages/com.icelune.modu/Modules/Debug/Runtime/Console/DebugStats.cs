#if UNITY_EDITOR || DEVELOPMENT_BUILD
using TMPro;
using UnityEngine;
using UnityEngine.Profiling;

namespace Modu.Diagnostics
{
    internal sealed class DebugStats
    {
        private readonly TMP_Text _header;
        private readonly TMP_Text _hud;
        private float _elapsed;
        private int _frames;

        internal DebugStats(TMP_Text header, TMP_Text hud)
        {
            _header = header;
            _hud = hud;
        }

        internal void Tick(bool open, bool pinned)
        {
            var showHud = pinned && !open;
            var background = _hud.transform.parent.gameObject;
            if (background.activeSelf != showHud)
                background.SetActive(showHud);
            if (!open && !pinned)
            {
                _frames = 0;
                _elapsed = 0;
                return;
            }
            _elapsed += Time.unscaledDeltaTime;
            _frames++;
            if (_elapsed < 0.5f)
                return;
            var fps = _frames / _elapsed;
            var frame = 1000 * _elapsed / _frames;
            var memory = Profiler.GetTotalAllocatedMemoryLong() / 1048576f;
            var managed = Profiler.GetMonoUsedSizeLong() / 1048576f;
            _header.text = $"{fps:F1} FPS     {frame:F2} ms     {memory:F1} MiB";
            _hud.text = $"{fps:F1} FPS     {frame:F2} ms\nUnity   {memory:F1} MiB\n托管堆   {managed:F1} MiB";
            _frames = 0;
            _elapsed = 0;
        }
    }
}
#endif
