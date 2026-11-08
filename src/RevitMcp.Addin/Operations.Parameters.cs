using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMcp.Contracts;

namespace RevitMcp.Addin;

internal sealed partial class RevitOperations
{
    private static ParameterType ParameterTypeArg(Dictionary<string, object> args)
    {
        var type = EnumArg<ParameterType>(args.Text("dataType"));
        if (type == ParameterType.Invalid || type == ParameterType.FamilyType)
            throw new ToolException("UNSUPPORTED_PARAMETER_TYPE", "Usa un tipo de datos simple; FamilyType requiere una categoria de familia y no esta admitido aqui.");
        return type;
    }

    private static Guid DefinitionGuid(Dictionary<string, object> args)
    {
        if (!Guid.TryParse(args.Text("guid"), out var guid) || guid == Guid.Empty)
            throw new ToolException("INVALID_GUID", "Se requiere un GUID de definicion estable no vacio.");
        return guid;
    }

    // All API calls are on Revit's main thread. Never change the user's shared parameter file.
    private static T WithExternalDefinition<T>(UIApplication app, Dictionary<string, object> args, Func<ExternalDefinition, T> action)
    {
        string previous = app.Application.SharedParametersFilename;
        string temporary = Path.Combine(Path.GetTempPath(), "RevitMcp-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(temporary, "# MCP temporary shared parameters\r\n*META\tVERSION\tMINVERSION\r\nMETA\t2\t1\r\n*GROUP\tID\tNAME\r\n*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n");
            app.Application.SharedParametersFilename = temporary;
            var file = app.Application.OpenSharedParameterFile() ?? throw new ToolException("DEFINITION_FILE_FAILED", "No se pudo abrir el archivo propio de definiciones.");
            var group = file.Groups.Create("RevitMcp");
            using (var options = new ExternalDefinitionCreationOptions(args.Text("name"), ParameterTypeArg(args)))
            {
                options.GUID = DefinitionGuid(args); options.Description = args.Text("description");
                options.Visible = true; options.UserModifiable = true;
                return action((ExternalDefinition)group.Definitions.Create(options));
            }
        }
        finally
        {
            try { app.Application.SharedParametersFilename = previous; }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    private static CategorySet ParameterCategories(UIApplication app, Document doc, Dictionary<string, object> args)
    {
        var set = app.Application.Create.NewCategorySet();
        foreach (string value in args.Array("categories").Cast<string>())
        {
            var category = Category.GetCategory(doc, EnumArg<BuiltInCategory>(value));
            if (category == null || !category.AllowsBoundParameters) throw new ToolException("CATEGORY_CANNOT_BIND", "La categoria no admite parametros: " + value);
            set.Insert(category);
        }
        if (set.IsEmpty) throw new ToolException("CATEGORY_REQUIRED", "Se requiere al menos una categoria.");
        return set;
    }

    private static void BindDefinition(UIApplication app, Document doc, Definition definition, CategorySet categories, bool instance, BuiltInParameterGroup group)
    {
        var existing = doc.ParameterBindings.get_Item(definition) as ElementBinding;
        if (existing != null)
        {
            if ((existing is InstanceBinding) != instance) throw new ToolException("BINDING_KIND_CONFLICT", "No se cambia tipo/ejemplar de una vinculacion existente; podria perder valores.");
            foreach (Category category in existing.Categories) categories.Insert(category);
        }
        Binding binding = instance ? (Binding)app.Application.Create.NewInstanceBinding(categories) : app.Application.Create.NewTypeBinding(categories);
        bool ok = existing == null ? doc.ParameterBindings.Insert(definition, binding, group) : doc.ParameterBindings.ReInsert(definition, binding, group);
        if (!ok) throw new ToolException("BINDING_FAILED", "Revit rechazo la vinculacion del parametro.");
    }

    private bool TryParameters(UIApplication app, Document doc, Dictionary<string, object> args, BridgeRequest request, out object? result)
    {
        result = null; string op = request.Operation;
        if (!(new[] { "list_project_parameters", "create_project_parameter", "create_shared_parameter", "bind_project_parameter" }).Contains(op)) return false;
        if (doc.IsFamilyDocument) throw new ToolException("PROJECT_REQUIRED", "Usa las herramientas de parametros de familia en un documento RFA.");
        if (op == "list_project_parameters")
        {
            var bindings = new List<object>();
            var iterator = doc.ParameterBindings.ForwardIterator(); iterator.Reset();
            while (iterator.MoveNext())
            {
                var def = iterator.Key; var binding = iterator.Current as ElementBinding;
                bindings.Add(new { name = def.Name, parameterId = (def as InternalDefinition)?.Id.IntegerValue, dataType = def.ParameterType.ToString(), group = def.ParameterGroup.ToString(),
                    isInstance = binding is InstanceBinding, categories = binding?.Categories.Cast<Category>().Select(c => new { categoryId = c.Id.IntegerValue, name = c.Name }).ToArray() });
                if (bindings.Count > 500) throw new ToolException("RESULT_LIMIT", "Mas de 500 vinculaciones; reduce el proyecto de consulta.");
            }
            using (var collector = new FilteredElementCollector(doc))
            {
                var shared = collector.OfClass(typeof(SharedParameterElement)).Cast<SharedParameterElement>().Take(501).ToList();
                if (shared.Count > 500) throw new ToolException("RESULT_LIMIT", "Mas de 500 definiciones compartidas.");
                result = new { revision = sessions.Get(doc).Revision, bindings, sharedParameters = shared.Select(p => new { parameterId = p.Id.IntegerValue, name = p.Name, guid = p.GuidValue.ToString(), dataType = p.GetDefinition().ParameterType.ToString() }).ToArray() };
            }
            return true;
        }
        var group = EnumArg<BuiltInParameterGroup>(args.Text("group", "PG_DATA"));
        CategorySet? categories = op == "create_shared_parameter" ? null : ParameterCategories(app, doc, args);
        if (op == "bind_project_parameter")
        {
            var shared = Need<SharedParameterElement>(doc, args.Integer("parameterId"));
            var prior = doc.ParameterBindings.get_Item(shared.GetDefinition());
            if (prior != null && (prior is InstanceBinding) != args.Boolean("isInstance")) throw new ToolException("BINDING_KIND_CONFLICT", "Vinculacion existente de otro tipo.");
            result = Transactional(doc, args, request, args, () => {
                BindDefinition(app, doc, shared.GetDefinition(), categories!, args.Boolean("isInstance"), group);
                return new { parameterId = shared.Id.IntegerValue, guid = shared.GuidValue.ToString(), bound = true };
            }); return true;
        }
        var guid = DefinitionGuid(args); var type = ParameterTypeArg(args);
        if (string.IsNullOrWhiteSpace(args.Text("name"))) throw new ToolException("INVALID_NAME", "El nombre no puede estar vacio.");
        var existingShared = SharedParameterElement.Lookup(doc, guid);
        if (existingShared != null) throw new ToolException("PARAMETER_EXISTS", "El GUID ya existe. Usa bind_project_parameter para vincularlo.");
        using (var collector = new FilteredElementCollector(doc))
            if (collector.OfClass(typeof(ParameterElement)).Any(p => p.Name == args.Text("name"))) throw new ToolException("PARAMETER_NAME_EXISTS", "Ya existe un parametro con ese nombre.");
        result = Transactional(doc, args, request, new { name = args.Text("name"), guid = guid.ToString(), dataType = type.ToString(), shared = true, bind = categories != null, isInstance = args.Boolean("isInstance"), categories = args.ContainsKey("categories") ? args["categories"] : null }, () =>
            WithExternalDefinition(app, args, definition => {
                var parameter = SharedParameterElement.Create(doc, definition);
                if (categories != null) BindDefinition(app, doc, parameter.GetDefinition(), categories, args.Boolean("isInstance"), group);
                return (object)new { parameterId = parameter.Id.IntegerValue, guid = parameter.GuidValue.ToString(), name = parameter.Name, shared = true, bound = categories != null };
            }));
        return true;
    }
}
