# Editors run only checks that Lispish knows are pure

An editor runs a constraint's `:check` while you type, so the code must not change anything. It runs one only where its
effect is inferred as `:pure` from facts that Lispish itself states, with a limit on time.

A `declare-dotnet` in a project or package is a claim that nothing verifies. It changes warnings and hints, and counts
for running only if the person trusts the package in their own editor settings. A repository can't grant this.
