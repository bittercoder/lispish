namespace Lispish;

// (defn name [doc] [parameter...] body...), where a string is the doc only if something follows it.
internal static class DefnLayout
{
    public static int ParametersAt(List form) => form.Count > 3 && form[2] is StringValue ? 3 : 2;
}
