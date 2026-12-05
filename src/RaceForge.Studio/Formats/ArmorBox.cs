using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// A box the armor tab can draw for a paperdoll slot when no item model is loaded.
/// The path token is stored in the project. It is not a file and not a client item.
/// </summary>
public static class ArmorBox
{
    public const string PathToken = "raceforge:box";

    public static ModelMesh Mesh { get; } = Build();

    public static string Explain(string slotId) => slotId switch
    {
        "head" => "Head is the helmet. Sit it on the head. Draw a box, or load an .m2.",
        "neck" => "Neck is the necklace. It is a small piece at the throat.",
        "shoulder" => "Shoulder is the pauldrons. Place one piece on the shoulder line.",
        "shirt" => "Shirt sits under the chest piece.",
        "chest" => "Chest is the breastplate or robe. Scale it to the torso.",
        "waist" => "Waist is the belt.",
        "legs" => "Legs are the pants or leg plates.",
        "feet" => "Feet are the boots.",
        "wrist" => "Wrist is the bracer.",
        "hands" => "Hands are the gloves.",
        "finger1" => "Finger 1 is a ring. Use a small scale.",
        "finger2" => "Finger 2 is the second ring.",
        "trinket1" => "Trinket 1 has no fixed place on the body. Put it where you want it seen.",
        "trinket2" => "Trinket 2 is the second trinket.",
        "back" => "Back is the cloak.",
        "mainhand" => "Main hand is the weapon in the right hand. A turn on later frames can swing it.",
        "offhand" => "Off hand is the shield or second weapon.",
        "ranged" => "Ranged is the bow or gun.",
        "tabard" => "Tabard hangs on the chest, over the shirt.",
        _ => "This slot is one paperdoll piece. Move it with the numbers, or draw a box."
    };

    private static ModelMesh Build()
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var indices = new List<uint>();
        AddFace(positions, normals, indices, new Vector3(1, 0, 0), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f));
        AddFace(positions, normals, indices, new Vector3(-1, 0, 0), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f));
        AddFace(positions, normals, indices, new Vector3(0, 1, 0), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(-0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, -0.5f));
        AddFace(positions, normals, indices, new Vector3(0, -1, 0), new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, 0.5f));
        AddFace(positions, normals, indices, new Vector3(0, 0, 1), new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f), new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f));
        AddFace(positions, normals, indices, new Vector3(0, 0, -1), new Vector3(0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f));
        var count = positions.Count / 3;
        return new ModelMesh
        {
            SourcePath = PathToken,
            SkinPath = PathToken,
            Name = "Armor box",
            Version = 0,
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            Indices = indices.ToArray(),
            BoundsMin = new Vector3(-0.5f, -0.5f, -0.5f),
            BoundsMax = new Vector3(0.5f, 0.5f, 0.5f),
            Sequences = [],
            Bones = [],
            Uvs = new float[count * 2],
            BoneWeights = new byte[count * 4],
            BoneIndices = new byte[count * 4],
            Notes = ["A box drawn for this armor slot. It is not an item from the client."]
        };
    }

    private static void AddFace(List<float> positions, List<float> normals, List<uint> indices, Vector3 normal, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var start = (uint)(positions.Count / 3);
        foreach (var corner in new[] { a, b, c, d })
        {
            positions.Add(corner.X);
            positions.Add(corner.Y);
            positions.Add(corner.Z);
            normals.Add(normal.X);
            normals.Add(normal.Y);
            normals.Add(normal.Z);
        }
        indices.Add(start);
        indices.Add(start + 1);
        indices.Add(start + 2);
        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 3);
    }
}
