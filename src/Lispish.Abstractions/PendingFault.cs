namespace Lispish;

// Base of CallFault, so that EvalException can hold one. Errors raised by extensions have none.
internal abstract record PendingFault;
