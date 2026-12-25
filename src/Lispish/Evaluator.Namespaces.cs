namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineNamespaces()
    {
        var typeType = new RecordType("dotnet-type", ["name", "namespace", "kind"], this) { Printer = DotNetForms.PrintType };
        _core.DefineType(typeType);
        DefineRecordPredicateAndAccessors(typeType, _core);
    }
}
