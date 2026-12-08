using System;
using System.Reflection;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    internal static class FieldOwner
    {
        private const BindingFlags DeclaredMembers = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private const string ListItemPathStart = ".Array.data[";

        public static string PathOf(SerializedProperty field) => PathOf(field.propertyPath);

        public static bool TryReadMemberOfNearestOwner(SerializedObject serializedObject, string ownerPath, string member,
            out object value)
        {
            string path = ownerPath;
            while (!TryReadMember(serializedObject, path, member, out value, out _))
            {
                if (path.Length == 0) return false;
                path = PathOf(path);
            }

            return true;
        }

        private static string PathOf(string propertyPath)
        {
            string path = propertyPath;
            int listItemStart = path.LastIndexOf(ListItemPathStart, StringComparison.Ordinal);
            while (listItemStart >= 0 && path.EndsWith("]", StringComparison.Ordinal))
            {
                path = path.Substring(0, listItemStart);
                listItemStart = path.LastIndexOf(ListItemPathStart, StringComparison.Ordinal);
            }

            int lastDot = path.LastIndexOf('.');
            return lastDot < 0 ? string.Empty : path.Substring(0, lastDot);
        }

        public static bool TryReadMember(SerializedObject serializedObject, string ownerPath, string member,
            out object value, out string problem)
        {
            value = null;
            problem = null;
            try
            {
                object owner = Find(serializedObject, ownerPath);
                if (owner == null) return false;
                for (Type type = owner.GetType(); type != null; type = type.BaseType)
                {
                    if (TryReadDeclaredMember(type, owner, member, out value)) return true;
                }

                problem = $"'{member}' is not a field, property or parameterless method of {owner.GetType().Name}.";
                return false;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Exception cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
                problem = $"'{member}' could not be read: {cause.Message}";
                return false;
            }
        }

        private static object Find(SerializedObject serializedObject, string ownerPath)
        {
            if (ownerPath.Length == 0) return serializedObject.targetObject;
            SerializedProperty owner = serializedObject.FindProperty(ownerPath);
            return owner?.boxedValue;
        }

        private static bool TryReadDeclaredMember(Type type, object owner, string member, out object value)
        {
            FieldInfo field = type.GetField(member, DeclaredMembers);
            if (field != null)
            {
                value = field.GetValue(field.IsStatic ? null : owner);
                return true;
            }

            PropertyInfo property = type.GetProperty(member, DeclaredMembers);
            if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
            {
                value = property.GetValue(property.GetMethod.IsStatic ? null : owner);
                return true;
            }

            MethodInfo method = type.GetMethod(member, DeclaredMembers, null, Type.EmptyTypes, null);
            if (method != null)
            {
                value = method.Invoke(method.IsStatic ? null : owner, null);
                return true;
            }

            value = null;
            return false;
        }
    }
}