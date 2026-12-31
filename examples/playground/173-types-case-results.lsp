;; title: Typed expressions
;; topic: Types
;; description: Let each case of a union say which type it makes.
;; icon: types.svg

(defunion Expr<T>
  (lit (n :type Integer) :as (Expr Integer))
  (is-zero (e :type (Expr Integer)) :as (Expr Boolean))
  (pick (c :type (Expr Boolean)) (a :type (Expr T)) (b :type (Expr T))))

(defn ev<T> [(e :type (Expr T))] :returns T
  (match e (lit n) n (is-zero x) (= (ev x) 0) (pick c a b) (if (ev c) (ev a) (ev b))))

(ev (pick (is-zero (lit 0)) (lit 1) (lit 2)))
