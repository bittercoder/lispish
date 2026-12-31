using Lispish.LanguageServer;

namespace Lispish;

// Which function of lispish.frames a word calls, for the checker and completion alike.
internal static class FrameVerbNames
{
    private const string Module = "lispish.frames/";

    public static IEnumerable<RequireInfo> Of(IEnumerable<RequireInfo> requires) =>
        requires.Where(r => r.ByName && r.Target == "lispish/frames.lsp");

    // The function's own name, or null. The session says what a name is where the requires do not.
    public static string? Named(string word, IEnumerable<RequireInfo> requires, Func<string, string?> session)
    {
        if (word.StartsWith(Module, StringComparison.Ordinal)) return word[Module.Length..];
        foreach (var require in Of(requires))
        {
            if (require.Alias is { } alias && word.StartsWith(alias + "/", StringComparison.Ordinal))
                return word[(alias.Length + 1)..];
            if (require.Refer.FirstOrDefault(r => r.Local == word) is { Local: not null } referred) return referred.Name;
        }

        return session(word) is { } full && full.StartsWith(Module, StringComparison.Ordinal) ? full[Module.Length..] : null;
    }
}
