(language :types :strict)

(defunion Result<A> (ok (v :type A)) (err (why :type String)))

(defn show [(r :type (Result Integer))] :returns Any
  (:v r))
