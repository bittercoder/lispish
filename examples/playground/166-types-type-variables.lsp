;; title: Type variables
;; description: Say how the types of a function relate, and match an Option or Result.
;; topic: Types
;; icon: types.svg

(require lispish.results :as results)

(defn larger<A> [(a :type A) (b :type A)] :returns A
  (declare (where-type A System.IComparable<A>))
  (if (> a b) a b))

(match (results/Ok (larger 3 9))
  (results/Ok n) (println n)
  (results/Failure why) (println why))
