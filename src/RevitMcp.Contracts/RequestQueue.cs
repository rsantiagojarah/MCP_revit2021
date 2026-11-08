using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RevitMcp.Contracts;

// No Autodesk objects cross this boundary. Enqueue runs on pipe threads; Drain on the Revit thread.
public sealed class RequestQueue : IDisposable
{
    private readonly object gate = new object();
    private readonly Queue<Work> pending = new Queue<Work>();
    private readonly Dictionary<string, Work> writes = new Dictionary<string, Work>(StringComparer.Ordinal);
    private readonly int capacity;
    private readonly int historyLimit;
    private bool disposed;

    public RequestQueue(int capacity = 64, int historyLimit = 1024)
    {
        this.capacity = capacity;
        this.historyLimit = historyLimit;
    }

    public Task<BridgeResponse> Enqueue(BridgeRequest request)
    {
        lock (gate)
        {
            if (disposed) return Task.FromResult(BridgeResponse.Error(request, "SHUTTING_DOWN", "Revit bridge is stopping."));
            if (request.ProtocolVersion != 1) return Task.FromResult(BridgeResponse.Error(request, "PROTOCOL_MISMATCH", "Bridge protocol must be 1."));
            if (request.DeadlineUtcTicks <= DateTime.UtcNow.Ticks || request.DeadlineUtcTicks > DateTime.UtcNow.AddMinutes(2).Ticks)
                return Task.FromResult(BridgeResponse.Error(request, "DEADLINE_EXCEEDED", "Invalid or expired request deadline."));
            if (Guid.TryParse(request.OperationId, out var operationGuid)) request.OperationId = operationGuid.ToString("D");
            string fingerprint = Fingerprint(request);
            if (!string.IsNullOrEmpty(request.OperationId) && writes.TryGetValue(request.OperationId, out var prior))
            {
                if (prior.Fingerprint != fingerprint)
                    return Task.FromResult(BridgeResponse.Error(request, "OPERATION_ID_CONFLICT", "operationId already belongs to a different request."));
                return RebindAsync(prior.Completion.Task, request.RequestId);
            }
            if (pending.Count >= capacity) return Task.FromResult(BridgeResponse.Error(request, "QUEUE_FULL", "Revit request queue is full."));
            if (!string.IsNullOrEmpty(request.OperationId) && writes.Count >= historyLimit)
                return Task.FromResult(BridgeResponse.Error(request, "OPERATION_HISTORY_FULL", "Write history is full for this Revit session. No operation was executed."));
            var work = new Work(request, fingerprint);
            pending.Enqueue(work);
            if (!string.IsNullOrEmpty(request.OperationId)) writes.Add(request.OperationId, work);
            work.Expiry = new Timer(_ => Expire(work), null, TimeSpan.FromTicks(Math.Max(1, request.DeadlineUtcTicks - DateTime.UtcNow.Ticks)), Timeout.InfiniteTimeSpan);
            return work.Completion.Task;
        }
    }

    private void Expire(Work work)
    {
        lock (gate)
        {
            if (work.State != 0) return; // Running writes must finish or roll back; never report them as cancelled.
            work.State = 2;
            work.Completion.TrySetResult(BridgeResponse.Error(work.Request, "DEADLINE_EXCEEDED", "Request expired while waiting for Revit; it was not executed."));
            work.Request.ArgumentsJson = "{}";
            work.Expiry?.Dispose();
        }
    }

    public bool HasPending { get { lock (gate) return pending.Count > 0; } }

    public int Drain(Func<BridgeRequest, BridgeResponse> execute, int maxItems = 4, int budgetMs = 40)
    {
        var budget = Stopwatch.StartNew();
        int count = 0;
        while (count < maxItems && budget.ElapsedMilliseconds < budgetMs)
        {
            Work work;
            lock (gate)
            {
                if (pending.Count == 0 || disposed) break;
                work = pending.Dequeue();
                if (work.State != 0) continue;
                if (work.Request.DeadlineUtcTicks <= DateTime.UtcNow.Ticks)
                {
                    Expire(work);
                    continue;
                }
                work.State = 1;
                work.Expiry?.Dispose();
            }
            double wait = work.Age.Elapsed.TotalMilliseconds;
            var execution = Stopwatch.StartNew();
            BridgeResponse response;
            try { response = execute(work.Request); }
            catch (Exception ex) { response = BridgeResponse.Error(work.Request, "EXECUTION_FAILED", ex.Message); }
            response.RequestId = work.Request.RequestId;
            response.QueueMs = wait;
            response.ExecutionMs = execution.Elapsed.TotalMilliseconds;
            lock (gate)
            {
                work.State = 2;
                work.Request.ArgumentsJson = "{}"; // Retain the hash and result, not potentially large completed payloads.
                work.Completion.TrySetResult(response);
            }
            count++;
        }
        return count;
    }

    public Task<BridgeResponse>? FindOperation(string operationId)
    {
        if (Guid.TryParse(operationId, out var operationGuid)) operationId = operationGuid.ToString("D");
        lock (gate) return writes.TryGetValue(operationId, out var work) ? work.Completion.Task : null;
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            while (pending.Count > 0)
            {
                var work = pending.Dequeue();
                work.Expiry?.Dispose();
                if (work.State != 0) continue;
                work.State = 2;
                work.Request.ArgumentsJson = "{}";
                work.Completion.TrySetResult(BridgeResponse.Error(work.Request, "SHUTTING_DOWN", "Revit closed before this request executed."));
            }
        }
    }

    private static string Fingerprint(BridgeRequest request)
    {
        using (var sha = SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(request.Operation + "\n" + request.DocumentId + "\n" + request.ArgumentsJson)));
    }

    private static async Task<BridgeResponse> RebindAsync(Task<BridgeResponse> task, string requestId)
    {
        var result = await task.ConfigureAwait(false);
        return new BridgeResponse { RequestId = requestId, Success = result.Success, ResultJson = result.ResultJson,
            ErrorCode = result.ErrorCode, ErrorMessage = result.ErrorMessage, QueueMs = result.QueueMs, ExecutionMs = result.ExecutionMs };
    }

    private sealed class Work
    {
        public Work(BridgeRequest request, string fingerprint) { Request = request; Fingerprint = fingerprint; }
        public readonly BridgeRequest Request;
        public readonly string Fingerprint;
        public readonly Stopwatch Age = Stopwatch.StartNew();
        public readonly TaskCompletionSource<BridgeResponse> Completion = new TaskCompletionSource<BridgeResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        public Timer? Expiry;
        public int State; // 0 queued, 1 running, 2 finished.
    }
}
