namespace Lispish.Site;

/// <summary>Something wrong with what the site is to be built from.</summary>
public sealed class SiteException(string message) : Exception(message);
