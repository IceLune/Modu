using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Modu.UI
{
    /// <summary>管理归属于页面的弹窗排队、去重和过期检查。</summary>
    public partial class UIContext
    {
        /// <summary>保存单次排队请求的所属页面、去重标识、优先级和截止时间。</summary>
        private sealed class Ticket
        {
            internal UIHandle Owner;
            internal Type Key;
            internal string EventId;
            internal int Priority;
            internal double Deadline;
            internal CancellationToken Token;
            internal readonly UniTaskCompletionSource<CloseReason?> Ready = new();
        }

        private readonly List<Ticket> _tickets = new();
        private Ticket _presenting;
        private bool _dispatching;
        private readonly List<Ticket> _finished = new();
        /// <summary>仍在等待调度的弹窗请求数量。</summary>
        public int PendingCount => _tickets.Count;

        #region 自动弹窗

        /// <inheritdoc/>
        public async UniTask<PopupOutcome<TResult>> EnqueueAsync<TPopup, TArgs, TResult>(TArgs args,
            string eventId, PageHandle owner, int priority = 0, float seconds = 30,
            Func<bool> eligible = null, CancellationToken token = default) where TPopup : PopupView<TArgs, TResult>
        {
            EnsureAvailable();
            var key = ViewKey.For(typeof(TPopup));
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(eventId) || float.IsNaN(seconds))
                throw new ArgumentException("事件编号不能为空，有效期必须是数字。");
            if (owner == null || !_stack.Exists(item => item.Handle == owner))
                return new PopupOutcome<TResult>(CloseReason.OwnerClosed, default);
            if (Matches(_presenting) || _tickets.Exists(Matches))
                return new PopupOutcome<TResult>(CloseReason.Duplicate, default);

            var ticket = new Ticket
            {
                Token = token, Owner = owner, Key = key.ViewType, EventId = eventId, Priority = priority,
                Deadline = Time.realtimeSinceStartupAsDouble + seconds
            };
            var index = _tickets.FindIndex(item => item.Priority < priority);
            _tickets.Insert(index < 0 ? _tickets.Count : index, ticket);
            Trace(owner, "排队 " + key.Id);
            if (!_dispatching)
                DispatchAsync().Forget();

            var reason = await ticket.Ready.Task;
            if (reason.HasValue)
                return new PopupOutcome<TResult>(reason.Value, default);
            try
            {
                if (eligible != null && !eligible())
                    return new PopupOutcome<TResult>(CloseReason.Ineligible, default);
                var popup = await OpenAsync<TPopup, TArgs, TResult>(args, owner, token);
                return await popup.WaitClosedAsync(token);
            }
            finally
            {
                _presenting = null;
            }

            // 使用句柄身份区分同一页面的不同展示。
            bool Matches(Ticket item) => item != null && item.Owner == owner && item.Key == key.ViewType &&
                                         item.EventId == eventId;
        }

        // 每个上下文最多一个逐帧等待。先摘除结束的请求，再交付结果，允许回调重新入队。
        private async UniTask DispatchAsync()
        {
            _dispatching = true;
            try
            {
                while (_tickets.Count > 0)
                {
                    await UniTask.NextFrame();
                    var now = Time.realtimeSinceStartupAsDouble;
                    var kept = 0;
                    var next = -1;
                    for (var i = 0; i < _tickets.Count; i++)
                    {
                        var item = _tickets[i];
                        if (item.Token.IsCancellationRequested || item.Owner.IsClosed || now >= item.Deadline)
                        {
                            _finished.Add(item);
                            continue;
                        }
                        if (next < 0 && item.Owner == Current)
                            next = kept;
                        if (kept != i)
                            _tickets[kept] = item;
                        kept++;
                    }
                    _tickets.RemoveRange(kept, _tickets.Count - kept);
                    if (next >= 0 && !IsBusy && !IsInputBlocked && _presenting == null)
                    {
                        var selected = _tickets[next];
                        _tickets.RemoveAt(next);
                        _presenting = selected;
                        selected.Ready.TrySetResult(null);
                    }

                    foreach (var item in _finished)
                        FinishTicket(item);
                    _finished.Clear();
                }
            }
            finally
            {
                _dispatching = false;
            }
        }

        private void ClosePendingTickets()
        {
            while (_tickets.Count > 0)
            {
                var index = _tickets.Count - 1;
                var item = _tickets[index];
                _tickets.RemoveAt(index);
                FinishTicket(item);
            }
        }

        private void FinishTicket(Ticket item)
        {
            if (item.Token.IsCancellationRequested)
                item.Ready.TrySetCanceled(item.Token);
            else
                item.Ready.TrySetResult(_shutdown != null || item.Owner.IsClosed
                    ? CloseReason.OwnerClosed : CloseReason.Expired);
        }

        #endregion
    }
}
