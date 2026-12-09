using System.Text.Json.Nodes;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

/// <summary>
/// Copies a model or a texture the user already has into the open race project.
/// </summary>
public static class RaceBody
{
    public static OperationResult UseAsBody(StudioSession session, string sourcePath, bool female, bool hd = false)
    {
        if (!File.Exists(sourcePath))
            return new OperationResult(false, $"That model is not on disk: {sourcePath}");
        var extension = Path.GetExtension(sourcePath);
        if (extension.Equals(".mdx", StringComparison.OrdinalIgnoreCase))
            return new OperationResult(false, "Warcraft III MDX is not an MD20 model. Choose an .m2, .obj, or .stl.");

        var ensured = EnsureProject(session, Path.GetFileNameWithoutExtension(sourcePath));
        if (!ensured.Ok || session.Projects.DirectoryPath is null)
            return ensured.Ok ? new OperationResult(false, "The project folder is not open.") : ensured;

        var folderName = (female ? "Female" : "Male") + (hd ? "Hd" : "");
        var folder = Path.Combine(session.Projects.DirectoryPath, "Models", folderName);
        string model;
        string skinNote;
        if (extension.Equals(".m2", StringComparison.OrdinalIgnoreCase))
        {
            model = CopyInto(sourcePath, folder);
            var skinSource = M2Parser.SkinPathFor(sourcePath, 0);
            if (File.Exists(skinSource))
            {
                CopyInto(skinSource, folder);
                skinNote = $"{Path.GetFileName(skinSource)} was copied beside it.";
            }
            else
                skinNote = $"No sibling {Path.GetFileName(skinSource)} was on disk, so the viewport has no triangles until that skin is beside the model.";
            var blpSource = Path.ChangeExtension(sourcePath, ".blp");
            if (File.Exists(blpSource))
                CopyInto(blpSource, folder);
            // Textures kept beside the model (name.txid3.blp, from Swap parts) and its .anim files go with it.
            var stem = Path.GetFileNameWithoutExtension(sourcePath);
            var companions = Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(sourcePath))!, stem + "*")
                .Where(file => Path.GetFileName(file).StartsWith(stem + ".txid", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var file in companions)
                CopyInto(file, folder);
            if (companions.Count > 0)
                skinNote += $" {companions.Count} texture and animation file(s) beside it went too.";
        }
        else if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase) || extension.Equals(".stl", StringComparison.OrdinalIgnoreCase))
        {
            var read = MeshImport.Read(sourcePath);
            if (!read.Ok || read.Mesh is null)
                return new OperationResult(false, read.Message);
            var marks = SkeletonMarks.Load(session.Projects.DirectoryPath, sourcePath);
            var bones = WowModelWriter.FromMarks(marks, read.Mesh.Positions, out var boneNote);
            if (bones is null)
                return new OperationResult(false, boneNote);
            var written = WowModelWriter.Write(
                folder,
                Path.GetFileNameWithoutExtension(sourcePath),
                Path.GetFileNameWithoutExtension(sourcePath),
                read.Mesh.Positions,
                read.Mesh.Normals,
                read.Mesh.Uvs,
                read.Mesh.Indices,
                bones);
            if (!written.Ok || written.ModelPath is null)
                return new OperationResult(false, written.Message);
            model = written.ModelPath;
            if (marks.Count > 0)
                SkeletonMarks.Save(session.Projects.DirectoryPath, model, marks);
            skinNote = read.Message + " " + boneNote + " " + written.Message;
        }
        else
            return new OperationResult(false, "Choose an .m2, .obj, or .stl. FBX, glTF, and Blender files are not read. Nothing was written.");

        var race = OpenOrCreateRace(session.Projects.DirectoryPath, Path.GetFileNameWithoutExtension(sourcePath));
        if (!race.IsLoaded)
            return new OperationResult(false, race.LastError ?? "Metadata/race.json could not be stored.");
        var field = female
            ? hd ? "femaleModelHd" : "femaleModel"
            : hd ? "maleModelHd" : "maleModel";
        if (race.Get(field) != model)
            race.SetField(field, model);
        var detail = hd ? ProjectRace.DetailHd : ProjectRace.DetailSd;
        if (!race.Get("modelDetail").Equals(detail, StringComparison.OrdinalIgnoreCase))
            race.SetField("modelDetail", detail);
        if (race.Get("name").Length == 0)
            race.SetField("name", Path.GetFileNameWithoutExtension(sourcePath));

        session.Projects.IndexAssets();
        session.Selection.Select(new SelectionState
        {
            Kind = SelectionKind.Path,
            Title = Path.GetFileName(model),
            FullPath = model
        });
        session.NotifyRaceFileChanged();
        var which = (female ? "female" : "male") + (hd ? " HD" : " SD");
        return new OperationResult(true, $"{Path.GetFileName(model)} is the {which} body in {folder}. {skinNote}");
    }

    public static OperationResult ImportTexture(StudioSession session, string sourcePath, string? loadedModel)
    {
        if (!File.Exists(sourcePath))
            return new OperationResult(false, $"That texture is not on disk: {sourcePath}");
        var ensured = EnsureProject(session, Path.GetFileNameWithoutExtension(sourcePath));
        if (!ensured.Ok || session.Projects.DirectoryPath is null)
            return ensured.Ok ? new OperationResult(false, "The project folder is not open.") : ensured;

        var extension = Path.GetExtension(sourcePath);
        string produced;
        if (extension.Equals(".blp", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = BlpImage.Decode(sourcePath);
            if (!decoded.Ok)
                return new OperationResult(false, decoded.Message + " No texture was copied.");
            produced = CopyInto(sourcePath, Path.Combine(session.Projects.DirectoryPath, "Textures"));
        }
        else if (extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) || extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            var image = ImageFile.Read(sourcePath);
            if (!image.Ok || image.Rgba is null)
                return new OperationResult(false, image.Message + " No BLP was written.");
            produced = Path.Combine(session.Projects.DirectoryPath, "Textures", Path.GetFileNameWithoutExtension(sourcePath) + ".blp");
            BlpImage.WriteFromRgba(produced, image.Width, image.Height, image.Rgba);
            var check = BlpImage.Decode(produced);
            if (!check.Ok)
            {
                File.Delete(produced);
                return new OperationResult(false, check.Message + " No BLP was written.");
            }
        }
        else
            return new OperationResult(false, "Choose a .blp, .bmp, or .png. Nothing was written.");

        var beside = "";
        if (!string.IsNullOrWhiteSpace(loadedModel)
            && File.Exists(loadedModel)
            && IsUnder(loadedModel, session.Projects.DirectoryPath))
        {
            var target = Path.ChangeExtension(loadedModel, ".blp");
            File.Copy(produced, target, overwrite: true);
            beside = $" It is also beside {Path.GetFileName(loadedModel)}, which is the file the viewport samples.";
            session.RequestReloadModel();
        }
        else if (!string.IsNullOrWhiteSpace(loadedModel))
            beside = " The open model is outside this project, so the BLP was not written next to that file. Use as male body or Use as female body first, then import the texture again.";

        session.Projects.IndexAssets();
        return new OperationResult(true, $"{Path.GetFileName(produced)} is in Textures.{beside} Colors with more than the 256-color palette are quantized. Alpha is not stored.");
    }

    private static OperationResult EnsureProject(StudioSession session, string suggestedName)
    {
        if (session.Projects.DirectoryPath is not null)
            return new OperationResult(true, session.Projects.DirectoryPath);
        var parent = session.Settings.Current.ProjectsDirectory;
        if (string.IsNullOrWhiteSpace(parent))
            parent = Path.Combine(AppPaths.Root, "projects");
        Directory.CreateDirectory(parent);
        var name = Sanitize(suggestedName);
        if (name.Length == 0)
            name = "Race";
        var candidate = name;
        var suffix = 2;
        while (true)
        {
            var directory = Path.Combine(parent, candidate);
            var projectFile = Path.Combine(directory, ProjectService.ProjectFileName);
            if (!File.Exists(projectFile) && (!Directory.Exists(directory) || !Directory.EnumerateFileSystemEntries(directory).Any()))
                break;
            candidate = name + "-" + suffix.ToString();
            suffix++;
        }
        return session.Projects.Create(candidate, parent, null, "Created from " + suggestedName + ".");
    }

    private static ProjectRace OpenOrCreateRace(string projectDirectory, string fallbackName)
    {
        var race = ProjectRace.Open(projectDirectory);
        if (race.IsLoaded)
            return race;
        if (race.LastError is not null)
            return race;
        return ProjectRace.Import(projectDirectory, new JsonObject
        {
            ["packageKey"] = "local-model",
            ["name"] = fallbackName,
            ["maleModel"] = "",
            ["femaleModel"] = ""
        }.ToJsonString());
    }

    private static string CopyInto(string source, string directory)
    {
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, Path.GetFileName(source));
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            File.Copy(source, destination, overwrite: true);
        return destination;
    }

    private static bool IsUnder(string file, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(file);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(character => invalid.Contains(character) ? '-' : character).ToArray()).Trim();
        return cleaned;
    }
}
