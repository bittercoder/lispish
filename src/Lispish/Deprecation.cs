namespace Lispish;

/// <summary>
/// What <c>(deprecate name :since "version" :use replacement)</c> says of a definition. The replacement is a name, or
/// words that say what to do instead. The version of a built-in is Lispish's, and otherwise the program's own.
/// </summary>
internal sealed record Deprecation(string Name, string Since, SExprBase? Use, bool BuiltIn)
{
    /// <summary>The name to write instead, if that is what <see cref="Use"/> is.</summary>
    public string? Replacement => (Use as Symbol)?.ToSyntax();

    public string Message(string written)
    {
        var instead = Use switch
        {
            StringValue text => $": use {text.Value} instead",
            Symbol symbol => $": use {symbol.ToSyntax()} instead",
            _ => ""
        };
        return $"'{written}' is deprecated since {(BuiltIn ? "Lispish " : "")}{Since}{instead}";
    }
}
