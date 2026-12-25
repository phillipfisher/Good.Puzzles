using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.Play;

/// <summary>Reads and writes saves exactly as schemas/profile.schema.json describes them, and checks every rule beyond it.</summary>
public static class ProfileJson
{
    private const int SchemaVersion = 1;
    private const double Far = 16;

    // Attempts never change, so only the one being played is written anew. The cuts of a large jigsaw are its biggest part.
    private static readonly ConditionalWeakTable<Attempt, byte[]> Attempts = [];
    private static readonly ConditionalWeakTable<JigsawGeometry, byte[]> Cuts = [];

    public static byte[] Write(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Json(json =>
        {
            json.WriteStartObject();
            json.WriteNumber("schemaVersion", SchemaVersion);
            json.WriteNumber("revision", profile.Revision);
            json.WriteStartObject("preferences");
            var p = profile.Preferences;
            json.WriteBoolean("sound", p.Sound);
            json.WriteBoolean("haptics", p.Haptics);
            json.WriteString("appearance", StrictJson.NameOf(p.Appearance));
            json.WriteString("mat", StrictJson.NameOf(p.Mat));
            json.WriteBoolean("showMoveCount", p.ShowMoveCount);
            json.WriteString("defaultDifficulty", StrictJson.NameOf(p.DefaultDifficulty));
            json.WriteString("slidingNumberOverlay", StrictJson.NameOf(p.SlidingNumberOverlay));
            json.WriteBoolean("jigsawRotation", p.JigsawRotation);
            json.WriteString("jigsawBoardAssist", StrictJson.NameOf(p.JigsawBoardAssist));
            json.WriteEndObject();
            json.WriteStartArray("attempts");
            foreach (var attempt in profile.Attempts)
            {
                json.WriteRawValue(Attempts.GetValue(attempt, static a => Json(j => WriteAttempt(j, a))), skipInputValidation: true);
            }

            json.WriteEndArray();
            json.WriteStartArray("completionRecords");
            foreach (var record in profile.Records)
            {
                json.WriteStartObject();
                WriteKey(json, record.Mode, record.Content, record.Rows, record.Columns, record.Rotation);
                json.WriteNumber("completedCount", record.Count);
                json.WriteString("firstUtc", StrictJson.Format(record.First));
                json.WriteString("lastUtc", StrictJson.Format(record.Last));
                json.WriteString("lastAttemptId", record.LastAttempt);
                if (record.BestMoves is { } best)
                {
                    json.WriteNumber("bestMoves", best);
                }
                else
                {
                    json.WriteNull("bestMoves");
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            WriteList(json, "earnedFrameIds", profile.EarnedFrames);
            json.WriteString("equippedFrameId", profile.EquippedFrame);
            WriteList(json, "pendingRewardIds", profile.PendingRewards);
            json.WriteEndObject();
        });
    }

    /// <summary>Throws <see cref="InvalidDataFormatException"/> unless the file is a complete, possible save.</summary>
    public static Profile Parse(ReadOnlyMemory<byte> utf8) => StrictJson.Read(utf8, root =>
    {
        root.Version(SchemaVersion);
        root.Object("schemaVersion", "revision", "preferences", "attempts", "completionRecords", "earnedFrameIds", "equippedFrameId", "pendingRewardIds");
        var p = root.GetProperty("preferences").Object("sound", "haptics", "appearance", "mat", "showMoveCount", "defaultDifficulty", "slidingNumberOverlay", "jigsawRotation", "jigsawBoardAssist");
        var profile = new Profile
        {
            Revision = root.Int("revision"),
            Preferences = new PlayerPreferences
            {
                Sound = p.Bool("sound"),
                Haptics = p.Bool("haptics"),
                Appearance = p.Name<Appearance>("appearance"),
                Mat = p.Name<Mat>("mat"),
                ShowMoveCount = p.Bool("showMoveCount"),
                DefaultDifficulty = p.Name<Difficulty>("defaultDifficulty"),
                SlidingNumberOverlay = p.Name<Choice>("slidingNumberOverlay"),
                JigsawRotation = p.Bool("jigsawRotation"),
                JigsawBoardAssist = p.Name<Choice>("jigsawBoardAssist"),
            },
            Attempts = [.. root.List("attempts", 0, 4096, ReadAttempt)],
            Records = [.. root.List("completionRecords", 0, 65536, ReadRecord)],
            EarnedFrames = [.. root.List("earnedFrameIds", 0, 128, StrictJson.Id)],
            EquippedFrame = root.GetProperty("equippedFrameId").ValueKind == JsonValueKind.Null ? null : root.Id("equippedFrameId"),
            PendingRewards = [.. root.List("pendingRewardIds", 0, 128, StrictJson.Id)],
        };
        profile.Validate();
        return profile;
    });

    /// <summary>Reads one attempt, as in fixtures/*-attempt.json.</summary>
    public static Attempt ParseAttempt(ReadOnlyMemory<byte> utf8) => StrictJson.Read(utf8, element =>
    {
        var attempt = ReadAttempt(element);
        attempt.Validate();
        return attempt;
    });

    private static byte[] Json(Action<Utf8JsonWriter> write)
    {
        var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            write(json);
        }

        return stream.ToArray();
    }

    private static void WriteList(Utf8JsonWriter json, string name, ImmutableArray<string> values)
    {
        json.WriteStartArray(name);
        foreach (var value in values)
        {
            json.WriteStringValue(value);
        }

        json.WriteEndArray();
    }

    private static void WriteKey(Utf8JsonWriter json, PuzzleMode mode, ContentKey? content, int rows, int columns, bool rotation)
    {
        json.WriteString("mode", StrictJson.NameOf(mode));
        if (content is null)
        {
            json.WriteNull("content");
        }
        else
        {
            json.WriteStartObject("content");
            json.WriteString("id", content.Id);
            json.WriteString("version", content.Version);
            json.WriteString("sha256", content.Sha256);
            json.WriteEndObject();
        }

        json.WriteNumber("rows", rows);
        json.WriteNumber("columns", columns);
        json.WriteBoolean("rotationEnabled", rotation);
    }

    private static void WriteAttempt(Utf8JsonWriter json, Attempt attempt)
    {
        json.WriteStartObject();
        json.WriteNumber("schemaVersion", SchemaVersion);
        json.WriteString("attemptId", attempt.Id);
        json.WriteNumber("revision", attempt.Revision);
        WriteKey(json, attempt.Mode, attempt.Content, attempt.Rows, attempt.Columns, attempt.Rotation);
        json.WriteString("seed", SplitMix64.Format(attempt.Seed));
        json.WriteNumber("rulesVersion", Attempt.RulesVersion);
        json.WriteString("createdUtc", StrictJson.Format(attempt.Created));
        json.WriteString("updatedUtc", StrictJson.Format(attempt.Updated));
        json.WriteString("status", attempt.IsCompleted ? "completed" : "active");
        json.WriteNumber("moveCount", attempt.MoveCount);
        WriteCamera(json, "boardCamera", attempt.BoardCamera);
        WriteCamera(json, "previewCamera", attempt.PreviewCamera);
        if (attempt.Sliding is { } sliding)
        {
            json.WriteStartObject("sliding");
            json.WriteStartArray("permutation");
            foreach (var tile in sliding.Board)
            {
                json.WriteNumberValue(tile);
            }

            json.WriteEndArray();
            json.WriteBoolean("numberOverlay", sliding.NumberOverlay);
            json.WriteEndObject();
        }

        if (attempt.Jigsaw is { } jigsaw)
        {
            json.WriteStartObject("jigsaw");
            json.WriteNumber("geometryVersion", JigsawGeometry.Version);
            json.WriteString("geometrySeed", SplitMix64.Format(jigsaw.GeometrySeed));
            json.WritePropertyName("canonicalEdges");
            json.WriteRawValue(Cuts.GetValue(jigsaw.Geometry, static g => Json(j => WriteCuts(j, g))), skipInputValidation: true);
            json.WriteStartArray("groups");
            foreach (var group in jigsaw.Groups)
            {
                json.WriteStartObject();
                json.WriteNumber("id", group.Id);
                json.WriteStartArray("members");
                foreach (var member in group.Members)
                {
                    json.WriteNumberValue(member);
                }

                json.WriteEndArray();
                json.WriteNumber("q", group.Q);
                json.WriteNumber("tx", group.Offset.X);
                json.WriteNumber("ty", group.Offset.Y);
                json.WriteBoolean("placed", group.Placed);
                json.WriteNumber("z", group.Z);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("workspace");
            json.WriteNumberValue(jigsaw.Workspace.Left);
            json.WriteNumberValue(jigsaw.Workspace.Top);
            json.WriteNumberValue(jigsaw.Workspace.Right);
            json.WriteNumberValue(jigsaw.Workspace.Bottom);
            json.WriteEndArray();
            json.WriteNumber("shakeCounter", jigsaw.ShakeCounter);
            json.WriteBoolean("showEdgesOnly", jigsaw.ShowEdgesOnly);
            json.WriteBoolean("boardAssist", jigsaw.BoardAssist);
            json.WriteEndObject();
        }

        json.WriteEndObject();
    }

    private static void WriteCamera(Utf8JsonWriter json, string name, Camera camera)
    {
        json.WriteStartObject(name);
        json.WriteNumber("centerX", camera.CenterX);
        json.WriteNumber("centerY", camera.CenterY);
        json.WriteNumber("zoom", camera.Zoom);
        json.WriteEndObject();
    }

    private static void WriteCuts(Utf8JsonWriter json, JigsawGeometry geometry)
    {
        json.WriteStartArray();
        for (var i = 0; i < geometry.Cuts.Length; i++)
        {
            var cut = geometry.Cuts[i];
            json.WriteStartObject();
            json.WriteString("id", JigsawGeometry.IdOf(geometry.Rows, geometry.Columns, i));
            json.WritePropertyName("start");
            WritePoint(cut.Start);
            json.WriteStartArray("segments");
            foreach (var segment in cut.Segments)
            {
                json.WriteStartArray();
                WritePoint(segment.Control1);
                WritePoint(segment.Control2);
                WritePoint(segment.End);
                json.WriteEndArray();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();

        void WritePoint(Vector point)
        {
            json.WriteStartArray();
            json.WriteNumberValue(point.X);
            json.WriteNumberValue(point.Y);
            json.WriteEndArray();
        }
    }

    private static ContentKey? ReadContent(JsonElement element)
    {
        var content = element.GetProperty("content");
        if (content.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        content.Object("id", "version", "sha256");
        return new ContentKey(content.Id("id"), content.VersionText("version"), content.Hash("sha256"));
    }

    private static CompletionRecord ReadRecord(JsonElement element)
    {
        element.Object("mode", "content", "rows", "columns", "rotationEnabled", "completedCount", "firstUtc", "lastUtc", "lastAttemptId", "bestMoves");
        return new CompletionRecord(
            element.Name<PuzzleMode>("mode"),
            ReadContent(element),
            element.Int("rows", 2, 16),
            element.Int("columns", 2, 16),
            element.Bool("rotationEnabled"),
            element.Int("completedCount", 1),
            element.Time("firstUtc"),
            element.Time("lastUtc"),
            element.Guid("lastAttemptId"),
            element.GetProperty("bestMoves").ValueKind == JsonValueKind.Null ? null : element.Int("bestMoves"));
    }

    private static Attempt ReadAttempt(JsonElement element)
    {
        element.Object(
            "schemaVersion", "attemptId", "revision", "mode", "content", "rows", "columns", "rotationEnabled", "seed", "rulesVersion", "createdUtc", "updatedUtc", "status", "moveCount", "boardCamera", "previewCamera", "sliding?", "jigsaw?");
        element.Version(SchemaVersion);
        element.Int("rulesVersion", Attempt.RulesVersion, Attempt.RulesVersion);
        var status = element.Text("status", 20);
        StrictJson.Check(status is "active" or "completed", "The status is not known.");
        var (rows, columns) = (element.Int("rows", 2, 16), element.Int("columns", 2, 16));
        return new Attempt
        {
            Id = element.Guid("attemptId"),
            Revision = element.Int("revision"),
            Mode = element.Name<PuzzleMode>("mode"),
            Content = ReadContent(element),
            Rows = rows,
            Columns = columns,
            Rotation = element.Bool("rotationEnabled"),
            Seed = ReadSeed(element, "seed"),
            Created = element.Time("createdUtc"),
            Updated = element.Time("updatedUtc"),
            IsCompleted = status == "completed",
            MoveCount = element.Int("moveCount"),
            BoardCamera = ReadCamera(element.GetProperty("boardCamera")),
            PreviewCamera = ReadCamera(element.GetProperty("previewCamera")),
            Sliding = element.TryGetProperty("sliding", out var sliding) ? ReadSliding(sliding) : null,
            Jigsaw = element.TryGetProperty("jigsaw", out var jigsaw) ? ReadJigsaw(jigsaw, rows, columns) : null,
        };
    }

    private static ulong ReadSeed(JsonElement element, string name)
    {
        var text = element.Text(name, 16);
        StrictJson.Check(text.Length == 16 && text.All(char.IsAsciiHexDigitLower), "A seed is not valid.");
        return SplitMix64.Parse(text);
    }

    private static Camera ReadCamera(JsonElement element)
    {
        element.Object("centerX", "centerY", "zoom");
        return new Camera(element.Number("centerX", -Far, Far), element.Number("centerY", -Far, Far), element.Number("zoom", 0, 4096));
    }

    private static SlidingState ReadSliding(JsonElement element)
    {
        element.Object("permutation", "numberOverlay");
        var tiles = element.List("permutation", 4, 64, t =>
        {
            StrictJson.Check(t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out _), "A tile is not valid.");
            return t.GetInt32();
        });
        return new SlidingState([.. tiles], element.Bool("numberOverlay"));
    }

    private static JigsawState ReadJigsaw(JsonElement element, int rows, int columns)
    {
        element.Object("geometryVersion", "geometrySeed", "canonicalEdges?", "groups", "workspace", "shakeCounter", "showEdgesOnly", "boardAssist");
        element.Int("geometryVersion", JigsawGeometry.Version, JigsawGeometry.Version);
        var seed = ReadSeed(element, "geometrySeed");
        var geometry = element.TryGetProperty("canonicalEdges", out _) ? ReadCuts(element, rows, columns) : JigsawGeometry.Generate(rows, columns, seed);
        var groups = element.List("groups", 1, 256, g =>
        {
            g.Object("id", "members", "q", "tx", "ty", "placed", "z");
            var members = g.List("members", 1, 256, m =>
            {
                StrictJson.Check(m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out _), "A piece is not valid.");
                return m.GetInt32();
            });
            return new JigsawGroup(g.Int("id", 0, 255), [.. members], g.Int("q", 0, 3), new Vector(g.Number("tx", -Far, Far), g.Number("ty", -Far, Far)), g.Bool("placed"), g.Int("z"));
        });
        var area = element.List("workspace", 4, 4, n => n.Number(-Far, Far));
        return new JigsawState(geometry, seed, [.. groups.OrderBy(g => g.Id)], new Box(area[0], area[1], area[2], area[3]), element.Int("shakeCounter"), element.Bool("showEdgesOnly"), element.Bool("boardAssist"));
    }

    private static JigsawGeometry ReadCuts(JsonElement element, int rows, int columns)
    {
        var cuts = element.List("canonicalEdges", 0, 480, e =>
        {
            e.Object("id", "start", "segments");
            var segments = e.List("segments", 1, 12, s =>
            {
                StrictJson.Check(s.ValueKind == JsonValueKind.Array && s.GetArrayLength() == 3, "A curve is not valid.");
                return new Cubic(ReadPoint(s[0]), ReadPoint(s[1]), ReadPoint(s[2]));
            });
            return (Id: e.Text("id", 12), Path: new CutPath(ReadPoint(e.GetProperty("start")), [.. segments]));
        });
        for (var i = 0; i < cuts.Count; i++)
        {
            StrictJson.Check(cuts[i].Id == JigsawGeometry.IdOf(rows, columns, i), "A cut is missing or repeated.");
        }

        return JigsawGeometry.FromCuts(rows, columns, [.. cuts.Select(c => c.Path)]);
    }

    private static Vector ReadPoint(JsonElement element)
    {
        StrictJson.Check(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 2, "A point is not valid.");
        return new Vector(element[0].Number(-Far, Far), element[1].Number(-Far, Far));
    }
}
