(needs logic types errors)

(defn inc
  "x plus 1."
  [x]
  (check-on-error x (number? x) "a number" (+ x 1)))

(defn dec
  "x minus 1."
  [x]
  (check-on-error x (number? x) "a number" (- x 1)))

(defn zero?
  "True if x is 0."
  [x]
  (= x 0))

(defn pos?
  "True if x is greater than 0."
  [x]
  (check-on-error x (number? x) "a number" (> x 0)))

(defn neg?
  "True if x is less than 0."
  [x]
  (check-on-error x (number? x) "a number" (< x 0)))

(defn abs
  "The size of x without its sign."
  [x]
  (check-on-error x (number? x) "a number" (if (neg? x) (- x) x)))

; Division that drops the fraction, towards zero.
(defn quot
  "Division that drops the fraction, towards zero."
  [a b] :returns Number
  (%assume Number
           (check-on-error b (number? b) "a number"
                           (check-on-error a (number? a) "a number"
                                           (if (and (integer? a) (integer? b))
                                               (if (= b 0)
                                                   (raise-error "Division by zero" :title "Division by zero" :blame b :label "this is zero"
                                                                :exception (new System.DivideByZeroException "Division by zero"))
                                                   (System.Numerics.BigInteger:Divide a b))
                                               (System.Math:Truncate (double (/ a b))))))))

; The remainder after quot, so it has the sign of a. Use mod for the sign of b.
(defn rem
  "The remainder after quot, so it has the sign of a. Use mod for the sign of b."
  [a b]
  (check-on-error b (number? b) "a number"
                  (check-on-error a (number? a) "a number"
                                  (- a (* b (quot a b))))))

(defn mod
  "The remainder of a divided by b, with the sign of b. Use rem for the sign of a."
  [a b]
  (check-on-error b (number? b) "a number"
                  (check-on-error a (number? a) "a number"
                                  (let [r (rem a b)]
                                    (if (and (not (zero? r)) (not (= (neg? r) (neg? b)))) (+ r b) r)))))

(defn even?
  "True if x divides by 2 with nothing left over."
  [x]
  (check-on-error x (number? x) "a number" (zero? (rem x 2))))

(defn odd?
  "True if x does not divide by 2 evenly."
  [x]
  (check-on-error x (number? x) "a number" (not (even? x))))
