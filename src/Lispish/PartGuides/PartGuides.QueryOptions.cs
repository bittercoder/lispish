namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the options of queries and of the forms that ask what there is.
    private static IEnumerable<(string Form, PartGuide Part)> QueryOptions() =>
    [
        ("names", new("[:kind...]",
            "Kinds to list, any of :function :macro :special-form :generic :protocol :record-type :built-in-type :type-alias :value.")),
        ("names", new("[option...]",
            "More kinds, or :accepting type, :returning type, :meta key, :match \"text\", :skip n and :limit n, in any order.")),
        ("namespaces", new("[option...]",
            "Any of :match \"text\" for names that contain it, :skip n and :limit n, as in :limit 10.")),
        ("types", new("[option...]",
            "Kinds such as :record or :class, :implementing type, :with :field, :match \"text\", :skip n and :limit n.")),
        ("reflect", new("[option...]",
            "Any of :match \"text\" for names that contain it, :skip n and :limit n, as in :limit 10.")),
        ("columns", new("& names-and-values",
            "Each column's name and then its values, as in :name [\"ann\" \"bob\"] :n [1 22].")),
        ("select", new("& names",
            "The columns to keep, in order, as keywords or strings, such as :name :units.")),
        ("drop", new("& names",
            "The columns to leave out, as keywords or strings, such as :units \"Unit Price\".")),
        ("distinct", new("& names",
            "The columns that make a row a repeat, as in :region :day; with none, every column.")),
        ("drop-missing", new("& names",
            "The columns that must have a value, as in :units; with none, every column.")),
        ("rename", new("& names",
            "Old and new names in pairs, as in :qty :units :px :price.")),
        ("fill-missing", new("& names-and-values",
            "A column and the value for its gaps, in pairs, as in :units 0 :region \"none\".")),
        ("with", new("& names-and-expressions",
            "A column's name and its expression, in pairs, as in :total (* :units :price).")),
        ("agg", new("& names-and-summaries",
            "A column's name and its summary, in pairs, as in :n (count) :total (sum :units).")),
    ];
}
