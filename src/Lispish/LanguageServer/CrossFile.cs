using System.Collections.ObjectModel;

namespace Lispish.LanguageServer;

/// <summary>A name that a file defines and exports, which other files can write.</summary>
internal sealed record Origin(FileInfo File, string Name);

/// <summary>One writing of an <see cref="Origin"/>, in some file. A renamed import's own name is shown but not edited.</summary>
internal sealed record Site(FileInfo File, TextRange Range, bool IsDeclaration, bool Editable);

/// <summary>Follows names between files by the module system: exports, :refer, :rename and :as.</summary>
internal sealed class CrossFile(Workspace workspace)
{
    /// <summary>Where a name written in a file comes from, or null if the file does not define it or import it.</summary>
    public Origin? OriginOf(FileInfo file, string name, int? at = null) =>
        Direct(file, name, at, null) is { } found ? Follow(found, 0) : null;

    /// <summary>The type aliases that a file has from what it requires, by the name it writes, with what each stands for.</summary>
    public IReadOnlyDictionary<string, string> ImportedAliases(FileInfo file)
    {
        // Every name that might be one: what the files reached from this one define, as any of them may be exported
        // again or loaded on the way here, under the names that each require can give them.
        var reached = new HashSet<FileInfo> { file };
        var pending = new Queue<FileInfo>([file]);
        var names = new HashSet<string>();
        var prefixes = new HashSet<string>();
        var aliased = false;
        while (pending.TryDequeue(out var next))
        {
            foreach (var require in next.Requires)
            {
                if (next == file && require.Alias is { } prefix) prefixes.Add(prefix);
                names.UnionWith(require.Refer.Select(r => r.Local));
                var target = workspace.Resolve(next, require);
                if (target is null) continue;
                if (next == file && QualifierOf(file, require, target) is { } module) prefixes.Add(module);
                if (reached.Add(target)) pending.Enqueue(target);
            }

            foreach (var definition in next.Definitions)
                if (definition.Aliased is not null)
                {
                    names.Add(definition.Name);
                    aliased = true;
                }
        }

        // Most programs have none, and every name need not then be followed to where it comes from.
        if (!aliased) return ReadOnlyDictionary<string, string>.Empty;

        var found = new Dictionary<string, string>();
        foreach (var name in names.Concat(prefixes.SelectMany(p => names.Select(n => $"{p}/{n}"))))
            if (OriginOf(file, name) is { } origin && origin.File != file
                && origin.File.Named(origin.Name).FirstOrDefault(d => d.Aliased is not null) is { } definition)
                found[name] = definition.Aliased!;
        return found;
    }

    /// <summary>
    /// The module's own name, where a require gives the file module/Type for it: not for a load, nor where an alias of the
    /// file is spelt the same, which wins.
    /// </summary>
    public static string? QualifierOf(FileInfo file, RequireInfo require, FileInfo target) =>
        !require.IsLoad && target.ModuleName is { } module && file.Requires.All(r => r.Alias != module) ? module : null;

    // What a module's own name does not give. A record's constructor is spelt as its type, so it is not one of these.
    private static bool IsValue(Origin origin) =>
        origin.File.Named(origin.Name).Any(d => d.SymbolKind is Definitions.Function or Definitions.Variable);

    // Whether module/name works as a value or a call. Only types and the tests of records and unions are written so.
    public bool IsWrittenByModuleName(FileInfo module, string name, bool called)
    {
        var origin = Follow(new Origin(module, name), 0);
        var definitions = origin.File.Named(origin.Name).ToList();
        if (definitions.Count == 0) return name.EndsWith('?');
        // A constructor is spelt as its type, and a call is of the constructor.
        return !IsValue(origin) && !(called && definitions.Any(d => d.SymbolKind == Definitions.Struct));
    }

    /// <summary>
    /// Whether a definition makes a type whose name holds no value. A record's name is its constructor, and a deftype's is
    /// the type itself.
    /// </summary>
    public static bool IsTypeOnly(Definition definition) =>
        definition.Form is "defenum" or "definterface" or "defexception" or "defclass"
        || definition is { Form: "defunion", SymbolKind: Definitions.Interface };

    // Whether every definition of what a module exports by a name passes a test.
    public bool IsExportOf(FileInfo module, string name, Func<Definition, bool> test)
    {
        var origin = Follow(new Origin(module, name), 0);
        var definitions = origin.File.Named(origin.Name).ToList();
        return definitions.Count > 0 && definitions.All(test);
    }

