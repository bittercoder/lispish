(needs control errors lists numbers)

; The functions here say what they need of an argument in their own name, as what they are made of would otherwise
; complain of first or empty?, which the program did not call.
(defn %collection-hint [x]
  (when (instance? (typeof System.String) x) "A string is not a collection of characters. (.ToCharArray text) gives them."))

; A .NET collection is enumerated again by every call to empty?, first and rest, which loses or repeats the items of
; one that can only be read once. What walks a collection with those calls reads it through this, which enumerates it
; once and remembers what it gave.
(defgeneric cached-seq [coll]
  "Gives coll as a sequence that walks it once and remembers what it gave, so that a .NET collection that can be read only once is safe to walk with first and rest.")

(defmethod cached-seq [coll] coll)

(defmethod cached-seq [(coll enumerable)] (drop 0 coll))

(defn last
  "The last item of coll, or nil if there are none."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (let [items (cached-seq coll)]
    (cond (empty? items) nil
          (empty? (rest items)) (first items)
          :else (%last (rest items)))))

(defn %last [items]
  (if (empty? (rest items)) (first items) (%last (rest items))))

(defn some
  "The first value other than nil and false that pred gives for an item of coll, or nil if there is none."
  [pred coll]
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%some pred (cached-seq coll)))

(defn %some [pred items]
  (if (empty? items)
      nil
      (let [found (pred (first items))]
        (if (or (equals found nil) (equals found false))
            (%some pred (rest items))
            found))))

(defn any?
  "True if pred is true of an item of coll, and false if there is none."
  [pred coll]
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%any? pred (cached-seq coll)))

(defn %any? [pred items]
  (cond (empty? items) false
        (%answer "any?" (pred (first items))) true
        :else (%any? pred (rest items))))

(defn every?
  "True if pred is true of every item of coll, as it is of none."
  [pred coll]
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%every? pred (cached-seq coll)))

(defn %every? [pred items]
  (cond (empty? items) true
        (%answer "every?" (pred (first items))) (%every? pred (rest items))
        :else false))

; (reduce f items) or (reduce f initial items) folds the items into one value: f is given the total so far and the next
; item. Without an initial value the first item is the start, and no items at all give nil.
(defn reduce
  "Folds the items into one value: f is given the total so far and the next item. Without an initial value the first item is the start, and no items give nil."
  [f x & more]
  (unless (or (empty? more) (empty? (rest more)))
    (%too-many "reduce" "(reduce f items) or (reduce f initial items)"))
  (check-arg f (%function? f) "a function")
  (if (empty? more)
      (check-arg x (%seqable? x) "a collection" :hint (%collection-hint x))
      (check-arg more (%seqable? (first more)) "a collection" :hint (%collection-hint (first more))))
  (let [loop (fn [total items]
               (if (empty? items) total (loop (f total (first items)) (rest items))))]
    (if (empty? more)
        (let [items (cached-seq x)]
          (if (empty? items) nil (loop (first items) (rest items))))
        (loop x (cached-seq (first more))))))

; (range), (range end), (range start end) or (range start end step): numbers counting up, or down for a negative
; step, stopping before end. With no end it never stops, so take what is needed.
(defn range
  "Numbers counting up, or down for a negative step, stopping before end: (range), (range end), (range start end) or (range start end step). With no end it never stops, so take what is needed."
  [& bounds]
  (when (> (.Count bounds) 3)
    (%too-many "range" "(range), (range end), (range start end) or (range start end step)"))
  (%check-each bounds n (number? n) "a number")
  (let [count (.Count bounds)
        start (if (< count 2) 0 (first bounds))
        end (cond (= count 0) nil
                  (= count 1) (first bounds)
                  :else (second bounds))
        step (if (< count 3) 1 (first (rest (rest bounds))))
        walk (fn [n]
               (lazy-seq
                (when (or (equals end nil) (if (neg? step) (> n end) (< n end)))
                  (cons n (walk (+ n step))))))]
    (walk start)))

