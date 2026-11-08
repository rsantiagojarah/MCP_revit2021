using System;
using System.IO;
using System.Threading;
using RevitMcp.Addin;
using RevitMcp.Contracts;

namespace RevitMcp.BridgeHarness;

// Exercises the actual .NET Framework pipe listener without loading or changing a Revit model.
internal static class Program
{
    private const string DocumentId = "11111111111111111111111111111111";
    private static int revision;
    private static int writes;
    private static volatile bool stop;

    private static void Main()
    {
        using (var queue = new RequestQueue())
        using (var listener = new BridgeListener(queue, () => { }, new RollingLog(Path.Combine(RuntimePaths.StateDirectory, "harness.log"))))
        {
            listener.Start("2021-test-harness");
            Console.WriteLine(listener.InstanceId);
            _ = System.Threading.Tasks.Task.Run(() => { Console.ReadLine(); stop = true; });
            while (!stop)
            {
                queue.Drain(Execute);
                Thread.Sleep(5);
            }
        }
    }

    private static BridgeResponse Execute(BridgeRequest request)
    {
        object result;
        var args = Json.Object(request.ArgumentsJson);
        switch (request.Operation)
        {
            case "list_documents": result = new { documents = new[] { new { documentId = DocumentId, title = "TEST ONLY", revision } } }; break;
            case "get_document_info": result = new { documentId = DocumentId, revision, writes }; break;
            case "find_elements":
                if (args.Text("nameContains") == "slow") Thread.Sleep(300);
                result = new { elements = new[] { new { elementId = 123, name = "Fake wall" } } }; break;
            case "set_parameters_batch":
                if (!args.Boolean("dryRun", true))
                {
                    if (args.Integer("expectedRevision") != revision) return BridgeResponse.Error(request, "REVISION_CONFLICT", "Fake model changed.");
                    var change = (System.Collections.Generic.Dictionary<string, object>)args.Array("changes")[0];
                    if (change.Text("value") == "slow-write") Thread.Sleep(300);
                    writes++;
                    revision++;
                }
                result = new { dryRun = args.Boolean("dryRun", true), revision, writes }; break;
            default: result = new { ok = true }; break;
        }
        return new BridgeResponse { RequestId = request.RequestId, Success = true, ResultJson = Json.Stringify(result) };
    }
}
