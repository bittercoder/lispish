using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// Whether a .NET parameter, property or field takes nil, by the annotations that its assembly was compiled with. One
// that says nothing takes it.
internal static partial class DotNet
{
    private static readonly ConditionalWeakTable<object, object> Nullability = [];

    private static bool RefusesNil(ParameterInfo parameter) =>
        !parameter.ParameterType.IsValueType
        && (bool)Nullability.GetValue(parameter, static p => SaysNotNull(c => c.Create((ParameterInfo)p)));

    internal static bool RefusesNil(MemberInfo member) => member switch
    {
        PropertyInfo property => !property.PropertyType.IsValueType
            && (bool)Nullability.GetValue(property, static p => SaysNotNull(c => c.Create((PropertyInfo)p))),
        FieldInfo field => !field.FieldType.IsValueType
            && (bool)Nullability.GetValue(field, static f => SaysNotNull(c => c.Create((FieldInfo)f))),
        _ => false
    };

    // Whether a method's signature says that what it returns is not nil.
    private static bool GivesValue(MethodInfo method) => (bool)Nullability.GetValue(method.ReturnParameter,
        static p => SaysNotNull(c => c.Create((ParameterInfo)p), read: true));

    private static object SaysNotNull(Func<NullabilityInfoContext, NullabilityInfo> inspect, bool read = false)
    {
        try
        {
            // A context is not safe to share between threads.
            var said = inspect(new NullabilityInfoContext());
            return (read ? said.ReadState : said.WriteState) == NullabilityState.NotNull;
        }
        catch (InvalidOperationException)
        {
            // Trimmed away, as in a published program that asks for that.
            return false;
        }
    }
}
