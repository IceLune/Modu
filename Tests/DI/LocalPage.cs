using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.UI;
using R3;
using UnityEngine.UI;
using VContainer;

public sealed class WalletData
{
    public int Gold = 42;
    public int Diamond;
}

public sealed class WalletProxy : Proxy<WalletData>
{
    internal bool IsDisposed { get; private set; }

    internal WalletProxy(WalletData model) : base(model) { }

    internal void Add(int gold, int diamond)
    {
        Model.Gold += gold;
        Model.Diamond += diamond;
        Notify();
    }

    public override void Dispose()
    {
        IsDisposed = true;
        base.Dispose();
    }
}

/// <summary>验证本地加载器能实例化页面并传入参数。</summary>
public sealed class LocalPage : PageView<WalletProxy>
{
    [Inject] private IUIService _service;

    /// <inheritdoc/>
    protected override void OnCreate()
    {
        if (_service == null || ResolveModel<IUIService>() != _service)
            throw new System.InvalidOperationException("视图创建前未完成注入。");
    }

    private static Text _gold;
    internal static string Text => _gold.text;
    internal static int GoldUpdates { get; private set; }
    internal static int TotalUpdates { get; private set; }

    /// <inheritdoc/>
    protected override UniTask OnWillOpen(WalletProxy args, CancellationToken token)
    {
        GoldUpdates = 0;
        TotalUpdates = 0;
        _gold = GetComponent<Text>();
        args.Observe(m => m.Gold).Do(_ => GoldUpdates++).SubscribeToText(_gold).RegisterTo(OpenToken);
        args.Observe(m => (m.Gold, m.Diamond)).Subscribe(_ => TotalUpdates++).RegisterTo(OpenToken);
        return UniTask.CompletedTask;
    }
}
