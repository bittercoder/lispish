(needs logic)

; These work on the .NET collections that dict and hash-set make, and on others like them. nil counts as empty.

; Some dictionaries, such as ExpandoObject, have their members only through the interface, so they are read through it.
; The cast has to be written where the member is used, as it does not last through a function's result.

; A list, vector or string is read by index, with nth, so has? and get turn it away by name.
(defgeneric %sequence-or-string? (x))
(defmethod %sequence-or-string? (x) (vector? x))
(defmethod %sequence-or-string? ((x list)) true)
(defmethod %sequence-or-string? ((x lazy-seq)) true)
(defmethod %sequence-or-string? ((x string)) true)

; Whether a dictionary has the key, or a set the item. nil is never a key.
(define (has? coll x)
  "True if a dictionary has the key, or a set the item. nil is never a key."
  (cond (equals coll nil) false
        (or (hash-map? coll) (set? coll)) (%map-has? coll x)
        (%sequence-or-string? coll) (raise-error nil :blame coll :expected "a dictionary or set")
        (as System.Collections.Generic.IDictionary<string,object> coll)
        (and (not (equals x nil)) (.ContainsKey (as System.Collections.Generic.IDictionary<string,object> coll) x))
        (.GetMethod (.GetType coll) "ContainsKey") (and (not (equals x nil)) (.ContainsKey coll x))
        ; A set, or a dictionary such as OrderedDictionary.
        :else (check-on-error coll (as System.Collections.IEnumerable coll) "a dictionary or set"
                              (.Contains coll x))))

; A .NET set or list has Contains, as some dictionaries do, so get turns them away. OrderedDictionary<K,V> is a list too.
(define (%set-or-list? x)
  (and (as System.Collections.IEnumerable x)
       (not (.GetMethod (.GetType x) "ContainsKey"))
       (or (as System.Collections.IList x) (.GetMethod (.GetType x) "IsSubsetOf"))))

; The value for a key, or else the default, which is nil if none is given.
(define (get dictionary key &optional default)
  "The value for a key in a dictionary, or else the default, which is nil if none is given."
  (cond (hash-map? dictionary) (%map-get dictionary key default)
        (or (%sequence-or-string? dictionary) (set? dictionary) (%set-or-list? dictionary))
        (raise-error nil :blame dictionary :expected "a dictionary")
        (check-on-error dictionary (as System.Collections.IEnumerable dictionary) "a dictionary"
                        (has? dictionary key))
        (if (as System.Collections.Generic.IDictionary<string,object> dictionary)
            (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key)
            (.Item dictionary key))
        :else default))

; Adds the key or replaces its value, and gives back the value.
(define (put! dictionary key value)
  "Adds the key to a dictionary or replaces its value, and gives back the value."
  (when (equals key nil) (raise-error nil :blame key :expected "a key other than nil"))
  (if (as System.Collections.Generic.IDictionary<string,object> dictionary)
      (set! (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key) value)
      (check-on-error dictionary (as System.Collections.IEnumerable dictionary) "a dictionary"
                      (set! (.Item dictionary key) value)))
  value)
