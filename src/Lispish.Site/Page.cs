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

/// <summary>A page written in Markdown, turned into the HTML of its body.</summary>
/// <param name="Path">Where the page is under the folder of pages, with forward slashes.</param>
/// <param name="Links">The pages that this one links to, as paths like its own.</param>
public sealed record Page(
    string Path, string Title, string Body, IReadOnlyList<Example> Examples, IReadOnlyList<string> Links)
{
    /// <summary>Whether the page has a place for the REPL, written in it as a div of class lispish-repl.</summary>
    public bool HasRepl => Body.Contains("<div class=\"lispish-repl\"");

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .Build();

    /// <summary>Where the page is under the folder of the site.</summary>
    public string HtmlPath => System.IO.Path.ChangeExtension(Path, ".html");

    public static Page Parse(string path, string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);

        var heading = document.Descendants<HeadingBlock>().FirstOrDefault(block => block.Level == 1)
            ?? throw new SiteException($"{path}: a page needs a '# Title' heading");
        var title = string.Concat(heading.Inline!.Descendants().Select(inline => inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            _ => ""
        }));

        var links = RewriteLinks(path, document);

        var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        var fences = new FenceRenderer(path);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(fences);
        renderer.Render(document);
        writer.Flush();

        return new Page(path, title, writer.ToString(), fences.Examples, links);
    }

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
            if (url.StartsWith('#') || Uri.TryCreate(url, UriKind.Absolute, out _)) continue;

            var hash = url.IndexOf('#');
            var (target, anchor) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
            if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;

            links.Add(Uri.UnescapeDataString(new Uri(here, target).AbsolutePath[1..]));
            link.Url = target[..^3] + ".html" + anchor;
        }

        return links;
    }

    // A lisp fence is an example to run, unless it says no-run. Other code is left as Markdig writes it.
    private sealed class FenceRenderer(string path) : HtmlObjectRenderer<CodeBlock>
    {
        private readonly CodeBlockRenderer _plain = new();

        public List<Example> Examples { get; } = [];

        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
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
