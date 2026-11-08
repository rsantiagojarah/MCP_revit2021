using System.Diagnostics;
using System.Text.Json;
using RevitMcp.Contracts;

namespace RevitMcp.Server;

public sealed class ToolReply
{
    public bool IsError { get; init; }
    public required JsonElement Payload { get; init; }
    public string Text => Payload.GetRawText();
    public static ToolReply Error(string code, string message, string? operationId = null) => new() {
        IsError = true, Payload = JsonSerializer.SerializeToElement(new { error = new { code, message, operationId } }) };
}

public sealed class ToolService : IDisposable
{
    private readonly BridgeClient bridge = new();
    private readonly SemaphoreSlim calls = new(16, 16);
    private readonly SemaphoreSlim controlCalls = new(4, 4);
    private readonly RollingLog log = new(Path.Combine(RuntimePaths.StateDirectory, "logs", "server-" + Environment.ProcessId + ".log"));
    public IReadOnlyList<InstanceRecord> Discover() => bridge.Discover();

    public async Task<ToolReply> InvokeAsync(string name, JsonElement arguments, CancellationToken token = default)
    {
        var elapsed = Stopwatch.StartNew();
        bool locked = false;
        string operationId = "";
        var gate = name is "get_operation_status" or "list_revit_instances" ? controlCalls : calls;
        try
        {
            var tool = ToolCatalog.Find(name) ?? throw new ArgumentException("Herramienta desconocida: " + name);
            InputValidator.Validate(arguments, tool.GetProperty("inputSchema"));
            await gate.WaitAsync(token);
            locked = true;
            if (name == "list_revit_instances")
                return Success(new { instances = Discover().Select(i => new { instanceId = i.InstanceId, processId = i.ProcessId, revitVersion = i.RevitVersion }) }, elapsed);
            string instanceId = arguments.GetProperty("instanceId").GetString()!;
            string documentId = arguments.TryGetProperty("documentId", out var doc) ? doc.GetString()! : "";
            operationId = arguments.TryGetProperty("operationId", out var op) ? op.GetString()! : "";
            if (operationId.Length != 0 && !Guid.TryParse(operationId, out _)) throw new ArgumentException("operationId debe ser un GUID.");
            if (operationId.Length != 0) operationId = Guid.Parse(operationId).ToString("D");
            bool isWrite = !tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()
                && arguments.TryGetProperty("dryRun", out var dryRun) && dryRun.ValueKind == JsonValueKind.False;
            bool requiresDocument = tool.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Any(p => p.GetString() == "documentId");
            if (isWrite && (operationId.Length == 0 || (requiresDocument && !arguments.TryGetProperty("expectedRevision", out _))))
                throw new ArgumentException("dryRun=false requiere operationId y expectedRevision de una previsualización reciente.");
            if (name == "get_element_parameters" && arguments.GetProperty("elementIds").GetArrayLength() * arguments.GetProperty("parameters").GetArrayLength() > 2000)
                throw new ArgumentException("Máximo 2000 valores por consulta.");
            var request = new BridgeRequest { Operation = name, DocumentId = documentId,
                OperationId = isWrite || name == "get_operation_status" ? operationId : "", ArgumentsJson = CanonicalArguments(arguments) };
            var response = await bridge.CallAsync(instanceId, request, isWrite, token);
            log.Write($"request={request.RequestId} operation={name} success={response.Success} code={response.ErrorCode} queueMs={response.QueueMs:F1} apiMs={response.ExecutionMs:F1} totalMs={elapsed.Elapsed.TotalMilliseconds:F1}");
            if (!response.Success) return ToolReply.Error(response.ErrorCode, response.ErrorMessage, operationId);
            using var result = JsonDocument.Parse(response.ResultJson);
            return new ToolReply { Payload = JsonSerializer.SerializeToElement(new { data = result.RootElement,
                metrics = new { queueMs = Math.Round(response.QueueMs, 2), apiMs = Math.Round(response.ExecutionMs, 2), totalMs = Math.Round(elapsed.Elapsed.TotalMilliseconds, 2) } }) };
        }
        catch (BridgeException ex) { return ToolReply.Error(ex.Code, ex.Message, operationId); }
        catch (ArgumentException ex) { return ToolReply.Error("INVALID_ARGUMENT", ex.Message, operationId); }
        catch (OperationCanceledException) { return ToolReply.Error("REQUEST_CANCELLED", "La solicitud fue cancelada antes de enviarse.", operationId); }
        catch (Exception ex)
        {
            log.Write("tool failed operation=" + name + " error=" + ex.GetType().Name + " " + ex.Message);
            return ToolReply.Error("SERVER_ERROR", ex.Message, operationId);
        }
        finally { if (locked) gate.Release(); }
    }

    private static ToolReply Success(object data, Stopwatch elapsed) => new() {
        Payload = JsonSerializer.SerializeToElement(new { data, metrics = new { totalMs = Math.Round(elapsed.Elapsed.TotalMilliseconds, 2) } }) };

    private static string CanonicalArguments(JsonElement args)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) WriteSorted(writer, args, true);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteSorted(Utf8JsonWriter writer, JsonElement value, bool root = false)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (root && property.Name is "instanceId" or "documentId" or "operationId") continue;
                writer.WritePropertyName(property.Name);
                WriteSorted(writer, property.Value);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in value.EnumerateArray()) WriteSorted(writer, item);
            writer.WriteEndArray();
        }
        else value.WriteTo(writer);
    }

    public void Dispose() => bridge.Dispose();
}
