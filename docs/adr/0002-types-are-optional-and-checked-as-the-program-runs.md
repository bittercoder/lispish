# Types are optional, and a declared one is checked as the program runs

A program without types runs. A declared parameter or result is checked at every call, as far as a running program can tell. `lispish check` and editors
report only what can't fit, and stay silent where they can't tell. Running a program doesn't check it first.

We rejected types that only tools read, as a wrong annotation would then go unnoticed. We rejected a required check
before running, as half-written and untyped programs have to run.

## Consequences

- A declared type can be trusted by the code after it, and costs a check at each call.
- A finding before running that running would not give is a bug.
- A few findings are reported for code that runs, as each is a likely mistake. [The spec](../types/spec.md) lists them as
  exceptions to P2.
