(needs assume)
(defn second
  "The second item of coll."
  [coll] :returns Any
  (check-arg coll (%seqable? coll) "a collection" :hint (%collection-hint coll))
  (first (rest coll)))

(defn caar
  "The traditional name for (first (first x))."
  [x] :returns Any
  (first (%assume (or Seq nil) (first x))))

(defn cadr
  "The traditional name for (first (rest x))."
  [x] :returns Any
  (first (%assume (or Seq nil) (rest x))))

(defn cdar
  "The traditional name for (rest (first x))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (first x))))

(defn cddr
  "The traditional name for (rest (rest x))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (rest x))))

(defn caaar
  "The traditional name for (first (first (first x)))."
  [x] :returns Any
  (first (%assume (or Seq nil) (caar x))))

(defn caadr
  "The traditional name for (first (first (rest x)))."
  [x] :returns Any
  (first (%assume (or Seq nil) (cadr x))))

(defn cadar
  "The traditional name for (first (rest (first x)))."
  [x] :returns Any
  (first (%assume (or Seq nil) (cdar x))))

(defn caddr
  "The traditional name for (first (rest (rest x)))."
  [x] :returns Any
  (first (%assume (or Seq nil) (cddr x))))

(defn cdaar
  "The traditional name for (rest (first (first x)))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (caar x))))

(defn cdadr
  "The traditional name for (rest (first (rest x)))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (cadr x))))

(defn cddar
  "The traditional name for (rest (rest (first x)))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (cdar x))))

(defn cdddr
  "The traditional name for (rest (rest (rest x)))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (cddr x))))

(defn cadddr
  "The traditional name for (first (rest (rest (rest x))))."
  [x] :returns Any
  (first (%assume (or Seq nil) (cdddr x))))

(defn cddddr
  "The traditional name for (rest (rest (rest (rest x))))."
  [x] :returns Any
  (rest (%assume (or Seq nil) (cdddr x))))
