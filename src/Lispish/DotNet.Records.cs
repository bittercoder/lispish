using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json.Serialization;

namespace Lispish;

// The .NET classes of records, which have the shape of C#'s records. A record is a RecordValue to Lispish, and its
// object is made the first time .NET needs one.
internal static partial class DotNet
{
    // Weakly, as the types of a disposed evaluator are unloaded, and their objects are collected.
    private static readonly ConditionalWeakTable<Type, RecordType> RecordClasses = new();
    private static readonly ConditionalWeakTable<object, RecordValue> RecordObjects = new();

    /// <summary>The start of the names of the assemblies that types are made in.</summary>
    internal const string ClassAssemblyPrefix = ClassNamespace + ".";

    /// <summary>The name .NET has for a field or enum member, as <c>:read-write</c> is <c>ReadWrite</c>.</summary>
    public static string MemberName(string name)
    {
        var made = new StringBuilder();
        foreach (var part in name.TrimEnd('?', '!').Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            made.Append(char.ToUpperInvariant(part[0]));
            foreach (var c in part.AsSpan(1)) made.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        return made.Length == 0 ? name : made.ToString();
    }

    /// <summary>The record that an object of a record's class is, or null for any other object.</summary>
    public static RecordValue? RecordOf(object value)
    {
        // Most objects are not records, which looking for their class first finds out with one lookup.
        if (!RecordClasses.TryGetValue(value.GetType(), out var type)) return null;
        if (RecordObjects.TryGetValue(value, out var known)) return known;

        var values = type.Fields.Select(f => ToLispish(value.GetType().GetProperty(MemberName(f))!.GetValue(value))).ToArray();
        // What C# made has only had the checks of its .NET types.
        var made = new RecordValue(type, type.Check(values)) { Object = value };
        return RecordObjects.GetValue(value, _ => made);
    }

    /// <summary>The object of a record's class that has its field values.</summary>
    public static object RecordObject(RecordValue record)
    {
        if (record.Object is { } made) return made;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("A record is nested too deeply to pass to .NET", default);

        var type = record.Type.ClrType();
        var constructor = type.GetConstructors().Single(c => c.GetParameters().Length == record.Values.Length);
        var parameters = constructor.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var (value, takes) = (record.Values[i], parameters[i].ParameterType);
            if (takes == typeof(object)) arguments[i] = Natural(value);
            else if (takes.IsInstanceOfType(value)) arguments[i] = value;
            else if (TryConvert(value, takes, out var converted)) arguments[i] = converted.Value;
            else
                throw RecordFaults.Of(
                    $"{record.Type.Name}: {record.Type.Fields[i]} is {value.ToSyntax()}, which .NET cannot hold as {NameOf(takes)}",
                    default, "this needs the record as a .NET object",
                    $"Give {record.Type.Fields[i]} the type BigInteger if it can be this large.");
        }

        made = constructor.Invoke(arguments);
        RecordObjects.AddOrUpdate(made, record);
        return record.Object = made;
    }

    // The records whose classes are being made on this thread, which making one for an attribute would make again.
    [ThreadStatic] private static HashSet<RecordType>? _making;

    public static bool IsMaking(RecordType record) => _making?.Contains(record) == true;

    /// <summary>
    /// Makes the classes of records: one record's, or those of all the cases of a union with the closed class they extend,
    /// which have to be in one assembly.
    /// </summary>
    public static void MakeRecords(AssemblyLoadContext context, IReadOnlyList<RecordType> records, RecordUnion? union)
    {
        var making = _making ??= [];
        var added = records.Where(making.Add).ToList();
        try
        {
            Make(context, records, union);
        }
        finally
        {
            making.ExceptWith(added);
        }
    }

    private static void Make(AssemblyLoadContext context, IReadOnlyList<RecordType> records, RecordUnion? union)
    {
        const TypeAttributes sealedClass = TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit;
        var first = records[0];
        var assembly = union is null
            ? new NewAssembly(context, first.Space, first.Name,
                first.IsStruct ? sealedClass | TypeAttributes.SequentialLayout : sealedClass)
            : new NewAssembly(context, union.Space, union.Name, TypeAttributes.Public | TypeAttributes.Abstract);

        TypeBuilder? @base = null;
        ConstructorBuilder? baseConstructor = null;
        if (union is not null)
        {
            @base = assembly.Builder;
            if (HasClosedTypes) @base.SetCustomAttribute(ClosedMarker());
            // Only the cases, which are in its assembly, can call this.
            baseConstructor = @base.DefineConstructor(MethodAttributes.Assembly, CallingConventions.Standard, []);
            var il = baseConstructor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Ret);
        }

