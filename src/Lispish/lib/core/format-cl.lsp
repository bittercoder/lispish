(needs format-clojure assume)

; A control string is split into text and directives. A directive is read as (parameters colon? at? character), and
; one that encloses others, such as ~{ ... ~}, as (opening clauses closing) once they have been matched up.
(defn %cl-directive [token]
  (let [match (System.Text.RegularExpressions.Regex:Match
               token "^~((?:'.|[-+]?\\d+|,)*)([:@]*)([\\s\\S])$")
        group (fn [n] (.Value (first (drop (%assume Integer n) (.Groups match)))))]
    (unless (.Success match) (%format-fail "cl-format: incomplete directive " token))
    (list (drop 0 (%assume (or Seq nil) (System.Text.RegularExpressions.Regex:Split (group 1) ",(?<!',)")))
          (.Contains (group 2) ":")
          (.Contains (group 2) "@")
          (.ToLowerInvariant (group 3)))))

(defn %cl-tokens [pieces text?] :returns Any
  (if (empty? (%assume (or Seq nil) pieces))
      (list)
      (let [piece (first (%assume (or Seq nil) pieces))
            others (%cl-tokens (rest (%assume (or Seq nil) pieces)) (not (%assume Boolean text?)))]
        (cond (not (%assume Boolean text?)) (cons (%cl-directive piece) (%assume (or Seq nil) others))
              (.Contains piece "~") (%format-fail "cl-format: incomplete directive in " (pr-str piece))
              (equals piece "") others
              :else (cons piece (%assume (or Seq nil) others))))))

(defn %cl-closer [opener] :returns Any (case opener "{" "}" "[" "]" "(" ")" nil))

(defn %cl-character [token] :returns Any (if (list? token) (nth 3 token) nil))

; Reads nodes until the closing directive, or ~; when inside another. Returns (nodes closing-token tokens-left).
; The nodes are gathered backwards.
(defn %cl-read [tokens closing done] :returns Any
  (cond (empty? (%assume (or Seq nil) tokens))
        (if (some? closing)
            (%format-fail "cl-format: ~" (case closing "}" "{" "]" "[" ")" "(") " has no ~" closing)
            (list (reverse (%assume (or Seq nil) done)) nil tokens))
        :else
        (let [token (first (%assume (or Seq nil) tokens))
              character (%cl-character token)]
          (cond (and (some? closing) (or (equals character closing) (equals character ";")))
                (list (reverse (%assume (or Seq nil) done)) token (rest (%assume (or Seq nil) tokens)))
                (case character ("}" "]" ")" ";") true false)
                (%format-fail "cl-format: unexpected ~" character)
                (some? (%cl-closer character))
                (let [block (%cl-read-clauses (rest (%assume (or Seq nil) tokens)) (%cl-closer character) (list))]
                  (%cl-read (second (%assume (or Seq nil) block)) closing (cons (list token (first (%assume (or Seq nil) block))) (%assume (or Seq nil) done))))
                :else (%cl-read (rest (%assume (or Seq nil) tokens)) closing (cons token (%assume (or Seq nil) done)))))))

; The clauses of a block, each with whether its ~; said it is the default: ((clauses) tokens-left).
(defn %cl-read-clauses [tokens closing clauses] :returns Any
  (let [read (%cl-read tokens closing (list))
        end (second (%assume (or Seq nil) read))
        all (cons (first (%assume (or Seq nil) read)) (%assume (or Seq nil) clauses))]
    (if (equals (%cl-character end) ";")
        (%cl-read-clauses (nth 2 read) closing all)
        (list (reverse all) (nth 2 read)))))

; ~[ and ~: take nil and false as no, and anything else as yes.
(defn %cl-given? [value] (not (or (equals value nil) (equals value false))))

(defn %cl-need [args] :returns Any
  (if (empty? (%assume (or Seq nil) args)) (%format-fail "cl-format: not enough arguments") (first (%assume (or Seq nil) args))))

; The nth parameter as a number, or the character after a ', or the default.
(defn %cl-parameter [parameters n default] :returns Any
  (let [text (if (empty? (drop (%assume Integer n) (%assume (or Seq nil) parameters))) "" (nth n parameters))]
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
                    :else (%signed-radix value (%assume Integer radix)))
        digits (if (and colon? (integer? value)) (%cl-group plain parameters) plain)
        signed (if (and at? (integer? value) (>= value 0)) (str "+" digits) digits)]
    (pad-left (%assume Integer (%cl-parameter parameters 0 0)) signed (%assume Char (%cl-parameter parameters 1 \space)))))

(defn %cl-fixed [value parameters at?]
  (let [places (%cl-parameter parameters 1 nil)
        digits (if (some? places)
                   (net-format (str "F" places) (%needs-number "~f" value))
                   (str value))
        signed (if (and at? (not (.StartsWith digits "-"))) (str "+" digits) digits)]
    (pad-left (%assume Integer (%cl-parameter parameters 0 0)) signed)))

