using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private object ExecuteGlobal(UIApplication app, Dictionary<string, object> args, BridgeRequest request)
    {
        if (request.Operation == "list_family_templates" || request.Operation == "new_family_document") return FamilyGlobal(app, args, request);
        if (request.Operation == "get_application_info") return new {
            revitVersion = app.Application.VersionNumber, revitBuild = app.Application.VersionBuild,
            addinVersion = typeof(App).Assembly.GetName().Version!.ToString(), processId = Process.GetCurrentProcess().Id,
            activeDocument = app.ActiveUIDocument != null ? DocumentInfo(app, app.ActiveUIDocument.Document) : null,
            groups = new[] { "queries", "parameters", "transforms", "modeling", "families", "family_authoring", "shared_parameters", "material_quantities", "views", "sheets", "schedules", "annotations", "mep", "files", "curves", "wall_constraints", "openings", "geometry_edit", "railings", "curtain_walls" },
            limits = new { nativePdfExport = false, nativeCeilingCreation = false, wallAttachToRoofOrFloor = false, arbitraryCodeExecution = false, automaticMepRouting = false,
                fileEffectsAreTransactional = false, exportsMayOutlastClientTimeout = true },
            lengthUnits = new[] { "meters", "millimeters", "feet" }
        };
        string path = AbsoluteFile(args.Text("path"), ".rvt");
        if (request.Operation == "open_document")
        {
            if (!File.Exists(path)) throw new ToolException("FILE_NOT_FOUND", "No existe el archivo RVT.");
            return Effect(null, args, request, new { path }, () => {
                var opened = app.OpenAndActivateDocument(path);
                return DocumentInfo(app, opened.Document);
            });
        }
        if (File.Exists(path)) throw new ToolException("FILE_EXISTS", "new_project requiere una ruta RVT nueva.");
        string template = args.ContainsKey("templatePath") ? AbsoluteFile(args.Text("templatePath"), ".rte") : "";
        if (template.Length > 0 && !File.Exists(template)) throw new ToolException("FILE_NOT_FOUND", "No existe la plantilla RTE.");
        return Effect(null, args, request, new { path, templatePath = template, unitSystem = "Metric" }, () => {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Document? created = null;
            try
            {
                created = template.Length > 0 ? app.Application.NewProjectDocument(template) : app.Application.NewProjectDocument(UnitSystem.Metric);
                if (created == null) throw new ToolException("NEW_PROJECT_FAILED", "Revit no pudo crear el proyecto.");
                created.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = false });
                created.Close(false); created = null;
                var opened = app.OpenAndActivateDocument(path);
                return DocumentInfo(app, opened.Document);
            }
            catch
            {
                if (created != null && created.IsValidObject) { try { created.Close(false); } catch (Exception) { } }
                throw;
            }
        });
    }

    private bool TryFiles(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null;
        string name = request.Operation;
        if (name == "load_family")
        {
            string path = AbsoluteFile(args.Text("path"), ".rfa");
            if (!File.Exists(path)) throw new ToolException("FILE_NOT_FOUND", "No existe el archivo RFA.");
            result = Transactional(doc, args, request, new { path }, () => {
                Family family;
                if (!doc.LoadFamily(path, new DoNotOverwriteFamily(), out family)) throw new ToolException("FAMILY_NOT_LOADED", "No se cargo la familia; puede estar ya cargada o requerir sobrescritura.");
                return ReadItem(doc, family);
            }); return true;
        }
        if (name == "save_document")
        {
            if (doc.IsReadOnly || doc.IsLinked) throw new ToolException("DOCUMENT_READ_ONLY", "El documento no puede guardarse.");
            string path = args.ContainsKey("path") ? AbsoluteFile(args.Text("path"), doc.IsFamilyDocument ? ".rfa" : ".rvt") : "";
            if (path.Length == 0 && string.IsNullOrWhiteSpace(doc.PathName)) throw new ToolException("PATH_REQUIRED", "El documento nuevo requiere path.");
            bool overwrite = args.Boolean("overwrite");
            if (path.Length > 0 && File.Exists(path) && !overwrite) throw new ToolException("FILE_EXISTS", "La ruta existe; usa otra o indica overwrite=true.");
            result = Effect(doc, args, request, new { path = path.Length > 0 ? path : doc.PathName, overwrite, compact = args.Boolean("compact") }, () => {
                if (path.Length > 0) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); doc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = overwrite, Compact = args.Boolean("compact") }); }
                else doc.Save(new SaveOptions { Compact = args.Boolean("compact") });
                return new { path = doc.PathName, saved = true };
            }); return true;
        }
        if (name == "synchronize_with_central")
        {
            if (!doc.IsWorkshared) throw new ToolException("NOT_WORKSHARED", "El documento no es compartido.");
            result = Effect(doc, args, request, new { comment = args.Text("comment"), relinquish = args.Boolean("relinquish") }, () => {
                var sync = new SynchronizeWithCentralOptions { Comment = args.Text("comment") };
                sync.SetRelinquishOptions(new RelinquishOptions(args.Boolean("relinquish")));
                doc.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
                return new { synchronized = true };
            }); return true;
        }
        if (name == "close_document")
        {
            if (app.ActiveUIDocument != null && app.ActiveUIDocument.Document.Equals(doc)) throw new ToolException("DOCUMENT_ACTIVE", "La API no puede cerrar el documento activo. Activa otro documento primero.");
            bool save = args.Boolean("saveChanges");
            if (save && string.IsNullOrEmpty(doc.PathName)) throw new ToolException("PATH_REQUIRED", "Guarda el documento nuevo antes de cerrarlo con cambios.");
            result = Effect(doc, args, request, new { title = doc.Title, path = doc.PathName, isModified = doc.IsModified, saveChanges = save }, () => new { closed = doc.Close(save) });
            return true;
        }
        if (!(new[] { "export_dwg", "export_ifc", "export_image", "export_schedule_csv" }).Contains(name)) return false;
        string directory = args.Text("directory");
        if (!Path.IsPathRooted(directory)) throw new ToolException("INVALID_PATH", "directory debe ser una ruta absoluta.");
        directory = Path.GetFullPath(directory);
        string baseName = args.Text("name");
        if (baseName.Length == 0 || baseName == "." || baseName == ".." || baseName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ToolException("INVALID_PATH", "Nombre de salida no valido.");
        if (Directory.Exists(directory) && Directory.EnumerateFiles(directory, baseName + "*").Any()) throw new ToolException("FILE_EXISTS", "Ya hay archivos con ese nombre base; usa otro nombre.");
        var views = args.ContainsKey("viewIds") ? IdList(doc, args, "viewIds") : new List<ElementId>();
        foreach (var id in views) Need<View>(doc, id.IntegerValue);
        var schedule = name == "export_schedule_csv" ? Need<ViewSchedule>(doc, args.Integer("scheduleId")) : null;
        result = Effect(doc, args, request, new { format = name, directory, name = baseName, viewIds = views.Select(v => v.IntegerValue).ToArray(), scheduleId = schedule?.Id.IntegerValue }, () => {
            Directory.CreateDirectory(directory);
            bool exported = true;
            if (name == "export_dwg") exported = doc.Export(directory, baseName, views, new DWGExportOptions { MergedViews = true });
            else if (name == "export_ifc")
            {
                // IFC export requires an open Revit transaction; the file is an external side effect.
                using (var transaction = new Transaction(doc, "MCP: export IFC"))
                {
                    transaction.Start();
                    try { exported = doc.Export(directory, baseName, new IFCExportOptions()); }
                    finally { if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack(); }
                }
            }
            else if (name == "export_schedule_csv") schedule!.Export(directory, baseName + ".csv", new ViewScheduleExportOptions { FieldDelimiter = ",", Title = false });
            else
            {
                var options = new ImageExportOptions { FilePath = Path.Combine(directory, baseName), ExportRange = ExportRange.SetOfViews,
                    HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = args.Integer("pixelSize", 1600) };
                options.SetViewsAndSheets(views); doc.ExportImage(options);
            }
            if (!exported) throw new ToolException("EXPORT_FAILED", "El exportador no confirmo la salida.");
            var files = Directory.GetFiles(directory, baseName + "*").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) throw new ToolException("EXPORT_FAILED", "No se encontraron archivos de salida.");
            return new { files };
        }); return true;
    }

    private static string AbsoluteFile(string path, string extension)
    {
        if (!Path.IsPathRooted(path) || !string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
            throw new ToolException("INVALID_PATH", "Se requiere una ruta absoluta " + extension);
        return Path.GetFullPath(path);
    }

    private sealed class DoNotOverwriteFamily : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = false; return false; }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        { source = FamilySource.Project; overwriteParameterValues = false; return false; }
    }
}
