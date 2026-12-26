(defn second
  "The second item of coll."
  [coll]
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (first (rest coll)))

(defn caar
  "The traditional name for (first (first x))."
  [x]
  (first (first x)))

(defn cadr
  "The traditional name for (first (rest x))."
  [x]
  (first (rest x)))

(defn cdar
  "The traditional name for (rest (first x))."
  [x]
  (rest (first x)))

(defn cddr
  "The traditional name for (rest (rest x))."
  [x]
  (rest (rest x)))

(defn caaar
  "The traditional name for (first (first (first x)))."
  [x]
  (first (caar x)))

(defn caadr
  "The traditional name for (first (first (rest x)))."
  [x]
  (first (cadr x)))

(defn cadar
  "The traditional name for (first (rest (first x)))."
  [x]
  (first (cdar x)))

(defn caddr
  "The traditional name for (first (rest (rest x)))."
  [x]
  (first (cddr x)))

(defn cdaar
  "The traditional name for (rest (first (first x)))."
  [x]
  (rest (caar x)))

(defn cdadr
  "The traditional name for (rest (first (rest x)))."
  [x]
  (rest (cadr x)))

(defn cddar
  "The traditional name for (rest (rest (first x)))."
  [x]
  (rest (cdar x)))

(defn cdddr
  "The traditional name for (rest (rest (rest x)))."
  [x]
  (rest (cddr x)))

(defn cadddr
  "The traditional name for (first (rest (rest (rest x))))."
  [x]
  (first (cdddr x)))

(defn cddddr
  "The traditional name for (rest (rest (rest (rest x))))."
  [x]
  (rest (cdddr x)))
