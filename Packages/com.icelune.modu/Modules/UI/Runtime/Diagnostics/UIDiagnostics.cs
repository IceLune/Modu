#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>在编辑器中关联视图实例与源预制体。</summary>
    public abstract partial class UIView
    {
        /// <summary>用于从运行实例定位资源的源预制体。</summary>
        public GameObject SourcePrefab { get; set; }
        /// <summary>当前视图的页签诊断信息，无页签时为空。</summary>
        public virtual string SheetSummary => null;
    }

    /// <summary>为编辑器提供界面上下文快照和导航历史。</summary>
    public partial class UIContext
    {
        private readonly Queue<string> _history = new();
        private readonly Dictionary<long, double> _started = new();
        private static readonly List<UIContext> _contexts = new();
        /// <summary>编辑器正在观察的界面上下文列表。</summary>
        public static IReadOnlyList<UIContext> Contexts => _contexts;
        /// <summary>当前上下文最近的导航记录。</summary>
        public IEnumerable<string> History => _history;
        /// <summary>当前宿主的显示名称，宿主释放后显示卸载状态。</summary>
        public string HostName => _host ? _host.name : "已卸载";

        // 同一上下文串行执行导航，只保留最近 128 次成功进场样本。
        private readonly double[] _elapsed = new double[128];
        private readonly double[] _sorted = new double[128];
        private int _samples;
        private int _lookups;
        private int _hits;
        private double _start;
        private double _loaded;
        private double _created;
        private double _bound;
        private double _animation;
        private double _animated;
        private long _allocated;
        private bool _warm;
        private bool _reused;
        private string _lastSample;
        private double _average;
        private double _p95;

        partial void BeginSample()
        {
            _start = Time.realtimeSinceStartupAsDouble;
            _loaded = 0;
            _warm = false;
            _allocated = System.GC.GetAllocatedBytesForCurrentThread();
        }

        partial void MarkPrefabReady(bool warmed)
        {
            _warm = warmed;
            _loaded = Time.realtimeSinceStartupAsDouble;
        }

        partial void MarkViewReady(bool reused)
        {
            _reused = reused;
            _created = Time.realtimeSinceStartupAsDouble;
        }

        partial void MarkBound() => _bound = Time.realtimeSinceStartupAsDouble;
        partial void MarkAnimating() => _animation = Time.realtimeSinceStartupAsDouble;
        partial void MarkAnimated() => _animated = Time.realtimeSinceStartupAsDouble;

        partial void EndSample(string key, bool reset)
        {
            var elapsed = (Time.realtimeSinceStartupAsDouble - _start) * 1000;
            var bytes = System.GC.GetAllocatedBytesForCurrentThread() - _allocated;
            if (!reset)
            {
                _lookups++;
                if (_reused)
                    _hits++;
            }

            _elapsed[_samples++ % _elapsed.Length] = elapsed;
            var count = System.Math.Min(_samples, _elapsed.Length);
            System.Array.Copy(_elapsed, _sorted, count);
            System.Array.Sort(_sorted, 0, count);
            _p95 = _sorted[(count * 95 - 1) / 100];
            double sum = 0;
            for (var i = 0; i < count; i++)
                sum += _sorted[i];
            _average = sum / count;
            var preparation = _reused ? $"缓存取出 {(_created - _start) * 1000:F2}" :
                _loaded == 0 ? $"加载与创建 {(_created - _start) * 1000:F2}" :
                $"{(_warm ? "预加载等待" : "加载")} {(_loaded - _start) * 1000:F2}    实例化 {(_created - _loaded) * 1000:F2}";
            _lastSample = $"{key}    总计 {elapsed:F2} ms    主线程分配增量 {bytes:N0} B\n" +
                          $"{preparation}    初始化与绑定 {(_bound - _created) * 1000:F2}    转场 {(_animated - _animation) * 1000:F2} ms";
        }

        /// <summary>最近成功进场的分段耗时与滚动统计，分配量包含采样区间内的其他主线程工作。</summary>
        public string PerformanceSummary
        {
            get
            {
                var ratio = _lookups == 0 ? "—" : $"{(double)_hits / _lookups:P1}";
                var count = System.Math.Min(_samples, _elapsed.Length);
                return $"预加载 {PreloadCount}    缓存命中 {ratio} ({_hits}/{_lookups})    空闲提示 {_toastPool?.CountInactive ?? 0}\n" +
                       (count == 0 ? "等待首次成功进场" :
                           $"最近 {count} 次    平均 {_average:F2} ms    P95 {_p95:F2} ms\n{_lastSample}");
            }
        }

        /// <summary>清零本轮统计，不影响实际缓存和正在进行的导航。</summary>
        public void ResetPerformance()
        {
            _samples = _hits = _lookups = 0;
            _lastSample = null;
        }

        #region 编辑器观察

        // 兼容禁用域重载的播放模式。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetObservers() => _contexts.Clear();

        // 把当前上下文登记到编辑器观察列表。
        partial void Observe() => _contexts.Add(this);
        // 从观察列表移除当前上下文，避免保留已关闭的界面。
        partial void Unobserve() => _contexts.Remove(this);

        // 记录最近的导航操作和耗时。
        partial void Trace(UIHandle handle, string action)
        {
            if (_history.Count == 256)
                _history.Dequeue();
            var now = Time.realtimeSinceStartupAsDouble;
            if (action is "开始加载" or "开始退场")
                _started[handle.Id] = now;
            var timing = string.Empty;
            if (_started.TryGetValue(handle.Id, out var start))
            {
                timing = $"    +{(now - start) * 1000:F1} ms";
                if (action == "进入前台" || action.StartsWith("退出") || action.StartsWith("回滚") ||
                    action.StartsWith("清理异常"))
                    _started.Remove(handle.Id);
            }
            _history.Enqueue($"{now:F3} s    #{handle.Id}  {handle.Key}    {action}{timing}");
        }

        /// <summary>枚举当前实例，仅供编辑器在刷新时读取。</summary>
        public IEnumerable<(long id, string key, UIView view)> InspectViews()
        {
            foreach (var entry in _stack)
                if (entry.View)
                    yield return (entry.Handle.Id, entry.Handle.Key, entry.View);
            foreach (var item in _idle)
                if (item.view)
                    yield return (0, item.key.Name, item.view);
        }

        /// <summary>只清除诊断字符串。</summary>
        public void ClearHistory() => _history.Clear();

        /// <summary>按需生成只读快照，不保留业务参数。</summary>
        public string Describe()
        {
            var info = new StringBuilder();
            if (_provider is IResourceDiagnostics resources)
            {
                var summary = resources.ResourceSummary;
                if (!string.IsNullOrEmpty(summary))
                    info.AppendLine(summary);
            }
            info.AppendLine($"页面 {PageCount}    弹窗 {PopupCount}    缓存 {CachedCount}    命中 {CacheHits}");
            info.AppendLine($"生命周期回调 {(_hook ? "执行中" : "空闲")}    关闭 {(_shutdown == null ? "未请求" : "已请求")}    待归还下载 {_abandoned}");
            info.AppendLine($"导航 {(IsBusy ? "进行中" : "空闲")}    输入 {(IsInputBlocked || IsBusy ? "锁定" : "开放")}    加载 {LoadingCount}    提示 {ToastCount}");
            for (var i = 0; i < _stack.Count; i++)
            {
                var entry = _stack[i];
                var state = !entry.View ? "快照" : entry == Top ? "前台" : i < PageCount - 1 ? "挂起" : "遮挡";
                var owner = i < PageCount ? "页面" : $"弹窗 ← #{_stack[i - 1].Handle.Id}";
                var instance = entry.View ? entry.View.GetInstanceID() : 0;
                var sheet = entry.View ? entry.View.SheetSummary : null;
                info.AppendLine($"{owner}    #{entry.Handle.Id} {entry.Handle.Key}    {state}    实例 {instance}    资源代次 {entry.Version}");
                if (!string.IsNullOrEmpty(sheet))
                    info.AppendLine("    页签    " + sheet);
            }
            var system = UnityEngine.EventSystems.EventSystem.current;
            if (system && system.currentSelectedGameObject && system.currentSelectedGameObject.transform.IsChildOf(_host))
                info.AppendLine($"当前焦点    {system.currentSelectedGameObject.name}");
            foreach (var item in _idle)
                info.AppendLine("缓存    " + item.key);
            foreach (var ticket in _tickets)
                info.AppendLine($"等待    {ticket.Key}    所属 #{ticket.Owner.Id}    优先级 {ticket.Priority}");
            return info.ToString();
        }

        #endregion
    }
}
#endif
