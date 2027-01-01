using System.Reflection;
using Xunit.v3;

namespace Lispish;

/// <summary>
/// For tests of what is said in every file, whatever its mode: a file that does not say is loose in these, so that what
/// strict mode adds is not among what is found.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class LooseByDefaultAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => LanguageClause.Pretend("loose");

    public override void After(MethodInfo methodUnderTest, IXunitTest test) => LanguageClause.Pretend(null);
}
