(defn larger<A> [(a :type A) (b :type A)]
  (declare (where-type A System.Comparable<A>))
  (if (> a b) a b))
