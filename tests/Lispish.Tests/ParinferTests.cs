using System.Text.Json;

namespace Lispish.Tests;

/// <summary>The cases are shared with the JavaScript port of the web editor, in tests/parinfer-cases.json.</summary>
public class ParinferTests
{
    private static readonly JsonElement Cases =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "parinfer-cases.json"))).RootElement;

    private static string Marker => Cases.GetProperty("marker").GetString()!;
    private static string Unmarked(string text) => text.Replace(Marker, "");
    private static int CursorOf(string text) => Math.Max(text.IndexOf(Marker, StringComparison.Ordinal), 0);

    public static TheoryData<string, string, string> IndentCases()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var c in Cases.GetProperty("indent").EnumerateArray())
            data.Add(c.GetProperty("name").GetString()!, c.GetProperty("text").GetString()!, c.GetProperty("expected").GetString()!);
        return data;
    }

    public static TheoryData<string, string, int> OpenCases()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var c in Cases.GetProperty("open").EnumerateArray())
            data.Add(c.GetProperty("name").GetString()!, c.GetProperty("text").GetString()!, c.GetProperty("depth").GetInt32());
        return data;
    }

    public static TheoryData<string, string, string> NextIndentCases()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var c in Cases.GetProperty("nextIndent").EnumerateArray())
            data.Add(c.GetProperty("name").GetString()!, c.GetProperty("text").GetString()!, c.GetProperty("expected").GetString()!);
        return data;
    }

    public static TheoryData<string> StableCases()
    {
        var data = new TheoryData<string>();
        foreach (var c in Cases.GetProperty("stable").EnumerateArray()) data.Add(c.GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(IndentCases))]
    public void IndentMode_GivesTheBracketsThatTheIndentationCallsFor(string name, string text, string expected)
    {
        _ = name;
        var (result, cursor) = Parinfer.IndentMode(Unmarked(text), CursorOf(text));
        if (expected.Contains(Marker, StringComparison.Ordinal))
            Assert.Equal(expected, result.Insert(cursor, Marker));
        else Assert.Equal(expected, result);
    }

    [Theory]
    [MemberData(nameof(OpenCases))]
    public void OpenAt_CountsTheBracketsOpenAtTheCursor(string name, string text, int depth)
    {
        _ = name;
        var plain = Unmarked(text);
        var cursor = text.Contains(Marker, StringComparison.Ordinal) && CursorOf(text) > 0 ? CursorOf(text) : plain.Length;
        Assert.Equal(depth, Parinfer.OpenAt(plain, cursor).Count);
    }

    [Theory]
    [MemberData(nameof(NextIndentCases))]
    public void NextIndent_IsThatOfTheBodyOfTheFormAroundTheCursor(string name, string text, string expected)
    {
        _ = name;
        Assert.Equal(expected, Parinfer.NextIndent(Unmarked(text), CursorOf(text)));
    }

    [Theory]
    [MemberData(nameof(StableCases))]
    public void IndentMode_GivesWhatItWouldNotChange(string text)
    {
        var once = Parinfer.IndentMode(text, text.Length).Text;
        Assert.Equal(once, Parinfer.IndentMode(once, once.Length).Text);
    }
}
