# Lambda // The Diagram Arcade

An HTML5 portal with a C# lambda-calculus parser, normal-order beta interpreter, and animated Tromp diagrams. Black background, white monospace text, maroon accents, and static CRT scanlines. No external packages or assets are required.

## Run

On Windows with .NET Framework 4.8:

```powershell
.\build.ps1
.\LambdaDiagrams.exe
```

The Windows executable runs without a terminal and opens http://localhost:5080 in your default browser. **Quit App** stops the background server; closing the tab alone leaves it running. Optional arguments: `5081` for another port, `--no-browser` for headless use. Windows startup failures show a dialog.

Saved expressions live in `data/expressions.xml` beside the executable and survive app restarts and rebuilds. Keep that directory when moving the app. Use `--data-directory="C:\path\to\folder"` or `LAMBDA_DATA_DIRECTORY` to select another location; the command-line option takes precedence. The data directory is excluded from source control.

With the .NET 8 SDK, including on macOS or Linux, run `dotnet run --project LambdaDiagrams.csproj`. Open the server URL, rather than opening the HTML file directly. The server listens on loopback only.

## Prefix functions throughout

Every function comes before its arguments, including arithmetic symbols. There is no infix arithmetic, special operator precedence, or implicit arity-based grouping. Application always associates left: `f x y` means `(f x) y`. Parentheses group a nested call.

```text
+ 2 3                    → 5
* 3 4                    → 12
+ 2 (* 3 4)              → 14
* (+ 2 3) 4              → 20
- 5 2                    → 3
- 3 5                    → 0
/ 4 2                    → 2
/ 1 2                    → 0
% 5 2                    → 1
^ 2 3                    → 8
(λx.* x x) 5             → 25
(λf x.f (f x)) (λx.+ x 1) 2  → 4
```

`+ 2` is a partial application; `(+ 2) 3` returns five. `+ 2 * 3 4` is a chain of left-associated applications, not an implicitly nested call. Use `+ 2 (* 3 4)` for the latter. An old infix-looking term such as `2 + 3` remains valid lambda syntax, but means `(2 +) 3`, not arithmetic addition: numerals are themselves functions, and symbols may be passed as arguments.

Symbols and names are interchangeable in all application positions:

| Symbol | Name | Church natural-number operation |
| --- | --- | --- |
| `+` | `add` | Addition |
| `*` | `multiply` | Multiplication |
| `^` | `power` | Exponentiation |
| `-` | `subtract` | Repeated predecessor, stopping at zero |
| `/` | `divide` | Integer quotient by recursive subtraction |
| `%` | `modulo` | Remainder by recursive subtraction |

## Everything is a lambda term

Symbols and names expand into ordinary, closed lambda expressions before drawing. They do not appear as opaque operator leaves. The interpreter contains no arithmetic evaluator or numeric substitution shortcuts. Every reduction is a capture-avoiding beta substitution, including inside functions and numeral encodings.

```text
add      = λm n f x.m f (n f x)
multiply = λm n f.m (n f)
power    = λm n f x.n m f x
```

Functions can be drawn alone, passed as arguments, or applied to other functions:

```text
*                            draw the multiplication function
multiply                     same function
+ * *                        add multiplication to itself
add multiply multiply        the same application using names
(+) (*) (*)                  optional parentheses around symbols
(+ * *) f x y                apply the resulting function
```

`+ * *` normalizes in seven beta reductions to a term alpha-equivalent to `λf.λx.λa.f (f (x a))`. It is a function, so its numeric result is intentionally absent. Applying it to `f x y` gives `f (f (x y))`.

Named macros are scope-aware: `λmultiply.multiply` is the identity function because the binder shadows the library name. Definitions are closed, so expansion cannot capture caller variables.

Other names: `successor`, `predecessor`, `zero`, `iszero`, `lessEqual`, `true`, `false`, `pair`, `first`, `second`, `negate`, `fix`. `divide` and `modulo` expand a fixed-point combinator and their recursive lambda implementation. Division/remainder by zero can diverge and will hit evaluation limits. The chosen power definition makes `^ 0 0` normalize to one.

## Numerals and data encodings

Unsigned integers are Church numerals: `0 = λf.λx.x`, `3 = λf.λx.f (f (f x))`. Numerals through 32 expand directly; larger literals use pure doubling/successor lambda expressions proportional to their bit length. These also normalize by beta reduction, with no cached numeric values stopping reduction early.

An attached minus denotes a signed literal: `-3` constructs a Church pair equivalent to `λp.p 0 3`. A separated minus is the subtraction function: `- 5 2` returns three, and `- 5` is a partially applied function. Use `negate 3` or `negate (+ 1 2)` to explicitly construct a negative pair. Plus always denotes addition: `+3` is addition applied to three, not a unary-positive literal.

