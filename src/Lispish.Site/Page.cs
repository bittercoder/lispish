using Lispish.Playground;
using System.Text.RegularExpressions;
using System.Net;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Lispish.Site;

/// <summary>A runnable example, and the line of its page that its first line is on.</summary>
public sealed record Example(int Line, string Source);

/// <summary>A section of a page: a heading of the second level.</summary>
public sealed record Section(string Id, string Title);

/// <summary>
/// What search looks through: a heading of the first three levels, and the text and the code under it until the next.
/// </summary>
public sealed record SearchEntry(string Id, string Heading, string Text, string Code);

/// <summary>A page written in Markdown, turned into the HTML of its body.</summary>
/// <param name="Path">Where the page is under the folder of pages, with forward slashes.</param>
/// <param name="Links">The pages that this one links to, as paths like its own.</param>
public sealed record Page(
    string Path, string Title, string Body, IReadOnlyList<Example> Examples, IReadOnlyList<string> Links)
{
    /// <summary>The chapter that the navigation lists the page in, or empty.</summary>
    public string Chapter { get; init; } = "";

    /// <summary>The section of the navigation that the chapter is in, or empty for a page that is in none.</summary>
    public string Area { get; init; } = "";

    /// <summary>The Markdown the page was made from.</summary>
    public string Source { get; init; } = "";

    /// <summary>The name of the icon of the page's section, or of the page where it is in none; or empty.</summary>
    public string Icon { get; init; } = "";

    /// <summary>What the navigation calls the page, or null for its title.</summary>
    public string? Label { get; init; }

    /// <summary>Whether the page is linked from the top bar, rather than listed in the navigation and between the pages before
    /// and after it.
    /// </summary>
    public bool InTopBar { get; init; }

    public IReadOnlyList<Section> Sections { get; init; } = [];

    /// <summary>
    /// The Lispish sides of compare fences that say what they give, so that they can be checked. They are not shown run.
    /// </summary>
    public IReadOnlyList<Example> Compared { get; init; } = [];

    public IReadOnlyList<SearchEntry> Entries { get; init; } = [];

    /// <summary>Whether the page has a place for the Playground, written in it as a div of class lispish-playground.</summary>
    public bool HasPlayground => Body.Contains("<div class=\"lispish-playground\"");

    /// <summary>Whether the page is the documentation's home, which has a card for each section.</summary>
    public bool HasCards => Body.Contains("<div class=\"cards\"");

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseGenericAttributes()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .Build();

    /// <summary>Where the page is under the folder of the site.</summary>
    public string HtmlPath => System.IO.Path.ChangeExtension(Path, ".html");

    /// <param name="run">
    /// Runs an example, for what it showed, or null if it is not to be shown run. The page then holds the example as
    /// the browser will show it when it has been run.
    /// </param>
    public static Page Parse(string path, string markdown, Func<string, IReadOnlyList<PlaygroundOutput>?>? run = null)
    {
        var document = Markdown.Parse(markdown, Pipeline);

        var heading = document.Descendants<HeadingBlock>().FirstOrDefault(block => block.Level == 1)
            ?? throw new SiteException($"{path}: a page needs a '# Title' heading");
        var title = Text(heading);
        var sections = document.Descendants<HeadingBlock>().Where(block => block.Level == 2)
            .Select(block => new Section(block.GetAttributes().Id!, Text(block)))
            .ToList();

        var links = RewriteLinks(path, document);

        var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        var fences = new FenceRenderer(path, run);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(fences);
        RenderInPairs(document, renderer, writer);

        return new Page(path, title, writer.ToString(), fences.Examples, links)
        {
            Source = markdown,
            Sections = sections,
            Compared = fences.Compared,
            Entries = SearchEntries(document)
        };
    }

    private static string Text(HeadingBlock heading) =>
        string.Concat(heading.Inline!.Descendants().Select(inline => inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            _ => ""
        }));

    private static List<SearchEntry> SearchEntries(MarkdownDocument document)
    {
        var entries = new List<SearchEntry>();
        string? id = null, heading = null;
        var text = new List<string>();
        var code = new List<string>();

        void Finish()
        {
            if (id is not null)
                entries.Add(new SearchEntry(id, heading!, string.Join(' ', text), string.Join('\n', code)));
            text.Clear();
            code.Clear();
        }

        foreach (var block in document)
        {
            if (block is HeadingBlock { Level: <= 3 } title)
            {
                Finish();
                id = title.GetAttributes().Id ?? "";
                heading = Text(title);
            }
            else if (block is CodeBlock source)
            {
                code.Add(source.Lines.ToString().TrimEnd());
            }
            else
            {
                var parts = new List<string>();
                Collect(block, parts);
                if (parts.Count > 0) text.Add(string.Join(' ', parts));
            }
        }

        Finish();
        return entries;
    }

    private static void Collect(Block block, List<string> parts)
    {
        switch (block)
        {
            case CodeBlock or HtmlBlock:
                break;
            case LeafBlock { Inline: { } inline }:
                var words = string.Concat(inline.Descendants().Select(item => item switch
                {
                    LiteralInline literal => literal.Content.ToString(),
                    CodeInline code => code.Content,
                    HtmlEntityInline entity => entity.Transcoded.ToString(),
                    LineBreakInline => " ",
                    _ => ""
                }));
                words = Regex.Replace(words, @"\s+", " ").Trim();
                if (words.Length > 0) parts.Add(words);
                break;
            case ContainerBlock container:
                foreach (var child in container) Collect(child, parts);
                break;
        }
    }

    // Each example is put in one element with the prose that introduces it, which is what there is since the last
    // heading or example, so that the styles can set them side by side.
    private static void RenderInPairs(MarkdownDocument document, HtmlRenderer renderer, StringWriter writer)
    {
        var html = writer.GetStringBuilder();
        var prose = 0; // where it starts
        foreach (var block in document)
        {
            var example = block is FencedCodeBlock fence && IsExample(fence);
            if (example)
            {
                html.Insert(prose, "<div class=\"pair\">\n<div class=\"prose\">\n");
                renderer.EnsureLine();
                renderer.Write("</div>\n");
            }

            renderer.Render(block);
            renderer.EnsureLine();
            if (example) renderer.Write("</div>\n");
            if (example || block is HeadingBlock) prose = html.Length;
        }
    }

    private static bool IsExample(FencedCodeBlock fence) =>
        fence.Info == "lisp" && fence.Arguments?.Trim() is null or "";

    // Links to other pages are written as to their Markdown, so that they work where the source is read too.
    private static List<string> RewriteLinks(string path, MarkdownDocument document)
    {
        var links = new List<string>();
        var here = new Uri("page:///" + path);
        foreach (var link in document.Descendants<LinkInline>())
        {
            var url = link.Url ?? "";
            if (url.StartsWith('/'))
                throw new SiteException($"{path}:{link.Line + 1}: '{url}' must be relative, as the site is in a folder");
            if (url.StartsWith('#')) continue;

            if (Uri.TryCreate(url, UriKind.Absolute, out _)) continue;

            var hash = url.IndexOf('#');
            var (target, anchor) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
            if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;

            var page = Uri.UnescapeDataString(new Uri(here, target).AbsolutePath[1..]);
            links.Add(page);
            link.Url = target[..^3] + ".html" + anchor;
        }

        return links;
    }

    // The same names as highlight.js gives the characters that draw a frame.
    private static string Ruled(string text) => Regex.Replace(WebUtility.HtmlEncode(text),
        "[│─┌╭╰]", match =>
        {
            var name = match.Value switch { "│" => "v", "─" => "h", "┌" => "tl", "╭" => "arc", _ => "bl" };
            return $"<span class=\"lispish-rule lispish-rule-{name}\">{match.Value}</span>";
        });

    // A lisp fence is an example to run, unless it says no-run or show. Code of no known language is left as Markdig writes it.
    private sealed class FenceRenderer(string path, Func<string, IReadOnlyList<PlaygroundOutput>?>? run) : HtmlObjectRenderer<CodeBlock>
    {
        private readonly CodeBlockRenderer _plain = new();

        public List<Example> Examples { get; } = [];

        public List<Example> Compared { get; } = [];

        // Another language beside Lispish, as rows of a table: the other on the left and Lispish on the right. A row is
        // the text between lines of ===, and its sides are the text either side of a line of ---. Neither is shown run,
        // but a Lispish side with a comment that says what it gives is kept, to be checked on its own.
        private void WriteCompare(HtmlRenderer renderer, FencedCodeBlock fence)
        {
            var language = fence.Arguments?.Trim() switch
            {
                "csharp" => new KeyValuePair<string, string>("csharp", "C#"),
                "clojure" => new KeyValuePair<string, string>("clojure", "Clojure"),
                var other => throw new SiteException(
                    $"{path}:{fence.Line + 1}: a compare fence is for csharp or clojure, not '{other}'")
            };

            renderer.EnsureLine();
            renderer.Write($"<div class=\"compare lispish-code\">\n<div class=\"compare-head\"><span>{language.Value}</span><span>Lispish</span></div>\n");
            var row = new List<string>();
            var first = fence.Line + 2;
            void Flush()
            {
                var split = row.IndexOf("---");
                if (split < 0)
                    throw new SiteException($"{path}:{first}: a row of a compare fence needs a line of --- between its sides");
                var lispish = string.Join('\n', row.Skip(split + 1)).Trim('\n');
                if (SaysWhatItGives(lispish))
                {
                    var above = row.Skip(split + 1).TakeWhile(line => line.Length == 0).Count();
                    Compared.Add(new Example(first + split + 1 + above, lispish));
                }
                renderer.Write("<div class=\"compare-row\"><pre class=\"compare-other\"><code>")
                    .Write(Highlight.Html(language.Key, string.Join('\n', row.Take(split)).Trim('\n')))
                    .Write("</code></pre><pre class=\"compare-lispish\"><code>")
                    .Write(ExampleHtml.Code(lispish))
                    .Write("</code></pre></div>\n");
                row.Clear();
            }

            var number = fence.Line + 1;
            foreach (var line in fence.Lines.ToString().Split('\n'))
            {
                number++;
                if (line.TrimEnd() == "===")
                {
                    Flush();
                    first = number + 1;
                }
                else row.Add(line.TrimEnd('\r'));
            }
            Flush();
            renderer.Write("</div>");
            renderer.WriteLine();
        }

        private static bool SaysWhatItGives(string code) => code.Split('\n').Any(line =>
            line.Contains(";=>") || line.Contains(";out>") || line.Contains(";error>"));

        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
            // A sample of an error has its frame drawn as the frame of one that is run is.
            if (block is FencedCodeBlock { Info: "text" } sample && sample.Lines.ToString() is var text
                && text.Contains('┌'))
            {
                renderer.EnsureLine();
                renderer.Write("<pre><code class=\"language-text\">").Write(Ruled(text)).Write("\n</code></pre>");
                renderer.WriteLine();
                return;
            }

            if (block is FencedCodeBlock { Info: "compare" } compare)
            {
                WriteCompare(renderer, compare);
                return;
            }

            if (block is FencedCodeBlock
                {
                    Info: "csharp" or "clojure" or "sh" or "bash" or "shell" or "json" or "js" or "lua"
                } other)
            {
                renderer.EnsureLine();
                renderer.Write($"<pre><code class=\"language-{other.Info}\">")
                    .Write(Highlight.Html(other.Info, other.Lines.ToString().TrimEnd('\n', '\r')))
                    .Write("\n</code></pre>");
                renderer.WriteLine();
                return;
            }

            // A session of the REPL is shown in the frame that code is, with the prompt and what it printed set apart.
            if (block is FencedCodeBlock { Info: "repl" } session)
            {
                renderer.EnsureLine();
                renderer.Write("<div class=\"lispish-code\"><pre><code>")
                    .Write(Highlight.Html("repl", session.Lines.ToString().TrimEnd('\n', '\r')))
                    .Write("</code></pre></div>");
                renderer.WriteLine();
                return;
            }

            if (block is not FencedCodeBlock { Info: "lisp" } fence)
            {
                _plain.Write(renderer, block);
                return;
            }

            var option = fence.Arguments?.Trim() ?? "";
            if (option is not ("" or "no-run" or "show"))
                throw new SiteException($"{path}:{fence.Line + 1}: a lisp fence may only say no-run or show, not '{option}'");

            // Code that is not run is coloured and in a frame, as an example is. The reference is made of show.
            if (option is "show" or "no-run")
            {
                renderer.EnsureLine();
                renderer.Write("<div class=\"lispish-code\"><pre><code>")
                    .Write(ExampleHtml.Code(fence.Lines.ToString().TrimEnd()))
                    .Write("</code></pre></div>");
                renderer.WriteLine();
                return;
            }

            var source = fence.Lines.ToString();
            Examples.Add(new Example(fence.Line + 2, source));
            renderer.EnsureLine();
            var shown = run?.Invoke(source);
            renderer.Write("<div class=\"lispish-example\"><pre><code>")
                .Write(shown is null ? WebUtility.HtmlEncode(source) : ExampleHtml.Code(source))
                .Write("</code></pre>")
                .Write(shown is null ? "" : ExampleHtml.Output(shown))
                .Write("</div>");
            renderer.WriteLine();
        }
    }
}
