using static Lispish.Tests.Interop;

namespace Lispish.Tests;

// A function cannot be given or return a ref struct, so a member with a body of Lispish cannot have one. It was
// accepted, and the call failed with "Common Language Runtime detected an invalid program".
public class DefClassRefStructTests
{
    private const string Span = "System.Span<System.Byte> is a ref struct or pointer, which a member cannot take or return";

    [Theory]
    [InlineData("(defclass A (method M (this (s System.Span<byte>)) int 1))", "defclass")]
    [InlineData("(defclass A (method M (this) System.Span<byte> nil))", "defclass")]
    [InlineData("(defclass A (static M ((s System.Span<byte>)) int 1))", "defclass")]
    [InlineData("(defclass A (constructor (this (s System.Span<byte>)) nil))", "defclass")]
    [InlineData("(defclass A (property P System.Span<byte> (get (this) nil)))", "defclass")]
    [InlineData("(definterface I (M (this (s System.Span<byte>)) int 1))", "definterface")]
    public void AMemberWithABodyCannotHaveARefStruct(string source, string form) =>
        Fails($"{form}: {Span}", source);

    [Fact]
    public void AnInterfaceCanDeclareOne() =>
        Assert.Equal("I", Eval("(definterface I (M (this (s System.Span<byte>)) void))"));
}
