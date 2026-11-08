using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace RevitMcp.Server;

// Dependency-free local verification host. The production configuration uses the official SDK.
// Supported subset: MCP 2024-11-05, 2025-03-26, 2025-06-18; tools + ping + cancellation.
public sealed class LocalStdioHost
{
    private readonly ToolService service;
    private readonly SemaphoreSlim outputLock = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> requests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, Task> running = new();
    private bool initialized;
    private string protocolVersion = "2025-06-18";
    private long sequence;
    public LocalStdioHost(ToolService service) { this.service = service; }

    public async Task RunAsync(Stream input, Stream output, CancellationToken token = default)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var writer = new StreamWriter(output, new UTF8Encoding(false), 16384, leaveOpen: true);
        var reader = new BoundedLineReader(input);
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                string? line = await reader.ReadAsync(stopping.Token);
                if (line == null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonElement message;
                try { using var parsed = JsonDocument.Parse(line); message = parsed.RootElement.Clone(); }
                catch (JsonException) { await ErrorAsync(writer, null, -32700, "Parse error"); continue; }
                if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("jsonrpc", out var version) ||
                    version.ValueKind != JsonValueKind.String || version.GetString() != "2.0" ||
                    !message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
                { await ErrorAsync(writer, null, -32600, "Invalid Request"); continue; }
                string method = methodElement.GetString()!;
                bool hasId = message.TryGetProperty("id", out var id);
                if (!hasId)
                {
                    if (method == "notifications/cancelled" && message.TryGetProperty("params", out var notification) &&
                        notification.ValueKind == JsonValueKind.Object && notification.TryGetProperty("requestId", out var cancelled) &&
                        requests.TryGetValue(cancelled.GetRawText(), out var request))
                    {
                        try { request.Cancel(); }
                        catch (ObjectDisposedException) { } // Completion may win the cancellation race.
                    }
                    continue;
                }
                if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
                { await ErrorAsync(writer, null, -32600, "id must be a string or number"); continue; }
                object responseId = id.Clone();
                if (method == "initialize")
                {
                    if (initialized) { await ErrorAsync(writer, responseId, -32600, "Already initialized"); continue; }
                    if (!message.TryGetProperty("params", out var init) || init.ValueKind != JsonValueKind.Object ||
                        !init.TryGetProperty("protocolVersion", out var requested) || requested.ValueKind != JsonValueKind.String)
                    { await ErrorAsync(writer, responseId, -32602, "protocolVersion is required"); continue; }
                    string requestedVersion = requested.GetString()!;
                    protocolVersion = requestedVersion is "2024-11-05" or "2025-03-26" or "2025-06-18" ? requestedVersion : "2025-06-18";
                    initialized = true;
                    await ResultAsync(writer, responseId, new { protocolVersion, capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "revit-mcp-2021-local", version = "0.1.0" },
                        instructions = "Use list_revit_instances then list_documents. Preview writes first. Use explicit documentId and units. Never retry uncertain writes with a new operationId." });
                    continue;
                }
                if (method == "ping") { await ResultAsync(writer, responseId, new { }); continue; }
                if (!initialized) { await ErrorAsync(writer, responseId, -32002, "Server not initialized"); continue; }
                if (method == "tools/list")
                {
                    if (message.TryGetProperty("params", out var listParams) &&
                        (listParams.ValueKind != JsonValueKind.Object || listParams.TryGetProperty("cursor", out _)))
                    { await ErrorAsync(writer, responseId, -32602, "This catalog has no continuation cursor"); continue; }
                    await ResultAsync(writer, responseId, new { tools = ToolCatalog.Tools });
                    continue;
                }
                if (method != "tools/call") { await ErrorAsync(writer, responseId, -32601, "Method not found"); continue; }
                if (!message.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object ||
                    !parameters.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || ToolCatalog.Find(name.GetString()!) == null)
                { await ErrorAsync(writer, responseId, -32602, "Unknown tool or invalid params"); continue; }
                using var emptyArgs = JsonDocument.Parse("{}");
                var args = parameters.TryGetProperty("arguments", out var supplied) ? supplied.Clone() : emptyArgs.RootElement.Clone();
                if (requests.Count >= 32) { await ErrorAsync(writer, responseId, -32000, "Too many pending requests"); continue; }
                string key = id.GetRawText();
                var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                if (!requests.TryAdd(key, cancellation))
                { cancellation.Dispose(); await ErrorAsync(writer, responseId, -32600, "Duplicate pending request id"); continue; }
                long taskId = Interlocked.Increment(ref sequence);
                var task = ExecuteAsync(writer, responseId, key, name.GetString()!, args, cancellation);
                running[taskId] = task;
                _ = task.ContinueWith(_ => running.TryRemove(taskId, out var removed), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        finally
        {
            stopping.Cancel();
            await Task.WhenAll(running.Values);
            await writer.FlushAsync();
        }
    }

    private async Task ExecuteAsync(StreamWriter writer, object id, string key, string name, JsonElement arguments, CancellationTokenSource cancellation)
    {
        try
        {
            var reply = await service.InvokeAsync(name, arguments, cancellation.Token);
            object result = protocolVersion == "2025-06-18"
                ? new { content = new[] { new { type = "text", text = reply.Text } }, structuredContent = reply.Payload, isError = reply.IsError }
                : new { content = new[] { new { type = "text", text = reply.Text } }, isError = reply.IsError };
            await ResultAsync(writer, id, result);
        }
        finally { requests.TryRemove(key, out _); cancellation.Dispose(); }
    }

    private Task ResultAsync(StreamWriter writer, object id, object result) => WriteAsync(writer, new { jsonrpc = "2.0", id, result });
    private Task ErrorAsync(StreamWriter writer, object? id, int code, string message) => WriteAsync(writer, new { jsonrpc = "2.0", id, error = new { code, message } });
    private async Task WriteAsync(StreamWriter writer, object response)
    {
        string json = JsonSerializer.Serialize(response);
        await outputLock.WaitAsync();
        try { await writer.WriteLineAsync(json); await writer.FlushAsync(); }
        finally { outputLock.Release(); }
    }

    private sealed class BoundedLineReader
    {
        private readonly Stream stream;
        private readonly byte[] buffer = new byte[16384];
        private int offset, count;
        public BoundedLineReader(Stream stream) { this.stream = stream; }
        public async Task<string?> ReadAsync(CancellationToken token)
        {
            using var line = new MemoryStream();
            while (true)
            {
                if (offset == count)
                {
                    count = await stream.ReadAsync(buffer.AsMemory(), token);
                    offset = 0;
                    if (count == 0) return line.Length == 0 ? null : Decode(line);
                }
                int end = Array.IndexOf(buffer, (byte)'\n', offset, count - offset);
                int take = (end < 0 ? count : end) - offset;
                if (line.Length + take > PipeFramesLimit) throw new InvalidDataException("MCP message exceeds 2 MiB.");
                line.Write(buffer, offset, take);
                offset += take;
                if (end >= 0) { offset++; return Decode(line); }
            }
        }
        private const int PipeFramesLimit = 2 * 1024 * 1024;
        private static string Decode(MemoryStream stream) => new UTF8Encoding(false, true).GetString(stream.ToArray()).TrimEnd('\r');
    }
}