; The items of each collection in turn. It is lazy, so the collections after the first are not read until they are
; reached.
(defn concat
  "The items of each collection in turn. It is lazy, so the collections after the first are not read until they are reached."
  [& colls]
  (%check-each colls c (%seqable? c) "a collection" :hint (%collection-hint c))
  (%concat colls))

(defn %concat [colls]
  (lazy-seq
   (if (empty? colls)
       nil
       (let [items (cached-seq (first colls))]
         (if (empty? items)
             (%concat (rest colls))
             (cons (first items) (%concat (cons (rest items) (rest colls)))))))))

; The traditional name.
(def append concat)

; How many items: nil has none, and a string has its characters.
(defgeneric count [x]
  "How many items x has: nil has none, and a string has its characters.")

(defmethod count [x]
  (check-on-error x (some? (as System.Collections.IEnumerable x)) "a collection" (System.Linq.Enumerable:Count x)))

(defmethod count [(x nil)] 0)

(defmethod count [(x frame)] (%frame-height x))

(defmethod count [(x string)] (.Length x))

(defmethod count [(x list)] (.Count x))

(defmethod count [(x lazy-seq)]
  (let [loop (fn [items n] (if (empty? items) n (loop (rest items) (+ n 1))))]
    (loop x 0)))

(defmethod count [(x enumerable)] (.Count x))

(defgeneric nested? [x]
  "Whether flatten goes into x, which it does for lists, vectors and lazy sequences, but not sets, maps, strings or .NET collections.")

(defmethod nested? [x] false)

(defmethod nested? [(x list)] true)

(defmethod nested? [(x lazy-seq)] true)

(defmethod nested? [(x vector)] true)

(defn flatten
  "The items of the lists and vectors inside coll, at any depth, in order. Sets, maps, strings and .NET collections are not looked into."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%flatten coll))

(defn %flatten [coll]
  (lazy-seq
   (let [items (cached-seq coll)]
     (if (empty? items)
         nil
         (let [x (first items)]
           (if (nested? x)
               (concat (%flatten x) (%flatten (rest items)))
               (cons x (%flatten (rest items)))))))))

(defn reverse
  "A list of the items of coll in the opposite order."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (let [loop (fn [items done]
               (if (empty? items) done (loop (rest items) (cons (first items) done))))]
    (loop (cached-seq coll) (list))))

;  Clojure writes (nth coll index). The index may also be written first.
(defn nth
  "The item of coll at an index, counting from 0, or else not-found, which is nil if not given. The index may also be written before coll."
  [coll index &optional not-found]
  (if (integer? coll)
      (do (check-arg index (%indexable? index) "a collection"
                     :hint (if (integer? index) "nth takes a collection and an index, as in (nth [10 20] 0)." (%collection-hint index)))
        (%nth index coll not-found))
      (do (check-arg coll (%indexable? coll) "a collection" :hint (%collection-hint coll))
        (check-arg index (integer? index) "an index, which is an Integer")
        (%nth coll index not-found))))

(defn %indexable? [x] (or (%seqable? x) (%string? x)))

(defn %nth [coll index not-found]
  (cond (neg? index) not-found
        (or (vector? coll) (%string? coll)) (%at coll index not-found)
        :else (let [tail (drop index coll)]
                (if (empty? tail) not-found (first tail)))))

; An item of a vector or string, whose length is known.
(defn %at [coll index not-found]
  (if (and (integer? index) (>= index 0) (< index (count coll)))
      (if (vector? coll) (coll index) (.Chars coll index))
      not-found))

(defn remove
  "A lazy sequence of the items of coll for which pred is not true."
  [pred coll]
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (filter (fn [x] (not (%answer "remove" (pred x)))) coll))

(defn mapcat
  "The items of the collections that f gives for the items of coll, one after another. With more colls, f is given one item from each."
  [f coll & colls]
  (check-arg f (%function? f) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%check-each colls c (%seqable? c) "a collection" :hint (%collection-hint c))
  (%for-each (fn [items] (%mapcat-part f (apply f items)))
             (apply map (fn [& items] items) coll colls)))

