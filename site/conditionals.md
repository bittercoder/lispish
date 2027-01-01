# Conditionals

`if` takes a test, what to do if it's true, and optionally what to do if it isn't. The test must be [`true` or
`false`](truth.md). `if` returns the value of the branch it takes.

```lisp
(if (> 2 1) "yes" "no")
;=> "yes"
(if false "yes")
;=> nil
```

## when and unless

`when` runs its body if the test is true, and `unless` if it's false. They have no else, and the body can have several
expressions. They return `nil` when the body doesn't run.

```lisp
(when (> 2 1)
  (System.Console:WriteLine "checking")
  "done")
;out> checking
;=> "done"
```

`do` groups several expressions into one and returns the last value. Use it in a branch of `if`.

## cond and case

`cond` tries tests in order, and returns `nil` if none is true. Write `:else` as the last test for the other cases.

```lisp
(defn size [n]
  (cond (< n 10) "small"
        (< n 100) "medium"
        :else "large"))

(map size (list 5 50 500))
;=> ("small" "medium" "large")
```

`case` compares a value with constants. A list of constants matches any of them, and a final expression on its own is
the default. Without a default, a value that matches nothing is an error.

```lisp
(defn describe [(n :type Integer)] :returns String
  (case n
    0 "none"
    (1 2) "a few"
    "many"))

(map describe (list 0 2 9))
;=> ("none" "a few" "many")
(case 9 0 "none")
;error> no clause matches 9
```

The constants aren't evaluated, so a name is compared as a symbol. A .NET member, such as `System.DayOfWeek:Monday`, is
the exception: it stands for its value. The value has to be of the same type as the constant, so `1.0` doesn't match
`1`.

To choose by the shape of a value, and name its parts, use [pattern matching](pattern-matching.md).

## and, or

`and` and `or` take `true` and `false`, and stop as soon as the answer is known.

```lisp
(or false true)
;=> true
(and true false)
;=> false
(and false (= (/ 1 0) 1))
;=> false
```

## Naming a value you test

`if-let` and `when-let` name a value and run their code unless it is `nil`. A `false` value is bound like any other.

```lisp
(defn first-big [(numbers :type (List Integer))]
  (if-let [n (some (fn [x] (if (> x 10) x nil)) numbers)]
    n
    "none"))

(first-big (list 3 30 4))
;=> 30
(first-big (list 1 2))
;=> "none"
```
