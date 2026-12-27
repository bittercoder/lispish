using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class ImportGroupTests
{
    [Theory]
    [InlineData("(import (System.Collections.Generic List)) (def l (new List<System.Int32>)) (.Add l 4) (.Count l)", "1")]
    [InlineData("(import (System.Collections.Generic Dictionary)) (.Count (new Dictionary<System.String,System.Int32>))", "0")]
    [InlineData("(import (System.Collections.Generic List HashSet)) (.Count (new HashSet<System.Int32>))", "0")]
    [InlineData("(import (System Math)) (Math:Max 2 3)", "3")]
    public void ImportsEachNamedType(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void GivesBackTheNamesImported() =>
        Assert.Equal("(List HashSet)", Eval("(import (System.Collections.Generic List HashSet))"));

    [Theory]
    [InlineData("(import (System.Collections.Generic Nothing))", "Unknown .NET type: System.Collections.Generic.Nothing")]
    [InlineData("(import (System.Nowhere List))", "Unknown .NET type: System.Nowhere.List")]
    [InlineData("(import (System.Collections.Generic 5))", "import expects (import Type :as Name), (import Type), (import Namespace) or (import (Namespace Type...))")]
    [InlineData("(import ())", "import expects (import Type :as Name), (import Type), (import Namespace) or (import (Namespace Type...))")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
