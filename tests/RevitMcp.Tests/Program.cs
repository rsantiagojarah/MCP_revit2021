using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using RevitMcp.Contracts;
using RevitMcp.Server;

string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string state = Path.Combine(root, "artifacts", "test-state", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(state);
Environment.SetEnvironmentVariable("REVIT_MCP_STATE_DIR", state);
var tests = new (string Name, Func<Task> Run)[] {
    ("framing: UTF-8 and fragmented reads", Frames),
    ("framing: rejects oversized and truncated messages", BadFrames),
    ("queue: idempotency and conflicting payloads", Deduplication),
    ("queue: deadlines prevent late execution", Deadlines),
    ("queue: capacity and bounded write history", QueueLimits),
    ("queue: running operation finishes without false cancellation", RunningDeadline),
    ("queue: shutdown resolves queued requests", Shutdown),
    ("schemas: strict types, nested properties and batch limits", Schemas),
    ("creation: dimensions, units and write identity are validated", CreationValidation),
    ("catalog: every mutation requires identity and document revision", MutationPolicies),
    ("authoring: family values, formula removal and bounded schedule schemas", AuthoringSchemas),
    ("modeling: arc segments and closed boundaries", ModelingTests.Curves),
    ("modeling: wall top constraints", ModelingTests.WallConstraints),
    ("modeling: floor, roof and shaft openings", ModelingTests.Openings),
    ("modeling: edit existing geometry and joins", ModelingTests.GeometryEdit),
    ("modeling: railings and curtain walls", ModelingTests.RailingsCurtain),
    ("modeling: curved family forms", ModelingTests.FamilyForms),
    ("stdio: initialization, discovery, errors and protocol versions", Stdio),
    ("discovery: ignores corrupt and stale records", Discovery),
    ($"integration: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} -> actual .NET 4.8 bridge, two instances, recovery", Integration),
    ("stdio: real server process round trip", ServerProcess)
};
int failures = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception ex) { failures++; Console.WriteLine("FAIL " + test.Name + "\n" + ex); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
Environment.ExitCode = failures == 0 ? 0 : 1;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static JsonElement Parse(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }
static BridgeRequest Request(string operationId = "", string arguments = "{}", int deadlineMs = 5000) => new() {
    Operation = "set_parameters_batch", DocumentId = "doc", OperationId = operationId,
    ArgumentsJson = arguments, DeadlineUtcTicks = DateTime.UtcNow.AddMilliseconds(deadlineMs).Ticks };
static BridgeResponse Ok(BridgeRequest request) => new() { RequestId = request.RequestId, Success = true, ResultJson = "{\"ok\":true}" };

static async Task Frames()
{
    using var stream = new MemoryStream();
    string original = "{\"texto\":\"Tubería ø 110 mm\\nLima\"}";
    await PipeFrames.WriteAsync(stream, original, default);
    stream.Position = 0;
    using var fragmented = new FragmentedStream(stream);
    Check(await PipeFrames.ReadAsync(fragmented, default) == original, "Frame changed.");
    Check(await PipeFrames.ReadAsync(fragmented, default) == null, "Expected clean EOF.");
    var request = Request();
    Check(WireJson.Deserialize<BridgeRequest>(WireJson.Serialize(request)).RequestId == request.RequestId, "Wire contract changed.");
}

static async Task BadFrames()
{
    foreach (var data in new[] { new byte[] { 255, 255, 255, 127 }, new byte[] { 5, 0, 0, 0, 1 }, new byte[] { 0, 0, 0, 0 }, new byte[] { 1, 0 } })
    {
        bool rejected = false;
        try { using var stream = new MemoryStream(data); await PipeFrames.ReadAsync(stream, default); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { rejected = true; }
        Check(rejected, "Malformed frame accepted.");
    }
}

static async Task Deduplication()
{
    using var queue = new RequestQueue();
    string op = Guid.NewGuid().ToString();
    var first = queue.Enqueue(Request(op, "{\"value\":1}"));
    var retry = Request(op, "{\"value\":1}");
    var duplicate = queue.Enqueue(retry);
    var conflict = await queue.Enqueue(Request(op, "{\"value\":2}"));
    Check(conflict.ErrorCode == "OPERATION_ID_CONFLICT", "Different payload reused operation ID.");
    int count = 0;
    queue.Drain(r => { count++; return Ok(r); });
    Check((await first).Success && (await duplicate).RequestId == retry.RequestId && count == 1, "Duplicate executed.");
    var repeated = await queue.Enqueue(Request(op, "{\"value\":1}"));
    Check(repeated.Success && count == 1, "Completed write was not cached.");
    Check((await queue.Enqueue(Request(op.ToUpperInvariant(), "{\"value\":1}"))).Success && count == 1, "GUID case changed idempotency.");
}

static async Task Deadlines()
{
    using var queue = new RequestQueue();
    string op = Guid.NewGuid().ToString();
    var result = queue.Enqueue(Request(op, deadlineMs: 30));
    var response = await result.WaitAsync(TimeSpan.FromSeconds(2));
    Check(response.ErrorCode == "DEADLINE_EXCEEDED", "Queued request did not expire.");
    int count = queue.Drain(Ok);
    Check(count == 0, "Expired request executed later.");
    Check((await queue.Enqueue(Request(op))).ErrorCode == "DEADLINE_EXCEEDED", "Expired write was retried unexpectedly.");
}

static async Task QueueLimits()
{
    using var queue = new RequestQueue(capacity: 1, historyLimit: 1);
    var first = queue.Enqueue(Request("first"));
    Check((await queue.Enqueue(Request())).ErrorCode == "QUEUE_FULL", "Queue was not bounded.");
    queue.Drain(Ok);
    Check((await first).Success, "First call failed.");
    Check((await queue.Enqueue(Request("second"))).ErrorCode == "OPERATION_HISTORY_FULL", "Write history silently evicted an operation.");
}

static async Task RunningDeadline()
{
    using var queue = new RequestQueue();
    var request = Request("running", deadlineMs: 200);
    var pending = queue.Enqueue(request);
    await Task.Run(() => queue.Drain(r => { Thread.Sleep(250); return Ok(r); }));
    Check((await pending).Success, "Running operation reported false expiration.");
}

static async Task Shutdown()
{
    var queue = new RequestQueue();
    var pending = queue.Enqueue(Request());
    queue.Dispose();
    Check((await pending).ErrorCode == "SHUTTING_DOWN", "Shutdown orphaned a request.");
}

static Task Schemas()
{
    var schema = ToolCatalog.Find("set_parameters_batch")!.Value.GetProperty("inputSchema");
    string prefix = "\"instanceId\":\"" + new string('a', 32) + "\",\"documentId\":\"" + new string('b', 32) + "\",";
    InputValidator.Validate(Parse("{" + prefix + "\"changes\":[{\"elementId\":123,\"parameter\":\"bip:ALL_MODEL_MARK\",\"value\":\"A\"}]}"), schema);
    foreach (var json in new[] {
        "{" + prefix + "\"changes\":[]}",
        "{" + prefix + "\"changes\":[{\"elementId\":1.5,\"parameter\":\"bip:X\",\"value\":1}]}",
        "{" + prefix + "\"changes\":[{\"elementId\":1,\"parameter\":\"bip:X\",\"value\":true}]}",
        "{" + prefix + "\"dryRun\":false,\"dryRun\":true,\"changes\":[]}",
        "{" + prefix + "\"unknown\":1,\"changes\":[]}",
        "{" + prefix + "\"changes\":[{\"elementId\":1,\"parameter\":\"bip:X\",\"value\":1,\"extra\":2}]}" })
    {
        bool rejected = false;
        try { InputValidator.Validate(Parse(json), schema); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "Invalid input accepted: " + json);
    }
    return Task.CompletedTask;
}

static async Task CreationValidation()
{
    var schema = ToolCatalog.Find("create_wall_rectangle")!.Value.GetProperty("inputSchema");
    var values = new Dictionary<string, object> {
        ["instanceId"] = new string('a', 32), ["documentId"] = new string('b', 32),
        ["levelId"] = 123, ["wallTypeId"] = 456, ["width"] = 4.0, ["depth"] = 3.0, ["height"] = 2.7, ["unit"] = "meters" };
    InputValidator.Validate(JsonSerializer.SerializeToElement(values), schema);
    foreach (var invalid in new (string Key, object Value)[] { ("width", -1.0), ("height", 0.0), ("depth", "3"), ("unit", "inches"), ("originX", 1000001) })
    {
        var changed = new Dictionary<string, object>(values) { [invalid.Key] = invalid.Value };
        bool rejected = false;
        try { InputValidator.Validate(JsonSerializer.SerializeToElement(changed), schema); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "Invalid rectangle input accepted: " + invalid.Key);
    }
    values["dryRun"] = false;
    using var service = new ToolService();
    var missingIdentity = await service.InvokeAsync("create_wall_rectangle", JsonSerializer.SerializeToElement(values));
    Check(missingIdentity.IsError && missingIdentity.Payload.GetProperty("error").GetProperty("code").GetString() == "INVALID_ARGUMENT",
        "A creation without operationId and revision reached the bridge.");
    values["operationId"] = Guid.NewGuid().ToString();
    var missingRevision = await service.InvokeAsync("create_wall_rectangle", JsonSerializer.SerializeToElement(values));
    Check(missingRevision.IsError && missingRevision.Payload.GetProperty("error").GetProperty("code").GetString() == "INVALID_ARGUMENT",
        "A creation without expectedRevision reached the bridge.");
}

static Task AuthoringSchemas()
{
    var route = new Dictionary<string, object?> { ["instanceId"] = new string('a', 32), ["documentId"] = new string('b', 32) };
    void Validate(string tool, Dictionary<string, object?> args) => InputValidator.Validate(JsonSerializer.SerializeToElement(args), ToolCatalog.Find(tool)!.Value.GetProperty("inputSchema"));
    foreach (object value in new object[] { true, 12.5, "Example" })
        Validate("set_family_parameter_values", new(route) { ["changes"] = new[] { new { parameter = "P", value } } });
    Validate("set_family_formula", new(route) { ["parameter"] = "P", ["formula"] = "" });
    Validate("configure_schedule", new(route) { ["scheduleId"] = 1, ["filters"] = Array.Empty<object>(), ["sortGroups"] = Array.Empty<object>() });
    Validate("configure_schedule", new(route) { ["scheduleId"] = 1, ["fields"] = new[] { new { fieldId = 1, accuracy = .001 } } });
    bool invalidPrecision = false;
    try { Validate("configure_schedule", new(route) { ["scheduleId"] = 1, ["fields"] = new[] { new { fieldId = 1, accuracy = 0 } } }); }
    catch (ArgumentException) { invalidPrecision = true; }
    Check(invalidPrecision, "Non-positive schedule precision accepted.");
    foreach (var bad in new object[] { new[] { 1, 2 }, new { nested = true } })
    {
        bool rejected = false;
        try { Validate("set_family_parameter_values", new(route) { ["changes"] = new[] { new { parameter = "P", value = bad } } }); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "Non-scalar family value accepted.");
    }
    bool tooMany = false;
    try { Validate("configure_schedule", new(route) { ["scheduleId"] = 1, ["sortGroups"] = Enumerable.Range(0, 5).Select(i => new { fieldId = i }).ToArray() }); }
    catch (ArgumentException) { tooMany = true; }
    Check(tooMany, "Revit 2021 sort/group limit not enforced.");
    return Task.CompletedTask;
}

static async Task MutationPolicies()
{
    Check(ToolCatalog.Tools.Select(t => t.GetProperty("name").GetString()).Distinct().Count() == ToolCatalog.Tools.Count, "Duplicate tool names.");
    using var service = new ToolService();
    int checkedMutations = 0;
    foreach (var tool in ToolCatalog.Tools)
    {
        if (tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()) continue;
        string name = tool.GetProperty("name").GetString()!;
        var schema = tool.GetProperty("inputSchema");
        Check(schema.GetProperty("properties").GetProperty("dryRun").GetProperty("default").GetBoolean(), "A mutation defaults to apply: " + name);
        var arguments = (Dictionary<string, object?>)Sample(schema, "arguments")!;
        arguments["dryRun"] = false;
        InputValidator.Validate(JsonSerializer.SerializeToElement(arguments), schema);
        var missingIdentity = await service.InvokeAsync(name, JsonSerializer.SerializeToElement(arguments));
        Check(missingIdentity.IsError && missingIdentity.Payload.GetProperty("error").GetProperty("code").GetString() == "INVALID_ARGUMENT", "Ungated mutation: " + name);
        bool document = schema.GetProperty("required").EnumerateArray().Any(p => p.GetString() == "documentId");
        if (document)
        {
            arguments["operationId"] = Guid.NewGuid().ToString();
            var missingRevision = await service.InvokeAsync(name, JsonSerializer.SerializeToElement(arguments));
            Check(missingRevision.IsError && missingRevision.Payload.GetProperty("error").GetProperty("code").GetString() == "INVALID_ARGUMENT", "Missing revision accepted: " + name);
        }
        checkedMutations++;
    }
    Check(checkedMutations >= 40, "Extended mutation catalog missing.");

    static object? Sample(JsonElement schema, string key)
    {
        if (schema.TryGetProperty("anyOf", out var choices)) return Sample(choices[0], key);
        string kind = schema.GetProperty("type").GetString()!;
        if (kind == "object")
        {
            var values = new Dictionary<string, object?>();
            foreach (var required in schema.GetProperty("required").EnumerateArray())
            {
                string child = required.GetString()!;
                values[child] = Sample(schema.GetProperty("properties").GetProperty(child), child);
            }
            return values;
        }
        if (kind == "array")
        {
            int length = schema.TryGetProperty("minItems", out var minimum) ? minimum.GetInt32() : 1;
            return Enumerable.Range(0, length).Select(_ => Sample(schema.GetProperty("items"), key)).ToArray();
        }
        if (kind == "boolean") return true;
        if (kind == "null") return null;
        if (kind is "integer" or "number") return schema.TryGetProperty("minimum", out var min) ? min.GetDouble() : 1;
        if (key == "instanceId") return new string('a', 32);
        if (key == "documentId") return new string('b', 32);
        if (key == "guid") return Guid.NewGuid().ToString();
        if (schema.TryGetProperty("pattern", out var pattern))
        {
            string regex = pattern.GetString()!;
            if (regex.Contains("bip:")) return "bip:ALL_MODEL_MARK";
            if (regex.StartsWith("^(")) return regex.Substring(2, regex.IndexOf(')') - 2).Split('|')[0];
            if (regex.StartsWith("^OST_")) return "OST_Walls";
        }
        return "test";
    }
}

static async Task Stdio()
{
    foreach (string version in new[] { "2024-11-05", "2025-03-26", "2025-06-18", "2099-01-01" })
    {
        string input = "not json\n{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"tools/list\"}\n" +
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = version, capabilities = new { }, clientInfo = new { name = "test", version = "1" } } }) + "\n" +
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"missing\"}}\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"ping\"}\n";
        using var service = new ToolService();
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(input));
        using var output = new MemoryStream();
        await new LocalStdioHost(service).RunAsync(source, output);
        var messages = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToArray();
        Check(messages.Length == 6, "Incorrect number of responses.");
        Check(messages[0].GetProperty("error").GetProperty("code").GetInt32() == -32700, "Missing parse error.");
        Check(messages[1].GetProperty("error").GetProperty("code").GetInt32() == -32002, "Pre-init tools accepted.");
        Check(messages[2].GetProperty("result").GetProperty("protocolVersion").GetString() == (version == "2099-01-01" ? "2025-06-18" : version), "Negotiation failed.");
        Check(messages[3].GetProperty("result").GetProperty("tools").GetArrayLength() == ToolCatalog.Tools.Count, "Tool catalog missing.");
        Check(messages[4].GetProperty("error").GetProperty("code").GetInt32() == -32602, "Unknown tool accepted.");
    }
}