; Writes one directive and returns the arguments left. previous is the argument last taken, for ~:p.
(defn %cl-simple [node args previous out] :returns Any
  (let [parameters (first (%assume (or Seq nil) node))
        colon? (second (%assume (or Seq nil) node))
        at? (nth 2 node)
        character (nth 3 node)
        take (fn [text] (.Append out text) (list (rest (%assume (or Seq nil) args)) (first (%assume (or Seq nil) args))))
        keep (fn [text] (.Append out text) (list args previous))]
    (case character
      ("a" "s") (let [value (%cl-need args)
                      text (cond (equals character "s") (pr-str value)
                                 (equals value nil) "nil"
                                 :else (str value))
                      width (%cl-parameter parameters 0 0)]
                  (take (if at? (pad-left (%assume Integer width) text) (pad-right (%assume Integer width) text))))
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
            (if colon? (list args previous) (list (rest (%assume (or Seq nil) args)) (first (%assume (or Seq nil) args)))))
      (%format-fail "cl-format: unknown directive ~" character))))

; The text of ~{ ... ~}: the clause over and over, taking from items. ~^ stops when there is nothing left.
(defn %cl-repeat [nodes items each? out] :returns Any
  (unless (empty? (%assume (or Seq nil) items))
    (if each?
        (do (%cl-run nodes (cached-seq (first (%assume (or Seq nil) items))) nil out)
          (%cl-repeat nodes (rest (%assume (or Seq nil) items)) each? out))
        (let [state (%cl-run nodes items nil out)]
          (unless (nth 2 state)
            (%cl-repeat nodes (first (%assume (or Seq nil) state)) each? out))))))

(defn %cl-block [node args previous out] :returns Any
  (let [opening (first (%assume (or Seq nil) node))
        clauses (second (%assume (or Seq nil) node))
        colon? (second (%assume (or Seq nil) opening))
        at? (nth 2 opening)
        run (fn [nodes remaining] (%cl-run nodes remaining previous out))]
    (case (nth 3 opening)
      "{" (if at?
              (do (%cl-repeat (first (%assume (or Seq nil) clauses)) args colon? out) (list (list) previous))
              (do (%cl-repeat (first (%assume (or Seq nil) clauses)) (cached-seq (%cl-need args)) colon? out)
                (list (rest (%assume (or Seq nil) args)) previous)))
      "(" (let [inner (new System.Text.StringBuilder)
                state (%cl-run (first (%assume (or Seq nil) clauses)) args previous inner)
                text (.ToString inner)]
            (.Append out (cond (and colon? at?) (.ToUpperInvariant text)
                               colon? (title-case (%assume String text))
                               at? (let [lower (.ToLowerInvariant text)]
                                     (if (equals lower "")
                                         lower
                                         (str (.ToUpperInvariant (.Substring lower 0 1)) (.Substring lower 1))))
                               :else (.ToLowerInvariant text)))
            state)
      "[" (cond
           colon? (run (if (%cl-given? (%cl-need args)) (second (%assume (or Seq nil) clauses)) (first (%assume (or Seq nil) clauses))) (rest (%assume (or Seq nil) args)))
           at? (if (%cl-given? (%cl-need args)) (run (first (%assume (or Seq nil) clauses)) args) (list (rest (%assume (or Seq nil) args)) previous))
           :else (let [index (%needs-integer "~[" (%cl-need args))
                       ; the last clause is the default if the one before it ended with ~:;
                       chosen (if (and (>= index 0) (not (empty? (drop (%assume Integer index) (%assume (or Seq nil) clauses)))))
                                  (nth index clauses)
                                  nil)]
                   (run (?? chosen (%cl-default clauses)) (rest (%assume (or Seq nil) args))))))))

(defn %cl-default [clauses] :returns Any (if (empty? (rest (rest (%assume (or Seq nil) clauses)))) (list) (last (%assume (or Seq nil) clauses))))

; Returns (arguments-left previous-argument stopped?).
(defn %cl-run [nodes args previous out] :returns Any
  (if (empty? (%assume (or Seq nil) nodes))
      (list args previous false)
      (let [node (first (%assume (or Seq nil) nodes))]
        (cond (not (list? node)) (do (.Append out node) (%cl-run (rest (%assume (or Seq nil) nodes)) args previous out))
              (equals (%cl-character node) "^")
              (if (empty? (%assume (or Seq nil) args))
                  (list args previous true)
                  (%cl-run (rest (%assume (or Seq nil) nodes)) args previous out))
              :else (let [state (if (list? (second node))
                                    (%cl-block node args previous out)
                                    (%cl-simple node args previous out))]
                      (%cl-run (rest (%assume (or Seq nil) nodes)) (first (%assume (or Seq nil) state)) (second (%assume (or Seq nil) state)) out))))))

; (cl-format nil "~{~a~^, ~}" items) gives the text; with true as the destination it is written to the console.
(defn cl-format
  "Formats the arguments with Common Lisp ~ directives: with nil as the destination it gives the text, and with true it is written to the console."
  [destination control & args] :returns (or String nil)
  (unless (or (equals destination nil) (equals destination true))
    (%format-fail "cl-format: the destination must be nil or true"))
  (%assume (or String nil)
           (let [pieces (drop 0 (%assume (or Seq nil) (System.Text.RegularExpressions.Regex:Split
                                                       control "(~(?:'.|[-+]?\\d+|,)*[:@]*[\\s\\S])")))
                 out (new System.Text.StringBuilder)]
             (%cl-run (first (%assume (or Seq nil) (%cl-read (%cl-tokens pieces true) nil (list)))) args nil out)
             (if (some? destination)
                 (System.Console:Write (.ToString out))
                 (.ToString out)))))
