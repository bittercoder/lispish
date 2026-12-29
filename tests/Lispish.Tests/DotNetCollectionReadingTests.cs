using System.Collections.ObjectModel;

namespace Lispish.Tests;

public class DotNetCollectionReadingTests
{
    private sealed class Own : Collection<int>;

    private sealed class OwnList : List<int>;

    [Fact]
    public void ACollectionOfDotNetsOwnIsReadWithoutRunningCode()
    {
        Assert.True(DotNetCollections.ReadRunsNoCode(new ReadOnlyCollection<int>(new List<int> { 1 })));
        Assert.True(DotNetCollections.ReadRunsNoCode(new int[1]));
    }

    [Fact]
    public void ACollectionThatMayRunCodeIsNot()
    {
        Assert.False(DotNetCollections.ReadRunsNoCode(new OwnList()));
        Assert.False(DotNetCollections.ReadRunsNoCode(new Own()));
        Assert.False(DotNetCollections.ReadRunsNoCode(new ReadOnlyCollection<int>(new Own())));
        Assert.False(DotNetCollections.ReadRunsNoCode(Enumerable.Range(0, 3).Select(n => n)));
    }
}