Decimal literals such as `0.25` encode rational triples `λp.p positive negative denominator`, and can be drawn and decoded as data. Standard natural-number operators are untyped Church functions, not overloaded signed/rational arithmetic. Using them on arbitrary data may return a different function. Appropriate functions on signed-pair or rational-triple components are needed for arithmetic on those encodings.

Variable names begin with letters or underscores and may contain letters, digits, underscores, and apostrophes. Separate names with spaces: `xy` is one variable. Lambda syntax accepts `λx.body`, `\x.body`, and multiple binders such as `λx y.x`. An abstraction's body extends as far right as possible.

## Saved names and copying

The final product bar has **Copy Expression**, which copies the exact expanded lambda normal form. It stays disabled during evaluation and after input changes, so an intermediate or stale expression cannot be mistaken for the final result. Clipboard access uses the browser clipboard API with a selection-based fallback.

Under **Saved Expressions**, enter a custom name, choose **Input expression** or **Final result**, and select **Save Name**. Saving an existing name changes the button to **Update Name**. For example, save `λx.* x x` as `square`, then evaluate `square 5` to get 25. Click a saved name to load it, or type it inside any prefix expression. The delete button removes a saved name.

Saved definitions may refer to other saved definitions. Updating a name updates those dependent definitions on the next generation/evaluation. Names persist across page reloads and app restarts. Names follow variable syntax, with a maximum of 64 characters; standard Church toolbox names are reserved. Local lambda binders shadow saved names. Open expressions are supported without accidental capture: if `outside` is saved as `x`, `λx.outside x` expands to a term equivalent to `λz.x z`, keeping the saved `x` free.

Cycles are rejected; use `fix` for explicit recursion. A name referenced by another saved definition cannot be deleted until its dependents are updated or deleted. Saves are validated before atomically replacing the data file; a rejected save leaves previous definitions intact. Definitions are shared by browsers connected to this local server.

## Playback and diagrams

**Generate diagram** (Ctrl+Enter or Cmd+Enter) draws expanded input without reducing it. **Evaluate expression** streams every beta reduction from step zero. Argument subdiagrams move to the variable occurrences they replace, duplicating when necessary. Maroon routes show destinations; shadowed occurrences are excluded. Remaining lines interpolate into place, while removed binders, links, and unused arguments fade away.

Pause freezes movement; Step finishes the current reduction or advances one reduction while paused. Stop restores the last complete intermediate diagram. Editing input or loading a preset cancels playback. Reduced-motion preferences disable movement while preserving every step. SVG export becomes available after completion.

Zoom accepts any positive percentage, including values below 10%. The minus/plus buttons scale proportionally; the percentage field allows direct input. There is no fixed lower zoom limit. Fit also scales below 10% when needed. The upper zoom limit remains 400%.

Diagrams follow [John Tromp's notation](https://tromp.github.io/cl/diagrams.html): abstraction bars, vertical references reaching their nearest binder, and application links joining operand roots. Only genuine free variables are labeled. All library functions use these same structures.

## Limits and endpoints

Limits: 1,000,000 input characters, 100,000 expanded parser/evaluation nodes (previously 5,000 evaluation nodes), 100 significant literal digits, 1,000 beta steps, 180 tree/recursive levels, 5,000,000 interpreter work units, five seconds of interpreter computation, and a 16 MB trace. Rendering, networking, and playback are excluded from the computation timer. Large Church normal forms, such as `^ 2 10`, may hit depth or trace limits despite the higher node budget. Incomplete evaluation never reports a partial value as final.

- `POST /api/diagram`: expression text to expanded SVG.
- `POST /api/evaluate`: expression text to normal-form/value/count/SVG JSON.
- `POST /api/evaluate/stream`: newline-delimited step frames, then complete or error.
- `POST /api/shutdown`: stop the app.
- `GET /api/expressions`: saved names and their source expressions as JSON.
- `POST /api/expressions`: URL-encoded `name` and `expression` to save/update a definition.
- `POST /api/expressions/delete`: URL-encoded `name` to delete a definition.

Frames identify the redex, parameter, and substitution occurrence paths. SVG `data-node` and `data-part` attributes map strokes into each destination. Every motion kind is beta; the API compatibility field `mathSteps` is always zero.

## Verify

```powershell
.\test.ps1
.\test-web.ps1
# Optional: installed Edge, headless
.\test-browser.ps1
```

Checks cover prefix parsing, grouping, partial application, pure-beta arithmetic, macros, capture avoidance, motion, SVG validity, a 65,535-node expression, saved-name persistence/dependencies/cycles, routes, shutdown, and browser playback. Browser tests check exact result copying, stale-copy disabling, direct/proportional zoom below 10%, saving inputs and results, reuse of custom words, and persistence after reload. Web tests restart the server to verify disk persistence. Test data and browser artifacts stay under ignored `.browser-qa/`, separate from the user's library.
