; How str shows a value. Add a method to say how one of your own types is shown:
; (defmethod to-str ((p point)) ...)
(defgeneric to-str (x)
  "How str shows x. Add a method to say how a type of your own is shown.")

; A .NET collection, whose own text is only its type's name, is shown with what it holds.
(defmethod to-str (x) (or (%collection-text x) (System.String:Concat "" x)))

(defmethod to-str ((x nil)) "")

(defmethod to-str ((x boolean)) (if x "true" "false"))

(defmethod to-str ((x list)) (pr-str x))

(defmethod to-str ((x lazy-seq)) (pr-str x))

; numbers are written the same way wherever the program runs
(defmethod to-str ((x float)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))

(defmethod to-str ((x double)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))

(defmethod to-str ((x decimal)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))

; The values as text, one after another. nil adds nothing.
(define (str & xs)
  "The values as text, one after another. nil adds nothing."
  (System.String:Join "" (map to-str xs)))

; (join coll) or (join separator coll).
(define (join x & more)
  "The items of coll as text: (join coll), or (join separator coll) with the separator between each."
  (unless (or (empty? more) (empty? (rest more))) (%too-many "join" "(join coll) or (join separator coll)"))
  (if (empty? more)
      (check-arg x (%seqable? x) "a collection" :hint (%collection-hint x))
      (check-arg more (%seqable? (first more)) "a collection" :hint (%collection-hint (first more))))
  (if (empty? more)
      (System.String:Join "" (map to-str x))
      (System.String:Join (to-str x) (map to-str (first more)))))

; print and println write their arguments with a space between each, and nil as nil.
(define (%spaced xs) (join " " (map (lambda (x) (if (equals x nil) "nil" x)) xs)))

; Padding to a width. The character to pad with is a space unless one is given.
(define (pad-left width x &optional (fill #\space))
  "x as text, padded on the left to the width. The character to pad with is a space unless one is given."
  (unless (and (integer? width) (>= width 0))
    (raise-error nil :blame width :expected "a width, which is an Integer, 0 or more"))
  (.PadLeft (str x) width fill))

(define (pad-right width x &optional (fill #\space))
  "x as text, padded on the right to the width. The character to pad with is a space unless one is given."
  (unless (and (integer? width) (>= width 0))
    (raise-error nil :blame width :expected "a width, which is an Integer, 0 or more"))
  (.PadRight (str x) width fill))

; Where the space cannot be even, the extra is on the right.
(define (center width x &optional (fill #\space))
  "x as text, padded on both sides to the width. Where the space cannot be even, the extra is on the right."
  (unless (and (integer? width) (>= width 0))
    (raise-error nil :blame width :expected "a width, which is an Integer, 0 or more"))
  (let (text (str x)
        length (.Length text)
        left (System.Convert:ToInt32 (System.Math:Floor (double (/ (+ width length) 2)))))
    (pad-right width (pad-left left text fill) fill)))

; A number padded with zeros keeps its sign in front of them.
(define (zero-pad width text)
  "The text padded with zeros on the left to the width, which keep its sign in front of them."
  (if (or (.StartsWith text "-") (.StartsWith text "+"))
      (str (.Substring text 0 1) (pad-left (- width 1) (.Substring text 1) #\0))
      (pad-left width text #\0)))

(define (title-case text)
  "The text with the first letter of each word in capitals and the rest lower case, in the invariant culture."
  (.ToTitleCase (.TextInfo System.Globalization.CultureInfo:InvariantCulture) (.ToLowerInvariant text)))
