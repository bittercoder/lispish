(needs sequences errors)

; Numbers go by value, and anything else by its own IComparable ordering, as strings do.
(define (ordered? a b)
  "True if a comes before b: numbers go by value, and anything else by its own IComparable ordering."
  (if (and (number? a) (number? b))
      (< a b)
      (try (< (.CompareTo a b) 0)
        (catch System.Exception e
          (raise-error (str "cannot order " (pr-str a) " and " (pr-str b))
                       :title "Values that cannot be ordered"
                       :label "these cannot be put in order"
                       :hint "Numbers and strings order among their own kind. To order other values, give sort a function that compares them, as in (sort (lambda (a b) (< (str a) (str b))) items)."
                       :exception e)))))

; (sort items) puts them in order, smallest first. (sort before? items) uses before?, which says whether its first
; argument comes before its second, as > does for largest first. Equal items stay in their original order.
(define (sort x & more)
  "Puts the items in order, smallest first. With before?, which says whether its first argument comes before its second, uses that instead. Equal items stay in their original order."
  (unless (or (empty? more) (empty? (rest more))) (%too-many "sort" "(sort items) or (sort before? items)"))
  (if (empty? more)
      (check-arg x (%seqable? x) "a collection" :hint (%collection-hint x))
      (do (check-arg x (%function? x) "a function that says whether one item comes before another")
        (check-arg x (not (%lookup? x)) "a function that says whether one item comes before another"
                   :hint "A keyword, map, set or vector looks a value up and cannot compare two. Write a function that does, as in (sort (lambda (a b) (< (:a a) (:a b))) items).")
        (check-arg more (%seqable? (first more)) "a collection" :hint (%collection-hint (first more)))))
  (let (before? (if (empty? more) ordered? x)
        items (if (empty? more) x (first more))
        merge (lambda (a b done)
                (cond (empty? a) (concat (reverse done) b)
                      (empty? b) (concat (reverse done) a)
                      (before? (first b) (first a)) (merge a (rest b) (cons (first b) done))
                      :else (merge (rest a) b (cons (first a) done))))
        split (lambda (xs)
                (if (<= (count xs) 1)
                    xs
                    (let (half (/ (count xs) 2)
                          middle (int half))
                      (merge (split (take middle xs)) (split (drop middle xs)) (list))))))
    (let (all (apply list (cached-seq items)))
      (if (empty? more)
          (try (apply list (split all))
            (catch System.Exception e (%sort-refused all x e)))
          (apply list (split all))))))

; What sort's own ordering refuses is the items given, so it is they that are marked.
(define (%sort-refused all x e)
  (let (odd (first (filter (lambda (item) (not (%comparable? (first all) item))) all)))
    (raise-error (str "cannot order " (pr-str (first all)) " and " (pr-str odd))
                 :title "Values that cannot be ordered" :blame x :label "these cannot be put in order"
                 :hint "Numbers and strings order among their own kind. To order other values, give sort a function that compares them, as in (sort (lambda (a b) (< (str a) (str b))) items)."
                 :exception e)))

(define (%comparable? a b)
  (try (do (ordered? a b) true)
    (catch System.Exception e false)))

(define (%orderable? x)
  (or (number? x) (instance? (typeof System.Char) x)))

; The smallest or largest of one or more numbers.
(define (min x & more)
  "The smallest of one or more numbers."
  (check-arg x (%orderable? x) "a number or a character")
  (%check-each more n (%orderable? n) "a number or a character")
  (reduce (lambda (a b) (if (< b a) b a)) x more))

(define (max x & more)
  "The largest of one or more numbers."
  (check-arg x (%orderable? x) "a number or a character")
  (%check-each more n (%orderable? n) "a number or a character")
  (reduce (lambda (a b) (if (> b a) b a)) x more))
