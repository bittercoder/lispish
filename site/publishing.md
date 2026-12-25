# Publishing

`lispish publish` copies a [project](projects.md) into a folder that runs on a machine with no .NET SDK and no network.
The machine needs `lispish`, or `lispish-web` for a [web program](web.md).

```sh
lispish publish                        # the project here, into bin/publish
lispish publish -o out path/to/todo    # another project, into another folder
lispish bin/publish                    # run what was published
```

`publish` [restores](projects.md#restoring) the project's packages first if it needs to, which takes the .NET SDK. The packages are for one version of .NET. Publish with the same release that runs the folder.

## What goes in the folder

The folder gets the files of your project, its `lispish.lock.json` and its restored packages. That includes files that
aren't Lispish, such as data and web pages. These are left out:

| Left out | Why |
| --- | --- |
| `tests/` and the `Dockerfile` beside `project.lsp` | they aren't needed to run |
| files and folders whose names start with `.` | they belong to tools, and `.env` may hold secrets |
| `nuget.config` | it may hold passwords, and nothing is restored from it |
| `bin`, `obj`, `node_modules` and earlier published folders | they're made from something else |

Anything else is copied, so keep secrets out of the project's other files.

Publishing again replaces the folder. `publish` only writes to a folder that's empty, that doesn't exist yet or that it
wrote before. It marks its folders with a `.lispish-published` file, and `lispish check` and your editor pass over them.

## When nothing is published

`publish` [checks](testing.md#checking) the project first. An error stops it. A warning is shown and doesn't. For a web
program, also run `lispish-web check`, which knows the forms that `lispish-web` adds.

It also stops if the folder wouldn't work:

- The `:main` file, or a file that you [`require` or `load`](loading.md), is outside the project or in a folder that's
  left out.
- A [`(package ...)`](projects.md#the-parts-of-the-file) form at the top level of a file names a package that `:packages` doesn't list. Only
  listed packages are copied.

A path that your program builds while it runs isn't checked.

## Containers

[`lispish new`](projects.md#starting-a-project) writes a `Dockerfile` for the project. It restores the packages and
copies the whole project, without using `publish`.

A web program is built in the `lispish` image and runs in the `lispish-web` image, as
[installing](installing.md#a-web-program-in-a-container) shows. A console program runs in the `lispish` image itself,
which holds the .NET SDK and runs as root:

```dockerfile
FROM ghcr.io/bittercoder/lispish:0.1
COPY project.lsp lispish.lock.jso[n] ./
RUN lispish restore --locked
COPY . .
ENTRYPOINT ["lispish", "."]
```

With `"."` in the entry point, the arguments of `docker run` go to your program.
