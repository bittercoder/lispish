(needs format-cl)

;   (format "{0} owes {1:N2}" name total)
;   (format culture "{0} owes {1:N2}" name total)
; The culture is the invariant one, as for the other ways of formatting, unless one comes first.
(defn %format-provider? [x] (not (equals (as System.IFormatProvider x) nil)))

(defn %format-with [culture control (args :type (or Seq nil))] :returns String
  ; .NET takes a single null to be no arguments at all, so nil is given as the empty text it would show as
  (%assume String
           (try
             (apply System.String:Format culture control (map (fn [x] (if (equals x nil) "" x)) args))
             (catch System.FormatException e (%format-failed control (count args) e)))))

; A destination of nil or true in place of the control string, as in (format nil "~a" x), is cl-format: the text, or
; written to the console with nil given back. What args holds is for cl-format to check, so it is called as any function.
(defn format
  "Formats with .NET String.Format, as (format \"{0} owes {1:N2}\" name total), in the invariant culture unless a culture comes first. A destination of nil or true in place of the control string is cl-format: the text, or written to the console."
  [control & args] :returns (or String nil)
  (%assume (or String nil)
           (if (or (equals control nil) (equals control true))
               (if (some? control)
                   (do (apply (expect Function cl-format) control args) nil)
                   (apply (expect Function cl-format) control args))
               (if (%format-provider? control)
                   (%format-with control (first args) (rest args))
                   (%format-with System.Globalization.CultureInfo:InvariantCulture control args)))))

(defn %format-in [culture control & args] :returns String
  (unless (%format-provider? culture) (%format-fail "$: :culture needs a culture, got " (pr-str culture)))
  (%format-with culture control args))

(defn %interpolation-pairs [bindings] :returns nil
  (%assume nil
           (let [items (expect (or Seq nil) (%list-items bindings))]
             (when (= (mod (count items) 2) 1)
               (let [name (pr-str (first (reverse items)))]
                 (%syntax-error bindings "Missing value" (str "$: " name " has no value") (str name " is the last, with no value")
                                "Write a value after each name, as in ($ [name \"sam\"] \"Hello {name}\")."))))))

; What comes before the template: (bindings culture), where culture is a list of one expression or of none.
(defn %interpolation-options [(options :type (or Seq nil)) bindings culture] :returns (or Seq nil)
  (%assume (or Seq nil)
           (if (empty? options)
               (list bindings culture)
               (let [option (first options)]
                 (cond (and (equals option :culture) (not (empty? (rest options))))
                       (%interpolation-options (rest (rest options)) bindings (list (second options)))
                       (vector? option) (do (%interpolation-pairs option)
                                          (%interpolation-options (rest options) `(~@bindings ~@option) culture))
                       ; (name value), which is refused unless code built it
                       (and (list? option) (equals (.Count (drop 0 option)) 2) (symbol? (first option)))
                       (%interpolation-options (rest options) `(~@bindings ~@(%binding-list option "$")) culture)
                       :else (%syntax-error option "Bad binding" (str "$: expected [name value...] or :culture, got " (pr-str option))
                                            (if (equals option :culture) "no culture follows this" "this is not a vector of bindings")
                                            "Before the template, write [name value...] or :culture and a culture, as in ($ [n 1] \"{n}\")."))))))

; ($ template) formats the template, with expressions in the braces, as C#'s $"..." has:
;   ($ "{name} has {(+ n 1)} new")
;   ($ [name "sam" total 1234.5] "{name} owes {total,10:N2}")
;   ($ :culture culture "{total:N2}")
; The bindings are made in order, as by let. The template has to be written out, as the expressions in it are read
; when the code is expanded. A name followed by a colon is a name and a format, so write (do Math:PI) for a member.
(defmacro $ [& parts]
  "Formats a string template with expressions in its braces, as C# $\"...\" does: ($ \"{name} has {(+ n 1)} new\"). Bindings and :culture may come before the template."
  (when (empty? parts) (%format-fail "$ needs a template"))
  (let [backwards (reverse parts)
        template (first backwards)]
    (unless (string? template) (%format-fail "$: the template must be a string, got " (pr-str template)))
    (let [options (%interpolation-options (reverse (rest backwards)) (list) (list))
          read (%read-interpolation template)
          call (if (empty? (expect (or Seq nil) (second options)))
                   `(format ~@read)
                   `(%format-in ~@(expect (or Seq nil) (second options)) ~@read))]
      (if (empty? (expect (or Seq nil) (first options))) call `(let [~@(expect (or Seq nil) (first options))] ~call)))))
