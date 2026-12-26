namespace Lispish.Extension.Tests;

public class FormBaseTests
{
    [Fact]
    public void A_native_form_is_a_form_as_the_built_in_ones_are()
    {
        Form form = ForRange.Form;

        Assert.Equal("for-range", form.Name);
    }
}
