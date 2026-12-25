(needs errors lists types)

; The value of an option of deprecate, or nil. The options are keywords with a value after each.
(define (%deprecate-option options word)
  (cond (empty? options) nil
        (= (first options) word) (first (rest options))
        :else (%deprecate-option (rest (rest options)) word)))

(defmacro deprecate (name & options)
  "Marks a definition as deprecated, after it: (deprecate old :since \"0.2\" :use new). Using it warns, once when the program runs."
  (check-arg name (symbol? name) "the name of a definition"
             :hint "Write the name without quotes, as in (deprecate old-name :since \"0.2\").")
  ; A loop of its own, so that the option at fault is what is blamed.
  (let (check (lambda (left i)
                (unless (empty? left)
                  (let (word (first left))
                    (unless (or (= word :since) (= word :use))
                      (raise-error (str "deprecate has no " word " option") :title "Unknown option"
                                   :blame options :item i :label "not an option of deprecate"
                                   :hint "Its options are :since and :use."))
                    (when (empty? (rest left))
                      (raise-error (str "deprecate: " word " has no value") :title "Missing value"
                                   :blame options :item i :label "nothing follows this"
                                   :hint (str "Write the value after " word ".")))
                    (unless (or (= word :use) (string? (first (rest left))))
                      (raise-error (str "deprecate: :since is a version written as a string, not " (first (rest left)))
                                   :title "Not a version" :blame options :item (+ i 1) :label "not a string"
                                   :hint "Write it in quotes, as in :since \"0.2\"."))
                    (check (rest (rest left)) (+ i 2))))))
    (check options 0))
  (let (since (%deprecate-option options :since))
    (unless since
      (raise-error "deprecate needs :since, the version it was deprecated in" :title "Missing option"
                   :label "there is no :since here"
                   :hint (str "Write (deprecate " name " :since \"0.2\").")))
    `(do (set! ,name (%deprecated ',name ,name ,since ',(%deprecate-option options :use)))
       ',name)))
