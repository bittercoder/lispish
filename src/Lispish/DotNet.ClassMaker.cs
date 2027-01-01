using System.Runtime.Loader;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

// Classes: what has to be filled in from the base class and interfaces, which members a program wrote fill it, and the
// code for both.
internal static partial class DotNet
{
    /// <summary>A method that a class can, or has to, provide for its base class or an interface.</summary>
    private sealed record Slot(Type Owner, MethodInfo Target, MethodInfo Declared, Type[] Parameters, Type Returns)
    {
        public string Name => Declared.Name;
        public bool FromInterface => Declared.DeclaringType!.IsInterface;
        public bool Required => Declared.IsAbstract;

        public string Key => SignatureKey(Name, Declared.IsGenericMethod ? Declared.GetGenericArguments().Length : 0,
            Parameters);

        public bool IsOutOnly(int i) => Declared.GetParameters()[i] is { IsOut: true, IsIn: false };

        // The positions of the parameters that the function is given.
        public int[] Inputs => Enumerable.Range(0, Parameters.Length).Where(i => !IsOutOnly(i)).ToArray();
    }

    // A method to be made: what runs it, and the slots it fills.
    private sealed class Planned(MemberSpec member, Type[] parameters, Type returns)
    {
        public MemberSpec Member => member;
        public Type[] Parameters => parameters;
        public Type Returns => returns;
        public System.Collections.Generic.List<Slot> Slots { get; } = [];
        public bool IsBridge { get; init; }
    }

    private static bool ContainsBuilder(Type type) => type is TypeBuilder or GenericTypeParameterBuilder
        || type.HasElementType && ContainsBuilder(type.GetElementType()!)
        || type.IsGenericType && !type.IsGenericTypeDefinition && type.GetGenericArguments().Any(ContainsBuilder);

    private static string TypeKey(Type type) =>
        type.IsGenericMethodParameter ? $"!!{type.GenericParameterPosition}"
        : type.IsByRef ? TypeKey(type.GetElementType()!) + "&"
        : type.IsArray ? TypeKey(type.GetElementType()!) + "[]"
        : type.IsGenericType ? type.GetGenericTypeDefinition().FullName
            + "<" + string.Join(",", type.GetGenericArguments().Select(TypeKey)) + ">"
        : type.FullName ?? type.Name;

    private static string SignatureKey(string name, int arity, Type[] parameters) =>
        $"{name}`{arity}({string.Join(",", parameters.Select(TypeKey))})";

    // The methods of a type that can be given an implementation. A generic type given a type that is still being made,
    // as in IComparable<Node>, cannot be asked about itself, so its definition is.
    private static IEnumerable<Slot> SlotsOf(Type type, BindingFlags flags, Func<MethodInfo, bool> wanted)
    {
        var open = type.IsGenericType && ContainsBuilder(type) ? type.GetGenericTypeDefinition() : null;
        var arguments = open is null ? [] : type.GetGenericArguments();
        foreach (var method in (open ?? type).GetMethods(flags).Where(wanted))
        {
            var target = method;
            if (open is not null)
            {
                var declaring = method.DeclaringType!;
                if (declaring == open) target = TypeBuilder.GetMethod(type, method);
                else if (declaring.IsGenericType)
                    target = TypeBuilder.GetMethod(Substitute(declaring, arguments, []),
                        (MethodInfo)declaring.GetGenericTypeDefinition().GetMethods(flags)
                            .First(m => m.MetadataToken == method.MetadataToken));
            }

            yield return new Slot(type, target, method,
                method.GetParameters().Select(p => Substitute(p.ParameterType, arguments, [])).ToArray(),
                Substitute(method.ReturnType, arguments, []));
        }
    }

    // An interface and those it extends.
    private static IEnumerable<Type> WithInherited(Type type)
    {
        if (!(type.IsGenericType && ContainsBuilder(type))) return type.GetInterfaces().Prepend(type);
        var arguments = type.GetGenericArguments();
        return type.GetGenericTypeDefinition().GetInterfaces().Select(i => Substitute(i, arguments, [])).Prepend(type);
    }

