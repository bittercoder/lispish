;; title: Helpful errors
;; description: Catch exceptions, and let an error message fix your typo.
;; topic: The language
;; icon: errors.svg

(defn withdraw [(balance :type Integer) (amount :type Integer)] :returns Integer
  (check-arg amount (<= amount balance) "no more than the balance")
  (- balance amount))

(try (withdraw 100 130)
  (catch System.Exception e (.Message e)))

(def greeting "hello")

; A typo. Press Apply fix under the error.
(println greting)
