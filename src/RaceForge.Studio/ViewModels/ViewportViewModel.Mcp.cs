using System.Text.Json.Nodes;
using Avalonia.Threading;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

/// <summary>What the MCP tools (Services/McpHost) do in the 3D view. Every method runs on the UI thread.</summary>
public sealed partial class ViewportViewModel
{
    /// <summary>Opens a model file in the view and waits until it is drawn (up to 20 seconds).</summary>
    internal async Task<string> McpOpenFile(string fullPath)
    {
        _session.Selection.Select(new SelectionState { Kind = SelectionKind.Path, Title = Path.GetFileName(fullPath), FullPath = fullPath });
        for (var waited = 0; waited < 20000; waited += 100)
        {
            if (_mesh is not null && string.Equals(_path, fullPath, StringComparison.OrdinalIgnoreCase))
                return $"Opened {fullPath}: {_mesh.Indices.Length / 3} triangles, {_mesh.Submeshes.Count} parts, {_mesh.Bones.Count} bones, {_mesh.Sequences.Count} animations.";
            await Task.Delay(100);
        }
        return $"{fullPath} did not open in 20 seconds. {Detail}";
    }

    internal JsonObject McpInfo()
    {
        var info = new JsonObject { ["path"] = _path, ["opened"] = _mesh is not null };
        if (_mesh is null)
            return info;
        info["triangles"] = _mesh.Indices.Length / 3;
        info["bones"] = _mesh.Bones.Count;
        info["animations"] = _mesh.Sequences.Count;
        info["parts"] = new JsonArray(_geosets.Select(row => (JsonNode)new JsonObject
        {
            ["index"] = row.Index,
            ["id"] = row.Id,
            ["label"] = row.Label,
            ["visible"] = row.Visible
        }).ToArray());
        info["textureSlots"] = new JsonArray(TextureSlots.Select(slot => (JsonNode)new JsonObject { ["slot"] = slot.Index, ["label"] = slot.Label }).ToArray());
        info["taken"] = TakenSummary;
        info["takenTextures"] = new JsonArray(TakenTextures.Select((texture, i) => (JsonNode)new JsonObject { ["index"] = i, ["label"] = texture.Label }).ToArray());
        info["status"] = Detail;
        return info;
    }

    /// <summary>Shows exactly the listed parts (by row index or by geoset id), or all of them.</summary>
    internal string McpShowParts(IReadOnlyCollection<int>? indices, IReadOnlyCollection<int>? ids, bool all)
    {
        if (_mesh is null)
            return "Open a model first.";
        foreach (var row in _geosets)
            row.Visible = all || (indices?.Contains(row.Index) ?? false) || (ids?.Contains(row.Id) ?? false);
        var shown = _geosets.Count(row => row.Visible);
        return $"{shown} of {_geosets.Count} parts are shown: {string.Join(", ", _geosets.Where(row => row.Visible).Take(40).Select(row => row.Id))}.";
    }

    internal string McpSwapFit(double scale, double x, double y, double z)
    {
        SwapScale = scale;
        SwapOffsetX = x;
        SwapOffsetY = y;
        SwapOffsetZ = z;
        return $"Size {SwapScale:0.##}, move {SwapOffsetX:0.###} {SwapOffsetY:0.###} {SwapOffsetZ:0.###}.";
    }

    internal string McpUseTexture(int taken, int slot) =>
        taken < 0 || taken >= TakenTextures.Count ? "No taken texture has that index. model_info lists takenTextures." : UseTakenTexture(TakenTextures[taken], slot);

    internal string McpUseBody(bool female)
    {
        if (_path is null)
            return "Open a model first.";
        UseBody(female);
        return Detail;
    }

    /// <summary>Export to WoW 3.3.5 without the questions dialog: race_set must have stored those answers already.</summary>
    internal string McpExportGame()
    {
        var project = _session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(project))
            return "Open or create a project first.";
        var race = ProjectRace.Open(project);
        var missing = new[] { "faction", "bodyGender", "map", "zone", "position_x", "position_y", "position_z", "orientation", "raceIcon" }
            .Where(field => !race.IsLoaded || race.Get(field).Length == 0).ToList();
        if (missing.Count > 0)
            return $"Set these with race_set first: {string.Join(", ", missing)}. A startZone name fills map, zone, position and orientation.";
        ExportToGame();
        return GameExportStatus;
    }

    /// <summary>Install in my WoW client: the person answers the app's dialogs, then the patch and SQL are copied.</summary>
    internal async Task<string> McpInstall()
    {
        await InstallToClientAsync();
        return GameExportStatus;
    }

    /// <summary>Plays a sequence of the model (by index or id/name text), or stops when <paramref name="stop"/>.</summary>
    internal string McpAnimation(string which, bool stop)
    {
        if (_mesh is null)
            return "Open a model first.";
        if (stop)
        {
            StopSequenceCommand.Execute(null);
            return "Stopped.";
        }
        var found = int.TryParse(which, out var index) && index >= 0 && index < _mesh.Sequences.Count
            ? _mesh.Sequences[index]
            : _mesh.Sequences.FirstOrDefault(sequence => sequence.Label.Contains(which, StringComparison.OrdinalIgnoreCase));
        if (found is null)
            return $"No sequence matches {which}. animation_list shows them.";
        SelectedSequence = found;
        PlaySequenceCommand.Execute(null);
        return $"Playing {found.Index}: {found.Label}, {found.DurationMs} ms. {FileSequenceNote}";
    }

    /// <summary>
    /// One dab of paint on the surface nearest a key bone (Head, ShoulderL...): the brush color and size are set first.
    /// Needs a paint layer; adds a skin layer when there is none.
    /// </summary>
    internal string McpPaintDab(string keyBone, string color, double? size)
    {
        if (_mesh is null)
            return "Open a model first.";
        var bone = _mesh.Bones.FirstOrDefault(item => string.Equals(item.KeyName, keyBone, StringComparison.OrdinalIgnoreCase));
        if (bone is null)
            return $"This model has no {keyBone} bone. Key bones: " + string.Join(", ", _mesh.Bones.Select(item => item.KeyName).Where(name => !string.IsNullOrEmpty(name)).Distinct());
        if (color.Length > 0)
            BrushHex = color;
        if (size is double s)
            BrushSize = s;
        if (PaintLayers.Count == 0)
            AddSkinLayerCommand.Execute(null);
        var positions = _drawPositions ?? _mesh.Positions;
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var v = 0; v * 3 + 2 < positions.Length; v++)
        {
            var d = System.Numerics.Vector3.DistanceSquared(new System.Numerics.Vector3(positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2]), bone.Pivot);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = v;
            }
        }
        if (best < 0)
            return "The model has no surface to paint.";
        var point = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(positions[best * 3], positions[best * 3 + 1], positions[best * 3 + 2]), ModelMatrix);
        var normal = best * 3 + 2 < _mesh.Normals.Length
            ? System.Numerics.Vector3.Normalize(System.Numerics.Vector3.TransformNormal(new System.Numerics.Vector3(_mesh.Normals[best * 3], _mesh.Normals[best * 3 + 1], _mesh.Normals[best * 3 + 2]), ModelMatrix))
            : System.Numerics.Vector3.UnitZ;
        ToolPaint = true;
        PointerDown(true, point, normal, 1f, 1f);
        PointerUp();
        return $"Painted {BrushHex} on the surface by the {bone.KeyName} bone. {PaintStatus}";
    }
}
