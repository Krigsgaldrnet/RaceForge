namespace RaceForge.Studio.Formats;

/// <summary>
/// Key-bone ids used by wow.export's bone mapper. An id that is not in this table has no name here.
/// </summary>
public static class KeyBoneNames
{
    private static readonly Dictionary<int, string> ById = new()
    {
        [0] = "ArmL",
        [1] = "ArmR",
        [2] = "ShoulderL",
        [3] = "ShoulderR",
        [4] = "SpineLow",
        [5] = "Waist",
        [6] = "Head",
        [7] = "Jaw",
        [8] = "IndexFingerR",
        [9] = "MiddleFingerR",
        [10] = "PinkyFingerR",
        [11] = "RingFingerR",
        [12] = "ThumbR",
        [13] = "IndexFingerL",
        [14] = "MiddleFingerL",
        [15] = "PinkyFingerL",
        [16] = "RingFingerL",
        [17] = "ThumbL",
        [18] = "$BTH",
        [19] = "$CSR",
        [20] = "$CSL",
        [21] = "_Breath",
        [22] = "_Name",
        [23] = "_NameMount",
        [24] = "$CHD",
        [25] = "$CCH",
        [26] = "Root",
        [27] = "Wheel1",
        [28] = "Wheel2",
        [29] = "Wheel3",
        [30] = "Wheel4",
        [31] = "Wheel5",
        [32] = "Wheel6",
        [33] = "Wheel7",
        [34] = "Wheel8",
        [35] = "FaceAttenuation",
        [36] = "EXP_C1_Cape1",
        [37] = "EXP_C1_Cape2",
        [38] = "EXP_C1_Cape3",
        [39] = "EXP_C1_Cape4",
        [40] = "EXP_C1_Cape5",
        [41] = "EXP_C1_Tail1",
        [42] = "EXP_C1_Tail2",
        [43] = "EXP_C1_LoinBk1",
        [44] = "EXP_C1_LoinBk2",
        [45] = "EXP_C1_LoinBk3",
        [48] = "EXP_C1_Spine2",
        [49] = "EXP_C1_Neck1",
        [50] = "EXP_C1_Neck2",
        [51] = "EXP_C1_Pelvis1",
        [52] = "Buckle",
        [53] = "Chest",
        [54] = "Main",
        [55] = "EXP_R1_Leg1Twist1",
        [56] = "EXP_L1_Leg1Twist1",
        [57] = "EXP_R1_Leg2Twist1",
        [58] = "EXP_L1_Leg2Twist1",
        [59] = "FootL",
        [60] = "FootR",
        [61] = "ElbowR",
        [62] = "ElbowL",
        [63] = "EXP_L1_Shield1",
        [64] = "HandR",
        [65] = "HandL",
        [66] = "WeaponR",
        [67] = "WeaponL",
        [68] = "SpellHandL",
        [69] = "SpellHandR",
        [70] = "EXP_R1_Leg1Twist3",
        [71] = "EXP_L1_Leg1Twist3",
        [72] = "EXP_R1_Arm1Twist2",
        [73] = "EXP_L1_Arm1Twist2",
        [74] = "EXP_R1_Arm1Twist3",
        [75] = "EXP_L1_Arm1Twist3",
        [76] = "EXP_R1_Arm2Twist2",
        [77] = "EXP_L1_Arm2Twist2",
        [78] = "EXP_R1_Arm2Twist3",
        [79] = "EXP_L1_Arm2Twist3",
        [80] = "ForearmR",
        [81] = "ForearmL",
        [82] = "EXP_R1_Arm1Twist1",
        [83] = "EXP_L1_Arm1Twist1",
        [84] = "EXP_R1_Arm2Twist1",
        [85] = "EXP_L1_Arm2Twist1"
    };

    public static string? Name(int keyBoneId) =>
        ById.TryGetValue(keyBoneId, out var name) ? name : null;

    public static int? IdFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var trimmed = name.Trim();
        foreach (var pair in ById)
        {
            if (pair.Value.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }
        return null;
    }
}
