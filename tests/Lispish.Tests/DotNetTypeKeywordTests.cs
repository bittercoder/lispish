using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetTypeKeywordTests
{
    [Theory]
    [InlineData("(.Count (new System.Collections.Generic.Dictionary<string,long>))", "0")]
    [InlineData("(.Count (new System.Collections.Generic.HashSet<int> '(1 2)))", "2")]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Collections.Generic.List<string>>))", "0")]
    [InlineData("(import System.Collections.Generic) (import (System.Collections.Generic List)) (.Count (new List<bool>))", "0")]
    [InlineData("(long:Parse \"12\")", "12")]
    public void CSharpKeywordsNameTypes(string source, string expected) => Assert.Equal(expected, Eval(source));
}
