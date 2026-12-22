namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>Where a display that a program makes while it runs (see <c>display!</c>) goes, which a host sets to draw it. May be called from any thread.</summary>
    public Action<Display>? DisplaySink { get; set; }
}
