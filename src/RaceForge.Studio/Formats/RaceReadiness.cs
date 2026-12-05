namespace RaceForge.Studio.Formats;

/// <summary>
/// Reads the open project and names what is already stored and what is still missing.
/// It does not invent a name, a model, a spell, an animation id, or a ChrRaces column.
/// </summary>
public static class RaceReadiness
{
    public sealed record RaceCheck(string Title, string Detail, bool Done)
    {
        public string Mark => Done ? "Ready" : "Open";

        public string Text => $"{Title}: {Detail}";

        public override string ToString() => Text;
    }

    public static IReadOnlyList<RaceCheck> Check(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return
            [
                new RaceCheck("Project", "No project is open.", false)
            ];
        }

        var lines = new List<RaceCheck>();
        var race = ProjectRace.Open(projectDirectory);
        if (race.LastError is not null)
        {
            lines.Add(new RaceCheck("Race file", race.LastError, false));
            return lines;
        }
        if (!race.IsLoaded)
        {
            lines.Add(new RaceCheck("Race file", "No race is stored yet. Create a playable race, or open one from My Custom Races.", false));
            AddProjectPieces(lines, projectDirectory, maleSequences: null, sequenceLabel: "male model");
            return lines;
        }

        var name = race.Get("name");
        lines.Add(name.Length == 0
            ? new RaceCheck("Name", "Empty. Type the race name. It is not copied from another race.", false)
            : name.Equals("Unknown", StringComparison.Ordinal)
                ? new RaceCheck("Name", "Still Unknown.", false)
                : new RaceCheck("Name", name, true));

        var faction = race.Get("faction");
        lines.Add(faction.Length == 0
            ? new RaceCheck("Faction", "Empty.", false)
            : new RaceCheck("Faction", faction, true));

