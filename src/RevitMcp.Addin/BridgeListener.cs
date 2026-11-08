using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed class BridgeListener : IDisposable
{
    private readonly RequestQueue queue;
    private readonly Action signal;
    private readonly RollingLog log;
    private readonly CancellationTokenSource shutdown = new CancellationTokenSource();
    private readonly HashSet<NamedPipeServerStream> connections = new HashSet<NamedPipeServerStream>();
    private readonly SemaphoreSlim clientSlots = new SemaphoreSlim(8);
    private readonly object gate = new object();
    private InstanceRecord? record;
    private string? recordPath;
    public string InstanceId { get; } = Guid.NewGuid().ToString("N");

    public BridgeListener(RequestQueue queue, Action signal, RollingLog log)
    { this.queue = queue; this.signal = signal; this.log = log; }

    public void Start(string version)
    {
        var process = Process.GetCurrentProcess();
        record = new InstanceRecord { InstanceId = InstanceId, PipeName = "revit-mcp-2021-" + InstanceId,
            ProcessId = process.Id, ProcessStartUtcTicks = process.StartTime.ToUniversalTime().Ticks, RevitVersion = version };
        Directory.CreateDirectory(RuntimePaths.InstancesDirectory);
        recordPath = Path.Combine(RuntimePaths.InstancesDirectory, InstanceId + ".json");
        File.WriteAllText(recordPath + ".tmp", WireJson.Serialize(record));
        File.Move(recordPath + ".tmp", recordPath);
        _ = Task.Run(AcceptAsync);
    }

    private NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        var user = WindowsIdentity.GetCurrent().User!;
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return new NamedPipeServerStream(record!.PipeName, PipeDirection.InOut, 8, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 65536, 65536, security);
    }

    private async Task AcceptAsync()
    {
        while (!shutdown.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            bool slotHeld = false;
            try
            {
                await clientSlots.WaitAsync(shutdown.Token).ConfigureAwait(false);
                slotHeld = true;
                pipe = CreatePipe();
                lock (gate)
                {
                    if (shutdown.IsCancellationRequested) throw new OperationCanceledException();
                    connections.Add(pipe);
                }
                await pipe.WaitForConnectionAsync(shutdown.Token).ConfigureAwait(false);
                _ = ServeAsync(pipe);
                slotHeld = false; // Serve owns the connection and its slot now.
                pipe = null;
            }
            catch (Exception ex)
            {
                if (pipe != null) { lock (gate) connections.Remove(pipe); pipe.Dispose(); }
                if (slotHeld) clientSlots.Release();
                if (shutdown.IsCancellationRequested) break;
                log.Write("accept failed: " + ex.Message);
                try { await Task.Delay(1000, shutdown.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                // A client cannot occupy a connection forever without sending a complete request.
                string? json;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromMinutes(2));
                    using (timeout.Token.Register(() => pipe.Dispose()))
                        json = await PipeFrames.ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
                }
                if (json == null) break;
                var request = WireJson.Deserialize<BridgeRequest>(json);
                BridgeResponse response;
                if (request.Operation == "get_operation_status") response = OperationStatus(request);
                else
                {
                    var result = queue.Enqueue(request);
                    if (!result.IsCompleted)
                    {
                        try { signal(); }
                        catch (Exception ex) { log.Write("signal deferred to Idling: " + ex.Message); }
                    }
                    response = await result.ConfigureAwait(false);
                }
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    string responseJson = WireJson.Serialize(response);
                    if (System.Text.Encoding.UTF8.GetByteCount(responseJson) > PipeFrames.MaxBytes)
                        responseJson = WireJson.Serialize(BridgeResponse.Error(request, "RESULT_TOO_LARGE", "El resultado supera 2 MiB. Reduce limit o la cantidad de parámetros."));
                    using (timeout.Token.Register(() => pipe.Dispose()))
                        await PipeFrames.WriteAsync(pipe, responseJson, timeout.Token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) { if (!shutdown.IsCancellationRequested) log.Write("connection closed: " + ex.Message); }
        finally
        {
            pipe.Dispose();
            lock (gate) connections.Remove(pipe);
            clientSlots.Release();
        }
    }

    private BridgeResponse OperationStatus(BridgeRequest request)
    {
        var prior = queue.FindOperation(request.OperationId);
        var payload = new Dictionary<string, object?> { ["operationId"] = request.OperationId,
            ["state"] = prior == null ? "not_found" : prior.IsCompleted ? "completed" : "pending_or_running" };
        if (prior?.IsCompleted == true)
        {
            var response = prior.GetAwaiter().GetResult();
            payload["response"] = new Dictionary<string, object?> { ["success"] = response.Success,
                ["errorCode"] = response.ErrorCode, ["errorMessage"] = response.ErrorMessage,
                ["result"] = Json.Parse(response.ResultJson) };
        }
        return new BridgeResponse { RequestId = request.RequestId, Success = true, ResultJson = Json.Stringify(payload) };
    }

    public void Dispose()
    {
        shutdown.Cancel();
        lock (gate) foreach (var pipe in connections) pipe.Dispose();
        try { if (recordPath != null && File.Exists(recordPath)) File.Delete(recordPath); }
        catch (IOException ex) { log.Write("registry cleanup: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { log.Write("registry cleanup: " + ex.Message); }
    }
}
