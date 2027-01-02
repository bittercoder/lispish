# Text and files

Suppose you want to count the words in a file. Lispish has no functions of its own for splitting a string or reading a
file. It uses .NET's, so what you know from C# works here.

```lisp
(System.IO.File:WriteAllText "poem.txt" "Red fish\nblue fish\n")

(def lines (System.IO.File:ReadAllLines "poem.txt"))

(count lines)
;=> 2
(vec (.Split (.ToLower (first lines)) " "))
;=> ["red" "fish"]
```

`(.ToLower s)` calls the method `ToLower` on the string `s`, like `s.ToLower()` in C#. `System.IO.File:ReadAllLines`
calls a static method, like `File.ReadAllLines` in C#. It returns an array, so you can call `count` and `first` on it.

## Splitting a string

`.Split` returns the parts of a string as an array. With no argument, it splits on white space. To split on something
else, pass a string. The examples use `vec` to show an array's parts as a vector.

```lisp
(vec (.Split "tea coffee"))
;=> ["tea" "coffee"]
(vec (.Split "a,,b" ","))
;=> ["a" "" "b"]
```

Two separators in a row leave an empty string between them. Pass `System.StringSplitOptions:RemoveEmptyEntries` to drop
empty parts.

```lisp
(vec (.Split "a,,b" "," System.StringSplitOptions:RemoveEmptyEntries))
;=> ["a" "b"]
```

To put parts back together, use [`join`](strings.md#str-and-join).

```lisp
(join ", " (.Split "a b" " "))
;=> "a, b"
```

## Changing and searching text

A .NET string never changes. Each of these methods returns a new value.

```lisp
(.ToUpper "Tea")
;=> "TEA"
(.Trim "  tea  ")
;=> "tea"
(.Replace "2026-01-02" "-" "/")
;=> "2026/01/02"
(.Contains "teapot" "pot")
;=> true
(.StartsWith "teapot" "tea")
;=> true
(.Substring "teapot" 3)
;=> "pot"
```

## Reading and writing a file

| Method | What it does |
| --- | --- |
| `System.IO.File:ReadAllText` | returns the whole file as one string |
| `System.IO.File:ReadAllLines` | returns an array with a string for each line |
| `System.IO.File:ReadLines` | returns the lines one at a time, as you use them |
| `System.IO.File:WriteAllText` | writes a string, replacing the file |
| `System.IO.File:WriteAllLines` | writes a line for each item of a collection of strings |
| `System.IO.File:AppendAllText` | adds a string to the end of the file |
| `System.IO.File:Exists` | returns `true` if the file is there |

Use `ReadLines` for a large file, because it doesn't hold all of the lines in memory at once.

```lisp
(System.IO.File:WriteAllLines "drinks.txt" (list "tea" "coffee" "cocoa"))

(filter (fn [line] (.StartsWith line "c"))
  (System.IO.File:ReadLines "drinks.txt"))
;=> ("coffee" "cocoa")
```

A relative path starts from the directory you run the program in.

## Strict mode and arrays

In [strict mode](strict-mode.md), Lispish knows what's in many of the arrays that .NET returns. `.Split` returns an
`(Array String)`, and `System.IO.File:ReadLines` returns a `(Seq String)`. A mistake with one of their items is
reported before the program runs.

```lisp
(defn words [(text :type String)] :returns (Array String)
  (.Split (.ToLower text)))

(defn count-words [(words :type (Array String))]
  (reduce (fn [counts word] (assoc counts word (+ 1 (expect Integer (get counts word 0))))) {} words))

(get (count-words (words "Red fish blue fish")) "fish")
;=> 2
```

The `expect` is there because the map starts empty. Lispish can't tell from `{}` what the map will hold.

An array has a fixed size, so `conj` can't add to one. `=` can't compare an array with a list or a vector either. Use
`vec` to make a vector of its items:

```lisp
(def parts (.Split "red fish" " "))

(conj (vec parts) "blue")
;=> ["red" "fish" "blue"]

(= (vec parts) ["red" "fish"])
;=> true
```

Lispish also knows what's in a `List<T>` or `HashSet<T>` of strings or numbers that a .NET method returns. A generic
method, such as `System.Linq.Enumerable:ToList`, is different. Say what its result holds with
[`expect`](checking-values.md).
