(defn larger<A> [(a :type A) (b :type A)]
  (declare (where-type B System.IComparable<B>))
  (if (> a b) a b))
