using System.IO;
using System.IO.Compression;

namespace Modu.Save.Compression
{
    /// <summary>使用 GZip 压缩存档，解压时分块限制输出长度。</summary>
    public sealed class GZipSaveCodec : ISaveCodec
    {
        /// <inheritdoc/>
        public byte Format => 1;

        /// <inheritdoc/>
        public byte[] Encode(string key, byte[] data)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, true))
                gzip.Write(data, 0, data.Length);
            return output.ToArray();
        }

        /// <inheritdoc/>
        public byte[] Decode(string key, byte[] data, int limit)
        {
            using var input = new MemoryStream(data);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + count > limit)
                    throw new InvalidDataException("解压结果超过存档大小限制。");
                output.Write(buffer, 0, count);
            }
            return output.ToArray();
        }
    }
}
