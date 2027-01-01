# Functions for C# developers

A Lispish function is like a method without a class. A parameter declares its [type](csharp-types.md) with `:type`.
[Functions](functions.md) covers parameters, docstrings and scope.

```compare csharp
double Area(double width, double height)
    => width * height;
---
(defn area [(width :type Number) (height :type Number)]
  (* width height))
(area 3 4)
;=> 12
```

## Parameters

The parameters go in square brackets. `&` does the job of `params`, `&optional` of default values and `&key` of named
arguments.

```compare csharp
string Greet(string name, string greeting = "Hello")
    => $"{greeting}, {name}";
---
(defn greet [name &optional (greeting "Hello")]
  (str greeting ", " name))
(greet "Ada")
;=> "Hello, Ada"
```

## Lambdas

`fn` does the job of `=>`. See [functions as values](lambdas.md).

```compare csharp
var doubled = new[] { 1, 2, 3 }.Select(x => x * 2);
---
(map (fn [x] (* x 2)) (list 1 2 3))
;=> (2 4 6)
```
