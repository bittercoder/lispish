namespace Lispish.Rewrite;

internal enum NoteKind
{
    Comment,
    String,
    InlineCode,
    OtherBlock,
    ReplOutput,
    NotCode,
    LeftLiteral,
    UnfinishedLiteral,
    Unreadable,
    Hole,
    NotWrittenOut,
    BareComma,
    CommonLispBindings,
    CommonLispInput,
    CommonLispCheck,
    MacroShape,
    QuotedData,
    OldName,
    NewName,
    NewReaderSyntax,
    NotAFunction,
}

/// <summary>A place that the tool could not be sure of.</summary>
internal sealed record Note(int Offset, NoteKind Kind, string Message);
