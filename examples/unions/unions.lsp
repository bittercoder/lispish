; Unions: a value that is exactly one of a fixed set of cases. See site/unions.md.

; Cases with fields. Each case is a record, and match takes one apart. A match that leaves a case out is an error.
(defunion shape
  (circle radius)
  (rect width height)
  (dot))

(define (area s)
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

; A result that is either a value or the reason for there not being one.
(defunion result
  (ok value)
  (failure reason))

(define (parse-age text)
  (try (ok (int:Parse text))
    (catch System.FormatException e (failure (str text " is not a number")))))

(define (describe r)
  (match r
    (ok age) (str "age " age)
    (failure why) why))

; A union of types that already exist, as C# 15's union makes. It needs .NET 11, and C# code can use it too.
(defunion IntOrText long string)

(define (size u)
  (match u
    (long n) n
    (string s) (count s)))

; Any value can be matched by its type, as typecase does in Common Lisp.
(define (kind x)
  (match x
    (long n) "a whole number"
    (string s) "text"
    nil "nothing"
    :else "something else"))

(list (area (circle 2))
      (area (rect 3 4))
      (describe (parse-age "42"))
      (describe (parse-age "x"))
      (size (new IntOrText 5))
      (size (new IntOrText "abc"))
      (kind 7)
      (kind nil)
      (kind 1.5))
