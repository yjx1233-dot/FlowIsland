using System;
using System.Collections.Generic;
using Windows.Data.Json;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Island
{
    // Keep the CLI adapters independent of ASP.NET's serializer and configuration
    // stack. Neither raw CLI output nor parser exception text goes to a log.
    internal static class QuotaJson
    {
        internal static Json Parse(string text)
        {
            JsonObject root;
            if (String.IsNullOrWhiteSpace(text) || text.Length > 2097152 ||
                !JsonObject.TryParse(text, out root)) return null;
            return ObjectFields(root, 0);
        }

        static Json ObjectFields(JsonObject obj, int depth)
        {
            var result = new Json(StringComparer.Ordinal);
            foreach (var pair in obj)
                result[pair.Key] = Value(pair.Value, depth + 1);
            return result;
        }

        static object Value(IJsonValue value, int depth)
        {
            if (depth > 32) throw new InvalidOperationException("Quota JSON nesting limit");
            switch (value.ValueType)
            {
                case JsonValueType.Object: return ObjectFields(value.GetObject(), depth);
                case JsonValueType.Array:
                    var array = new List<object>();
                    foreach (var item in value.GetArray()) array.Add(Value(item, depth + 1));
                    return array;
                case JsonValueType.String: return value.GetString();
                case JsonValueType.Number: return value.GetNumber();
                case JsonValueType.Boolean: return value.GetBoolean();
                default: return null;
            }
        }

        internal static object Field(Json data, string name)
        {
            object value;
            return data != null && data.TryGetValue(name, out value) ? value : null;
        }

        internal static IEnumerable<Json> Objects(Json data, string name)
        {
            var list = Field(data, name) as List<object>;
            if (list == null) yield break;
            foreach (var entry in list)
                if (entry is Json) yield return (Json)entry;
        }
    }
}
