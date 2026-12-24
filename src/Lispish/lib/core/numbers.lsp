(needs logic types errors)

(define (inc x)
  "x plus 1."
  (check-on-error x (number? x) "a number" (+ x 1)))

(define (dec x)
  "x minus 1."
  (check-on-error x (number? x) "a number" (- x 1)))

(define (zero? x)
  "True if x is 0."
  (= x 0))

(define (pos? x)
  "True if x is greater than 0."
  (check-on-error x (number? x) "a number" (> x 0)))

(define (neg? x)
  "True if x is less than 0."
  (check-on-error x (number? x) "a number" (< x 0)))

(define (abs x)
  "The size of x without its sign."
  (check-on-error x (number? x) "a number" (if (neg? x) (- x) x)))

; Division that drops the fraction, towards zero.
(define (quot a b)
  "Division that drops the fraction, towards zero."
  (check-on-error b (number? b) "a number"
                  (check-on-error a (number? a) "a number"
                                  (if (and (integer? a) (integer? b))
                                      (if (= b 0)
                                          (raise-error "Division by zero" :title "Division by zero" :blame b :label "this is zero"
                                                       :exception (new System.DivideByZeroException "Division by zero"))
                                          (System.Numerics.BigInteger:Divide a b))
                                      (System.Math:Truncate (double (/ a b)))))))

; The remainder after quot, so it has the sign of a. Use mod for the sign of b.
(define (rem a b)
  "The remainder after quot, so it has the sign of a. Use mod for the sign of b."
  (check-on-error b (number? b) "a number"
                  (check-on-error a (number? a) "a number"
                                  (- a (* b (quot a b))))))

(define (mod a b)
  "The remainder of a divided by b, with the sign of b. Use rem for the sign of a."
  (check-on-error b (number? b) "a number"
                  (check-on-error a (number? a) "a number"
                                  (let (r (rem a b))
                                    (if (and (not (zero? r)) (not (= (neg? r) (neg? b)))) (+ r b) r)))))

(define (even? x)
  "True if x divides by 2 with nothing left over."
  (check-on-error x (number? x) "a number" (zero? (rem x 2))))

(define (odd? x)
  "True if x does not divide by 2 evenly."
  (check-on-error x (number? x) "a number" (not (even? x))))
