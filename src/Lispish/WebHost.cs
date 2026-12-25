using System.Collections.Frozen;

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
    /// The calls in some code that are written as forms of the host, which a program may also have defined for itself.
    /// </summary>
    public static IEnumerable<string> CalledIn(IEnumerable<SExprBase> forms)
    {
        foreach (var list in forms.OfType<List>())
        {
            if (list.IsEmpty) continue;
            if (list.First is Symbol { Package: null } head)
            {
                if (head.Name == "quote") continue;
                if (Forms.Contains(head.Name)) yield return head.Name;
            }

            foreach (var inner in CalledIn(list)) yield return inner;
        }
    }

    /// <summary>Every name, of which several are common words.</summary>
    public static readonly FrozenSet<string> Names = Forms.Concat([
        "append-two", "append-all", "%endpoint-result", "endpoint-verb-attribute", "endpoint-member", "ok", "created",
        "%endpoint-verbs", "%endpoint-options", "%lifetimes", "%endpoint-shape", "%endpoint-fail", "%one-of?",
        "%endpoint-title", "%check-endpoint", "%check-endpoint-rest", "%check-endpoint-body",
        "%check-routes", "%check-endpoint-await",
        "no-content", "not-found", "bad-request", "status", "text", "endpoint-name"
    ]).ToFrozenSet();
}
