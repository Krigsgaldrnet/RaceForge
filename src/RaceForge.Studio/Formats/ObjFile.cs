using System.Globalization;
using System.Text;

namespace RaceForge.Studio.Formats;

public static class ObjFile
{
    public static (bool Ok, string Message, string? Path) Write(ModelMesh mesh, string path, float[]? positions = null, float[]? normals = null, uint[]? indices = null)
    {
        var posed = positions is not null || normals is not null || indices is not null;
        var pos = positions ?? mesh.Positions;
        var nrm = normals ?? mesh.Normals;
        var idx = indices ?? mesh.Indices;
        if (pos.Length != mesh.Positions.Length || pos.Length < 3 || idx.Length < 3)
            return (false, "The mesh has no triangles. No OBJ file was written.", null);
        var text = new StringBuilder();
        text.Append(posed
            ? "# RaceForge Studio OBJ. Positions are the vertices on screen. Hidden parts are omitted. The source model was not rewritten.\n"
            : "# RaceForge Studio OBJ. Positions stay Z-up, as stored in the M2. Draw-time edits are not applied.\n");
        for (var i = 0; i < mesh.VertexCount; i++)
        {
            text.Append("v ")
                .Append(Num(pos[i * 3])).Append(' ')
                .Append(Num(pos[i * 3 + 1])).Append(' ')
                .Append(Num(pos[i * 3 + 2])).Append('\n');
        }
        var hasUv = mesh.Uvs.Length >= mesh.VertexCount * 2;
        if (hasUv)
        {
            for (var i = 0; i < mesh.VertexCount; i++)
                text.Append("vt ").Append(Num(mesh.Uvs[i * 2])).Append(' ').Append(Num(mesh.Uvs[i * 2 + 1])).Append('\n');
        }
        var hasNormal = nrm.Length >= mesh.VertexCount * 3;
        if (hasNormal)
        {
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                text.Append("vn ")
                    .Append(Num(nrm[i * 3])).Append(' ')
                    .Append(Num(nrm[i * 3 + 1])).Append(' ')
                    .Append(Num(nrm[i * 3 + 2])).Append('\n');
            }
        }
        for (var i = 0; i + 2 < idx.Length; i += 3)
        {
            text.Append("f");
            for (var corner = 0; corner < 3; corner++)
            {
                var index = idx[i + corner] + 1;
                text.Append(' ').Append(index.ToString(CultureInfo.InvariantCulture));
                if (hasUv || hasNormal)
                {
                    text.Append('/');
                    if (hasUv)
                        text.Append(index.ToString(CultureInfo.InvariantCulture));
                    if (hasNormal)
                        text.Append('/').Append(index.ToString(CultureInfo.InvariantCulture));
                }
            }
            text.Append('\n');
        }
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, text.ToString());
        return (true, $"Wrote {idx.Length / 3} triangles to {path}.", path);
    }

    private static string Num(float value) => value.ToString("G9", CultureInfo.InvariantCulture);
}
