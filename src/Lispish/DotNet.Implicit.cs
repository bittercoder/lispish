using System.Numerics;
using System.Reflection;

namespace Lispish;

internal static partial class DotNet
{
    // Whether .NET has an op_Implicit of either type that takes a value of the one and gives the other.
    internal static bool HasImplicit(Type source, Type target) =>
        target != typeof(object) && !target.IsInterface && !target.IsAssignableFrom(source)
        && ConversionsOf(target).Concat(ConversionsOf(source)).Any(m => m.Name == "op_Implicit"
            && target.IsAssignableFrom(m.ReturnType) && ProfileOf(m).Parameters is [var taken]
            && (taken.ParameterType.IsAssignableFrom(source)
                || Widenings.TryGetValue(source, out var wider) && wider.Contains(taken.ParameterType)
                // An Integer that is in the range of a smaller type is passed as that type.
                || source == typeof(long) && Integrals.Any(i => i.Type == taken.ParameterType)));

    // False where there is no operator for the value. thrown is what an operator threw, where one did.
    internal static bool TryOperator(SExprBase value, Type target, out SExprBase converted, out Exception? thrown)
    {
        (converted, thrown) = (value, null);
        object? held = value switch
        {
            DotNetObject { Value: var o } => o,
            TypedValue t => t.Value,
            StringValue s => s.Value,
            IntValue i => (long)i.Value,
            ByteValue b => b.Value,
            BigIntValue b => b.Value,
            FloatValue f => f.Value,
            DoubleValue d => d.Value,
            DecimalValue d => d.Value,
            BooleanValue b => b.Value,
            CharacterValue { Value.IsBmp: true } c => (char)c.Value.Value,
            _ => null
        };
        if (held is null || target == typeof(object) || target.IsInterface) return false;

        var source = held.GetType();
        foreach (var method in ConversionsOf(target).Concat(ConversionsOf(source)))
        {
            if (method.Name != "op_Implicit" || !target.IsAssignableFrom(method.ReturnType)
                || ProfileOf(method).Parameters is not [var parameter]
                || !TryStandard(held, source, parameter.ParameterType, constant: true, out var from))
                continue;
            try
            {
                converted = ToLispish(method.Invoke(null, [from]));
                return true;
            }
            catch (TargetInvocationException e)
            {
                thrown = e.InnerException ?? e;
            }
        }

        return false;
    }
}