        var nullable = DefineNullableAttribute((ModuleBuilder)assembly.Builder.Module);
        var builders = union is null
            ? [assembly.Builder]
            : records.Select(r => assembly.Also(r.Name, sealedClass)).ToArray();
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            if ((record.IsStruct ? typeof(ValueType) : @base) is { } parent) builders[i].SetParent(parent);
            var members = record.Members?.Invoke(builders[i]);
            if (union is null && (record.Sum ?? record.Declaration) is { } declared)
                builders[i].SetCustomAttribute(TypeSchema.Declare(declared, record.ClassOf));
            DefineRecord(builders[i], record, baseConstructor, nullable,
                declared => CarrierOfField(declared, record, builders[i], union, @base, records, builders), members);
            if (members is var (spec, functions)) DefineRecordMembers(record, builders[i], spec, functions);
        }

        if (union is not null && records[0].Sum is { } sum)
            @base!.SetCustomAttribute(TypeSchema.Declare(sum, records[0].ClassOf));

        // Neither this nor the fields' converters are added in the browser, whose runtime stops on them.
        // So that System.Text.Json says which case it wrote, and can read the union back.
        if (@base is not null && !OperatingSystem.IsBrowser())
            for (var i = 0; i < records.Count; i++)
                if (!records[i].IsStruct)
                    @base.SetCustomAttribute(new CustomAttributeBuilder(
                        typeof(JsonDerivedTypeAttribute).GetConstructor([typeof(Type), typeof(string)])!,
                        [builders[i], records[i].Name]));

        var made = assembly.Load();
        if (union is not null) union.Base = made;
        for (var i = 0; i < records.Count; i++)
        {
            var type = union is null ? made : made.Assembly.GetType(builders[i].FullName!)!;
            RecordClasses.AddOrUpdate(type, records[i]);
            records[i].Made(type);
        }
    }

    private static void DefineRecordMembers(RecordType record, TypeBuilder builder, TypeSpec spec, IMethodBodies functions)
    {
        var form = record.MembersForm;
        if (spec.Base is not null)
            throw RecordFaults.Of($"{form}: a record has no base class", default, "this record extends a class",
                "Leave (:extends ...) out. Implement an interface, or use defunion for alternatives.");
        if (spec.Constructors.Count > 0)
            throw RecordFaults.Of($"{form}: a record's constructor takes its fields", spec.Constructors[0].At,
                "a record has one already", "Leave it out. To work a value out first, write a function that calls the record's name.");
        var stored = spec.Fields.Select(f => (f.Name, f.At)).Concat(spec.Properties.Concat(spec.Events)
            .Where(p => p.Accessors.Any(a => a.Function < 0)).Select(p => (p.Name, p.At))).ToList();
        if (stored is [var first, ..])
            throw RecordFaults.Of(
                $"{form}: {first.Name} holds a value, so write it as a field of the record", first.At,
                "this stores a value", $"Add {first.Name} to the record's fields, or give it a body that works it out.");
        // What the class is given for its fields and its equality cannot be written again. ToString can.
        var given = record.Fields.Select(MemberName).Concat(["Equals", "GetHashCode", "Deconstruct"]).ToHashSet();
        var again = spec.Methods.Select(m => (m.Name, m.At)).Concat(spec.Properties.Select(p => (p.Name, p.At)))
            .FirstOrDefault(m => given.Contains(m.Name));
        if (again.Name is not null)
            throw RecordFaults.Of($"{form}: {record.Name} already has a {again.Name}", again.At,
                "the record has this already", "Give the member another name.");
        foreach (var attribute in spec.Attributes) builder.SetCustomAttribute(attribute);
        foreach (var implemented in spec.Interfaces.SelectMany(WithInherited).Distinct())
            builder.AddInterfaceImplementation(implemented);
        DefineMembers(form, record.Name, builder, spec,
            record.IsStruct ? typeof(ValueType) : typeof(object), functions);
        foreach (var method in spec.Statics) DefineStaticMethod(builder, method, functions);
    }

    private static Type CarrierOfField(TypeExpr? type, RecordType record, TypeBuilder builder, RecordUnion? union,
        TypeBuilder? @base, IReadOnlyList<RecordType> together, TypeBuilder[] builders)
    {
        switch (type)
        {
            case null:
                return typeof(object);
            case DeclaredType { Record: { } other }:
                // A struct cannot hold itself.
                if (other == record) return record.IsStruct ? typeof(object) : builder;
                // Another case of the union is being made now too.
                for (var i = 0; i < together.Count; i++)
                    if (together[i] == other) return builders[i];
                return other.ClrType();
            case DeclaredType declared when GenericOf(declared.Name, record.Name, builder) is { } ofItself:
                return ofItself;
            case DeclaredType declared when union is not null && GenericOf(declared.Name, union.Name, @base!) is { } ofUnion:
                return ofUnion;
            case DeclaredType declared:
                return declared.Arguments.Count == 0 && union?.Name == declared.Name ? @base! : record.UnionClass(declared.ToString()) ?? typeof(object);
            case UnionType { Choices: var choices } when choices.Where(c => !c.Equals(TypeExpr.Nil)).ToList() is [var one]:
                var carrier = CarrierOfField(one, record, builder, union, @base, together, builders);
                return carrier.IsValueType && !ContainsBuilder(carrier) && Nullable.GetUnderlyingType(carrier) is null
                    ? typeof(Nullable<>).MakeGenericType(carrier)
                    : carrier;
            default:
                var found = TypeRules.Carry(type).Carrier;
                return found == typeof(void) ? typeof(object) : found;
        }
    }

    /// <summary>
    /// The generic type that a name such as <c>List&lt;node&gt;</c> writes, with <paramref name="self"/> as the argument
    /// of that name; null if no argument, at any depth, is the name.
    /// </summary>
    public static Type? GenericOf(string written, string name, Type self, Func<string, bool>? argument = null)
    {
        var used = false;
        try
        {
            var made = Find(written);
            return used ? made : null;
        }
        // A constraint of the definition that the argument does not meet.
        catch (ArgumentException)
        {
            return null;
        }

        Type? Find(string part)
        {
            if (part == name)
            {
                used = true;
                return self;
            }

            if (!TypeNames.TrySplitGeneric(part, out var definition, out var arguments))
                return TryFindArgument(part, out var found) ? found : null;
            // A generic union names itself with its variables, as Tree<A> does, and has one class for all of them.
            if (definition[..definition.IndexOf('<')] == name)
            {
                if (argument is not null && !arguments.All(a => argument(a) || Find(a) is not null)) return null;

                used = true;
                return self;
            }

            var types = arguments.Select(Find).ToArray();
            return TryFindType(definition, out var open) && !types.Contains(null)
                ? open.MakeGenericType(types!)
                : null;
        }
    }

    // The attribute by which C#'s compiler reads whether a reference may be null, which each assembly defines for itself.
    private static ConstructorInfo DefineNullableAttribute(ModuleBuilder module)
    {
        var builder = module.DefineType("System.Runtime.CompilerServices.NullableAttribute",
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class, typeof(Attribute));
        var constructor = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(byte)]);
        var il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(Attribute).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [])!);
        il.Emit(OpCodes.Ret);
        builder.CreateType();
        return constructor;
    }

    private const MethodAttributes PublicMethod = MethodAttributes.Public | MethodAttributes.HideBySig;

    private static void DefineRecord(TypeBuilder builder, RecordType record, ConstructorInfo? baseConstructor,
        ConstructorInfo nullable, Func<TypeExpr?, Type> carrier,
        (TypeSpec Spec, IMethodBodies)? members)
    {
        var isStruct = record.IsStruct;
        var names = record.Fields.Select(MemberName).ToArray();
        var types = record.Types.Select(d => carrier(d?.Type)).ToArray();
        var fields = names.Select((n, i) =>
            builder.DefineField($"<{n}>k__BackingField", types[i], FieldAttributes.Private | FieldAttributes.InitOnly)).ToArray();
        var objectConstructor = typeof(object).GetConstructor(Type.EmptyTypes)!;

        void Annotate(Action<CustomAttributeBuilder> set, int i)
        {
            // The browser's runtime cannot read an attribute whose type is in the assembly it is on.
            if (types[i].IsValueType || OperatingSystem.IsBrowser()) return;
            var allowsNil = record.Types[i] is not { } declared || Admit.Accepts(NilValue.Instance, declared.Type, static (_, _) => false);
            set(new CustomAttributeBuilder(nullable, [(byte)(allowsNil ? 2 : 1)]));
        }

        var constructor = builder.DefineConstructor(PublicMethod, CallingConventions.Standard, types);
        var il = constructor.GetILGenerator();
        if (!isStruct)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, baseConstructor ?? objectConstructor);
        }

        // What a field's carrier says less than, said on what .NET code reads it by.
        var said = record.Types.Select(d => d is null ? null
            : TypeSchema.Member(d.Type, record.Sum ?? record.Declaration, record.ClassOf)).ToArray();

        for (var i = 0; i < types.Length; i++)
        {
            var parameter = constructor.DefineParameter(i + 1, ParameterAttributes.None, names[i]);
            if (said[i] is { } taken) parameter.SetCustomAttribute(taken);
            Annotate(parameter.SetCustomAttribute, i);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg, (short)(i + 1));
            il.Emit(OpCodes.Stfld, fields[i]);
        }

        il.Emit(OpCodes.Ret);

        for (var i = 0; i < types.Length; i++)
        {
            var get = builder.DefineMethod("get_" + names[i], PublicMethod | MethodAttributes.SpecialName, types[i], []);
            var body = get.GetILGenerator();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldfld, fields[i]);
            body.Emit(OpCodes.Ret);

            var set = builder.DefineMethod("set_" + names[i], PublicMethod | MethodAttributes.SpecialName);
            set.SetSignature(typeof(void), [typeof(IsExternalInit)], null, [types[i]], null, null);
            body = set.GetILGenerator();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldarg_1);
            body.Emit(OpCodes.Stfld, fields[i]);
            body.Emit(OpCodes.Ret);

            var property = builder.DefineProperty(names[i], PropertyAttributes.None, types[i], null);
            property.SetGetMethod(get);
            property.SetSetMethod(set);
            Annotate(property.SetCustomAttribute, i);
            if (said[i] is { } held) property.SetCustomAttribute(held);
            if (NeedsFieldConverter(types[i]) && !OperatingSystem.IsBrowser())
                property.SetCustomAttribute(new CustomAttributeBuilder(
                    typeof(RecordFieldJsonAttribute).GetConstructor([typeof(Type), typeof(int)])!, [builder, i]));
        }

        var equals = DefineEquality(builder, isStruct, fields, types);
        DefineHashCode(builder, fields, types);
        DefineOperators(builder, isStruct, equals);
        record.OwnText = members?.Spec.Methods.Any(m => m.Name == "ToString" && m.Parameters.Count == 0) == true;
        if (!record.OwnText) DefineToString(builder, record.Name, names, fields, types);
        DefineDeconstruct(builder, names, fields, types);
        if (isStruct) return;

        // What C#'s with calls: <Clone>$, which uses a copy constructor.
        var copy = builder.DefineConstructor(MethodAttributes.Private | MethodAttributes.HideBySig,
            CallingConventions.Standard, [builder]);
        il = copy.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, baseConstructor ?? objectConstructor);
        foreach (var field in fields)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Stfld, field);
        }

        il.Emit(OpCodes.Ret);
        il = builder.DefineMethod("<Clone>$", PublicMethod | MethodAttributes.Virtual | MethodAttributes.NewSlot, builder, [])
            .GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Newobj, copy);
        il.Emit(OpCodes.Ret);
    }

    private static MethodInfo Runtime(string name) => typeof(RecordRuntime).GetMethod(name)!;

    private static MethodBuilder DefineEquality(TypeBuilder builder, bool isStruct, FieldBuilder[] fields, Type[] types)
    {
        var equatable = typeof(IEquatable<>).MakeGenericType(builder);
        builder.AddInterfaceImplementation(equatable);
        var equals = builder.DefineMethod("Equals",
            PublicMethod | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, typeof(bool), [builder]);
        var il = equals.GetILGenerator();
        var no = il.DefineLabel();
        if (!isStruct)
        {
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Brfalse, no);
        }

        for (var i = 0; i < fields.Length; i++)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, fields[i]);
            il.Emit(OpCodes.Box, types[i]);
            if (isStruct) il.Emit(OpCodes.Ldarga_S, (byte)1);
            else il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldfld, fields[i]);
            il.Emit(OpCodes.Box, types[i]);
            il.Emit(OpCodes.Call, Runtime(nameof(RecordRuntime.AreEqual)));
            il.Emit(OpCodes.Brfalse, no);
        }

        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(no);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(equals, TypeBuilder.GetMethod(equatable, typeof(IEquatable<>).GetMethod("Equals")!));

        var other = builder.DefineMethod("Equals", PublicMethod | MethodAttributes.Virtual, typeof(bool), [typeof(object)]);
        il = other.GetILGenerator();
        var not = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Isinst, builder);
        il.Emit(OpCodes.Brfalse, not);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(isStruct ? OpCodes.Unbox_Any : OpCodes.Castclass, builder);
        il.Emit(OpCodes.Call, equals);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(not);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(other, typeof(object).GetMethod("Equals", [typeof(object)])!);
        return equals;
    }

    // An array of the fields, boxed.
    private static void EmitFieldArray(ILGenerator il, FieldBuilder[] fields, Type[] types)
    {
        il.Emit(OpCodes.Ldc_I4, fields.Length);
        il.Emit(OpCodes.Newarr, typeof(object));
        for (var i = 0; i < fields.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, fields[i]);
            il.Emit(OpCodes.Box, types[i]);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    private static void DefineHashCode(TypeBuilder builder, FieldBuilder[] fields, Type[] types)
    {
        var hash = builder.DefineMethod("GetHashCode", PublicMethod | MethodAttributes.Virtual, typeof(int), []);
        var il = hash.GetILGenerator();
        EmitFieldArray(il, fields, types);
        il.Emit(OpCodes.Call, Runtime(nameof(RecordRuntime.HashOf)));
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(hash, typeof(object).GetMethod("GetHashCode")!);
    }

    private static void DefineOperators(TypeBuilder builder, bool isStruct, MethodBuilder equals)
    {
        foreach (var (name, negate) in new[] { ("op_Equality", false), ("op_Inequality", true) })
        {
            var il = builder.DefineMethod(name, PublicMethod | MethodAttributes.Static | MethodAttributes.SpecialName,
                typeof(bool), [builder, builder]).GetILGenerator();
            var done = il.DefineLabel();
            if (isStruct)
            {
                il.Emit(OpCodes.Ldarga_S, (byte)0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, equals);
            }
            else
            {
                var same = il.DefineLabel();
                var none = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Beq, same);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Brfalse, none);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, equals);
                il.Emit(OpCodes.Br, done);
                il.MarkLabel(none);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Br, done);
                il.MarkLabel(same);
                il.Emit(OpCodes.Ldc_I4_1);
            }

            il.MarkLabel(done);
            if (negate)
            {
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ceq);
            }

            il.Emit(OpCodes.Ret);
        }
    }

    private static void DefineToString(TypeBuilder builder, string type, string[] names, FieldBuilder[] fields, Type[] types)
    {
        var method = builder.DefineMethod("ToString", PublicMethod | MethodAttributes.Virtual, typeof(string), []);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, type);
        il.Emit(OpCodes.Ldstr, string.Join(' ', names));
        EmitFieldArray(il, fields, types);
        il.Emit(OpCodes.Call, Runtime(nameof(RecordRuntime.Describe)));
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(method, typeof(object).GetMethod("ToString")!);
    }

    private static void DefineDeconstruct(TypeBuilder builder, string[] names, FieldBuilder[] fields, Type[] types)
    {
        if (fields.Length == 0) return;
        var method = builder.DefineMethod("Deconstruct", PublicMethod, typeof(void),
            types.Select(t => t.MakeByRefType()).ToArray());
        var il = method.GetILGenerator();
        for (var i = 0; i < fields.Length; i++)
        {
            method.DefineParameter(i + 1, ParameterAttributes.Out, names[i]);
            il.Emit(OpCodes.Ldarg, (short)(i + 1));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, fields[i]);
            il.Emit(OpCodes.Stobj, types[i]);
        }

        il.Emit(OpCodes.Ret);
    }
}
