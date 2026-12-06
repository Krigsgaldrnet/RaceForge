using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public static class ModelFiles
{
    /// <summary>Opens the WoW client from Settings when it is not open yet, so game paths can be read. Runs on a worker thread.</summary>
    public static (bool Ok, string Message) EnsureCasc(StudioSession session)
    {
        if (session.Casc.CanExtract)
            return (true, "");
        var install = CascLocalService.ResolveInstall(session.Settings.Current.WowClientPath);
        if (install is null)
            return (false, "No WoW client was found (a retail folder with .build.info, or a client with .MPQ files in Data). Set the WoW client in Settings.");
        var opened = session.Casc.Open(install);
        if (!opened.Opened)
            return (false, opened.Message);
        if (session.Casc.IsMpqClient)
            return (true, "");
        var root = session.Casc.Extract(".root");
        if (!root.Ok || root.CachePath is null)
            return (false, root.Message);
        session.Casc.RememberRoot(File.ReadAllBytes(root.CachePath));
        return (true, "");
    }

    /// <summary>Every named model in the WoW client. Read once and kept on the session. Runs on a worker thread.</summary>
    public static (bool Ok, string Message, IReadOnlyList<CascFileEntry> Files) CascModelList(StudioSession session)
    {
        if (session.CascModels.Count > 0)
            return (true, "", session.CascModels);
        var ready = EnsureCasc(session);
        if (!ready.Ok)
            return (false, ready.Message, []);
        if (session.Casc.IsMpqClient)
        {
            session.CascModels = session.Casc.MpqModels;
            return (session.CascModels.Count > 0, "", session.CascModels);
        }
        var listfile = WoWListfile.Find();
        if (listfile is null)
            return (false, "No listfile.txt was found, so game model names are not known. Put one next to RaceForge.", []);
        var root = session.Casc.Extract(".root");
        if (!root.Ok || root.CachePath is null)
            return (false, root.Message, []);
        var listed = session.Casc.ModelsInRoot(WoWListfile.Models(listfile), File.ReadAllBytes(root.CachePath));
        if (listed.Files.Count > 0)
            session.CascModels = listed.Files;
        return (listed.Files.Count > 0, listed.Message, listed.Files);
    }

    /// <summary>The retail game path for a model named the 3.3.5 way, such as Character\Worgen\Male\WorgenMale.mdx.</summary>
    public static string RetailModelPath(string name)
    {
        var path = name.Trim().Replace('\\', '/').ToLowerInvariant();
        return path.EndsWith(".mdx", StringComparison.Ordinal) ? path[..^4] + ".m2" : path;
    }

    public static string SkinName(string modelName)
    {
        var slash = modelName.LastIndexOfAny(['\\', '/']);
        var ext = modelName.LastIndexOf('.');
        if (ext < 0 || ext < slash)
            return modelName + "00.skin";
        return modelName[..ext] + "00.skin";
    }

    public static (bool Ok, string Message, string? ObjPath) ExportObj(string modelPath)
    {
        var parsed = M2Parser.Parse(modelPath);
        if (!parsed.Ok || parsed.Mesh is null)
            return (false, parsed.Message + " No OBJ file was written.", null);
        var objPath = Path.ChangeExtension(modelPath, ".obj");
        return ObjFile.Write(parsed.Mesh, objPath);
    }

    public static (bool Ok, string Message, string? ModelPath) OpenCasc(CascLocalService casc, string name)
    {
        var extracted = casc.Extract(name);
        if (!extracted.Ok || extracted.CachePath is null)
            return (false, extracted.Message, null);
        var skin = casc.Extract(SkinName(name));
        if (!skin.Ok)
        {
            var skinId = M2Parser.FirstSkinFileDataId(extracted.CachePath);
            if (skinId is uint id)
                skin = casc.ExtractFileData(id, SkinName(name));
        }
        var skinNote = skin.Ok
            ? $" Skin extracted to {skin.CachePath}."
            : " The sibling 00.skin was not in this client.";
        var blpName = Path.ChangeExtension(name, ".blp");
        var textureNote = "";
        if (!string.Equals(blpName, name, StringComparison.OrdinalIgnoreCase))
        {
            var blp = casc.Extract(blpName);
            if (!blp.Ok)
            {
                var textureId = M2Parser.FirstTextureFileDataId(extracted.CachePath);
                if (textureId is uint texture)
                    blp = casc.ExtractFileData(texture, blpName);
            }
            textureNote = blp.Ok
                ? $" Texture extracted to {blp.CachePath}."
                : " No texture from this model was in the local archives.";
        }
        return (true, extracted.Message + skinNote + textureNote, extracted.CachePath);
    }

    public static (bool Ok, string Message, string? ModelPath) OpenMpq(string archivePath, string name)
    {
        var extracted = MpqArchiveReader.Materialize(archivePath, name);
        if (!extracted.Ok || extracted.CachePath is null)
            return (false, extracted.Message, null);
        var extension = Path.GetExtension(name);
        if (!extension.Equals(".m2", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase))
            return (true, extracted.Message, extracted.CachePath);
        var skin = MpqArchiveReader.Materialize(archivePath, SkinName(name));
        var skinNote = skin.Ok
            ? $" Skin extracted to {skin.CachePath}."
            : " The sibling 00.skin was not in the archive.";
        return (true, extracted.Message + skinNote, extracted.CachePath);
    }
}
