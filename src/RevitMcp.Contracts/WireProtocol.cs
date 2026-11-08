using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RevitMcp.Contracts;

[DataContract]
public sealed class BridgeRequest
{
    [DataMember(Name = "requestId")] public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    [DataMember(Name = "operation")] public string Operation { get; set; } = "";
    [DataMember(Name = "documentId")] public string DocumentId { get; set; } = "";
    [DataMember(Name = "argumentsJson")] public string ArgumentsJson { get; set; } = "{}";
    [DataMember(Name = "operationId")] public string OperationId { get; set; } = "";
    [DataMember(Name = "deadlineUtcTicks")] public long DeadlineUtcTicks { get; set; }
    [DataMember(Name = "protocolVersion")] public int ProtocolVersion { get; set; } = 1;
}

[DataContract]
public sealed class BridgeResponse
{
    [DataMember(Name = "requestId")] public string RequestId { get; set; } = "";
    [DataMember(Name = "success")] public bool Success { get; set; }
    [DataMember(Name = "resultJson")] public string ResultJson { get; set; } = "{}";
    [DataMember(Name = "errorCode")] public string ErrorCode { get; set; } = "";
    [DataMember(Name = "errorMessage")] public string ErrorMessage { get; set; } = "";
    [DataMember(Name = "queueMs")] public double QueueMs { get; set; }
    [DataMember(Name = "executionMs")] public double ExecutionMs { get; set; }

    public static BridgeResponse Error(BridgeRequest request, string code, string message) =>
        new BridgeResponse { RequestId = request.RequestId, ErrorCode = code, ErrorMessage = message };
}

[DataContract]
public sealed class InstanceRecord
{
    [DataMember(Name = "instanceId")] public string InstanceId { get; set; } = "";
    [DataMember(Name = "pipeName")] public string PipeName { get; set; } = "";
    [DataMember(Name = "processId")] public int ProcessId { get; set; }
    [DataMember(Name = "processStartUtcTicks")] public long ProcessStartUtcTicks { get; set; }
    [DataMember(Name = "revitVersion")] public string RevitVersion { get; set; } = "";
    [DataMember(Name = "protocolVersion")] public int ProtocolVersion { get; set; } = 1;
}

public static class WireJson
{
    public static string Serialize<T>(T value)
    {
        using (var stream = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    public static T Deserialize<T>(string json)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream)!;
    }
}

// A four-byte little-endian length avoids ambiguous delimiters and bounds allocations.
public static class PipeFrames
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, string json, CancellationToken token)
    {
        var data = Encoding.UTF8.GetBytes(json);
        if (data.Length == 0 || data.Length > MaxBytes) throw new InvalidDataException("Frame too large or empty.");
        var header = new[] { (byte)data.Length, (byte)(data.Length >> 8), (byte)(data.Length >> 16), (byte)(data.Length >> 24) };
        await stream.WriteAsync(header, 0, 4, token).ConfigureAwait(false);
        await stream.WriteAsync(data, 0, data.Length, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    public static async Task<string?> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, true, token).ConfigureAwait(false)) return null;
        int size = header[0] | (header[1] << 8) | (header[2] << 16) | (header[3] << 24);
        if (size <= 0 || size > MaxBytes) throw new InvalidDataException("Invalid frame length.");
        var data = new byte[size];
        await ReadExactAsync(stream, data, false, token).ConfigureAwait(false);
        return new UTF8Encoding(false, true).GetString(data);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, bool allowEof, CancellationToken token)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int count = await stream.ReadAsync(buffer, offset, buffer.Length - offset, token).ConfigureAwait(false);
            if (count == 0)
            {
                if (offset == 0 && allowEof) return false;
                throw new EndOfStreamException("Truncated pipe frame.");
            }
            offset += count;
        }
        return true;
    }
}