; The items of what f gives for each item, one after another. Each item costs one link, however many parts there have
; been, and a part that is :%stop ends the sequence, as for's :while asks.
(defn %for-each [f items]
  (lazy-seq (%for-from f items)))

(defn %for-from [f items]
  (if (empty? items)
      '()
      (let [part (f (first items))]
        (cond (equals part :%stop) '()
              (empty? part) (%for-from f (rest items))
              :else (%for-emit (cached-seq part) f (rest items))))))

(defn %for-emit [part f items]
  (cons (first part)
        (lazy-seq (if (empty? (rest part))
                      (%for-from f items)
                      (%for-emit (rest part) f items)))))

(defn %mapcat-part [f part]
  (if (%seqable? part)
      part
      (raise-error (str "mapcat: the function has to give a collection, and it gave " (pr-str part))
                   :title "Bad argument" :label "the function given to mapcat returned a value that is not a collection"
                   :hint "To give one item for each, use map.")))

(defn vec
  "A vector of the items of coll."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (if (vector? coll) coll (apply vector coll)))

(defn take-while
  "A lazy sequence of the items of coll up to the first for which pred is not true."
  [pred coll]
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%take-while pred (cached-seq coll)))

(defn %take-while [pred items]
  (lazy-seq
   (when (and (not (empty? items)) (%answer "take-while" (pred (first items))))
     (cons (first items) (%take-while pred (rest items))))))

(defn distinct
  "A lazy sequence of the items of coll without the ones that came before."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%distinct #{} (cached-seq coll)))

(defn %distinct [seen items]
  (lazy-seq (%distinct-from seen items)))

; Passing over an item already seen is a tail call, so a long run of them takes no stack.
(defn %distinct-from [seen items]
  (cond (empty? items) '()
        (%map-has? seen (first items)) (%distinct-from seen (rest items))
        :else (cons (first items) (%distinct (conj seen (first items)) (rest items)))))

; What the patterns of let and of parameters are written out as.
(defn %pattern-sequence [value]
  (if (%indexable? value)
      (if (or (vector? value) (%string? value)) value (cached-seq value))
      (raise-error (str "cannot take apart " (pr-str value) " as a sequence")
                   :title "Value that does not fit the pattern" :label "this pattern takes a sequence apart"
                   :hint "A vector pattern takes a list, a vector, another sequence, a string or nil.")))

(defn %pattern-map [value]
  (if (or (equals value nil) (hash-map? value) (%record? value) (%dictionary? value))
      value
      (raise-error (str "cannot take apart " (pr-str value) " as a map")
                   :title "Value that does not fit the pattern" :label "this pattern takes a map apart"
                   :hint "A map pattern takes a map, a .NET dictionary or nil.")))

(defn %pattern-item [value index] (%nth value index nil))

(defn %pattern-rest [value from]
  (let [left (drop from value)]
    (if (empty? left) nil left)))

; The arguments after & as a map, for a function that takes :name value pairs.
(defn %pattern-options [pairs]
  (if (equals pairs nil) {} (apply hash-map pairs)))

(defn %pattern-get [value key fallback]
  (cond (equals value nil) fallback
        (hash-map? value) (get value key fallback)
        (%record? value) (do (%pattern-field-key key) (key value fallback))
        :else (get value key fallback)))

; As %pattern-get, where no default is written, so that a name that is no field of a record is an error.
(defn %pattern-need [value key]
  (cond (equals value nil) nil
        (hash-map? value) (get value key nil)
        (%record? value) (do (%pattern-field-key key) (key value))
        :else (get value key nil)))

(defn %pattern-field-key [key]
  (unless (keyword? key)
    (raise-error (str "a record's fields are read by keyword, not " (pr-str key))
                 :title "Value that does not fit the pattern" :label "this pattern takes a record apart"
                 :hint "Name the fields with :keys, as in {:keys [title]}.")))
