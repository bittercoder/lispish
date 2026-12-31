(defn larger<A> [(a :type A) (b :type A)]
  (declare (where-type A System.IComparable<A>))
  (if (> a b) a b))

(larger (atom 1) 2)
