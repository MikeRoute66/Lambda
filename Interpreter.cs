using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;

namespace LambdaDiagrams
{
    public sealed class Evaluation
    {
        public Term Term;
        public string Expression, Value;
        public int Steps;
        public int BetaSteps, MathSteps;
        public Reduction Motion;
    }
    public sealed class Reduction
    {
        public string Redex, Parameter;
        public string Kind = "beta", Description;
        public readonly List<string> Targets = new List<string>();
    }
    public sealed class Interpreter
    {
        readonly Stopwatch timer = Stopwatch.StartNew();
        readonly HashSet<string> names = new HashSet<string>();
        int work, fresh;
        int betaSteps;
        Reduction motion;
        void Tick(int depth)
        {
            if (depth > 180) throw new FormatException("Evaluation reached the nesting limit of 180.");
            if (++work > 5000000 || timer.ElapsedMilliseconds > 5000) throw new FormatException("Evaluation reached its work/time limit. Try a smaller expression.");
        }
        int Inspect(Term term, int depth)
        {
            Tick(depth);
            var v = term as Variable;
            if (v != null) { names.Add(v.Name); return 1; }
            var l = term as Abstraction;
            int count;
            if (l != null) { names.Add(l.Name); count = 1 + Inspect(l.Body, depth + 1); }
            else { var a = (Application)term; count = 1 + Inspect(a.Function, depth + 1) + Inspect(a.Argument, depth + 1); }
            if (count > 100000) throw new FormatException("Evaluation reached the 100,000-node size limit.");
            return count;
        }
        bool Free(Term term, string name, int depth)
        {
            Tick(depth);
            var v = term as Variable; if (v != null) return v.Name == name;
            var l = term as Abstraction; if (l != null) return l.Name != name && Free(l.Body, name, depth + 1);
            var a = (Application)term; return Free(a.Function, name, depth + 1) || Free(a.Argument, name, depth + 1);
        }
        Term Substitute(Term term, string name, Term value, int depth)
        {
            Tick(depth);
            var v = term as Variable; if (v != null) return v.Name == name ? value : v;
            var l = term as Abstraction;
            if (l != null)
            {
                if (l.Name == name || !Free(l.Body, name, depth + 1)) return l;
                string parameter = l.Name; Term body = l.Body;
                if (Free(value, parameter, depth + 1))
                {
                    string replacement;
                    do { replacement = "_v" + fresh++; } while (!names.Add(replacement));
                    body = Substitute(body, parameter, new Variable(replacement), depth + 1);
                    parameter = replacement;
                }
                return new Abstraction(parameter, Substitute(body, name, value, depth + 1));
            }
            var a = (Application)term;
            return new Application(Substitute(a.Function, name, value, depth + 1), Substitute(a.Argument, name, value, depth + 1));
        }
        void Targets(Term term, string parameter, string path, List<string> targets, int depth)
        {
            Tick(depth);
            var variable = term as Variable;
            if (variable != null) { if (variable.Name == parameter) targets.Add(path); return; }
            var lambda = term as Abstraction;
            if (lambda != null) { if (lambda.Name != parameter) Targets(lambda.Body, parameter, path + "b", targets, depth + 1); return; }
            var app = (Application)term;
            Targets(app.Function, parameter, path + "f", targets, depth + 1);
            Targets(app.Argument, parameter, path + "a", targets, depth + 1);
        }
        bool Step(Term term, out Term result, int depth, string path)
        {
            Tick(depth); result = term;
            var a = term as Application;
            if (a != null)
            {
                var function = a.Function as Abstraction;
                if (function != null)
                {
                    motion = new Reduction { Redex = path, Parameter = function.Name };
                    Targets(function.Body, function.Name, path + "fb", motion.Targets, depth + 1);
                    result = Substitute(function.Body, function.Name, a.Argument, depth + 1); return true;
                }
                Term reduced;
                if (Step(a.Function, out reduced, depth + 1, path + "f")) { result = new Application(reduced, a.Argument); return true; }
                if (Step(a.Argument, out reduced, depth + 1, path + "a")) { result = new Application(a.Function, reduced); return true; }
            }
            var l = term as Abstraction;
            if (l != null)
            {
                Term reduced;
                if (Step(l.Body, out reduced, depth + 1, path + "b")) { result = new Abstraction(l.Name, reduced); return true; }
            }
            return false;
        }
        public static Evaluation Evaluate(Term term) { return Evaluate(term, null); }
        static Evaluation Snapshot(Term term, int steps)
        {
            return new Evaluation { Term = term, Expression = Print(term), Value = Number(term), Steps = steps };
        }
        void Emit(Term term, int steps, Action<Evaluation> onStep)
        {
            if (onStep == null) return;
            // Rendering and network backpressure are not interpreter computation.
            timer.Stop();
            try { Evaluation frame = Snapshot(term, steps); frame.Motion = steps == 0 ? null : motion; frame.BetaSteps = betaSteps; onStep(frame); }
            finally { timer.Start(); }
        }
        public static Evaluation Evaluate(Term term, Action<Evaluation> onStep)
        {
            var engine = new Interpreter(); int steps = 0;
            engine.Inspect(term, 0);
            engine.Emit(term, 0, onStep);
            Term next;
            while (engine.Step(term, out next, 0, "r"))
            {
                if (++steps > 1000) throw new FormatException("Evaluation reached the 1,000-step limit; this expression may not terminate.");
                engine.betaSteps++;
                term = next; engine.Inspect(term, 0);
                engine.Emit(term, steps, onStep);
            }
            Evaluation result = Snapshot(term, steps); result.BetaSteps = engine.betaSteps; return result;
        }
        public static string Print(Term term)
        {
            var v = term as Variable; if (v != null) return v.Name;
            var l = term as Abstraction; if (l != null) return "λ" + l.Name + "." + Print(l.Body);
            var a = (Application)term;
            return "(" + Print(a.Function) + ") (" + Print(a.Argument) + ")";
        }
        static bool Natural(Term term, out BigInteger value)
        {
            value = BigInteger.Zero;
            var f = term as Abstraction; if (f == null) return false;
            var x = f.Body as Abstraction; if (x == null) return false;
            Term body = x.Body;
            while (body is Application)
            {
                var a = (Application)body; var v = a.Function as Variable;
                if (f.Name == x.Name || v == null || v.Name != f.Name) return false;
                value++; body = a.Argument;
            }
            var last = body as Variable; return last != null && last.Name == x.Name;
        }
        public static string Number(Term term)
        {
            NumericValue value; return TryNumber(term, out value) ? value.ToString() : null;
        }
        public static bool TryNumber(Term term, out NumericValue value)
        {
            value = null; BigInteger natural;
            if (Natural(term, out natural)) { value = new NumericValue(natural, BigInteger.One); return true; }
            var p = term as Abstraction;
            if (p == null) return false;
            var parts = new List<Term>(); Term body = p.Body;
            while (body is Application) { var app = (Application)body; parts.Insert(0, app.Argument); body = app.Function; if (parts.Count > 3) return false; }
            var head = body as Variable;
            if (head == null || head.Name != p.Name || parts.Count < 2) return false;
            BigInteger positive, negative, denominator = BigInteger.One;
            if (!Natural(parts[0], out positive) || !Natural(parts[1], out negative)) return false;
            if (parts.Count == 3 && (!Natural(parts[2], out denominator) || denominator.IsZero)) return false;
            value = new NumericValue(positive - negative, denominator); return true;
        }
    }
}
