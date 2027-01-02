using System.Reflection;
using Lispish;

namespace Lispish.Tests;

/// <summary>What the command line and the piped REPL say to what they cannot do.</summary>
public sealed class CommandLineTests
{
    private static readonly string Nowhere = Path.Combine(Path.GetTempPath(), "no-such-folder");

    private static Command Lispish(params string[] args) => CommandLine.Read(Tool.Lispish, args, Nowhere);
    private static Command Web(params string[] args) => CommandLine.Read(Tool.LispishWeb, args, Nowhere);

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_says_how_lispish_is_run(string option)
    {
        var said = Assert.IsType<Command.Say>(Lispish(option));
        Assert.Equal(0, said.Status);
        Assert.Contains("lispish [--errors=json|text] file.lsp [argument ...]", said.Text);
        Assert.Contains("lispish fmt", said.Text);
        Assert.Contains("lispish repl", said.Text);
        Assert.Contains("project.lsp", said.Text);
    }

    [Fact]
    public void Help_of_lispish_web_is_its_own()
    {
        var said = Assert.IsType<Command.Say>(Web("--help"));
        Assert.Contains("lispish-web file.lsp ...", said.Text);
        Assert.DoesNotContain("fmt", said.Text);
    }

    [Fact]
    public void Help_is_a_command_too()
    {
        Assert.Equal(Lispish("--help"), Lispish("help"));
        Assert.Equal(Web("--help"), Web("help"));
        Assert.Equal(Lispish("upgrade", "--help"), Lispish("help", "upgrade"));
    }

    [Theory]
    [InlineData("upgrade", "usage: lispish upgrade [--to version] [folder|project.lsp]")]
    [InlineData("check", "usage: lispish check [folder|project.lsp|file.lsp]")]
    [InlineData("fmt", "usage: lispish fmt [--width columns] [--check] [file or folder ...]")]
    [InlineData("lsp", "usage: lispish lsp ")]
    [InlineData("dap", "usage: lispish dap ")]
    public void A_command_says_what_it_takes(string command, string first)
    {
        foreach (var option in new[] { "--help", "-h" })
        {
            var said = Assert.IsType<Command.Say>(Lispish(command, option));
            Assert.Equal(0, said.Status);
            Assert.StartsWith(first, said.Text);
            Assert.DoesNotContain("lispish new", said.Text);
        }
    }

    [Fact]
    public void A_program_is_given_its_own_help_option() =>
        Assert.Equal(["--help"], Assert.IsType<Command.Run>(Lispish("app.lsp", "--help")).Arguments);

    [Fact]
    public void A_word_that_is_neither_a_command_nor_a_file_is_named()
    {
        Refused(Lispish("chek"), "lispish", "there is no chek command, and no file or folder of that name. Did you mean check?");
        Refused(Web("serve"), "lispish-web", "there is no serve command, and no file or folder of that name");
        Refused(Web("fmt", "."), "lispish-web", "fmt is a command of lispish: run lispish fmt");
        Refused(Lispish("help", "nothing"), "lispish", "there is no nothing command");
        // What is written as a file is one, there or not.
        Assert.IsType<Command.Run>(Lispish("missing.lsp"));
        Assert.IsType<Command.Run>(Lispish("./missing"));
    }

