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

/// <summary>A page written in Markdown, turned into the HTML of its body.</summary>
/// <param name="Path">Where the page is under the folder of pages, with forward slashes.</param>
/// <param name="Links">The pages that this one links to, as paths like its own.</param>
public sealed record Page(
    string Path, string Title, string Body, IReadOnlyList<Example> Examples, IReadOnlyList<string> Links)
{
    /// <summary>The chapter that the navigation lists the page in, or empty.</summary>
    public string Chapter { get; init; } = "";

    public IReadOnlyList<Section> Sections { get; init; } = [];

    /// <summary>What anchors of the page start with where it is a part of a longer one.</summary>
    public static string Slug(string path) => System.IO.Path.ChangeExtension(path, null).Replace('/', '-');

    /// <summary>Whether the page has a place for the REPL, written in it as a div of class lispish-repl.</summary>
    public bool HasRepl => Body.Contains("<div class=\"lispish-repl\"");

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .Build();

    /// <summary>Where the page is under the folder of the site.</summary>
    public string HtmlPath => System.IO.Path.ChangeExtension(Path, ".html");

    /// <param name="combined">
    /// Given to make the page a section of one page that holds all of these: its headings go down a level, its anchors
    /// start with its slug, and its links to them stay within the one page.
    /// </param>
    public static Page Parse(string path, string markdown, IReadOnlySet<string>? combined = null)
    {
        var document = Markdown.Parse(markdown, Pipeline);

        var heading = document.Descendants<HeadingBlock>().FirstOrDefault(block => block.Level == 1)
            ?? throw new SiteException($"{path}: a page needs a '# Title' heading");
        var title = Text(heading);
        var sections = document.Descendants<HeadingBlock>().Where(block => block.Level == 2)
            .Select(block => new Section(block.GetAttributes().Id!, Text(block)))
            .ToList();

        var links = RewriteLinks(path, document, combined);
        if (combined is not null)
        {
            foreach (var block in document.Descendants<HeadingBlock>())
            {
                var attributes = block.GetAttributes();
                attributes.Id = block == heading ? Slug(path) : $"{Slug(path)}--{attributes.Id}";
                block.Level++;
            }
        }

        var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        var fences = new FenceRenderer(path);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(fences);
        RenderInPairs(document, renderer, writer);

        return new Page(path, title, writer.ToString(), fences.Examples, links) { Sections = sections };
    }

    private static string Text(HeadingBlock heading) =>
        string.Concat(heading.Inline!.Descendants().Select(inline => inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            _ => ""
        }));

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
    private static List<string> RewriteLinks(string path, MarkdownDocument document, IReadOnlySet<string>? combined)
    {
        var links = new List<string>();
        var here = new Uri("page:///" + path);
        foreach (var link in document.Descendants<LinkInline>())
        {
            var url = link.Url ?? "";
            if (url.StartsWith('/'))
                throw new SiteException($"{path}:{link.Line + 1}: '{url}' must be relative, as the site is in a folder");
            if (url.StartsWith('#'))
            {
                if (combined is not null) link.Url = $"#{Slug(path)}--{url[1..]}";
                continue;
            }

            if (Uri.TryCreate(url, UriKind.Absolute, out _)) continue;

            var hash = url.IndexOf('#');
            var (target, anchor) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
            if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;

            var page = Uri.UnescapeDataString(new Uri(here, target).AbsolutePath[1..]);
            links.Add(page);
            link.Url = combined is null ? target[..^3] + ".html" + anchor
                : !combined.Contains(page) ? page[..^3] + ".html" + anchor // from the top, where the one page is
                : anchor.Length == 0 ? "#" + Slug(page)
                : $"#{Slug(page)}--{anchor[1..]}";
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

    // A lisp fence is an example to run, unless it says no-run. Other code is left as Markdig writes it.
    private sealed class FenceRenderer(string path) : HtmlObjectRenderer<CodeBlock>
    {
        private readonly CodeBlockRenderer _plain = new();

        public List<Example> Examples { get; } = [];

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

            if (block is not FencedCodeBlock { Info: "lisp" } fence)
            {
                _plain.Write(renderer, block);
                return;
            }

            var option = fence.Arguments?.Trim() ?? "";
            if (option is not ("" or "no-run"))
                throw new SiteException($"{path}:{fence.Line + 1}: a lisp fence may only say no-run, not '{option}'");

            if (option == "no-run")
            {
                _plain.Write(renderer, block);
                return;
            }

            var source = fence.Lines.ToString();
            Examples.Add(new Example(fence.Line + 2, source));
            renderer.EnsureLine();
            renderer.Write("<div class=\"lispish-example\"><pre><code>")
                .Write(WebUtility.HtmlEncode(source))
                .Write("</code></pre></div>");
            renderer.WriteLine();
        }
    }
}
