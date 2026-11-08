using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace RevitMcp.Addin;

internal sealed class DocumentSessions
{
    private readonly List<Session> sessions = new List<Session>();

    public Session Get(Document document)
    {
        sessions.RemoveAll(s => !s.Document.IsValidObject);
        var found = sessions.FirstOrDefault(s => s.Document.Equals(document));
        if (found != null) return found;
        found = new Session(document);
        sessions.Add(found);
        return found;
    }

    public Document Resolve(Autodesk.Revit.ApplicationServices.Application application, string id)
    {
        foreach (Document document in application.Documents)
            if (Get(document).Id == id) return document;
        throw new ToolException("DOCUMENT_NOT_FOUND", "El documento no está abierto en esta sesión. Ejecuta list_documents de nuevo.");
    }

    public void Changed(Document document) => Get(document).Revision++;

    internal sealed class Session
    {
        public Session(Document document) { Document = document; }
        public Document Document { get; }
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public int Revision { get; set; }
    }
}
