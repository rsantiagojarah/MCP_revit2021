#if OFFICIAL_MCP
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace RevitMcp.Server;

internal static class SdkHost
{
    public static async Task RunAsync(string[] args, ToolService service)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.AddMcpServer().WithStdioServerTransport()
            .WithListToolsHandler((context, token) => ValueTask.FromResult(new ListToolsResult {
                Tools = ToolCatalog.Tools.Select(t => JsonSerializer.Deserialize<Tool>(t.GetRawText())!).ToList() }))
            .WithCallToolHandler(async (context, token) =>
            {
                var arguments = JsonSerializer.SerializeToElement(context.Params.Arguments ?? new Dictionary<string, JsonElement>());
                var reply = await service.InvokeAsync(context.Params.Name, arguments, token);
                return new CallToolResult { IsError = reply.IsError, StructuredContent = reply.Payload,
                    Content = new List<ContentBlock> { new TextContentBlock { Text = reply.Text } } };
            });
        await builder.Build().RunAsync();
    }
}
#endif
