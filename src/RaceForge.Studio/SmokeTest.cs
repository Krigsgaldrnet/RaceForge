using System.Net;
using System.Net.Http.Headers;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Models;
using RaceForge.Studio.Services;
using War3Net.IO.Mpq;

namespace RaceForge.Studio;

public static class SmokeTest
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "raceforge-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("RACEFORGE_APPDATA", root);
        var projects = Path.Combine(root, "projects");
        Directory.CreateDirectory(projects);
        try
        {
            var session = new StudioSession();
            session.Start();
            session.Settings.Save(new Models.AppSettings
            {
                ProjectsDirectory = projects,
                WowClientPath = Path.Combine(root, "missing-client"),
                WowServerPath = null
            });
            session.Settings.Load();
            if (session.Settings.Current.ProjectsDirectory != projects)
                return Fail("settings did not round-trip");
            // MPQ clients (3.3.5a, Ascension, CoA): the archive name hash matches the format's published keys, and patches load after base archives.
            if (WowMpq.HashString("(hash table)", 3) != 0xC3AF3770 || WowMpq.HashString("(block table)", 3) != 0xEC83B3A3)
                return Fail("the MPQ name hash does not match the format's keys");
            var mpqClient = Path.Combine(root, "mpq-client", "Data");
            Directory.CreateDirectory(Path.Combine(mpqClient, "enUS"));
            foreach (var name in new[] { "patch-3.MPQ", "common.MPQ", "patch.MPQ", "lichking.MPQ", Path.Combine("enUS", "locale-enUS.MPQ"), "patch-A.mpq" })
                File.WriteAllBytes(Path.Combine(mpqClient, name), []);
            var order = string.Join(",", CascLocalService.ArchiveOrder(Path.GetDirectoryName(mpqClient)!).Select(Path.GetFileNameWithoutExtension));
            if (order != "common,lichking,locale-enUS,patch,patch-3,patch-A" || !CascLocalService.HasMpqData(Path.GetDirectoryName(mpqClient)))
                return Fail("MPQ archives are not loaded in the client's order: " + order);
            // A client whose launcher removed .build.info is opened from Data\config; the window layout reads back what it wrote.
            var configDir = Path.Combine(root, "casc-client", "Data", "config", "ab", "cd");
            Directory.CreateDirectory(configDir);
            Directory.CreateDirectory(Path.Combine(root, "casc-client", "Data", "data"));
            File.WriteAllText(Path.Combine(configDir, "abcd0123456789abcdef0123456789ab"),
                "# Build Configuration\nroot = 0123456789abcdef0123456789abcdef\nencoding = fedcba9876543210fedcba9876543210 00112233445566778899aabbccddeeff\nbuild-name = WOW-45745patch9.2.7_Retail\n");
            var builds = CascBuildInfo.Discover(Path.Combine(root, "casc-client"));
            if (builds.Count != 1 || builds[0].Version != "9.2.7.45745" || builds[0].EncodingKey != "00112233445566778899aabbccddeeff"
                || !CascLocalService.HasCascData(Path.Combine(root, "casc-client")))
                return Fail("a build configuration under Data\\config was not read");
            var layoutFile = Path.Combine(root, "layout-check.json");
            Docking.StudioLayoutStore.Write(new Docking.StudioLayout { Panels = [new Docking.PanelPlacement { Id = "Console", Dock = "Bottom", Closed = true }] }, layoutFile);
            if (Docking.StudioLayoutStore.Read(layoutFile) is not { } readBack || !readBack.Panels[0].Closed
                || Docking.StudioLayoutStore.CleanPresetName("../evil") is not null || Docking.StudioLayoutStore.CleanPresetName("Painting") != "Painting")
                return Fail("the window layout did not read back what it wrote");
            // MCP: the handshake and the tool list answer without a window; a notification gets no answer.
            var mcpSession = session;
            var hello = McpHost.Handle("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""", mcpSession).GetAwaiter().GetResult();
            var listed = McpHost.Handle("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", mcpSession).GetAwaiter().GetResult();
            var quiet = McpHost.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", mcpSession).GetAwaiter().GetResult();
            if (hello?["result"]?["serverInfo"]?["name"]?.ToString() != "raceforge-studio" || quiet is not null
                || listed?["result"]?["tools"] is not System.Text.Json.Nodes.JsonArray { Count: > 15 } tools
                || !tools.Any(tool => tool?["name"]?.ToString() == "parts_add") || !tools.Any(tool => tool?["name"]?.ToString() == "swap_replace"))
                return Fail("the MCP handshake or tool list was wrong");
            // Swap parts: hair on a tall donor's head lands on a body half as tall, riding the body's head bone.
            ModelBone[] tall = [new(0, -1, new(0, 0, 0)), new(1, 0, new(0, 0, 2), 6), new(2, 1, new(0, 0, 2.05f))];
            ModelBone[] small = [new(0, -1, new(0, 0, 0)), new(1, 0, new(0.1f, 0, 1), 6)];
            var hair = new TakenPart
            {
                Source = "donor.m2", GeosetId = 5, Positions = [0, 0, 2.1f], Normals = [0, 0, 1], Uvs = [0, 0], Indices = [0, 0, 0],
                Skinning = [255, 0, 0, 0, 2, 0, 0, 0]
            };
            var donor = new TakenParts { Source = "donor.m2", Bones = tall, Positions = [], BoneWeights = [], BoneIndices = [], Parts = [hair] };
            var smallBody = new ModelMesh
            {
                SourcePath = "body.m2", SkinPath = "body00.skin", Name = "body", Version = 264, Positions = [], Normals = [], Indices = [],
                BoundsMin = default, BoundsMax = default, Sequences = [], Bones = small, Uvs = [], BoneWeights = [], BoneIndices = [], Notes = []
            };
            var match = PartGraft.MapBones(tall, small);
            var fitted = PartGraft.Fit(hair, donor, smallBody, match, PartGraft.RegionScales(donor, smallBody, match), 1, System.Numerics.Vector3.Zero, "t.blp");
            if (match.Map[2] != 1 || match.Ref[2] != 1 || fitted.Skinning![4] != 1 || MathF.Abs(fitted.Positions[2] - (1 + 0.1f / 2.05f)) > 1e-3f || MathF.Abs(fitted.Positions[0] - 0.1f) > 1e-3f)
                return Fail($"taken hair did not land on the body's head (bone {match.Map[2]}, at {fitted.Positions[0]},{fitted.Positions[2]})");
            // Body regions: legs and feet are found by where their joints are, hands by the fingers, hair by its geosets.
            ModelBone[] rig =
            [
                new(0, -1, new(0, 0, 1)), new(1, 0, new(0, 0, 1.9f), 6), new(2, 0, new(0, 0.3f, 1.5f), 2), new(3, 2, new(0, 0.6f, 1.5f)),
                new(4, 3, new(0, 0.7f, 1.5f), 13), new(5, 0, new(0, 0.2f, 0.9f)), new(6, 5, new(0, 0.2f, 0.5f)), new(7, 6, new(0, 0.2f, 0.08f)),
                new(8, 0, new(0, -0.2f, 0.9f)), new(9, 8, new(0, -0.2f, 0.5f)), new(10, 9, new(0, -0.2f, 0.08f))
            ];
            var footL = BodyRegions.Bones(rig, BodyRegion.FootL, 0, 2);
            var legR = BodyRegions.Bones(rig, BodyRegion.LegR, 0, 2);
            var handL = BodyRegions.Bones(rig, BodyRegion.HandL, 0, 2);
            var torso = BodyRegions.Bones(rig, BodyRegion.Torso, 0, 2);
            if (!footL.SetEquals([7]) || !legR.SetEquals([8, 9, 10]) || !handL.SetEquals([3, 4]) || !BodyRegions.Bones(rig, BodyRegion.ArmL, 0, 2).SetEquals([2, 3, 4]) || !torso.SetEquals([0]))
                return Fail($"body regions were wrong (left foot {string.Join(",", footL)}, right leg {string.Join(",", legR)}, left hand {string.Join(",", handL)}, torso {string.Join(",", torso)})");
            var rigMesh = new ModelMesh
            {
                SourcePath = "rig.m2", SkinPath = "rig00.skin", Name = "rig", Version = 264,
                Positions = [0, 0, 1.9f, 0, 0.1f, 1.9f, 0, 0, 2, 0, 0, 2, 0, 0.1f, 2, 0, 0, 2.1f], Normals = new float[18], Uvs = new float[12],
                Indices = [0, 1, 2, 3, 4, 5], BoundsMin = new(0, 0, 0), BoundsMax = new(0, 1, 2), Sequences = [], Bones = rig,
                BoneWeights = [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0], BoneIndices = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0],
                Notes = [], Submeshes = [new ModelSubmesh(0, 0, 0, 3), new ModelSubmesh(1, 5, 3, 3)]
            };
            if (!BodyRegions.Triangles(rigMesh, BodyRegion.Head).SetEquals([0]) || !BodyRegions.Triangles(rigMesh, BodyRegion.Hair).SetEquals([3])
                || !BodyRegions.Triangles(rigMesh, BodyRegion.FullHead).SetEquals([0, 3]))
                return Fail("head, hair or full head picked the wrong triangles");
            // Welding: the new part's open edge snaps onto the edge of the gap, taking the body's skinning there.
            var gapBody = new ModelMesh
            {
                SourcePath = "gap.m2", SkinPath = "gap00.skin", Name = "gap", Version = 264,
                Positions = [0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0], Normals = new float[12], Uvs = new float[8], Indices = [0, 1, 2, 1, 3, 2],
                BoundsMin = new(0, 0, 0), BoundsMax = new(1, 1, 1), Sequences = [], Bones = rig, Notes = [],
                BoneWeights = [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0], BoneIndices = [0, 0, 0, 0, 5, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0],
                Submeshes = [new ModelSubmesh(0, 0, 0, 6)]
            };
            var patch = new ExportPart
            {
                Positions = [1.01f, 0, 0, 0, 1.02f, 0, 1, 1, 0.5f], Normals = new float[9], Uvs = new float[6], Indices = [0, 1, 2],
                Skinning = new byte[24], Texture = "t.blp"
            };
            var joined = BodyRegions.Weld(patch, gapBody, new HashSet<TriangleKey> { TriangleKey.From(1, 3, 2) }, 0.1f);
            if (joined != 2 || patch.Positions[0] != 1 || patch.Positions[4] != 1 || patch.Skinning![4] != 5 || patch.Skinning[12] != 6 || patch.Positions[8] != 0.5f)
                return Fail($"the part's edge was not joined to the gap ({joined} corners)");
            // Seam: two square rims facing each other 0.1 apart zip together into triangles with no open edge left.
            var seamPositions = new float[] { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 0, 0.1f, 1, 0, 0.1f, 1, 1, 0.1f, 0, 1, 0.1f };
            uint[] seamIndices = [0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7];
            var seamNet = new SeamNet(seamPositions, seamIndices, [0, 3, 6, 9], 1e-5f);
            var (seamTris, seamLeft) = seamNet.Bridge(1f);
            if (seamNet.LoopCount != 2 || seamTris.Count < 6 || seamLeft != 0)
                return Fail($"the seam bridge left {seamLeft} open edges ({seamTris.Count} triangles, {seamNet.LoopCount} rims)");
            // Armor fit: geoset 403's skin record takes 401's triangles, in a copy beside the model's own files.
            var fitDir = Path.Combine(root, "fit");
            Directory.CreateDirectory(fitDir);
            File.WriteAllBytes(Path.Combine(fitDir, "body.m2"), [1, 2, 3]);
            var skinBytes = new byte[48 + 2 * 48];
            "SKIN"u8.CopyTo(skinBytes);
            BitConverter.GetBytes(2).CopyTo(skinBytes, 28);
            BitConverter.GetBytes(48).CopyTo(skinBytes, 32);
            BitConverter.GetBytes((ushort)401).CopyTo(skinBytes, 48);
            BitConverter.GetBytes((ushort)403).CopyTo(skinBytes, 96);
            for (var i = 2; i < 48; i++) { skinBytes[48 + i] = 7; skinBytes[96 + i] = 9; }
            File.WriteAllBytes(Path.Combine(fitDir, "body00.skin"), skinBytes);
            var fit = GeosetFit.Write(Path.Combine(fitDir, "body.m2"), new Dictionary<ushort, ushort> { [403] = 401 }, Path.Combine(fitDir, "out"), "body");
            var fitSkin = fit.ModelPath is null ? [] : File.ReadAllBytes(Path.Combine(fitDir, "out", "body00.skin"));
            if (!fit.Ok || !File.Exists(fit.ModelPath) || fitSkin.Length != skinBytes.Length || BitConverter.ToUInt16(fitSkin, 96) != 403 || fitSkin[96 + 10] != 7)
                return Fail("the armor fit did not give geoset 403 the shape of 401: " + fit.Message);
            var installData = Path.Combine(root, "install-client", "Data");
            Directory.CreateDirectory(installData);
            File.WriteAllBytes(Path.Combine(installData, "common.MPQ"), []);
            File.WriteAllBytes(Path.Combine(installData, "patch-3.MPQ"), []);
            if (ClientInstall.ChooseArchiveName(installData) != "patch-Z.MPQ")
                return Fail("a free Data folder did not pick patch-Z.MPQ");
            File.WriteAllBytes(Path.Combine(installData, "patch-Z.MPQ"), [1]);
            if (ClientInstall.ChooseArchiveName(installData) != "patch-Y.MPQ")
                return Fail("an occupied patch-Z did not pick the next letter");
            File.WriteAllText(Path.Combine(installData, ClientInstall.MarkerName), "patch-Z.MPQ");
            if (ClientInstall.ChooseArchiveName(installData) != "patch-Z.MPQ")
                return Fail("the remembered RaceForge archive was not reused");
            var packed = Path.Combine(root, "packed.mpq");
            File.WriteAllBytes(packed, [9, 8, 7]);
            var installed = ClientInstall.CopyPatch(packed, Path.GetDirectoryName(installData)!);
            var destBytes = File.ReadAllBytes(Path.Combine(installData, "patch-Z.MPQ"));
            if (!installed.Ok || destBytes is not [9, 8, 7] || !File.Exists(Path.Combine(installData, ClientInstall.StepsName)))
                return Fail("the patch was not copied into the client's Data folder: " + installed.Message);
            var nestedWrap = Path.Combine(root, "nested-wrap");
            var nestedInner = Path.Combine(nestedWrap, "ChromieCraft_3.3.5a");
            Directory.CreateDirectory(Path.Combine(nestedInner, "Data"));
            File.WriteAllBytes(Path.Combine(nestedInner, "Data", "common.MPQ"), []);
            if (ClientInstall.ResolveClientPath(nestedWrap) != nestedInner
                || ClientInstall.DataFolder(nestedWrap) != Path.Combine(nestedInner, "Data"))
                return Fail("a nested ChromieCraft-style client folder was not resolved");
            var retailSource = Path.Combine(root, "retail-source");
            Directory.CreateDirectory(retailSource);
            File.WriteAllText(Path.Combine(retailSource, ".build.info"), "retail");
            var sourceOnly = new Models.AppSettings { WowClientPath = retailSource };
            var exportHint = ClientInstall.ExplainMissingExport(sourceOnly);
            if (CascLocalService.HasMpqData(ClientInstall.ExportClientFolder(sourceOnly))
                || !exportHint.Contains("retail", StringComparison.OrdinalIgnoreCase))
                return Fail("retail model source was treated as the export client: " + exportHint);
            var split = new Models.AppSettings { WowClientPath = retailSource, WowExportClientPath = nestedWrap };
            if (ClientInstall.ExportClientFolder(split) != nestedInner)
                return Fail("export client was not used when models come from another folder");
            var fakeClientAsServer = Path.Combine(root, "coa-client");
            Directory.CreateDirectory(Path.Combine(fakeClientAsServer, "Data"));
            File.WriteAllBytes(Path.Combine(fakeClientAsServer, "Data", "common.MPQ"), []);
            File.WriteAllText(Path.Combine(fakeClientAsServer, "Ascension.exe"), "");
            var clientAsServer = PlayablePatch.ExplainMissingServer(fakeClientAsServer);
            if (PlayablePatch.LooksLikeWorldServer(fakeClientAsServer)
                || !clientAsServer.Contains("game client", StringComparison.OrdinalIgnoreCase))
                return Fail("a CoA client folder was accepted as worldserver: " + clientAsServer);
            Console.WriteLine("Install in WoW client: Ok");

            var created = session.Projects.Create("Smoke Race", projects, 105, "smoke");
            if (!created.Ok || session.Projects.DirectoryPath is null || session.Projects.Current is null)
                return Fail(created.Message);

            foreach (var relative in ProjectService.RelativeDirectories)
            {
                if (!Directory.Exists(Path.Combine(session.Projects.DirectoryPath, relative)))
                    return Fail("missing folder " + relative);
            }
            if (!File.Exists(Path.Combine(session.Projects.DirectoryPath, ProjectService.ProjectFileName)))
                return Fail("Project.json was not written");

            File.WriteAllText(Path.Combine(session.Projects.DirectoryPath, "Textures", "sample.txt"), "phase1");
            var indexed = session.Projects.IndexAssets();
            if (!indexed.Ok)
                return Fail(indexed.Message);
            var assets = session.Database.LoadAssets(session.Projects.Current.Id);
            if (!assets.Any(asset => asset.RelativePath == "Textures/sample.txt" && asset.Kind == "text"))
                return Fail("sample texture note was not indexed");

            var saved = session.Projects.Save();
            if (!saved.Ok)
                return Fail(saved.Message);

            var races = session.Database.LoadRaces();
            if (races.FirstOrDefault(race => race.ChrRacesId == 105)?.Name != "Gilgoblin")
                return Fail("Gilgoblin id 105 missing from the index");
            if (races.FirstOrDefault(race => race.ChrRacesId == 94)?.Name != "Snagtooth")
                return Fail("Snagtooth id 94 missing from the index");

            var library = session.Database.LoadCustomRaces();
            var gilgoblin = library.FirstOrDefault(race => race.PackageKey == "Gilgoblin-V1.1#105");
            if (gilgoblin is null || gilgoblin.RaceId != 105 || gilgoblin.Name != "Gilgoblin")
                return Fail("Gilgoblin package row missing");
            if (!gilgoblin.Faction.Contains("faction id 2", StringComparison.Ordinal)
                || !gilgoblin.MaleModel.Contains("UnshackledMale", StringComparison.Ordinal))
                return Fail("Gilgoblin fields were not stored");
            var snagtooth = library.FirstOrDefault(race => race.PackageKey == "Snagtooth-V1.1#94");
            if (snagtooth is null || snagtooth.RaceId != 94 || !snagtooth.ArmorFit.Contains("92-0.bin", StringComparison.Ordinal))
                return Fail("Snagtooth package row missing");
            var snapshot = session.Database.LoadCustomRaceSnapshot("Gilgoblin-V1.1#105");
            if (snapshot is null || !snapshot.Contains("\"raceId\": 105", StringComparison.Ordinal) || !snapshot.Contains("UnshackledMale", StringComparison.Ordinal))
                return Fail("Gilgoblin original snapshot missing");
            session.Database.Initialize();
            var again = session.Database.LoadCustomRaceSnapshot("Gilgoblin-V1.1#105");
            if (again != snapshot)
                return Fail("original snapshot was rewritten");

            var reopened = new StudioSession();
            reopened.Start();
            var opened = reopened.Projects.Open(session.Projects.DirectoryPath);
            if (!opened.Ok || reopened.Projects.Current?.ChrRacesId != 105)
                return Fail(opened.Message);

            var checks = session.Settings.DescribePaths();
            if (!checks.Any(line => line.Contains("folder not found", StringComparison.OrdinalIgnoreCase)))
                return Fail("missing client path was not reported");

            if (!CheckLocalIndex(session, root))
                return 1;
            if (!CheckCdnResume(session))
                return 1;
            if (!CheckMesh(root))
                return 1;
            if (!CheckMeshEdit(root, session.Projects.DirectoryPath))
                return 1;
            if (!CheckArmorSlots(root, session.Projects.DirectoryPath))
                return 1;
            if (!CheckRaceFields(session, session.Projects.DirectoryPath))
                return 1;
            if (!CheckExport(session))
                return 1;
            if (!CheckSequences(session.Projects.DirectoryPath))
                return 1;
            if (!CheckBones())
                return 1;
            if (!CheckPlayback(root))
                return 1;
            if (!CheckReadiness(root))
                return 1;
            if (!CheckStudioTools())
                return 1;
            if (!CheckTexture())
                return 1;
            if (!CheckSounds(session.Projects.DirectoryPath))
                return 1;
            if (!CheckWizard(session, root))
                return 1;
            if (!CheckCasc(session))
                return 1;
            if (!CheckClientPackage(session, root))
                return 1;
            if (!CheckPlayablePatch(session, root))
                return 1;

            if (!CheckPreview(session))
                return 1;
            if (!CheckRaceBody(session))
                return 1;
            if (!CheckImportedMesh(session, root))
                return 1;
            if (!CheckStudioTools(session, root))
                return 1;

            Console.WriteLine("SMOKE OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static bool CheckMesh(string root)
    {
        var folder = Path.Combine(root, "m2-fixture");
        M2Fixture.WriteCube(folder);
        M2Fixture.WriteLookupProbe(folder);
        var cube = M2Parser.Parse(Path.Combine(folder, "cube.m2"));
        if (!cube.Ok || cube.Mesh is null || cube.Mesh.VertexCount == 0)
        {
            Fail(cube.Message);
            return false;
        }
        if (cube.Mesh.VertexCount != 8 || cube.Mesh.IndexCount != 36)
        {
            Fail($"cube parsed as {cube.Mesh.VertexCount} vertices and {cube.Mesh.IndexCount} indices");
            return false;
        }
        if (cube.Mesh.Positions[0] != -1 || cube.Mesh.Positions[1] != -1 || cube.Mesh.Positions[2] != -1)
        {
            Fail("cube vertex 0 was not the position written into the fixture");
            return false;
        }
        if (cube.Mesh.Sequences.Count != 0)
        {
            Fail("cube reported a sequence the file does not contain");
            return false;
        }
        if (cube.Mesh.Bones.Count != 0)
        {
            Fail("cube reported a bone the file does not contain");
            return false;
        }
        if (cube.Mesh.Indices[0] != 4 || cube.Mesh.Indices[1] != 5 || cube.Mesh.Indices[2] != 6)
        {
            Fail("cube triangle 0 was not the skin index list");
            return false;
        }
        var probe = M2Parser.Parse(Path.Combine(folder, "lookup-probe.m2"));
        if (!probe.Ok || probe.Mesh is null || probe.Mesh.VertexCount != 3 || probe.Mesh.Indices is not [2, 0, 1])
        {
            Fail(probe.Message);
            return false;
        }
        File.Delete(Path.Combine(folder, "cube00.skin"));
        var missing = M2Parser.Parse(Path.Combine(folder, "cube.m2"));
        if (missing.Ok || missing.Mesh is not null || !missing.Message.Contains("cube00.skin", StringComparison.Ordinal))
        {
            Fail(missing.Message);
            return false;
        }
        var retail = Path.Combine(folder, "retail.m2");
        File.WriteAllBytes(retail, "MD21"u8.ToArray());
        var retailLoad = M2Parser.Parse(retail);
        if (retailLoad.Ok || !retailLoad.Message.Contains("MD21", StringComparison.Ordinal))
        {
            Fail(retailLoad.Message);
            return false;
        }
        var old = Path.Combine(folder, "classic.m2");
        var header = new byte[0x48];
        header[0] = (byte)'M';
        header[1] = (byte)'D';
        header[2] = (byte)'2';
        header[3] = (byte)'0';
        header[4] = 0;
        header[5] = 1;
        File.WriteAllBytes(old, header);
        var oldLoad = M2Parser.Parse(old);
        if (oldLoad.Ok || !oldLoad.Message.Contains("version 256", StringComparison.Ordinal))
        {
            Fail(oldLoad.Message);
            return false;
        }
        return true;
    }

    private static bool CheckMeshEdit(string root, string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("mesh edit smoke had no project directory");
            return false;
        }
        var folder = Path.Combine(root, "mesh-edit");
        M2Fixture.WriteCube(folder);
        var model = Path.Combine(folder, "cube.m2");
        var skin = Path.Combine(folder, "cube00.skin");
        var modelHash = Hash(model);
        var skinHash = Hash(skin);
        var parsed = M2Parser.Parse(model);
        if (!parsed.Ok || parsed.Mesh is null || parsed.Mesh.Positions[0] != -1f)
        {
            Fail(parsed.Message);
            return false;
        }

        var origin = new Vector3(-1f, -1f, -1f);
        var history = MeshEditHistory.Open(model, projectDirectory: null);
        if (history.Current.TransformPoint(origin) != origin || history.Current.DrawMatrix() != Matrix4x4.Identity)
        {
            Fail("a new edit was not identity");
            return false;
        }

        var moved = history.Current with { Position = new Vector3(3f, 0f, 0f) };
        if (!history.Commit(moved))
        {
            Fail(history.LastError ?? "translation was not committed");
            return false;
        }
        var translated = history.Current.TransformPoint(origin);
        var matrix = history.Current.DrawMatrix();
        if (!Near(translated, new Vector3(2f, -1f, -1f)) || MathF.Abs(matrix.M41 - 3f) > 0.0001f)
        {
            Fail($"draw transform after translation was {translated} M41={matrix.M41}");
            return false;
        }
        if (!history.Undo() || !Near(history.Current.TransformPoint(origin), origin))
        {
            Fail("undo did not restore the draw transform");
            return false;
        }
        if (!history.Redo() || !Near(history.Current.TransformPoint(origin), new Vector3(2f, -1f, -1f)))
        {
            Fail("redo did not restore the translation");
            return false;
        }
        if (!history.Undo())
        {
            Fail("second undo failed");
            return false;
        }
        if (!history.Commit(history.Current with { RotationDegrees = new Vector3(0f, 0f, 90f) })
            || !Near(history.Current.TransformPoint(new Vector3(1f, 0f, 0f)), new Vector3(0f, 1f, 0f)))
        {
            Fail("Z rotation did not change the draw transform");
            return false;
        }
        if (!history.Undo())
        {
            Fail("undo after rotation failed");
            return false;
        }
        if (!history.Commit(history.Current with { Scale = new Vector3(2f, 1f, 1f) })
            || !Near(history.Current.TransformPoint(new Vector3(1f, 0f, 0f)), new Vector3(2f, 0f, 0f)))
        {
            Fail("scale did not change the draw transform");
            return false;
        }
        if (!history.Undo())
        {
            Fail("undo after scale failed");
            return false;
        }
        if (!history.Commit(history.Current with { Visible = false }) || history.Current.Visible)
        {
            Fail("hide did not stick");
            return false;
        }
        if (!history.Undo() || !history.Current.Visible)
        {
            Fail("undo did not show the mesh");
            return false;
        }

        if (Hash(model) != modelHash || Hash(skin) != skinHash)
        {
            Fail("source m2 or skin hash changed");
            return false;
        }
        var again = M2Parser.Parse(model);
        if (again.Mesh is null || again.Mesh.Positions[0] != -1f || again.Mesh.VertexCount != 8)
        {
            Fail("reparse after the edit did not match the fixture");
            return false;
        }
        var sidecar = MeshEditHistory.SidecarPath(model);
        if (!File.Exists(sidecar) || Hash(sidecar) == modelHash)
        {
            Fail("sidecar edit was not written beside the fixture");
            return false;
        }

        var outside = Path.Combine(folder, "outside.m2");
        var outsideSkin = Path.Combine(folder, "outside00.skin");
        File.Copy(model, outside);
        File.Copy(skin, outsideSkin);
        var outsideHash = Hash(outside);
        var projectFile = Path.Combine(projectDirectory, ProjectService.ProjectFileName);
        var projectHash = Hash(projectFile);
        var projectEdit = MeshEditHistory.Open(outside, projectDirectory);
        if (!projectEdit.StorePath.EndsWith(Path.Combine("Metadata", MeshEditHistory.ProjectFileName), StringComparison.OrdinalIgnoreCase))
        {
            Fail("project edit was not stored in Metadata/" + MeshEditHistory.ProjectFileName);
            return false;
        }
        if (!projectEdit.Commit(projectEdit.Current with { Position = new Vector3(4f, 0f, 0f) }))
        {
            Fail(projectEdit.LastError ?? "project translation was not stored");
            return false;
        }
        if (File.Exists(MeshEditHistory.SidecarPath(outside)))
        {
            Fail("an open project also wrote a sidecar beside the model");
            return false;
        }
        var loaded = MeshEditHistory.Open(outside, projectDirectory);
        if (!Near(loaded.Current.Position, new Vector3(4f, 0f, 0f)) || loaded.CanUndo)
        {
            Fail("reloading the project edit did not return the translation with an empty undo stack");
            return false;
        }
        if (!projectEdit.Undo() || !Near(projectEdit.Current.TransformPoint(origin), origin))
        {
            Fail("undo on the project edit did not restore the draw transform");
            return false;
        }
        if (Hash(outside) != outsideHash || Hash(outsideSkin) != skinHash || Hash(model) != modelHash || Hash(projectFile) != projectHash)
        {
            Fail("project edit changed the model, the skin, or Project.json");
            return false;
        }
        return true;
    }

    private static bool CheckArmorSlots(string root, string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("armor slot smoke had no project directory");
            return false;
        }
        string[] slotIds =
        [
            "head", "neck", "shoulder", "shirt", "chest", "waist", "legs", "feet", "wrist", "hands",
            "finger1", "finger2", "trinket1", "trinket2", "back", "mainhand", "offhand", "ranged", "tabard"
        ];
        if (!ArmorSlot.All.Take(slotIds.Length).Select(slot => slot.Id).SequenceEqual(slotIds) || !ArmorSlot.IsKnown("tabard")
            || !ArmorSlot.IsKnown("sheath-main") || ArmorSlot.All.Count(slot => slot.IsSheath) != 5)
        {
            Fail("armor slots are not Head through Ranged with Tabard appended");
            return false;
        }

        var folder = Path.Combine(root, "armor-slots");
        M2Fixture.WriteCube(folder);
        var character = Path.Combine(folder, "cube.m2");
        var characterSkin = Path.Combine(folder, "cube00.skin");
        var helmet = Path.Combine(folder, "helm.m2");
        var helmetSkin = Path.Combine(folder, "helm00.skin");
        File.Copy(character, helmet);
        File.Copy(characterSkin, helmetSkin);
        var characterHash = Hash(character);
        var helmetHash = Hash(helmet);
        var characterSkinHash = Hash(characterSkin);
        var helmetSkinHash = Hash(helmetSkin);
        var projectHash = Hash(Path.Combine(projectDirectory, ProjectService.ProjectFileName));
        var helmMesh = M2Parser.Parse(helmet);
        if (helmMesh.Mesh is null || helmMesh.Mesh.Positions[1] != -1f)
        {
            Fail(helmMesh.Message);
            return false;
        }

        var history = ArmorSlotHistory.Open(projectDirectory);
        if (history.Blocked || !history.StorePath.EndsWith(Path.Combine("Armor", "slot-offsets.json"), StringComparison.OrdinalIgnoreCase))
        {
            Fail(history.LastError ?? "slot offsets were not stored under Armor/slot-offsets.json");
            return false;
        }
        var head = history.Get("head") with { Position = new Vector3(0f, 2f, 0f), ModelPath = helmet };
        if (!history.Commit("head", head))
        {
            Fail(history.LastError ?? "head offset was not stored");
            return false;
        }
        var origin = new Vector3(helmMesh.Mesh.Positions[0], helmMesh.Mesh.Positions[1], helmMesh.Mesh.Positions[2]);
        var draw = ArmorSlotDraw.Matrix(MeshEdit.Identity, history.Get("head"));
        var moved = Vector3.Transform(origin, draw);
        if (MathF.Abs(draw.M41) > 0.0001f || MathF.Abs(draw.M42 - 2f) > 0.0001f || MathF.Abs(draw.M43) > 0.0001f || !Near(moved, new Vector3(-1f, 1f, -1f)))
        {
            Fail($"head draw translation was {moved} M42={draw.M42}");
            return false;
        }
        var parented = ArmorSlotDraw.Matrix(MeshEdit.Identity with { Position = new Vector3(4f, 0f, 0f) }, history.Get("head"));
        if (MathF.Abs(parented.M41 - 4f) > 0.0001f || MathF.Abs(parented.M42 - 2f) > 0.0001f)
        {
            Fail($"slot was not parented to the character transform M41={parented.M41} M42={parented.M42}");
            return false;
        }
        var reloaded = ArmorSlotHistory.Open(projectDirectory);
        if (!Near(reloaded.Get("head").Position, new Vector3(0f, 2f, 0f)) || reloaded.CanUndo)
        {
            Fail("reloaded head offset did not keep the translation or kept an undo stack");
            return false;
        }
        if (!history.Undo() || MathF.Abs(ArmorSlotDraw.Matrix(MeshEdit.Identity, history.Get("head")).M42) > 0.0001f)
        {
            Fail("undo did not clear the head offset");
            return false;
        }
        if (!Near(Vector3.Transform(origin, ArmorSlotDraw.Matrix(MeshEdit.Identity, history.Get("head"))), origin))
        {
            Fail("undone head draw moved the second mesh");
            return false;
        }
        if (!history.Redo() || MathF.Abs(ArmorSlotDraw.Matrix(MeshEdit.Identity, history.Get("head")).M42 - 2f) > 0.0001f)
        {
            Fail("redo did not restore the head offset");
            return false;
        }
        if (!history.Undo())
        {
            Fail("second slot undo failed");
            return false;
        }
        if (Hash(character) != characterHash || Hash(helmet) != helmetHash
            || Hash(characterSkin) != characterSkinHash || Hash(helmetSkin) != helmetSkinHash
            || Hash(Path.Combine(projectDirectory, ProjectService.ProjectFileName)) != projectHash)
        {
            Fail("armor slot edit changed a source model, a skin, or Project.json");
            return false;
        }
        if (File.Exists(helmet + ".raceforge-edit.json") || File.Exists(character + ".raceforge-edit.json"))
        {
            Fail("armor slots wrote a sidecar beside a source model");
            return false;
        }
        var tabard = new ArmorSlotState(new Vector3(0f, 3f, 0f), Vector3.Zero, Vector3.One, null);
        if (!history.Commit("tabard", tabard)
            || MathF.Abs(ArmorSlotDraw.Matrix(MeshEdit.Identity, history.Get("tabard")).M42 - 3f) > 0.0001f)
        {
            Fail("tabard offset was not stored on the draw path");
            return false;
        }
        var tabardReload = ArmorSlotHistory.Open(projectDirectory);
        if (tabardReload.Blocked
            || tabardReload.Get("tabard").Position.Y != 3f
            || tabardReload.Get("head").Position != Vector3.Zero)
        {
            Fail("tabard offset did not reload beside the undone head offset");
            return false;
        }
        if (Hash(character) != characterHash || Hash(helmet) != helmetHash
            || Hash(characterSkin) != characterSkinHash || Hash(helmetSkin) != helmetSkinHash
            || Hash(Path.Combine(projectDirectory, ProjectService.ProjectFileName)) != projectHash)
        {
            Fail("tabard offset changed a source model, a skin, or Project.json");
            return false;
        }
        return true;
    }

    private static bool CheckRaceFields(StudioSession session, string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("race field smoke had no project directory");
            return false;
        }
        const string key = "Gilgoblin-V1.1#105";
        var before = session.Database.LoadCustomRaceSnapshot(key);
        if (before is null || !before.Contains("\"raceId\": 105", StringComparison.Ordinal) || !before.Contains("UnshackledMale", StringComparison.Ordinal))
        {
            Fail("Gilgoblin snapshot was not loaded");
            return false;
        }
        var projectHash = Hash(Path.Combine(projectDirectory, ProjectService.ProjectFileName));
        var race = ProjectRace.Import(projectDirectory, before);
        if (!race.IsLoaded || race.LastError is not null || race.OriginalText != before || race.RaceId != 105 || race.Get("name") != "Gilgoblin")
        {
            Fail(race.LastError ?? "Gilgoblin import did not keep id 105 and the stored snapshot");
            return false;
        }
        var notes = race.Get("notes");
        var spells = race.Get("racialAbilities");
        if (race.Get("animations") != "Unknown"
            || race.Get("armorFit") != "Unknown"
            || !spells.Contains("15001051", StringComparison.Ordinal)
            || race.Get("description").Length != 0
            || race.Differences().Count != 0)
        {
            Fail("imported Unknown, spell, or description fields did not match the snapshot");
            return false;
        }
        if (race.SetField("notes", "changed") || race.SetField("racialAbilities", "changed") || race.SetField("raceId", "106"))
        {
            Fail("a locked race field was edited");
            return false;
        }
        if (race.Get("notes") != notes || race.Get("racialAbilities") != spells || race.RaceId != 105)
        {
            Fail("locked race fields changed");
            return false;
        }
        if (!race.SetField("name", "Gilgoblin Edited"))
        {
            Fail("name edit was not stored");
            return false;
        }
        var diffs = race.Differences();
        if (diffs.Count != 1 || diffs[0].Field != "name" || diffs[0].Original != "Gilgoblin" || diffs[0].Current != "Gilgoblin Edited")
        {
            Fail("comparison did not show only the name");
            return false;
        }
        var edited = ProjectRace.Open(projectDirectory);
        if (!edited.IsLoaded || edited.Get("name") != "Gilgoblin Edited" || edited.RaceId != 105 || edited.Differences().Count != 1)
        {
            Fail("reloaded race.json did not keep the name change and id 105");
            return false;
        }
        if (!race.Undo() || race.Get("name") != "Gilgoblin" || race.RaceId != 105 || race.Differences().Count != 0)
        {
            Fail("undo did not restore the Gilgoblin name and id 105");
            return false;
        }
        if (!race.ChangeRaceId(106) || race.RaceId != 106 || race.Differences().Count != 1 || race.Differences()[0].Field != "raceId")
        {
            Fail("change race id did not record one field");
            return false;
        }
        if (!race.Undo() || race.RaceId != 105 || race.Get("name") != "Gilgoblin" || race.Differences().Count != 0)
        {
            Fail("undo did not restore race id 105");
            return false;
        }
        var restored = ProjectRace.Open(projectDirectory);
        if (!restored.IsLoaded || restored.RaceId != 105 || restored.Get("name") != "Gilgoblin" || restored.OriginalText != before)
        {
            Fail("restored race.json did not keep id 105 and the original snapshot");
            return false;
        }
        var after = session.Database.LoadCustomRaceSnapshot(key);
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            Fail("library snapshot row changed");
            return false;
        }
        if (Hash(Path.Combine(projectDirectory, ProjectService.ProjectFileName)) != projectHash)
        {
            Fail("race fields changed Project.json");
            return false;
        }
        return true;
    }

    private static bool CheckExport(StudioSession session)
    {
        var projectDirectory = session.Projects.DirectoryPath;
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("export smoke had no project directory");
            return false;
        }
        const string key = "Gilgoblin-V1.1#105";
        var snapshot = session.Database.LoadCustomRaceSnapshot(key);
        if (snapshot is null || !snapshot.Contains("\"raceId\": 105", StringComparison.Ordinal))
        {
            Fail("export smoke could not load the Gilgoblin snapshot");
            return false;
        }
        var cube = FindCubeFixture();
        if (cube is null)
        {
            Fail("cube fixture was not found");
            return false;
        }
        var cubeHash = Hash(cube);
        var fixtureDirectory = Path.GetDirectoryName(cube)!;
        var femaleMissing = Path.Combine(fixtureDirectory, "missing-female.m2");
        var slotMissing = Path.Combine(fixtureDirectory, "missing-slot.m2");
        if (File.Exists(femaleMissing) || File.Exists(slotMissing))
        {
            Fail("export smoke found a model that was supposed to be missing");
            return false;
        }

        var race = ProjectRace.Open(projectDirectory);
        if (!race.IsLoaded || race.RaceId != 105 || !race.SetField("maleModel", cube) || !race.SetField("femaleModel", femaleMissing) || race.RaceId != 105)
        {
            Fail(race.LastError ?? "export smoke could not point the race models at the cube and a missing female path");
            return false;
        }
        var slots = ArmorSlotHistory.Open(projectDirectory);
        var missingSlot = ArmorSlotState.Empty with { ModelPath = slotMissing };
        if (slots.Blocked || !slots.Commit("head", missingSlot))
        {
            Fail(slots.LastError ?? "export smoke could not store a missing slot model path");
            return false;
        }

        var racePath = Path.Combine(projectDirectory, "Metadata", "race.json");
        var editsPath = Path.Combine(projectDirectory, "Metadata", MeshEditHistory.ProjectFileName);
        var slotsPath = ArmorSlotHistory.PathFor(projectDirectory);
        if (!File.Exists(editsPath) || !File.Exists(slotsPath))
        {
            Fail("export smoke expected model edits and slot offsets to exist");
            return false;
        }

        var raceHash = Hash(racePath);
        var failed = ProjectExport.Export(projectDirectory, session.Settings.Current.WowClientPath, new DateTimeOffset(2026, 12, 2, 21, 20, 0, TimeSpan.FromHours(-5)));
        if (failed.Status != ProjectExportStatus.Failed || failed.IsOk || failed.ExportDirectory is null || failed.ValidationPath is null)
        {
            Fail(failed.Message);
            return false;
        }
        if (failed.Message.Contains("success", StringComparison.OrdinalIgnoreCase))
        {
            Fail("failed export printed success");
            return false;
        }
        if (Hash(racePath) != raceHash || Hash(cube) != cubeHash || File.Exists(femaleMissing))
        {
            Fail("failed export changed race.json or the cube fixture");
            return false;
        }
        var failedLines = File.ReadAllLines(failed.ValidationPath);
        if (failedLines.Length == 0 || failedLines[0] != "Result: Failed" || File.ReadAllText(failed.ValidationPath).Contains("success", StringComparison.OrdinalIgnoreCase))
        {
            Fail("failed export validation did not stay Failed");
            return false;
        }
        var failedRequired = ReportSection(failedLines, "Missing required models:");
        var failedAnimations = ReportSection(failedLines, "Animations:");
        var failedCopied = ReportSection(failedLines, "Copied files:");
        if (failedRequired.Length != 1 || failedRequired[0] != "female: " + femaleMissing)
        {
            Fail("failed export did not list only the missing female model");
            return false;
        }
        if (failedAnimations.Length != 1 || failedAnimations[0] != "Unknown" || failedAnimations[0].Contains("present", StringComparison.OrdinalIgnoreCase))
        {
            Fail("failed export did not report animations as Unknown");
            return false;
        }
        var maleCopy = Path.Combine(failed.ExportDirectory, "Models", "male", "cube.m2");
        if (!File.Exists(maleCopy) || Hash(maleCopy) != cubeHash || !failedCopied.Contains("Models/male/cube.m2")
            || !failedCopied.Contains("Metadata/race.json") || !failedCopied.Contains("Metadata/model-edits.json") || !failedCopied.Contains("Armor/slot-offsets.json"))
        {
            Fail("failed export did not copy the cube and the project files that exist");
            return false;
        }
        if (Directory.Exists(Path.Combine(failed.ExportDirectory, "Models", "female"))
            && Directory.EnumerateFiles(Path.Combine(failed.ExportDirectory, "Models", "female"), "*", SearchOption.AllDirectories).Any())
        {
            Fail("failed export copied the missing female model");
            return false;
        }
        if (!ReportSection(failedLines, "Missing slot models:").Contains("head: " + slotMissing))
        {
            Fail("failed export did not list the missing slot model");
            return false;
        }
        if (HasForbiddenExport(failed.ExportDirectory))
        {
            Fail("failed export wrote a DBC, MPQ, SQL, or C++ file");
            return false;
        }
        if (!string.Equals(snapshot, session.Database.LoadCustomRaceSnapshot(key), StringComparison.Ordinal)
            || session.Database.LoadCustomRaces().First(row => row.PackageKey == key).RaceId != 105)
        {
            Fail("failed export changed the library snapshot or race id 105");
            return false;
        }

        if (!race.SetField("femaleModel", cube) || race.RaceId != 105)
        {
            Fail("export smoke could not point the female model at the cube");
            return false;
        }
        raceHash = Hash(racePath);
        var ok = ProjectExport.Export(projectDirectory, session.Settings.Current.WowClientPath, new DateTimeOffset(2026, 12, 2, 21, 21, 0, TimeSpan.FromHours(-5)));
        if (ok.Status != ProjectExportStatus.Ok || !ok.IsOk || ok.ExportDirectory is null || ok.ValidationPath is null)
        {
            Fail(ok.Message);
            return false;
        }
        if (ok.Message.Contains("success", StringComparison.OrdinalIgnoreCase) || Hash(racePath) != raceHash || Hash(cube) != cubeHash)
        {
            Fail("Ok export printed success or changed a source file");
            return false;
        }
        var okLines = File.ReadAllLines(ok.ValidationPath);
        var okRequired = ReportSection(okLines, "Missing required models:");
        var okAnimations = ReportSection(okLines, "Animations:");
        var okCopied = ReportSection(okLines, "Copied files:");
        if (okLines.Length == 0 || okLines[0] != "Result: Ok" || okRequired.Length != 1 || okRequired[0] != "none")
        {
            Fail("Ok export validation still listed a missing required model");
            return false;
        }
        if (okAnimations.Length != 1 || okAnimations[0] != "Unknown" || okAnimations[0].Contains("present", StringComparison.OrdinalIgnoreCase))
        {
            Fail("Ok export did not report animations as Unknown");
            return false;
        }
        var femaleCopy = Path.Combine(ok.ExportDirectory, "Models", "female", "cube.m2");
        var okMale = Path.Combine(ok.ExportDirectory, "Models", "male", "cube.m2");
        if (!File.Exists(okMale) || !File.Exists(femaleCopy) || Hash(okMale) != cubeHash || Hash(femaleCopy) != cubeHash
            || !okCopied.Contains("Models/male/cube.m2") || !okCopied.Contains("Models/female/cube.m2"))
        {
            Fail("Ok export did not copy both model files");
            return false;
        }
        if (!ReportSection(okLines, "Missing slot models:").Contains("head: " + slotMissing) || HasForbiddenExport(ok.ExportDirectory))
        {
            Fail("Ok export dropped the missing slot model or wrote a forbidden file");
            return false;
        }
        if (!string.Equals(snapshot, session.Database.LoadCustomRaceSnapshot(key), StringComparison.Ordinal)
            || session.Database.LoadCustomRaces().First(row => row.PackageKey == key).RaceId != 105)
        {
            Fail("Ok export changed the library snapshot or race id 105");
            return false;
        }

        var projects = session.Settings.Current.ProjectsDirectory;
        if (string.IsNullOrWhiteSpace(projects))
        {
            Fail("export smoke had no projects directory");
            return false;
        }
        var empty = session.Projects.Create("Export Empty", projects, null, "no race.json");
        if (!empty.Ok || session.Projects.DirectoryPath is null)
        {
            Fail(empty.Message);
            return false;
        }
        var noRace = ProjectExport.Export(session.Projects.DirectoryPath, session.Settings.Current.WowClientPath, new DateTimeOffset(2026, 12, 2, 21, 22, 0, TimeSpan.FromHours(-5)));
        if (noRace.Status != ProjectExportStatus.Failed || noRace.ValidationPath is null || noRace.Message.Contains("success", StringComparison.OrdinalIgnoreCase))
        {
            Fail(noRace.Message);
            return false;
        }
        var noRaceLines = File.ReadAllLines(noRace.ValidationPath);
        if (noRaceLines.Length == 0 || noRaceLines[0] != "Result: Failed"
            || !noRaceLines.Any(line => line.Contains("no Metadata/race.json", StringComparison.Ordinal))
            || ReportSection(noRaceLines, "Copied files:").Length != 1
            || ReportSection(noRaceLines, "Copied files:")[0] != "none")
        {
            Fail("export without race.json was not Failed");
            return false;
        }
        if (noRace.ExportDirectory is not null && Directory.EnumerateFiles(noRace.ExportDirectory, "*.m2", SearchOption.AllDirectories).Any())
        {
            Fail("export without race.json copied a model");
            return false;
        }
        if (!string.Equals(snapshot, session.Database.LoadCustomRaceSnapshot(key), StringComparison.Ordinal)
            || session.Database.LoadCustomRaces().First(row => row.PackageKey == key).RaceId != 105)
        {
            Fail("export changed the library snapshot or race id 105");
            return false;
        }

        Console.WriteLine("Export case missing female: Failed");
        Console.WriteLine("Export case both models: Ok");
        return true;
    }

    private static bool CheckSequences(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("sequence smoke had no project directory");
            return false;
        }
        var folder = Path.Combine(Path.GetTempPath(), "raceforge-sequence-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteOneSequence(folder);
        var model = Path.Combine(folder, "one-sequence.m2");
        var skin = Path.Combine(folder, "one-sequence00.skin");
        var modelHash = Hash(model);
        var skinHash = Hash(skin);
        var parsed = M2Parser.Parse(model);
        if (!parsed.Ok || parsed.Mesh is null || parsed.Mesh.Sequences.Count != 1)
        {
            Fail(parsed.Message);
            return false;
        }
        var sequence = parsed.Mesh.Sequences[0];
        if (sequence.Id != 1 || sequence.Name != "Death" || sequence.Label != "1 Death")
        {
            Fail($"one-sequence fixture reported {sequence.Label}");
            return false;
        }
        if (parsed.Mesh.Sequences.Any(item => item.Id is 0 or 4 or 16))
        {
            Fail("one-sequence fixture listed an idle, walk, or attack id that is not in the file");
            return false;
        }
        var tail = new FileInfo(model).Length - BitConverter.ToInt32(File.ReadAllBytes(model), M2Parser.SequenceArrayField + 4);
        if (BitConverter.ToInt32(File.ReadAllBytes(model), M2Parser.SequenceArrayField) != 1 || tail != M2Parser.SequenceStride)
        {
            Fail("one-sequence fixture did not write one 64-byte sequence record");
            return false;
        }

        var history = AnimationAssignmentHistory.Open(projectDirectory);
        if (history.Blocked || !history.Assign(CharacterSlot.Stand.Id, sequence.Id) || !history.Assign(CharacterSlot.Walk.Id, sequence.Id))
        {
            Fail(history.LastError ?? "sequence assignment was not stored");
            return false;
        }
        if (!history.Undo() || history.Get(CharacterSlot.Stand.Id) != sequence.Id || history.Get(CharacterSlot.Walk.Id) is not null)
        {
            Fail("undo removed the stand assignment or kept the walk assignment");
            return false;
        }
        var missing = history.Missing(parsed.Mesh.Sequences);
        if (!missing.Contains(CharacterSlot.Walk) || !missing.Contains(CharacterSlot.AttackUnarmed) || missing.Contains(CharacterSlot.Stand))
        {
            Fail("missing essential slots were not reported from the surviving assignment");
            return false;
        }
        if (missing.Any(slot => parsed.Mesh.Sequences.Any(item => item.Id == slot.AnimationId)))
        {
            Fail("a missing slot was filled with a sequence the file does not contain");
            return false;
        }
        var reloaded = AnimationAssignmentHistory.Open(projectDirectory);
        if (reloaded.Blocked || reloaded.CanUndo || reloaded.Get(CharacterSlot.Stand.Id) != sequence.Id || reloaded.Get(CharacterSlot.Walk.Id) is not null)
        {
            Fail("reloaded assignments did not keep the stand sequence with an empty undo stack");
            return false;
        }
        if (Hash(model) != modelHash || Hash(skin) != skinHash)
        {
            Fail("sequence assignment changed the source model or the skin");
            return false;
        }
        Console.WriteLine($"Sequence count: cube 0, one-sequence {parsed.Mesh.Sequences.Count}");
        return true;
    }

    private static bool CheckStudioTools()
    {
        var point = new[] { 1f, 0f, 0f };
        var normal = new[] { 0f, 1f, 0f };
        var turned = CustomAnimation.TransformBody(point, normal, 2f, 90f);
        if (Math.Abs(turned.Positions[0]) > 0.001f || Math.Abs(turned.Positions[1] - 1f) > 0.001f || Math.Abs(turned.Positions[2] - 2f) > 0.001f)
        {
            Fail($"frame lift and turn produced {turned.Positions[0]}, {turned.Positions[1]}, {turned.Positions[2]}");
            return false;
        }
        var blend = CustomAnimation.Blend(
            new AnimFrame { LiftZ = 0, Bones = [new BoneAdjustment { Index = 1, RotationX = 0 }] },
            new AnimFrame { LiftZ = 4, Bones = [new BoneAdjustment { Index = 1, RotationX = 10 }] },
            0.5f);
        if (Math.Abs(blend.LiftZ - 2f) > 0.001f || blend.Bones.Count != 1 || Math.Abs(blend.Bones[0].RotationX - 5f) > 0.001f)
        {
            Fail("frame blend did not meet halfway");
            return false;
        }
        if (ArmorBox.Mesh.VertexCount != 24 || ArmorBox.Mesh.IndexCount != 36)
        {
            Fail($"armor box is {ArmorBox.Mesh.VertexCount} vertices and {ArmorBox.Mesh.IndexCount} indices");
            return false;
        }
        var sql = RacialSpells.SearchSql("INSERT INTO spell_dbc VALUES (133, 'Fireball');\nINSERT INTO spell_dbc VALUES (1, 'Firebolt');", "Fireball");
        if (sql.Count != 1 || !sql[0].Contains("133", StringComparison.Ordinal))
        {
            Fail("spell SQL search did not keep the Fireball line");
            return false;
        }
        var directory = Path.Combine(Path.GetTempPath(), "raceforge-viewer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var saved = RacialSpells.Save(directory, [new RacialSpell { SpellId = "133", VisualSpellId = "204", Notes = "copied" }]);
        var loaded = RacialSpells.Load(directory);
        if (loaded.Count != 1 || loaded[0].SpellId != "133" || loaded[0].VisualSpellId != "204")
        {
            Fail($"racial list at {saved} did not round-trip");
            return false;
        }
        if (KeyBoneNames.Name(6) != "Head" || KeyBoneNames.Name(26) != "Root" || KeyBoneNames.Name(65) != "HandL" || KeyBoneNames.Name(46) is not null || KeyBoneNames.Name(81) != "ForearmL")
        {
            Fail("key-bone names did not match the published ids");
            return false;
        }
        var guard = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaceForgeStudio",
            "casc-cache",
            "creature",
            "humanmaleguard",
            "humanmaleguard.m2");
        if (File.Exists(guard))
        {
            var parsed = M2Parser.Parse(guard);
            var head = parsed.Mesh?.Bones.FirstOrDefault(bone => bone.KeyName == "Head");
            if (!parsed.Ok || parsed.Mesh is null || parsed.Mesh.Version < 264 || parsed.Mesh.Bones.Count != 103 || head is null || head.Index != 13 || head.ParentIndex < -1)
            {
                Fail(parsed.Message);
                return false;
            }
            if (parsed.Mesh.Submeshes.Count != 5 || parsed.Mesh.Submeshes[0].Id != 0 || parsed.Mesh.Submeshes[0].IndexStart != 0 || parsed.Mesh.Submeshes[0].IndexCount != 1698)
            {
                Fail($"humanmaleguard submeshes were {parsed.Mesh.Submeshes.Count}");
                return false;
            }
            var hiddenFirst = M2Parser.IndicesExcept(parsed.Mesh.Indices, parsed.Mesh.Submeshes, [0]);
            var hiddenNone = M2Parser.IndicesExcept(parsed.Mesh.Indices, parsed.Mesh.Submeshes, []);
            if (hiddenFirst is null || hiddenNone is not null || hiddenFirst.Length != parsed.Mesh.Indices.Length - 1698)
            {
                Fail($"hiding the guard's first submesh left {hiddenFirst?.Length.ToString() ?? "nothing"}");
                return false;
            }
            var posedPositions = (float[])parsed.Mesh.Positions.Clone();
            posedPositions[0] = 123.25f;
            var posedPath = Path.Combine(Path.GetTempPath(), "raceforge-posed-" + Guid.NewGuid().ToString("N") + ".obj");
            var before = new FileInfo(guard).Length;
            var posed = ObjFile.Write(parsed.Mesh, posedPath, posedPositions, parsed.Mesh.Normals, hiddenFirst);
            var posedText = posed.Ok && posed.Path is not null && File.Exists(posed.Path) ? File.ReadAllText(posed.Path) : "";
            if (File.Exists(posedPath))
                File.Delete(posedPath);
            if (!posed.Ok || !posedText.Contains("v 123.25", StringComparison.Ordinal) || !posed.Message.Contains("418 triangles", StringComparison.Ordinal) || new FileInfo(guard).Length != before)
            {
                Fail(posed.Message);
                return false;
            }
            Console.WriteLine($"Retail guard: {parsed.Mesh.Bones.Count} bones, Head is bone {head.Index}, {parsed.Mesh.Sequences.Count} sequences, {parsed.Mesh.Submeshes.Count} submeshes, hiding the first leaves {hiddenFirst.Length} indices");
        }
        else
        {
            Console.WriteLine("Retail guard: not in the local cache");
        }
        var female = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaceForgeStudio",
            "casc-cache",
            "character",
            "human",
            "female",
            "humanfemale.m2");
        if (File.Exists(female))
        {
            var textureId = M2Parser.FirstTextureFileDataId(female);
            if (textureId != 1034536)
            {
                Fail($"humanfemale TXID was {textureId?.ToString() ?? "missing"}, expected 1034536");
                return false;
            }
            var stored = M2Parser.TextureFiles(female);
            if (stored.Count != 1 || stored[0].Slot != 1 || stored[0].FileDataId != 1034536)
            {
                Fail($"humanfemale stored textures were {stored.Count}");
                return false;
            }
            Console.WriteLine($"Retail texture id: {textureId}");
        }
        else
        {
            Console.WriteLine("Retail texture id: humanfemale.m2 is not in the local cache");
        }
        var front = Views.ModelViewport.FrontView;
        var side = Views.ModelViewport.SideView;
        var back = Views.ModelViewport.BackView;
        var above = Views.ModelViewport.AboveView;
        if (front.Pitch != 0.35f || side.Pitch != 0.35f || back.Pitch != 0.35f
            || Math.Abs(side.Yaw - (front.Yaw + MathF.PI / 2f)) > 0.0001f
            || Math.Abs(back.Yaw - (front.Yaw + MathF.PI)) > 0.0001f
            || above.Pitch != 1.2f)
        {
            Fail("Camera presets are not the front, side, back, and above views");
            return false;
        }
        Console.WriteLine("Camera presets: front, side, back, above Ok");
        if (typeof(Views.ModelViewport).GetMethod("LookAt") is null)
        {
            Fail("Frame bone cannot point the camera at a pivot");
            return false;
        }
        Console.WriteLine("Frame bone: Ok");
        var childBone = new ViewModels.BoneNode(2, "child");
        var parentBone = new ViewModels.BoneNode(1, "parent");
        parentBone.Children.Add(childBone);
        if (ViewModels.BoneNode.Find([parentBone], 2) != childBone || ViewModels.BoneNode.Find([parentBone], 9) is not null)
        {
            Fail("Parent bone lookup did not find the child");
            return false;
        }
        Console.WriteLine("Parent bone lookup: Ok");
        var headBone = new ViewModels.BoneNode(13, "13 Head parent 12 pivot 0, 0, 1", named: true);
        var handBone = new ViewModels.BoneNode(14, "14 HandR parent 13 pivot 0, 0, 0", named: true);
        if (!headBone.IsKey("Head") || handBone.IsKey("Head") || !handBone.IsKey("HandR"))
        {
            Fail("Head and Root lookup matched the wrong key bone");
            return false;
        }
        Console.WriteLine("Key bone shortcut: Ok");
        ViewModels.GeosetRow? only = null;
        var part = new ViewModels.GeosetRow(0, 12, 9, static () => { }, picked => only = picked);
        part.OnlyThisCommand.Execute(null);
        if (!ReferenceEquals(only, part)
            || !part.Matches("") || !part.Matches("12") || !part.Matches("0") || part.Matches("99") || !part.Matches("triangles"))
        {
            Fail("Part filter or Only this did not match the chosen row");
            return false;
        }
        var copiedRow = typeof(ViewModels.ViewportViewModel).GetProperty("RacialRow");
        if (copiedRow is null || !copiedRow.CanWrite)
        {
            Fail("Copied spell row is not editable");
            return false;
        }
        Console.WriteLine("Copied spell row: editable");
        if (typeof(ViewModels.ViewportViewModel).GetProperty("ResetFrameBonesCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ResetSlotPlacementCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("HideAllPartsCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("HoldFrameCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("RemoveRacialCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectParentBoneCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SlotScaleXPlusCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SlotScaleZMinusCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("NamedBonesOnly") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("CopyBoneToNextCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ClearBoneFilterCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ClearPartFilterCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ClearSequenceFilterCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ClearSpellQueryCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("NextNamedBoneCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("PreviousNamedBoneCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("InsertHalfwayCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("NextSequenceCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("PreviousSequenceCommand") is null
            || typeof(ViewModels.AssetBrowserViewModel).GetProperty("ClearModelSearchCommand") is null
            || typeof(ViewModels.AssetBrowserViewModel).GetProperty("FirstModelsCommand") is null
            || typeof(ViewModels.AssetBrowserViewModel).GetProperty("AllFoldersCommand") is null
            || typeof(ViewModels.AssetBrowserViewModel).GetProperty("LastModelsCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SwapWithNextCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SwapWithPreviousCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("CopyBodyToNextCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ResetFrameBodyCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectHeadCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectRootCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectHandLCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectHandRCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectChestCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectWaistCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectShoulderLCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectShoulderRCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectFootLCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SelectFootRCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("PlaySequenceCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("PreviewArmorCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("AddSkeletonPointCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("EditSdCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("EditHdCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ParentSkeletonCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("DeleteSkeletonPointCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("NameSkeletonHeadCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ChooseHeadPointCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SlotHeightPlusCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SlotAnglePlusCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("SlotSizePlusCommand") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ShowTriangles") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("ShowSkeleton") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("DrawOnModel") is null
            || typeof(ViewModels.ViewportViewModel).GetProperty("EraseOnModel") is null)
        {
            Fail("A viewer command is missing");
            return false;
        }
        var held = new List<AnimFrame>
        {
            new()
            {
                LiftZ = 1.5f,
                TurnDegrees = 20,
                Bones = [new BoneAdjustment { Index = 3, RotationX = 10 }]
            }
        };
        if (CustomAnimation.InsertCopies(held, 0, 2) != 2
            || held.Count != 3
            || held[1].LiftZ != 1.5f
            || held[2].TurnDegrees != 20
            || ReferenceEquals(held[0].Bones[0], held[1].Bones[0])
            || held[1].Bones[0].RotationX != 10
            || CustomAnimation.InsertCopies(held, 0, 61) != 0
            || held.Count != 3)
        {
            Fail("Hold did not copy the pose after the current frame");
            return false;
        }
        Console.WriteLine("Hold frame copies: Ok");
        var posedLabel = CustomAnimation.FrameLabel(0, new AnimFrame
        {
            LiftZ = 1,
            TurnDegrees = 15,
            Bones = [new BoneAdjustment { Index = 2, RotationZ = 5 }]
        });
        var stillLabel = CustomAnimation.FrameLabel(1, new AnimFrame());
        if (posedLabel != "Frame 1  raise 1  turn 15  1 bone" || stillLabel != "Frame 2  raise 0  turn 0")
        {
            Fail(posedLabel + " | " + stillLabel);
            return false;
        }
        Console.WriteLine("Frame row label: Ok");
        var nextFrame = new AnimFrame { Bones = [new BoneAdjustment { Index = 4, RotationX = 1 }, new BoneAdjustment { Index = 5, RotationY = 2 }] };
        CustomAnimation.ReplaceBone(nextFrame, new BoneAdjustment { Index = 4, RotationX = 9 });
        if (nextFrame.Bones.Count != 2 || nextFrame.Bones.Any(bone => bone.Index == 4 && bone.RotationX != 9) || nextFrame.Bones.Count(bone => bone.Index == 4) != 1)
        {
            Fail("Copy bone to next frame did not replace that bone");
            return false;
        }
        Console.WriteLine("Copy bone to next frame: Ok");
        if (CustomAnimation.StepIndex(-1, 0, 1) != -1
            || CustomAnimation.StepIndex(-1, 3, 1) != 0
            || CustomAnimation.StepIndex(-1, 3, -1) != 2
            || CustomAnimation.StepIndex(2, 3, 1) != 0
            || CustomAnimation.StepIndex(0, 3, -1) != 2)
        {
            Fail("Named bone stepping did not wrap the list");
            return false;
        }
        Console.WriteLine("Named bone step: Ok");
        var halfway = CustomAnimation.Blend(
            new AnimFrame { LiftZ = 0, TurnDegrees = 0, Bones = [new BoneAdjustment { Index = 1, RotationX = 0 }] },
            new AnimFrame { LiftZ = 4, TurnDegrees = 20, Bones = [new BoneAdjustment { Index = 1, RotationX = 10 }] },
            0.5f);
        if (halfway.LiftZ != 2 || halfway.TurnDegrees != 10 || halfway.Bones.Count != 1 || halfway.Bones[0].RotationX != 5)
        {
            Fail("Halfway pose was not the blend between the two frames");
            return false;
        }
        Console.WriteLine("Halfway pose: Ok");
        var order = new List<AnimFrame> { new() { LiftZ = 1 }, new() { LiftZ = 2 }, new() { LiftZ = 3 } };
        if (!CustomAnimation.TrySwap(order, 0) || order[0].LiftZ != 2 || order[1].LiftZ != 1 || order[2].LiftZ != 3
            || CustomAnimation.TrySwap(order, 2))
        {
            Fail("Swap with next did not trade the two frames");
            return false;
        }
        Console.WriteLine("Swap frames: Ok");
        Console.WriteLine("Viewer tools: lift, blend, armor box, racial copy, reset frame bones, reset placement, hide all parts Ok");
        return true;
    }

    private static bool CheckReadiness(string root)
    {
        var closed = RaceReadiness.Check(null);
        if (closed.Count != 1 || closed[0].Done || !closed[0].Text.Contains("No project", StringComparison.Ordinal)
            || !RaceReadiness.Summary(closed).Contains("Next: Project", StringComparison.Ordinal))
        {
            Fail("An empty checklist claimed a project was open");
            return false;
        }
        if (typeof(ViewModels.PropertiesViewModel).GetProperty("RefreshChecklistCommand") is null
            || typeof(ViewModels.PropertiesViewModel).GetProperty("RaceChecklist") is null)
        {
            Fail("The race checklist is not on the properties panel");
            return false;
        }

        var dir = Path.Combine(root, "readiness");
        var imported = ProjectRace.Import(dir, "{\"packageKey\":\"smoke-readiness\",\"name\":\"Unknown\"}");
        if (!imported.IsLoaded)
        {
            Fail(imported.LastError ?? "The readiness race was not stored");
            return false;
        }
        var lines = RaceReadiness.Check(dir);
        if (!lines.Any(line => line.Title == "Name" && !line.Done)
            || !lines.Any(line => line.Title == "Male model" && !line.Done)
            || !lines.Any(line => line.Title == "ChrRaces" && !line.Done && line.Detail.Contains("not filled with 0", StringComparison.Ordinal)))
        {
            Fail("The checklist filled a missing name, model, or ChrRaces column");
            return false;
        }

        var body = Path.Combine(dir, "body");
        M2Fixture.WriteCube(body);
        var cube = Path.Combine(body, "cube.m2");
        if (!imported.SetField("name", "Smoke Race") || !imported.SetField("maleModel", cube))
        {
            Fail("The readiness race did not store the name and male model");
            return false;
        }
        var again = RaceReadiness.Check(dir);
        if (!again.Any(line => line.Title == "Name" && line.Done && line.Detail == "Smoke Race")
            || !again.Any(line => line.Title == "Male model" && line.Done)
            || again.Any(line => line.Title == "ChrRaces" && line.Done))
        {
            Fail("The checklist did not keep the stored name and the missing ChrRaces columns");
            return false;
        }
        Console.WriteLine("Race checklist: Ok");
        return true;
    }

    private static bool CheckPlayback(string root)
    {
        var far = ArmorPaint.WorldRadius(18f, 8f, 400f);
        var near = ArmorPaint.WorldRadius(18f, 2f, 400f);
        if (!(far > near))
        {
            Fail("Zoom did not shrink the armor brush");
            return false;
        }
        var stamp = ArmorPaint.Stamp(Vector3.Zero, Vector3.UnitZ, near);
        var merged = ArmorPaint.Merge(stamp, stamp);
        if (stamp.Indices.Length != 12 || merged.VertexCount != stamp.VertexCount * 2)
        {
            Fail("Armor stamp did not build a patch");
            return false;
        }
        uint[] triangles = [0, 1, 2, 3, 4, 5];
        float[] positions = [0, 0, 0, 1, 0, 0, 0, 1, 0, 10, 0, 0, 11, 0, 0, 10, 1, 0];
        var erased = new HashSet<TriangleKey>();
        MeshErase.Collect(erased, positions, triangles, Vector3.Zero, 1.5f);
        var left = MeshErase.Filter(triangles, erased);
        if (erased.Count != 1 || left.Length != 3)
        {
            Fail("Erase did not hide only the near triangle");
            return false;
        }

        var older = PlaybackMesh(260, BoneTrackPlayback.InFileFlag, [BoneTrackSet.Empty]);
        var stopped = BoneTrackPlayback.Decide(older, 0);
        if (stopped.Ready || !stopped.Message.Contains("264", StringComparison.Ordinal))
        {
            Fail(stopped.Message);
            return false;
        }
        var retailKeys = new BoneTrackSet
        {
            Translation = new ScalarTrack<VecKey>
            {
                Interpolation = 1,
                GlobalSequence = ushort.MaxValue,
                BySequence = [new[] { new VecKey(0, Vector3.Zero), new VecKey(1000, Vector3.UnitZ) }]
            }
        };
        var retail = BoneTrackPlayback.Decide(PlaybackMesh(274, BoneTrackPlayback.InFileFlag, [retailKeys]), 0);
        if (!retail.Ready)
        {
            Fail("A version 274 sequence stored in the file did not play. " + retail.Message);
            return false;
        }
        var external = BoneTrackPlayback.Decide(PlaybackMesh(264, 0, [BoneTrackSet.Empty]), 0);
        if (external.Ready || !external.Message.Contains("not beside the model", StringComparison.Ordinal))
        {
            Fail(external.Message);
            return false;
        }
        var hermite = new BoneTrackSet
        {
            Translation = new ScalarTrack<VecKey>
            {
                Interpolation = 2,
                CurveNotSampled = true,
                BySequence = [Array.Empty<VecKey>()]
            }
        };
        var curves = BoneTrackPlayback.Decide(PlaybackMesh(264, BoneTrackPlayback.InFileFlag, [hermite]), 0);
        if (curves.Ready || !curves.Message.Contains("Hermite", StringComparison.Ordinal))
        {
            Fail(curves.Message);
            return false;
        }

        var folder = Path.Combine(root, "tracked-playback");
        M2Fixture.WriteTrackedTranslation(folder);
        var parsed = M2Parser.Parse(Path.Combine(folder, "tracked.m2"));
        if (!parsed.Ok || parsed.Mesh is null)
        {
            Fail(parsed.Message);
            return false;
        }
        var start = BoneTrackPlayback.At(parsed.Mesh, 0, 0);
        var end = BoneTrackPlayback.At(parsed.Mesh, 0, 1000);
        if (start is null || end is null
            || MathF.Abs(start.Positions[2]) > 0.001f
            || MathF.Abs(end.Positions[2] - 2f) > 0.001f
            || end.Joints.Length != 1
            || MathF.Abs(end.Joints[0].Z - 2f) > 0.001f)
        {
            Fail("Version 264 translation track did not move the vertex and the joint");
            return false;
        }
        // A skeleton edit plays on top of the track: the joint keeps the track's rise and gains the edit's move.
        var edited = BoneTrackPlayback.At(parsed.Mesh, 0, 1000, [new BoneAdjustment { Index = 0, TranslationX = 0.5f }]);
        if (edited is null || Vector3.Distance(edited.Joints[0] - end.Joints[0], new Vector3(0.5f, 0, 0)) > 0.001f
            || MathF.Abs(edited.Positions[2] - 2f) > 0.001f)
        {
            Fail("a skeleton edit was not laid over the playing sequence");
            return false;
        }
        // Written into the model with a move and a turn (as Export to WoW 3.3.5 does), it plays exactly what the view shows: the translation keys
        // are shifted, and the bone that had no rotation keys gets one.
        BoneAdjustment[] bake = [new BoneAdjustment { Index = 0, TranslationX = 0.5f, RotationZ = 30 }];
        var trackedBytes = File.ReadAllBytes(Path.Combine(folder, "tracked.m2"));
        var bakedBytes = new List<byte>(trackedBytes);
        var baked = SkeletonBake.Apply(bakedBytes, trackedBytes, bake, parsed.Mesh.Sequences, _ => null);
        File.WriteAllBytes(Path.Combine(folder, "baked.m2"), bakedBytes.ToArray());
        File.Copy(Path.Combine(folder, "tracked00.skin"), Path.Combine(folder, "baked00.skin"), overwrite: true);
        var bakedMesh = M2Parser.Parse(Path.Combine(folder, "baked.m2")).Mesh;
        foreach (var ms in new uint[] { 0, 400, 1000 })
        {
            var want = BoneTrackPlayback.At(parsed.Mesh, 0, ms, bake);
            var got = bakedMesh is null ? null : BoneTrackPlayback.At(bakedMesh, 0, ms);
            if (baked.Tracks != 2 || want is null || got is null || want.Positions.Zip(got.Positions).Any(pair => MathF.Abs(pair.First - pair.Second) > 0.002f))
            {
                Fail($"the exported model does not play the skeleton edit as the view does at {ms} ms ({baked.Tracks} tracks).");
                return false;
            }
        }
        var lines = SkeletonMarks.Lines(parsed.Mesh.Bones, end.Joints, [new Vector3(1f, 0f, 0f)]);
        if (lines.Length < 12)
        {
            Fail("Skeleton marker lines were not built");
            return false;
        }
        Console.WriteLine("Sequence playback: Ok");
        return true;
    }

    private static ModelMesh PlaybackMesh(int version, uint flags, IReadOnlyList<BoneTrackSet> tracks) => new()
    {
        SourcePath = "memory",
        SkinPath = "memory",
        Name = "memory",
        Version = version,
        Positions = [0, 0, 0, 1, 0, 0, 0, 1, 0],
        Normals = [0, 0, 1, 0, 0, 1, 0, 0, 1],
        Indices = [0, 1, 2],
        BoundsMin = Vector3.Zero,
        BoundsMax = Vector3.One,
        Sequences = [new AnimationSequence(0, 0, 0, "Stand", 1000, flags)],
        Bones = [new ModelBone(0, -1, Vector3.Zero)],
        Uvs = new float[6],
        BoneWeights = new byte[12],
        BoneIndices = new byte[12],
        Notes = [],
        BoneTracks = tracks
    };

    private static bool CheckBones()
    {
        var cube = FindCubeFixture();
        if (cube is null)
        {
            Fail("bone smoke could not find the cube fixture");
            return false;
        }
        var fixtures = Path.GetDirectoryName(Path.GetDirectoryName(cube));
        if (fixtures is null)
        {
            Fail("bone smoke could not find the fixtures directory");
            return false;
        }
        var existing = Directory.EnumerateFiles(fixtures, "*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".m2", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".skin", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hashes = existing.ToDictionary(file => file, Hash, StringComparer.OrdinalIgnoreCase);
        var storedCube = M2Parser.Parse(cube);
        if (!storedCube.Ok || storedCube.Mesh is null || storedCube.Mesh.Bones.Count != 0 || storedCube.Mesh.VertexCount != 8)
        {
            Fail(storedCube.Message);
            return false;
        }

        var folder = Path.Combine(Path.GetTempPath(), "raceforge-bones-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteTwoBones(folder);
        var model = Path.Combine(folder, "two-bones.m2");
        var parsed = M2Parser.Parse(model);
        if (!parsed.Ok || parsed.Mesh is null || parsed.Mesh.Bones.Count != 2 || parsed.Mesh.VertexCount != 8)
        {
            Fail(parsed.Message);
            return false;
        }
        if (parsed.Mesh.Bones[0].ParentIndex != -1 || parsed.Mesh.Bones[1].ParentIndex != 0)
        {
            Fail($"two-bone fixture parents were {parsed.Mesh.Bones[0].ParentIndex} and {parsed.Mesh.Bones[1].ParentIndex}");
            return false;
        }
        var bytes = File.ReadAllBytes(model);
        var count = BitConverter.ToInt32(bytes, M2Parser.BoneArrayField);
        var offset = BitConverter.ToInt32(bytes, M2Parser.BoneArrayField + 4);
        if (count != 2 || bytes.Length - offset != 2 * M2Parser.BoneStride)
        {
            Fail("two-bone fixture did not write two 88-byte bone records");
            return false;
        }
        var firstParent = BitConverter.ToInt16(bytes, offset + M2Parser.BoneParentField);
        var secondParent = BitConverter.ToInt16(bytes, offset + M2Parser.BoneStride + M2Parser.BoneParentField);
        if (firstParent != -1 || secondParent != 0)
        {
            Fail($"two-bone parent fields were {firstParent} and {secondParent}");
            return false;
        }
        foreach (var file in existing)
        {
            if (Hash(file) != hashes[file])
            {
                Fail($"bone fixture changed {file}");
                return false;
            }
        }
        Console.WriteLine($"Bone count: cube {storedCube.Mesh.Bones.Count}, two-bone {parsed.Mesh.Bones.Count}");
        return true;
    }

    private static bool CheckTexture()
    {
        var cube = FindCubeFixture();
        if (cube is null)
        {
            Fail("texture smoke could not find the cube fixture");
            return false;
        }
        var fixtures = Path.GetDirectoryName(Path.GetDirectoryName(cube));
        if (fixtures is null)
        {
            Fail("texture smoke could not find the fixtures directory");
            return false;
        }
        var existing = Directory.EnumerateFiles(fixtures, "*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".m2", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".skin", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hashes = existing.ToDictionary(file => file, Hash, StringComparer.OrdinalIgnoreCase);

        var folder = Path.Combine(Path.GetTempPath(), "raceforge-texture-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteTexturedCube(folder);
        var decoded = BlpImage.Decode(Path.Combine(folder, "textured.blp"));
        if (!decoded.Ok || decoded.Image is null || decoded.Image.Width <= 0 || decoded.Image.Height <= 0)
        {
            Fail(decoded.Message);
            return false;
        }
        if (decoded.Image.PixelCount != decoded.Image.Width * decoded.Image.Height
            || decoded.Image.Rgba.Length != decoded.Image.PixelCount * 4)
        {
            Fail($"texture pixel count {decoded.Image.PixelCount} did not match {decoded.Image.Width} by {decoded.Image.Height}");
            return false;
        }
        if (decoded.Image.Width != 2 || decoded.Image.Height != 2 || decoded.Image.PixelCount != 4)
        {
            Fail($"checker was {decoded.Image.Width} by {decoded.Image.Height}");
            return false;
        }
        if (!PixelIs(decoded.Image, 0, 255, 0, 0) || !PixelIs(decoded.Image, 1, 0, 255, 0)
            || !PixelIs(decoded.Image, 2, 0, 0, 255) || !PixelIs(decoded.Image, 3, 255, 255, 0))
        {
            Fail("palettized BLP pixels were not the BGRX colors written into the fixture");
            return false;
        }
        var header = File.ReadAllBytes(Path.Combine(folder, "textured.blp"));
        header[BlpImage.ColorEncodingField] = 2;
        var dxt = BlpImage.Decode(header);
        if (dxt.Ok || dxt.Image is not null || !dxt.Message.Contains("DXT1", StringComparison.Ordinal))
        {
            Fail(dxt.Message);
            return false;
        }
        var dxtFolder = Path.Combine(Path.GetTempPath(), "raceforge-dxt-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteDxtCube(dxtFolder);
        var dxtImage = BlpImage.Decode(Path.Combine(dxtFolder, "dxt.blp"));
        if (!dxtImage.Ok || dxtImage.Image is null
            || dxtImage.Image.Width != 4 || dxtImage.Image.Height != 4 || dxtImage.Image.PixelCount != 16
            || dxtImage.Image.Rgba.Length != 64)
        {
            Fail(dxtImage.Message);
            return false;
        }
        if (!PixelIs(dxtImage.Image, 0, 255, 0, 0) || !PixelIs(dxtImage.Image, 1, 0, 0, 255))
        {
            Fail("DXT1 pixel 0 was not the red endpoint and pixel 1 was not the blue endpoint");
            return false;
        }
        var dxt5 = File.ReadAllBytes(Path.Combine(dxtFolder, "dxt.blp"));
        dxt5[BlpImage.AlphaTypeField] = BlpImage.AlphaTypeDxt5;
        var refused = BlpImage.Decode(dxt5);
        if (refused.Ok || refused.Image is not null || !refused.Message.Contains("DXT5", StringComparison.Ordinal))
        {
            Fail(refused.Message);
            return false;
        }
        var model = M2Parser.Parse(Path.Combine(folder, "textured.m2"));
        if (!model.Ok || model.Mesh is null || model.Mesh.Uvs.Length != 16)
        {
            Fail(model.Message);
            return false;
        }
        if (model.Mesh.Uvs[0] != 0 || model.Mesh.Uvs[1] != 0 || model.Mesh.Uvs[2] != 1 || model.Mesh.Uvs[3] != 0)
        {
            Fail("textured cube did not keep the UV pairs written into the fixture");
            return false;
        }
        var plain = M2Parser.Parse(cube);
        if (!plain.Ok || plain.Mesh is null || plain.Mesh.Uvs.Any(value => value != 0))
        {
            Fail("the cube fixture reported a UV it does not store");
            return false;
        }
        foreach (var file in existing)
        {
            if (Hash(file) != hashes[file])
            {
                Fail($"texture decode changed {file}");
                return false;
            }
        }
        Console.WriteLine($"Texture: {decoded.Image.Width}x{decoded.Image.Height}, {decoded.Image.PixelCount} pixels");
        Console.WriteLine($"DXT1: {dxtImage.Image.Width}x{dxtImage.Image.Height}, {dxtImage.Image.PixelCount} pixels");
        return true;
    }

    private static bool CheckSounds(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            Fail("sound smoke had no project directory");
            return false;
        }
        var folder = Path.Combine(Path.GetTempPath(), "raceforge-wav-" + Guid.NewGuid().ToString("N"));
        var wav = Path.Combine(folder, "click.wav");
        const int sampleRate = 22050;
        WavFile.WritePcm(wav, sampleRate, 1);
        var hash = Hash(wav);
        var parsed = WavFile.Read(wav);
        if (!parsed.Ok || parsed.Info is null || parsed.Info.SampleRate != sampleRate || parsed.Info.Channels != 1)
        {
            Fail(parsed.Message);
            return false;
        }
        var history = SoundAssignmentHistory.Open(projectDirectory);
        if (history.Blocked || !history.Assign(SoundEvent.Attack.Id, wav))
        {
            Fail(history.LastError ?? "the wav assignment was not stored");
            return false;
        }
        var stored = history.Get(SoundEvent.Attack.Id);
        var copy = history.Resolve(SoundEvent.Attack.Id);
        if (stored is null || !string.Equals(Path.GetFullPath(stored.Source), Path.GetFullPath(wav), StringComparison.OrdinalIgnoreCase)
            || copy is null || !File.Exists(copy))
        {
            Fail("the attack assignment does not point at the wav fixture");
            return false;
        }
        var copied = WavFile.Read(copy);
        if (!copied.Ok || copied.Info is null || copied.Info.SampleRate != sampleRate)
        {
            Fail(copied.Message);
            return false;
        }
        if (history.Assign(SoundEvent.Death.Id, wav + ".missing"))
        {
            Fail("a missing sound path was accepted");
            return false;
        }
        if (!history.Undo() || history.Get(SoundEvent.Attack.Id) is not null)
        {
            Fail("undo did not clear the attack assignment");
            return false;
        }
        if (!File.Exists(wav) || Hash(wav) != hash)
        {
            Fail("undo changed or removed the source wav");
            return false;
        }
        Console.WriteLine($"Sound sample rate: {parsed.Info.SampleRate}");
        return true;
    }

    private static bool CheckWizard(StudioSession session, string root)
    {
        const string key = "Gilgoblin-V1.1#105";
        var snapshot = session.Database.LoadCustomRaceSnapshot(key);
        var cube = FindCubeFixture();
        if (cube is null || snapshot is null)
        {
            Fail(cube is null ? "the cube fixture is not on disk" : "the library snapshot was not stored");
            return false;
        }
        var cubeHash = Hash(cube);
        var projects = Path.Combine(root, "wizard-projects");
        Directory.CreateDirectory(projects);
        var wizard = new PlayableRaceWizard(session);
        var created = wizard.CreateProject("Wizard Race", projects);
        if (!created.Ok || string.IsNullOrWhiteSpace(session.Projects.DirectoryPath))
        {
            Fail(created.Message);
            return false;
        }
        var directory = session.Projects.DirectoryPath;
        var named = wizard.SetRace("Wizard Race", "Horde", null);
        var race = ProjectRace.Open(directory);
        var raceText = File.ReadAllText(race.StorePath);
        if (!named.Ok || !race.IsLoaded || race.RaceId is not null
            || race.Get("name") != "Wizard Race" || race.Get("faction") != "Horde"
            || raceText.Contains("Gilgoblin", StringComparison.Ordinal)
            || raceText.Contains("spell", StringComparison.OrdinalIgnoreCase))
        {
            Fail(named.Message);
            return false;
        }
        var missingMale = Path.Combine(projects, "missing-male.m2");
        var incomplete = wizard.SetMaleModel(missingMale);
        race = ProjectRace.Open(directory);
        if (incomplete.Ok || wizard.MaleStepComplete || race.Get("maleModel").Length > 0)
        {
            Fail("a missing male model completed the step");
            return false;
        }
        var male = wizard.SetMaleModel(cube);
        race = ProjectRace.Open(directory);
        if (!male.Ok || !wizard.MaleStepComplete || !string.Equals(race.Get("maleModel"), cube, StringComparison.OrdinalIgnoreCase))
        {
            Fail(male.Message);
            return false;
        }
        var skipped = wizard.SkipDeathSound();
        if (!skipped.Ok || !wizard.DeathSoundSkipped || File.Exists(Path.Combine(directory, "Sounds", "events.json")))
        {
            Fail("skipping the death sound wrote an assignment");
            return false;
        }
        var failed = wizard.Export(new DateTimeOffset(2026, 12, 2, 21, 40, 0, TimeSpan.FromHours(-5)));
        var failedReport = failed.ValidationPath is null ? "" : File.ReadAllText(failed.ValidationPath);
        if (failed.Status != ProjectExportStatus.Failed
            || failed.Message.Contains("success", StringComparison.OrdinalIgnoreCase)
            || !failedReport.StartsWith("Result: Failed", StringComparison.Ordinal)
            || failed.ExportDirectory is null
            || HasForbiddenExport(failed.ExportDirectory)
            || !string.Equals(snapshot, session.Database.LoadCustomRaceSnapshot(key), StringComparison.Ordinal))
        {
            Fail("wizard export with no female model was not Failed");
            return false;
        }
        if (!race.SetField("femaleModel", cube))
        {
            Fail("the female model path was not stored");
            return false;
        }
        var ok = wizard.Export(new DateTimeOffset(2026, 12, 2, 21, 41, 0, TimeSpan.FromHours(-5)));
        var okReport = ok.ValidationPath is null ? "" : File.ReadAllText(ok.ValidationPath);
        var maleCopy = ok.ExportDirectory is null ? "" : Path.Combine(ok.ExportDirectory, "Models", "male", "cube.m2");
        var femaleCopy = ok.ExportDirectory is null ? "" : Path.Combine(ok.ExportDirectory, "Models", "female", "cube.m2");
        if (ok.Status != ProjectExportStatus.Ok
            || !okReport.StartsWith("Result: Ok", StringComparison.Ordinal)
            || ok.ExportDirectory is null
            || HasForbiddenExport(ok.ExportDirectory)
            || !File.Exists(maleCopy) || !File.Exists(femaleCopy)
            || Hash(maleCopy) != cubeHash || Hash(femaleCopy) != cubeHash
            || Hash(cube) != cubeHash
            || !string.Equals(snapshot, session.Database.LoadCustomRaceSnapshot(key), StringComparison.Ordinal))
        {
            Fail("wizard export with both cube paths was not Ok");
            return false;
        }
        Console.WriteLine("Wizard export missing female: Failed");
        Console.WriteLine("Wizard export both models: Ok");
        return true;
    }

    private static bool CheckCasc(StudioSession session)
    {
        var catalog = new[]
        {
            new CascFileEntry("creature/dragon.m2", "a"),
            new CascFileEntry("character/human.m2", "b"),
            new CascFileEntry("creature/texture.blp", "c")
        };
        var models = catalog.Where(file => ModelCatalog.IsModel(file.Name)).ToList();
        var page = ModelCatalog.Page(models, "creature", "drag");
        var folders = ModelCatalog.Folders(models);
        var many = Enumerable.Range(0, 301).Select(i => new CascFileEntry($"creature/m{i}.m2", i.ToString())).ToList();
        if (!ModelCatalog.MatchesKind("character/human/male/humanmale.m2", "Races")
            || !ModelCatalog.MatchesKind("creature/horse/ridinghorse_mount.m2", "Mounts")
            || ModelCatalog.MatchesKind("creature/horse/ridinghorse_mount.m2", "NPCs and creatures")
            || !ModelCatalog.MatchesKind("creature/murloc/murloc.m2", "NPCs and creatures")
            || !ModelCatalog.MatchesKind("item/objectcomponents/head/helm_plate_a_01_hum.m2", "Armor")
            || ModelCatalog.MatchesKind("item/objectcomponents/weapon/sword_1h_a_01.m2", "Armor")
            || !ModelCatalog.MatchesKind("item/objectcomponents/weapon/sword_1h_a_01.m2", "Weapons"))
        {
            Fail("the model type filter put a path in the wrong group");
            return false;
        }
        // Retail human legs: the pelvis carries both thighs, and a childless twist bone shares each knee.
        var legBones = new List<ModelBone>
        {
            new(0, -1, Vector3.Zero), new(1, 0, new(0.05f, 0, 1.12f)), new(2, 1, new(0.05f, 0, 1.11f)),
            new(3, 1, new(0.06f, 0, 1.16f), 4), new(4, 2, new(0.03f, -0.12f, 1.04f)), new(5, 2, new(0.03f, 0.12f, 1.04f)),
            new(6, 4, new(0, -0.17f, 0.6f)), new(7, 4, new(0, -0.17f, 0.6f)), new(8, 5, new(0, 0.17f, 0.6f)),
            new(9, 5, new(0, 0.17f, 0.6f)), new(10, 7, new(-0.09f, -0.22f, 0.11f)), new(11, 8, new(-0.09f, 0.22f, 0.11f)),
            new(12, 3, new(0, 0, 1.85f), 6)
        };
        var legRig = AutoAnimations.FindRig(legBones, [0, 0, 0, 0, 0, 2.24f]);
        if (legRig.Bones.GetValueOrDefault(AutoAnimations.Part.ThighL) != 5 || legRig.Bones.GetValueOrDefault(AutoAnimations.Part.ThighR) != 4
            || legRig.Bones.GetValueOrDefault(AutoAnimations.Part.ShinL) != 8 || legRig.Bones.GetValueOrDefault(AutoAnimations.Part.ShinR) != 7)
        {
            Fail("auto animation picked the wrong leg bones: " + string.Join(", ", legRig.Bones.Select(item => $"{item.Key}={item.Value}")));
            return false;
        }
        Console.WriteLine("Auto animation legs: Ok");
        // Skins the game fills in come from the model's folder: HD skin colors for an HD body, legacy skins otherwise.
        var raceFolder = new List<ModelName>
        {
            new(1, "character/bloodelf/female/bloodelffemale_hd_skin_color_10.blp"),
            new(2, "character/bloodelf/female/bloodelffemale_hd_skin_color_2.blp"),
            new(3, "character/bloodelf/female/bloodelffemaleskin00_01.blp"),
            new(4, "character/bloodelf/female/bloodelffemale_hd_hair_color_0.blp"),
            new(5, "character/bloodelf/female/bloodelffemalefacelower00_00.blp")
        };
        var hdSkins = GameTextures.Pick(raceFolder, "character/bloodelf/female/bloodelffemale_hd.m2", 1);
        var sdSkins = GameTextures.Pick(raceFolder, "character/bloodelf/female/bloodelffemale.m2", 1);
        var hair = GameTextures.Pick(raceFolder, "character/bloodelf/female/bloodelffemale_hd.m2", 6);
        if (hdSkins.Count != 2 || hdSkins[0].Id != 2 || sdSkins.Count != 1 || sdSkins[0].Id != 3 || hair.Count != 1 || hair[0].Id != 4
            || GameTextures.Pick(raceFolder, "character/bloodelf/female/bloodelffemale_hd.m2", 2).Count != 0)
        {
            Fail("game skin textures were matched wrong: " + string.Join(", ", hdSkins.Select(item => item.Path)));
            return false;
        }
        if (GameTextures.RaceBodyPath("BloodElfFemale_HD.m2") != "character/bloodelf/female/bloodelffemale_hd.m2"
            || GameTextures.RaceBodyPath("humanmale.m2") != "character/human/male/humanmale.m2"
            || GameTextures.RaceBodyPath("dragon.m2") is not null)
        {
            Fail("a race body copied out of the game was not traced back to its game folder");
            return false;
        }
        GameTextures.UseClientNames(
        [
            "Character/Human/Male/HumanMaleSkin00_00.blp",
            "Character/Human/Hair00_00.blp",
            "Character/Human/Hair00_01.blp"
        ]);
        var classicHair = GameTextures.Choices("character/human/male/humanmale.m2", 6);
        GameTextures.Forget();
        if (classicHair.Count != 2 || !classicHair[0].Path.EndsWith("Hair00_00.blp", StringComparison.OrdinalIgnoreCase))
        {
            Fail("classic hair colors one folder up from the body were not found: " + string.Join(", ", classicHair.Select(item => item.Path)));
            return false;
        }
        var pickerMatches = RaceForge.Studio.ViewModels.GameModelPickerViewModel.Match(["item/objectcomponents/head/helm_plate_d_01_hum.m2", "item\\objectcomponents\\head\\helm_cloth_a_01_orc.m2", "spells/fire_hand.m2"], "item/objectcomponents/head/", "plate hum");
        if (pickerMatches.Count != 1 || pickerMatches[0] != "item/objectcomponents/head/helm_plate_d_01_hum.m2")
        {
            Fail("the game model list matched the wrong names: " + string.Join(", ", pickerMatches));
            return false;
        }
        // BLTE: a plain chunk, a zlib chunk and an encrypted chunk that reads as zeros.
        static byte[] BlteChunk(char mode, byte[] body) => [(byte)mode, .. body];
        var zipped = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(zipped, System.IO.Compression.CompressionLevel.Fastest, true))
            z.Write("xyz"u8);
        var blteChunks = new[] { BlteChunk('N', "ab"u8.ToArray()), BlteChunk('Z', zipped.ToArray()), BlteChunk('E', new byte[9]) };
        var blteDecoded = new[] { 2, 3, 4 };
        var blte = new List<byte>("BLTE"u8.ToArray());
        var blteHeader = 12 + 24 * blteChunks.Length;
        blte.AddRange([(byte)(blteHeader >> 24), (byte)(blteHeader >> 16), (byte)(blteHeader >> 8), (byte)blteHeader, 0x0F, 0, 0, (byte)blteChunks.Length]);
        for (var i = 0; i < blteChunks.Length; i++)
        {
            var sizes = new byte[24];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sizes, (uint)blteChunks[i].Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sizes.AsSpan(4), (uint)blteDecoded[i]);
            blte.AddRange(sizes);
        }
        foreach (var chunk in blteChunks)
            blte.AddRange(chunk);
        var blteOut = BlteChunks.Decode([.. blte]);
        // T-pose degrees must rebuild the same turn the way SkeletonPose applies them (Z, then Y, then X).
        var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.3f, -0.8f, 0.5f)), 1.1f);
        var degrees = TPose.Adjustment(0, turn);
        var rebuilt = Matrix4x4.CreateRotationZ(degrees.RotationZ * MathF.PI / 180) * Matrix4x4.CreateRotationY(degrees.RotationY * MathF.PI / 180) * Matrix4x4.CreateRotationX(degrees.RotationX * MathF.PI / 180);
        var probe = new Vector3(0.2f, 0.7f, -0.4f);
        if (Vector3.Distance(Vector3.Transform(probe, rebuilt), Vector3.Transform(probe, turn)) > 1e-4f)
        {
            Fail("T-pose bone angles do not rebuild the turn");
            return false;
        }
        // A piece riding on three skin vertices moves exactly as they do.
        float[] restSkin = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        var carry = Matrix4x4.CreateRotationZ(0.7f) * Matrix4x4.CreateRotationX(0.3f) * Matrix4x4.CreateTranslation(2, -1, 0.5f);
        var drawnSkin = new float[9];
        for (var v = 0; v < 3; v++)
        {
            var moved = Vector3.Transform(new Vector3(restSkin[v * 3], restSkin[v * 3 + 1], restSkin[v * 3 + 2]), carry);
            (drawnSkin[v * 3], drawnSkin[v * 3 + 1], drawnSkin[v * 3 + 2]) = (moved.X, moved.Y, moved.Z);
        }
        if (Vector3.Distance(Vector3.Transform(probe, RigidFollow.Follow(restSkin, drawnSkin, [0, 1, 2])), Vector3.Transform(probe, carry)) > 1e-4f)
        {
            Fail("a piece following the body does not move with its vertices");
            return false;
        }
        // The updater reads download/version.txt on main: a version on the first line, with or without a v.
        if (AppUpdater.ParseVersion("v9.4.1\r\n") != new Version(9, 4, 1, 0) || AppUpdater.ParseVersion("﻿0.2") != new Version(0, 2, 0, 0)
            || AppUpdater.ParseVersion("beta") is not null || AppUpdater.ParseVersion("v9.4.1")! <= AppUpdater.Current)
        {
            Fail("the update check did not read the published version right");
            return false;
        }
        // A number typed beside a slider: units and either decimal mark are fine, text without a number changes nothing.
        if (Views.SliderValueBox.Parse("12%") != 12 || Views.SliderValueBox.Parse(" -45° ") != -45 || Views.SliderValueBox.Parse("0,5") != 0.5
            || Views.SliderValueBox.Parse("2.25") != 2.25 || Views.SliderValueBox.Parse("big") is not null)
        {
            Fail("a typed slider value was read wrong");
            return false;
        }
        // Discord drops the whole status if a button breaks its rules: at most 2, labels up to 32 characters, https links.
        using (var activity = System.Text.Json.JsonDocument.Parse(DiscordPresence.ActivityJson(42, 1)))
        {
            var buttons = activity.RootElement.GetProperty("args").GetProperty("activity").GetProperty("buttons").EnumerateArray().ToList();
            if (buttons.Count != 2 || buttons.Any(b => b.GetProperty("label").GetString()!.Length > 32 || !b.GetProperty("url").GetString()!.StartsWith("https://")))
            {
                Fail("the Discord status buttons break Discord's limits");
                return false;
            }
        }
        // An image stamp lands the right way round: on a square facing +X, the image's left half (red) paints the side the viewer sees on the left.
        var stampSurface = new PaintSurface(256);
        var stampLayer = stampSurface.AddLayer("tattoo", PaintLayer.KindSkin, "");
        var quad = new PaintGeometry(
            [0, -1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1],
            [0, 0, 1, 0, 1, 1, 0, 1],
            [0, 1, 2, 0, 2, 3],
            [0, 0, 0, 0]);
        var twoTone = new DecodedTexture(2, 1, [255, 0, 0, 255, 0, 0, 255, 255]);
        stampSurface.BeginStroke(stampLayer);
        stampSurface.StampAt(quad, Vector3.Zero, Vector3.UnitX, 0, new BrushSettings(0, 0, 0, 1, 1, 0, 0, false, false), ImageDecal.Facing(twoTone, Vector3.UnitX, 1.6f, 0));
        stampSurface.EndStroke();
        byte RedAt(float u) => stampLayer.Color.TryGetValue(0, out var cellColor) ? cellColor[((int)(0.5f * 256) * 256 + (int)(u * 256)) * 4] : (byte)0;
        // Looking at +X from outside, the viewer's left is -Y, which is u = 0 on this square.
        if (RedAt(0.3f) < 200 || RedAt(0.7f) > 50)
        {
            Fail($"an image stamp landed mirrored or missed (red {RedAt(0.3f)} on the left, {RedAt(0.7f)} on the right)");
            return false;
        }
        // Salsa20 keystream for key 00..0f and nonce 01 02 03 04 00 00 00 00, from wow.export's salsa20.js.
        var salsaKey = Convert.FromHexString("000102030405060708090a0b0c0d0e0f");
        var stream = Salsa20.Xor(salsaKey, [1, 2, 3, 4, 0, 0, 0, 0], new byte[80]);
        // The same key decrypts an 'E' chunk named 0x1122334455667788 whose IV (01 02 03 04) is XORed with chunk index 0.
        var plain = "Nsecret"u8.ToArray();
        var sealedChunk = new List<byte> { (byte)'E', 8 };
        sealedChunk.AddRange(BitConverter.GetBytes(0x1122334455667788UL));
        sealedChunk.AddRange([4, 1, 2, 3, 4, (byte)'S']);
        sealedChunk.AddRange(Salsa20.Xor(salsaKey, [1, 2, 3, 4, 0, 0, 0, 0], plain));
        var sealedBlob = new List<byte>("BLTE"u8.ToArray()) { 0, 0, 0, 36, 0x0F, 0, 0, 1 };
        var sealedSizes = new byte[24];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sealedSizes, (uint)sealedChunk.Count);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sealedSizes.AsSpan(4), 6);
        sealedBlob.AddRange(sealedSizes);
        sealedBlob.AddRange(sealedChunk);
        var unsealed = BlteChunks.Decode([.. sealedBlob], name => name == 0x1122334455667788UL ? salsaKey : null);
        var keyLine = RaceForge.Studio.Services.TactKeys.Parse("FA505078126ACB3E BDC51862ABED79B2DE48C8E7E66C6200 notes");
        if (Convert.ToHexString(stream).ToLowerInvariant() != "9832bd39d528331e190131e8e5e45f644f7efe1fb04ddf3035ba785b8afcd7674cf5116590fcc141f98e1f8d43feb6985d5ecec7c85bbe9d001ec55ea047c8c5308c4494b80b1be18f905b8715ef7702"
            || !unsealed.SequenceEqual("secret"u8.ToArray()) || keyLine?.Name != 0xFA505078126ACB3EUL || keyLine?.Key.Length != 16)
        {
            Fail("Salsa20 or BLTE decryption gave " + Convert.ToHexString(stream[..8]) + " / " + Convert.ToHexString(unsealed));
            return false;
        }
        if (!blteOut.SequenceEqual("abxyz\0\0\0\0"u8.ToArray()))
        {
            Fail("BLTE decode with an encrypted chunk gave " + Convert.ToHexString(blteOut));
            return false;
        }

        var armorPieces = new[]
        {
            "item/texturecomponents/torsouppertexture/leather_raid_q_01_black_chest_tu_m.blp",
            "item/texturecomponents/torsouppertexture/leather_raid_q_01_black_chest_tu_f.blp",
            "item/texturecomponents/torsolowertexture/leather_raid_q_01_black_chest_tl_u.blp",
            "item/texturecomponents/armuppertexture/leather_raid_q_01_black_sleeve_au_u.blp",
            "item/texturecomponents/foottexture/leather_raid_q_01_black_boot_fo_u.blp",
            "item/texturecomponents/torsouppertexture/8101365_tu_u_8101248.blp"
        }.Select((path, i) => ArmorTextures.Parse(new ModelName((uint)i + 1, path))).OfType<ArmorTextures.Piece>().ToList();
        var chestKeys = ArmorTextures.Keys(armorPieces, "chest");
        var femaleChest = ArmorTextures.Files(armorPieces, "leather_raid_q_01_black_chest", 'f');
        if (armorPieces.Count != 6 || !chestKeys.SequenceEqual(["8101365", "leather_raid_q_01_black_chest"])
            || ArmorTextures.Keys(armorPieces, "feet").Count != 1
            || femaleChest.Count != 3 || femaleChest[0].Section != 0 || !femaleChest[1].File.Path.EndsWith("_tu_f.blp", StringComparison.Ordinal))
        {
            Fail("game chest and boot textures were sorted wrong: " + string.Join(", ", chestKeys) + " / " + string.Join(", ", femaleChest.Select(piece => piece.File.Path)));
            return false;
        }
        var sheet = ArmorTextures.Compose([(3, new DecodedTexture(1, 1, [255, 0, 0, 255]))], wide: true, 0, 0, 255);
        // Torso upper starts at x 512 of 2048 in an HD body texture: pixel 256 of 1024 here.
        if (sheet.Width != 1024 || sheet.Rgba[(10 * 1024 + 300) * 4] != 255 || sheet.Rgba[(10 * 1024 + 100) * 4 + 2] != 255)
        {
            Fail("game armor textures were not laid out in the body texture regions");
            return false;
        }
        var exportFolder = Path.Combine(Path.GetTempPath(), "raceforge-export-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteCube(exportFolder);
        var cubeModel = Directory.EnumerateFiles(exportFolder, "*.m2").First();
        var cubeMesh = M2Parser.Parse(cubeModel).Mesh;
        var added = new ExportPart
        {
            Positions = [0, 0, 2, 1, 0, 2, 0, 1, 2],
            Normals = [0, 0, 1, 0, 0, 1, 0, 0, 1],
            Uvs = [0, 0, 1, 0, 0, 1],
            Indices = [0, 1, 2],
            WeightFrom = [0, 0, 0],
            Texture = "Creature\\Smoke\\Smoke_part.blp"
        };
        var exported = GameModelExport.Write(cubeModel, _ => null, new Dictionary<int, string>(), null, [added], Path.Combine(exportFolder, "out"), "Smoke");
        var readBack = M2Parser.Parse(Path.Combine(exportFolder, "out", "Smoke.m2")).Mesh;
        if (!exported.Ok || cubeMesh is null || readBack is null || readBack.VertexCount != cubeMesh.VertexCount + 3
            || readBack.Indices.Length < 3 || readBack.Indices.Max() != cubeMesh.VertexCount + 2 || readBack.Version != M2Parser.WotlkVersion
            || GameModelExport.AnimData([(byte)'A', (byte)'F', (byte)'M', (byte)'2', 2, 0, 0, 0, 7, 9]) is not [7, 9])
        {
            Fail($"the 3.3.5 model export did not add the part: {exported.Message} cube {cubeMesh?.VertexCount}/{cubeMesh?.Indices.Length} back {readBack?.VertexCount}/{readBack?.Indices.Length}/{readBack?.Version}");
            return false;
        }
        // GLB: magic, version, JSON that names the mesh and its accessors.
        var glbPath = Path.Combine(exportFolder, "cube.glb");
        var glb = GlbWriter.Write(cubeMesh, cubeMesh.Indices, _ => new DecodedTexture(2, 2, new byte[16]), glbPath);
        var glbBytes = File.Exists(glbPath) ? File.ReadAllBytes(glbPath) : [];
        var glbJson = glbBytes.Length > 20 ? System.Text.Encoding.UTF8.GetString(glbBytes, 20, BitConverter.ToInt32(glbBytes, 12)) : "";
        if (!glb.Ok || glbBytes.Length < 20 || BitConverter.ToUInt32(glbBytes, 0) != 0x46546C67u || BitConverter.ToUInt32(glbBytes, 8) != glbBytes.Length
            || System.Text.Json.Nodes.JsonNode.Parse(glbJson)?["meshes"]?[0]?["primitives"] is not System.Text.Json.Nodes.JsonArray { Count: > 0 })
        {
            Fail("the GLB export is not valid: " + glb.Message);
            return false;
        }
        // Wowhead's base-58 numbers, default geosets, and item textures composed into a skin.
        var red = new byte[] { 255, 0, 0, 255 };
        var skin = new DecodedTexture(64, 64, new byte[64 * 64 * 4]);
        var composed = ArmorTextures.ComposeOnto(skin, [(3, new DecodedTexture(1, 1, red))]);
        if (RaceForge.Studio.ViewModels.WowheadLook.Decode("z0") != 58 || RaceForge.Studio.ViewModels.WowheadLook.Parse("https://www.wowhead.com/item=1") is not null
            || !RaceForge.Studio.ViewModels.GeosetRow.IsDefault(401) || RaceForge.Studio.ViewModels.GeosetRow.IsDefault(402) || RaceForge.Studio.ViewModels.GeosetRow.IsDefault(1701)
            || composed.Rgba[(2 * 64 + 40) * 4] != 255 || composed.Rgba[(2 * 64 + 10) * 4] != 0 || skin.Rgba[(2 * 64 + 40) * 4] != 0)
        {
            Fail("Wowhead decoding, default geosets or skin composing is wrong");
            return false;
        }
        Console.WriteLine("Game skins and model list: Ok");
        var firstPage = ModelCatalog.Page(many, "All", "");
        var secondPage = ModelCatalog.Page(many, "All", "", ModelCatalog.PageSize);
        if (firstPage.Files.Count != 300 || firstPage.Matched != 301 || secondPage.Files.Count != 1 || secondPage.Files[0].Name != "creature/m300.m2")
        {
            Fail("model catalog did not keep the second page");
            return false;
        }
        if (page.Matched != 1 || page.Files.Count != 1 || page.Files[0].Name != "creature/dragon.m2" || folders.Count != 3 || folders[0] != "All")
        {
            Fail("model catalog did not keep the creature dragon page");
            return false;
        }
        var empty = session.Casc.Open(null);
        if (empty.Opened || empty.Files.Count != 0 || empty.Message != CascLocalService.NoPathMessage)
        {
            Fail(empty.Message);
            return false;
        }
        var missing = session.Casc.Open(session.Settings.Current.WowClientPath);
        if (missing.Opened || missing.Files.Count != 0 || missing.Message != CascLocalService.NoDataMessage)
        {
            Fail(missing.Message);
            return false;
        }
        var install = FindWowInstall(out var clientWithoutCasc);
        if (install is null)
        {
            Console.WriteLine(clientWithoutCasc is null
                ? "CASC install: not present"
                : $"CASC install: not present. A WoW client folder without .build.info was found at {clientWithoutCasc}.");
            return true;
        }

        Console.WriteLine($"CASC install: present at {install}");
        var opened = session.Casc.Open(install);
        Console.WriteLine(opened.Message);
        if (!opened.Opened)
            return true;
        if (opened.Files.Count == 0)
        {
            Console.WriteLine("CASC enumerated: 0");
            return true;
        }
        var extracted = session.Casc.Extract(opened.Files[0].Name);
        if (!extracted.Ok || extracted.CachePath is null || !File.Exists(extracted.CachePath)
            || new FileInfo(extracted.CachePath).Length != extracted.ByteSize || extracted.ByteSize <= 0)
        {
            Fail(extracted.Message);
            return false;
        }
        Console.WriteLine($"CASC extract: {opened.Files[0].Name} {extracted.ByteSize} bytes");
        var listfile = WoWListfile.Find();
        if (listfile is null)
        {
            Console.WriteLine("CASC models: no listfile");
            return true;
        }
        var listed = WoWListfile.Models(listfile);
        var rootFile = session.Casc.Extract(".root");
        if (!rootFile.Ok || rootFile.CachePath is null)
        {
            Fail(rootFile.Message);
            return false;
        }
        var rooted = session.Casc.ModelsInRoot(listed, File.ReadAllBytes(rootFile.CachePath));
        Console.WriteLine($"CASC models: {rooted.Files.Count} from {listed.Count} listfile names. {rooted.Message}");
        if (rooted.Files.Count == 0)
        {
            Fail(rooted.Message);
            return false;
        }
        var samples = rooted.Files.Where(file => file.Name.Contains("creature/", StringComparison.OrdinalIgnoreCase)).Take(5).ToArray();
        if (samples.Length == 0)
            samples = rooted.Files.Take(5).ToArray();
        string? last = null;
        foreach (var sample in samples)
        {
            var preview = ModelFiles.OpenCasc(session.Casc, sample.Name);
            var parsed = preview.ModelPath is null ? null : M2Parser.Parse(preview.ModelPath);
            last = sample.Name + " " + (parsed is null ? preview.Message : parsed.Message);
            Console.WriteLine("CASC model preview: " + last);
            if (parsed is { Ok: true })
                return CheckRetailTextures(session, rooted.Files);
        }
        Fail(last ?? "no model was previewed");
        return false;
    }

    private static bool CheckRetailTextures(StudioSession session, IReadOnlyList<CascFileEntry> files)
    {
        if (!CheckRetailBodyTexture(session, files))
            return false;
        if (!CheckNamedTexture(session, files, "creature/humanmalepiratecrewman/humanmalepiratecrewman.m2", "Retail creature texture", 256, 256))
            return false;
        return CheckSecondTexture(session, files);
    }

    private static bool CheckSecondTexture(StudioSession session, IReadOnlyList<CascFileEntry> files)
    {
        const string name = "creature/arcaneanomaly/arcaneanomaly.m2";
        var entry = files.FirstOrDefault(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            Console.WriteLine("Retail second texture: arcaneanomaly.m2 is not in this client's model list");
            return true;
        }
        var opened = ModelFiles.OpenCasc(session.Casc, entry.Name);
        if (!opened.Ok || opened.ModelPath is null)
        {
            Fail(opened.Message);
            return false;
        }
        var stored = M2Parser.TextureFiles(opened.ModelPath);
        if (stored.Count < 2 || stored[0].FileDataId != 1342091 || stored[1].FileDataId != 1342092)
        {
            Fail($"arcaneanomaly stored {stored.Count} textures");
            return false;
        }
        var extracted = session.Casc.ExtractFileData(stored[1].FileDataId, "arcaneanomaly.txid1.blp");
        if (!extracted.Ok || extracted.CachePath is null)
        {
            Fail(extracted.Message);
            return false;
        }
        var image = BlpImage.Decode(extracted.CachePath);
        if (!image.Ok || image.Image is null || image.Image.Width != 256 || image.Image.Height != 256)
        {
            Fail($"Retail second texture: {image.Message}");
            return false;
        }
        Console.WriteLine($"Retail second texture: {image.Image.Width}x{image.Image.Height}");
        return true;
    }

    private static bool CheckNamedTexture(StudioSession session, IReadOnlyList<CascFileEntry> files, string modelName, string label, int expectedWidth = 0, int expectedHeight = 0)
    {
        var entry = files.FirstOrDefault(file => file.Name.Equals(modelName, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            Console.WriteLine($"{label}: {modelName} is not in this client's model list");
            return true;
        }
        var opened = ModelFiles.OpenCasc(session.Casc, entry.Name);
        if (!opened.Ok || opened.ModelPath is null)
        {
            Fail(opened.Message);
            return false;
        }
        var blp = Path.ChangeExtension(opened.ModelPath, ".blp");
        if (!File.Exists(blp))
        {
            Fail($"{label} was not extracted. " + opened.Message);
            return false;
        }
        var image = BlpImage.Decode(blp);
        if (!image.Ok || image.Image is null || image.Image.Width <= 0 || image.Image.Height <= 0
            || (expectedWidth > 0 && image.Image.Width != expectedWidth)
            || (expectedHeight > 0 && image.Image.Height != expectedHeight))
        {
            Fail($"{label}: {image.Message}");
            return false;
        }
        Console.WriteLine($"{label}: {image.Image.Width}x{image.Image.Height}");
        return true;
    }

    private static bool CheckRetailBodyTexture(StudioSession session, IReadOnlyList<CascFileEntry> files)
    {
        var female = files.FirstOrDefault(file =>
            file.Name.Equals("character/human/female/humanfemale.m2", StringComparison.OrdinalIgnoreCase));
        if (female is null)
        {
            Console.WriteLine("Retail body texture: humanfemale.m2 is not in this client's model list");
            return true;
        }
        var opened = ModelFiles.OpenCasc(session.Casc, female.Name);
        if (!opened.Ok || opened.ModelPath is null)
        {
            Fail(opened.Message);
            return false;
        }
        var blp = Path.ChangeExtension(opened.ModelPath, ".blp");
        if (!File.Exists(blp))
        {
            Fail("humanfemale texture was not extracted. " + opened.Message);
            return false;
        }
        var image = BlpImage.Decode(blp);
        if (!image.Ok || image.Image is null || image.Image.Width <= 0 || image.Image.Height <= 0)
        {
            Fail(image.Message);
            return false;
        }
        Console.WriteLine($"Retail body texture: {image.Image.Width}x{image.Image.Height}");
        return true;
    }

    private static string? FindWowInstall(out string? clientWithoutCasc)
    {
        clientWithoutCasc = null;
        var roots = new List<string>();
        var settings = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaceForgeStudio",
            "settings.json");
        if (File.Exists(settings))
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settings));
                if (document.RootElement.TryGetProperty("WowClientPath", out var path)
                    && path.ValueKind == System.Text.Json.JsonValueKind.String
                    && path.GetString() is { Length: > 0 } text)
                    roots.Add(text);
            }
            catch (Exception)
            {
            }
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "World of Warcraft"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "World of Warcraft"));
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "World of Warcraft"));
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "Games", "World of Warcraft"));
        }

        string? found = null;
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var child in new[] { "", "_retail_", "_classic_", "_classic_era_", "_ptr_", "_xptr_", "_beta_" })
            {
                var dir = child.Length == 0 ? root : Path.Combine(root, child);
                if (File.Exists(Path.Combine(dir, ".build.info")))
                    found ??= dir;
                else if (clientWithoutCasc is null && File.Exists(Path.Combine(dir, "Wow.exe")))
                    clientWithoutCasc = dir;
            }
        }
        return found;
    }

    private static bool PixelIs(DecodedTexture image, int pixel, byte red, byte green, byte blue)
    {
        var at = pixel * 4;
        return image.Rgba[at] == red && image.Rgba[at + 1] == green && image.Rgba[at + 2] == blue && image.Rgba[at + 3] == 255;
    }

    private static string? FindCubeFixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "wotlk-cube", "cube.m2");
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
            dir = dir.Parent;
        }
        return null;
    }

    private static string[] ReportSection(string[] lines, string heading)
    {
        var start = Array.FindIndex(lines, line => line == heading);
        if (start < 0)
            return [];
        var section = new List<string>();
        for (var i = start + 1; i < lines.Length && lines[i].Length > 0; i++)
            section.Add(lines[i]);
        return section.ToArray();
    }

    private static bool CheckPlayablePatch(StudioSession session, string root)
    {
        var table = new WdbcFile(4);
        table.Records.Add(new byte[16]);
        table.Strings.Add(0);
        table.SetInt(0, 0, 1);
        table.SetString(0, 2, "HumanMale.mdx");
        var round = WdbcFile.TryRead(table.Write(), out var error);
        if (round is null || round.Records.Count != 1 || round.GetInt(0, 0) != 1 || round.GetString(0, 2) != "HumanMale.mdx" || error.Length > 0)
        {
            Fail("a WDBC row did not round-trip: " + error);
            return false;
        }
        var projects = Path.Combine(root, "playable-patch-projects");
        Directory.CreateDirectory(projects);
        var created = session.Projects.Create("Playable Patch", projects, null, "playable");
        if (!created.Ok || session.Projects.DirectoryPath is null)
        {
            Fail(created.Message);
            return false;
        }
        var directory = session.Projects.DirectoryPath;
        var imported = ProjectRace.Import(directory, """{"name":"Naiad","faction":"Alliance"}""");
        imported.SetMeta("map", "1");
        imported.SetMeta("zone", "14");
        imported.SetMeta("position_x", "-618.518");
        imported.SetMeta("position_y", "-4251.67");
        imported.SetMeta("position_z", "38.718");
        imported.SetMeta("orientation", "0");
        imported.SetMeta("bodyGender", "female");
        var clientRoot = Path.Combine(directory, "Export", "Client");
        Directory.CreateDirectory(clientRoot);
        var applied = PlayablePatch.Apply(directory, Path.Combine(root, "missing-client"), clientRoot, @"Creature\NaiadMale\NaiadMale.mdx");
        var sql = applied.SqlPath is null || !File.Exists(applied.SqlPath) ? "" : File.ReadAllText(applied.SqlPath);
        if (!imported.IsLoaded || !applied.Ok || applied.RaceId != 12 || sql.Contains("USE acore_world", StringComparison.Ordinal)
            || !sql.Contains("INSERT INTO `playercreateinfo`", StringComparison.Ordinal)
            || !sql.Contains("WHERE `race` = 1", StringComparison.Ordinal)
            || !sql.Contains("1, 14, -618.518", StringComparison.Ordinal)
            || !sql.Contains("64-bit custom-race client", StringComparison.Ordinal)
            || !sql.Contains("-- INSERT INTO `custom_race_display`", StringComparison.Ordinal)
            || !sql.Contains("Naiad", StringComparison.Ordinal)
            || Directory.Exists(Path.Combine(clientRoot, "DBFilesClient")))
        {
            Fail("new race id 12 SQL was not written without replacing Human: " + applied.Message);
            return false;
        }
        var server = Path.Combine(root, "fake-server");
        Directory.CreateDirectory(Path.Combine(server, "data", "sql", "custom", "db_world"));
        File.WriteAllText(Path.Combine(server, "worldserver.exe"), "");
        var copied = PlayablePatch.CopySql(applied.SqlPath, server, applied.RaceId);
        if (!copied.Ok || !File.Exists(Path.Combine(server, "data", "sql", "custom", "db_world", "raceforge_race_12.sql"))
            || !copied.Message.Contains("12", StringComparison.Ordinal))
        {
            Fail("server SQL was not copied next to worldserver: " + copied.Message);
            return false;
        }
        var missingServer = PlayablePatch.CopySql(applied.SqlPath, null, applied.RaceId);
        if (missingServer.Ok || !missingServer.Message.Contains("server folder", StringComparison.OrdinalIgnoreCase))
        {
            Fail("CopySql must fail with a reason when Settings has no server folder: " + missingServer.Message);
            return false;
        }
        Console.WriteLine("Playable patch new race: Ok");
        return true;
    }

    private static bool CheckClientPackage(StudioSession session, string root)
    {
        var projects = Path.Combine(root, "client-package-projects");
        Directory.CreateDirectory(projects);
        var created = session.Projects.Create("Client Package", projects, null, "client package check");
        if (!created.Ok || string.IsNullOrWhiteSpace(session.Projects.DirectoryPath))
        {
            Fail(created.Message);
            return false;
        }
        var directory = session.Projects.DirectoryPath;
        var incomplete = ProjectRace.Import(directory, """{"name":"Client Package","faction":"Horde"}""");
        var failed = ClientPackage.Build(directory, new DateTimeOffset(2026, 12, 2, 22, 10, 0, TimeSpan.FromHours(-5)));
        var failedReport = failed.ReportPath is null ? "" : File.ReadAllText(failed.ReportPath);
        if (!incomplete.IsLoaded || failed.Status != ProjectExportStatus.Failed || failed.SqlPath is not null
            || failed.Message.Contains("success", StringComparison.OrdinalIgnoreCase)
            || !failedReport.StartsWith("Result: Failed", StringComparison.Ordinal)
            || !failedReport.Contains("playercreateinfo.class", StringComparison.Ordinal)
            || !failedReport.Contains("playercreateinfo.position_x", StringComparison.Ordinal)
            || !failedReport.Contains("player_race_stats.Strength", StringComparison.Ordinal)
            || !failedReport.Contains("custom_race_display.displayId", StringComparison.Ordinal)
            || !failedReport.Contains("SQL file:\nnone", StringComparison.Ordinal)
            || !failedReport.Contains("DBC file:\nnone", StringComparison.Ordinal))
        {
            Fail("a race.json without the required columns was not Failed");
            return false;
        }
        var complete = ProjectRace.Import(directory,
            """{"raceId":105,"class":1,"map":0,"zone":12,"position_x":-1.5,"position_y":2.5,"position_z":3.5,"orientation":0.25,"Strength":9,"Agility":8,"Stamina":7,"Intellect":6,"Spirit":5,"gender":0,"idx":0,"displayId":990952}""");
        var partial = ClientPackage.Build(directory, new DateTimeOffset(2026, 12, 2, 22, 11, 0, TimeSpan.FromHours(-5)));
        var sql = partial.SqlPath is null || !File.Exists(partial.SqlPath) ? "" : File.ReadAllText(partial.SqlPath);
        var partialReport = partial.ReportPath is null ? "" : File.ReadAllText(partial.ReportPath);
        if (!complete.IsLoaded || partial.Status != ProjectExportStatus.Failed || partial.SqlPath is null || partial.DbcPath is not null
            || !sql.Contains("INSERT INTO `playercreateinfo`", StringComparison.Ordinal)
            || !sql.Contains("INSERT INTO `player_race_stats`", StringComparison.Ordinal)
            || !sql.Contains("INSERT INTO `custom_race_display`", StringComparison.Ordinal)
            || !sql.Contains("105, 1, 0, 12, -1.5, 2.5, 3.5, 0.25", StringComparison.Ordinal)
            || !sql.Contains("105, 9, 8, 7, 6, 5", StringComparison.Ordinal)
            || !sql.Contains("105, 0, 0, 990952", StringComparison.Ordinal)
            || sql.Contains("ChrRaces", StringComparison.Ordinal)
            || sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase)
            || !partialReport.StartsWith("Result: Failed", StringComparison.Ordinal)
            || !partialReport.Contains("ChrRaces.m_flags", StringComparison.Ordinal)
            || !partialReport.Contains("ChrRaces.m_name[1]", StringComparison.Ordinal)
            || !partialReport.Contains("DBC file:\nnone", StringComparison.Ordinal)
            || Directory.EnumerateFiles(Path.GetDirectoryName(partial.SqlPath)!, "*", SearchOption.AllDirectories)
                .Any(file => Path.GetExtension(file).Equals(".dbc", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(file).Equals(".mpq", StringComparison.OrdinalIgnoreCase)))
        {
            Fail("SQL without the ChrRaces columns wrote a DBC or dropped the SQL");
            return false;
        }
        var full = ProjectRace.Import(directory, ChrRacesSnapshot());
        var packed = ClientPackage.Build(directory, new DateTimeOffset(2026, 12, 2, 22, 12, 0, TimeSpan.FromHours(-5)));
        var packedReport = packed.ReportPath is null ? "" : File.ReadAllText(packed.ReportPath);
        var dbc = packed.DbcPath is null || !File.Exists(packed.DbcPath) ? [] : File.ReadAllBytes(packed.DbcPath);
        if (!full.IsLoaded || packed.Status != ProjectExportStatus.Ok || packed.DbcPath is null || dbc.Length < 20 + ChrRacesDbc.RowBytes
            || System.Text.Encoding.ASCII.GetString(dbc, 0, 4) != "WDBC"
            || BitConverter.ToInt32(dbc, 4) != 1
            || BitConverter.ToInt32(dbc, 8) != ChrRacesDbc.ColumnCount
            || BitConverter.ToInt32(dbc, 12) != ChrRacesDbc.RowBytes
            || 20 + ChrRacesDbc.RowBytes + BitConverter.ToInt32(dbc, 16) != dbc.Length
            || BitConverter.ToInt32(dbc, 20) != 105
            || BitConverter.ToInt32(dbc, 20 + 13 * 4) != 0
            || !packedReport.StartsWith("Result: Ok", StringComparison.Ordinal)
            || !packedReport.Contains("DBC file:\nChrRaces.dbc", StringComparison.Ordinal)
            || ReadDbcString(dbc, 14) != "Gilgoblin"
            || ReadDbcString(dbc, 15) != "Name1")
        {
            Fail(packed.Message);
            return false;
        }
        Console.WriteLine("Race SQL missing columns: Failed");
        Console.WriteLine("Race SQL without ChrRaces: Failed");
        Console.WriteLine("ChrRaces 69 columns: Ok");
        return true;
    }

    private static string ChrRacesSnapshot()
    {
        var fields = new List<string>
        {
            "\"raceId\":105",
            "\"class\":1",
            "\"map\":0",
            "\"zone\":12",
            "\"position_x\":-1.5",
            "\"position_y\":2.5",
            "\"position_z\":3.5",
            "\"orientation\":0.25",
            "\"Strength\":9",
            "\"Agility\":8",
            "\"Stamina\":7",
            "\"Intellect\":6",
            "\"Spirit\":5",
            "\"gender\":0",
            "\"idx\":0",
            "\"displayId\":990952",
            "\"name\":\"Gilgoblin\"",
            "\"m_flags\":12",
            "\"m_factionID\":2",
            "\"m_explorationSoundID\":414",
            "\"m_maleDisplayID\":990952",
            "\"m_femaleDisplayID\":990953",
            "\"m_clientPrefix\":\"Go\"",
            "\"m_baseLanguage\":1",
            "\"m_creatureType\":7",
            "\"m_resSicknessSpellID\":15007",
            "\"m_splashSoundID\":1096",
            "\"m_clientFileString\":\"Unshackled\"",
            "\"m_cinematicSequenceID\":0",
            "\"m_alliance\":0",
            "\"m_nameFlags\":16712190",
            "\"m_nameFemaleFlags\":16712190",
            "\"m_nameMaleFlags\":16712190",
            "\"m_facialHairCustomization_0\":\"NORMAL\"",
            "\"m_facialHairCustomization_1\":\"PIERCINGS\"",
            "\"m_hairCustomization\":\"NORMAL\"",
            "\"m_requiredExpansion\":0"
        };
        for (var locale = 1; locale < 16; locale++)
            fields.Add($"\"m_name_{locale}\":\"Name{locale}\"");
        for (var locale = 0; locale < 16; locale++)
        {
            fields.Add($"\"m_nameFemale_{locale}\":\"Female{locale}\"");
            fields.Add($"\"m_nameMale_{locale}\":\"Male{locale}\"");
        }
        return "{" + string.Join(",", fields) + "}";
    }

    private static string ReadDbcString(byte[] file, int column)
    {
        var offset = BitConverter.ToInt32(file, 20 + column * 4);
        var stringBytes = BitConverter.ToInt32(file, 16);
        var at = 20 + ChrRacesDbc.RowBytes + offset;
        var end = 20 + ChrRacesDbc.RowBytes + stringBytes;
        var text = new StringBuilder();
        while (at < end && file[at] != 0)
            text.Append((char)file[at++]);
        return text.ToString();
    }

    private static bool CheckPreview(StudioSession session)
    {
        var folder = Path.Combine(Path.GetTempPath(), "raceforge-preview-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteCube(folder);
        var cubeBytes = File.ReadAllBytes(Path.Combine(folder, "cube.m2"));
        var wrapped = new byte[8 + cubeBytes.Length];
        "MD21"u8.CopyTo(wrapped);
        BitConverter.GetBytes(cubeBytes.Length).CopyTo(wrapped, 4);
        cubeBytes.CopyTo(wrapped, 8);
        var wrappedPath = Path.Combine(folder, "wrapped.m2");
        File.WriteAllBytes(wrappedPath, wrapped);
        File.Copy(Path.Combine(folder, "cube00.skin"), Path.Combine(folder, "wrapped00.skin"));
        var wrappedLoad = M2Parser.Parse(wrappedPath);
        if (!wrappedLoad.Ok || wrappedLoad.Mesh is null || wrappedLoad.Mesh.Version != 264
            || wrappedLoad.Mesh.Indices is not [4, 5, 6, ..])
        {
            Fail(wrappedLoad.Message);
            return false;
        }
        var obj = ObjFile.Write(wrappedLoad.Mesh, Path.Combine(folder, "wrapped.obj"));
        var objText = obj.Path is null ? "" : File.ReadAllText(obj.Path);
        if (!obj.Ok || !objText.Contains("f 5/5/5 6/6/6 7/7/7", StringComparison.Ordinal))
        {
            Fail(obj.Message);
            return false;
        }

        var dxt5Path = Path.Combine(folder, "dxt5.blp");
        BlpImage.WriteDxt5(dxt5Path);
        var dxt5 = BlpImage.Decode(dxt5Path);
        if (!dxt5.Ok || dxt5.Image is null || dxt5.Image.PixelCount != 16
            || !PixelIs(dxt5.Image, 0, 255, 0, 0)
            || dxt5.Image.Rgba[4] != 0 || dxt5.Image.Rgba[5] != 0 || dxt5.Image.Rgba[6] != 255 || dxt5.Image.Rgba[7] != 0)
        {
            Fail(dxt5.Message);
            return false;
        }

        var dbcPath = Path.Combine(folder, "sample.dbc");
        var dbc = new byte[20 + 8 + 3];
        "WDBC"u8.CopyTo(dbc);
        BitConverter.GetBytes(1).CopyTo(dbc, 4);
        BitConverter.GetBytes(2).CopyTo(dbc, 8);
        BitConverter.GetBytes(8).CopyTo(dbc, 12);
        BitConverter.GetBytes(3).CopyTo(dbc, 16);
        BitConverter.GetBytes(0).CopyTo(dbc, 20);
        BitConverter.GetBytes(7).CopyTo(dbc, 24);
        dbc[28] = (byte)'H';
        dbc[29] = (byte)'i';
        File.WriteAllBytes(dbcPath, dbc);
        var table = DbcTable.Read(dbcPath);
        if (!table.Ok || table.Rows.Count != 1 || table.Rows[0].Value != "Hi | 7")
        {
            Fail(table.Message + " " + (table.Rows.Count == 0 ? "" : table.Rows[0].Value));
            return false;
        }
        var names = new List<byte>();
        var offsets = new int[41];
        for (var i = 0; i < 41; i++)
        {
            offsets[i] = names.Count;
            foreach (var ch in i == 40 ? "late-spell" : "early")
                names.Add((byte)ch);
            names.Add(0);
        }
        var many = new byte[20 + 41 * 4 + names.Count];
        "WDBC"u8.CopyTo(many);
        BitConverter.GetBytes(41).CopyTo(many, 4);
        BitConverter.GetBytes(1).CopyTo(many, 8);
        BitConverter.GetBytes(4).CopyTo(many, 12);
        BitConverter.GetBytes(names.Count).CopyTo(many, 16);
        for (var i = 0; i < 41; i++)
            BitConverter.GetBytes(offsets[i]).CopyTo(many, 20 + i * 4);
        names.CopyTo(many.AsSpan(20 + 41 * 4));
        var manyPath = Path.Combine(folder, "many.dbc");
        File.WriteAllBytes(manyPath, many);
        var capped = DbcTable.Read(manyPath);
        var late = DbcTable.Read(manyPath, "late-spell", 200);
        if (!capped.Ok || capped.Rows.Count != 40 || capped.Rows.Any(row => row.Value == "late-spell")
            || !capped.Message.Contains("The first 40 records are shown.", StringComparison.Ordinal)
            || !late.Ok || late.Rows.Count != 1 || late.Rows[0].Label != "Record 40" || late.Rows[0].Value != "late-spell"
            || !late.Message.Contains("1 decoded rows contain \"late-spell\".", StringComparison.Ordinal))
        {
            Fail(capped.Message + " | " + late.Message);
            return false;
        }
        var other = File.ReadAllBytes(dbcPath);
        other[0] = (byte)'W';
        other[1] = (byte)'D';
        other[2] = (byte)'C';
        other[3] = (byte)'5';
        File.WriteAllBytes(dbcPath, other);
        var wdc = DbcTable.Read(dbcPath);
        if (wdc.Ok || wdc.Rows.Count != 0 || !wdc.Message.Contains("WDC5", StringComparison.Ordinal))
        {
            Fail(wdc.Message);
            return false;
        }
        var wdc5Path = Path.Combine(folder, "sample.db2");
        File.WriteAllBytes(wdc5Path, SampleWdc5(encrypted: false));
        var wdc5 = DbcTable.Read(wdc5Path);
        if (!wdc5.Ok || wdc5.Rows.Count != 1 || wdc5.Rows[0].Value != "1 | Hi")
        {
            Fail(wdc5.Message + " " + (wdc5.Rows.Count == 0 ? "" : wdc5.Rows[0].Value));
            return false;
        }
        var missed = DbcTable.Read(wdc5Path, "nope", 200);
        var found = DbcTable.Read(wdc5Path, "Hi", 200);
        if (!missed.Ok || missed.Rows.Count != 0 || !missed.Message.Contains("0 decoded rows contain \"nope\".", StringComparison.Ordinal)
            || !found.Ok || found.Rows.Count != 1 || found.Rows[0].Value != "1 | Hi")
        {
            Fail(missed.Message + " | " + found.Message);
            return false;
        }
        var lockedPath = Path.Combine(folder, "locked.db2");
        File.WriteAllBytes(lockedPath, SampleWdc5(encrypted: true));
        var locked = DbcTable.Read(lockedPath);
        if (locked.Ok || locked.Rows.Count != 0 || !locked.Message.Contains("not decrypted", StringComparison.Ordinal))
        {
            Fail(locked.Message);
            return false;
        }
        var unlockedBytes = SampleWdc5(encrypted: false);
        unlockedBytes[204] = 1; // a section that names a TACT key but arrived decrypted
        var unlockedPath = Path.Combine(folder, "unlocked.db2");
        File.WriteAllBytes(unlockedPath, unlockedBytes);
        var unlocked = DbcTable.Read(unlockedPath);
        if (!unlocked.Ok || unlocked.Rows.Count != 1)
        {
            Fail("a decrypted section was not read: " + unlocked.Message);
            return false;
        }

        var classicPath = Path.Combine(folder, "classic.m2");
        File.WriteAllBytes(classicPath, SampleEmbedded());
        var classic = M2Parser.Parse(classicPath);
        if (!classic.Ok || classic.Mesh is null || classic.Mesh.Version != 256 || classic.Mesh.Indices is not [0, 1, 2]
            || !classic.Message.Contains("embedded profile 0", StringComparison.Ordinal))
        {
            Fail(classic.Message);
            return false;
        }

        var cube = File.ReadAllBytes(Path.Combine(folder, "cube.m2"));
        var skin = File.ReadAllBytes(Path.Combine(folder, "cube00.skin"));
        var modelMpq = Path.Combine(folder, "models.mpq");
        using (MpqArchive.Create(
            modelMpq,
            [
                MpqFile.New(new MemoryStream(cube), "models\\cube.m2"),
                MpqFile.New(new MemoryStream(skin), "models\\cube00.skin")
            ],
            new MpqArchiveCreateOptions
            {
                BlockSize = 3,
                ListFileCreateMode = MpqFileCreateMode.Overwrite
            }))
        {
        }
        var listed = MpqArchiveReader.List(modelMpq);
        var modelName = listed.Entries.FirstOrDefault(entry => entry.Name.Contains("cube.m2", StringComparison.OrdinalIgnoreCase))?.Name;
        if (!listed.Ok || modelName is null)
        {
            Fail(listed.Message + " " + string.Join(", ", listed.Entries.Select(entry => entry.Name)));
            return false;
        }
        var fromArchive = ModelFiles.OpenMpq(modelMpq, modelName);
        var archived = fromArchive.ModelPath is null ? null : M2Parser.Parse(fromArchive.ModelPath);
        if (archived is null || !archived.Ok || archived.Mesh is null || archived.Mesh.Indices is not [4, 5, 6, ..])
        {
            Fail(fromArchive.Message + " " + archived?.Message);
            return false;
        }
        var archivedObj = ModelFiles.ExportObj(fromArchive.ModelPath!);
        if (!archivedObj.Ok || archivedObj.ObjPath is null || !File.Exists(archivedObj.ObjPath))
        {
            Fail(archivedObj.Message);
            return false;
        }

        var mpqPath = Path.Combine(folder, "sample.mpq");
        var payload = "raceforge"u8.ToArray();
        using (MpqArchive.Create(
            mpqPath,
            [MpqFile.New(new MemoryStream(payload), "note.txt")],
            new MpqArchiveCreateOptions
            {
                BlockSize = 3,
                ListFileCreateMode = MpqFileCreateMode.Overwrite
            }))
        {
        }
        var mpq = MpqArchiveReader.Read(mpqPath);
        if (!mpq.Ok || !mpq.Rows.Any(row => row.Label == "note.txt"))
        {
            Fail(mpq.Message);
            return false;
        }
        using (var archive = MpqArchive.Open(mpqPath, true))
        using (var entry = archive.OpenFile("note.txt"))
        {
            var read = new byte[payload.Length];
            if (entry.Read(read, 0, read.Length) != read.Length || !read.AsSpan().SequenceEqual(payload))
            {
                Fail("the MPQ entry was not the bytes that were stored");
                return false;
            }
        }

        FileDrop.Accept(session, [dbcPath]);
        if (session.Selection.Current.FullPath != dbcPath || session.Selection.Current.Fields.Count < 2)
        {
            Fail("dropping a DBC did not select it");
            return false;
        }
        FileDrop.Accept(session, [wrappedPath]);
        if (session.Selection.Current.FullPath != wrappedPath)
        {
            Fail("dropping an M2 did not select it");
            return false;
        }
        Console.WriteLine("Spell search past row 40: Ok");
        if (ModelCatalog.LastSkip(300, 300) != 0 || ModelCatalog.LastSkip(301, 300) != 300 || ModelCatalog.LastSkip(67858, 300) != 67800)
        {
            Fail("Last page did not land on the last full page");
            return false;
        }
        Console.WriteLine("Last model page: Ok");
        Console.WriteLine("WDC5 embedded skin MPQ model: Ok");
        Console.WriteLine("Preview MD21 OBJ DXT5 WDBC MPQ drop: Ok");
        return true;
    }

    private static byte[] SampleWdc5(bool encrypted)
    {
        var file = new byte[311];
        "WDC5"u8.CopyTo(file);
        BitConverter.GetBytes(5).CopyTo(file, 4);
        "RaceForge"u8.CopyTo(file.AsSpan(8));
        BitConverter.GetBytes(1).CopyTo(file, 136);
        BitConverter.GetBytes(2).CopyTo(file, 140);
        BitConverter.GetBytes(8).CopyTo(file, 144);
        BitConverter.GetBytes(3).CopyTo(file, 148);
        BitConverter.GetBytes(1).CopyTo(file, 160);
        BitConverter.GetBytes(1).CopyTo(file, 164);
        BitConverter.GetBytes(2).CopyTo(file, 176);
        BitConverter.GetBytes(48).CopyTo(file, 188);
        BitConverter.GetBytes(1).CopyTo(file, 200);
        if (encrypted)
            file[204] = 1;
        BitConverter.GetBytes(300).CopyTo(file, 212);
        BitConverter.GetBytes(1).CopyTo(file, 216);
        BitConverter.GetBytes(3).CopyTo(file, 220);
        BitConverter.GetBytes(308).CopyTo(file, 224);
        BitConverter.GetBytes((ushort)4).CopyTo(file, 250);
        BitConverter.GetBytes((ushort)32).CopyTo(file, 254);
        BitConverter.GetBytes((ushort)32).CopyTo(file, 276);
        BitConverter.GetBytes((ushort)32).CopyTo(file, 278);
        BitConverter.GetBytes(1).CopyTo(file, 300);
        BitConverter.GetBytes(4).CopyTo(file, 304);
        file[308] = (byte)'H';
        file[309] = (byte)'i';
        if (encrypted)
            Array.Clear(file, 300, 8); // a reader without the key leaves the section's records as zeros
        return file;
    }

    private static byte[] SampleEmbedded()
    {
        const int vertexAt = 0x100;
        const int profileAt = 0x190;
        const int lookupAt = 0x1C0;
        const int indexAt = 0x1C8;
        var file = new byte[indexAt + 6];
        file[0] = (byte)'M';
        file[1] = (byte)'D';
        file[2] = (byte)'2';
        file[3] = (byte)'0';
        file[5] = 1;
        BitConverter.GetBytes(3).CopyTo(file, 0x3C);
        BitConverter.GetBytes(vertexAt).CopyTo(file, 0x40);
        BitConverter.GetBytes(1).CopyTo(file, 0x44);
        BitConverter.GetBytes(profileAt).CopyTo(file, 0x48);
        BitConverter.GetBytes(1f).CopyTo(file, vertexAt + 48);
        BitConverter.GetBytes(1f).CopyTo(file, vertexAt + 96 + 4);
        BitConverter.GetBytes(3).CopyTo(file, profileAt);
        BitConverter.GetBytes(lookupAt).CopyTo(file, profileAt + 4);
        BitConverter.GetBytes(3).CopyTo(file, profileAt + 8);
        BitConverter.GetBytes(indexAt).CopyTo(file, profileAt + 12);
        file[lookupAt + 2] = 1;
        file[lookupAt + 4] = 2;
        file[indexAt + 2] = 1;
        file[indexAt + 4] = 2;
        return file;
    }

    private static bool HasForbiddenExport(string directory)
    {
        string[] forbidden = [".dbc", ".mpq", ".sql", ".cpp", ".h", ".hpp", ".c", ".cc", ".cxx"];
        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Any(file => forbidden.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));
    }

    private static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.0001f;

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static bool CheckRaceBody(StudioSession session)
    {
        var folder = Path.Combine(Path.GetTempPath(), "raceforge-body-" + Guid.NewGuid().ToString("N"));
        M2Fixture.WriteTwoBones(folder);
        var model = Path.Combine(folder, "two-bones.m2");
        var before = Hash(model);
        var parsed = M2Parser.Parse(model);
        if (!parsed.Ok || parsed.Mesh is null || parsed.Mesh.BoneWeights.Length != 32 || parsed.Mesh.BoneWeights[0] != 255 || parsed.Mesh.BoneIndices[0] != 0)
        {
            Fail(parsed.Message);
            return false;
        }
        var posed = SkeletonPose.Skin(parsed.Mesh, [new BoneAdjustment { Index = 0, RotationZ = 90 }]);
        if (Math.Abs(posed.Positions[3] - 1f) > 0.001f || Math.Abs(posed.Positions[4] - 1f) > 0.001f || Math.Abs(posed.Positions[5] + 1f) > 0.001f)
        {
            Fail($"bone 0 Z 90 left vertex 1 at {posed.Positions[3]}, {posed.Positions[4]}, {posed.Positions[5]}");
            return false;
        }
        if (Hash(model) != before)
        {
            Fail("posing changed the source model");
            return false;
        }
        var poseDirectory = Path.Combine(folder, "pose-project");
        Directory.CreateDirectory(poseDirectory);
        var stored = SkeletonPose.Save(poseDirectory, model, [new BoneAdjustment { Index = 0, RotationZ = 90 }]);
        var loaded = SkeletonPose.Load(poseDirectory, model);
        if (loaded.Count != 1 || loaded[0].RotationZ != 90 || !File.Exists(stored))
        {
            Fail("skeleton pose did not round-trip");
            return false;
        }
        SkeletonPose.Save(poseDirectory, model, [new BoneAdjustment { Index = 0 }]);
        if (File.Exists(stored) || SkeletonPose.Load(poseDirectory, model).Count != 0)
        {
            Fail("a bind-pose adjustment was stored");
            return false;
        }

        var bmp = Path.Combine(folder, "swatch.bmp");
        WriteBmp(bmp, 255, 0, 0);
        var image = ImageFile.Read(bmp);
        if (!image.Ok || image.Rgba is null || image.Width != 2 || image.Rgba[0] != 255 || image.Rgba[1] != 0 || image.Rgba[2] != 0)
        {
            Fail(image.Message);
            return false;
        }
        var converted = Path.Combine(folder, "swatch.blp");
        BlpImage.WriteFromRgba(converted, image.Width, image.Height, image.Rgba);
        var decoded = BlpImage.Decode(converted);
        if (!decoded.Ok || decoded.Image is null || decoded.Image.Rgba[0] != 255 || decoded.Image.Rgba[1] != 0 || decoded.Image.Rgba[2] != 0)
        {
            Fail(decoded.Message);
            return false;
        }

        var projects = Path.Combine(folder, "projects");
        Directory.CreateDirectory(projects);
        session.Settings.Save(new Models.AppSettings { ProjectsDirectory = projects, WowClientPath = session.Settings.Current.WowClientPath });
        var created = session.Projects.Create("Imported Body", projects, null, "");
        if (!created.Ok)
        {
            Fail(created.Message);
            return false;
        }
        var mdx = Path.Combine(folder, "not-a-model.mdx");
        File.WriteAllBytes(mdx, [1, 2, 3, 4]);
        var rejected = RaceBody.UseAsBody(session, mdx, false);
        if (rejected.Ok || Directory.Exists(Path.Combine(session.Projects.DirectoryPath!, "Models", "Male")) && Directory.EnumerateFiles(Path.Combine(session.Projects.DirectoryPath!, "Models", "Male")).Any())
        {
            Fail(rejected.Message);
            return false;
        }
        var imported = RaceBody.UseAsBody(session, model, false);
        var male = Path.Combine(session.Projects.DirectoryPath!, "Models", "Male", "two-bones.m2");
        var skin = Path.Combine(session.Projects.DirectoryPath!, "Models", "Male", "two-bones00.skin");
        var race = ProjectRace.Open(session.Projects.DirectoryPath);
        if (!imported.Ok || !File.Exists(male) || !File.Exists(skin)
            || !string.Equals(Path.GetFullPath(race.Get("maleModel")), Path.GetFullPath(male), StringComparison.OrdinalIgnoreCase))
        {
            Fail(imported.Message);
            return false;
        }
        var texture = RaceBody.ImportTexture(session, bmp, male);
        var beside = Path.Combine(session.Projects.DirectoryPath!, "Models", "Male", "two-bones.blp");
        if (!texture.Ok || !File.Exists(beside))
        {
            Fail(texture.Message);
            return false;
        }
        var server = ClientPackage.BuildServer(session.Projects.DirectoryPath, new DateTimeOffset(2026, 12, 3, 0, 40, 0, TimeSpan.FromHours(-5)));
        if (server.Status != ProjectExportStatus.Failed || server.SqlPath is not null || server.DbcPath is not null
            || !File.ReadAllText(server.ReportPath!).Contains("playercreateinfo.class", StringComparison.Ordinal))
        {
            Fail(server.Message);
            return false;
        }
        Console.WriteLine("Race body pose texture: Ok");
        return true;
    }

    /// <summary>Paint, 3D strokes, test shapes, attach points, roles, sounds, and skeleton borrowing, without a window.</summary>
    private static bool CheckStudioTools(StudioSession session, string root)
    {
        var folder = Path.Combine(root, "studio-tools");
        Directory.CreateDirectory(folder);

        float[] quadPositions = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0];
        float[] quadUvs = [0, 0, 1, 0, 1, 1, 0, 1];
        uint[] quadIndices = [0, 1, 2, 0, 2, 3];
        var geometry = new PaintGeometry(quadPositions, quadUvs, quadIndices, new float[4]);
        var surface = new PaintSurface(256);
        var layer = surface.AddLayer("Skin 1", PaintLayer.KindSkin, "");
        surface.BeginStroke(layer);
        var stamped = surface.StampAt(geometry, new Vector3(0.5f, 0.5f, 0), Vector3.UnitZ, 0.2f,
            new BrushSettings(200, 40, 30, 1f, 0.7f, 0.5f, 0.25f, false, false));
        var cells = surface.EndStroke();
        var center = (128 * surface.Width + 128) * 4;
        if (!stamped || cells.Count != 1 || !surface.HasPaint || surface.Color[center] != 200 || surface.Color[center + 3] == 0
            || surface.Material[center] == 0 || surface.Material[center + 1] == 0 || !surface.CanUndo)
        {
            Fail("a brush stamp did not paint the atlas with its color and finish");
            return false;
        }
        var paintFolder = Path.Combine(folder, "paint");
        var saveError = surface.Save(paintFolder);
        var loaded = PaintSurface.Load(paintFolder, out var loadError);
        if (saveError is not null || loadError is not null || !loaded.HasPaint || loaded.Color[center] != 200 || loaded.Layers.Count != 1)
        {
            Fail("paint did not survive save and load: " + (saveError ?? loadError));
            return false;
        }
        if (!surface.Undo() || surface.Color[center + 3] != 0 || !surface.CanRedo || !surface.Redo() || surface.Color[center] != 200)
        {
            Fail("paint undo and redo did not restore the atlas");
            return false;
        }
        var png = Path.Combine(folder, "dot.png");
        PngWriter.Write(png, 2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 0, 0, 0, 0]);
        var pngBytes = File.ReadAllBytes(png);
        if (pngBytes.Length < 45 || pngBytes[0] != 0x89 || pngBytes[1] != (byte)'P' || pngBytes[2] != (byte)'N' || pngBytes[3] != (byte)'G')
        {
            Fail("the PNG writer did not write a PNG");
            return false;
        }

        var line = new Stroke3D
        {
            Id = 1, Shape = Stroke3D.ShapeLine, Radius = 0.05f, PointyEnd = true,
            Points = [0.2f, 0.5f, 0, 0, 0, 1, 0.5f, 0.5f, 0, 0, 0, 1, 0.8f, 0.5f, 0, 0, 0, 1],
            Anchors = [0, 1, 1]
        };
        var spike = new Stroke3D { Id = 2, Shape = Stroke3D.ShapeSpike, Radius = 0.05f, Length = 0.3f, Points = [0.5f, 0.2f, 0, 0, 0, 1], Anchors = [0] };
        var built = StrokeMesh.Build([line, spike], quadPositions, quadPositions);
        var highest = 0f;
        for (var i = 2; i < built.Vertices.Length; i += StrokeMesh.VertexFloats)
            highest = Math.Max(highest, built.Vertices[i]);
        if (built.Indices.Length < 12 || built.Indices.Length % 3 != 0 || built.Vertices.Length % StrokeMesh.VertexFloats != 0
            || built.Indices.Any(index => index >= built.Vertices.Length / StrokeMesh.VertexFloats)
            || highest < 0.25f || StrokeMesh.Profile(line, 1f) > 0.001f || StrokeMesh.Profile(line, 0f) < 0.049f)
        {
            Fail("3D strokes did not build a line with a pointy end and a spike that stands off the surface");
            return false;
        }

        foreach (var shape in TestShapes.All)
        {
            var mesh = TestShapes.Mesh(shape.Token);
            if (mesh is null || mesh.VertexCount < 4 || mesh.Indices.Length < 12 || mesh.Indices.Any(index => index >= mesh.VertexCount))
            {
                Fail($"the test shape {shape.Id} has no usable triangles");
                return false;
            }
        }
        if (TestShapes.IsToken("helm.m2") || TestShapes.Mesh("helm.m2") is not null)
        {
            Fail("a file path was taken for a test shape");
            return false;
        }

        if (!CharacterSlot.IsKnown("stand") || !CharacterSlot.IsKnown("attack-2h") || !CharacterSlot.IsKnown("dance")
            || !CharacterSlot.IsKnown("jump") || !CharacterSlot.IsKnown("sheath") || CharacterSlot.All.Count < 40
            || CharacterSlot.All.Select(slot => slot.Id).Distinct().Count() != CharacterSlot.All.Count
            || CharacterSlot.All.Count(slot => CharacterSlot.IsEssential(slot.Id)) != 3)
        {
            Fail("the animation roles do not cover two-handed attacks, dancing, jumping, and sheathing");
            return false;
        }
        string[] sounds = ["attack", "death", "footstep", "wound", "laugh", "roar", "jump", "sheath", "unsheath"];
        if (sounds.Any(id => !SoundEvent.IsKnown(id)) || SoundEvent.All.Select(item => item.Id).Distinct().Count() != SoundEvent.All.Count)
        {
            Fail("the sound events do not cover taking damage, laughing, roaring, and the rest");
            return false;
        }
        if (M2Extras.AttachmentFor("head") != 11 || M2Extras.AttachmentFor("sheath-main") != 26 || M2Extras.AttachmentFor("mainhand") != 1)
        {
            Fail("armor slots do not map to the attachment ids the game uses");
            return false;
        }

        var directory = session.Projects.DirectoryPath;
        var donor = directory is null ? null : Path.Combine(directory, "Models", "Male", "body.m2");
        if (donor is null || !File.Exists(donor))
        {
            Fail("the skeleton donor fixture is missing");
            return false;
        }
        if (M2Extras.Attachments(donor).Count != 0 || M2Extras.Events(donor).Count != 0 || M2Extras.DescribeSounds(donor).Length == 0)
        {
            Fail("a model without attachments or events was not reported as such");
            return false;
        }
        var history = AnimationAssignmentHistory.Open(directory);
        var before = history.Get("dance");
        var many = history.AssignMany([("dance", 69), ("attack-2h", 18), ("not-a-role", 1)]);
        if (many != 2 || history.Get("dance") != 69 || history.Get("attack-2h") != 18 || !history.Undo() || history.Get("dance") != before
            || history.Get("attack-2h") is not null)
        {
            Fail("assigning many animation roles was not one undo step");
            return false;
        }

        var donorHash = Hash(donor);
        float[] bodyPositions = [0, 0, 0, 0.5f, 0, 0, 0, 0.5f, 0, 0, 0, 4];
        float[] bodyNormals = [0, 0, -1, 1, 0, 0, 0, 1, 0, 0, 0, 1];
        float[] bodyUvs = [0, 0, 1, 0, 0, 1, 1, 1];
        uint[] bodyIndices = [0, 2, 1, 0, 1, 3, 1, 2, 3, 2, 0, 3];
        var rigged = SkeletonDonor.Write(donor, bodyPositions, bodyNormals, bodyUvs, bodyIndices, Path.Combine(folder, "rigged"), "tetra_on_body", fitBody: false);
        var riggedMesh = rigged.ModelPath is null ? null : M2Parser.Parse(rigged.ModelPath).Mesh;
        if (!rigged.Ok || riggedMesh is null || riggedMesh.VertexCount != 4 || riggedMesh.Indices.Length != 12 || riggedMesh.Bones.Count != 2
            || Math.Abs(riggedMesh.Positions[11] - 4f) > 0.001f || Math.Abs(riggedMesh.Uvs[7] - 1f) > 0.001f
            || riggedMesh.BoneWeights[0] + riggedMesh.BoneWeights[1] + riggedMesh.BoneWeights[2] + riggedMesh.BoneWeights[3] == 0
            || riggedMesh.BoneIndices[12] != 1 || riggedMesh.BoneWeights[12] != 255
            || Hash(donor) != donorHash)
        {
            Fail("borrowing a skeleton did not write the body on the donor's bones: " + rigged.Message);
            return false;
        }
        var refused = SkeletonDonor.Write(Path.Combine(folder, "dot.png"), bodyPositions, bodyNormals, bodyUvs, bodyIndices, Path.Combine(folder, "rigged"), "bad", fitBody: true);
        if (refused.Ok || File.Exists(Path.Combine(folder, "rigged", "bad.m2")))
        {
            Fail("a file that is not a model was accepted as a skeleton donor");
            return false;
        }
        return true;
    }

    private static bool CheckImportedMesh(StudioSession session, string root)
    {
        var folder = Path.Combine(root, "imported-mesh");
        Directory.CreateDirectory(folder);
        var obj = Path.Combine(folder, "body.obj");
        File.WriteAllText(obj, "v 0 0 0\nv 1 0 0\nv 0 0 2\nf 1 2 3\n");
        var projects = Path.Combine(folder, "projects");
        Directory.CreateDirectory(projects);
        session.Settings.Save(new Models.AppSettings { ProjectsDirectory = projects, WowClientPath = session.Settings.Current.WowClientPath });
        var created = session.Projects.Create("Imported Mesh", projects, null, "");
        if (!created.Ok || session.Projects.DirectoryPath is null)
        {
            Fail(created.Message);
            return false;
        }
        var directory = session.Projects.DirectoryPath;
        SkeletonMarks.Save(directory, obj,
        [
            new SkeletonMark { Id = 1, Name = "Root", ParentId = -1 },
            new SkeletonMark { Id = 2, Name = "Head", ParentId = 1, Z = 2 }
        ]);
        var imported = RaceBody.UseAsBody(session, obj, female: false, hd: false);
        var model = Path.Combine(directory, "Models", "Male", "body.m2");
        var parsed = M2Parser.Parse(model);
        var race = ProjectRace.Open(directory);
        var head = parsed.Mesh?.Bones.FirstOrDefault(bone => bone.Index == 1);
        var weighted = parsed.Mesh is not null && parsed.Mesh.VertexCount >= 3 && parsed.Mesh.BoneIndices[8] == 1 && parsed.Mesh.BoneWeights[8] == 255;
        if (!imported.Ok || parsed.Mesh is null || parsed.Mesh.Sequences.Count != 0 || parsed.Mesh.Bones.Count != 2
            || parsed.Mesh.Bones[0].KeyBoneId != 26 || parsed.Mesh.Bones[0].ParentIndex != -1
            || head is null || head.ParentIndex != 0 || head.KeyBoneId != 6 || Math.Abs(head.Pivot.Z - 2f) > 0.001f
            || !weighted
            || !imported.Message.Contains("No animation", StringComparison.Ordinal)
            || race.EditingHd
            || !string.Equals(Path.GetFullPath(race.Get("maleModel")), Path.GetFullPath(model), StringComparison.OrdinalIgnoreCase))
        {
            Fail(imported.Message + " " + parsed.Message);
            return false;
        }

        var stl = Path.Combine(folder, "hd-body.stl");
        var triangle = new byte[84 + 50];
        BitConverter.GetBytes(1).CopyTo(triangle, 80);
        BitConverter.GetBytes(1f).CopyTo(triangle, 84 + 12 + 4);
        BitConverter.GetBytes(1f).CopyTo(triangle, 84 + 24);
        BitConverter.GetBytes(1f).CopyTo(triangle, 84 + 36 + 8);
        File.WriteAllBytes(stl, triangle);
        var hd = RaceBody.UseAsBody(session, stl, female: true, hd: true);
        race = ProjectRace.Open(directory);
        var hdModel = race.Get("femaleModelHd");
        var hdParsed = hdModel.Length == 0 ? null : M2Parser.Parse(hdModel).Mesh;
        if (!hd.Ok || hdParsed is null || hdParsed.Bones.Count != 1 || hdParsed.Bones[0].KeyBoneId != -1 || hdParsed.Sequences.Count != 0
            || !hd.Message.Contains("center", StringComparison.Ordinal)
            || race.Get("femaleModel").Length != 0
            || !race.EditingHd
            || race.Get("maleModelHd").Length != 0)
        {
            Fail(hd.Message);
            return false;
        }

        var bad = Path.Combine(folder, "bad.obj");
        File.WriteAllText(bad, "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        SkeletonMarks.Save(directory, bad, [new SkeletonMark { Id = 1, Name = "Root", ParentId = 99 }]);
        var rejected = RaceBody.UseAsBody(session, bad, female: false, hd: true);
        if (rejected.Ok || File.Exists(Path.Combine(directory, "Models", "MaleHd", "bad.m2")))
        {
            Fail(rejected.Message);
            return false;
        }

        var fbx = Path.Combine(folder, "nope.fbx");
        File.WriteAllBytes(fbx, [1, 2, 3]);
        var unread = RaceBody.UseAsBody(session, fbx, false);
        if (unread.Ok || !unread.Message.Contains(".obj", StringComparison.Ordinal))
        {
            Fail(unread.Message);
            return false;
        }

        race = ProjectRace.Open(directory);
        if (!string.Equals(Path.GetFullPath(race.Get("maleModel")), Path.GetFullPath(model), StringComparison.OrdinalIgnoreCase))
            race.SetField("maleModel", model);
        if (!race.SetField("femaleModel", model) || !race.SetField("modelDetail", ProjectRace.DetailSd)
            || race.EditingHd
            || !string.Equals(Path.GetFullPath(race.Get("femaleModel")), Path.GetFullPath(model), StringComparison.OrdinalIgnoreCase))
        {
            Fail("The imported race did not store both SD models");
            return false;
        }
        var missingHd = Path.Combine(folder, "missing-hd.m2");
        if (!race.SetField("maleModelHd", missingHd))
        {
            Fail("The HD path was not stored");
            return false;
        }
        var exported = ProjectExport.Export(directory, null, new DateTimeOffset(2026, 12, 3, 22, 45, 0, TimeSpan.FromHours(-5)));
        var lines = exported.ValidationPath is null ? [] : File.ReadAllLines(exported.ValidationPath);
        if (exported.Status != ProjectExportStatus.Ok
            || !ReportSection(lines, "Missing optional models:").Contains("male HD: " + missingHd)
            || !File.Exists(Path.Combine(exported.ExportDirectory!, "Models", "male", "body00.skin")))
        {
            Fail(exported.Message);
            return false;
        }
        var linesReady = RaceReadiness.Check(directory);
        if (!linesReady.Any(line => line.Title == "Male HD" && !line.Done)
            || !linesReady.Any(line => line.Title == "Female HD" && line.Done && line.Detail.Contains("on disk", StringComparison.Ordinal))
            || !linesReady.Any(line => line.Title == "Model detail" && line.Done))
        {
            Fail("The checklist hid a missing HD file or invented an HD model");
            return false;
        }
        Console.WriteLine("Imported mesh: Ok");
        Console.WriteLine("Model detail: Ok");
        return true;
    }

    private static void WriteBmp(string path, byte red, byte green, byte blue)
    {
        var header = new byte[54];
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BitConverter.GetBytes(54 + 16).CopyTo(header, 2);
        BitConverter.GetBytes(54).CopyTo(header, 10);
        BitConverter.GetBytes(40).CopyTo(header, 14);
        BitConverter.GetBytes(2).CopyTo(header, 18);
        BitConverter.GetBytes(2).CopyTo(header, 22);
        header[26] = 1;
        header[28] = 24;
        var pixels = new byte[16];
        for (var i = 0; i < 2; i++)
        {
            pixels[i * 8] = blue;
            pixels[i * 8 + 1] = green;
            pixels[i * 8 + 2] = red;
            pixels[i * 8 + 4] = blue;
            pixels[i * 8 + 5] = green;
            pixels[i * 8 + 6] = red;
        }
        File.WriteAllBytes(path, header.Concat(pixels).ToArray());
    }

    public static int RunCdn()
    {
        var root = Path.Combine(Path.GetTempPath(), "raceforge-cdn-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("RACEFORGE_APPDATA", root);
        try
        {
            var session = new StudioSession();
            session.Start();
            var (builds, report) = session.Cdn.LoadBuildsAsync().GetAwaiter().GetResult();
            Console.WriteLine(report);
            var build = builds.FirstOrDefault(row => row.Product == "wow" && row.Region.Equals("us", StringComparison.OrdinalIgnoreCase));
            if (build is null)
                return Fail("wow us build was not in the version list");
            var lookup = session.Cdn.LookupAsync(build, build.BuildConfig).GetAwaiter().GetResult();
            if (!lookup.Ok || lookup.Row is null)
                return Fail(lookup.Message);
            var bytes = File.ReadAllBytes(lookup.Row.CachePath);
            var hash = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
            if (hash != build.BuildConfig)
                return Fail($"MD5 {hash} does not equal {build.BuildConfig}");
            if (lookup.Row.ContentLength is long length && length != bytes.Length)
                return Fail($"Content-Length {length} does not equal {bytes.Length}");
            Console.WriteLine($"CDN SMOKE OK {build.VersionName} {bytes.Length} bytes");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static bool CheckLocalIndex(StudioSession session, string root)
    {
        var folder = Path.Combine(root, "asset-library");
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.WriteAllBytes(Path.Combine(folder, "Hero.M2"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(folder, "nested", "voice.ogg"), [4, 5, 6, 7]);
        File.WriteAllBytes(Path.Combine(folder, "Creature.MDX"), [8, 9]);
        File.WriteAllText(Path.Combine(folder, "note.txt"), "skip");
        session.Settings.Save(new AppSettings
        {
            ProjectsDirectory = Path.Combine(root, "projects"),
            WowClientPath = Path.Combine(root, "missing-client"),
            AssetDirectory = folder
        });
        session.Settings.Load();
        if (session.Settings.Current.AssetDirectory != folder)
        {
            Fail("asset directory was not saved");
            return false;
        }
        // The installer's WoW folder replaces the saved one once, keeps the other settings, and its file goes away.
        var handOff = Path.Combine(AppPaths.Root, "installer-wow-folder.txt");
        var savedClient = session.Settings.Current.WowClientPath;
        File.WriteAllText(handOff, "﻿" + root + "\r\n");
        session.Settings.TakeInstallerChoice();
        session.Settings.Load();
        if (session.Settings.Current.WowClientPath != root || session.Settings.Current.AssetDirectory != folder || File.Exists(handOff))
        {
            Fail("the WoW folder chosen in the installer was not taken into the settings");
            return false;
        }
        session.Settings.Current.WowClientPath = savedClient;
        session.Settings.Save(session.Settings.Current);
        var scan =session.LocalAssets.Scan(session.Settings.Current.AssetDirectory);
        if (!scan.Ok || !scan.Message.Contains("Indexed 3", StringComparison.Ordinal) || !scan.Message.Contains("Skipped 1", StringComparison.Ordinal))
        {
            Fail(scan.Message);
            return false;
        }
        var models = session.Database.LoadLocalAssets("hero", "Models");
        var hero = models.SingleOrDefault();
        if (hero is null || hero.Extension != "m2" || hero.ByteSize != 3 || hero.Status != AssetStatus.OnDisk || hero.NameFromFile != "Hero")
        {
            Fail("model search did not return the temp m2");
            return false;
        }
        if (session.Database.LoadLocalAssets(null, null).Any(row => row.FullPath.EndsWith("note.txt", StringComparison.OrdinalIgnoreCase)))
        {
            Fail("unsupported txt was indexed");
            return false;
        }
        File.Delete(Path.Combine(folder, "Hero.M2"));
        var missing = session.Database.LoadLocalAssets("Hero", "m2").SingleOrDefault();
        if (missing is null || missing.Status != AssetStatus.Missing)
        {
            Fail("deleted m2 was not reported missing");
            return false;
        }
        return true;
    }

    private static bool CheckCdnResume(StudioSession session)
    {
        var payload = Encoding.ASCII.GetBytes("raceforge-cdn-resume-check");
        var key = Convert.ToHexString(MD5.HashData(payload)).ToLowerInvariant();
        var build = new CdnBuild
        {
            Product = "test",
            Region = "us",
            BuildConfig = key,
            CdnConfig = "",
            BuildId = "1",
            VersionName = "test",
            CdnPath = "tpr/wow",
            Hosts = ["cdn.test"]
        };
        var uri = CdnService.CandidateUris(build.CdnPath, build.Hosts, key, configFirst: true)[0];
        var partial = Path.Combine(AppPaths.CdnCache, key + ".partial");
        Directory.CreateDirectory(AppPaths.CdnCache);
        File.WriteAllBytes(partial, payload[..8]);
        File.WriteAllText(partial + ".url", uri.ToString());
        var cdn = new CdnService(session.Log, session.Database, new ResumeHandler(payload));
        var resumed = cdn.LookupAsync(build, key).GetAwaiter().GetResult();
        if (!resumed.Ok || resumed.Row is null || resumed.Row.Status != AssetStatus.Downloaded)
        {
            Fail(resumed.Message);
            return false;
        }
        if (new FileInfo(resumed.Row.CachePath).Length != payload.Length)
        {
            Fail("resumed file length is wrong");
            return false;
        }
        var unsupported = cdn.LookupAsync(build, "not-a-key").GetAwaiter().GetResult();
        if (unsupported.Ok || !unsupported.Message.Contains("Unsupported", StringComparison.Ordinal))
        {
            Fail(unsupported.Message);
            return false;
        }
        var missing = new CdnService(session.Log, session.Database, new MissingHandler()).LookupAsync(build, new string('a', 32)).GetAwaiter().GetResult();
        if (missing.Ok || !missing.Message.Contains("404", StringComparison.Ordinal))
        {
            Fail(missing.Message);
            return false;
        }
        return true;
    }

    private sealed class ResumeHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;

        public ResumeHandler(byte[] payload) => _payload = payload;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var from = request.Headers.Range?.Ranges.FirstOrDefault()?.From;
            if (from != 8)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("expected a resume from byte 8")
                });
            }
            var rest = _payload[8..];
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(rest)
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(8, _payload.Length - 1, _payload.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class MissingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                ReasonPhrase = "Not Found",
                Content = new StringContent("missing object")
            });
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("SMOKE FAIL: " + message);
        return 1;
    }
}
