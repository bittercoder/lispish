# Functions for C# developers

A Lispish function is like a method without a class or types. [Functions](functions.md) covers parameters, docstrings
and scope.

```compare csharp
double Area(double width, double height)
    => width * height;
---
(define (area width height)
  (* width height))
(area 3 4)
;=> 12
```

## Parameters

`&` does the job of `params`, `&optional` of default values and `&key` of named arguments.

```compare csharp
string Greet(string name, string greeting = "Hello")
    => $"{greeting}, {name}";
---
(define (greet name &optional (greeting "Hello"))
  (str greeting ", " name))
(greet "Ada")
;=> "Hello, Ada"
```

## Lambdas

`lambda` does the job of `=>`. See [functions as values](lambdas.md).

```compare csharp
var doubled = new[] { 1, 2, 3 }.Select(x => x * 2);
---
(map (lambda (x) (* x 2)) (list 1 2 3))
;=> (2 4 6)
```
