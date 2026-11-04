using System;
using System.Linq;
using System.Xml;
using LambdaDiagrams;

static class Tests
{
    static int count;
    static string Canonical(Term term, System.Collections.Generic.List<string> bound)
    {
        var variable = term as Variable;
        if (variable != null) { int index = bound.LastIndexOf(variable.Name); return index < 0 ? "free:" + variable.Name : "bound:" + (bound.Count - index - 1); }
        var lambda = term as Abstraction;
        if (lambda != null) { bound.Add(lambda.Name); string body = Canonical(lambda.Body, bound); bound.RemoveAt(bound.Count - 1); return "λ(" + body + ")"; }
        var app = (Application)term; return "(" + Canonical(app.Function, bound) + "," + Canonical(app.Argument, bound) + ")";
    }
    static bool Equivalent(Term a, Term b) { return Canonical(a, new System.Collections.Generic.List<string>()) == Canonical(b, new System.Collections.Generic.List<string>()); }
    static Term Balanced(int levels) { if (levels == 0) return new Variable("x"); return new Application(Balanced(levels - 1), Balanced(levels - 1)); }
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); count++; }
    static void Invalid(string text)
    {
        try { Parser.Parse(text); throw new Exception("Accepted invalid expression: " + text); }
        catch (FormatException) { count++; }
    }
    public static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
    static void Run()
    {
        var identity = (Abstraction)Parser.Parse("λx.x");
        Check(((Variable)identity.Body).Name == "x", "Identity parsing");
        var app = (Application)Parser.Parse("f x y");
        Check(app.Function is Application && ((Variable)app.Argument).Name == "y", "Left associativity");
        Check(((Abstraction)Parser.Parse("\\x y.x y")).Body is Abstraction, "Multiple binders");
        Check(((Abstraction)Parser.Parse("λx.x y")).Body is Application, "Abstraction scope");
        Check(((Variable)Parser.Parse("alpha_1'")).Name == "alpha_1'", "Names");
        var diagram = Diagram.Create(Parser.Parse("λx.λx.x"));
        Check(diagram.Lines.Any(l => l.X1 == l.X2 && l.Y1 == 82), "Shadowed reference binds to inner lambda");
        Check(diagram.Labels.Count == 0, "Closed term has no free names");
        Check(Diagram.Create(Parser.Parse("λx.x y")).Labels.Single().Text == "y", "Free variable");
        foreach (var expression in new[] { "λx.x", "λx.λy.x", "λf.λx.f (f x)", "λx.λy.λz.(x z) (y z)", "λf.(λx.f (x x)) (λx.f (x x))", "f (λx.x)" })
        {
            var d = Diagram.Create(Parser.Parse(expression));
            var xml = new XmlDocument(); xml.LoadXml(d.Svg());
            Check(xml.DocumentElement.LocalName == "svg", "Valid SVG");
            Check(d.Lines.All(l => l.X1 >= 0 && l.X2 < d.Width && l.Y1 >= 0 && l.Y2 < d.Height), "Drawing bounds");
        }
        foreach (var text in new[] { "", "λx", "λ.x", "x)", "(x", "()", "λx.", "\\x y" }) Invalid(text);
        Invalid(new string('(', 200) + "x" + new string(')', 200));
        Invalid(new string('x', 1000001));
        foreach (var number in new[] { "0", "1", "2", "12", "32", "33", "64", "100", "0003", "-3", "-0" })
        {
            var result = Interpreter.Evaluate(Parser.Parse(number));
            Check(result.Value == int.Parse(number).ToString(), "Integer round trip: " + number);
            Check(Diagram.Create(result.Term).Labels.Count == 0, "Integer is closed: " + number);
        }
        Check(Diagram.Create(Parser.Parse("100000000000000000000")).Lines.Count < 5000, "Large integer compact diagram");
        Check(Interpreter.Evaluate(Parser.Parse("(λm n f x.m f (n f x)) 2 3")).Value == "5", "Church addition");
        Check(Interpreter.Evaluate(Parser.Parse("(λm n f.m (n f)) 3 4")).Value == "12", "Church multiplication");
        Check(Interpreter.Evaluate(Parser.Parse("(λx.x) 7")).Value == "7", "Apply identity to integer");
        Check(Interpreter.Evaluate(Parser.Parse("(λx.3) ((λx.x x) (λx.x x))")).Value == "3", "Normal order discards divergent argument");
        var capture = Interpreter.Evaluate(Parser.Parse("(λx.λy.x) y"));
        Check(((Abstraction)capture.Term).Name != "y" && ((Variable)((Abstraction)capture.Term).Body).Name == "y", "Capture-avoiding substitution");
        Check(Diagram.Create(capture.Term).Labels.Single().Text == "y", "Free variable preserved through evaluation");
        Check(Interpreter.Evaluate(Parser.Parse("(λx.λx.x) y")).Expression == "λx.x", "Substitution respects shadowing");
        Check(Interpreter.Evaluate(Parser.Parse("λy.(λx.x) y")).Expression == "λy.y", "Reduction under lambda");
        Check(Interpreter.Evaluate(Parser.Parse("f 2")).Value == null, "Non-numeric result");
        Check(Interpreter.Evaluate(Parser.Parse("λx.λy.x")).Value == null, "True is not a number");
        Check(Interpreter.Evaluate(Parser.Parse("(λx.x) (-5)")).Value == "-5", "Signed pair evaluation");
        foreach (var text in new[] { "+ 2 ()", "3..5", "2abc", "λ3.3", new string('9', 101) }) Invalid(text);
        try { Interpreter.Evaluate(Parser.Parse("(λx.x x) (λx.x x)")); throw new Exception("Divergent term did not stop"); }
        catch (FormatException ex) { Check(ex.Message.Contains("limit"), "Divergence bounded"); }
        Check(Interpreter.Evaluate(Parser.Parse("3")).Value == "3", "Evaluator usable after limit");
        var trace = new System.Collections.Generic.List<Evaluation>();
        var traced = Interpreter.Evaluate(Parser.Parse("(λx.x) ((λy.y) 2)"), trace.Add);
        Check(trace.Count == traced.Steps + 1 && traced.Steps == 2, "Trace includes initial state and every beta reduction");
        Check(trace.Select((frame, index) => frame.Steps == index).All(ok => ok), "Trace steps contiguous");
        Check(trace[0].Expression != trace[1].Expression && trace[1].Expression != trace[2].Expression, "Each beta step has its own expression");
        Check(trace[trace.Count - 1].Expression == traced.Expression && traced.Value == "2", "Trace finishes at evaluator result");
        var normalTrace = new System.Collections.Generic.List<Evaluation>();
        Check(Interpreter.Evaluate(Parser.Parse("2"), normalTrace.Add).Steps == 0 && normalTrace.Count == 1, "Normal form has only initial frame");
        int divergentFrames = 0;
        try { Interpreter.Evaluate(Parser.Parse("(λx.x x) (λx.x x)"), delegate(Evaluation frame) { divergentFrames++; }); }
        catch (FormatException) { Check(divergentFrames == 1001, "Divergent trace emits each allowed reduction then stops"); }
        var motionTrace = new System.Collections.Generic.List<Evaluation>();
        Interpreter.Evaluate(Parser.Parse("(λx.x x) (λz.z)"), motionTrace.Add);
        Check(motionTrace[0].Motion == null, "Initial state has no substitution");
        var motion = motionTrace[1].Motion;
        Check(motion.Redex == "r" && motion.Parameter == "x", "Motion identifies actual redex and parameter");
        Check(motion.Targets.SequenceEqual(new[] { "rfbf", "rfba" }), "Duplicated argument has both substitution destinations");
        motionTrace.Clear();
        Interpreter.Evaluate(Parser.Parse("(λx.λx.x) y"), motionTrace.Add);
        Check(motionTrace[1].Motion.Targets.Count == 0, "Shadowed variable is not an animation destination");
        motionTrace.Clear();
        Interpreter.Evaluate(Parser.Parse("λz.(λx.x) z"), motionTrace.Add);
        Check(motionTrace[1].Motion.Redex == "rb" && motionTrace[1].Motion.Targets.Single() == "rbfb", "Nested redex occurrence paths");
        motionTrace.Clear();
        Interpreter.Evaluate(Parser.Parse("(λx.λy.x) y"), motionTrace.Add);
        Check(motionTrace[1].Motion.Targets.Single() == "rfbb", "Alpha-renaming preserves substitution paths");
        var paths = Diagram.Create(Parser.Parse("(λx.x x) (λz.z)"));
        Check(paths.Lines.Any(line => line.Node == "rfbf" && line.Part == "variable") && paths.Lines.Any(line => line.Node == "rab" && line.Part == "variable"), "Diagram identifies target and argument strokes");
        Check(paths.Lines.Select(line => line.Node + ":" + line.Part).Distinct().Count() == paths.Lines.Count, "Every SVG stroke has a unique occurrence identity");
        string[,] math = {
            { "+ 2 (* 3 4)", "14" }, { "* (+ 2 3) 4", "20" }, { "- (- 10 3) 2", "5" }, { "^ 2 (^ 2 2)", "16" },
            { "negate (^ 2 2)", "-4" }, { "^ 2 0", "1" }, { "- 3 5", "0" }, { "/ 4 2", "2" }, { "% 5 2", "1" },
            { "/ 1 2", "0" }, { "0.25", "1/4" }, { "negate 2", "-2" },
            { "(λx.* x x) 5", "25" }, { "(λx.+ x 1) (* 2 3)", "7" },
            { "(λx.3) (/ 1 0)", "3" }, { "(λf x.f (f x)) (λx.+ x 1) 2", "4" },
            { "add 2 3", "5" }, { "multiply 3 4", "12" }, { "+ 2 3", "5" }, { "* 3 4", "12" }
        };
        for (int index = 0; index < math.GetLength(0); index++)
        {
            var result = Interpreter.Evaluate(Parser.Parse(math[index, 0]));
            Check(result.Value == math[index, 1], "Math: " + math[index, 0] + " = " + result.Value);
            Check(result.Steps == result.BetaSteps && result.MathSteps == 0, "All arithmetic steps are beta reductions");
        }
        foreach (var expression in new[] { "/ 1 0", "% 1 0", "^ 2 10" })
        {
            try { Interpreter.Evaluate(Parser.Parse(expression)); throw new Exception("Expected a reduction limit for: " + expression); }
            catch (FormatException) { count++; }
        }
        Check(Interpreter.Evaluate(Parser.Parse("λx.+ x 1")).Value == null, "Symbolic math remains a function");
        Check(Diagram.Create(Parser.Parse("+ x 1")).Labels.Count == 1, "Expanded operators are closed terms");
        var mathTrace = new System.Collections.Generic.List<Evaluation>();
        var mathResult = Interpreter.Evaluate(Parser.Parse("(λx.+ x 1) 2"), mathTrace.Add);
        Check(mathTrace.Skip(1).All(frame => frame.Motion.Kind == "beta"), "Math trace contains only beta substitutions");
        Check(mathResult.MathSteps == 0 && mathResult.BetaSteps > 1, "Arithmetic is fully reduced through lambdas");
        Check(Equivalent(Parser.Parse("*"), Parser.Parse("λm.λn.λf.m (n f)")), "Standalone symbol expands to Church multiplication");
        Check(Equivalent(Parser.Parse("λmultiply.multiply"), Parser.Parse("λx.x")), "Bound library name shadows the macro");
        Check(Equivalent(Interpreter.Evaluate(Parser.Parse("(λadd.add) multiply")).Term, Parser.Parse("multiply")), "Library macros are first-class arguments");
        var higher = Interpreter.Evaluate(Parser.Parse("+ * *"));
        Check(higher.Value == null && Equivalent(higher.Term, Parser.Parse("λf.λx.λa.f (f (x a))")), "Adding multiplication to itself returns the expected higher-order function");
        Check(Equivalent(higher.Term, Interpreter.Evaluate(Parser.Parse("add multiply multiply")).Term), "Prefix symbols and named functions agree");
        Check(Equivalent(Interpreter.Evaluate(Parser.Parse("(+ * *) f x y")).Term, Parser.Parse("f (f (x y))")), "Higher-order result remains callable");
        Check(Diagram.Create(Parser.Parse("+ * *")).Labels.Count == 0, "Higher-order arithmetic diagram has no opaque operator labels");
        foreach (var pair in new[] {
            new[] { "+ * *", "add multiply multiply" },
            new[] { "* + -", "multiply add subtract" },
            new[] { "+ + +", "add add add" },
            new[] { "+ - -", "add subtract subtract" },
            new[] { "* * *", "multiply multiply multiply" },
            new[] { "+ / %", "add divide modulo" },
            new[] { "+ ^ *", "add power multiply" },
            new[] { "+ * (* * *)", "add multiply (multiply multiply multiply)" },
            new[] { "(+ * *) f x y", "(add multiply multiply) f x y" },
            new[] { "+ 2 *", "add 2 multiply" },
            new[] { "- 5", "subtract 5" }
        }) Check(Equivalent(Parser.Parse(pair[0]), Parser.Parse(pair[1])), "Symbols use ordinary prefix application: " + pair[0]);
        Check(!Equivalent(Parser.Parse("2 + 3"), Parser.Parse("+ 2 3")), "No infix interpretation remains");
        Check(Equivalent(Parser.Parse("2 + 3"), Parser.Parse("(2 +) 3")), "All applications associate left");
        Check(Equivalent(Parser.Parse("+2 3"), Parser.Parse("+ 2 3")), "Plus is always a function, not unary sign");
        Check(Interpreter.Evaluate(Parser.Parse("(+ 2) 3")).Value == "5", "Partial application remains usable");
        Term large = Balanced(15);
        Check(Interpreter.Evaluate(large).Steps == 0, "65,535-node term exceeds old 5,000-node budget and evaluates");
        Check(Equivalent(Parser.Parse(Interpreter.Print(large)), large), "Large copied expressions parse beyond the old character budget");
        string folder = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".browser-qa", "store-" + Guid.NewGuid().ToString("N"));
        string file = System.IO.Path.Combine(folder, "expressions.xml");
        try
        {
            var store = new ExpressionStore(file);
            store.Save("square", "λx.* x x");
            Check(Interpreter.Evaluate(Parser.Parse("square 5", store.Snapshot())).Value == "25", "Custom word expands to saved expression");
            store.Save("again", "λx.square (square x)");
            Check(Interpreter.Evaluate(Parser.Parse("again 2", store.Snapshot())).Value == "16", "Saved definitions may reference other saved words");
            store.Save("square", "λx.+ x 1");
            Check(Interpreter.Evaluate(Parser.Parse("again 2", store.Snapshot())).Value == "4", "Updating a definition updates its dependents");
            store.Save("outside", "x");
            Check(Equivalent(Parser.Parse("λx.outside x", store.Snapshot()), Parser.Parse("λz.x z")), "Open saved expressions expand without variable capture");
            Check(Equivalent(Parser.Parse("λsquare.square", store.Snapshot()), Parser.Parse("λx.x")), "Local binder shadows saved word");
            var reopened = new ExpressionStore(file);
            Check(reopened.Snapshot()["square"] == "λx.+ x 1" && Interpreter.Evaluate(Parser.Parse("square 2", reopened.Snapshot())).Value == "3", "Saved words persist across store restarts");
            store.Save("circleA", "circleB");
            try { store.Save("circleB", "circleA"); throw new Exception("Allowed cyclic aliases"); } catch (FormatException) { count++; }
            Check(!store.Snapshot().ContainsKey("circleB"), "Failed save leaves persistent state unchanged");
            try { store.Save("multiply", "λx.x"); throw new Exception("Overwrote standard library"); } catch (FormatException) { count++; }
            try { store.Save("2bad", "λx.x"); throw new Exception("Allowed invalid name"); } catch (FormatException) { count++; }
            try { store.Delete("square"); throw new Exception("Deleted a referenced alias"); } catch (FormatException) { count++; }
            store.Delete("again"); store.Delete("square");
            Check(!new ExpressionStore(file).Snapshot().ContainsKey("square"), "Deletion persists across restarts");
        }
        finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder); }
        Console.WriteLine("Passed " + count + " checks.");
    }
}
