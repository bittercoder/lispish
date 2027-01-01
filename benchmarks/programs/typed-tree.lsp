; A recursive function over a tree whose parameter has a type argument, so the whole tree is checked, each node once.
; Write Tree for (Tree Int32) to see what the program costs without the check.
(defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))

(defn build [(n :type Integer)] :returns (Tree Int32)
  (if (= n 0)
    (leaf)
    (let [half (quot (dec n) 2)]
      (node (build half) 1 (build (- n 1 half))))))

(defn total [(t :type (Tree Int32))]
  (match t
    (leaf) 0
    (node l v r) (+ v (total l) (total r))))

(defn main [] :returns nil
  (let [t (build 10000)]
    (dotimes [_ 10] (total t))
    nil))
