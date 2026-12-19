(needs format-cl)

;   (format "{0} owes {1:N2}" name total)
;   (format culture "{0} owes {1:N2}" name total)
; The culture is the invariant one, as for the other ways of formatting, unless one comes first.
(define (%format-provider? x) (not (equals (as System.IFormatProvider x) nil)))

(define (%format-with culture control args)
  ; .NET takes a single null to be no arguments at all, so nil is given as the empty text it would show as
  (apply System.String:Format culture control (map (lambda (x) (if (equals x nil) "" x)) args)))

; A destination of nil or true in place of the control string, as in (format nil "~a" x), is cl-format: the text, or
; written to the console with nil given back.
(define (format control & args)
  "Formats with .NET String.Format, as (format \"{0} owes {1:N2}\" name total), in the invariant culture unless a culture comes first. A destination of nil or true in place of the control string is cl-format: the text, or written to the console."
  (if (or (equals control nil) (equals control true))
      (if control
          (do (apply cl-format control args) nil)
          (apply cl-format control args))
      (if (%format-provider? control)
          (%format-with control (first args) (rest args))
          (%format-with System.Globalization.CultureInfo:InvariantCulture control args))))

(define (%format-in culture control & args)
  (unless (%format-provider? culture) (%format-fail "$: :culture needs a culture, got " (pr-str culture)))
  (%format-with culture control args))

; What comes before the template: (bindings culture), where culture is a list of one expression or of none.
(define (%interpolation-options options bindings culture)
  (if (empty? options)
      (list bindings culture)
      (let (option (first options))
        (cond (and (equals option :culture) (not (empty? (rest options))))
              (%interpolation-options (rest (rest options)) bindings (list (second options)))
              (and (list? option) (equals (.Count (drop 0 option)) 2) (symbol? (first option)))
              (%interpolation-options (rest options) `(,@bindings ,@option) culture)
              :else (%format-fail "$: expected (name value) or :culture, got " (pr-str option))))))

(defmacro $ (& parts)
  "Formats a string template with expressions in its braces, as C# $\"...\" does: ($ \"{name} has {(+ n 1)} new\"). Bindings and :culture may come before the template."
  (when (empty? parts) (%format-fail "$ needs a template"))
  (let (backwards (reverse parts)
        template (first backwards))
    (unless (string? template) (%format-fail "$: the template must be a string, got " (pr-str template)))
    (let (options (%interpolation-options (reverse (rest backwards)) (list) (list))
          read (%read-interpolation template)
          call (if (empty? (second options))
                   `(format ,@read)
                   `(%format-in ,@(second options) ,@read)))
      (if (empty? (first options)) call `(let ,(first options) ,call)))))
