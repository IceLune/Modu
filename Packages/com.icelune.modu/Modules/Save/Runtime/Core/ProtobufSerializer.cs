using System;
using System.Collections.Generic;
using System.IO;
using Google.Protobuf;

namespace Modu.Save.Protobuf
{
    /// <summary>使用生成的解析器直接处理 Protobuf 二进制数据。</summary>
    public sealed class ProtobufSerializer : IReusableSaveSerializer
    {
        private readonly Dictionary<Type, MessageParser> _parsers = new();
        private readonly Dictionary<Type, string> _names = new();

        /// <summary>注册生成的消息类型。显式引用解析器，避免运行时反射查找。</summary>
        public ProtobufSerializer Register<T>(MessageParser<T> parser) where T : class, IMessage<T>, new()
        {
            if (parser == null)
                throw new ArgumentNullException(nameof(parser));
            _parsers.Add(typeof(T), parser);
            _names.Add(typeof(T), "protobuf/" + new T().Descriptor.FullName);
            return this;
        }

        /// <inheritdoc/>
        public string TypeId<T>() where T : class
        {
            if (_names.TryGetValue(typeof(T), out var name))
                return name;

            // 生成的消息自带描述和解析器，每种类型只需初始化一次。
            if (!typeof(IMessage).IsAssignableFrom(typeof(T)) || Activator.CreateInstance<T>() is not IMessage message)
                throw new InvalidOperationException($"需要 Protobuf 消息类型：{typeof(T).FullName}");
            var descriptor = message.Descriptor;
            var parser = descriptor.Parser ?? throw new InvalidOperationException($"缺少解析器：{descriptor.FullName}");
            name = "protobuf/" + descriptor.FullName;
            _parsers.Add(typeof(T), parser);
            _names.Add(typeof(T), name);
            return name;
        }

        /// <inheritdoc/>
        public byte[] Serialize<T>(T data) where T : class
        {
            TypeId<T>();
            return ((IMessage)data).ToByteArray();
        }

        /// <inheritdoc/>
        public T Deserialize<T>(byte[] bytes) where T : class
        {
            TypeId<T>();
            try
            {
                return (T)_parsers[typeof(T)].ParseFrom(bytes);
            }
            catch (InvalidProtocolBufferException error)
            {
                throw new InvalidDataException("Protobuf 数据无法解析。", error);
            }
        }
    }
}
