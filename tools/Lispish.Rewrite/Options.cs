namespace Lispish.Rewrite;

internal sealed record Options(IReadOnlySet<Category> Categories)
{
    public static Options All { get; } = new(Enum.GetValues<Category>().ToHashSet());

    public bool Has(Category category) => category == Category.Indent || Categories.Contains(category);
}
