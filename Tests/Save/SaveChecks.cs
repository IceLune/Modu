using System;
using System.IO;
using System.Security.Cryptography;
using Cysharp.Threading.Tasks;
using Modu.Save;
using Modu.Save.Compression;
using Modu.Save.Demo;
using Modu.Save.Encryption;
using Modu.Save.Protobuf;
using Google.Protobuf.WellKnownTypes;
using UnityEngine;

// 临时验证程序入口，绝不引入正式运行时程序集。
internal static class SaveChecks
{
    // 失败时指出具体行为。
    private static void Check(bool passed, string label)
    {
        if (!passed)
            throw new InvalidOperationException(label);
    }

    // 必须得到预期异常，不能静默重置数据。
    private static async UniTask ExpectAsync<T>(Func<UniTask> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"预期异常：{typeof(T).Name}");
    }

    // 每次运行使用独立的账号根路径，绕开项目和演示存档。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Run()
    {
        var code = 1;
        try
        {
            await UniTask.NextFrame();
            var root = Path.Combine(Application.temporaryCachePath, "SaveChecks", Guid.NewGuid().ToString("N"));
            var storage = new FileSaveStorage(root, "船长", "A");
            var codec = new ProtobufSerializer().Register(VoyageData.Parser).Register(Empty.Parser);
            var service = new SaveService(storage);
            Check(!service.Exists("player") && await service.LoadAsync<VoyageData>("player") == null, "首次读取");
            var player = await service.LoadOrDefaultAsync<VoyageData>("player");
            Check(player.Equals(new VoyageData()) && !service.Exists("player") && service.WriteCount == 0,
                "指定键缺档时创建默认对象但不写盘");
            player.Credits += 10;
            player.Cargo.Add("星图");
            await service.SaveAsync("player", player);
            Check(service.WriteCount == 1 && service.Exists("player"), "等待完成即可读取文件");
            Check((await service.LoadAsync<VoyageData>("player")).Equals(player), "中文与列表往返");
            await ExpectAsync<InvalidOperationException>(() => service.SaveAsync("player", new Empty()));
            await ExpectAsync<InvalidOperationException>(async () => { await service.LoadAsync<Empty>("player"); });

            var data = new VoyageData { Credits = 11 };
            var write = service.SaveAsync("ordered", data);
            data.Credits = 22;
            var second = service.SaveAsync("ordered", data);
            await UniTask.WhenAll(write, second);
            Check((await service.LoadAsync<VoyageData>("ordered")).Credits == 22, "并发顺序");
            var path = storage.GetPath("ordered");
            Check(File.Exists(path + ".bak") && !File.Exists(path + ".tmp"), "文件轮换");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            var recovered = await service.LoadOrDefaultAsync<VoyageData>("ordered");
            Check(recovered.Credits == 11 &&
                  service.RecoveryCount == 1, "备份恢复与快照隔离");
            Check(Directory.GetFiles(Path.GetDirectoryName(path), "*.corrupt-*").Length == 1, "保留坏档");
            Check((await service.LoadAsync<VoyageData>("ordered")).Credits == 11, "已修复主档");
            await service.DeleteAsync("ordered");
            Check(!service.Exists("ordered"), "删除包含备份");
            Check(await service.LoadAsync<VoyageData>("ordered") == null, "删除后缺档");
            await service.SaveAsync("ordered", recovered);
            Check((await service.LoadAsync<VoyageData>("ordered")).Credits == 11, "业务可以显式恢复副本");

            var damaged = storage.GetPath("damaged");
            await service.SaveAsync("damaged", new VoyageData());
            await service.SaveAsync("damaged", data);
            var bytes = File.ReadAllBytes(damaged);
            bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(damaged, bytes);
            File.WriteAllBytes(damaged + ".bak", new byte[] { 0 });
            await ExpectAsync<InvalidDataException>(async () => { await service.LoadAsync<VoyageData>("damaged"); });
            await ExpectAsync<InvalidDataException>(async () =>
            {
                await service.LoadOrDefaultAsync<VoyageData>("damaged");
            });
            await ExpectAsync<InvalidDataException>(() => service.SaveAsync("damaged", data));
            Check(File.ReadAllBytes(damaged).AsSpan().SequenceEqual(bytes), "双份损坏禁止覆盖");
            Check(!new FileSaveStorage(root, "船长", "B").Exists("player") &&
                  !new FileSaveStorage(root, "游客", "A").Exists("player"), "账号和槽位隔离");
            var attempted = Path.GetFullPath(storage.GetPath("../../bad"));
            Check(attempted.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                  Path.GetDirectoryName(attempted) == Path.GetDirectoryName(path), "路径隔离");

            player.Level = 5;
            await service.SaveAsync("player", player);
            player.Level = 6;
            await service.CloseAsync();
            var reopened = new SaveService(storage, codec);
            Check((await reopened.LoadAsync<VoyageData>("player")).Level == 5, "保存后直接关闭，不额外写入后续修改");
            await reopened.SaveAsync("cycle", new VoyageData { Level = 1 });
            await reopened.SaveAsync("cycle", new VoyageData { Level = 2 });
            await reopened.SaveAsync("cycle", new VoyageData { Level = 3 });
            File.Delete(storage.GetPath("cycle"));
            Check((await reopened.LoadAsync<VoyageData>("cycle")).Level == 2, "多次轮换与缺失主档恢复");
            await reopened.CloseAsync();
            await CheckDeleteAsync(storage, codec);
            await CheckRetentionAsync(root, codec);
            await CheckFailureAsync(storage, codec);
            await CheckIndependentLoadsAsync(storage, codec);
            await CheckSnapshotsAsync(storage, codec);
            await CheckMigrationAsync(storage, codec);
            await CheckCodecsAsync(storage, codec);
            Debug.Log("SAVE_CHECK_PASS");
            code = 0;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(code);
#else
        Application.Quit(code);
#endif
    }

    // 用第一版格式建立样本，验证只读升级、失败保护和禁止降级。
    private static async UniTask CheckMigrationAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        const string KEY = "legacy";
        var path = storage.GetPath(KEY);
        var legacy = new SaveService(storage, codec);
        await legacy.SaveAsync(KEY, new VoyageData { Level = 2 });
        await legacy.CloseAsync();
        var original = File.ReadAllBytes(path);
        Check(BitConverter.ToInt32(original, 4) == 1, "保留第一版格式");
        var broken = new SaveMigration();
        broken.Register<VoyageData>(1, _ => throw new InvalidDataException());
        var failing = new SaveService(storage, codec, broken);
        await ExpectAsync<InvalidOperationException>(async () => { await failing.LoadAsync<VoyageData>(KEY); });
        await failing.CloseAsync();
        var migration = new SaveMigration();
        migration.Register<VoyageData>(1, data => data.Level += 3);
        await ExpectAsync<ArgumentException>(() => Register(1));
        await ExpectAsync<ArgumentException>(() => Register(3));
        migration.Register<VoyageData>(2, data => data.Credits = data.Level * 10);
        var current = new SaveService(storage, migration: migration);
        await ExpectAsync<InvalidOperationException>(() => Register(3));
        var entry = await current.LoadAsync<VoyageData>(KEY);
        Check(entry.Credits == 50 && entry.Level == 5 && current.WriteCount == 0, "顺序升级");
        await ExpectAsync<InvalidOperationException>(() => Register(3));
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(original), "读取升级未改动磁盘");
        await current.SaveAsync(KEY, entry);
        Check((await current.LoadAsync<VoyageData>(KEY)).Level == 5, "避免重复升级");
        await current.CloseAsync();
        var upgraded = File.ReadAllBytes(path);
        Check(BitConverter.ToInt32(upgraded, 8) == 3, "运行期间保持原注册版本");
        var old = new SaveService(storage, codec);
        await ExpectAsync<NotSupportedException>(() => old.SaveAsync(KEY, new VoyageData()));
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(upgraded) &&
              File.ReadAllBytes(path + ".bak").AsSpan().SequenceEqual(original), "阻止降级覆盖");
        await old.CloseAsync();
        Debug.Log("SAVE_MIGRATION_PASS");

        UniTask Register(int version)
        {
            migration.Register<VoyageData>(version, data => data.Level = 100);
            return UniTask.CompletedTask;
        }
    }

    // 组合压缩与加密，验证错误密钥、损坏密文及不匹配的存储配置。
    private static async UniTask CheckCodecsAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        const string KEY = "encoded";
        var secret = new byte[64];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(secret);
        using var aes = new AesSaveCodec(secret);
        random.GetBytes(secret);
        using var other = new AesSaveCodec(secret);
        var gzip = new GZipSaveCodec();
        var large = gzip.Encode(KEY, new byte[1024]);
        try
        {
            gzip.Decode(KEY, large, 128);
            throw new InvalidOperationException("未阻止解压超限。");
        }
        catch (InvalidDataException)
        {
            // 达到大小上限时必须中断解压。
        }
        var service = new SaveService(new SaveCodecStorage(new SaveCodecStorage(storage, aes), gzip), codec);
        var model = new VoyageData { Credits = 9876 };
        model.Cargo.Add(new string('a', 8000));
        var path = storage.GetPath(KEY);
        await service.SaveAsync(KEY, model);
        await service.SaveAsync(KEY, model);
        Check(model.Equals(await service.LoadAsync<VoyageData>(KEY)), "压缩与加密往返");
        var bytes = File.ReadAllBytes(path);
        var backup = File.ReadAllBytes(path + ".bak");
        Check(bytes.Length < 8000 && !bytes.AsSpan().SequenceEqual(backup), "压缩效果与随机初始向量");
        var wrong = new SaveService(new SaveCodecStorage(new SaveCodecStorage(storage, other), gzip), codec);
        await ExpectAsync<CryptographicException>(() => wrong.SaveAsync(KEY, model));
        await wrong.CloseAsync();
        var plain = new SaveService(storage, codec);
        await ExpectAsync<NotSupportedException>(() => plain.SaveAsync(KEY, model));
        await plain.CloseAsync();
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes), "密钥不匹配时保留原件");
        bytes[23] ^= 1;
        File.WriteAllBytes(path, bytes);
        await ExpectAsync<CryptographicException>(async () => { await service.LoadAsync<VoyageData>(KEY); });
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes) &&
              File.ReadAllBytes(path + ".bak").AsSpan().SequenceEqual(backup), "损坏密文不可自动回滚");
        await service.CloseAsync();
        Debug.Log("SAVE_CODEC_PASS");
    }

    private static async UniTask CheckIndependentLoadsAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        var service = new SaveService(storage, codec);
        ISaveService save = service;
        Check(await save.LoadAsync<VoyageData>() == null && !save.Exists<VoyageData>(), "默认键首次加载为空");
        var player = await save.LoadOrDefaultAsync<VoyageData>();
        player.Credits = 100;
        var fresh = await save.LoadOrDefaultAsync<VoyageData>();
        Check(fresh.Credits == 0 && !save.Exists<VoyageData>(), "缺档时每次返回独立默认对象");
        await save.SaveAsync(player);
        var first = await save.LoadOrDefaultAsync<VoyageData>();
        Check(first.Credits == 100, "有档时使用已保存的内容");
        var second = await save.LoadAsync<VoyageData>();
        Check(!ReferenceEquals(first, second) && !ReferenceEquals(player, first), "每次加载独立对象");
        first.Credits -= 30;
        Check(second.Credits == 100 && (await save.LoadAsync<VoyageData>()).Credits == 100, "未保存的修改隔离");
        await save.SaveAsync(first);
        Check((await save.LoadAsync<VoyageData>()).Credits == 70, "重新读取最新提交");
        second.Credits += 50;
        await save.SaveAsync(second);
        Check((await save.LoadAsync<VoyageData>()).Credits == 150, "同键独立副本以最后提交为准");
        player.Level = 4;
        var writing = save.SaveAsync(player);
        player.Level = 5;
        await writing;
        Check((await save.LoadAsync<VoyageData>()).Level == 4, "写入时的快照与后续修改隔离");
        var reloaded = await save.LoadAsync<VoyageData>();
        var deleting = save.DeleteAsync<VoyageData>();
        await ExpectAsync<InvalidOperationException>(() => save.SaveAsync(reloaded));
        await deleting;
        Check(!save.Exists<VoyageData>(), "默认键删除");

        var last = new VoyageData { Level = 7 };
        var pending = save.SaveAsync("last", last);
        var closing = service.CloseAsync();
        var repeated = service.CloseAsync();
        await ExpectAsync<ObjectDisposedException>(() => service.SaveAsync("last", last));
        Check(!closing.Status.IsCompleted() && !repeated.Status.IsCompleted(), "重复关闭均等待写入");
        await UniTask.WhenAll(closing, repeated);
        Check(storage.Exists("last"), "关闭等待已发起的写入");
        await pending;
        await service.CloseAsync();
        await ExpectAsync<ObjectDisposedException>(() => service.SaveAsync("last", last));
    }

    private static async UniTask CheckDeleteAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        const string KEY = "remove";
        var service = new SaveService(storage, codec);
        await service.SaveAsync(KEY, new VoyageData { Level = 1 });
        await service.SaveAsync(KEY, new VoyageData { Level = 2 });
        var path = storage.GetPath(KEY);
        var backup = path + ".bak";
        var staged = backup + ".deleting";
        var backupBytes = File.ReadAllBytes(backup);
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        var primaryBytes = File.ReadAllBytes(path);
        foreach (var locked in new[] { path, backup })
        {
            using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                await ExpectAsync<IOException>(() => service.DeleteAsync(KEY));
            Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(primaryBytes) &&
                  File.ReadAllBytes(backup).AsSpan().SequenceEqual(backupBytes) &&
                  !File.Exists(staged), "删除失败时两份原件均完整");
        }
        var attributes = File.GetAttributes(backup);
        File.SetAttributes(backup, attributes | FileAttributes.ReadOnly);
        try
        {
            await ExpectAsync<UnauthorizedAccessException>(() => service.DeleteAsync(KEY));
            Check(File.Exists(path) && File.Exists(backup), "只读备份不可删除");
        }
        finally
        {
            File.SetAttributes(backup, attributes);
        }
