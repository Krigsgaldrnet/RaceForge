using System.Numerics;
using System.Text.Json;

namespace RaceForge.Studio.Formats;

public sealed class SkeletonMark
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public int ParentId { get; set; } = -1;
    /// <summary>A model bone this point hangs from, when it hangs from a bone instead of another point.</summary>
    public int ParentBone { get; set; } = -1;

    public Vector3 Position => new(X, Y, Z);

    public override string ToString() => ParentId < 0
        ? $"{Name}  {X:0.###}, {Y:0.###}, {Z:0.###}"
        : $"{Name}  {X:0.###}, {Y:0.###}, {Z:0.###}  parent {ParentId}";
}

/// <summary>
/// Extra points the user places on the skeleton. They are stored in the project.
/// On an OBJ or STL they become bones when that file is written as an M2.
/// On an M2 they stay markers and are not written back into that file.
/// </summary>
public static class SkeletonMarks
{
    public const string RelativePath = "Animations/skeleton-points.json";

    public static List<SkeletonMark> Load(string? projectDirectory, string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || string.IsNullOrWhiteSpace(modelPath))
            return [];
        var path = Path.Combine(projectDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
            return [];
        try
        {
            var document = JsonSerializer.Deserialize<MarkFile>(File.ReadAllText(path));
            if (document?.Model != Path.GetFullPath(modelPath) || document.Points is null)
                return [];
            return document.Points;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string? Save(string? projectDirectory, string modelPath, IReadOnlyList<SkeletonMark> points)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return null;
        var path = Path.Combine(projectDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (points.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return path;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var document = new MarkFile
        {
            Model = Path.GetFullPath(modelPath),
            Points = points.ToList()
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public static float[] Lines(IReadOnlyList<ModelBone> bones, IReadOnlyList<Vector3> joints, IReadOnlyList<Vector3> marks)
    {
        var values = new List<float>();
        for (var i = 0; i < bones.Count && i < joints.Count; i++)
        {
            var parent = bones[i].ParentIndex;
            if (parent < 0 || parent >= joints.Count || parent == i)
                continue;
            Add(values, joints[parent], joints[i]);
        }
        foreach (var mark in marks)
        {
            var p = mark;
            Add(values, p + new Vector3(-0.04f, 0, 0), p + new Vector3(0.04f, 0, 0));
            Add(values, p + new Vector3(0, -0.04f, 0), p + new Vector3(0, 0.04f, 0));
            Add(values, p + new Vector3(0, 0, -0.04f), p + new Vector3(0, 0, 0.04f));
        }
        return values.ToArray();
    }

    public static float[] Links(IReadOnlyList<SkeletonMark> marks)
    {
        var values = new List<float>();
        var byId = new Dictionary<int, SkeletonMark>();
        foreach (var mark in marks)
            byId[mark.Id] = mark;
        foreach (var mark in marks)
        {
            if (mark.ParentId < 0 || !byId.TryGetValue(mark.ParentId, out var parent) || parent.Id == mark.Id)
                continue;
            Add(values, parent.Position, mark.Position);
        }
        return values.ToArray();
    }

    private static void Add(List<float> values, Vector3 a, Vector3 b)
    {
        values.Add(a.X);
        values.Add(a.Y);
        values.Add(a.Z);
        values.Add(0);
        values.Add(0);
        values.Add(1);
        values.Add(b.X);
        values.Add(b.Y);
        values.Add(b.Z);
        values.Add(0);
        values.Add(0);
        values.Add(1);
    }

    private sealed class MarkFile
    {
        public string? Model { get; set; }
        public List<SkeletonMark>? Points { get; set; }
    }
}