    internal static bool IsOverridable(MethodInfo method) => method is { IsVirtual: true, IsFinal: false }
        && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) && method.Name != "Finalize";

    private static System.Collections.Generic.List<Slot> AllSlots(Type baseType, IEnumerable<Type> interfaces)
    {
        var slots = SlotsOf(baseType, AnyInstance, IsOverridable).ToList();
        if (slots.Count > 0 && baseType.IsAbstract && !ContainsBuilder(baseType)
            && baseType.GetMethods(AnyInstance).FirstOrDefault(m => m.IsAbstract && !IsOverridable(m)) is { } hidden)
            throw new EvalException(
                $"{NameOf(baseType)} cannot be extended, as {hidden.Name} is not visible outside its assembly",
                default);

        foreach (var type in interfaces.SelectMany(WithInherited).Distinct())
        {
            var definition = type.IsGenericType && ContainsBuilder(type) ? type.GetGenericTypeDefinition() : type;
            if (definition.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.IsAbstract))
                throw new EvalException(
                    $"{NameOf(definition)} has static abstract members, which are not supported", default);
            slots.AddRange(SlotsOf(type, BindingFlags.Public | BindingFlags.Instance, m => m.IsVirtual));
        }

        return slots;
    }

    private static string Describe(Slot slot)
    {
        var name = slot.Name;
        var accessor = slot.Declared.IsSpecialName && name.IndexOf('_') is > 0 and var at ? name[..at] : null;
        return $"{NameOf(slot.Owner)}.{(accessor is null ? name : $"{name[(accessor.Length + 1)..]} ({accessor})")}";
    }

    // Whether a slot could be what a member was written for.
    private static bool Fits(Slot slot, MemberSpec member)
    {
        if (slot.Name != member.Name) return false;
        if (member.Clause is { } clause && WithInheritedOrBase(clause).All(t => TypeKey(t) != TypeKey(slot.Owner))) return false;

        var inputs = slot.Inputs;
        if (inputs.Length != member.Parameters.Count) return false;
        for (var i = 0; i < inputs.Length; i++)
        {
            var type = slot.Parameters[inputs[i]];
            if (type.IsByRef) type = type.GetElementType()!;
            if (member.Parameters[i].Type is { } written && TypeKey(written) != TypeKey(type)) return false;
        }

        return member.Returns is null || TypeKey(member.Returns) == TypeKey(slot.Returns);
    }

    private static IEnumerable<Type> WithInheritedOrBase(Type type) => type.IsInterface ? WithInherited(type) : [type];

    // Decides which methods to make.
    private static (List<Planned>, List<(Slot, MethodInfo)>) Plan(string what, string name, TypeSpec spec, Type baseType,
        System.Collections.Generic.List<Slot> slots)
    {
        var planned = new System.Collections.Generic.List<Planned>();
        var taken = new Dictionary<string, Planned>();

        // Fills every slot of one shape with a method.
        void Fill(Slot chosen, MemberSpec member)
        {
            var shape = chosen.Key + ":" + TypeKey(chosen.Returns);
            if (chosen.Parameters.Append(chosen.Returns).Any(t => t.IsPointer || !ContainsBuilder(t) && t.IsByRefLike)
                || chosen.Returns.IsByRef)
                throw new EvalException(
                    $"{what}: {Describe(chosen)} takes or returns a type that is not supported", member.At);
            if (taken.ContainsKey(shape))
                throw new EvalException($"{what}: duplicate member: {member.Name}", member.At);

            var method = taken[shape] = new Planned(member, chosen.Parameters, chosen.Returns);
            method.Slots.AddRange(slots.Where(s => s.Key + ":" + TypeKey(s.Returns) == shape));
            planned.Add(method);
        }

        var accessors = spec.Properties.Concat(spec.Events)
            .SelectMany(p => p.Accessors.Select(a => (Accessor: a, Property: p)))
            .ToDictionary(p => p.Accessor, p => p.Property, (IEqualityComparer<MemberSpec>)ReferenceEqualityComparer.Instance);
        var unmatched = new System.Collections.Generic.List<MemberSpec>();

        foreach (var member in spec.Methods.Concat(accessors.Keys))
        {
            var candidates = slots.Where(s => Fits(s, member)).ToList();
            var own = candidates.Where(s => s.Owner == member.Clause).ToList();
            if (own.Count > 0) candidates = own;
            var shapes = candidates.DistinctBy(s => s.Key + ":" + TypeKey(s.Returns)).ToList();

            if (shapes.Count == 0) unmatched.Add(member);
            else if (shapes.Select(s => s.Key).Distinct().Count() > 1)
                throw new EvalException(
                    $"{what}: {member.Name} could be any of several overloads; write the parameter types", member.At);
            else
                foreach (var slot in shapes)
                    Fill(slot, member);
        }

        // What fills no slot is a method of the class's own, whose types have to be known.
        foreach (var member in unmatched)
        {
            var property = accessors.GetValueOrDefault(member);
            if (member.Clause is { } clause)
            {
                // A stored property may have an accessor that the interface doesn't ask for.
                if (property is not null && member.Function < 0
                    && property.Accessors.Any(a => planned.Any(p => ReferenceEquals(p.Member, a))))
                    continue;
                throw new EvalException(
                    $"{what}: {NameOf(clause)} has no member {property?.Name ?? member.Name} that takes these",
                    member.At)
                {
                    Explain = _ => new Diagnostic("No inherited member takes these")
                    {
                        Primary = new Label(default, $"{NameOf(clause)} has no {property?.Name ?? member.Name} with these parameters"),
                        Hint = $"Write the parameter types that {NameOf(clause)} gives it, or leave them out."
                    }
                };
            }

            var types = TypesOf(what, member);
            var key = SignatureKey(member.Name, 0, types);
            if (planned.Any(p => SignatureKey(p.Member.Name, 0, p.Parameters) == key))
                throw new EvalException($"{what}: duplicate member: {member.Name}", member.At);
            planned.Add(new Planned(member, types, member.Returns!));
        }

        return (planned, Complete(what, name, baseType, slots, planned));
    }

    // The written types of a member that has nothing to take them from.
    private static Type[] TypesOf(string what, MemberSpec member) => member.Parameters.Select(p => p.Type
        ?? throw new EvalException($"{what}: a parameter is (name Type), got {p.Name}", member.At)).ToArray();

    // Every abstract member needs something. One that differs from a written method only by returning less, as
    // IEnumerable.GetEnumerator does from IEnumerable<T>'s, is given the same function.
    private static List<(Slot, MethodInfo)> Complete(string what, string name, Type baseType,
        System.Collections.Generic.List<Slot> slots, System.Collections.Generic.List<Planned> planned)
    {
        var inherited = new List<(Slot, MethodInfo)>();
        var filled = planned.SelectMany(p => p.Slots).ToHashSet();
        var missing = new System.Collections.Generic.List<string>();
        foreach (var slot in slots.Where(s => s.Required && !filled.Contains(s)))
        {
            var like = planned.FirstOrDefault(p => p.Slots.Any(s => s.Key == slot.Key)
                && (slot.Returns == typeof(object)
                    || !p.Returns.IsValueType && !ContainsBuilder(p.Returns) && slot.Returns.IsAssignableFrom(p.Returns)));
            if (like is not null)
            {
                var bridge = new Planned(like.Member, slot.Parameters, slot.Returns) { IsBridge = true };
                bridge.Slots.Add(slot);
                planned.Add(bridge);
                filled.Add(slot);
            }
            else if (slot.FromInterface && !ContainsBuilder(baseType) && !slot.Parameters.Any(ContainsBuilder)
                && baseType.GetMethod(slot.Name, slot.Parameters) is { IsAbstract: false } has
                && has.ReturnType == slot.Returns)
            {
                if (!has.IsVirtual) inherited.Add((slot, has));
            }
            else
            {
                missing.Add(Describe(slot));
            }
        }

        var lacking = string.Join(", ", missing.Distinct());
        if (missing.Count > 0)
            throw new EvalException($"{what}: {name} does not implement {lacking}", default)
            {
                Explain = _ => new Diagnostic("Missing member")
                {
                    Primary = new Label(default, $"{name} is missing {lacking}"),
                    Hint = "Write a method for each, as in (method Name [this] Type body)."
                }
            };
        return inherited;
    }

    // Fills a slot with a method that calls one the base class has.
    private static void DefineInherited(TypeBuilder builder, Slot slot, MethodInfo has)
    {
        var method = builder.DefineMethod($"{NameOf(slot.Owner)}.{slot.Name}",
            MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.NewSlot | MethodAttributes.Final
            | MethodAttributes.HideBySig, slot.Returns, slot.Parameters);
        var il = method.GetILGenerator();
        for (var i = 0; i <= slot.Parameters.Length; i++) il.Emit(OpCodes.Ldarg, (short)i);
        il.Emit(OpCodes.Call, has);
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(method, slot.Target);
    }

    /// <summary>
    /// Makes a public class. <paramref name="describe"/> is given the class being made, which its members can
    /// mention, and <paramref name="bodies"/> says how its methods find their functions.
    /// </summary>
    public static (string Key, Type Type) DefineClass(AssemblyLoadContext context, string what, string? space, string name, Func<Type, TypeSpec> describe,
        Func<TypeBuilder, IMethodBodies> bodies, bool closed = false)
    {
        var assembly = new NewAssembly(context, space, name,
            TypeAttributes.Public | TypeAttributes.Class | (closed ? TypeAttributes.Abstract : 0));
        var builder = assembly.Builder;
        var spec = describe(builder);
        var baseType = spec.Base ?? typeof(object);
        CheckExtends(what, baseType, space ?? ClassNamespace);
        builder.SetParent(baseType);
        if (closed) builder.SetCustomAttribute(ClosedMarker());
        foreach (var attribute in spec.Attributes) builder.SetCustomAttribute(attribute);
        foreach (var implemented in spec.Interfaces.SelectMany(WithInherited).Distinct())
            builder.AddInterfaceImplementation(implemented);

        var functions = bodies(builder);
        var fields = DefineMembers(what, name, builder, spec, baseType, functions);
        foreach (var field in spec.Fields)
            builder.DefineField(field.Name, field.Type, FieldAttributes.Public | (field.IsStatic ? FieldAttributes.Static : 0));

        DefineBaseCalls(builder, baseType);
        DefineConstructors(what, builder, spec, baseType, functions, fields);
        foreach (var method in spec.Statics) DefineStaticMethod(builder, method, functions);

        var type = assembly.Load();
        RememberClosed(type, baseType, space ?? ClassNamespace, closed);
        return (assembly.Publish(type), type);
    }

    /// <summary>
    /// Defines the methods, properties and events that a type's members describe, in the type being made, and gives the
    /// fields that those properties are stored in.
    /// </summary>
    private static Dictionary<PropertySpec, FieldBuilder> DefineMembers(string what, string name, TypeBuilder builder,
        TypeSpec spec, Type baseType, IMethodBodies functions)
    {
        var slots = AllSlots(baseType, spec.Interfaces);
        var (planned, inherited) = Plan(what, name, spec, baseType, slots);
        foreach (var (slot, has) in inherited) DefineInherited(builder, slot, has);

        var owners = spec.Properties.Concat(spec.Events)
            .SelectMany(p => p.Accessors.Select(a => (a, p)))
            .ToDictionary(p => p.a, p => p.p, (IEqualityComparer<MemberSpec>)ReferenceEqualityComparer.Instance);
        var fields = new Dictionary<PropertySpec, FieldBuilder>(ReferenceEqualityComparer.Instance);
        var methods = new Dictionary<MemberSpec, MethodBuilder>(ReferenceEqualityComparer.Instance);
        var made = new HashSet<string>();
        var types = new Dictionary<PropertySpec, Type>(ReferenceEqualityComparer.Instance);

        // A property or event written without a type has the one its accessors turned out to have.
        foreach (var method in planned.Where(p => !p.IsBridge))
        {
            if (!owners.TryGetValue(method.Member, out var property)) continue;
            var found = property.Type
                ?? (method.Member.Name.StartsWith("get_", StringComparison.Ordinal)
                    ? method.Returns
                    : method.Parameters[^1]);
            types.TryAdd(property, found);
        }

        foreach (var method in planned)
        {
            var property = owners.GetValueOrDefault(method.Member);
            var explicitly = !made.Add(SignatureKey(method.Member.Name, 0, method.Parameters));
            var defined = DefineClassMethod(builder, method, explicitly);
            if (method.Member.Function >= 0)
                EmitBody(defined.Method, method, defined.Parameters, defined.Returns, functions);
            else
                EmitStored(builder, defined.Method, method, defined.Returns, property!, types[property!], fields);
            if (!method.IsBridge && !explicitly) methods[method.Member] = defined.Method;
        }

        // Records with the same contents are equal, so the typed copies are what the metadata is made from.
        var typed = new TypeSpec();
        typed.Attributes.AddRange(spec.Attributes);
        typed.Properties.AddRange(spec.Properties.Select(p => p with { Type = types.GetValueOrDefault(p) ?? p.Type }));
        typed.Events.AddRange(spec.Events.Select(p => p with { Type = types.GetValueOrDefault(p) ?? p.Type }));
        DefineMetadata(builder, typed, methods,
            member => planned.First(p => ReferenceEquals(p.Member, member) && !p.IsBridge).Parameters);

        return fields;
    }

    private static (MethodBuilder Method, Type[] Parameters, Type Returns) DefineClassMethod(
        TypeBuilder builder, Planned planned, bool explicitly)
    {
        var member = planned.Member;
        var first = planned.Slots.FirstOrDefault();
        var overridden = planned.Slots.FirstOrDefault(s => !s.FromInterface);

        var attributes = MethodAttributes.HideBySig;
        var name = member.Name;
        if (explicitly)
        {
            name = $"{NameOf(first!.Owner)}.{name}";
            attributes |= MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.NewSlot
                | MethodAttributes.Final;
        }
        else if (overridden is not null)
        {
            attributes |= MethodAttributes.Virtual
                | (overridden.Declared.IsPublic ? MethodAttributes.Public : MethodAttributes.Family);
        }
        else
        {
            attributes |= MethodAttributes.Public;
            if (first is not null) attributes |= MethodAttributes.Virtual | MethodAttributes.NewSlot;
        }

        if (member.IsAccessor) attributes |= MethodAttributes.SpecialName;
        var method = builder.DefineMethod(name, attributes);

        var declared = first?.Declared;
        Type[] generics = [];
        if (declared is { IsGenericMethod: true })
        {
            var written = declared.GetGenericArguments();
            var defined = method.DefineGenericParameters(written.Select(t => t.Name).ToArray());
            generics = defined;
            var arguments = first!.Owner.IsGenericType ? first.Owner.GetGenericArguments() : [];
            for (var i = 0; i < written.Length; i++)
            {
                defined[i].SetGenericParameterAttributes(written[i].GenericParameterAttributes);
                var constraints = written[i].GetGenericParameterConstraints()
                    .Select(c => Substitute(c, arguments, generics)).ToList();
                if (constraints.FirstOrDefault(c => !c.IsInterface && !c.IsGenericParameter) is { } parent)
                    defined[i].SetBaseTypeConstraint(parent);
                defined[i].SetInterfaceConstraints(constraints.Where(c => c.IsInterface || c.IsGenericParameter)
                    .ToArray());
            }
        }

        var parameters = planned.Parameters.Select(t => Substitute(t, [], generics)).ToArray();
        var returns = Substitute(planned.Returns, [], generics);
        var infos = declared?.GetParameters();
        method.SetSignature(returns,
            declared?.ReturnParameter.GetRequiredCustomModifiers(),
            declared?.ReturnParameter.GetOptionalCustomModifiers(),
            parameters,
            infos?.Select(p => p.GetRequiredCustomModifiers()).ToArray(),
            infos?.Select(p => p.GetOptionalCustomModifiers()).ToArray());

        foreach (var attribute in member.Attributes) method.SetCustomAttribute(attribute);
        var inputs = 0;
        for (var i = 0; i < parameters.Length; i++)
        {
            var isOut = infos?[i] is { IsOut: true, IsIn: false };
            var written = isOut ? null : member.Parameters[inputs++];
            var flags = infos is null ? ParameterAttributes.None
                : infos[i].Attributes & (ParameterAttributes.In | ParameterAttributes.Out);
            var parameter = method.DefineParameter(i + 1, flags, written?.Name ?? infos![i].Name);
            foreach (var attribute in written?.Attributes ?? []) parameter.SetCustomAttribute(attribute);
        }

        if (planned.Slots.Count > 0)
            foreach (var slot in planned.Slots.Where(s => s.FromInterface || explicitly))
                builder.DefineMethodOverride(method, slot.Target);

        return (method, parameters, returns);
    }

    private static void EmitBody(MethodBuilder method, Planned planned, Type[] parameters, Type returns,
        IMethodBodies bodies)
    {
        var infos = planned.Slots.FirstOrDefault()?.Declared.GetParameters();
        var outOnly = parameters.Select((_, i) => infos?[i] is { IsOut: true, IsIn: false }).ToArray();
        var written = Enumerable.Range(0, parameters.Length)
            .Where(i => parameters[i].IsByRef && infos?[i] is not { IsIn: true, IsOut: false }).ToArray();

        var il = method.GetILGenerator();
        var member = planned.Member;
        var calling = Calling(member.Name, returns, member.At, entry => entry with
        {
            Outputs = Enumerable.Range(0, parameters.Length).Where(i => outOnly[i]).ToArray(),
            Written = written
        });
        EmitCall(il, () => bodies.Load(il, member.Function, calling), isStatic: false, parameters, outOnly, returns,
            method.DeclaringType);
    }

    // An accessor with no function of its own reads or writes a field.
    private static void EmitStored(TypeBuilder builder, MethodBuilder method, Planned planned, Type returns,
        PropertySpec property, Type type, Dictionary<PropertySpec, FieldBuilder> fields)
    {
        var name = planned.Member.Name;
        var isEvent = name.StartsWith("add_", StringComparison.Ordinal)
            || name.StartsWith("remove_", StringComparison.Ordinal);
        if (!fields.TryGetValue(property, out var field))
            fields[property] = field = builder.DefineField(
                isEvent ? $"_event_{property.Name}" : $"_{property.Name}", type, FieldAttributes.Private);

        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        if (isEvent)
        {
            il.Emit(OpCodes.Ldflda, field);
            il.Emit(OpCodes.Ldarg_1);
            var helper = typeof(DefinedMethods).GetMethod(name.StartsWith("add_", StringComparison.Ordinal)
                ? nameof(DefinedMethods.AddHandler)
                : nameof(DefinedMethods.RemoveHandler))!;
            il.Emit(OpCodes.Call, helper.MakeGenericMethod(type));
        }
        else if (name.StartsWith("get_", StringComparison.Ordinal))
        {
            il.Emit(OpCodes.Ldfld, field);
            if (type.IsValueType && !returns.IsValueType) il.Emit(OpCodes.Box, type);
        }
        else
        {
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, field);
        }

        il.Emit(OpCodes.Ret);
    }

    // What (base .Method this argument...) calls: private methods that call the base class's own.
    private const string BasePrefix = "__base_";

    private static bool IsUnboxable(Type type) => type.IsPointer || !ContainsBuilder(type) && type.IsByRefLike;

    private static void DefineBaseCalls(TypeBuilder builder, Type baseType)
    {
        static bool Wanted(MethodInfo m) => !m.IsAbstract && !m.IsGenericMethodDefinition && m.Name != "Finalize"
            && (m.IsFamily || m.IsFamilyOrAssembly || m is { IsPublic: true, IsVirtual: true });

        foreach (var slot in SlotsOf(baseType, AnyInstance, Wanted))
        {
            if (slot.Parameters.Append(slot.Returns).Any(IsUnboxable) || slot.Returns.IsByRef) continue;
            var forwarder = builder.DefineMethod(BasePrefix + slot.Name,
                MethodAttributes.Private | MethodAttributes.HideBySig, slot.Returns, slot.Parameters);
            var il = forwarder.GetILGenerator();
            for (var i = 0; i <= slot.Parameters.Length; i++) il.Emit(OpCodes.Ldarg, (short)i);
            il.Emit(OpCodes.Call, slot.Target);
            il.Emit(OpCodes.Ret);
        }
    }

    // ---- constructors

    private static (ConstructorInfo Constructor, Type[] Parameters)[] BaseConstructors(Type type)
    {
        var open = type.IsGenericType && ContainsBuilder(type) ? type.GetGenericTypeDefinition() : null;
        var arguments = open is null ? [] : type.GetGenericArguments();
        return (open ?? type).GetConstructors(AnyInstance)
            .Where(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly)
            .Select(c => (open is null ? c : TypeBuilder.GetConstructor(type, c),
                c.GetParameters().Select(p => Substitute(p.ParameterType, arguments, [])).ToArray()))
            .ToArray();
    }

    private static void DefineConstructors(string what, TypeBuilder builder, TypeSpec spec, Type baseType, IMethodBodies bodies,
        Dictionary<PropertySpec, FieldBuilder> fields)
    {
        var bases = BaseConstructors(baseType);
        if (bases.Length == 0)
            throw new EvalException($"{what}: {NameOf(baseType)} has no constructor that a class can call", default);

        var before = bodies as IFieldBodies;
        if (spec.Constructors.Count > 0)
        {
            foreach (var constructor in spec.Constructors) DefineWritten(what, builder, constructor, bases, baseType, bodies);
            return;
        }

        // The base class's constructors, and one that takes every stored property in turn.
        var signatures = new HashSet<string>();
        foreach (var (constructor, parameters) in bases)
        {
            var types = parameters;
            if (types.Any(t => t.IsByRef || IsUnboxable(t))) continue;
            signatures.Add(SignatureKey("", 0, types));
            var il = StartConstructor(builder, types, before, out var first);
            il.Emit(OpCodes.Ldarg_0);
            for (var i = 0; i < types.Length; i++) il.Emit(OpCodes.Ldarg, (short)(first + i));
            il.Emit(OpCodes.Call, constructor);
            il.Emit(OpCodes.Ret);
        }

        var stored = spec.Properties.Where(p => p.Clause is null && fields.ContainsKey(p)).ToList();
        if (stored.Count == 0 || before is not null) return;
        var plain = bases.FirstOrDefault(b => b.Parameters.Length == 0).Constructor;
        var every = stored.Select(p => p.Type!).ToArray();
        if (plain is null || signatures.Contains(SignatureKey("", 0, every))) return;

        var full = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, every)
            .GetILGenerator();
        full.Emit(OpCodes.Ldarg_0);
        full.Emit(OpCodes.Call, plain);
        for (var i = 0; i < stored.Count; i++)
        {
            full.Emit(OpCodes.Ldarg_0);
            full.Emit(OpCodes.Ldarg, (short)(i + 1));
            full.Emit(OpCodes.Stfld, fields[stored[i]]);
        }

        full.Emit(OpCodes.Ret);
    }

    // A constructor of an unnamed class takes its functions first, and keeps them before the base class can call one.
    private static ILGenerator StartConstructor(TypeBuilder builder, Type[] types, IFieldBodies? functions,
        out int first)
    {
        var all = functions is null ? types : [typeof(object[]), ..types];
        var il = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, all)
            .GetILGenerator();
        first = 1;
        if (functions is null) return il;

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, functions.Field);
        first = 2;
        return il;
    }

    private static bool Takes(Type parameter, Type given) => TypeKey(parameter) == TypeKey(given)
        || !ContainsBuilder(parameter) && !ContainsBuilder(given) && parameter.IsAssignableFrom(given);

    private static void DefineWritten(string what, TypeBuilder builder, ConstructorSpec spec,
        (ConstructorInfo Constructor, Type[] Parameters)[] bases, Type baseType, IMethodBodies bodies)
    {
        var types = spec.Parameters.Select(p => p.Type!).ToArray();
        var chosen = bases.Where(b => b.Parameters.Length == spec.BaseArguments.Count).ToList();
        if (chosen.Count > 1)
        {
            // An argument that is one of the parameters, or written out, says what it can be.
            var written = spec.BaseArguments.Select(argument => argument is Symbol symbol
                ? (Type: spec.Parameters.FirstOrDefault(p => p.Name == symbol.Name)?.Type, Value: null)
                : (Type: (Type?)null, Value: argument is List or Symbol ? null : argument)).ToArray();
            chosen = chosen.Where(b => written.Select((a, i) => (a, i)).All(x =>
                (x.a.Type is null || Takes(b.Parameters[x.i], x.a.Type))
                && (x.a.Value is null || !ContainsBuilder(b.Parameters[x.i])
                    && TryConvert(x.a.Value, b.Parameters[x.i], out _)))).ToList();

            // Of those, one that takes exactly what is given, or less general things than the others.
            var best = chosen.Where(b => chosen.All(other => b.Parameters.Select((p, i) =>
                TypeKey(p) == TypeKey(written[i].Type ?? p) && Takes(other.Parameters[i], p)).All(x => x))).ToList();
            if (best.Count == 1) chosen = best;
        }

        if (chosen.Count != 1)
            throw new EvalException(
                chosen.Count == 0
                    ? $"{what}: {NameOf(baseType)} has no constructor that takes these"
                    : $"{what}: several constructors of {NameOf(baseType)} could be meant", spec.At);

        var (constructor, parameters) = chosen[0];
        var defined = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, types);
        foreach (var attribute in spec.Attributes) defined.SetCustomAttribute(attribute);
        DefineParameters(defined.DefineParameter, spec.Parameters);
        var il = defined.GetILGenerator();

        var array = il.DeclareLocal(typeof(object[]));
        {
            il.Emit(OpCodes.Ldc_I4, types.Length);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, array);
            for (var i = 0; i < types.Length; i++)
            {
                il.Emit(OpCodes.Ldloc, array);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg, (short)(i + 1));
                il.Emit(OpCodes.Box, types[i]);
                il.Emit(OpCodes.Stelem_Ref);
            }
        }

        var given = il.DeclareLocal(typeof(object[]));
        if (spec.BaseFunction >= 0)
        {
            bodies.Load(il, spec.BaseFunction, Calling(null, typeof(void), spec.At));
            il.Emit(OpCodes.Ldloc, array);
            EmitTypes(il, parameters);
            il.Emit(OpCodes.Call, typeof(DefinedMethods).GetMethod(nameof(DefinedMethods.BaseArguments))!);
            il.Emit(OpCodes.Stloc, given);
        }

        il.Emit(OpCodes.Ldarg_0);
        for (var i = 0; i < parameters.Length; i++)
        {
            il.Emit(OpCodes.Ldloc, given);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Unbox_Any, parameters[i]);
        }

        il.Emit(OpCodes.Call, constructor);
        if (spec.Function >= 0)
        {
            bodies.Load(il, spec.Function, Calling(null, typeof(void), spec.At));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, array);
            il.Emit(OpCodes.Ldtoken, typeof(void));
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, InvokeDefined);
            il.Emit(OpCodes.Pop);
        }

        il.Emit(OpCodes.Ret);
    }
}
