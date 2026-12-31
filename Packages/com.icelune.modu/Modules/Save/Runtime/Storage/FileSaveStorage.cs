using System;
using System.IO;
using System.Text;
using Cysharp.Threading.Tasks;

namespace Modu.Save
{
    /// <summary>本地文件存储。一个根目录、账号和槽位组合应只交给一个服务管理。</summary>
    public sealed class FileSaveStorage : ISaveStorage
    {
        internal const int DEFAULT_CORRUPT_LIMIT = 3;
        private readonly string _directory;
        private readonly int _corruptLimit;

        /// <summary>指定根目录、账号、槽位和每个键保留的隔离原件数量。0 表示不保留。</summary>
        public FileSaveStorage(string root, string account, string slot = "default",
            int corruptLimit = DEFAULT_CORRUPT_LIMIT)
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new ArgumentException("存档目录不能为空。", nameof(root));
            if (corruptLimit < 0)
                throw new ArgumentOutOfRangeException(nameof(corruptLimit));
            _corruptLimit = corruptLimit;
            _directory = Path.Combine(Path.GetFullPath(root), Segment(account), Segment(slot));
        }

        /// <summary>返回正式文件的绝对路径，供诊断及备份工具使用。</summary>
        public string GetPath(string key) => Path.Combine(_directory, Segment(key) + ".sav");

        /// <inheritdoc/>
        public bool Exists(string key)
        {
            var path = GetPath(key);
            return File.Exists(path) || File.Exists(path + ".bak");
        }

        /// <inheritdoc/>
        public UniTask<byte[]> ReadAsync(string key, bool backup)
        {
            var path = GetPath(key);
            return UniTask.RunOnThreadPool(() =>
            {
                if (!backup)
                    ResolveInterruptedDelete(path);
                return Read(backup ? path + ".bak" : path);
            });
        }

        /// <inheritdoc/>
        public UniTask WriteAsync(string key, byte[] bytes, bool repair)
        {
            var path = GetPath(key);
            return UniTask.RunOnThreadPool(() => Commit(path, bytes, repair, _corruptLimit));
        }

        /// <inheritdoc/>
        public UniTask DeleteAsync(string key)
        {
            var path = GetPath(key);
            return UniTask.RunOnThreadPool(() => Delete(path));
        }

        // 备份暂时改名，删除主档是提交点。主档删除失败时恢复原来的备份路径。
        private static void Delete(string path)
        {
            ResolveInterruptedDelete(path);
            var backup = path + ".bak";
            var pending = backup + ".deleting";
            try
            {
                File.Delete(path + ".tmp");
                if (!HasFile(path))
                {
                    File.Delete(backup);
                    return;
                }
                if (!HasFile(backup))
                {
                    File.Delete(path);
                    return;
                }
                if ((File.GetAttributes(backup) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException("备份为只读，已停止删除。");
                File.Move(backup, pending);
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception error)
            {
                try
                {
                    File.Move(pending, backup);
                }
                catch (Exception rollback)
                {
                    throw new IOException($"删除失败，备份暂存于 {pending}。", new AggregateException(error, rollback));
                }
                throw;
            }
            // 已提交后清理失败不能让业务重复删除，下一次访问时再次清理。
            TryRemove(pending);
        }

        // File.Exists 对权限错误同样返回 false，不能据此丢弃待回滚的备份。
        private static bool HasFile(string path)
        {
            try
            {
                File.GetAttributes(path);
                return true;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
        }

        private static void ResolveInterruptedDelete(string path)
        {
            var pending = path + ".bak.deleting";
            if (!File.Exists(pending))
                return;
            if (HasFile(path))
                File.Move(pending, path + ".bak");
            else
                File.Delete(pending);
        }

        private static void TryRemove(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning($"存档清理失败：{error.Message}");
            }
        }

        // 编码单个路径段，避免路径穿越、系统保留名和大小写冲突。
        private static string Segment(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("账号、槽位和存档键不能为空。", nameof(value));
            var bytes = new UTF8Encoding(false, true).GetBytes(value);
            if (bytes.Length > 64)
                throw new ArgumentException("账号、槽位和存档键分别最多支持 64 个 UTF-8 字节。", nameof(value));
            return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }

        // 仅将确实缺失的文件视为空存档，权限和磁盘错误继续向上传递。
        internal static byte[] Read(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length > SaveEnvelope.MAX_BYTES)
                    throw new InvalidDataException("存档文件过大。");
                using var reader = new BinaryReader(stream);
                return reader.ReadBytes((int)stream.Length);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        // 同目录落盘并回读校验，只有完整快照才能替换正式文件。
        internal static void Commit(string path, byte[] bytes, bool repair, int corruptLimit = DEFAULT_CORRUPT_LIMIT)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path + ".bak.deleting"))
                throw new IOException("存在未完成的删除操作，请先重新读取存档。");
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (!bytes.AsSpan().SequenceEqual(Read(temp)))
                throw new IOException("临时存档回读校验失败，原存档未替换。");
            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }

            // 恢复时另存损坏的原件，避免污染唯一有效的备份。
            var previous = repair ? path + ".corrupt-" + Guid.NewGuid().ToString("N") : path + ".bak";
            File.Replace(temp, path, previous);
            if (repair)
                TrimCorruptFiles(path, previous, corruptLimit);
        }

        // 仅处理该键由框架生成的隔离原件。清理失败不影响已经完成的恢复。
        private static void TrimCorruptFiles(string path, string latest, int limit)
        {
            try
            {
                var prefix = Path.GetFileName(path) + ".corrupt-";
                var directory = new DirectoryInfo(Path.GetDirectoryName(path));
                File.SetLastWriteTimeUtc(latest, DateTime.UtcNow);
                var files = directory.GetFiles(prefix + "*");
                Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                var latestName = Path.GetFileName(latest);
                var remaining = Math.Max(0, limit - 1);
                foreach (var file in files)
                {
                    if (!file.Name.StartsWith(prefix, StringComparison.Ordinal) ||
                        !Guid.TryParseExact(file.Name.Substring(prefix.Length), "N", out _))
                        continue;
                    if (file.Name == latestName)
                    {
                        if (limit == 0)
                            TryRemove(file.FullName);
                        continue;
                    }
                    if (remaining-- <= 0)
                        TryRemove(file.FullName);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning($"清理隔离存档失败：{error.Message}");
            }
        }
    }
}
