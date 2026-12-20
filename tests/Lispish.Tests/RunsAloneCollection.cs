namespace Lispish.Tests;

/// <summary>
/// Tests that wait, with a time limit, for processes to make progress. They run after the others and one at a time, as
/// a machine busy with the rest of the suite can keep them waiting until they time out.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class RunsAloneCollection
{
    public const string Name = "Runs alone";
}
