; Tests, which lispish test runs: (deftest "name" body...) keeps one, and (is test) fails it.
(module lispish.testing (export deftest is throws? registered-tests))

; The tests, the last first, so that keeping one takes no longer however many there are, and their names.
(def *tests* (atom ()))
(def *names* (atom #{}))

(defn %register [name body] :returns (Seq Any)
  (swap! *names* (fn [(names :type (Set Any))] (conj names name)))
  (swap! *tests* (fn [(tests :type (Seq Any))] (cons (list name body) tests))))

(defn registered-tests
  "The tests that have been kept, each as its name and a function that runs it, in the order they were written."
  [] :returns (Seq Any)
  (reverse (expect (Seq Any) (deref *tests*))))

(defn %named? [name] :returns Boolean
  (has? (deref *names*) name))

(defmacro deftest [name & body]
  "Keeps a test for lispish test to run: (deftest \"adds numbers\" (is (= 3 (add 1 2)))). The body may await."
  (check-arg name (string? name) "a string that says what is tested"
             :hint "Write the name in quotes, as in (deftest \"adds two numbers\" ...).")
  (when (empty? body)
    (raise-error "deftest: there is nothing to test" :title "Empty test" :label "this test has no body"
                 :hint "Write what to check after the name, as in (is (= 3 (+ 1 2)))."))
  (check-arg name (not (%named? name)) "a name that no other test has"
             :hint "Give this test a name of its own.")
  `(%register ~name (fn-async [] ~@body)))

; What is raised is raised by functions, so that the error is shown at the (is ...) that called one.
(defn %not-equal [expected actual]
  (raise-error (str "expected " (pr-str expected) ", but got " (pr-str actual)) :title "Test failed"
               ; The message is for catch: what is shown has the two values below already.
               :explanation nil :label "these are not equal" :expected (pr-str expected) :actual actual))

(defn %not-true [written]
  (raise-error (str "not true: " written) :title "Test failed" :label "this is not true"
               :hint "To see the values that differ, write it as (is (= expected actual))."))

(defmacro is [test]
  "Fails the test it is in unless what is written is true. Of (is (= expected actual)), both values are shown."
  (if (and (list? test) (= (first test) '=) (= (count test) 3))
      `(let [expected# ~(second test) actual# ~(first (rest (rest test)))]
         (unless (= expected# actual#) (%not-equal expected# actual#)))
      `(unless ~test (%not-true '~test))))

(defmacro throws? [expression]
  "Whether evaluating the expression throws: (is (throws? (withdraw account 100)))."
  `(try ~expression
     false
     (catch System.Exception e#
       true)))
