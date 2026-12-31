using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;

namespace Modu.Save.Editor
{
    // 每次只编辑一个独立副本，写入前比较原始文件以发现过期修改。
    internal sealed class SaveDocument
    {
        private readonly string _path;
        private readonly byte[] _original;
        private readonly byte[] _source;
        private readonly byte[] _oversizeDigest;

        internal string RestoreBlockedReason { get; }
        internal int CorruptLimit { get; set; } = FileSaveStorage.DEFAULT_CORRUPT_LIMIT;

        internal string Type { get; }
        internal int Revision { get; }
        internal ISaveDocumentEditor Editor { get; }
        internal bool Backup { get; }

        internal SaveDocument(string path, bool backup)
        {
            _path = path;
            Backup = backup;
            _source = FileSaveStorage.Read(backup ? path + ".bak" : path);
            if (_source == null)
                throw new FileNotFoundException(backup ? "没有上一版备份。" : "正式存档不存在，可尝试查看备份。");
            var (type, revision, payload) = SaveEnvelope.Unpack(_source);
            Type = type;
            Revision = revision;
            Editor = SaveEditorFormats.Create(type, payload);
            if (!backup)
            {
                _original = _source;
                return;
            }

            // 备份可以单独预览。主档不可访问时，不能建立防覆盖基准。
            try
            {
                _original = ReadPrimary(out _oversizeDigest);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                RestoreBlockedReason = $"无法核对主档，只能查看备份。请解除占用或检查权限后重新打开。{error.Message}";
            }
        }

        // 超限主档按流计算摘要，避免把整个异常文件加载到内存。
        private byte[] ReadPrimary(out byte[] oversizeDigest)
        {
            oversizeDigest = null;
            try
            {
                return FileSaveStorage.Read(_path);
            }
            catch (InvalidDataException)
            {
                using var stream = File.OpenRead(_path);
                if (stream.Length <= SaveEnvelope.MAX_BYTES)
                    throw new IOException("主档已变化，请重新读取。");
                using var sha = SHA256.Create();
                oversizeDigest = sha.ComputeHash(stream);
                return null;
            }
        }

        // 文件仍为打开时的版本才允许提交。备份恢复不会覆盖保留的备份。
        internal void Commit()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请退出运行模式后再写入。");
            if (RestoreBlockedReason != null)
                throw new IOException(RestoreBlockedReason);
            var current = ReadPrimary(out var digest);
            if ((current == null) != (_original == null) || !current.AsSpan().SequenceEqual(_original) ||
                !digest.AsSpan().SequenceEqual(_oversizeDigest))
                throw new IOException("磁盘文件已变化，请重新读取后再编辑。");
            if (Backup)
            {
                if (!_source.AsSpan().SequenceEqual(FileSaveStorage.Read(_path + ".bak")))
                    throw new IOException("备份已变化，请重新读取。");
                if (current != null)
                {
                    try
                    {
                        var primary = SaveEnvelope.Unpack(current);
                        if (primary.type != Type || primary.revision > Revision)
                            throw new InvalidOperationException("正式存档类型不同或版本更高，已停止恢复。");
                    }
                    catch (InvalidDataException)
                    {
                        // 校验失败的主档会由文件层隔离保留。
                    }
                }
            }
            var bytes = Backup ? _source : SaveEnvelope.Pack(Type, Editor.Serialize(), Revision);
            FileSaveStorage.Commit(_path, bytes, Backup, CorruptLimit);
        }
    }
}
