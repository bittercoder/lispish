# A pid can name its server, and replies are typed by clause

A `call` clause of `defserver` may say `:returns type`, and `(Pid name)` is the type of a process that runs the server
`name`. The checker matches a request, as written, against the clause patterns, and gives the call the types of the
clauses that it can reach. We type each clause and not the whole server, as most servers answer different requests with
different types, and one type for all of them would leave every caller to narrow it again.

[ADR 0002](0002-types-are-optional-and-checked-as-the-program-runs.md) asks that a declared type can be trusted, so both
are checked as the program runs:

- The server checks a reply before it sends it. A wrong one crashes the server, as any error in a clause does. The error
  points at the clause, which is where the mistake is, and not at the caller.
- A pid remembers which `defserver` it runs, so that `(Pid name)` on a parameter or in `expect` is checked. `spawn` sets
  it before it returns, as a check made straight afterwards must not race the new process.

A pid is tagged with the definition and not the name. A server that is defined again in the REPL is a new type, so a
process of the old one is not trusted to reply as the new clauses say.

`(Pid name)` takes a server's name, which is not a type, unlike the argument of `List` or `Atom`. We did not have
`defserver` declare a named type of its own, as that would be a second name for each server.

A request that no clause takes is not yet reported by the checker.
