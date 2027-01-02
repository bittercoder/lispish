; Unions: a value that is exactly one of a fixed set of cases. See site/unions.md.

; Cases with fields. Each case is a record, and match takes one apart. A match that leaves a case out is an error.
(defunion shape
  (circle (radius :type Integer))
  (rect (width :type Integer) (height :type Integer))
  (dot))

(defn area [(s :type shape)] :returns Integer
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

; A result that is either a value or the reason for there not being one.
(defunion result
  (ok value)
  (failure (reason :type String)))

(defn parse-age [(text :type String)] :returns result
  (try (ok (int:Parse text))
    (catch System.FormatException e (failure (str text " is not a number")))))

(defn describe [(r :type result)] :returns String
  (match r
    (ok age) (str "age " age)
    (failure why) why))

; A union of types that already exist, as C# 15's union makes. It needs .NET 11, and C# code can use it too.
(defunion IntOrText long string)

(defn size [(u :type IntOrText)] :returns Integer
  (match u
    (long n) n
    (string s) (count (expect String s))))

; Any value can be matched by its type, as typecase does in Common Lisp.
(defn kind [x]
  (match x
    (long n) "a whole number"
    (string s) "text"
    nil "nothing"
    :else "something else"))

; A union can be a struct, as C#'s is, and have members of its own. It keeps a whole number as one, without boxing it.
(defunion Amount :struct long double
  (:members
   (method Describe [this] string
     (match this
       (long n) (str n " whole")
       (double d) (str d " fractional")))))

; A closed class has the subclasses that are defined with it, and match checks them as it does the cases of a union.
(defclass Vehicle (:closed))
(defclass Car (:extends Vehicle))
(defclass Bike (:extends Vehicle))

(defn wheels [v]
  (match v
    (Car c) 4
    (Bike b) 2))

(list (area (circle 2))
      (area (rect 3 4))
      (describe (parse-age "42"))
      (describe (parse-age "x"))
      (size (new IntOrText 5))
      (size (new IntOrText "abc"))
      (kind 7)
      (kind nil)
      (kind 1.5)
      (.Describe (new Amount 3))
      (.Describe (new Amount 1.5))
      (wheels (new Car))
      (wheels (new Bike)))
