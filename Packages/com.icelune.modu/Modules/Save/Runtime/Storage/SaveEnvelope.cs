using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    // 文件布局为魔数、格式版本、消息类型、负载和 SHA-256 校验值。
    internal static class SaveEnvelope
    {
        internal const int MAX_BYTES = 32 * 1024 * 1024;
        private const int MAGIC = 0x31564153;
        private const int VERSIONED_FORMAT = 2;
        private const int HASH_BYTES = 32;
        private const int HEADER_BYTES = 10;

        // 大文件的复制和摘要计算转到线程池，小文件避免调度和回主线程的开销。
#if !UNITY_WEBGL || UNITY_EDITOR
        private const int BACKGROUND_BYTES = 256 * 1024;
#endif

        internal static UniTask<byte[]> PackAsync(string type, byte[] payload, int revision)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (payload.Length >= BACKGROUND_BYTES)
                return PackInBackgroundAsync(type, payload, revision);
#endif
            return UniTask.FromResult(Pack(type, payload, revision));
        }

        internal static UniTask<(string type, int revision, int offset)> ValidateAsync(byte[] bytes)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (bytes.Length >= BACKGROUND_BYTES)
                return ValidateInBackgroundAsync(bytes);
#endif
            return UniTask.FromResult(Validate(bytes));
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private static UniTask<byte[]> PackInBackgroundAsync(string type, byte[] payload, int revision) =>
            UniTask.RunOnThreadPool(() => Pack(type, payload, revision));

        private static UniTask<(string type, int revision, int offset)> ValidateInBackgroundAsync(byte[] bytes) =>
            UniTask.RunOnThreadPool(() => Validate(bytes));
#endif

        // 在临时文件写入前构造自包含快照。
        internal static byte[] Pack(string type, byte[] payload, int revision = 1)
        {
            if (revision < 1)
                throw new ArgumentOutOfRangeException(nameof(revision));
            var header = HEADER_BYTES + (revision > 1 ? sizeof(int) : 0);
            var name = Encoding.UTF8.GetBytes(type);
            if (name.Length == 0 || name.Length > ushort.MaxValue ||
                payload.Length > MAX_BYTES - header - HASH_BYTES - name.Length)
                throw new ArgumentException("存档类型名无效或文件超过 32 MiB。");
            var bytes = new byte[header + name.Length + payload.Length + HASH_BYTES];
            using var stream = new MemoryStream(bytes);
            using var writer = new BinaryWriter(stream);
            writer.Write(MAGIC);
            writer.Write(revision == 1 ? 1 : VERSIONED_FORMAT);
            if (revision > 1)
                writer.Write(revision);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write(payload);
            using var sha = SHA256.Create();
            writer.Write(sha.ComputeHash(bytes, 0, bytes.Length - HASH_BYTES));
            return bytes;
        }

        // 类型错误或未来版本不能当作坏档，避免旧客户端用备份覆盖有效数据。
        internal static (string type, int revision, byte[] payload) Unpack(byte[] bytes)
        {
            var (type, revision, offset) = Validate(bytes);
            return (type, revision, Payload(bytes, offset));
        }

        internal static ReadOnlySpan<byte> Digest(byte[] bytes) => bytes.AsSpan(bytes.Length - HASH_BYTES);

        internal static byte[] Payload(byte[] bytes, int offset) =>
            bytes.AsSpan(offset, bytes.Length - HASH_BYTES - offset).ToArray();

        internal static (string type, int revision, int offset) Validate(byte[] bytes)
        {
            if (SaveCodecStorage.IsEncoded(bytes))
                throw new NotSupportedException("该文件已编码，请使用匹配的存储扩展。");
            if (bytes.Length < HEADER_BYTES + HASH_BYTES || bytes.Length > MAX_BYTES)
                throw new InvalidDataException("存档长度无效。");
            var limit = bytes.Length - HASH_BYTES;
            using var sha = SHA256.Create();
            if (!bytes.AsSpan(limit).SequenceEqual(sha.ComputeHash(bytes, 0, limit)))
                throw new InvalidDataException("存档校验失败。");
            using var reader = new BinaryReader(new MemoryStream(bytes));
            if (reader.ReadInt32() != MAGIC)
                throw new InvalidDataException("无法识别存档头。");
            var format = reader.ReadInt32();
            if (format != 1 && format != VERSIONED_FORMAT)
                throw new NotSupportedException("当前客户端无法读取此存档版本。");
            var header = HEADER_BYTES + (format == VERSIONED_FORMAT ? sizeof(int) : 0);
            if (limit < header)
                throw new InvalidDataException("存档头不完整。");
            var revision = format == 1 ? 1 : reader.ReadInt32();
            if (revision < 1)
                throw new InvalidDataException("存档业务版本无效。");
            var length = reader.ReadUInt16();
            if (length == 0 || length > limit - header)
                throw new InvalidDataException("存档类型字段损坏。");
            var actual = Encoding.UTF8.GetString(reader.ReadBytes(length));
            return (actual, revision, header + length);
        }
    }
}
