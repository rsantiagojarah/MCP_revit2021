using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace RevitMcp.Addin;

internal static class Json
{
    private static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = 1800000, RecursionLimit = 64 };
    public static string Stringify(object? value) => Serializer().Serialize(value);
    public static object? Parse(string json) => Serializer().DeserializeObject(json);
    public static Dictionary<string, object> Object(string json) => Parse(json) as Dictionary<string, object>
        ?? throw new ToolException("INVALID_ARGUMENT", "Se esperaba un objeto JSON.");
    public static string Text(this Dictionary<string, object> args, string key, string fallback = "") =>
        args.TryGetValue(key, out var value) && value is string text ? text : fallback;
    public static int Integer(this Dictionary<string, object> args, string key, int fallback = 0)
    {
        if (!args.TryGetValue(key, out var value)) return fallback;
        if (value is bool || value is string || value == null) throw new ToolException("INVALID_ARGUMENT", key + " debe ser entero.");
        decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        if (number != decimal.Truncate(number) || number < int.MinValue || number > int.MaxValue)
            throw new ToolException("INVALID_ARGUMENT", key + " debe ser entero de 32 bits.");
        return (int)number;
    }
    public static bool Boolean(this Dictionary<string, object> args, string key, bool fallback = false) =>
        args.TryGetValue(key, out var value) ? value is bool b ? b : throw new ToolException("INVALID_ARGUMENT", key + " debe ser booleano.") : fallback;
    public static object[] Array(this Dictionary<string, object> args, string key) =>
        args.TryGetValue(key, out var value) && value is object[] items ? items : throw new ToolException("INVALID_ARGUMENT", key + " debe ser una lista.");
    public static int Bounded(this Dictionary<string, object> args, string key, int fallback, int min, int max)
    {
        int value = args.Integer(key, fallback);
        if (value < min || value > max) throw new ToolException("INVALID_ARGUMENT", key + " fuera de rango.");
        return value;
    }
}

internal sealed class ToolException : Exception
{
    public ToolException(string code, string message) : base(message) { Code = code; }
    public string Code { get; }
}
