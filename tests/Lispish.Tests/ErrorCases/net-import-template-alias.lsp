(module maths (export load))
(import System.Math :as M)
(defmacro load () `(import M))
(load)
