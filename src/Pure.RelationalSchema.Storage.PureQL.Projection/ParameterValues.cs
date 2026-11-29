using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Text.RegularExpressions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.ListParameter;
using PureQL.CSharp.Model.Types;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;
using ModelParameter = PureQL.CSharp.Model.Parameters.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// The Pure parameters a query's parameters are bound to, by name. A query
// parameter is a captured variable in the tree, the Value of a
// QueryParameter constant, as C# closures are, so a provider can pass it as
// a SQL parameter; it holds its Pure parameter's value. A Pure parameter
// binds a query parameter of its type (Type.Name, a PureQL type name), a
// typed null (Type.Nullable) only a nullable one, and an integer (list) a
// decimal (list), as an integer stands for a decimal in a decimal
// expression. Its value is written as a literal of its type is, in the
// literal's one spelling (the specification's "Parameters"): no exponent,
// leading or trailing zeros, no +, a real calendar date, a uuid in lower
// case, an offset never; an integer is a JSON number without a fraction, so
// 5.0 as well. The Pure parameters of
// Pure.RelationalSchema.Storage.PureQL.Projection.Parameters write a value as
// a stored cell holds it, so three spellings of theirs that are not the
// literal's are read too: True and False, a datetime in UTC without its Z,
// and a seventh digit of a second. Any other text fails the query, and so
// does a number beyond the range of its type, which is never rounded into
// it. A list's value is its items', each a scalar parameter of its item
// type, copied when the projection is built. The value of a date, time or
// datetime
// parameter may instead be date math, such as now-10d (see DateMath): it is
// checked and bound at the clock's instant when the projection is built, and
// bound again at the instant each run starts (see Execution). A query
// parameter given no Pure parameter, one of another type, or text that is not
// a value of its type fails the query when it is validated (issue #251),
// instead of guessing a value.
internal sealed partial class ParameterValues(
    IReadOnlyDictionary<string, IParameter> values,
    TimeProvider clock
)
{
    private const string List = "List";

    private const int IntegerDigits = 19;

    private readonly IReadOnlyDictionary<string, IParameter> _values =
        new Dictionary<string, IParameter>(values, StringComparer.Ordinal);

    public static ParameterValues None { get; } =
        new(new Dictionary<string, IParameter>(), TimeProvider.System);

    // A scalar parameter has its type's value type, a list parameter is a
    // sequence of its item type.
    public Expression Value(ModelParameter parameter)
    {
        Type item = ValueTypes.Clr(parameter.Type);
        Type type = typeof(QueryParameter<>).MakeGenericType(
            IsList(parameter.Type.Name)
                ? typeof(IEnumerable<>).MakeGenericType(item)
                : item
        );
        object? bound = Bound(parameter);

        return Expression.Property(
            Expression.Constant(
                bound is DateMath dateMath
                    ? Activator.CreateInstance(type, parameter.Param, dateMath, Now())
                    : Activator.CreateInstance(type, parameter.Param, bound)
            ),
            nameof(QueryParameter<>.Value)
        );
    }

    // Rejects a parameter given no value, or a value of another type than
    // the parameter's.
    public void Check(ModelParameter parameter)
    {
        _ = Bound(parameter);
    }

    // The value a parameter is bound to, as the tree holds it: null for a
    // typed null, the items for a list. A parameter bound to date math has
    // its value at the clock's instant.
    public object? Read(ModelParameter parameter)
    {
        return Bound(parameter) is DateMath dateMath ? dateMath.At(Now()) : Bound(parameter);
    }

    private static bool IsList(string type)
    {
        return type.EndsWith(List, StringComparison.Ordinal);
    }

    private static bool Binds(string parameter, string value)
    {
        return value == parameter
            || (parameter, value) is ("decimal", "integer") or ("decimalList", "integerList");
    }

    private static string Describe(string type, bool nullable, string prefix)
    {
        return nullable ? $"{prefix} {type}" : type;
    }

    // A parameter's value as the tree holds it: a value of its type's value
    // type, its DateMath, or the items of a list in an array.
    private object? Bound(ModelParameter parameter)
    {
        if (!_values.TryGetValue(parameter.Param, out IParameter? bound))
        {
            throw new ArgumentException(
                $"Parameter '{parameter.Param}' is not bound to a value."
            );
        }

        IType type = parameter.Type;
        string name = bound.Type.Name.TextValue;
        bool nullable = bound.Type.Nullable.BoolValue;

        if (!Binds(type.Name, name) || (nullable && !type.Nullable))
        {
            throw new ArgumentException(
                $"Parameter '{parameter.Param}' is "
                    + $"{Describe(type.Name, type.Nullable, "nullable")} and cannot be "
                    + $"bound to a {Describe(name, nullable, "null")} parameter."
            );
        }

        Type item = ValueTypes.Clr(type);

        return IsList(type.Name)
            ? Items(parameter.Param, type.Name, bound, item)
            : nullable
            ? null
            : Literals.As(Value(parameter.Param, name, bound.Value.TextValue), item);
    }

    private static Array Items(string parameter, string type, IParameter bound, Type item)
    {
        if (bound is not IListParameter list)
        {
            throw new ArgumentException(
                $"Parameter '{parameter}' is {type} and cannot be bound to a "
                    + $"{bound.Type.Name.TextValue} parameter that is not a list."
            );
        }

        string itemType = type[..^List.Length];
        IParameter[] items = [.. list.Items];
        Array array = Array.CreateInstance(item, items.Length);

        for (int i = 0; i < items.Length; i++)
        {
            string name = items[i].Type.Name.TextValue;
            bool nullable = items[i].Type.Nullable.BoolValue;

            if (!Binds(itemType, name) || nullable)
            {
                throw new ArgumentException(
                    $"Parameter '{parameter}' is {type} and cannot hold a "
                        + $"{Describe(name, nullable, "null")} item."
                );
            }

            array.SetValue(
                Literals.As(Parsed(parameter, name, items[i].Value.TextValue), item),
                i
            );
        }

        return array;
    }

    // The date math of a date, time or datetime value that is date math,
    // checked at the clock's instant; otherwise the value parsed.
    private object Value(string parameter, string type, string text)
    {
        if (!DateMath.Is(type, text))
        {
            return Parsed(parameter, type, text);
        }

        try
        {
            DateMath dateMath = DateMath.Parse(type, text);
            _ = dateMath.At(Now());
            return dateMath;
        }
        catch (FormatException exception)
        {
            throw new ArgumentException(
                $"Parameter '{parameter}' is bound to '{text}', which is not date "
                    + $"math of a {type}, such as now-10d.",
                exception
            );
        }
        catch (Exception exception)
            when (exception is OverflowException or ArgumentOutOfRangeException)
        {
            throw new ArgumentException(
                $"Parameter '{parameter}' is bound to '{text}', which is out of the "
                    + $"range of a {type}.",
                exception
            );
        }
    }

    private DateTime Now()
    {
        return clock.GetUtcNow().UtcDateTime;
    }

    // The value a text spells, FormatException and OverflowException turned
    // into the ArgumentException that fails the query.
    private static object Parsed(string parameter, string type, string text)
    {
        try
        {
            return Parse(type, text);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException(
                $"Parameter '{parameter}' is bound to '{text}', which is not a {type}.",
                exception
            );
        }
        catch (OverflowException exception)
        {
            throw new ArgumentException(
                $"Parameter '{parameter}' is bound to '{text}', which is out of the "
                    + $"range of a {type}.",
                exception
            );
        }
    }

    // The value a text spells as a literal of the type, in its one spelling
    // (PureQLConversions), or as a Pure parameter writes it where that is not
    // the literal. Throws FormatException for any other text, and
    // OverflowException for a number beyond the range of its type.
    private static object Parse(string type, string text)
    {
        object? value = type switch
        {
            "integer" => Integer(text),
            "decimal" => Decimal(text),
            "boolean" => Boolean(text),
            "date" => PureQLConversions.TryAsDate(text),
            "time" => Time(text),
            "datetime" => Datetime(text),
            "uuid" => PureQLConversions.TryAsUuid(text),
            _ => text,
        };

        return value ?? throw new FormatException($"'{text}' is not a {type}.");
    }

    // An integer is a JSON number with no fractional part, within 64 bits:
    // the literal's digits, and 5.0 or 5e0 as well, since they are the
    // number 5.
    private static long? Integer(string text)
    {
        if (PureQLConversions.TryAsInteger(text) is long literal)
        {
            return literal;
        }

        Match number = JsonNumber().Match(text);

        if (!number.Success)
        {
            return null;
        }

        // The number is digits x 10^-places, written without the zeros at
        // either end of its digits.
        string written = number.Groups["whole"].Value + number.Groups["fraction"].Value;
        string digits = written.TrimEnd('0');
        int places =
            number.Groups["fraction"].Length
            - (written.Length - digits.Length)
            - (
                number.Groups["exponent"].Success
                    ? int.Parse(
                        number.Groups["exponent"].Value,
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture
                    )
                    : 0
            );
        digits = digits.TrimStart('0');

        if (digits.Length == 0)
        {
            return 0;
        }

        if (places > 0)
        {
            return null;
        }

        if (digits.Length - places > IntegerDigits)
        {
            throw new OverflowException("An integer beyond 64 bits.");
        }

        // The conversion throws OverflowException beyond 64 bits.
        return (long)(
            BigInteger.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture)
            * Exact.PowerOfTen(-places)
            * (number.Groups["sign"].Length == 0 ? 1 : -1)
        );
    }

    // A decimal literal: no exponent, no leading zeros, no trailing zeros in
    // the fraction, no + and no -0. One written so with more than 28
    // significant digits or decimal places is beyond the range, never
    // rounded into it.
    private static decimal? Decimal(string text)
    {
        return PureQLConversions.TryAsDecimal(text) is decimal value ? value
            : DecimalNumber().IsMatch(text) && text != "-0"
                ? throw new OverflowException("A decimal of more than 28 digits.")
            : null;
    }

    // true and false, the literal, and True and False, which a Pure
    // parameter writes as a stored cell holds them.
    private static bool? Boolean(string text)
    {
        return text switch
        {
            "True" => true,
            "False" => false,
            _ => PureQLConversions.TryAsBoolean(text),
        };
    }

    // A time literal, hh:mm:ss and a fraction of 1 to 6 digits that does not
    // end in 0; a Pure parameter also writes a seventh digit, the 100 ns a
    // stored cell is read to.
    private static TimeOnly? Time(string text)
    {
        const int whole = 8;
        const int ticks = 7;

        return
            text.Length == whole + 1 + ticks
            && text[whole] == '.'
            && text[^1] is >= '1' and <= '9'
            && PureQLConversions.TryAsTime(text[..whole]) is TimeOnly second
            && long.TryParse(
                text.AsSpan(whole + 1),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long fraction
            )
            ? second.Add(TimeSpan.FromTicks(fraction))
            : PureQLConversions.TryAsTime(text);
    }

    // A datetime literal, a date, T, a time and Z; a Pure parameter writes
    // the same instant in UTC without the Z. An offset is never read.
    private static DateTime? Datetime(string text)
    {
        const int date = 10;
        bool utc = text.EndsWith('Z');

        return
            text.Length > date + 1
            && text[date] == 'T'
            && PureQLConversions.TryAsDate(text[..date]) is DateOnly day
            && Time(text[(date + 1)..^(utc ? 1 : 0)]) is TimeOnly time
            ? day.ToDateTime(time, DateTimeKind.Utc)
            : null;
    }

    [GeneratedRegex(
        @"^(?<sign>-?)(?<whole>0|[1-9][0-9]*)(?:\.(?<fraction>[0-9]+))?"
            + @"(?:[eE](?<exponent>[+-]?[0-9]{1,4}))?\z"
    )]
    private static partial Regex JsonNumber();

    [GeneratedRegex(@"^-?(?:0|[1-9][0-9]*)(?:\.[0-9]*[1-9])?\z")]
    private static partial Regex DecimalNumber();
}