    [Fact]
    public void A_word_that_names_nothing_is_reported_as_json_when_that_is_asked_for()
    {
        var said = Assert.IsType<Command.Say>(Lispish("--errors=json", "chek"));

        Assert.Equal(2, said.Status);
        var error = System.Text.Json.JsonDocument.Parse(said.Text).RootElement;
        Assert.Contains("there is no chek command", error.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("upgrade")]
    [InlineData("new")]
    [InlineData("restore")]
    [InlineData("fmt")]
    public void Help_in_lispish_web_for_a_command_of_lispish_says_so(string command) =>
        Assert.Equal(Web(command), Web("help", command));

    // Every project is given one version, so what these tests were built as is what lispish was.
    private static string Built => typeof(CommandLineTests).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    [Fact]
    public void The_version_is_the_one_the_build_was_given()
    {
        Assert.Equal(new Command.Say($"lispish {Built}", 0), Lispish("--version"));
        Assert.Equal(new Command.Say($"lispish-web {Built}", 0), Web("--version"));
    }

    [Fact]
    public void A_program_can_read_the_version()
    {
        using var evaluator = new Evaluator();
        var version = evaluator.EvalAll("(lispish-version)");
        Assert.Equal(Built, Assert.IsType<StringValue>(version).Value);
    }

    // All of it: the reason, and then the usage that --help shows.
    private static void Refused(Command command, string tool, string reason)
    {
        var usage = Assert.IsType<Command.Say>(tool == "lispish" ? Lispish("--help") : Web("--help")).Text;
        Assert.StartsWith($"usage: {tool}", usage);
        Assert.Equal(new Command.Say($"{tool}: {reason}\n{usage}", 2), command);
    }

    [Theory]
    [InlineData("-e")]
    [InlineData("--eval")]
    public void An_unknown_option_is_named_with_the_usage(string option)
    {
        Refused(Lispish(option, "(+ 1 2)"), "lispish", $"there is no {option} option");
        Refused(Web(option), "lispish-web", $"there is no {option} option");
    }

    [Fact]
    public void Publish_takes_a_folder_to_write_to_and_a_project()
    {
        Assert.Equal(new Command.Pack(".", null), Lispish("pack"));
        Assert.Equal(new Command.Pack("lib", "out"), Lispish("pack", "-o", "out", "lib"));
        Refused(Lispish("pack", "-o"), "lispish", "-o takes a folder, as in -o out");
        Refused(Web("pack"), "lispish-web", "pack is a command of lispish, which is run where the .NET SDK is");
        Assert.Equal(new Command.Publish(".", null), Lispish("publish"));
        Assert.Equal(new Command.Publish("app", "out"), Lispish("publish", "-o", "out", "app"));
        Refused(Lispish("publish", "-o"), "lispish", "-o takes a folder, as in -o out");
        Refused(Lispish("publish", "--force"), "lispish", "publish has no --force option");
        Assert.Equal(new Command.Publish("app", "out"), Web("publish", "-o", "out", "app"));
    }

    [Fact]
    public void New_takes_a_kind_and_a_name()
    {
        Assert.Equal(new Command.New("web", "shop"), Lispish("new", "web", "shop"));
        Refused(Lispish("new"), "lispish", "new takes a kind of project and a name, as in lispish new console hello");
        Refused(Lispish("new", "web"), "lispish", "new takes a kind of project and a name, as in lispish new console hello");
        Refused(Lispish("new", "web", "shop", "--force"), "lispish", "new has no --force option");
        Refused(Web("new", "web", "shop"), "lispish-web", "new is a command of lispish, which is run where the .NET SDK is");
    }

    [Fact]
    public void Check_takes_a_path_or_is_of_the_current_folder()
    {
        Assert.Equal(new Command.Check("."), Lispish("check"));
        Assert.Equal(new Command.Check("app"), Web("check", "app"));
        Refused(Lispish("check", "a", "b"), "lispish", "check takes one folder or file");
        Refused(Lispish("check", "--fix"), "lispish", "check has no --fix option");
        Assert.Equal(new Command.Test("."), Lispish("test"));
        Assert.Equal(new Command.Upgrade(".", null), Lispish("upgrade"));
        Assert.Equal(new Command.Upgrade("app", "0.3"), Lispish("upgrade", "--to", "0.3", "app"));
        Refused(Lispish("upgrade", "--to"), "lispish", "--to takes a version, as in --to 0.2");
        Refused(Web("upgrade"), "lispish-web", "upgrade is a command of lispish, which is run where the .NET SDK is");
        Assert.Equal(new Command.Test("t.lsp"), Web("test", "t.lsp"));
    }

    [Fact]
    public void The_editor_servers_are_commands()
    {
        Assert.Equal(new Command.Lsp(), Lispish("lsp"));
        // Some clients say which transport they use, and this is the only one.
        Assert.Equal(new Command.Lsp(), Lispish("lsp", "--stdio"));
        Assert.Equal(new Command.Dap(), Lispish("dap"));
        Refused(Lispish("lsp", "app"), "lispish", "lsp takes no arguments");
        Refused(Lispish("dap", "main.lsp"), "lispish", "dap takes no arguments");
        Refused(Web("lsp"), "lispish-web", "lsp is a command of lispish: run lispish lsp");
        Refused(Web("help", "dap"), "lispish-web", "dap is a command of lispish: run lispish dap");
        // A path to a file called lsp or dap still runs the file.
        Assert.IsType<Command.Run>(Lispish("./lsp"));
        Assert.IsType<Command.Run>(Lispish("dap.lsp"));
    }

    [Fact]
    public void The_repl_takes_no_arguments()
    {
        Refused(Lispish("repl", "main.lsp"), "lispish", "repl takes no arguments");
        Refused(Web("repl", "main.lsp"), "lispish-web", "repl takes no arguments");
    }

    [Theory]
    [InlineData("--errors=xml", "main.lsp")]
    [InlineData("--errors=json")]
    [InlineData("--errors=json", "repl")]
    public void Errors_used_wrongly_shows_the_usage(params string[] args) =>
        Refused(Lispish(args), "lispish", "--errors is json or text, and comes before check, or a file or project to run");

    [Fact]
    public void Errors_as_json_is_for_what_is_run()
    {
        var run = Assert.IsType<Command.Run>(Lispish("--errors=json", "main.lsp", "a"));
        Assert.Equal((true, "main.lsp a"), (run.Json, string.Join(' ', [run.Path, .. run.Arguments])));
    }

    [Fact]
    public void Fmt_is_given_what_follows_it() =>
        Assert.Equal(["--check", "a.lsp"], Assert.IsType<Command.Format>(Lispish("fmt", "--check", "a.lsp")).Arguments);

    private static (Type, string) Meant(Tool tool, string folder, params string[] args)
    {
        var command = CommandLine.Read(tool, args, folder);
        return (command.GetType(), command switch
        {
            Command.Run run => string.Join(' ', [run.Path, .. run.Arguments]),
            Command.RunFiles files => string.Join(' ', files.Paths),
            _ => ""
        });
    }

    [Theory]
    [InlineData(Tool.Lispish)]
    [InlineData(Tool.LispishWeb)]
    public void With_no_arguments_the_project_in_the_current_folder_is_run(Tool tool)
    {
        using var folder = new ScriptFolder();
        Assert.Equal((typeof(Command.Repl), ""), Meant(tool, folder.Path));
        var project = folder.Write("project.lsp", "(project a)");
        Assert.Equal((typeof(Command.Run), project), Meant(tool, folder.Path));
        Assert.Equal((typeof(Command.Repl), ""), Meant(tool, folder.Path, "repl"));
    }

    [Fact]
    public void Lispish_runs_the_first_file_with_the_rest_as_arguments() =>
        Assert.Equal((typeof(Command.Run), "a.lsp b.lsp repl"), Meant(Tool.Lispish, Nowhere, "a.lsp", "b.lsp", "repl"));

    [Fact]
    public void Lispish_web_runs_files_in_turn_but_a_folder_or_project_with_arguments()
    {
        using var folder = new ScriptFolder();
        var project = folder.Write("project.lsp", "(project a)");
        Assert.Equal((typeof(Command.RunFiles), "a.lsp b.lsp"), Meant(Tool.LispishWeb, Nowhere, "a.lsp", "b.lsp"));
        Assert.Equal((typeof(Command.Run), $"{folder.Path} x"), Meant(Tool.LispishWeb, Nowhere, folder.Path, "x"));
        Assert.Equal((typeof(Command.Run), $"{project} x"), Meant(Tool.LispishWeb, Nowhere, project, "x"));
    }

    [Fact]
    public void A_folder_is_not_run()
    {
        using var folder = new ScriptFolder();
        var errors = new StringWriter();
        Assert.Equal(1, Script.Run(folder.Path, [], errors));
        Assert.Equal(
            $"error: {folder.Path} is a folder with no project.lsp. Name a .lsp file to run, or add a project.lsp to run the folder.\n",
            errors.ToString().ReplaceLineEndings("\n"));
    }

    private static string Piped(string input)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(input), output);
        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void Input_that_ends_inside_a_list_is_reported()
    {
        var output = Piped("(+ 1\n");
        Assert.Contains("error: Parse error", output);
        Assert.Contains("1 │ (+ 1\n", output);
    }

