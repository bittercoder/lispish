# Tutorial: writing your own displayable

We'll make a record of scores that shows as a table on a page, a bar chart in a terminal that draws images, and plain
text anywhere else. It uses [the Displayable protocol](displayable-protocol.md).

## Start with plain text

A `scores` record holds a team's name and its points by round. Its `display-bundle` method returns the bundle, and
`text/plain` is the one entry it must have.

```lisp
(defrecord scores [team points])

(extend scores Displayable
  (display-bundle [s]
    {"text/plain" (str (:team s) ": " (join ", " (:points s)))}))

(scores "red" [3 5 2])
;=> red: 3, 5, 2
```

## Add richer forms

Each example here adds one [media type](media-types.md) to the plain text.

### A table

`show-frame` writes the JSON of a [frame](data-frames.md), so take that entry from its bundle:

```lisp
(require lispish.frames :as f)
(defrecord scores [(team :type String) (points :type (Vector Integer))])

(defn table-of [(s :type scores)] :returns Any
  (let [rows (map (fn [i p] (vector (inc i) p)) (range 0 (count (:points s))) (:points s))]
    (get (:bundle (show-frame (f/rows ["round" "points"] rows))) "application/x-lispish-table")))

(extend scores Displayable
  (display-bundle [s]
    {"text/plain" (str (:team s) ": " (join ", " (:points s)))
     "application/x-lispish-table" (table-of s)}))

(scores "red" [3 5 2])
;=> red: 3, 5, 2
;as application/x-lispish-table> {"columns":["round","points"],"types":["int","int"],"rows":[[1,3],[2,5],[3,2]],"total":3}
```

### A chart

The chart is an SVG document with a rectangle for each score:

```lisp
(defn bar [(i :type Integer) (p :type Integer)] :returns String
  (str "<rect x='" (* i 12) "' y='" (- 50 (* p 8)) "' width='10' height='" (* p 8) "' fill='#36c'/>"))

(defn chart [(points :type (Vector Integer))] :returns String
  (str "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 " (* 12 (count points)) " 50'>"
       (join (map bar (range 0 (count points)) points))
       "</svg>"))

(show-svg (chart [3 5 2]))
;as image/svg+xml> <svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 36 50'><rect x='0' y='26' width='10' height='24' fill='#36c'/><rect x='12' y='10' width='10' height='40' fill='#36c'/><rect x='24' y='34' width='10' height='16' fill='#36c'/></svg>
```

### Both together

Put the table and the chart in one bundle. A page takes the table, and a terminal takes the chart, because of
[which form each picks](media-types.md#which-form-is-drawn).

```lisp
(defrecord scores [team points])

(extend scores Displayable
  (display-bundle [s]
    {"text/plain" (str (:team s) ": " (join ", " (:points s)))
     "application/x-lispish-table" "{\"columns\":[\"points\"],\"rows\":[[3],[5]]}"
     "image/svg+xml" "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 50'><rect y='26' width='10' height='24' fill='#36c'/><rect x='12' y='10' width='10' height='40' fill='#36c'/></svg>"}))

(scores "red" [3 5])
;=> red: 3, 5
```

In your own type, call `table-of` and `chart` instead of writing the strings.

### HTML

HTML gives you the most control. Escape any text that comes from outside before you put it in markup:

```lisp
(defn name-tag [team]
  (str "<p><b>" (System.Net.WebUtility:HtmlEncode team) "</b></p>"))

(show-html (name-tag "<red>"))
;as text/html> <p><b>&lt;red&gt;</b></p>
```

A page also [removes unsafe HTML](displayables-browser.md#what-is-removed-from-html) before drawing it.

## Show it while a program runs

`display!` shows a value straight away. With `update-display` and an id, each new value replaces the last one:

```lisp
(defrecord scores [team points])

(extend scores Displayable
  (display-bundle [s] {"text/plain" (str (:team s) ": " (join ", " (:points s)))}))

(display! (update-display "live" (scores "red" [3])))
(display! (update-display "live" (scores "red" [3 5])))
;as text/plain> red: 3, 5
```
