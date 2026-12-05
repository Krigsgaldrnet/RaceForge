using System.Text.Json.Nodes;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

/// <summary>
/// Short create-a-playable-race flow. Each step calls an existing project, race, sound, or export method.
/// </summary>
public sealed class PlayableRaceWizard
{
    private readonly StudioSession _session;

    public PlayableRaceWizard(StudioSession session)
    {
        _session = session;
    }

    public bool MaleStepComplete { get; private set; }
    public bool DeathSoundSkipped { get; private set; }

    public OperationResult CreateProject(string name, string parentDirectory) =>
        _session.Projects.Create(name, parentDirectory, null, "");

    public OperationResult OpenProject(string directory) =>
        _session.Projects.Open(directory);

    public OperationResult SetRace(string name, string faction, int? raceId)
    {
        var directory = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(directory))
            return new OperationResult(false, "Create or open a project first.");

        var race = ProjectRace.Open(directory);
        if (!race.IsLoaded)
        {
            race = ProjectRace.Import(directory, new JsonObject
            {
                ["name"] = "",
                ["faction"] = ""
            }.ToJsonString());
            if (!race.IsLoaded)
                return new OperationResult(false, race.LastError ?? "The race file was not created.");
        }

        if (!Store(race, "name", name ?? "") || !Store(race, "faction", faction ?? ""))
            return new OperationResult(false, race.LastError ?? "The race name or faction was not stored.");
        if (raceId is int id && race.RaceId != id && !race.ChangeRaceId(id))
            return new OperationResult(false, race.LastError ?? "The race id was not stored.");

        _session.NotifyRaceFileChanged();
        return new OperationResult(true, raceId is null
            ? "Race name and faction are stored. Race id is unset."
            : $"Race name and faction are stored. Race id is {raceId.Value}.");
    }

    public OperationResult SetMaleModel(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            MaleStepComplete = false;
            return new OperationResult(false, $"The male model step is incomplete. The file is not on disk: {path}");
        }

        var race = OpenRace();
        if (race is null)
        {
            MaleStepComplete = false;
            return new OperationResult(false, "Set the race name before choosing a male model.");
        }
        if (!Store(race, "maleModel", path))
        {
            MaleStepComplete = false;
            return new OperationResult(false, race.LastError ?? "The male model path was not stored.");
        }
        MaleStepComplete = true;
        _session.NotifyRaceFileChanged();
        return new OperationResult(true, "Male model is stored.");
    }

    public OperationResult AssignDeathSound(string path)
    {
        var sounds = SoundAssignmentHistory.Open(_session.Projects.DirectoryPath);
        if (!sounds.Assign(SoundEvent.Death.Id, path))
            return new OperationResult(false, sounds.LastError ?? "The death sound was not assigned.");
        DeathSoundSkipped = false;
        return new OperationResult(true, "Death sound is assigned.");
    }

    public OperationResult SkipDeathSound()
    {
        DeathSoundSkipped = true;
        return new OperationResult(true, "Death sound was skipped.");
    }

    public ProjectExportResult Export(DateTimeOffset? stamp = null) =>
        ProjectExport.Export(_session.Projects.DirectoryPath, _session.Settings.Current.WowClientPath, stamp);

    public static string ValidationReport(ProjectExportResult result)
    {
        if (result.ValidationPath is null || !File.Exists(result.ValidationPath))
            return result.Message;
        return result.Status + Environment.NewLine + File.ReadAllText(result.ValidationPath);
    }

    private ProjectRace? OpenRace()
    {
        var directory = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(directory))
            return null;
        var race = ProjectRace.Open(directory);
        return race.IsLoaded ? race : null;
    }

    private static bool Store(ProjectRace race, string field, string value) =>
        race.Get(field) == value || race.SetField(field, value);
}
