(define (second coll)
  "The second item of coll."
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (first (rest coll)))

(define (caar x)
  "The traditional name for (first (first x))."
  (first (first x)))

(define (cadr x)
  "The traditional name for (first (rest x))."
  (first (rest x)))

(define (cdar x)
  "The traditional name for (rest (first x))."
  (rest (first x)))

(define (cddr x)
  "The traditional name for (rest (rest x))."
  (rest (rest x)))

(define (caaar x)
  "The traditional name for (first (first (first x)))."
  (first (caar x)))

(define (caadr x)
  "The traditional name for (first (first (rest x)))."
  (first (cadr x)))

(define (cadar x)
  "The traditional name for (first (rest (first x)))."
  (first (cdar x)))

(define (caddr x)
  "The traditional name for (first (rest (rest x)))."
  (first (cddr x)))

(define (cdaar x)
  "The traditional name for (rest (first (first x)))."
  (rest (caar x)))

(define (cdadr x)
  "The traditional name for (rest (first (rest x)))."
  (rest (cadr x)))

(define (cddar x)
  "The traditional name for (rest (rest (first x)))."
  (rest (cdar x)))

(define (cdddr x)
  "The traditional name for (rest (rest (rest x)))."
  (rest (cddr x)))

(define (cadddr x)
  "The traditional name for (first (rest (rest (rest x))))."
  (first (cdddr x)))

(define (cddddr x)
  "The traditional name for (rest (rest (rest (rest x))))."
  (rest (cdddr x)))
