using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace Modu.UI
{
    /// <summary>管理构造时注入的常驻界面上下文。</summary>
    public interface IUIService
    {
        /// <summary>按具体类型获取上下文，不存在时抛出异常。</summary>
        /// <typeparam name="T">上下文的具体类型，例如 <c>MainUIContext</c>。</typeparam>
        T Get<T>() where T : class, IUIContext;
        /// <summary>尝试获取指定类型的上下文。</summary>
        /// <typeparam name="T">上下文的具体类型，例如 <c>MainUIContext</c>。</typeparam>
        /// <param name="context">匹配的上下文。不存在时返回 false，输出值为空。</param>
        bool TryGet<T>(out T context) where T : class, IUIContext;
        /// <summary>检查指定具体类型是否存在。</summary>
        /// <typeparam name="T">上下文的具体类型，例如 <c>MainUIContext</c>。</typeparam>
        bool Contains<T>() where T : class, IUIContext;
        /// <summary>按具体类型查阅仍在运行的界面上下文。</summary>
        IReadOnlyDictionary<Type, IUIContext> Contexts { get; }
        /// <summary>关闭全部上下文并等待资源释放。</summary>
        UniTask ShutdownAsync();
    }
}
