using System.Globalization;

namespace ElasticBreath.App.Services;

/// <summary>
/// 安全的轻量算术表达式求值器：支持 + - * / ()、一元正负号与小数，
/// 内置最大长度与递归深度保护，杜绝深层嵌套导致的栈溢出。
/// </summary>
public static class ExpressionEvaluator
{
    public const int MaxLength = 256;
    public const int MaxDepth = 64;

    /// <summary>
    /// 尝试求值算术表达式。成功返回 true 与结果，失败返回 false 与错误标识。
    /// </summary>
    public static bool TryEvaluate(string? text, out double value, out string error)
    {
        value = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty";
            return false;
        }

        if (text.Length > MaxLength)
        {
            error = "too_long";
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var valid = char.IsWhiteSpace(ch)
                || char.IsAsciiDigit(ch)
                || ch is '+' or '-' or '*' or '/' or '(' or ')' or '.';
            if (!valid)
            {
                error = "invalid_char";
                return false;
            }
        }

        try
        {
            var parser = new Parser(text);
            value = parser.Parse();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                value = 0;
                error = "nan_or_inf";
                return false;
            }

            // 归一化负零（-0.0 -> 0.0）
            if (value == 0)
            {
                value = 0;
            }

            return true;
        }
        catch (DepthExceededException)
        {
            value = 0;
            error = "too_deep";
            return false;
        }
        catch (DivideByZeroException)
        {
            value = 0;
            error = "divide_zero";
            return false;
        }
        catch
        {
            value = 0;
            error = "syntax";
            return false;
        }
    }

    private sealed class DepthExceededException : Exception
    {
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        private int _depth;

        public Parser(string s)
        {
            _s = s;
        }

        public double Parse()
        {
            var value = ParseExpression();
            SkipWs();
            if (_i != _s.Length)
            {
                throw new FormatException();
            }

            return value;
        }

        private double ParseExpression()
        {
            EnterDepth();
            try
            {
                var value = ParseTerm();
                while (true)
                {
                    SkipWs();
                    if (Match('+'))
                    {
                        value += ParseTerm();
                        continue;
                    }

                    if (Match('-'))
                    {
                        value -= ParseTerm();
                        continue;
                    }

                    return value;
                }
            }
            finally
            {
                _depth--;
            }
        }

        private double ParseTerm()
        {
            var value = ParseFactor();
            while (true)
            {
                SkipWs();
                if (Match('*'))
                {
                    value *= ParseFactor();
                    continue;
                }

                if (Match('/'))
                {
                    var denominator = ParseFactor();
                    if (Math.Abs(denominator) < 1e-12)
                    {
                        throw new DivideByZeroException();
                    }

                    value /= denominator;
                    continue;
                }

                return value;
            }
        }

        private double ParseFactor()
        {
            EnterDepth();
            try
            {
                SkipWs();
                if (Match('+'))
                {
                    return ParseFactor();
                }

                if (Match('-'))
                {
                    return -ParseFactor();
                }

                if (Match('('))
                {
                    var value = ParseExpression();
                    SkipWs();
                    if (!Match(')'))
                    {
                        throw new FormatException();
                    }

                    return value;
                }

                return ParseNumber();
            }
            finally
            {
                _depth--;
            }
        }

        private double ParseNumber()
        {
            SkipWs();
            var start = _i;
            var hasDot = false;
            var hasDigit = false;

            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (char.IsAsciiDigit(c))
                {
                    hasDigit = true;
                    _i++;
                    continue;
                }

                if (c == '.' && !hasDot)
                {
                    hasDot = true;
                    _i++;
                    continue;
                }

                break;
            }

            if (!hasDigit)
            {
                throw new FormatException();
            }

            var token = _s[start.._i];
            if (!double.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                throw new FormatException();
            }

            return value;
        }

        private void EnterDepth()
        {
            _depth++;
            if (_depth > MaxDepth)
            {
                throw new DepthExceededException();
            }
        }

        private bool Match(char c)
        {
            if (_i >= _s.Length || _s[_i] != c)
            {
                return false;
            }

            _i++;
            return true;
        }

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i]))
            {
                _i++;
            }
        }
    }
}
