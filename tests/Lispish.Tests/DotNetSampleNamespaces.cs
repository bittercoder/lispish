// Types for DotNetNamespaceTests to find.

namespace Lispish.Tests.Sample
{
    public class Box<T> { public class Nested; }
    public delegate void Callback();
    public enum Colour { Red }
    public interface IShape;
    public struct Point;
    internal class Hidden;
}

namespace Lispish.Tests.Sample.Deep.Down
{
    public class Bottom;
}

namespace Lispish.Tests.Sample.Other
{
    public class Thing;
}
