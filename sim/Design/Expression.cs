using System;
using System.Collections.Generic;
using System.Globalization;

namespace LeftBelow.Sim.Design;

/// <summary>A named value of a design, as typed: <c>width = 120</c>, <c>rail = width / 2 - 8 mm</c>.</summary>
public sealed record DesignParameter(string Name, string Expression, string Note = "");

/// <summary>Why an expression has no value.</summary>
public sealed class ExpressionException : Exception
{
    public ExpressionException(string message) : base(message) { }
}

/// <summary>
/// Dimensions the way CAD takes them: numbers in millimetres (or degrees), + - * / and brackets, units
/// (mm, cm, m, in, deg) and the names of the design's parameters, which may use each other.
/// </summary>
public sealed class Expressions
{
    private readonly IReadOnlyList<DesignParameter> _parameters;
    private readonly List<string> _open = new();
    private string _s = "";
    private int _i;

    public Expressions(IReadOnlyList<DesignParameter> parameters) => _parameters = parameters;

    /// <summary>The value in millimetres or degrees.</summary>
    public double Evaluate(string expression)
    {
        (string s, int i) saved = (_s, _i);
        _s = expression;
        _i = 0;
        try
        {
            double v = Sum();
            Space();
            if (_i < _s.Length) throw new ExpressionException($"\"{_s[_i..]}\" is not understood");
            if (!double.IsFinite(v)) throw new ExpressionException("divides by zero");
            return v;
        }
        finally { (_s, _i) = saved; }
    }

    public bool TryEvaluate(string expression, out double value, out string error)
    {
        try
        {
            value = Evaluate(expression);
            error = "";
            return true;
        }
        catch (ExpressionException e)
        {
            value = 0;
            error = e.Message;
            return false;
        }
    }

    /// <summary>A name a parameter may have: letters, digits, underscore, starting with a letter, and not a unit.</summary>
    public static bool ValidName(string name)
    {
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || Unit(name) is not null) return false;
        foreach (char c in name) if (!char.IsAsciiLetterOrDigit(c) && c != '_') return false;
        return true;
    }

    /// <summary>A number for an expression field, at most two decimals, always with a point.</summary>
    public static string Text(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private void Space() { while (_i < _s.Length && _s[_i] == ' ') _i++; }

    private bool Take(char c)
    {
        Space();
        if (_i >= _s.Length || _s[_i] != c) return false;
        _i++;
        return true;
    }

    private double Sum()
    {
        double v = Product();
        while (true)
        {
            if (Take('+')) v += Product();
            else if (Take('-')) v -= Product();
            else return v;
        }
    }

    private double Product()
    {
        double v = Value();
        while (true)
        {
            if (Take('*')) v *= Value();
            else if (Take('/')) v /= Value();
            else return v;
        }
    }

    private double Value()
    {
        if (Take('-')) return -Value();
        if (Take('+')) return Value();
        if (Take('('))
        {
            double v = Sum();
            if (!Take(')')) throw new ExpressionException("a bracket is not closed");
            return v;
        }
        Space();
        int from = _i;
        while (_i < _s.Length && (char.IsAsciiDigit(_s[_i]) || _s[_i] is '.' or ',')) _i++;
        if (_i > from)
        {
            if (!double.TryParse(_s[from.._i].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                throw new ExpressionException($"\"{_s[from.._i]}\" is not a number");
            int back = _i;
            Space();
            if (Unit(Word()) is double k) return n * k;
            _i = back;
            return n;
        }
        string name = Word();
        if (name.Length == 0) throw new ExpressionException(_i < _s.Length ? $"\"{_s[_i..]}\" is not understood" : "a value is missing");
        foreach (DesignParameter p in _parameters)
        {
            if (p.Name != name) continue;
            if (_open.Contains(name)) throw new ExpressionException($"{name} depends on itself");
            _open.Add(name);
            try { return Evaluate(p.Expression); }
            finally { _open.RemoveAt(_open.Count - 1); }
        }
        throw new ExpressionException($"no parameter is called {name}");
    }

    private string Word()
    {
        int from = _i;
        while (_i < _s.Length && (char.IsAsciiLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
        return _s[from.._i];
    }

    private static double? Unit(string s) => s switch { "mm" => 1, "cm" => 10, "m" => 1000, "in" => 25.4, "deg" => 1, _ => null };
}
