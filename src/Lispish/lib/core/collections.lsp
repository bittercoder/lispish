(needs logic)

; These work on the .NET collections that dict and hash-set make, and on others like them. nil counts as empty.

; Some dictionaries, such as ExpandoObject, have their members only through the interface, so they are read through it.
; The cast has to be written where the member is used, as it does not last through a function's result.

; A list, vector or string is read by index, with nth, so has? and get turn it away by name.
(defgeneric %sequence-or-string? [x])
(defmethod %sequence-or-string? [x] (vector? x))
(defmethod %sequence-or-string? [(x list)] true)
(defmethod %sequence-or-string? [(x lazy-seq)] true)
(defmethod %sequence-or-string? [(x string)] true)

; Whether a dictionary has the key, or a set the item. nil is never a key.
(defn has?
  "True if a dictionary has the key, or a set the item. nil is never a key."
  [coll x] :returns Boolean
  (%assume Boolean
           (cond (equals coll nil) false
                 (or (hash-map? coll) (set? coll)) (%map-has? coll x)
                 (%sequence-or-string? coll) (raise-error nil :blame coll :expected "a dictionary or set")
                 (some? (as System.Collections.Generic.IDictionary<string,object> coll))
                 (and (not (equals x nil)) (.ContainsKey (as System.Collections.Generic.IDictionary<string,object> coll) x))
                 (some? (.GetMethod (.GetType coll) "ContainsKey"))
                 (and (not (equals x nil))
                      (check-on-error x (%dictionary-takes? coll 0 x) (%dictionary-wants coll 0) (.ContainsKey coll x)))
                 ; A set, or a dictionary such as OrderedDictionary.
                 :else (check-on-error coll (some? (as System.Collections.IEnumerable coll)) "a dictionary or set"
                                       (.Contains coll x)))))

; Whether a .NET object is read by key.
(defn %dictionary? [x] :returns Boolean
  (or (some? (as System.Collections.IDictionary x))
      (some? (as System.Collections.Generic.IDictionary<string,object> x))
      (some? (.GetMethod (.GetType x) "ContainsKey"))))

; Which kind of mutable collection a .NET object is, or nil, for the error when one is called.
(defn %mutable-kind [x] :returns (or String nil)
  (cond (%dictionary? x) "dictionary"
        (some? (.GetMethod (.GetType x) "IsSubsetOf")) "set"))

; A .NET set or list has Contains, as some dictionaries do, so get turns them away.
(defn %set-or-list? [x] :returns Boolean (some? (%keyless x)))

; The value for a key, or else the default, which is nil if none is given. A vector or string is read by index.
(defn get
  "The value for a key in a dictionary, at an index of a vector or string, or in a set the item itself; else the default, which is nil if none is given."
  [dictionary key &optional default] :returns Any
  (cond (hash-map? dictionary) (%map-get dictionary key default)
        (or (vector? dictionary) (%string? dictionary)) (%at dictionary key default)
        (set? dictionary) (if (%map-has? dictionary key) key default)
        (or (%sequence-or-string? dictionary) (%set-or-list? dictionary))
        (raise-error nil :blame dictionary :expected "a dictionary"
                     :hint (if (or (%sequence-or-string? dictionary) (some? (as System.Collections.IList dictionary)))
                               "To read an item by its position, use nth."
                               "To ask whether a .NET set holds an item, use has?."))
        (check-on-error dictionary (some? (as System.Collections.IEnumerable dictionary)) "a dictionary"
                        (check-on-error key (%dictionary-takes? dictionary 0 key) (%dictionary-wants dictionary 0)
                                        (has? dictionary key)))
        (if (some? (as System.Collections.Generic.IDictionary<string,object> dictionary))
            (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key)
            (.Item dictionary key))
        :else default))

; Adds the key or replaces its value, and gives back the value.
(defn put!
  "Adds the key to a dictionary or replaces its value, and gives back the value."
  [dictionary key value] :returns Any
  (when (equals key nil) (raise-error nil :blame key :expected "a key other than nil"))
  (if (some? (as System.Collections.Generic.IDictionary<string,object> dictionary))
      (set! (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key) value)
      (check-on-error dictionary (some? (as System.Collections.IEnumerable dictionary)) "a dictionary"
                      (check-on-error key (%dictionary-takes? dictionary 0 key) (%dictionary-wants dictionary 0)
                                      (check-on-error value (%dictionary-takes? dictionary 1 value)
                                                      (%dictionary-wants dictionary 1)
                                                      (do
                                                        (when-let [[wanted hint] (%kept-refusal dictionary 0 key)]
                                                          (raise-error nil :blame key :expected (str "a key of type " wanted) :hint hint))
                                                        (when-let [[wanted hint] (%kept-refusal dictionary 1 value)]
                                                          (raise-error nil :blame value :expected (str "a value of type " wanted) :hint hint))
                                                        (set! (.Item dictionary key) value))))))
  value)
