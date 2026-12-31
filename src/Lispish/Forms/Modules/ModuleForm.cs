namespace Lispish;

/// <summary>
/// (module name (export name...)), which is read as a file is loaded, so one that is run is out of place: further down,
/// inside another form, typed, or evaluated from a string. What is said has to hold for each.
/// </summary>
internal sealed class ModuleForm() : KernelForm("module")
{
    protected override Evaluator.SpecialForm Describe() => new("(module name (:meta entry...) (export name...))", "The first form of a file that is a module, where (:meta ...) may be left out. What it exports is what it has defined by the end of the file.")
    {
        Parts = [FormPart.Data("name"), FormPart.Data("[export...]") with { IsBody = true }],
        Arity = new(1, int.MaxValue, "name")
    };

    public override Step Evaluate(EvalContext context, List form) => throw NotFirst(form);

    // A file's own module and needs are read as it is loaded, so one that is run is anywhere else: further down, inside
    // another form, typed, or evaluated from a string. What is said has to hold for each.
    private static EvalException NotFirst(List form) =>
        new("module must be the first form of a file", form.Position)
        {
            Details = new Diagnostic("Module out of place")
            {
                Primary = new Label(default, "this is not the first form of a file"),
                Text = "module must be the first form of a file.",
                Hint = "Write (module ...) as the first form of its file, outside any other form, and load the file with require."
            }
        };
}
