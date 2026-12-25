namespace Lispish;

public sealed partial class Evaluator
{
    // A record type of the language's own, for a form to make records of.
    internal RecordType LanguageType(string name)
    {
        NativeForms.Require(_core.TryLookupType(name, out var type), "the language has no record type named {0}", name);
        return type;
    }

    // Members are described by records of a built-in type, so the usual accessors work on them: dotnet-member-name,
    // -kind, -static, -params and -returns. There is no constructor, as only reflect makes them.
    private void DefineReflection()
    {
        var memberType = new RecordType("dotnet-member", ["name", "kind", "static", "params", "returns"], this)
        {
            Printer = DotNetForms.PrintMember
        };
        _core.DefineType(memberType);
        DefineRecordPredicateAndAccessors(memberType, _core);
    }

    private void DefineNamespaces()
    {
        var typeType = new RecordType("dotnet-type", ["name", "namespace", "kind"], this) { Printer = DotNetForms.PrintType };
        _core.DefineType(typeType);
        DefineRecordPredicateAndAccessors(typeType, _core);
    }

    internal static bool IsDescription(SExprBase value) =>
        value is RecordValue { Type.Printer: not null };
}
