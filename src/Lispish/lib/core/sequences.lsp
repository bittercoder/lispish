(needs control errors lists numbers)

; The functions here say what they need of an argument in their own name, as what they are made of would otherwise
; complain of first or empty?, which the program did not call.
(define (%collection-hint x)
  (when (instance? (typeof System.String) x) "A string is not a collection of characters. (.ToCharArray text) gives them."))

; A .NET collection is enumerated again by every call to empty?, first and rest, which loses or repeats the items of
; one that can only be read once. What walks a collection with those calls reads it through this, which enumerates it
; once and remembers what it gave.
(defgeneric cached-seq (coll)
  "Gives coll as a sequence that walks it once and remembers what it gave, so that a .NET collection that can be read only once is safe to walk with first and rest.")

(defmethod cached-seq (coll) coll)

(defmethod cached-seq ((coll enumerable)) (drop 0 coll))

(define (last coll)
  "The last item of coll, or nil if there are none."
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (let (items (cached-seq coll))
    (cond (empty? items) nil
          (empty? (rest items)) (first items)
          :else (%last (rest items)))))

(define (%last items)
  (if (empty? (rest items)) (first items) (%last (rest items))))

; The first true value that pred gives, or nil if there is none.
(define (some pred coll)
  "The first true value that pred gives for an item of coll, or nil if there is none."
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%some pred (cached-seq coll)))

(define (%some pred items)
  (if (empty? items)
      nil
      (or (pred (first items)) (%some pred (rest items)))))

(define (every? pred coll)
  "True if pred is true of every item of coll, as it is of none."
  (check-arg pred (%function? pred) "a function")
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%every? pred (cached-seq coll)))

(define (%every? pred items)
  (cond (empty? items) true
        (pred (first items)) (%every? pred (rest items))
        :else false))

; (reduce f items) or (reduce f initial items) folds the items into one value: f is given the total so far and the next
; item. Without an initial value the first item is the start, and no items at all give nil.
(define (reduce f x & more)
  "Folds the items into one value: f is given the total so far and the next item. Without an initial value the first item is the start, and no items give nil."
  (unless (or (empty? more) (empty? (rest more)))
    (%too-many "reduce" "(reduce f items) or (reduce f initial items)"))
  (check-arg f (%function? f) "a function")
  (if (empty? more)
      (check-arg x (%seqable? x) "a collection" :hint (%collection-hint x))
      (check-arg more (%seqable? (first more)) "a collection" :hint (%collection-hint (first more))))
  (let (loop (lambda (total items)
               (if (empty? items) total (loop (f total (first items)) (rest items)))))
    (if (empty? more)
        (let (items (cached-seq x))
          (if (empty? items) nil (loop (first items) (rest items))))
        (loop x (cached-seq (first more))))))

; (range), (range end), (range start end) or (range start end step): numbers counting up, or down for a negative
; step, stopping before end. With no end it never stops, so take what is needed.
(define (range & bounds)
  "Numbers counting up, or down for a negative step, stopping before end: (range), (range end), (range start end) or (range start end step). With no end it never stops, so take what is needed."
  (when (> (.Count bounds) 3)
    (%too-many "range" "(range), (range end), (range start end) or (range start end step)"))
  (%check-each bounds n (number? n) "a number")
  (let (count (.Count bounds)
        start (if (< count 2) 0 (first bounds))
        end (cond (= count 0) nil
                  (= count 1) (first bounds)
                  :else (second bounds))
        step (if (< count 3) 1 (first (rest (rest bounds))))
        walk (lambda (n)
               (lazy-seq
                (when (or (equals end nil) (if (neg? step) (> n end) (< n end)))
                  (cons n (walk (+ n step)))))))
    (walk start)))

; The items of each collection in turn. It is lazy, so the collections after the first are not read until they are
; reached.
(define (concat & colls)
  "The items of each collection in turn. It is lazy, so the collections after the first are not read until they are reached."
  (%check-each colls c (%seqable? c) "a collection" :hint (%collection-hint c))
  (%concat colls))

(define (%concat colls)
  (lazy-seq
   (if (empty? colls)
       nil
       (let (items (cached-seq (first colls)))
         (if (empty? items)
             (%concat (rest colls))
             (cons (first items) (%concat (cons (rest items) (rest colls)))))))))

; The traditional name.
(define append concat)

; How many items: nil has none, and a string has its characters.
(defgeneric count (x)
  "How many items x has: nil has none, and a string has its characters.")

(defmethod count (x)
  (check-on-error x (as System.Collections.IEnumerable x) "a collection" (System.Linq.Enumerable:Count x)))

(defmethod count ((x nil)) 0)

(defmethod count ((x frame)) (%frame-height x))

(defmethod count ((x string)) (.Length x))

(defmethod count ((x list)) (.Count x))

(defmethod count ((x lazy-seq))
  (let (loop (lambda (items n) (if (empty? items) n (loop (rest items) (+ n 1)))))
    (loop x 0)))

(defmethod count ((x enumerable)) (.Count x))

; Whether flatten goes into a value: only lists and lazy sequences, not strings or .NET collections.
(defgeneric nested? (x)
  "Whether flatten goes into x, which it does for lists and lazy sequences, but not strings or .NET collections.")

(defmethod nested? (x) false)

(defmethod nested? ((x list)) true)

(defmethod nested? ((x lazy-seq)) true)

; The items of the lists inside lists, at any depth, in order.
(define (flatten coll)
  "The items of the lists inside lists, at any depth, in order. Strings and .NET collections are not looked into."
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (%flatten coll))

(define (%flatten coll)
  (lazy-seq
   (let (items (cached-seq coll))
     (if (empty? items)
         nil
         (let (x (first items))
           (if (nested? x)
               (concat (%flatten x) (%flatten (rest items)))
               (cons x (%flatten (rest items)))))))))

(define (reverse coll)
  "A list of the items of coll in the opposite order."
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (let (loop (lambda (items done)
               (if (empty? items) done (loop (rest items) (cons (first items) done)))))
    (loop (cached-seq coll) (list))))

(define (nth n coll)
  "The item of coll at index n, counting from 0, or nil if there is none."
  (check-arg n (integer? n) "an index, which is an Integer"
             :hint (when (number? coll) (when (%seqable? n) "nth takes the index first: (nth 0 items).")))
  (check-arg coll (%seqable? coll) "a collection"
             :hint (if (number? coll) "nth takes the index first: (nth 0 items)." (%collection-hint coll)))
  (if (neg? n) nil (first (drop n coll))))
