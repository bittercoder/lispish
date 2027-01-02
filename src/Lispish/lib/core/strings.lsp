; How str shows a value. Add a method to say how one of your own types is shown:
; (defmethod to-str [(p point)] ...)
(defgeneric to-str [x]
  "How str shows x. Add a method to say how a type of your own is shown.")

; A .NET collection, whose own text is only its type's name, is shown with what it holds.
; .ToString on a record or a defenum's value is what C# shows, so str writes it as Lispish does.
(defmethod to-str [x] (if (%written-by-lispish? x) (pr-str x) (?? (%collection-text x) (System.String:Concat "" x))))

(defmethod to-str [(x nil)] "")

(defmethod to-str [(x boolean)] (if x "true" "false"))

(defmethod to-str [(x list)] (pr-str x))

(defmethod to-str [(x lazy-seq)] (pr-str x))

; numbers are written the same way wherever the program runs
; a double keeps its point, so that it reads as one and not as an integer
(defmethod to-str [(x double)] (pr-str x))

(defmethod to-str [(x float)] (.ToString x System.Globalization.CultureInfo:InvariantCulture))

(defmethod to-str [(x decimal)] (.ToString x System.Globalization.CultureInfo:InvariantCulture))

; The values as text, one after another. nil adds nothing.
(defn str
  "The values as text, one after another. nil adds nothing."
  [& xs]
  (System.String:Join "" (map to-str xs)))

; (join coll) or (join separator coll).
(defn join
  "The items of coll as text: (join coll), or (join separator coll) with the separator between each."
  [x & more]
  (unless (or (empty? more) (empty? (rest more))) (%too-many "join" "(join coll) or (join separator coll)"))
  (if (empty? more)
      (check-arg x (%seqable? x) "a collection" :hint (%collection-hint x))
      (check-arg more (%seqable? (first more)) "a collection" :hint (%collection-hint (first more))))
  (if (empty? more)
      (System.String:Join "" (map to-str (cached-seq x)))
      (System.String:Join (to-str x) (map to-str (cached-seq (first more))))))

; print and println write their arguments with a space between each, and nil as nil.
(defn %spaced [(xs :type (Seq Any))] (join " " (map (fn [x] (if (equals x nil) "nil" x)) xs)))

; Padding to a width. The character to pad with is a space unless one is given.
(defn pad-left
  "x as text, padded on the left to the width. The character to pad with is a space unless one is given."
  [width x &optional (fill \space)] :returns String
  (check-arg width (and (integer? width) (>= width 0)) "a width, which is an Integer, 0 or more")
  (.PadLeft (str x) width fill))

(defn pad-right
  "x as text, padded on the right to the width. The character to pad with is a space unless one is given."
  [width x &optional (fill \space)] :returns String
  (check-arg width (and (integer? width) (>= width 0)) "a width, which is an Integer, 0 or more")
  (.PadRight (str x) width fill))

; Where the space cannot be even, the extra is on the right.
(defn center
  "x as text, padded on both sides to the width. Where the space cannot be even, the extra is on the right. The character to pad with is a space unless one is given."
  [width x &optional (fill \space)] :returns String
  (check-arg width (and (integer? width) (>= width 0)) "a width, which is an Integer, 0 or more")
  (let [text (str x)
        length (count text)
        left (System.Convert:ToInt32 (System.Math:Floor (double (/ (+ width length) 2))))]
    (pad-right width (pad-left left text fill) fill)))

; A number padded with zeros keeps its sign in front of them.
(defn zero-pad
  "The text padded with zeros on the left to the width, which keep its sign in front of them."
  [width text] :returns String
  (check-arg width (and (integer? width) (>= width 0)) "a width, which is an Integer, 0 or more")
  (if (or (.StartsWith text "-") (.StartsWith text "+"))
      (str (.Substring text 0 1) (pad-left (- width 1) (.Substring text 1) \0))
      (pad-left width text \0)))

(defn title-case
  "The text with the first letter of each word in capitals and the rest lower case, in the invariant culture."
  [text] :returns String
  (.ToTitleCase (.TextInfo System.Globalization.CultureInfo:InvariantCulture) (.ToLowerInvariant text)))
