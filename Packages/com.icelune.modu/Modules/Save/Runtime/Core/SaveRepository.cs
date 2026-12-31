using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    internal sealed class SaveRepository
    {
        private readonly ISaveStorage _storage;
        private readonly ISaveSerializer _serializer;
        private readonly SaveMigration _migration;
        private readonly Dictionary<string, byte[]> _verified = new(StringComparer.Ordinal);

        internal int WriteCount { get; private set; }
        internal int RecoveryCount { get; private set; }

        internal SaveRepository(ISaveStorage storage, ISaveSerializer serializer, SaveMigration migration)
        {
            _storage = storage;
            _serializer = serializer;
            _migration = migration;
        }

        // 只缓存摘要，限制大量一次性检查点的驻留成本。
        private void Remember(string key, byte[] bytes)
        {
            if (_verified.Count >= 128)
                _verified.Clear();
            _verified[key] = SaveEnvelope.Digest(bytes).ToArray();
        }

        internal void Forget(string key) => _verified.Remove(key);

        // 排队后才封装字节，线程池只接触独立快照，不访问模型或可变配置。
        internal async UniTask CommitAsync<T>(string key, byte[] payload) where T : class
        {
            var type = _serializer.TypeId<T>();
            var version = _migration.Version<T>();
            var bytes = await SaveEnvelope.PackAsync(type, payload, version);
            // 写入前先校验旧档，必要时先恢复主档，避免损坏的数据覆盖可用备份。
            await ReadAsync<T>(key, false);
            await _storage.WriteAsync(key, bytes, false);
            if (_serializer is IReusableSaveSerializer)
                Remember(key, bytes);
            WriteCount++;
        }

        // 只有数据确实损坏或主文件缺失时才读取备份。权限错误和协议错误交给调用方。
        internal async UniTask<T> ReadAsync<T>(string key, bool migrate = true) where T : class
        {
            var type = _serializer.TypeId<T>();
            InvalidDataException failure = null;
            try
            {
                var primary = await _storage.ReadAsync(key, false);
                if (primary != null)
                    return await DecodeAsync(primary, !migrate);
            }
            catch (InvalidDataException error)
            {
                failure = error;
            }

            var backup = await _storage.ReadAsync(key, true);
            if (backup == null)
            {
                if (failure != null)
                    throw new InvalidDataException($"{key} 主文件损坏且没有备份。", failure);
                return null;
            }
            var data = await DecodeAsync(backup);
            await _storage.WriteAsync(key, backup, true);
            RecoveryCount++;
            return data;

            // 校验负载及业务类型后才能恢复原件。
            async UniTask<T> DecodeAsync(byte[] bytes, bool validating = false)
            {
                var (actual, revision, offset) = await SaveEnvelope.ValidateAsync(bytes);
                if (actual != type)
                    throw new InvalidOperationException($"存档类型不匹配，实际为 {actual}，请求为 {type}。");
                if (revision > _migration.Version<T>())
                    throw new NotSupportedException($"{key} 的业务版本 {revision} 高于当前客户端。");
                // 只复用本会话已知的快照。每次仍重新校验整个文件，外部改写会走完整解析。
                if (validating && _verified.TryGetValue(key, out var digest) &&
                    SaveEnvelope.Digest(bytes).SequenceEqual(digest))
                    return null;
                var model = _serializer.Deserialize<T>(SaveEnvelope.Payload(bytes, offset)) ??
                            throw new InvalidDataException($"{key} 解析结果为空。");
                if (migrate)
                    _migration.Upgrade(model, revision);
                Remember(key, bytes);
                return model;
            }
        }
    }
}