    /// <summary>The method of a protocol that a file writes, or null if the protocol has no method by the name.</summary>
    public Origin? ProtocolMethod(FileInfo file, string protocol, string method) =>
        OriginOf(file, protocol) is { } declared
        && ProtocolText.All(declared.File.Text, Syntax.Of(declared.File.Text)).GetValueOrDefault(method)?.Protocol == declared.Name
            ? new Origin(declared.File, method)
            : null;

    // A module may export a name that it imported, so the file that exports a name is not always the one that defines it.
    private Origin Follow(Origin origin, int depth)
    {
        if (depth > 16 || Defines(origin.File, origin.Name)) return origin;
        return Direct(origin.File, origin.Name, null, null) is { } next && next != origin ? Follow(next, depth + 1) : origin;
    }

    private static bool Defines(FileInfo file, string name) => file.Named(name).Any(d => d.SymbolKind != 6);

    private Origin? Direct(FileInfo file, string name, int? at, HashSet<FileInfo>? visited)
    {
        var slash = name.IndexOf('/');
        if (slash > 0 && name.Length > 1)
        {
            var (alias, member) = (name[..slash], name[(slash + 1)..]);
            foreach (var require in file.Requires)
                if (workspace.Resolve(file, require) is { } target && target.Exports.Contains(member)
                    && (require.Alias == alias
                        || QualifierOf(file, require, target) == alias && !IsValue(Follow(new Origin(target, member), 0))))
                    return new Origin(target, member);
            return null;
        }

        if (Defines(file, name)) return new Origin(file, name);
        // Every call of a name from elsewhere comes here, so a require that does not refer the name allocates nothing.
        foreach (var require in file.Requires)
            for (var i = 0; i < require.Refer.Count; i++)
                if (require.Refer[i] is var referred
                    && (referred.Local == name || referred.Name == name && (at is null || InRequire(file, at.Value)))
                    && workspace.Resolve(file, require) is { } target && target.Exports.Contains(referred.Name))
                    return new Origin(target, referred.Name);
        foreach (var require in file.Requires)
        {
            if (!MakesGlobal(require) || workspace.Resolve(file, require) is not { ModuleName: null } target) continue;
            if (target.Exports.Contains(name)) return new Origin(target, name);
            // Whatever such a file loads or requires so is global as well. Each file is asked once, as they may require
            // one another.
            if ((visited ??= [file]).Add(target) && Direct(target, name, null, visited) is { } deeper) return deeper;
        }

        return null;
    }

    // A load, or a require with neither an alias nor a :refer list. Either makes global what a file that is not a module
    // defines. A module's names stay its own.
    private static bool MakesGlobal(RequireInfo require) =>
        require.IsLoad || require.Alias is null && require.Refer.Count == 0;

    /// <summary>
    /// For a name that a file imports under a :rename, the file's own name for it: it is renamed and looked up where it is
    /// written in that file, apart from the original, and only goes further if the file exports it again.
    /// </summary>
    public Origin? LocalNameOf(FileInfo file, string name) =>
        !name.Contains('/') && file.Requires.Any(r => r.Refer.Any(x => x.Local == name && x.Name != name))
        && !Defines(file, name)
            ? new Origin(file, name)
            : null;

    // Whether an offset is inside a require form, where an imported name is written under its original name.
    private static bool InRequire(FileInfo file, int offset) =>
        InRequire(file.Text, Syntax.Of(file.Text).Top, offset);

    private static bool InRequire(string text, List<Node> nodes, int offset) =>
        nodes.Any(n => n.IsContainer && n.Start <= offset && offset <= n.End
            && (text.AsSpan(n.Start).StartsWith("(require") || InRequire(text, n.Children, offset)));

