using System;
using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    /// <summary>在存储层外包装一层编码，可组合多层。按最外层到最内层的顺序写入。</summary>
    public sealed class SaveCodecStorage : ISaveStorage
    {
        private readonly ISaveStorage _inner;
        private readonly ISaveCodec _codec;

        /// <summary>绑定下层存储与本层编码器。</summary>
        public SaveCodecStorage(ISaveStorage inner, ISaveCodec codec)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
        }

        /// <inheritdoc/>
        public bool Exists(string key) => _inner.Exists(key);

        /// <inheritdoc/>
        public UniTask DeleteAsync(string key) => _inner.DeleteAsync(key);

        /// <inheritdoc/>
        public async UniTask<byte[]> ReadAsync(string key, bool backup)
        {
            var bytes = await _inner.ReadAsync(key, backup);
            if (bytes == null)
                return null;
            if (!IsEncoded(bytes) || bytes[3] != _codec.Format)
                throw new NotSupportedException("存档编码与当前配置不匹配，请检查压缩和加密顺序。");
            return await UniTask.RunOnThreadPool(() =>
            {
                var data = new byte[bytes.Length - 4];
                Buffer.BlockCopy(bytes, 4, data, 0, data.Length);
                return _codec.Decode(key, data, SaveEnvelope.MAX_BYTES);
            });
        }

        /// <inheritdoc/>
        public async UniTask WriteAsync(string key, byte[] bytes, bool repair)
        {
            var encoded = await UniTask.RunOnThreadPool(() =>
            {
                var data = _codec.Encode(key, bytes);
                if (data.Length > SaveEnvelope.MAX_BYTES - 4)
                    throw new ArgumentException("编码后的存档超过 32 MiB 限制。");
                var result = new byte[data.Length + 4];
                result[0] = (byte)'S';
                result[1] = (byte)'C';
                result[2] = 1;
                result[3] = _codec.Format;
                Buffer.BlockCopy(data, 0, result, 4, data.Length);
                return result;
            });
            await _inner.WriteAsync(key, encoded, repair);
        }

        // 未配置编码器时，禁止将已编码文件当成损坏的普通存档。
        internal static bool IsEncoded(byte[] bytes) =>
            bytes.Length >= 4 && bytes[0] == 'S' && bytes[1] == 'C' && bytes[2] == 1;
    }
}
