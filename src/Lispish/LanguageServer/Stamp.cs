namespace Lispish.LanguageServer;

// When each file and folder that an answer was read from had last been written. One that is not there has a time too,
// so it is seen to appear.
internal sealed class Stamp
{
    private readonly Dictionary<string, DateTime> _written = [];

    // Added before it is read, so that a change during the read is seen next time.
    public string Add(string path)
    {
        _written.TryAdd(path, File.GetLastWriteTimeUtc(path));
        return path;
    }

    public bool IsFresh => _written.All(x => File.GetLastWriteTimeUtc(x.Key) == x.Value);
}