    /// <summary>Every writing of an origin: in its own file and in each file that imports it, also through modules that re-export it. Files that do not parse are left out.</summary>
    public List<Site> Sites(Origin origin)
    {
        var sites = new List<Site>();
        var seen = new HashSet<(string, TextRange)>();
        var visited = new HashSet<(string, string)>();
        var passed = new HashSet<(string, string)>();

        void Add(FileInfo file, TextRange range, bool declaration, bool editable)
        {
            if (seen.Add((file.Uri, range))) sites.Add(new Site(file, range, declaration, editable));
        }

        var isValue = IsValue(origin);

        // Past a :rename on the way, the name is the importer's own and is not changed by renaming the original.
        void Visit(FileInfo exporter, string name, bool editable)
        {
            if (!visited.Add((exporter.Uri, name))) return;
            if (exporter.ModuleName is null) VisitLoaded(exporter, name, editable);
            foreach (var (file, require) in workspace.Importers(exporter))
            {
                if (require.IsLoad && exporter.ModuleName is not null) continue;
                if (SymbolResolver.TryCreate(file.Text, workspace.Forms(), ImportedAliases(file).Keys) is not { } resolver) continue;
                foreach (var referred in require.Refer.Where(r => r.Name == name))
                {
                    // Under a :rename the original name is only written in the require; elsewhere the name means something else.
                    foreach (var o in resolver.Globals(name).Where(o => referred.Local == name || InRequire(file, o.Range.Start)))
                        Add(file, o.Range, false, editable);
                    if (referred.Local != name)
                        foreach (var o in resolver.Globals(referred.Local)) Add(file, o.Range, false, false);
                    // What the file exports under its local name is that name for whoever imports it.
                    if (file.ExportList.Contains(referred.Local)) Visit(file, referred.Local, editable && referred.Local == name);
                }

                var global = MakesGlobal(require) && exporter.ModuleName is null && !Defines(file, name);
                if (global)
                    foreach (var o in resolver.Globals(name)) Add(file, o.Range, false, editable);

                // A method in an extend is the protocol's, whether or not its name is in scope.
                foreach (var o in resolver.Globals(name))
                    if (resolver.ExtendedProtocol(o.Range.Start) is { } protocol
                        && ProtocolMethod(file, protocol, name)?.File == origin.File)
                        Add(file, o.Range, false, editable);

                // A global name is also there for whatever loads or requires the file that made it so.
                if (global) Visit(file, name, editable);

                var qualifier = isValue ? null : QualifierOf(file, require, exporter);
                foreach (var prefix in new[] { require.Alias, qualifier })
                    if (prefix is not null)
                        foreach (var o in resolver.Globals($"{prefix}/{name}"))
                            Add(file, new TextRange(o.Range.Start + prefix.Length + 1, o.Range.End), false, editable);
            }
        }

        // A file that is loaded shares the names of the file that loads it.
        void VisitLoaded(FileInfo loader, string name, bool editable)
        {
            foreach (var require in loader.Requires.Where(r => r.IsLoad))
            {
                if (workspace.Resolve(loader, require) is not { ModuleName: null } loaded
                    || visited.Contains((loaded.Uri, name)) || Defines(loaded, name)
                    // What it refers by the name is another.
                    || loaded.Requires.Any(r => r.Refer.Any(referred => referred.Local == name)))
                    continue;
                if (!loaded.Text.Contains(name))
                {
                    // What it loads in turn may still write the name.
                    if (passed.Add((loaded.Uri, name))) VisitLoaded(loaded, name, editable);
                    continue;
                }

                if (SymbolResolver.TryCreate(loaded.Text, workspace.Forms(), ImportedAliases(loaded).Keys) is not { } resolver)
                    continue;
                foreach (var o in resolver.Globals(name)) Add(loaded, o.Range, false, editable);
                Visit(loaded, name, editable);
            }
        }

        if (SymbolResolver.TryCreate(origin.File.Text, workspace.Forms()) is { } own)
            foreach (var o in own.Globals(origin.Name)) Add(origin.File, o.Range, o.IsDeclaration, true);
        Visit(origin.File, origin.Name, true);
        return sites;
    }

    /// <summary>
    /// A loaded file among those edited that takes the name from whoever loads it, and a program that gives it another
    /// definition by the name, which renaming the origin would leave behind.
    /// </summary>
    public (FileInfo Shared, FileInfo Other)? SharedWithAnother(Origin origin, IEnumerable<FileInfo> edited)
    {
        foreach (var shared in edited)
        {
            if (shared == origin.File || OriginOf(shared, origin.Name) is not null) continue;
            var seen = new HashSet<FileInfo> { shared };
            var pending = new Queue<FileInfo>([shared]);
            while (pending.TryDequeue(out var next))
                foreach (var loader in workspace.Loaders(next).Where(seen.Add))
                {
                    if (OriginOf(loader, origin.Name) is { } other && other.File != origin.File) return (shared, loader);
                    pending.Enqueue(loader);
                }
        }

        return null;
    }

    /// <summary>
    /// The names that a file has from files that are not modules, by <c>load</c> or a plain require, however far these go,
    /// or null if one cannot be followed.
    /// </summary>
    public HashSet<string>? LoadedNames(FileInfo file)
    {
        var names = new HashSet<string>();
        return Gather(file, names, [file.Uri]) ? names : null;
    }

    private bool Gather(FileInfo file, HashSet<string> names, HashSet<string> visited)
    {
        if (file.UnfollowedLoad) return false;
        foreach (var require in file.Requires.Where(MakesGlobal))
        {
            if (workspace.Resolve(file, require) is not { } target) return false;
            if (target.ModuleName is not null || !visited.Add(target.Uri)) continue;
            names.UnionWith(target.Exports);
            if (!Gather(target, names, visited)) return false;
        }

        return true;
    }
}
