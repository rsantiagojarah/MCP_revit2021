using System.Text.Json;
using System.Text.RegularExpressions;

namespace RevitMcp.Server;

// Implements exactly the JSON Schema keywords used by ToolCatalog. No arbitrary schemas are accepted.
public static class InputValidator
{
    public static void Validate(JsonElement value, JsonElement schema, string path = "arguments")
    {
        if (schema.TryGetProperty("anyOf", out var variants))
        {
            foreach (var variant in variants.EnumerateArray())
            {
                try { Validate(value, variant, path); return; }
                catch (ArgumentException) { }
            }
            throw new ArgumentException(path + ": tipo o valor no permitido.");
        }
        string type = schema.GetProperty("type").GetString()!;
        bool valid = type switch {
            "object" => value.ValueKind == JsonValueKind.Object, "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String, "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) && double.IsFinite(n),
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null, _ => false };
        if (!valid) throw new ArgumentException(path + ": se esperaba " + type + ".");
        if (type == "object")
        {
            var properties = schema.GetProperty("properties");
            foreach (var required in schema.GetProperty("required").EnumerateArray())
                if (!value.TryGetProperty(required.GetString()!, out _)) throw new ArgumentException(path + ": falta " + required.GetString());
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!keys.Add(property.Name)) throw new ArgumentException(path + ": propiedad duplicada " + property.Name);
                if (!properties.TryGetProperty(property.Name, out var child)) throw new ArgumentException(path + ": propiedad desconocida " + property.Name);
                Validate(property.Value, child, path + "." + property.Name);
            }
        }
        else if (type == "array")
        {
            Bounds(value.GetArrayLength(), schema, "minItems", "maxItems", path);
            int index = 0;
            foreach (var item in value.EnumerateArray()) Validate(item, schema.GetProperty("items"), path + "[" + index++ + "]");
        }
        else if (type == "string")
        {
            string text = value.GetString()!;
            Bounds(text.Length, schema, "minLength", "maxLength", path);
            if (schema.TryGetProperty("pattern", out var pattern) && !Regex.IsMatch(text, pattern.GetString()!, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                throw new ArgumentException(path + ": formato no válido.");
        }
        else if (type == "integer") Bounds(value.GetInt32(), schema, "minimum", "maximum", path);
        else if (type == "number")
        {
            double number = value.GetDouble();
            if ((schema.TryGetProperty("minimum", out var min) && number < min.GetDouble()) ||
                (schema.TryGetProperty("maximum", out var max) && number > max.GetDouble()))
                throw new ArgumentException(path + ": fuera del rango permitido.");
        }
    }

    private static void Bounds(int value, JsonElement schema, string minKey, string maxKey, string path)
    {
        if ((schema.TryGetProperty(minKey, out var min) && value < min.GetInt32()) ||
            (schema.TryGetProperty(maxKey, out var max) && value > max.GetInt32()))
            throw new ArgumentException(path + ": fuera del rango permitido.");
    }
}
