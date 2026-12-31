(needs format-clojure)

; A control string is split into text and directives. A directive is read as (parameters colon? at? character), and
; one that encloses others, such as ~{ ... ~}, as (opening clauses closing) once they have been matched up.
(defn %cl-directive [token]
  (let [match (System.Text.RegularExpressions.Regex:Match
               token "^~((?:'.|[-+]?\\d+|,)*)([:@]*)([\\s\\S])$")
        group (fn [n] (.Value (first (drop n (.Groups match)))))]
    (unless (.Success match) (%format-fail "cl-format: incomplete directive " token))
    (list (drop 0 (System.Text.RegularExpressions.Regex:Split (group 1) ",(?<!',)"))
          (.Contains (group 2) ":")
          (.Contains (group 2) "@")
          (.ToLowerInvariant (group 3)))))

(defn %cl-tokens [pieces text?]
  (if (empty? pieces)
      (list)
      (let [piece (first pieces)
            others (%cl-tokens (rest pieces) (not text?))]
        (cond (not text?) (cons (%cl-directive piece) others)
              (.Contains piece "~") (%format-fail "cl-format: incomplete directive in " (pr-str piece))
              (equals piece "") others
              :else (cons piece others)))))

(defn %cl-closer [opener] (case opener "{" "}" "[" "]" "(" ")" nil))

(defn %cl-character [token] (if (list? token) (nth 3 token) nil))

; Reads nodes until the closing directive, or ~; when inside another. Returns (nodes closing-token tokens-left).
; The nodes are gathered backwards.
(defn %cl-read [tokens closing done]
  (cond (empty? tokens)
        (if (some? closing)
            (%format-fail "cl-format: ~" (case closing "}" "{" "]" "[" ")" "(") " has no ~" closing)
            (list (reverse done) nil tokens))
        :else
        (let [token (first tokens)
              character (%cl-character token)]
          (cond (and (some? closing) (or (equals character closing) (equals character ";")))
                (list (reverse done) token (rest tokens))
                (case character ("}" "]" ")" ";") true false)
                (%format-fail "cl-format: unexpected ~" character)
                (some? (%cl-closer character))
                (let [block (%cl-read-clauses (rest tokens) (%cl-closer character) (list))]
                  (%cl-read (second block) closing (cons (list token (first block)) done)))
                :else (%cl-read (rest tokens) closing (cons token done))))))

; The clauses of a block, each with whether its ~; said it is the default: ((clauses) tokens-left).
(defn %cl-read-clauses [tokens closing clauses]
  (let [read (%cl-read tokens closing (list))
        end (second read)
        all (cons (first read) clauses)]
    (if (equals (%cl-character end) ";")
        (%cl-read-clauses (nth 2 read) closing all)
        (list (reverse all) (nth 2 read)))))

