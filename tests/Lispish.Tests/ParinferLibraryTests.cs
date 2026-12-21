using System.Text.Json;

namespace Lispish.Tests;

/// <summary>The cases of the Parinfer library that <see cref="Parinfer"/> is a port of, with the brackets that they use.</summary>
public class ParinferLibraryTests
{
    private static JsonElement Load(string file) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "parinfer", file))).RootElement;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    // A character or a list of characters, as the library takes them.
    private static string? Chars(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null
            : v.ValueKind == JsonValueKind.String ? v.GetString()
            : string.Concat(v.EnumerateArray().Select(c => c.GetString()));

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static TheoryData<string, int> Cases(string file)
    {
        var data = new TheoryData<string, int>();
        foreach (var c in Load(file).EnumerateArray()) data.Add(file, c.GetProperty("id").GetInt32());
        return data;
    }

    public static TheoryData<string, int> Indent() => Cases("indent-mode.json");
    public static TheoryData<string, int> Paren() => Cases("paren-mode.json");
    public static TheoryData<string, int> Smart() => Cases("smart-mode.json");

    private static void Check(string file, int id, Parinfer.Mode mode)
    {
        var testCase = Load(file).EnumerateArray().First(c => c.GetProperty("id").GetInt32() == id);
        var text = testCase.GetProperty("text").GetString()!;
        var o = testCase.GetProperty("options");
        var changes = o.TryGetProperty("changes", out var list)
            ? list.EnumerateArray().Select(c => new ParinferChange(
                c.GetProperty("lineNo").GetInt32(), c.GetProperty("x").GetInt32(),
                c.GetProperty("oldText").GetString()!, c.GetProperty("newText").GetString()!)).ToList()
            : null;
        var options = new ParinferOptions
        {
            CursorX = Int(o, "cursorX"), CursorLine = Int(o, "cursorLine"),
            PrevCursorX = Int(o, "prevCursorX"), PrevCursorLine = Int(o, "prevCursorLine"),
            SelectionStartLine = Int(o, "selectionStartLine"), Changes = changes,
            ForceBalance = Flag(o, "forceBalance"), PartialResult = Flag(o, "partialResult"),
            OpenParenChars = Chars(o, "openParenChars") ?? "([{", CloseParenChars = Chars(o, "closeParenChars") ?? ")]}",
            CommentChars = Chars(o, "commentChars") ?? ";", BlockComments = false,
        };

        var expected = testCase.GetProperty("result");
        var actual = Parinfer.Run(mode, text, options);
        Assert.Equal(expected.GetProperty("text").GetString(), actual.Text);
        Assert.Equal(expected.GetProperty("success").GetBoolean(), actual.Success);
        Assert.Equal(Int(expected, "cursorX"), actual.CursorX);
        Assert.Equal(Int(expected, "cursorLine"), actual.CursorLine);
        if (expected.TryGetProperty("error", out var error))
        {
            Assert.NotNull(actual.Error);
            Assert.Equal(error.GetProperty("name").GetString(), actual.Error!.Name);
            Assert.Equal(error.GetProperty("lineNo").GetInt32(), actual.Error.LineNo);
            Assert.Equal(error.GetProperty("x").GetInt32(), actual.Error.X);
        }
        else Assert.Null(actual.Error);

        if (expected.TryGetProperty("tabStops", out var stops))
        {
            Assert.Equal(stops.GetArrayLength(), actual.TabStops.Count);
            var i = 0;
            foreach (var stop in stops.EnumerateArray())
            {
                var got = actual.TabStops[i++];
                Assert.Equal(stop.GetProperty("lineNo").GetInt32(), got.LineNo);
                Assert.Equal(stop.GetProperty("x").GetInt32(), got.X);
                Assert.Equal(stop.GetProperty("ch").GetString(), got.Ch.ToString());
                Assert.Equal(Int(stop, "argX"), got.ArgX);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Indent))]
    public void IndentMode_AgreesWithTheLibrary(string file, int id) => Check(file, id, Parinfer.Mode.Indent);

    [Theory]
    [MemberData(nameof(Paren))]
    public void ParenMode_AgreesWithTheLibrary(string file, int id) => Check(file, id, Parinfer.Mode.Paren);

    [Theory]
    [MemberData(nameof(Smart))]
    public void SmartMode_AgreesWithTheLibrary(string file, int id) => Check(file, id, Parinfer.Mode.Smart);
}