#endif
        File.Move(backup, staged);
        Check((await service.LoadAsync<VoyageData>(KEY)).Level == 2 &&
              File.ReadAllBytes(backup).AsSpan().SequenceEqual(backupBytes), "中断删除回滚");
        File.Move(backup, staged);
        File.Delete(path);
        Check(await service.LoadAsync<VoyageData>(KEY) == null && !File.Exists(staged), "已提交删除不复活备份");
        await service.SaveAsync(KEY, new VoyageData());
        await service.DeleteAsync(KEY);
        await service.DeleteAsync(KEY);
        Check(!service.Exists(KEY), "单文件删除和重复删除");
        await service.CloseAsync();
    }

    private static async UniTask CheckRetentionAsync(string root, ISaveSerializer codec)
    {
        foreach (var limit in new[] { 3, 1, 0 })
        {
            var storage = limit == 3 ? new FileSaveStorage(root, "default-limit") :
                new FileSaveStorage(root, "limit" + limit, corruptLimit: limit);
            var service = new SaveService(storage, codec);
            var path = storage.GetPath("test");
            await service.SaveAsync("test", new VoyageData { Level = 1 });
            await service.SaveAsync("test", new VoyageData { Level = 2 });
            File.WriteAllText(path + ".corrupt-note", "keep");
            for (byte i = 1; i <= 5; i++)
            {
                File.WriteAllBytes(path, new[] { i });
                Check((await service.LoadAsync<VoyageData>("test")).Level == 1, "损坏主档恢复");
            }
            var files = Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".corrupt-*");
            Check(files.Length == limit + 1 && File.Exists(path + ".corrupt-note"), "隔离数量与文件名范围");
            if (limit > 0)
                Check(Array.Exists(files, file => File.ReadAllBytes(file)[0] == 5), "最新损坏原件保留");
            await service.CloseAsync();
        }
    }

    private sealed class CountingSerializer : IReusableSaveSerializer
    {
        internal ISaveSerializer Inner;
        internal int Reads;

        public string TypeId<T>() where T : class => Inner.TypeId<T>();
        public byte[] Serialize<T>(T data) where T : class => Inner.Serialize(data);

        public T Deserialize<T>(byte[] bytes) where T : class
        {
            Reads++;
            return Inner.Deserialize<T>(bytes);
        }
    }

    private static async UniTask CheckSnapshotsAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        var counter = new CountingSerializer { Inner = codec };
        var service = new SaveService(storage, counter);
        var data = new VoyageData();
        foreach (var size in new[] { 128, 65536, 1048576 })
        {
            data.Cargo.Clear();
            data.Cargo.Add(new string('x', size));
            var synchronous = new System.Diagnostics.Stopwatch();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 5; i++)
            {
                data.Level++;
                synchronous.Start();
                var saving = service.SaveAsync("perf", data);
                synchronous.Stop();
                await saving;
            }
            Debug.Log($"SAVE_SAMPLE bytes={size} writes=5 ms={timer.ElapsedMilliseconds} callMs={synchronous.Elapsed.TotalMilliseconds:F2} parses={counter.Reads}");
        }
        Check(counter.Reads == 0, "连续提交复用已知快照校验结果");
        var path = storage.GetPath("perf");
        File.Copy(path + ".bak", path, true);
        await service.SaveAsync("perf", data);
        Check(counter.Reads == 1, "外部修改重新解析");
        var bytes = File.ReadAllBytes(path);
        bytes[20] ^= 1;
        File.WriteAllBytes(path, bytes);
        await service.SaveAsync("perf", data);
        Check(service.RecoveryCount == 1, "命中摘要也须校验原件");
        await service.CloseAsync();
    }

    // 失败直接返回调用方，修复存储后可显式重试。
    private static async UniTask CheckFailureAsync(FileSaveStorage storage, ISaveSerializer codec)
    {
        var service = new SaveService(storage, codec);
        var entry = new VoyageData { Level = 1 };
        var temp = storage.GetPath("retry") + ".tmp";
        Directory.CreateDirectory(temp);
        await ExpectAsync<UnauthorizedAccessException>(() => service.SaveAsync("retry", entry));
        Check(service.WriteCount == 0 && !service.Exists("retry"), "写入失败不报告成功");
        Directory.Delete(temp);
        await service.SaveAsync("retry", entry);
        Check((await service.LoadAsync<VoyageData>("retry")).Level == 1, "显式重试成功");
        await service.CloseAsync();
    }
}
