namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineChannelProcesses()
    {
        // (mailbox->chan [tags [n]]) makes a channel that the messages of the process running it are put on as they come in,
        // when they have one of the tags (a keyword that is the message or the first of a list), or any when there is none (or an empty collection). The messages already in the mailbox are put on it first.
        // The channel holds n (16 unless said), and a message that finds it full stays in the mailbox. It is closed when the
        // process ends. The matching is done as the message is posted, by .NET code, so a tag is data, never a function.
        DefineBuiltin("mailbox->chan", args =>
        {
            RefuseInTransaction("mailbox->chan");
            if (args.Count > 2) throw new EvalException("mailbox->chan takes optional tags and a size", default);
            var process = ProcessSystem.Current ?? throw new EvalException("mailbox->chan: not in a process", default);
            var tags = TagsOf(args.Count > 0 ? args[0] : NilValue.Instance);
            var size = args.Count > 1
                ? args[1] is IntValue { Value: > 0 and <= 1_000_000 } n ? (int)n.Value : throw new EvalException("mailbox->chan: the size is a number above 0", default)
                : 16;
            var channel = Chan.Fixed(size);
            process.Mailbox.AddTap(message => HasTag(tags, message) && channel.TryPut(message));
            _ = process.Exited.ContinueWith(_ => channel.Close(), TaskScheduler.Default);
            return new ChanValue(channel);
        },
            signature: ["[tags]", "[n]"], doc: "Makes a channel, in a process, that gets the messages that come in with one of the tags (a keyword, or a collection of them; a message has a tag if it is that keyword or a list that starts with it), or all if none are given. It holds n messages, 16 unless said, and a message that finds it full stays in the mailbox. It is closed when the process ends, so a select can wait for a channel and the mailbox together.");
    }

    private static HashSet<string>? TagsOf(SExprBase tags) => tags switch
    {
        NilValue => null,
        KeywordValue k => [k.Name],
        IEnumerable<SExprBase> items when !items.Any() => null,
        IEnumerable<SExprBase> items => [.. items.Select(t => t is KeywordValue k ? k.Name
            : throw new EvalException("mailbox->chan: a tag is a keyword", default))],
        _ => throw new EvalException("mailbox->chan: tags are a keyword, or a collection of keywords", default),
    };

    private static bool HasTag(HashSet<string>? tags, SExprBase message) =>
        tags is null || message switch
        {
            KeywordValue k => tags.Contains(k.Name),
            List { Count: > 0 } list when list.First() is KeywordValue k => tags.Contains(k.Name),
            _ => false,
        };
}
