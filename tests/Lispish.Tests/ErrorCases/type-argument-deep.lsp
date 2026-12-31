(defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))

(defn total [(t :type (Tree Int32))]
  (match t
    (leaf) 0
    (node l v r) (+ v (total l) (total r))))

(total (node (node (leaf) "two" (leaf)) 1 (leaf)))
