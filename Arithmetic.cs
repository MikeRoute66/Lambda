using System;
using System.Globalization;
using System.Numerics;

namespace LambdaDiagrams
{
    // Numeric data encoding/recognition only; the evaluator never calculates
    // arithmetic here. Every computation runs through lambda substitution.
    public sealed class NumericValue
    {
        public readonly BigInteger Numerator, Denominator;
        public NumericValue(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.IsZero) throw new FormatException("Division by zero is undefined.");
            if (denominator.Sign < 0) { numerator = -numerator; denominator = -denominator; }
            BigInteger gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
            Numerator = numerator / gcd; Denominator = denominator / gcd;
            if (BigInteger.Abs(Numerator).ToString().Length > 100 || Denominator.ToString().Length > 100)
                throw new FormatException("Arithmetic result exceeds the 100-digit numeric limit.");
        }
        public override string ToString()
        {
            return Numerator.ToString(CultureInfo.InvariantCulture) + (Denominator.IsOne ? "" : "/" + Denominator.ToString(CultureInfo.InvariantCulture));
        }
    }
}
