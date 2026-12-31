using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using UnityEditor;
using UnityEngine;

namespace Modu.Save.Protobuf.Editor
{
    // 仅编辑生成消息中的已知字段。直接在原消息上修改，保留未知字段。
    [InitializeOnLoad]
    internal sealed class ProtobufDocumentEditor : ISaveDocumentEditor
    {
        private static readonly Dictionary<string, MessageDescriptor> _types = new();
        private readonly IMessage _message;

        static ProtobufDocumentEditor() =>
            SaveEditorFormats.Register("protobuf", (name, bytes) => new ProtobufDocumentEditor(name, bytes));

        private ProtobufDocumentEditor(string name, byte[] bytes)
        {
            if (_types.Count == 0)
            {
                foreach (var type in TypeCache.GetTypesDerivedFrom<IMessage>())
                {
                    if (type.IsAbstract || type.ContainsGenericParameters)
                        continue;
                    var property = type.GetProperty("Descriptor", BindingFlags.Public | BindingFlags.Static);
                    if (property?.PropertyType != typeof(MessageDescriptor))
                        continue;
                    if (property.GetValue(null) is MessageDescriptor descriptor && descriptor.Parser != null)
                        _types[descriptor.FullName] = descriptor;
                }
            }
            if (!_types.TryGetValue(name, out var schema))
                throw new NotSupportedException($"未找到消息 {name}，请导入配套的生成代码。");
            _message = schema.Parser.ParseFrom(bytes);
        }

        /// <inheritdoc/>
        public byte[] Serialize() => _message.ToByteArray();

        /// <inheritdoc/>
        public void Draw() => DrawMessage(_message, 0);

        // 递归显示常规消息；限制深度避免复杂协议撑满窗口。
        private static void DrawMessage(IMessage message, int depth)
        {
            if (depth >= 8)
            {
                EditorGUILayout.LabelField("层级过深，保留原值。");
                return;
            }
            foreach (var field in message.Descriptor.Fields.InFieldNumberOrder())
            {
                var value = field.Accessor.GetValue(message);
                var label = $"{field.Name}   ·   #{field.FieldNumber}";
                if (field.IsMap || field.ContainingOneof != null)
                {
                    EditorGUILayout.LabelField(label, "映射或联合字段，只读");
                    continue;
                }
                if (field.IsRepeated)
                {
                    DrawList(field, (IList)value, label, depth);
                    continue;
                }
                var updated = DrawValue(field, value, label, depth);
                if (!Equals(value, updated))
                    field.Accessor.SetValue(message, updated);
            }
        }

        // 只在遍历结束后改变列表长度。
        private static void DrawList(FieldDescriptor field, IList list, string label, int depth)
        {
            var remove = -1;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"{label}    共 {list.Count} 项", EditorStyles.boldLabel);
                for (var i = 0; i < list.Count; i++)
                {
                    using var row = new EditorGUILayout.HorizontalScope();
                    using (new EditorGUILayout.VerticalScope())
                    {
                        var value = list[i];
                        var updated = DrawValue(field, value, $"[{i}]", depth);
                        if (!Equals(value, updated))
                            list[i] = updated;
                    }
                    if (GUILayout.Button("移除", GUILayout.Width(50)))
                        remove = i;
                }
                if (GUILayout.Button("添加元素"))
                {
                    var element = list.GetType().GetGenericArguments()[0];
                    var value = element == typeof(string) ? (object)string.Empty :
                        element == typeof(ByteString) ? ByteString.Empty : Activator.CreateInstance(element);
                    list.Add(value);
                    GUI.changed = true;
                }
            }
            if (remove < 0)
                return;
            list.RemoveAt(remove);
            GUI.changed = true;
        }

        // 延迟提交数字文本，避免大整数在浮点转换中损失精度。
        private static object DrawValue(FieldDescriptor field, object value, string label, int depth)
        {
            if (value is IMessage nested)
            {
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                DrawMessage(nested, depth + 1);
                return value;
            }
            if (value == null)
            {
                if (field.FieldType == FieldType.Message && GUILayout.Button("创建 " + label))
                {
                    GUI.changed = true;
                    return field.MessageType.Parser.ParseFrom(Array.Empty<byte>());
                }
                return null;
            }
            switch (value)
            {
                case bool flag: return EditorGUILayout.Toggle(label, flag);
                case string text: return EditorGUILayout.TextField(label, text);
                case int number: return EditorGUILayout.IntField(label, number);
                case long number: return EditorGUILayout.LongField(label, number);
                case float number: return EditorGUILayout.FloatField(label, number);
                case double number: return EditorGUILayout.DoubleField(label, number);
                case Enum option: return EditorGUILayout.EnumPopup(label, option);
                case uint number:
                    var unsigned = EditorGUILayout.DelayedTextField(label, number.ToString(CultureInfo.InvariantCulture));
                    return uint.TryParse(unsigned, out var result) ? result : number;
                case ulong number:
                    var large = EditorGUILayout.DelayedTextField(label, number.ToString(CultureInfo.InvariantCulture));
                    return ulong.TryParse(large, out var parsed) ? parsed : number;
                case ByteString bytes:
                    EditorGUILayout.LabelField(label, $"{bytes.Length} 字节，只读");
                    return bytes;
                default:
                    EditorGUILayout.LabelField(label, "只读");
                    return value;
            }
        }
    }
}