    [Fact]
    public void Input_that_ends_inside_a_string_is_reported() =>
        Assert.Contains("error: Parse error", Piped("\"abc\n"));

    [Fact]
    public void Input_that_ends_between_entries_is_not_an_error() =>
        Assert.DoesNotContain("error", Piped("(+ 1 2)\n"));

    [Fact]
    public void Restore_takes_a_project_and_locked()
    {
        Assert.Equal(new Command.Restore(".", Locked: false), Lispish("restore"));
        Assert.Equal(new Command.Restore("app", Locked: true), Lispish("restore", "--locked", "app"));
        Assert.Equal(new Command.Restore("app", Locked: true), Lispish("restore", "app", "--locked"));
    }

    [Theory]
    [InlineData("lispish: restore takes one folder or project.lsp", "restore", "a", "b")]
    [InlineData("lispish: restore has no --lock option", "restore", "--lock")]
    [InlineData("lispish: restore has no --errors=json option", "restore", "--errors=json")]
    [InlineData("lispish: --errors is json or text", "--errors=json", "restore")]
    [InlineData("lispish: --errors is json or text", "--errors=json", "fmt")]
    public void Restore_refuses_what_it_does_not_take(string reason, params string[] args)
    {
        var said = Assert.IsType<Command.Say>(Lispish(args));
        Assert.Equal(2, said.Status);
        Assert.StartsWith(reason, said.Text);
    }

    [Fact]
    public void Lispish_web_leaves_restoring_to_lispish()
    {
        var said = Assert.IsType<Command.Say>(Web("restore"));
        Assert.StartsWith("lispish-web: restore is a command of lispish", said.Text);
    }
}
