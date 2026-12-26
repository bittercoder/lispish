namespace Lispish;

// What the evaluator has yet to say about an error from one of its own modules, until the call is found. It is
// the evaluator's, and an error that an extension raises has none.
internal abstract record PendingFault;
