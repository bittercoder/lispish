using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class CommonLispModuleTests
{
    // Code in the module that does not take the new forms would stop working when they are all there is. A template
    // that computes its bindings has nothing to edit, and is noted as not written out.
    [Fact]
    public void TheModuleIsWrittenInTheNewForms()
    {
        var module = Rewriter.Rewrite(Libraries.Read(Libraries.PathOf("lispish.common-lisp")!));

        Assert.Empty(module.Edits);
        Assert.DoesNotContain(module.Notes, note => note.Kind == NoteKind.NotWrittenOut);
    }
}
