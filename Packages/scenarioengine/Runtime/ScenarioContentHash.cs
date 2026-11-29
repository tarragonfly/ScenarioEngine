using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ScenarioEngine
{
    public static class ScenarioContentHash
    {
        private static readonly JsonSerializerSettings HashJsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new UnitySerializedFieldsResolver(),
            Converters = { new ObjectReferenceAsTypeAndNameConverter() },
            TypeNameHandling = TypeNameHandling.Auto,
            Formatting = Formatting.None,
        };

        public static string Calculate(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            using SHA256 sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(bytes);
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                builder.Append(hash[i].ToString("x2"));
            }

            return builder.ToString();
        }

        public static string CalculateForCommands(string scenarioId, IReadOnlyList<CommandBase> commands)
        {
            StringBuilder content = new StringBuilder(scenarioId);
            if (commands != null)
            {
                foreach (CommandBase command in commands)
                    content.Append('\n').Append(command?.GetType().FullName).Append(':').Append(ToHashJson(command));
            }

            return Calculate(content.ToString());
        }

        public static string CalculateForPreset(ScenarioBlackboardPreset preset)
        {
            return Calculate(preset == null ? string.Empty : ToHashJson(preset.Entries));
        }

        private static string ToHashJson(object value) => JsonConvert.SerializeObject(value, HashJsonSettings);

        private sealed class UnitySerializedFieldsResolver : DefaultContractResolver
        {
            public UnitySerializedFieldsResolver()
            {
                IgnoreSerializableAttribute = true;
                IgnoreSerializableInterface = true;
            }

            protected override List<MemberInfo> GetSerializableMembers(Type objectType)
            {
                Stack<Type> baseTypesFirst = new Stack<Type>();
                for (Type type = objectType; type != null && type != typeof(object); type = type.BaseType)
                    baseTypesFirst.Push(type);

                List<MemberInfo> members = new List<MemberInfo>();
                foreach (Type type in baseTypesFirst)
                {
                    FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                                        BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    Array.Sort(fields, static (left, right) => string.CompareOrdinal(left.Name, right.Name));
                    foreach (FieldInfo field in fields)
                    {
                        if (IsSerializedByUnity(field)) members.Add(field);
                    }
                }

                return members;
            }

            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
            {
                JsonProperty property = base.CreateProperty(member, memberSerialization);
                property.Readable = true;
                return property;
            }

            private static bool IsSerializedByUnity(FieldInfo field)
            {
                if (field.IsInitOnly || field.IsDefined(typeof(NonSerializedAttribute), false)) return false;
                if (field.IsDefined(typeof(SerializeReference), false)) return true;
                if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false)) return false;
                return IsSerializableFieldType(field.FieldType);
            }

            private static bool IsSerializableFieldType(Type type)
            {
                if (type.IsArray) return type.GetArrayRank() == 1 && IsSerializableElementType(type.GetElementType());
                if (IsList(type)) return IsSerializableElementType(type.GetGenericArguments()[0]);
                return IsSerializableElementType(type);
            }

            private static bool IsSerializableElementType(Type type)
            {
                if (type.IsPrimitive || type.IsEnum || type == typeof(string)) return true;
                if (typeof(Object).IsAssignableFrom(type)) return true;
                if (type.IsArray || IsList(type) || type.IsAbstract || typeof(Delegate).IsAssignableFrom(type)) return false;
                string typeNamespace = type.Namespace ?? string.Empty;
                if (typeNamespace == "System" || typeNamespace.StartsWith("System.", StringComparison.Ordinal)) return false;
                if (type.IsValueType && typeNamespace.StartsWith("UnityEngine", StringComparison.Ordinal)) return true;
                return type.IsDefined(typeof(SerializableAttribute), false);
            }

            private static bool IsList(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);
        }

        private sealed class ObjectReferenceAsTypeAndNameConverter : JsonConverter<Object>
        {
            public override bool CanRead => false;

            public override void WriteJson(JsonWriter writer, Object value, JsonSerializer serializer)
            {
                if (value == null)
                {
                    writer.WriteNull();
                    return;
                }

                writer.WriteStartObject();
                writer.WritePropertyName("type");
                writer.WriteValue(value.GetType().FullName);
                writer.WritePropertyName("name");
                writer.WriteValue(value.name);
                writer.WriteEndObject();
            }

            public override Object ReadJson(JsonReader reader, Type objectType, Object existingValue,
                bool hasExistingValue, JsonSerializer serializer)
            {
                throw new NotSupportedException("Content hash JSON is never read back.");
            }
        }
    }
}
