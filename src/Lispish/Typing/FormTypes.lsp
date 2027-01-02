; The types of the parts of special forms and library macros, written as in LibraryTypes.lsp. A part that is an
; expression has the type of what it gives, and one that is taken as written, such as a name, has the type of what is
; written. They describe: nothing here is checked, before running or while it runs.
; A form with a part that no type can say yet, such as a list of bindings, clauses, a pattern or a place, is left on
; tests/Lispish.Tests/untyped.txt whole.

'(
; control: a condition is a Boolean, and cond also takes :else
(if [test Boolean then Any else Any])
(cond [test (or Boolean (one-of :else)) result Any])
(case [x Any value Any result Any default Any])
(and [expr Boolean])
(or [expr Boolean])
(?? [x Any others Any])
(do [expr Any])
(recur [argument Any])

; errors
(throw [exception System.Exception])
(raise-error [message Any title Any blame Symbol expected Any actual Any explanation Any label Any hint Any
              exception System.Exception fix Any fixes (or Seq nil) fix-title Any confidence (one-of :certain :likely :suggestion)])
(check-arg [parameter Symbol test Boolean expected Any option Any])
(check-on-error [parameter Symbol test Boolean expected Any expression Any])

; definitions that are a name and no more
(def [name (or Symbol List) value Any])
(deprecate [name Symbol ":since" Keyword version String use Symbol])
(defunion-types [Name Symbol Type Symbol])
(defconversion [":explicit?" Keyword "[(name :type From)]" Vector ":returns" Keyword To Symbol body Any])

; code as data
(quote [x Any])
(quasiquote [template Any])
(unquote [x Any])
(unquote-splicing [list (or Seq nil)])
(macroexpand [code Any])
(macroexpand-1 [code Any])
(macroexpand-all [code Any])

; delayed, asynchronous and transactional work
(lazy-seq [body (or Seq nil)] LazySeq)
(await [task Any])
(go [body Any])
(<! [ch Chan])
(>! [ch Chan value Any])
(delay-async [ms (or Integer System.TimeSpan)])
(dosync [isolation (one-of :snapshot :serializable) body Any])
(dosync-async [isolation (one-of :snapshot :serializable) body Any])
(after-commit [body Any])

; .NET: a type is named as it is written
(new [Type Symbol argument Any])
(as [Type Symbol value Any])
(cast [Type Symbol value Any])
(typeof [Type Symbol])
(mutable-set [Type Symbol item Any])
(base [.Method Symbol object Any argument Any])
(raise-event [object Any Name Symbol argument Any])

; asking about the program
(check [form Any])
(infer [expression Any])
(unknowns [module Symbol])
(language [types Keyword])
(strict-check [module Symbol])
(values-of [type (or Symbol List)])
(doc [name (or Symbol String)])
(signature [name (or Symbol String)])
(meta [name Any])
(meta-of [name Any key Any])
(names ["kind..." Keyword option Any])
(types [namespace-or-module (or Symbol List) recursive Keyword option Any])
(namespaces [namespace (or Symbol List) recursive Keyword option Any])
(reflect [type Symbol "static|:instance|:all" Keyword option Any])
(needs [name Symbol])

; strings
(fstr [part Any])
)
