namespace Lispish;

/// <summary>
/// (declare-dotnet Type :effect e (member name [parameter...] :effect e)...).
/// </summary>
internal sealed class DeclareDotnetForm() : KernelForm("declare-dotnet")
{
    protected override Evaluator.SpecialForm Describe() => new(DotNetDeclaration.Usage, "Says what a .NET type's members do, which reflection cannot tell: :pure, :reads or :effects, or (of f), the effect of the function given as f.")
    {
        CheckStatically = static (_, form) => DotNetDeclaration.Read(form),
        Example = "(declare-dotnet System.Environment (member GetEnvironmentVariable :effect :reads))",
        Parts = [FormPart.Data("[rest...]")],
        Types = ["Type"],
        Arity = new(1, int.MaxValue, "type")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, _) = Reach(context);
        evaluator.EvalDeclareDotnet(form);
        return Step.Value(NilValue.Instance);
    }
}

/// <summary>
/// (declare-dotnet-assembly "name" :versions "[1.0,2.0)").
/// </summary>
internal sealed class DeclareDotnetAssemblyForm() : KernelForm("declare-dotnet-assembly")
{
    protected override Evaluator.SpecialForm Describe() => new(DotNetDeclaration.AssemblyUsage, "Says which versions of an assembly the file's declare-dotnet forms describe; they are passed over for others.")
    {
        CheckStatically = static (_, form) => DotNetDeclaration.Assembly(form),
        Example = "(declare-dotnet-assembly \"System.Private.CoreLib\" :versions \"(9.0,)\")",
        Parts = [FormPart.Data("[rest...]")],
        Arity = new(3, 4, "name", ":versions")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, _) = Reach(context);
        evaluator.EvalDeclareDotnetAssembly(form);
        return Step.Value(NilValue.Instance);
    }
}
