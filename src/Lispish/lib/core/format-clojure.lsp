(needs binding strings)

(defn %format-fail [& parts] (throw (new System.FormatException (apply str parts))))

; x shown with a .NET format string, the same way wherever the program runs
(defgeneric net-format [spec x]
  "Shows x with a .NET format string such as N2, the same way wherever the program runs. Add a method for a type of your own.")

(defmethod net-format [spec x]
  (System.String:Format System.Globalization.CultureInfo:InvariantCulture (str "{0:" spec "}") x))

(defmethod net-format [spec (x ratio)] (net-format spec (double x)))

(defn %needs-integer [name x] :returns Any
  (if (integer? x) x (%format-fail "cj-format: " name " needs an integer, got " (pr-str x))))

(defn %needs-number [name x] :returns Any
  (if (number? x) x (%format-fail "cj-format: " name " needs a number, got " (pr-str x))))

; The digits of a number that is not negative, in a radix up to 16, in front of those already found. Written here
; because .NET has no octal or binary for a BigInteger, and writes a large one in hex with a 0 in front.
(defn %radix-digits [(n :type Integer) (radix :type Integer) digits] :returns String
  (let [found (str (.Substring "0123456789abcdef" (rem n radix) 1) digits)]
    (if (< n radix) found (%radix-digits (quot n radix) radix found))))

; x in the radix, with a - in front of a negative one.
(defn %signed-radix [(x :type Integer) (radix :type Integer)] :returns String
  (if (< x 0)
      (str "-" (%radix-digits (- 0 x) radix ""))
      (%radix-digits x radix "")))

; %x and %o, as Java writes them: a negative number that fits a long shows as its two's complement.
(defn %java-radix [(x :type Integer) (radix :type Integer)] :returns String
  (%assume String
           (if (and (< x 0) (>= x System.Int64:MinValue))
               (if (equals radix 16)
                   (net-format "x" (cast System.Int64 x))
                   (System.Convert:ToString (cast System.Int64 x) radix))
               (%signed-radix x radix))))

; What a directive makes of its argument, before it is padded.
(defn %format-value [conversion commas precision x] :returns String
  (%assume String
           (case conversion
             "s" (let [text (if (equals x nil) "nil" (str x))]
                   (if (some? precision) (.Substring text 0 (System.Math:Min (.Length text) precision)) text))
             "S" (.ToUpperInvariant (%format-value "s" commas precision x))
             "c" (str x)
             "d" (net-format (if commas "N0" "D") (%needs-integer "%d" x))
             "x" (%java-radix (expect Integer (%needs-integer "%x" x)) 16)
             "X" (.ToUpperInvariant (%java-radix (expect Integer (%needs-integer "%X" x)) 16))
             "o" (%java-radix (expect Integer (%needs-integer "%o" x)) 8)
             "b" (if (not (or (equals x nil) (equals x false))) "true" "false")
             "f" (net-format (str (if commas "N" "F") (?? precision 6)) (%needs-number "%f" x))
             "e" (net-format (str "0." (.PadLeft "" (?? precision 6) \0) "e+00") (%needs-number "%e" x))
             (%format-fail "cj-format: unknown directive %" conversion))))

; One directive, such as "%-8.2f". Returns what it writes and the arguments it has left.
(defn %format-directive [directive (args :type (or Seq nil)) control] :returns (or Seq nil)
  (%assume (or Seq nil)
           (let [match (System.Text.RegularExpressions.Regex:Match directive "^%([-+0,]*)(\\d*)(?:\\.(\\d+))?([A-Za-z%])$")
                 group (fn [(n :type Integer)] (.Value (first (drop n (.Groups match)))))]
             (cond (not (.Success match)) (%format-fail "cj-format: incomplete directive in " (pr-str control))
                   (equals (group 4) "%") (list "%" args)
                   (equals (group 4) "n") (list "\n" args)
                   (empty? args) (%format-fail "cj-format: not enough arguments for " (pr-str control))
                   :else
                   (let [flag? (fn [flag] (.Contains (group 1) flag))
                         width (if (equals (group 2) "") 0 (System.Int32:Parse (group 2)))
                         precision (if (equals (group 3) "") nil (System.Int32:Parse (group 3)))
                         value (%format-value (group 4) (flag? ",") precision (first args))
                         signed (if (and (flag? "+") (not (.StartsWith value "-"))) (str "+" value) value)]
                     (list (cond (flag? "-") (pad-right width signed)
                                 (flag? "0") (zero-pad width signed)
                                 :else (pad-left width signed))
                           (rest args)))))))

; Splitting on the directives leaves them at the odd places, between the text to keep.
(defn %format-pieces [(pieces :type (or Seq nil)) (args :type (or Seq nil)) out control] :returns String
  (%assume String
           (let [text (first pieces)]
             (when (.Contains text "%") (%format-fail "cj-format: incomplete directive in " (pr-str control)))
             (.Append out text)
             (if (empty? (rest pieces))
                 (.ToString out)
                 (let [done (%format-directive (second pieces) args control)]
                   (.Append out (first done))
                   (%format-pieces (rest (rest pieces)) (expect (or Seq nil) (second done)) out control))))))

; (cj-format "%s is %d" name age)
(defn cj-format
  "Formats the arguments with Clojure-style % directives, such as (cj-format \"%s is %d\" name age)."
  [control & args] :returns String
  (%format-pieces (drop 0 (expect (or Seq nil) (System.Text.RegularExpressions.Regex:Split control "(%[-+0,]*\\d*(?:\\.\\d+)?[A-Za-z%])")))
                  args
                  (new System.Text.StringBuilder)
                  control))