static Task Discovery()
{
    Directory.CreateDirectory(RuntimePaths.InstancesDirectory);
    File.WriteAllText(Path.Combine(RuntimePaths.InstancesDirectory, "corrupt.json"), "bad json");
    File.WriteAllText(Path.Combine(RuntimePaths.InstancesDirectory, "stale.json"), WireJson.Serialize(new InstanceRecord {
        InstanceId = new string('a', 32), PipeName = "revit-mcp-2021-" + new string('a', 32), ProcessId = int.MaxValue }));
    using var bridge = new BridgeClient();
    Check(bridge.Discover().Count == 0, "Corrupt or stale registry was included.");
    return Task.CompletedTask;
}

async Task Integration()
{
    using var first = StartHarness();
    using var second = StartHarness();
    string one = await first.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? throw new Exception("No first instance.");
    string two = await second.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? throw new Exception("No second instance.");
    try
    {
        using var service = new ToolService();
        var list = await service.InvokeAsync("list_revit_instances", Parse("{}"));
        Check(!list.IsError && list.Payload.GetProperty("data").GetProperty("instances").GetArrayLength() == 2, "Two live instances not found.");
        var docs = await service.InvokeAsync("list_documents", Parse(JsonSerializer.Serialize(new { instanceId = one })));
        Check(!docs.IsError, docs.Text);
        string doc = docs.Payload.GetProperty("data").GetProperty("documents")[0].GetProperty("documentId").GetString()!;
        string op = Guid.NewGuid().ToString();
        JsonElement Write(string operationId, int revision, string value = "A", bool dryRun = false) => JsonSerializer.SerializeToElement(new {
            instanceId = one, documentId = doc, operationId, expectedRevision = revision, dryRun,
            changes = new[] { new { elementId = 123, parameter = "bip:ALL_MODEL_MARK", value } } });
        var preview = await service.InvokeAsync("set_parameters_batch", Write(op, 0, dryRun: true));
        Check(!preview.IsError && preview.Payload.GetProperty("data").GetProperty("writes").GetInt32() == 0, "Preview modified fake model.");
        var applied = await service.InvokeAsync("set_parameters_batch", Write(op, 0));
        Check(!applied.IsError && applied.Payload.GetProperty("data").GetProperty("writes").GetInt32() == 1, applied.Text);
        var duplicate = await service.InvokeAsync("set_parameters_batch", Write(op, 0));
        Check(!duplicate.IsError && duplicate.Payload.GetProperty("data").GetProperty("writes").GetInt32() == 1, "Write repeated.");
        var conflict = await service.InvokeAsync("set_parameters_batch", Write(op, 0, "different"));
        Check(conflict.IsError && conflict.Payload.GetProperty("error").GetProperty("code").GetString() == "OPERATION_ID_CONFLICT", "Conflict accepted.");
        var status = await service.InvokeAsync("get_operation_status", JsonSerializer.SerializeToElement(new { instanceId = one, operationId = op }));
        Check(!status.IsError && status.Payload.GetProperty("data").GetProperty("state").GetString() == "completed", status.Text);
        var other = await service.InvokeAsync("get_document_info", JsonSerializer.SerializeToElement(new { instanceId = two, documentId = doc }));
        Check(!other.IsError && other.Payload.GetProperty("data").GetProperty("writes").GetInt32() == 0, "Wrong instance modified.");
        var stale = await service.InvokeAsync("set_parameters_batch", Write(Guid.NewGuid().ToString(), 0));
        Check(stale.IsError && stale.Payload.GetProperty("error").GetProperty("code").GetString() == "REVISION_CONFLICT", "Stale revision accepted.");
        string uncertainOp = Guid.NewGuid().ToString();
        using (var cancel = new CancellationTokenSource(80))
        {
            var uncertain = await service.InvokeAsync("set_parameters_batch", Write(uncertainOp, 1, "slow-write"), cancel.Token);
            Check(uncertain.IsError && uncertain.Payload.GetProperty("error").GetProperty("code").GetString() == "OUTCOME_UNKNOWN", uncertain.Text);
        }
        await Task.Delay(350);
        var recovered = await service.InvokeAsync("get_operation_status", JsonSerializer.SerializeToElement(new { instanceId = one, operationId = uncertainOp }));
        Check(!recovered.IsError && recovered.Payload.GetProperty("data").GetProperty("response").GetProperty("success").GetBoolean(), recovered.Text);
        var retry = await service.InvokeAsync("set_parameters_batch", Write(uncertainOp, 1, "slow-write"));
        Check(!retry.IsError && retry.Payload.GetProperty("data").GetProperty("writes").GetInt32() == 2, "Uncertain write ran twice.");
        var missingId = await service.InvokeAsync("set_parameters_batch", JsonSerializer.SerializeToElement(new { instanceId = one, documentId = doc, dryRun = false,
            expectedRevision = 2, changes = new[] { new { elementId = 123, parameter = "bip:ALL_MODEL_MARK", value = "bad" } } }));
        Check(missingId.IsError, "Write without operationId accepted.");
        string parallelOp = Guid.NewGuid().ToString();
        var runningWrite = service.InvokeAsync("set_parameters_batch", Write(parallelOp, 2, "slow-write"));
        await Task.Delay(50);
        var runningStatus = await service.InvokeAsync("get_operation_status", JsonSerializer.SerializeToElement(new { instanceId = one, operationId = parallelOp }));
        Check(!runningStatus.IsError && runningStatus.Payload.GetProperty("data").GetProperty("state").GetString() == "pending_or_running",
            "Status was blocked behind the write instead of using an independent control channel: " + runningStatus.Text);
        Check(!(await runningWrite).IsError, "Concurrent status interrupted the write.");
    }
    finally
    {
        await StopHarness(first);
        await StopHarness(second);
    }
}

