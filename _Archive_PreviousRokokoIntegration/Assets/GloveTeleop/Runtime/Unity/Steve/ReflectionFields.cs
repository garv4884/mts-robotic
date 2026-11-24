using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // steve and rosSharp live in Assembly-CSharp, which a package assembly cannot reference, so their
    // components are found by type name. it also keeps this compiling when steve is not imported.
    public static class ReflectionFields
    {
        static readonly Dictionary<string, FieldInfo> cache = new Dictionary<string, FieldInfo>();

        public static FieldInfo Find(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            string key = type.AssemblyQualifiedName + "|" + name;
            FieldInfo f;
            if (cache.TryGetValue(key, out f)) return f;
            for (Type t = type; t != null && f == null; t = t.BaseType)
            {
                f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            cache[key] = f;
            return f;
        }

        public static bool TryGetFloat(object target, string name, out float value)
        {
            value = 0;
            if (target == null) return false;
            FieldInfo f = Find(target.GetType(), name);
            if (f == null || f.FieldType != typeof(float)) return false;
            value = (float)f.GetValue(target);
            return true;
        }

        public static bool TryGetBool(object target, string name, out bool value)
        {
            value = false;
            if (target == null) return false;
            FieldInfo f = Find(target.GetType(), name);
            if (f == null || f.FieldType != typeof(bool)) return false;
            value = (bool)f.GetValue(target);
            return true;
        }

        public static Component FindComponent(GameObject go, string typeName)
        {
            if (go == null) return null;
            foreach (Component c in go.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == typeName) return c;
            }
            return null;
        }

        public static Component FindComponentInChildren(Transform root, string typeName)
        {
            if (root == null) return null;
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
            {
                if (c != null && c.GetType().Name == typeName) return c;
            }
            return null;
        }
    }
}
