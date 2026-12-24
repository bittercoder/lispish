# Reading and writing frames

You can make a [frame](data-frames.md) from CSV, Markdown, HTML or JSON, and write it back as any of them. Each format
has a function that reads text and one that returns text. `f/read` and `f/write` do the same with files.

```lisp
(require lispish.frames :as f)

(f/parse-csv "code,qty,price,sold
007,3,1.50,2026-12-24
012,,0.75,2026-12-26")
```

The first line names the columns. `code` stays text, so it keeps its leading zeros. An empty field is `nil`.

## CSV and TSV

`f/parse-csv` takes `:separator` for fields split by something other than a comma, such as `"\t"` for TSV.

```lisp
(require lispish.frames :as f)

(f/parse-csv "fruit|price
apple|0.50" :separator "|")
```

`f/to-csv` returns the text, and takes `:separator` too. It quotes a field that holds the separator, a quote or a line
break.

```lisp
(require lispish.frames :as f)

(f/to-csv (f/columns :fruit #("apple, red" "pear") :count #(3 nil)))
;=> "fruit,count\n\"apple, red\",3\npear,\n"
```

A quoted empty field, `""`, is empty text in a text column and missing in any other. Blank lines are skipped, except in
a file with one column, where each is a missing value. A name that's empty becomes `column` and its position, and a
repeated name gets `_2`, `_3` and so on.

### Rows that don't fit the header

A row with fewer or more fields than the header is an error that gives its line.

```lisp
(require lispish.frames :as f)
(f/parse-csv "a,b\n1,2\n3")
;error> f/parse-csv: line 3 has 1 field, but the header has 2
```

`:short-rows` and `:long-rows` say what to do instead. `f/parse-csv`, `f/read` and `f/scan` take both.

| Option | `:error` (the default) | Other values |
|---|---|---|
| `:short-rows` | throws | `:fill` reads the missing values as `nil`, `:skip` leaves the row out |
| `:long-rows` | throws | `:truncate` drops the extra values, `:skip` leaves the row out |

```lisp
(require lispish.frames :as f)

(f/to-csv (f/parse-csv "a,b\n1,2\n3\n4,5,6" :short-rows :fill :long-rows :truncate))
;=> "a,b\n1,2\n3,\n4,5\n"
```

## Markdown and HTML tables

`f/parse-markdown` reads a pipe table, and `f/parse-html` reads a `<table>` element. Both skip the text around it.

```lisp
(require lispish.frames :as f)

(f/parse-html "<h1>Scores</h1>
<table id='scores'>
  <tr><th>name</th><th>score</th></tr>
  <tr><td>Ada &amp; Co</td><td>90</td></tr>
</table>")
```

They read the first table. `:table` picks another by number, counting from 0. For HTML it can also be the table's `id`
or caption.

An HTML table's header is its `<thead>` rows, or the `<th>` rows at its top, or else its first row. A cell with
`colspan` or `rowspan` is repeated in each place it covers.

Rows in `<tfoot>` are left out, so totals don't end up in the data. A badly broken page may be read differently from how
a browser shows it.

`f/to-markdown` and `f/to-html` return a table, and escape the text in it.

```lisp
(require lispish.frames :as f)

(System.Console:Write (f/to-markdown (f/columns :name #("a|b") :n #(1))))
;out> | name | n |
;out> | --- | ---: |
;out> | a\|b | 1 |
```

In both formats an empty cell is `nil`, so empty text doesn't survive a round trip. Neither do spaces at the ends of
text.

## JSON

`f/parse-json` reads four shapes of JSON.

| `:shape` | JSON |
|---|---|
| `:records` | `[{"name": "Ada", "born": 1815}]` |
| `:rows` | `[["name", "born"], ["Ada", 1815]]` |
| `:split` | `{"columns": ["name", "born"], "rows": [["Ada", 1815]]}` |
| `:columns` | `{"name": ["Ada"], "born": [1815]}` |

```lisp
(require lispish.frames :as f)

(f/parse-json "[{\"name\": \"Ada\", \"born\": 1815},
                {\"name\": \"Grace\"}]")
```

It also takes maps and vectors of the same shapes. As with [`f/from`](frames-creating.md#from-records-maps-and-objects),
the keys of maps are sorted.

```lisp
(require lispish.frames :as f)
(f/parse-json {:name #("Ada") :born #(1815)})
```

`f/to-json` writes `:records` unless you give another `:shape`. It writes dates as strings, and NaN and the infinities
as `null`.

```lisp
(require lispish.frames :as f)

(f/to-json (f/columns :name #("Ada") :born #(1815)) :shape :split)
;=> "{\"columns\":[\"name\",\"born\"],\"rows\":[[\"Ada\",1815]]}"
```

## Types when reading

CSV, Markdown and HTML have only text, so each column gets the first of these types that all its values fit.

| Type | Text |
|---|---|
| `:int` | `42`, `-7` |
| `:double` | `1.5`, `2e3`, `NaN` |
| `:bool` | `true`, `false`, in any case |
| `:date` | `2026-12-24`, `2026-12-24 13:05` |
| `:string` | anything else |

A number with a leading zero or a `+`, such as `007` or `+44`, stays text. So does a whole number too large for 64
bits. Numbers are read with a `.` for the point, whatever your machine's language is.

`:types` sets the type of some columns, and can also ask for `:decimal`. `:infer false` keeps the rest as text.

```lisp
(require lispish.frames :as f)

(f/parse-csv "id,price\n007,1.50" :types {:price :decimal} :infer false)
```

A value that doesn't fit its type is an error.

```lisp
(require lispish.frames :as f)
(f/parse-csv "qty\n3\nmany" :types {:qty :int})
;error> f/parse-csv: line 3, column :qty: "many" is not of type :int
```

JSON values already have types, so strings stay strings. `f/parse-json` takes `:types` for what JSON can't say, such as
`{:sold :date}`.

A written file doesn't record types. A text column of `"1"` and `"2"` is read back as integers, and a `:decimal` column
as `:double`. Pass `:types` to keep them.

## Files

`f/write` writes a frame to a file, and `f/read` reads it back. `f/write` takes `:separator` for CSV and TSV, and
`:shape` for JSON. The end of the name picks the format: `.csv`, `.tsv` or
`.tab`, `.md` or `.markdown`, `.html` or `.htm`, and `.json`.

```lisp
(require lispish.frames :as f)
(define fruit (f/columns :fruit #("apple" "pear") :price #(0.50M 0.75M)))

(f/write fruit "fruit.csv")
(f/read "fruit.csv" :types {:price :decimal})
```

For another name, give `:format` as `:csv`, `:tsv`, `:markdown`, `:html` or `:json`. The other options are those of the
format, so `(f/read "log.txt" :format :csv :separator ";")` works.

`:format` also takes a media type, such as the `Content-Type` of a web response.

```lisp
(require lispish.frames :as f)
(define fruit (f/columns :fruit #("apple" "pear")))

(f/write fruit "fruit" :format "text/csv")
(f/read "fruit" :format "text/csv; charset=utf-8")
```

| Media type | Format |
|---|---|
| `text/csv` | `:csv` |
| `text/tab-separated-values` | `:tsv` |
| `text/markdown` | `:markdown` |
| `text/html` | `:html` |
| `application/json`, or a type that ends `+json` | `:json` |

Files are UTF-8, so any other `charset` is an error. Other parameters are ignored.

A relative path is from the current folder, not from the folder of your program. In the browser, files are
[kept in memory](browser.md#your-files).
