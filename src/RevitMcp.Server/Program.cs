using System.Text;
using RevitMcp.Server;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
if (args.Contains("--help"))
{
    Console.WriteLine("Revit MCP 2021: stdio server. --diagnose lists live bridge instances. REVIT_MCP_STATE_DIR overrides runtime storage.");
    return;
}
using var service = new ToolService();
if (args.Contains("--diagnose"))
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(service.Discover()));
    return;
}
#if OFFICIAL_MCP
await SdkHost.RunAsync(args, service);
#else
await new LocalStdioHost(service).RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
#endif
