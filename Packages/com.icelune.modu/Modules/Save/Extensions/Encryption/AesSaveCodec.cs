using System;
using System.Security.Cryptography;
using System.Text;

namespace Modu.Save.Encryption
{
    /// <summary>使用独立密钥进行 AES-256-CBC 加密和 HMAC-SHA256 认证。先验证再解密。</summary>
    public sealed class AesSaveCodec : ISaveCodec, IDisposable
    {
        private const int IV_SIZE = 16;
        private const int TAG_SIZE = 32;
        private readonly byte[] _encryptionKey = new byte[32];
        private readonly byte[] _authenticationKey = new byte[32];
        private bool _disposed;

        /// <summary>传入由宿主安全保存的 64 个随机字节，前后各 32 字节分别用于加密和认证。</summary>
        public AesSaveCodec(byte[] secret)
        {
            if (secret == null || secret.Length != 64)
                throw new ArgumentException("请提供 64 字节随机密钥。", nameof(secret));
            Buffer.BlockCopy(secret, 0, _encryptionKey, 0, 32);
            Buffer.BlockCopy(secret, 32, _authenticationKey, 0, 32);
        }

        /// <inheritdoc/>
        public byte Format => 2;

        /// <inheritdoc/>
        public byte[] Encode(string key, byte[] data)
        {
            using var aes = CreateCipher();
            aes.GenerateIV();
            using var encryptor = aes.CreateEncryptor();
            var ciphertext = encryptor.TransformFinalBlock(data, 0, data.Length);
            var bytes = new byte[IV_SIZE + ciphertext.Length + TAG_SIZE];
            Buffer.BlockCopy(aes.IV, 0, bytes, 0, IV_SIZE);
            Buffer.BlockCopy(ciphertext, 0, bytes, IV_SIZE, ciphertext.Length);
            var tag = Authenticate(key, bytes);
            Buffer.BlockCopy(tag, 0, bytes, bytes.Length - TAG_SIZE, TAG_SIZE);
            return bytes;
        }

        /// <inheritdoc/>
        public byte[] Decode(string key, byte[] data, int limit)
        {
            using var aes = CreateCipher();
            var size = data.Length - IV_SIZE - TAG_SIZE;
            if (size <= 0 || size % IV_SIZE != 0 || size - IV_SIZE > limit ||
                !CryptographicOperations.FixedTimeEquals(Authenticate(key, data), data.AsSpan(data.Length - TAG_SIZE)))
                throw new CryptographicException("存档认证失败，请检查密钥与文件完整性。");
            var iv = new byte[IV_SIZE];
            Buffer.BlockCopy(data, 0, iv, 0, IV_SIZE);
            aes.IV = iv;
            using var decryptor = aes.CreateDecryptor();
            var bytes = decryptor.TransformFinalBlock(data, IV_SIZE, size);
            if (bytes.Length > limit)
                throw new CryptographicException("解密结果超过存档大小限制。");
            return bytes;
        }

        // 每次操作独立创建算法对象，避免共享可变的初始向量。
        private Aes CreateCipher()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(AesSaveCodec));
            var aes = Aes.Create();
            aes.Key = _encryptionKey;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            return aes;
        }

        // 认证存档键、随机初始向量和密文。消息键与密文之间使用长度前缀。
        private byte[] Authenticate(string key, byte[] data)
        {
            using var mac = new HMACSHA256(_authenticationKey);
            var name = Encoding.UTF8.GetBytes(key);
            mac.TransformBlock(BitConverter.GetBytes(name.Length), 0, sizeof(int), null, 0);
            mac.TransformBlock(name, 0, name.Length, null, 0);
            mac.TransformFinalBlock(data, 0, data.Length - TAG_SIZE);
            return mac.Hash;
        }

        /// <summary>关闭服务并等待所有操作完成后清除本实例的密钥副本。</summary>
        public void Dispose()
        {
            Array.Clear(_encryptionKey, 0, _encryptionKey.Length);
            Array.Clear(_authenticationKey, 0, _authenticationKey.Length);
            _disposed = true;
        }
    }
}