Process StartHarness()
{
    string executable = Path.Combine(root, "tests", "RevitMcp.BridgeHarness", "bin", configuration, "net48", "RevitMcp.BridgeHarness.exe");
    var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
    return Process.Start(info) ?? throw new Exception("Cannot start test bridge.");
}

static async Task StopHarness(Process process)
{
    if (process.HasExited) return;
    await process.StandardInput.WriteLineAsync("stop");
    await process.StandardInput.FlushAsync();
    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
    Check(process.ExitCode == 0, await process.StandardError.ReadToEndAsync());
}

async Task ServerProcess()
{
    string tfm = new DirectoryInfo(AppContext.BaseDirectory).Name;
    string assembly = Path.Combine(root, "src", "RevitMcp.Server", "bin", configuration, tfm, "RevitMcp.Server.dll");
    var info = new ProcessStartInfo(Environment.ProcessPath ?? "dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
        RedirectStandardOutput = true, RedirectStandardError = true };
    info.ArgumentList.Add(assembly);
    using var harness = StartHarness();
    using var process = Process.Start(info)!;
    try
    {
        string instanceId = await harness.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? "";
        await process.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"test\",\"version\":\"1\"}}}");
        await process.StandardInput.FlushAsync();
        string init = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? "";
        Check(Parse(init).TryGetProperty("result", out _), "Server wrote non-protocol output.");
        await process.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        var result = await Call(2, "list_revit_instances", new { });
        Check(!result.GetProperty("isError").GetBoolean(), result.GetRawText());
        var documents = await Call(3, "list_documents", new { instanceId });
        string documentId = documents.GetProperty("structuredContent").GetProperty("data").GetProperty("documents")[0].GetProperty("documentId").GetString()!;
        string operationId = Guid.NewGuid().ToString();
        var write = new { instanceId, documentId, operationId, expectedRevision = 0, dryRun = false,
            changes = new[] { new { elementId = 123, parameter = "bip:ALL_MODEL_MARK", value = "MCP round trip" } } };
        var applied = await Call(4, "set_parameters_batch", write);
        Check(!applied.GetProperty("isError").GetBoolean(), applied.GetRawText());
        var duplicate = await Call(5, "set_parameters_batch", write);
        Check(duplicate.GetProperty("structuredContent").GetProperty("data").GetProperty("writes").GetInt32() == 1, "stdio retried a completed write.");
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        Check(process.ExitCode == 0, await process.StandardError.ReadToEndAsync());
    }
    finally
    {
        if (!process.HasExited) { process.StandardInput.Close(); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); }
        await StopHarness(harness);
    }

    async Task<JsonElement> Call(int id, string name, object arguments)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method = "tools/call", @params = new { name, arguments } }));
        await process.StandardInput.FlushAsync();
        var message = Parse(await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? "");
        Check(message.GetProperty("id").GetInt32() == id, "Wrong response id.");
        return message.GetProperty("result").Clone();
    }
}

sealed class FragmentedStream : Stream
{
    private readonly Stream inner;
    public FragmentedStream(Stream inner) { this.inner = inner; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 1));
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => inner.ReadAsync(buffer, offset, Math.Min(count, 1), token);
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
