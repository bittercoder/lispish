using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DoubleTextTests
{
    [Theory]
    [InlineData("(str 6.0)", "\"6.0\"")]
    [InlineData("(str -0.0 \" \" 1.5 \" \" 1e20)", "\"-0.0 1.5 1E+20\"")]
    [InlineData("(str ##NaN \" \" ##Inf \" \" ##-Inf)", "\"##NaN ##Inf ##-Inf\"")]
    [InlineData("(join \",\" [6.0 7.0])", "\"6.0,7.0\"")]
    [InlineData("(fstr \"x=\" 6.0)", "\"x=6.0\"")]
    [InlineData("(cl-format nil \"~a\" 6.0)", "\"6.0\"")]
    [InlineData("(let [x 6.0] (= (str [x]) (str \"[\" x \"]\")))", "true")]
    [InlineData("(format \"{0}\" 6.0)", "\"6\"")]
    public void A_Double_on_its_own_is_text_as_it_is_in_a_collection(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
