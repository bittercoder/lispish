(needs sequences)

; Numbers go by value, and anything else by its own IComparable ordering, as strings do.
(define (ordered? a b)
  "True if a comes before b: numbers go by value, and anything else by its own IComparable ordering."
  (if (and (number? a) (number? b)) (< a b) (< (.CompareTo a b) 0)))

; (sort items) puts them in order, smallest first. (sort before? items) uses before?, which says whether its first
; argument comes before its second, as > does for largest first. Equal items stay in their original order.
(define (sort x & more)
  "Puts the items in order, smallest first. With before?, which says whether its first argument comes before its second, uses that instead. Equal items stay in their original order."
  (unless (or (empty? more) (empty? (rest more))) (%too-many "sort" "(sort items) or (sort before? items)"))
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
    (apply list (split (apply list (cached-seq items))))))

; The smallest or largest of one or more numbers.
(define (min x & more)
  "The smallest of one or more numbers."
  (reduce (lambda (a b) (if (< b a) b a)) x more))

(define (max x & more)
  "The largest of one or more numbers."
  (reduce (lambda (a b) (if (> b a) b a)) x more))
