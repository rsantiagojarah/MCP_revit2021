using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using RevitMcp.Contracts;

namespace RevitMcp.Server;

public sealed class BridgeClient : IDisposable
{
    private readonly ConcurrentDictionary<string, Connection> connections = new(StringComparer.Ordinal);

    public IReadOnlyList<InstanceRecord> Discover()
    {
        var instances = new List<InstanceRecord>();
        if (!Directory.Exists(RuntimePaths.InstancesDirectory)) return instances;
        foreach (string path in Directory.EnumerateFiles(RuntimePaths.InstancesDirectory, "*.json").Take(128))
        {
            try
            {
                if (new FileInfo(path).Length > 4096) continue;
                var record = WireJson.Deserialize<InstanceRecord>(File.ReadAllText(path));
                if (!Guid.TryParseExact(record.InstanceId, "N", out _) || record.PipeName != "revit-mcp-2021-" + record.InstanceId || record.ProtocolVersion != 1) continue;
                using var process = Process.GetProcessById(record.ProcessId);
                if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != record.ProcessStartUtcTicks) continue;
                instances.Add(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.Serialization.SerializationException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        return instances.OrderBy(i => i.ProcessId).ToList();
    }

    public async Task<BridgeResponse> CallAsync(string instanceId, BridgeRequest request, bool isWrite, CancellationToken token)
    {
        var instance = Discover().FirstOrDefault(i => i.InstanceId == instanceId)
            ?? throw new BridgeException("INSTANCE_NOT_FOUND", "No se encontró esa instancia activa. Ejecuta list_revit_instances.");
        if (request.Operation == "get_operation_status")
        {
            // Status must not wait behind the long operation whose state it is querying.
            using var control = new Connection(instance.PipeName);
            return await control.CallAsync(request, false, token);
        }
        var connection = connections.GetOrAdd(instanceId, _ => new Connection(instance.PipeName));
        return await connection.CallAsync(request, isWrite, token);
    }

    public void Dispose() { foreach (var connection in connections.Values) connection.Dispose(); }

    private sealed class Connection : IDisposable
    {
        private readonly string pipeName;
        private readonly SemaphoreSlim mutex = new(1, 1);
        private NamedPipeClientStream? pipe;
        public Connection(string pipeName) { this.pipeName = pipeName; }

        public async Task<BridgeResponse> CallAsync(BridgeRequest request, bool isWrite, CancellationToken token)
        {
            // A timeout includes waiting for the persistent connection, not only network I/O.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            bool slow = request.Operation.StartsWith("export_", StringComparison.Ordinal) ||
                request.Operation is "save_document" or "synchronize_with_central" or "new_project" or "open_document" or "load_family" or "new_family_document";
            timeout.CancelAfter(TimeSpan.FromSeconds(slow ? 125 : 35));
            bool locked = false;
            bool sent = false;
            try
            {
                await mutex.WaitAsync(timeout.Token);
                locked = true;
                if (pipe == null || !pipe.IsConnected)
                {
                    pipe?.Dispose();
                    pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    using var connect = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                    connect.CancelAfter(TimeSpan.FromSeconds(3));
                    await pipe.ConnectAsync(connect.Token);
                }
                timeout.Token.ThrowIfCancellationRequested();
                // Set the deadline after acquiring the connection, so queued calls get their full Revit window.
                request.DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(slow ? 110 : 25).Ticks;
                string wire = WireJson.Serialize(request);
                if (System.Text.Encoding.UTF8.GetByteCount(wire) > PipeFrames.MaxBytes)
                    throw new BridgeException("REQUEST_TOO_LARGE", "El lote supera el límite de 2 MiB del puente. Divide la solicitud.");
                sent = true;
                await PipeFrames.WriteAsync(pipe, wire, timeout.Token);
                string json = await PipeFrames.ReadAsync(pipe, timeout.Token) ?? throw new EndOfStreamException("El complemento cerró la conexión.");
                var response = WireJson.Deserialize<BridgeResponse>(json);
                if (response.RequestId != request.RequestId) throw new InvalidDataException("La respuesta no corresponde a esta solicitud.");
                return response;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.DecoderFallbackException or OperationCanceledException or UnauthorizedAccessException or System.Runtime.Serialization.SerializationException)
            {
                if (locked) { pipe?.Dispose(); pipe = null; }
                if (isWrite && sent) throw new BridgeException("OUTCOME_UNKNOWN", "No se recibió el resultado. Consulta get_operation_status con el mismo instanceId y operationId antes de reintentar.");
                throw new BridgeException(ex is OperationCanceledException ? "REQUEST_TIMEOUT_OR_CANCELLED" : "BRIDGE_DISCONNECTED", "No se completó la comunicación con Revit: " + ex.Message);
            }
            finally { if (locked) mutex.Release(); }
        }

        public void Dispose() => pipe?.Dispose();
    }
}

public sealed class BridgeException : Exception
{
    public BridgeException(string code, string message) : base(message) { Code = code; }
    public string Code { get; }
}
