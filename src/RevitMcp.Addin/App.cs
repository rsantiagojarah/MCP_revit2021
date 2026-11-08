using System;
using System.Diagnostics;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

public sealed class App : IExternalApplication, IExternalEventHandler
{
    private readonly RequestQueue queue = new RequestQueue();
    private readonly DocumentSessions documents = new DocumentSessions();
    private ExternalEvent? externalEvent;
    private BridgeListener? listener;
    private RevitOperations? operations;
    private RollingLog? log;
    internal static string Status { get; private set; } = "MCP no iniciado.";

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            if (application.ControlledApplication.VersionNumber != "2021")
                throw new InvalidOperationException("Este complemento requiere Revit 2021.");
            log = new RollingLog(Path.Combine(RuntimePaths.StateDirectory, "logs", "addin-" + Process.GetCurrentProcess().Id + ".log"));
            operations = new RevitOperations(documents);
            externalEvent = ExternalEvent.Create(this);
            listener = new BridgeListener(queue, () => externalEvent.Raise(), log);
            listener.Start(application.ControlledApplication.VersionNumber);
            application.Idling += OnIdling;
            application.ControlledApplication.DocumentChanged += OnDocumentChanged;
            var panel = application.CreateRibbonPanel("MCP 2021");
            panel.AddItem(new PushButtonData("RevitMcpStatus", "Estado MCP", typeof(App).Assembly.Location, typeof(StatusCommand).FullName));
            Status = "MCP activo. Instancia: " + listener.InstanceId + "\nEstado y registros: " + RuntimePaths.StateDirectory;
            log.Write("started instance=" + listener.InstanceId);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Status = "Error al iniciar MCP: " + ex.Message;
            log?.Write(Status);
            application.Idling -= OnIdling;
            application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
            queue.Dispose();
            listener?.Dispose();
            externalEvent?.Dispose();
            return Result.Failed;
        }
    }

    private void OnIdling(object sender, IdlingEventArgs args)
    {
        // Default Idling only: no SetRaiseWithoutDelay/busy loop. Rearm coalesced ExternalEvents.
        if (queue.HasPending) externalEvent?.Raise();
    }

    private void OnDocumentChanged(object sender, DocumentChangedEventArgs args) => documents.Changed(args.GetDocument());

    public void Execute(UIApplication app)
    {
        queue.Drain(request =>
        {
            var response = operations!.Execute(app, request);
            log?.Write("request=" + request.RequestId + " operation=" + request.Operation + " success=" + response.Success + " code=" + response.ErrorCode);
            return response;
        });
    }

    public string GetName() => "Revit MCP 2021 dispatcher";

    public Result OnShutdown(UIControlledApplication application)
    {
        application.Idling -= OnIdling;
        application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
        queue.Dispose();
        listener?.Dispose();
        externalEvent?.Dispose();
        log?.Write("stopped");
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.ReadOnly)]
public sealed class StatusCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        TaskDialog.Show("Revit MCP 2021", App.Status);
        return Result.Succeeded;
    }
}