        if (!race.TryGet("raceId", out var raceId) || raceId.Length == 0)
            lines.Add(new RaceCheck("Race id", "Not stored.", false));
        else if (!int.TryParse(raceId, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
            lines.Add(new RaceCheck("Race id", "Not an integer, so it cannot be written.", false));
        else
            lines.Add(new RaceCheck("Race id", raceId, true));

        lines.Add(new RaceCheck("Model detail", race.DetailLabel, true));
        var male = ModelLine("Male model", race.Get("maleModel"), "Use as male body while editing SD, or type a path to a file that exists.");
        var female = ModelLine("Female model", race.Get("femaleModel"), "Use as female body while editing SD, or type a path to a file that exists.");
        var maleHd = OptionalModelLine("Male HD", race.Get("maleModelHd"));
        var femaleHd = OptionalModelLine("Female HD", race.Get("femaleModelHd"));
        lines.Add(male.Line);
        lines.Add(female.Line);
        lines.Add(maleHd.Line);
        lines.Add(femaleHd.Line);

        var missing = new List<string>();
        var built = ChrRacesDbc.TryBuild(race, missing);
        if (built is not null && missing.Count == 0)
            lines.Add(new RaceCheck("ChrRaces", "All 69 columns are stored. A row can be written.", true));
        else
        {
            var shown = string.Join(", ", missing.Take(6));
            var more = missing.Count > 6 ? $", and {missing.Count - 6} more" : "";
            lines.Add(new RaceCheck(
                "ChrRaces",
                $"{missing.Count} of {ChrRacesDbc.ColumnCount} columns are missing ({shown}{more}). No row is written, and missing numbers are not filled with 0.",
                false));
        }

        IReadOnlyList<AnimationSequence>? sequences = null;
        var sequencePath = "";
        var sequenceLabel = "male model";
        if (male.Exists && male.Path.EndsWith(".m2", StringComparison.OrdinalIgnoreCase))
            sequencePath = male.Path;
        else if (maleHd.Exists && maleHd.Path.EndsWith(".m2", StringComparison.OrdinalIgnoreCase))
        {
            sequencePath = maleHd.Path;
            sequenceLabel = "male HD model";
        }
        if (sequencePath.Length > 0)
        {
            var parsed = M2Parser.Parse(sequencePath);
            if (parsed.Mesh is null)
                lines.Add(new RaceCheck("Male sequences", parsed.Message, false));
            else
                sequences = parsed.Mesh.Sequences;
        }

        AddProjectPieces(lines, projectDirectory, sequences, sequenceLabel);
        return lines;
    }

    public static string Summary(IReadOnlyList<RaceCheck> lines)
    {
        var open = lines.Count(line => !line.Done);
        if (open == 0)
            return "Every listed step is already stored in the project. Nothing was invented.";
        var next = lines.First(line => !line.Done);
        return $"{open} steps are still open. Next: {next.Title}. Nothing on this list is invented.";
    }

    private static void AddProjectPieces(List<RaceCheck> lines, string projectDirectory, IReadOnlyList<AnimationSequence>? maleSequences, string sequenceLabel)
    {
        var animations = AnimationAssignmentHistory.Open(projectDirectory);
        if (animations.Blocked && animations.LastError is not null)
            lines.Add(new RaceCheck("Animations", animations.LastError, false));
        else
        {
            foreach (var slot in CharacterSlot.Essential)
            {
                var assigned = animations.Get(slot.Id);
                if (assigned is null)
                {
                    lines.Add(new RaceCheck(slot.Name, "Not assigned. Pick a sequence from a model. No idle, walk, or attack is invented.", false));
                    continue;
                }
                if (maleSequences is null)
                {
                    lines.Add(new RaceCheck(slot.Name, $"Assigned to animation id {assigned.Value}. The {sequenceLabel} was not opened, so that id was not checked against a file.", true));
                    continue;
                }
                var found = maleSequences.Any(sequence => sequence.Id == assigned.Value);
                lines.Add(found
                    ? new RaceCheck(slot.Name, $"Animation id {assigned.Value} is in the {sequenceLabel}.", true)
                    : new RaceCheck(slot.Name, $"Animation id {assigned.Value} is assigned, and the {sequenceLabel} does not contain that id.", false));
            }
        }

        var armor = ArmorSlotHistory.Open(projectDirectory);
        if (armor.Blocked && armor.LastError is not null)
            lines.Add(new RaceCheck("Armor", armor.LastError, false));
        else
        {
            var files = 0;
            var drawn = 0;
            foreach (var slot in ArmorSlot.All)
            {
                var path = armor.Get(slot.Id).ModelPath;
                if (string.IsNullOrWhiteSpace(path))
                    continue;
                if (path == ArmorBox.PathToken || path == ArmorPaint.PathToken)
                    drawn++;
                else if (File.Exists(path))
                    files++;
            }
            lines.Add(new RaceCheck(
                "Armor",
                $"{files} slots have a model file. {drawn} slots are a box or a drawing. Export does not turn a drawing into a client item. Empty slots stay empty.",
                true));
        }

        var spells = RacialSpells.Load(projectDirectory);
        lines.Add(spells.Count == 0
            ? new RaceCheck("Racial spells", "No copied rows. Copy one from a spell file you already have. None are invented.", false)
            : new RaceCheck("Racial spells", $"{spells.Count} copied rows are stored in the project. The client file is not changed.", true));

        var sounds = SoundAssignmentHistory.Open(projectDirectory);
        if (sounds.Blocked && sounds.LastError is not null)
            lines.Add(new RaceCheck("Sounds", sounds.LastError, false));
        else
        {
            SoundEvent[] needed = [SoundEvent.Attack, SoundEvent.Death, SoundEvent.Footstep];
            foreach (var sound in needed)
            {
                var path = sounds.Resolve(sound.Id);
                if (path is null)
                    lines.Add(new RaceCheck(sound.Name + " sound", "Not assigned.", false));
                else if (!File.Exists(path))
                    lines.Add(new RaceCheck(sound.Name + " sound", "The assigned file is not on disk.", false));
                else
                    lines.Add(new RaceCheck(sound.Name + " sound", Path.GetFileName(path), true));
            }
            var others = SoundEvent.All.Where(sound => !needed.Contains(sound)).ToList();
            var filled = others.Count(sound => sounds.Resolve(sound.Id) is { } path && File.Exists(path));
            lines.Add(new RaceCheck(
                "Other sounds",
                $"{filled} of {others.Count} optional events (taking damage, roar, laugh and the rest) have a file. Empty ones stay silent.",
                true));
        }
    }

    private readonly record struct ModelResult(RaceCheck Line, bool Exists, string Path);

    private static ModelResult ModelLine(string title, string stored, string how)
    {
        if (stored.Length == 0)
            return new ModelResult(new RaceCheck(title, "No path is stored. " + how, false), false, "");
        if (!File.Exists(stored))
            return new ModelResult(new RaceCheck(title, "The path is stored, and that file is not on disk.", false), false, stored);
        return new ModelResult(new RaceCheck(title, "The file is on disk.", true), true, stored);
    }

    private static ModelResult OptionalModelLine(string title, string stored)
    {
        if (stored.Length == 0)
            return new ModelResult(new RaceCheck(title, "Optional. No file is stored.", true), false, "");
        if (!File.Exists(stored))
            return new ModelResult(new RaceCheck(title, "The path is stored, and that file is not on disk.", false), false, stored);
        return new ModelResult(new RaceCheck(title, "The file is on disk.", true), true, stored);
    }
}
