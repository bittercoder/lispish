using System.Collections.Frozen;
using Lispish.LanguageServer;

namespace Lispish;

/// <summary>
/// What the lispish-web host adds (web.lsp and LispishWeb.cs), for what runs without it: <c>lispish</c> says where a
/// form of it is to be found, and the language server knows the names in a workspace that uses the host. lispish-web
/// itself asks its evaluator. A test keeps this complete.
/// </summary>
internal static class WebHost
{
    /// <summary>What a program calls to use the host.</summary>
    public static readonly FrozenSet<string> Forms =
        new[] { "defendpoints", "service", "serve", "configure-services", "configure-app" }.ToFrozenSet();

    /// <summary>
    /// The forms of the host that some code calls by name, where the name is not a local one. A program may still have
    /// defined one of them for itself, in this code or elsewhere.
    /// </summary>
    public static IReadOnlyList<string> CalledIn(string text)
    {
        if (!Forms.Any(form => text.Contains(form, StringComparison.Ordinal))) return [];
        // Text that is being typed may not read, and a defendpoints in it still says what it is.
        if (SymbolResolver.TryCreate(text) is not { } resolver)
            return text.Contains("(defendpoints", StringComparison.Ordinal) ? ["defendpoints"] : [];
        return
        [
            .. resolver.Uses
                .Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code && Forms.Contains(u.Name)
                            && text.AsSpan(0, u.Range.Start).TrimEnd().EndsWith("("))
                .Select(u => u.Name).Distinct()
        ];
    }

    /// <summary>Every name, of which several are common words.</summary>
    public static readonly FrozenSet<string> Names = Forms.Concat([
        "append-two", "append-all", "%endpoint-result", "endpoint-verb-attribute", "endpoint-member", "ok", "created",
        "%endpoint-verbs", "%endpoint-options", "%lifetimes", "%endpoint-shape", "%endpoint-fail", "%endpoint-one-of?",
        "%endpoint-title", "%check-endpoint", "%check-endpoint-rest", "%check-endpoint-body",
        "%check-routes", "%check-endpoint-await",
        "no-content", "not-found", "bad-request", "status", "text", "endpoint-name"
    ]).ToFrozenSet();
}
