(defn larger<A> [(a :type A) (b :type A)]
  (declare (where-type A))
  (if (> a b) a b))
