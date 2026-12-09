using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

/// <summary>
/// The Model Context Protocol server inside the open app. An AI client runs "RaceForge.Studio.exe --mcp" (McpBridge),
/// which connects to this named pipe; the tools then act in the app the person is looking at, so both can work on the
/// same race at once. Messages are JSON-RPC 2.0, one per line. Only this Windows user can open the pipe. Every call is
/// written to the Console panel, and installing into the game still asks the person in the app.
/// </summary>
public static class McpHost
{
    public const string ProtocolVersion = "2025-06-18";

    public static string PipeName => "RaceForge.Studio.Mcp." + Environment.UserName;

    private sealed record Tool(string Name, string Description, JsonObject Schema, Func<StudioSession, JsonObject, Task<string>> Run);

    public static void Start(StudioSession session) => _ = Task.Run(() =>
    {
        // shortcut: a second window started while the first serves the pipe leaves MCP to the first; one probe, no handover.
        using (var probe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
        {
            try
            {
                probe.Connect(200);
                session.Log.Info("MCP: another RaceForge window takes the AI's calls.");
                return Task.CompletedTask;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
            }
        }
        return AcceptLoop(session);
    });

    private static async Task AcceptLoop(StudioSession session)
    {
        while (true)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
            }
            catch (IOException ex)
            {
                // Another RaceForge window already serves the pipe: that one takes the AI's calls.
                session.Log.Info("MCP: " + ex.Message);
                return;
            }
            session.Log.Info("MCP: an AI client connected.");
            _ = Task.Run(() => Serve(pipe, session));
        }
    }

    private static async Task Serve(Stream pipe, StudioSession session)
    {
        await using var _ = pipe;
        using var reader = new StreamReader(pipe, new UTF8Encoding(false));
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.Length == 0)
                    continue;
                var reply = await Handle(line, session);
                if (reply is not null)
                    await writer.WriteLineAsync(reply.ToJsonString());
            }
        }
        catch (IOException)
        {
        }
        session.Log.Info("MCP: the AI client disconnected.");
    }

    /// <summary>One JSON-RPC message in, its answer out (null for a notification).</summary>
    public static async Task<JsonObject?> Handle(string line, StudioSession session)
    {
        JsonObject request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (JsonException ex)
        {
            return Error(null, -32700, "Parse error: " + ex.Message);
        }
        var id = request["id"]?.DeepClone();
        var method = request["method"]?.GetValue<string>() ?? "";
        var parameters = request["params"] as JsonObject ?? [];
        if (id is null)
            return null;
        switch (method)
        {
            case "initialize":
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = parameters["protocolVersion"]?.GetValue<string>() ?? ProtocolVersion,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "raceforge-studio", ["version"] = AppUpdater.Current.ToString(3) },
                    ["instructions"] = Instructions
                });
            case "ping":
                return Result(id, []);
            case "tools/list":
                return Result(id, new JsonObject
                {
                    ["tools"] = new JsonArray(Tools.Select(tool => (JsonNode)new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["inputSchema"] = tool.Schema.DeepClone()
                    }).ToArray())
                });
            case "tools/call":
                var name = parameters["name"]?.GetValue<string>() ?? "";
                var arguments = parameters["arguments"] as JsonObject ?? [];
                if (Tools.FirstOrDefault(tool => tool.Name == name) is not { } found)
                    return Error(id, -32602, $"There is no tool named {name}.");
                string text;
                var failed = false;
                try
                {
                    session.Log.Info($"MCP: {name} {arguments.ToJsonString()}");
                    text = await Dispatcher.UIThread.InvokeAsync(() => found.Run(session, arguments));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    text = $"{name} stopped: {ex.Message}";
                    failed = true;
                }
                session.Log.Info($"MCP: {name}: {Short(text)}");
                return Result(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                    ["isError"] = failed
                });
            default:
                return Error(id, -32601, $"Method {method} is not supported.");
        }
    }

    private const string Instructions =
        "RaceForge Studio makes playable custom races for World of Warcraft 3.3.5a (AzerothCore, TrinityCore). The tools act in the "
        + "app the person has open, so they see each change and can touch it up between your calls; call status or model_info "
        + "again before relying on what you saw earlier. A race from A to Z: project_create, models_search and model_open a body, "
        + "parts_show / parts_take / parts_add to swap parts from other models (open the donor, show only the wanted parts, take; "
        + "open the body, show only the body parts to keep, add), texture_use to wear a taken texture, body_use to make the "
        + "model on screen the race's body, race_set for name, faction, bodyGender, startZone and raceIcon, readiness, export_game, "
        + "then install (the person confirms in the app). Files of the WoW client are never rewritten.";

    private static readonly Tool[] Tools =
    [
        new("status", "The open project, the model on screen, the race fields and what is taken for swapping.", Schema(),
            (session, _) => Task.FromResult(Status(session).ToJsonString(Indented))),
        new("project_create", "Creates a race project in the projects folder from Settings and opens it.",
            Schema(("name", "string", "Project and race name", true), ("chrRacesId", "integer", "ChrRaces id, optional", false)),
            (session, args) =>
            {
                var folder = session.Settings.Current.ProjectsDirectory ?? Path.Combine(AppPaths.Root, "projects");
                var result = session.Projects.Create(Str(args, "name"), folder, Int(args, "chrRacesId"), "Created by an AI client through MCP.");
                return Task.FromResult(result.Message);
            }),
        new("project_open", "Opens a race project folder.", Schema(("path", "string", "The project folder", true)),
            (session, args) => Task.FromResult(session.Projects.Open(Str(args, "path")).Message)),
        new("project_save", "Saves the project fields.", Schema(), (session, _) => Task.FromResult(session.Projects.Save().Message)),
        new("race_get", "Every field of the project's race.json (name, faction, bodyGender, start position, raceIcon, models...).", Schema(),
            (session, _) =>
            {
                var path = session.Projects.DirectoryPath is { } dir ? Path.Combine(dir, ProjectRace.RelativePath) : null;
                return Task.FromResult(path is not null && File.Exists(path) ? File.ReadAllText(path) : "The project has no race.json yet. race_set makes one.");
            }),
        new("race_set", "Sets race fields. fields is an object of names to string values: name, description, faction (Alliance or Horde), "
            + "bodyGender (male or female), raceIcon (path of a .png/.blp icon), map, zone, position_x/y/z, orientation, or startZone "
            + "(a name from start_zones, which fills map, zone, position and orientation). raceId takes a number.",
            Schema(("fields", "object", "Field names to values", true)), (session, args) => Task.FromResult(SetRace(session, args["fields"] as JsonObject))),
        new("start_zones", "The starting zones race_set's startZone accepts.", Schema(),
            (_, _) => Task.FromResult(string.Join("\n", RaceStartZones.All.Where(zone => zone.Side.Length > 0).Select(zone => $"{zone.Name} ({zone.Side})")))),
        new("models_search", "Searches the open WoW client's models by path, for example \"gnome male\" or \"troll\".",
            Schema(("query", "string", "Words that must all be in the path", true), ("limit", "integer", "At most this many (default 40)", false)),
            async (session, args) =>
            {
                var list = await Task.Run(() => ModelFiles.CascModelList(session));
                if (!list.Ok)
                    return list.Message;
                var words = Str(args, "query").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var hits = list.Files.Where(file => words.All(word => file.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
                    .Take(Math.Clamp(Int(args, "limit") ?? 40, 1, 500)).Select(file => file.Name).ToList();
                return hits.Count == 0 ? "No model path has all of those words." : string.Join("\n", hits);
            }),
        new("model_open", "Opens a model in the 3D view: a WoW client path from models_search, or a file on disk.",
            Schema(("path", "string", "Client path or file path", true)),
            async (session, args) =>
            {
                var path = Str(args, "path");
                var view = View(session);
                if (File.Exists(path))
                    return await view.McpOpenFile(Path.GetFullPath(path));
                var opened = await Task.Run(() =>
                {
                    var ready = ModelFiles.EnsureCasc(session);
                    return ready.Ok ? ModelFiles.OpenCasc(session.Casc, path) : (false, ready.Message, (string?)null);
                });
                return opened.Item3 is null ? opened.Item2 : await view.McpOpenFile(opened.Item3);
            }),
        new("model_info", "The model on screen: its parts (row index, geoset id, shown or not; ids 1xx hair, 2xx-3xx facial hair, 7xx ears), "
            + "texture slots, bones, animations, and what is taken for swapping.", Schema(),
            (session, _) => Task.FromResult(View(session).McpInfo().ToJsonString(Indented))),
        new("parts_show", "Shows exactly these parts of the model on screen and hides the rest (or all of them). Hidden parts are left out when taken parts are added.",
            Schema(("indices", "array", "Part row indices", false), ("ids", "array", "Geoset ids", false), ("all", "boolean", "Show every part", false)),
            (session, args) => Task.FromResult(View(session).McpShowParts(Ints(args, "indices"), Ints(args, "ids"), args["all"]?.GetValue<bool>() == true))),
        new("parts_take", "Takes the shown parts of the model on screen (with textures and skeleton) to add them to another body.", Schema(),
            (session, _) => Task.FromResult(View(session).TakeParts())),
        new("parts_add", "Adds the taken parts to the body on screen, matched to its bones. Makes a new model in the project and opens it. "
            + "refit true rebuilds the last result with a new size or offset instead.",
            Schema(("scale", "number", "Size on top of the automatic fit (default 1)", false), ("x", "number", "Move forward", false),
                ("y", "number", "Move sideways", false), ("z", "number", "Move up", false), ("refit", "boolean", "Rebuild the last result", false)),
            async (session, args) =>
            {
                var view = View(session);
                view.McpSwapFit(Num(args, "scale") ?? 1, Num(args, "x") ?? 0, Num(args, "y") ?? 0, Num(args, "z") ?? 0);
                var said = view.AddTakenParts(fresh: args["refit"]?.GetValue<bool>() != true);
                await Task.Delay(1500);
                return said;
            }),
        new("texture_use", "The model on screen wears a taken texture (takenTextures index from model_info) in one of its texture slots. The person can paint over it.",
            Schema(("taken", "integer", "takenTextures index", true), ("slot", "integer", "textureSlots slot", true)),
            (session, args) => Task.FromResult(View(session).McpUseTexture(Int(args, "taken") ?? -1, Int(args, "slot") ?? -1))),
        new("texture_restore", "Puts a texture slot's own texture back.", Schema(("slot", "integer", "textureSlots slot", true)),
            (session, args) => Task.FromResult(View(session).RestoreTexture(Int(args, "slot")))),
        new("body_use", "Makes the model on screen the project race's male or female body.", Schema(("female", "boolean", "Female body", false)),
            (session, args) => Task.FromResult(View(session).McpUseBody(args["female"]?.GetValue<bool>() == true))),
        new("readiness", "What the race still needs before it can be played.", Schema(),
            (session, _) =>
            {
                var lines = RaceReadiness.Check(session.Projects.DirectoryPath);
                return Task.FromResult(string.Join("\n", lines.Select(line => $"[{(line.Done ? "x" : " ")}] {line.Title}: {line.Detail}")));
            }),
        new("export_game", "Exports the race body on screen for WoW 3.3.5: model, textures, DBC rows and SQL, packed into a patch MPQ in the project's Export folder. Nothing outside the project is written.", Schema(),
            (session, _) => Task.FromResult(View(session).McpExportGame())),
        new("install", "Exports, then copies the patch into the WoW client's Data folder and the SQL next to worldserver. The person is asked in the app first and can cancel.", Schema(),
            (session, _) => View(session).McpInstall()),
        new("export_server_sql", "Writes the race's server SQL (race.sql) into the project.", Schema(),
            (session, _) => Task.FromResult(ClientPackage.BuildServer(session.Projects.DirectoryPath).Message)),
    ];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static ViewModels.ViewportViewModel View(StudioSession session) =>
        session.Viewport ?? throw new InvalidOperationException("The 3D view is not open.");

    private static JsonObject Status(StudioSession session)
    {
        var dir = session.Projects.DirectoryPath;
        var race = ProjectRace.Open(dir);
        return new JsonObject
        {
            ["project"] = dir,
            ["projectName"] = session.Projects.Current?.Name,
            ["unsaved"] = session.Projects.IsDirty,
            ["race"] = race.IsLoaded ? new JsonObject
            {
                ["name"] = race.Get("name"),
                ["faction"] = race.Get("faction"),
                ["bodyGender"] = race.Get("bodyGender"),
                ["maleModel"] = race.Get("maleModel"),
                ["femaleModel"] = race.Get("femaleModel"),
                ["raceIcon"] = race.Get("raceIcon"),
                ["map"] = race.Get("map")
            } : null,
            ["modelOnScreen"] = session.CurrentModelPath,
            ["taken"] = session.TakenParts is { } taken ? $"{taken.Parts.Count} part(s) from {taken.Source}" : null,
            ["wowClient"] = session.Settings.Current.WowClientPath,
            ["wowServer"] = session.Settings.Current.WowServerPath
        };
    }

    private static string SetRace(StudioSession session, JsonObject? fields)
    {
        var dir = session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(dir))
            return "Open or create a project first.";
        if (fields is null || fields.Count == 0)
            return "Give fields, for example {\"faction\":\"Horde\",\"bodyGender\":\"male\"}.";
        var race = ProjectRace.Open(dir);
        if (!race.IsLoaded)
            race = ProjectRace.Import(dir, """{"name":"","faction":""}""");
        if (!race.IsLoaded)
            return race.LastError ?? "race.json could not be made.";
        var done = new List<string>();
        var refused = new List<string>();
        foreach (var (field, node) in fields)
        {
            var value = node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node?.ToJsonString() ?? "";
            bool ok;
            if (field == "raceId")
                ok = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && (race.ChangeRaceId(number) || race.RaceId == number);
            else if (field == "startZone")
            {
                var zone = RaceStartZones.All.FirstOrDefault(zone => zone.Side.Length > 0 && zone.Name.Contains(value, StringComparison.OrdinalIgnoreCase));
                ok = zone is not null
                    && race.SetMeta("map", zone.Map.ToString(CultureInfo.InvariantCulture)) && race.SetMeta("zone", zone.Zone.ToString(CultureInfo.InvariantCulture))
                    && race.SetMeta("position_x", zone.X.ToString(CultureInfo.InvariantCulture)) && race.SetMeta("position_y", zone.Y.ToString(CultureInfo.InvariantCulture))
                    && race.SetMeta("position_z", zone.Z.ToString(CultureInfo.InvariantCulture)) && race.SetMeta("orientation", zone.Facing.ToString(CultureInfo.InvariantCulture));
            }
            else if (field == "raceIcon" && !File.Exists(value))
                ok = false;
            else if (field is "name" or "description" or "faction" or "maleModel" or "femaleModel" or "maleModelHd" or "femaleModelHd" or "modelDetail")
                ok = race.SetField(field, value) || race.Get(field) == value;
            else
                ok = race.SetMeta(field, value);
            (ok ? done : refused).Add(field);
        }
        session.NotifyRaceFileChanged();
        return $"Set {(done.Count == 0 ? "nothing" : string.Join(", ", done))}."
            + (refused.Count > 0 ? $" Not set: {string.Join(", ", refused)} (a startZone must match start_zones; raceIcon must be an existing file)." : "");
    }

    private static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, type, description, _) in properties)
        {
            var prop = new JsonObject { ["type"] = type, ["description"] = description };
            if (type == "array")
                prop["items"] = new JsonObject { ["type"] = "integer" };
            props[name] = prop;
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(properties.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray())
        };
    }

    private static string Str(JsonObject args, string name) => args[name]?.ToString() ?? "";

    private static int? Int(JsonObject args, string name) =>
        args[name] is JsonValue value && (value.TryGetValue<int>(out var number) || int.TryParse(value.ToString(), out number)) ? number : null;

    private static double? Num(JsonObject args, string name) =>
        args[name] is JsonValue value && (value.TryGetValue<double>(out var number) || double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)) ? number : null;

    private static List<int>? Ints(JsonObject args, string name) =>
        args[name] is JsonArray array ? array.Select(item => item is JsonValue v && v.TryGetValue<int>(out var n) ? n : -1).Where(n => n >= 0).ToList() : null;

    private static string Short(string text) => text.Length <= 300 ? text : text[..300] + "...";

    private static JsonObject Result(JsonNode id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
}