; ~[ and ~: take nil and false as no, and anything else as yes.
(defn %cl-given? [value] (not (or (equals value nil) (equals value false))))

(defn %cl-need [args]
  (if (empty? args) (%format-fail "cl-format: not enough arguments") (first args)))

; The nth parameter as a number, or the character after a ', or the default.
(defn %cl-parameter [parameters n default]
  (let [text (if (empty? (drop n parameters)) "" (nth n parameters))]
    (cond (equals text "") default
          (.StartsWith text "'") (first (.ToCharArray (.Substring text 1)))
          :else (System.Int32:Parse text))))

; The digits in groups counted from the right, with the comma character and the group size that ~: was given.
(defn %cl-group [digits parameters]
  (let [comma (str (%cl-parameter parameters 2 ","))
        size (%cl-parameter parameters 3 3)]
    (unless (and (integer? size) (> size 0)) (%format-fail "cl-format: digits are grouped in ones or more, not " size))
    (System.Text.RegularExpressions.Regex:Replace
     digits (str "(?<=[0-9a-zA-Z])(?=(?:[0-9a-zA-Z]{" size "})+$)") (.Replace comma "$" "$$"))))

(defn %cl-integer [value parameters colon? at? radix]
  (let [plain (cond (not (integer? value)) (str value)
                    (equals radix 10) (net-format "D" value)
                    :else (%signed-radix value radix))
        digits (if (and colon? (integer? value)) (%cl-group plain parameters) plain)
        signed (if (and at? (integer? value) (>= value 0)) (str "+" digits) digits)]
    (pad-left (%cl-parameter parameters 0 0) signed (%cl-parameter parameters 1 \space))))

(defn %cl-fixed [value parameters at?]
  (let [places (%cl-parameter parameters 1 nil)
        digits (if (some? places)
                   (net-format (str "F" places) (%needs-number "~f" value))
                   (str value))
        signed (if (and at? (not (.StartsWith digits "-"))) (str "+" digits) digits)]
    (pad-left (%cl-parameter parameters 0 0) signed)))

; Writes one directive and returns the arguments left. previous is the argument last taken, for ~:p.
(defn %cl-simple [node args previous out]
  (let [parameters (first node)
        colon? (second node)
        at? (nth 2 node)
        character (nth 3 node)
        take (fn [text] (.Append out text) (list (rest args) (first args)))
        keep (fn [text] (.Append out text) (list args previous))]
    (case character
      ("a" "s") (let [value (%cl-need args)
                      text (cond (equals character "s") (pr-str value)
                                 (equals value nil) "nil"
                                 :else (str value))
                      width (%cl-parameter parameters 0 0)]
                  (take (if at? (pad-left width text) (pad-right width text))))
      "d" (take (%cl-integer (%cl-need args) parameters colon? at? 10))
      "x" (take (%cl-integer (%cl-need args) parameters colon? at? 16))
      "o" (take (%cl-integer (%cl-need args) parameters colon? at? 8))
      "b" (take (%cl-integer (%cl-need args) parameters colon? at? 2))
      "f" (take (%cl-fixed (%cl-need args) parameters at?))
      "$" (take (net-format "F2" (%needs-number "~$" (%cl-need args))))
      "%" (keep "\n")
      "~" (keep "~")
      "p" (let [count (if colon? previous (%cl-need args))
                suffix (if (equals count 1) (if at? "y" "") (if at? "ies" "s"))]
            (.Append out suffix)
            (if colon? (list args previous) (list (rest args) (first args))))
      (%format-fail "cl-format: unknown directive ~" character))))

; The text of ~{ ... ~}: the clause over and over, taking from items. ~^ stops when there is nothing left.
(defn %cl-repeat [nodes items each? out]
  (unless (empty? items)
    (if each?
        (do (%cl-run nodes (cached-seq (first items)) nil out)
          (%cl-repeat nodes (rest items) each? out))
        (let [state (%cl-run nodes items nil out)]
          (unless (nth 2 state)
            (%cl-repeat nodes (first state) each? out))))))

(defn %cl-block [node args previous out]
  (let [opening (first node)
        clauses (second node)
        colon? (second opening)
        at? (nth 2 opening)
        run (fn [nodes remaining] (%cl-run nodes remaining previous out))]
    (case (nth 3 opening)
      "{" (if at?
              (do (%cl-repeat (first clauses) args colon? out) (list (list) previous))
              (do (%cl-repeat (first clauses) (cached-seq (%cl-need args)) colon? out)
                (list (rest args) previous)))
      "(" (let [inner (new System.Text.StringBuilder)
                state (%cl-run (first clauses) args previous inner)
                text (.ToString inner)]
            (.Append out (cond (and colon? at?) (.ToUpperInvariant text)
                               colon? (title-case text)
                               at? (let [lower (.ToLowerInvariant text)]
                                     (if (equals lower "")
                                         lower
                                         (str (.ToUpperInvariant (.Substring lower 0 1)) (.Substring lower 1))))
                               :else (.ToLowerInvariant text)))
            state)
      "[" (cond
           colon? (run (if (%cl-given? (%cl-need args)) (second clauses) (first clauses)) (rest args))
           at? (if (%cl-given? (%cl-need args)) (run (first clauses) args) (list (rest args) previous))
           :else (let [index (%needs-integer "~[" (%cl-need args))
                       ; the last clause is the default if the one before it ended with ~:;
                       chosen (if (and (>= index 0) (not (empty? (drop index clauses))))
                                  (nth index clauses)
                                  nil)]
                   (run (?? chosen (%cl-default clauses)) (rest args)))))))

(defn %cl-default [clauses] (if (empty? (rest (rest clauses))) (list) (last clauses)))

; Returns (arguments-left previous-argument stopped?).
(defn %cl-run [nodes args previous out]
  (if (empty? nodes)
      (list args previous false)
      (let [node (first nodes)]
        (cond (not (list? node)) (do (.Append out node) (%cl-run (rest nodes) args previous out))
              (equals (%cl-character node) "^")
              (if (empty? args)
                  (list args previous true)
                  (%cl-run (rest nodes) args previous out))
              :else (let [state (if (list? (second node))
                                    (%cl-block node args previous out)
                                    (%cl-simple node args previous out))]
                      (%cl-run (rest nodes) (first state) (second state) out))))))

; (cl-format nil "~{~a~^, ~}" items) gives the text; with true as the destination it is written to the console.
(defn cl-format
  "Formats the arguments with Common Lisp ~ directives: with nil as the destination it gives the text, and with true it is written to the console."
  [destination control & args]
  (unless (or (equals destination nil) (equals destination true))
    (%format-fail "cl-format: the destination must be nil or true"))
  (let [pieces (drop 0 (System.Text.RegularExpressions.Regex:Split
                        control "(~(?:'.|[-+]?\\d+|,)*[:@]*[\\s\\S])"))
        out (new System.Text.StringBuilder)]
    (%cl-run (first (%cl-read (%cl-tokens pieces true) nil (list))) args nil out)
    (if (some? destination)
        (System.Console:Write (.ToString out))
        (.ToString out))))
