using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Modu.Save.Protobuf;

namespace Modu.Save
{
    /// <summary>串行读写当前账号和槽位的存档，数据对象由调用方持有。</summary>
    public sealed class SaveService : ISaveService, ISaveDiagnostics, IDisposable
    {
        private readonly ISaveStorage _storage;
        private readonly ISaveSerializer _serializer;
        private readonly HashSet<string> _deleting = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _gate = new(1, 1);
        private AsyncLazy _close;

        private SaveRepository Repository { get; }

        /// <summary>绑定当前账号和槽位的存储，默认使用 Protobuf。</summary>
        public SaveService(ISaveStorage storage, ISaveSerializer serializer = null, SaveMigration migration = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _serializer = serializer ?? new ProtobufSerializer();
            migration ??= new SaveMigration();
            migration.Freeze();
            Repository = new SaveRepository(_storage, _serializer, migration);
        }

        /// <inheritdoc/>
        public int WriteCount => Repository.WriteCount;
        /// <inheritdoc/>
        public int RecoveryCount => Repository.RecoveryCount;

        #region 业务入口

        // 长协议名采用固定长度键，避免超出文件存储的路径段限制。
        private string DefaultKey<T>() where T : class
        {
            EnsureOpen();
            var id = _serializer.TypeId<T>();
            if (Encoding.UTF8.GetByteCount(id) <= 64)
                return id;
            using var sha = SHA256.Create();
            return "type/" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(id)));
        }

        /// <inheritdoc/>
        public bool Exists<T>() where T : class => Exists(DefaultKey<T>());

        /// <inheritdoc/>
        public UniTask DeleteAsync<T>() where T : class => DeleteAsync(DefaultKey<T>());

        /// <inheritdoc/>
        public UniTask SaveAsync<T>(T data) where T : class => SaveAsync(DefaultKey<T>(), data);

        /// <inheritdoc/>
        public UniTask<T> LoadAsync<T>() where T : class => LoadAsync<T>(DefaultKey<T>());

        /// <inheritdoc/>
        public UniTask<T> LoadOrDefaultAsync<T>() where T : class, new() => LoadOrDefaultAsync<T>(DefaultKey<T>());

        /// <inheritdoc/>
        public async UniTask<T> LoadOrDefaultAsync<T>(string key) where T : class, new() =>
            await LoadAsync<T>(key) ?? new T();

        /// <inheritdoc/>
        public bool Exists(string key)
        {
            EnsureOpen();
            return _storage.Exists(key);
        }

        /// <inheritdoc/>
        public async UniTask SaveAsync<T>(string key, T data) where T : class
        {
            EnsureOpen();
            if (_deleting.Contains(key))
                throw new InvalidOperationException($"{key} 正在删除，请等待删除结束后重新加载。");
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("存档键不能为空。", nameof(key));
            // 在第一次等待前序列化，避免排队期间修改模型影响本次提交。
            var payload = _serializer.Serialize(data);
            await _gate.WaitAsync();
            try
            {
                await Repository.CommitAsync<T>(key, payload);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <inheritdoc/>
        public async UniTask<T> LoadAsync<T>(string key) where T : class
        {
            EnsureOpen();
            await _gate.WaitAsync();
            try
            {
                return await Repository.ReadAsync<T>(key);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <inheritdoc/>
        public async UniTask DeleteAsync(string key)
        {
            EnsureOpen();
            if (!_deleting.Add(key))
                throw new InvalidOperationException($"{key} 正在删除。");
            await _gate.WaitAsync();
            try
            {
                await _storage.DeleteAsync(key);
                Repository.Forget(key);
            }
            finally
            {
                _deleting.Remove(key);
                _gate.Release();
            }
        }

        void IDisposable.Dispose()
        {
            if (_close == null)
                CloseAsync().Forget();
        }

        /// <inheritdoc/>
        public UniTask CloseAsync() => (_close ??= new AsyncLazy(CloseCoreAsync)).Task;

        // 关闭请求先阻止新操作，再等待已有读写释放队列。
        private async UniTask CloseCoreAsync()
        {
            await _gate.WaitAsync();
            _gate.Release();
        }

        #endregion

        // 防止服务关闭后发起新请求。
        private void EnsureOpen()
        {
            if (_close != null)
                throw new ObjectDisposedException(nameof(SaveService));
        }
    }
}
