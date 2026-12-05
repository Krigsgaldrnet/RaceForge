using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Finds where each 3D armor piece sits on a body: the model's own attach point first, then a named key bone,
/// then the body's shape in the rest pose (WoW models face +X, left is +Y, up is +Z).
/// </summary>
public static class AutoAttach
{
    public sealed record Spot(Vector3 Position, string Source);

    /// <summary>Slots that hold a 3D piece in the game, plus the belt buckle.</summary>
    public static IReadOnlyList<string> Slots { get; } =
    [
        "head", "shoulder", "shoulder-right", "back", "chest", "waist", "mainhand", "offhand", "ranged",
        "sheath-main", "sheath-off", "sheath-shield", "sheath-hip-left", "sheath-hip-right"
    ];

    private static string? KeyBoneFor(string slot) => slot switch
    {
        "head" => "Head",
        "shoulder" => "ShoulderL",
        "shoulder-right" => "ShoulderR",
        "waist" => "Waist",
        _ => null
    };

    public static Dictionary<string, Spot> Find(IReadOnlyList<ModelAttachment> attachments, IReadOnlyList<ModelBone> bones, float[] positions)
    {
        var found = new Dictionary<string, Spot>();
        var body = new Body(positions);
        foreach (var slot in Slots)
        {
            var id = M2Extras.AttachmentFor(slot);
            if (slot == "ranged") // bows and guns are held in the left hand
                id = 2;
            var attachment = id >= 0 ? attachments.FirstOrDefault(item => item.Id == id) : null;
            if (attachment is not null)
            {
                found[slot] = new Spot(attachment.Position, $"attach point \"{attachment.Name}\"");
                continue;
            }
            var key = KeyBoneFor(slot);
            var bone = key is null ? null : bones.FirstOrDefault(item => item.KeyName == key);
            if (bone is not null)
            {
                var place = bone.Pivot;
                if (slot == "head" && body.Ok)
                    place = new Vector3(place.X, place.Y, MathF.Max(place.Z, body.Band(0.9f, 1f, 0, 0).Z));
                found[slot] = new Spot(place, $"{key} bone");
                continue;
            }
            if (body.Ok && body.Guess(slot) is { } guess)
                found[slot] = new Spot(guess, "body shape");
        }
        return found;
    }

    private sealed class Body
    {
        private readonly float[] _p;
        private readonly Vector3 _min;
        private readonly Vector3 _max;

        public Body(float[] positions)
        {
            _p = positions;
            _min = new Vector3(float.MaxValue);
            _max = new Vector3(float.MinValue);
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                var v = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
                _min = Vector3.Min(_min, v);
                _max = Vector3.Max(_max, v);
            }
            Ok = positions.Length >= 9 && _max.Z > _min.Z;
        }

        public bool Ok { get; }

        private float Height => _max.Z - _min.Z;

        /// <summary>
        /// The middle of the vertices between two heights (shares of the body's height). side is +1 for the left
        /// half, -1 for the right, 0 for both; depth is +1 for the front-most, -1 for the back-most, 0 for the middle.
        /// </summary>
        public Vector3 Band(float low, float high, int side, int depth)
        {
            var z0 = _min.Z + Height * low;
            var z1 = _min.Z + Height * high;
            var picked = new List<Vector3>();
            for (var i = 0; i + 2 < _p.Length; i += 3)
            {
                var v = new Vector3(_p[i], _p[i + 1], _p[i + 2]);
                if (v.Z < z0 || v.Z > z1)
                    continue;
                if (side > 0 && v.Y <= 0 || side < 0 && v.Y >= 0)
                    continue;
                picked.Add(v);
            }
            if (picked.Count == 0)
                return new Vector3((_min.X + _max.X) / 2, 0, (z0 + z1) / 2);
            var middle = picked.Aggregate(Vector3.Zero, (sum, v) => sum + v) / picked.Count;
            if (side != 0)
            {
                // The outer edge of that side: the average of the widest tenth.
                var widest = picked.OrderByDescending(v => MathF.Abs(v.Y)).Take(Math.Max(1, picked.Count / 10)).ToList();
                middle.Y = widest.Average(v => v.Y);
            }
            if (depth != 0)
            {
                var edge = picked.OrderByDescending(v => v.X * depth).Take(Math.Max(1, picked.Count / 10)).ToList();
                middle.X = edge.Average(v => v.X);
            }
            return middle;
        }

        public Vector3? Guess(string slot) => slot switch
        {
            "head" => Band(0.9f, 1f, 0, 0),
            "shoulder" => Band(0.74f, 0.84f, 1, 0),
            "shoulder-right" => Band(0.74f, 0.84f, -1, 0),
            "chest" => Band(0.62f, 0.74f, 0, 1),
            "back" or "sheath-main" or "sheath-off" or "sheath-shield" => Band(0.6f, 0.78f, 0, -1),
            "waist" => Band(0.5f, 0.57f, 0, 1),
            "mainhand" or "ranged" => Band(0.4f, 0.56f, -1, 0),
            "offhand" => Band(0.4f, 0.56f, 1, 0),
            "sheath-hip-left" => Band(0.46f, 0.54f, 1, 0),
            "sheath-hip-right" => Band(0.46f, 0.54f, -1, 0),
            _ => null
        };
    }
}
