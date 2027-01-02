(defunion S (A (x :type Integer)) (B (y :type Integer)))
(defconversion [(a :type A)] :returns S a)
