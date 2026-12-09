using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Armor tab, Fit the body to armor: lists the armor shapes the body has (glove cuffs, sleeves, boots, robes...), shows
/// the one picked, and gives any of them the bare shape so that armor stops changing the body's outline.
/// </summary>
public sealed partial class ViewportViewModel
{
    private readonly Dictionary<ushort, ushort> _armorFits = [];
    private ArmorShape? _selectedArmorShape;
    private string _armorFitStatus = "Pick an armor shape to see it on the body.";
    private IRelayCommand? _useBareShape, _keepOwnShape, _writeFitted;

    /// <summary>One armor variant of the body, such as Gloves 2 (geoset 402).</summary>
    public sealed record ArmorShape(ushort Id, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>Armor variants of the open body, in groups that have more than one (a choice to switch).</summary>
    public IReadOnlyList<ArmorShape> ArmorShapes => _mesh is null
        ? []
        : _mesh.Submeshes.Select(part => part.Id).Distinct()
            .Where(id => GeosetFit.ArmorGroups.Contains(id / 100))
            .GroupBy(id => id / 100).Where(group => group.Count() > 1)
            .SelectMany(group => group.OrderBy(id => id).Select((id, n) =>
                new ArmorShape(id, $"{GroupNames.GetValueOrDefault(id / 100, $"Group {id / 100}")} {id % 100}{(n == 0 ? " (bare)" : "")} ({id})")))
            .ToList();

    public ArmorShape? SelectedArmorShape
    {
        get => _selectedArmorShape;
        set
        {
            if (!SetProperty(ref _selectedArmorShape, value) || value is null)
                return;
            ShowGeosetVariant(value.Id / 100, value.Id);
            ArmorFitStatus = _armorFits.TryGetValue(value.Id, out var source)
                ? $"{value.Label} will use the shape of {source}."
                : $"{value.Label} is shown on the body: this is the shape armor of that kind gives it.";
        }
    }

    public string ArmorFitStatus { get => _armorFitStatus; private set => SetProperty(ref _armorFitStatus, value); }

    public string ArmorFitSummary => _armorFits.Count == 0
        ? "Every armor shape is the model's own."
        : "To write: " + string.Join(", ", _armorFits.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key} uses {pair.Value}")) + ".";

    public IRelayCommand UseBareShapeCommand => _useBareShape ??= new RelayCommand(() => FitArmorShape(_selectedArmorShape?.Id, null));
    public IRelayCommand KeepOwnShapeCommand => _keepOwnShape ??= new RelayCommand(() => KeepArmorShape(_selectedArmorShape?.Id));
    public IRelayCommand WriteFittedBodyCommand => _writeFitted ??= new RelayCommand(() => WriteFittedBody());

    /// <summary>The variant uses another's shape: <paramref name="source"/>, or its group's bare one (the lowest id).</summary>
    public string FitArmorShape(ushort? variant, ushort? source)
    {
        if (_mesh is null || variant is not ushort id)
            return ArmorFitStatus = "Pick an armor shape first.";
        var group = _mesh.Submeshes.Select(part => part.Id).Where(other => other / 100 == id / 100).Distinct().Order().ToList();
        var from = source ?? group.FirstOrDefault();
        if (!group.Contains(from) || from == id)
            return ArmorFitStatus = $"{id} already is that shape, or {from} is not in the same group. Nothing changed.";
        _armorFits[id] = from;
        OnPropertyChanged(nameof(ArmorFitSummary));
        return ArmorFitStatus = $"{id} will use the shape of {from}. Write the fitted body to make it so.";
    }

    public string KeepArmorShape(ushort? variant)
    {
        if (variant is not ushort id || !_armorFits.Remove(id))
            return ArmorFitStatus = "That shape is the model's own already.";
        OnPropertyChanged(nameof(ArmorFitSummary));
        return ArmorFitStatus = $"{id} keeps its own shape.";
    }

    /// <summary>Writes a copy of the body with the chosen armor shapes and opens it. The open model is not changed.</summary>
    public string WriteFittedBody()
    {
        if (_mesh is null || string.IsNullOrWhiteSpace(_path))
            return ArmorFitStatus = "Open the body first.";
        if (_mesh.Version != 264)
            return ArmorFitStatus = "Only a 3.3.5 body (version 264) can be fitted. Use Swap or Skeleton to make one first.";
        var stem = Path.GetFileNameWithoutExtension(_path);
        var root = _session.Projects.DirectoryPath is { } project ? Path.Combine(project, "Models", "Fitted") : Path.Combine(AppPaths.Root, "fitted");
        var number = 1;
        while (Directory.Exists(Path.Combine(root, $"{stem}-{number:D2}")))
            number++;
        try
        {
            var written = GeosetFit.Write(_path, _armorFits, Path.Combine(root, $"{stem}-{number:D2}"), stem);
            if (!written.Ok || written.ModelPath is null)
                return ArmorFitStatus = written.Message;
            _armorFits.Clear();
            OnPropertyChanged(nameof(ArmorFitSummary));
            _session.Log.Info(written.Message);
            _session.Selection.Select(new SelectionState { Kind = SelectionKind.Path, Title = Path.GetFileName(written.ModelPath), FullPath = written.ModelPath });
            return ArmorFitStatus = written.Message + " It is open now; Use as male body or Use as female body makes it the race's body.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ArmorFitStatus = "The fitted body could not be written. " + ex.Message;
        }
    }

    /// <summary>Called when a model opens: its armor shapes, and no fits carried over from another model.</summary>
    private void RefreshArmorShapes()
    {
        _armorFits.Clear();
        _selectedArmorShape = null;
        OnPropertyChanged(nameof(ArmorShapes));
        OnPropertyChanged(nameof(SelectedArmorShape));
        OnPropertyChanged(nameof(ArmorFitSummary));
    }
}
