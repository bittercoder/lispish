---
name: releasing
description: How changes are recorded and versions are released in this repo. Use BEFORE finishing any change that someone using Lispish would notice (a feature, fix, behaviour or message change, in the language, tools, libraries or editors), and before touching a version number, CHANGELOG.md, changes/ or a release tag, or when asked to release, tag, publish or bump a version.
---

# Changes and releases

Merging a change and releasing a version are separate. Many people and agents merge small changes to `main`. Only a
release picks a version number.

## With each change

Add a file to `changes/`, as [its README](../../../changes/README.md) shows. One file for each thing a user would
notice, in the same commit as the change. Nothing is needed for refactors, tests, CI or docs fixes.

- Write for someone using Lispish, not about the code. Say what they can do now, or what used to go wrong.
- Fixing something that was never released needs no note of its own. Correct the note there is.
- Choose `minor` only if a program or project that works today could stop working. New features are `patch`: a project
  that says `(:lispish "0.6")` doesn't run on 0.7.

## Never, outside a release

- Don't edit `LispishVersion`, `PackageValidationBaselineVersion` or `CHANGELOG.md`.
- Don't push a `v*` tag.
- Don't name a version that isn't released. In a page of `site/`, write `{{next}}`, as in "New in {{next}}." The site
  shows it as "the next release" and the release writes the number. It works only in `site/`.
- A release also sets the version in the pages' `(:lispish "x.y")` lines of code, `lispish:x.y` image tags and
  `Lispish` metadata, and a test keeps them current. `upgrading.md` is the exception, as it shows older versions.

## Releasing

Only when the person asks. The `Release` workflow does everything:

```sh
gh workflow run release.yml                                    # the version comes from the notes
gh workflow run release.yml -f summary="What it is about."     # with a line at the top of the notes
gh workflow run release.yml -f version=0.7.0-rc.1              # a chosen version, here a prerelease
```

Before running it, read `changes/` and check that the notes say what users need, and that the last nightly run of
`Full` passed. After a minor release, check that `site/upgrading.md` says what to change.

It commits the release on a branch, tests and packs that commit, and only then merges it into `main` by a pull
request, tags it and publishes. If it fails before the merge, fix `main` and run it again. If it fails after, use
"Re-run failed jobs": a version on NuGet.org can't be taken back. A prerelease is tagged and published, but not merged.

`node scripts/prepare-release.mjs` shows what the release commit will hold. Discard its edits afterwards.

## The docs site

| Address | Built from |
|---|---|
| https://lispish.bittercoder.net/ | the `docs-stable` branch, which each release moves to its tag |
| https://lispish.bittercoder.net/preview/ | `main` |

To fix the released docs without releasing, make the fix on `main`, cherry-pick it to `docs-stable`, and run
`gh workflow run pages.yml`. The next release resets the branch, so never fix something only there.
