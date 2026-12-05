using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public static class FileDrop
{
    public static void Accept(StudioSession session, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            session.Log.Warn("The drop had no files.");
            return;
        }
        string? model = null;
        string? table = null;
        string? archive = null;
        string? texture = null;
        foreach (var path in paths)
        {
            var extension = Path.GetExtension(path);
            if (extension.Equals(".m2", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".obj", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
                model ??= path;
            else if (extension.Equals(".dbc", StringComparison.OrdinalIgnoreCase) || extension.Equals(".db2", StringComparison.OrdinalIgnoreCase))
                table ??= path;
            else if (extension.Equals(".mpq", StringComparison.OrdinalIgnoreCase))
                archive ??= path;
            else if (extension.Equals(".blp", StringComparison.OrdinalIgnoreCase))
                texture ??= path;
        }
        if (model is not null)
        {
            session.Selection.Select(new SelectionState
            {
                Kind = SelectionKind.Path,
                Title = Path.GetFileName(model),
                FullPath = model
            });
            session.Log.Info("Dropped " + model);
            return;
        }
        if (texture is not null)
        {
            var decoded = BlpImage.Decode(texture);
            session.Selection.Select(Describe(texture, decoded.Message, [("Decode", decoded.Message)]));
            session.Log.Info(decoded.Message);
            return;
        }
        if (table is not null)
        {
            var dbc = DbcTable.Read(table);
            session.Selection.Select(Describe(table, dbc.Message, dbc.Rows));
            session.Log.Info(dbc.Message);
            return;
        }
        if (archive is not null)
        {
            var mpq = MpqArchiveReader.Read(archive);
            session.Selection.Select(Describe(archive, mpq.Message, mpq.Rows));
            session.RequestOpenMpq(archive);
            session.Log.Info(mpq.Message);
            return;
        }
        session.Log.Warn("Dropped files were not an .m2, .obj, .stl, .blp, .dbc, .db2, or .mpq. Nothing was opened.");
    }

    private static SelectionState Describe(string path, string message, IReadOnlyList<(string Label, string Value)> rows)
    {
        var fields = new List<PropertyField> { new("File", path), new("Result", message) };
        foreach (var row in rows)
            fields.Add(new PropertyField(row.Label, row.Value));
        return new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(path),
            FullPath = path,
            Fields = fields
        };
    }
}
