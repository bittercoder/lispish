namespace Lispish;

/// <summary>
/// Says what Lispish type a .NET type or member carries, where the .NET type says less. Lispish writes it on the types
/// it makes; C# code may apply it too.
/// </summary>
/// <param name="version">The version of the schema's form, which is <see cref="CurrentVersion"/>.</param>
/// <param name="schema">
/// Data written as Lispish: the declaration on a type, or the type of a member. <c>(%net "Name" 0)</c> stands for the
/// first of <paramref name="types"/> by the name that it is shown by. It is read and never run.
/// </param>
/// <param name="types">The .NET types the schema refers to, so that they are found in any load context.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Parameter | AttributeTargets.Property
    | AttributeTargets.ReturnValue, Inherited = false)]
public sealed class LispishTypeAttribute(int version, string schema, params Type[] types) : Attribute
{
    /// <summary>The version that this Lispish writes and reads.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The version of the schema's form.</summary>
    public int Version => version;

    /// <summary>The declaration or type, as data.</summary>
    public string Schema => schema;

    /// <summary>The .NET types the schema refers to.</summary>
    public Type[] Types => types;
}
