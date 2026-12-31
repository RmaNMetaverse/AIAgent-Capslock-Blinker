#if PORTABLE
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AIAgentCapslockBlinker
{
    internal sealed class JavaScriptSerializer
    {
        internal int MaxJsonLength { get; set; } = 2 * 1024 * 1024;

        internal string Serialize(object value) => JsonSerializer.Serialize(value);
        internal T Deserialize<T>(string value) where T : class => DeserializeObject(value) as T;

        internal object DeserializeObject(string value)
        {
            if (value.Length > MaxJsonLength) throw new ArgumentException("JSON is too large.");
            try
            {
                using var document = JsonDocument.Parse(value);
                return Read(document.RootElement);
            }
            catch (JsonException exception)
            {
                throw new ArgumentException("Invalid JSON.", exception);
            }
        }

        private static object Read(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var properties = new Dictionary<string, object>();
                    foreach (var property in element.EnumerateObject())
                        properties[property.Name] = Read(property.Value);
                    return properties;
                case JsonValueKind.Array:
                    var entries = new List<object>();
                    foreach (var entry in element.EnumerateArray()) entries.Add(Read(entry));
                    return entries;
                case JsonValueKind.String: return element.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Null: return null;
                case JsonValueKind.Number when element.TryGetInt32(out int number): return number;
                default: return element.Clone();
            }
        }
    }
}
#endif
