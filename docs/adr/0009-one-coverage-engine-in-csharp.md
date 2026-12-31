# One coverage engine, written in C#, judges every match

`match`, `lispish check` and the editor all ask `MatchCoverage` which values no clause fits and which clauses never run.
Two analyses, one in Lispish for running and one in C# for checking, had drifted apart: running refused matches that
`check` passed. The engine is C# although new capabilities are normally written in Lispish first, because the checker is
C#, editors run little Lispish code and inference has a tight time budget.

## Consequences

- A finding before running is one that running would give too (ADR 0002). Where only the declared type shows a gap,
  only strict mode reports it (ADR 0003).
