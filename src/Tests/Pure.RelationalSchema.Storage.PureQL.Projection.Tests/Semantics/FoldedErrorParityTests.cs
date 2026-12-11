using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Execution errors": a query fails when it runs, not when it is built, and
// whatever the operands are made of. An expression whose operands are all
// literals is folded when the projection is built: a fold that fails must
// leave the failure for the run, never produce a value.
public sealed class FoldedErrorParityTests
{
    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["divide by zero"] = new(
            "decimal",
            Error,
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("integer", "0")
        ),
        ["integerDivide by zero"] = new(
            "integer",
            Error,
            Op("IntegerDivideInteger", ("left", V(0)), ("right", V(1))),
            ("integer", "7"),
            ("integer", "0")
        ),
        ["modulo by zero"] = new(
            "integer",
            Error,
            Op("ModuloInteger", ("left", V(0)), ("right", V(1))),
            ("integer", "7"),
            ("integer", "0")
        ),
        ["integer sum beyond 64 bits"] = new(
            "integer",
            Error,
            Op("AddInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "9223372036854775807"),
            ("integer", "1")
        ),
        ["integer product beyond 64 bits"] = new(
            "integer",
            Error,
            Op("MultiplyInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "4294967296"),
            ("integer", "2147483648")
        ),
        ["decimal product of 10 to the 28 or more"] = new(
            "decimal",
            Error,
            Op("MultiplyDecimal", ("values", new[] { V(0), V(1) })),
            ("decimal", "10000000000000000"),
            ("decimal", "10000000000000000")
        ),
        ["sqrt of a negative number"] = new(
            "decimal",
            Error,
            Op("SqrtDecimal", ("operand", V(0))),
            ("integer", "-1")
        ),
        ["asin outside the range"] = new(
            "decimal",
            Error,
            Op("AsinDecimal", ("operand", V(0))),
            ("integer", "2")
        ),
        ["ln of zero"] = new(
            "decimal",
            Error,
            Op("LnDecimal", ("operand", V(0))),
            ("integer", "0")
        ),
        ["log to the base 1"] = new(
            "decimal",
            Error,
            Op("LogDecimal", ("operand", V(0)), ("base", V(1))),
            ("integer", "8"),
            ("integer", "1")
        ),
        ["power of zero to a negative exponent"] = new(
            "decimal",
            Error,
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("integer", "0"),
            ("integer", "-1")
        ),
        ["power of a negative number to a fraction"] = new(
            "decimal",
            Error,
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("integer", "-8"),
            ("decimal", "0.5")
        ),
        ["substring start below 1"] = new(
            "string",
            Error,
            Op("SubstringString", ("operand", V(0)), ("start", V(1))),
            ("string", "hello"),
            ("integer", "0")
        ),
        ["substring negative length"] = new(
            "string",
            Error,
            Op("SubstringString", ("operand", V(0)), ("start", V(1)), ("length", V(2))),
            ("string", "hello"),
            ("integer", "1"),
            ("integer", "-1")
        ),
        ["position start below 1"] = new(
            "integer",
            Error,
            Op("PositionInteger", ("operand", V(0)), ("pattern", V(1)), ("start", V(2))),
            ("string", "banana"),
            ("string", "an"),
            ("integer", "0")
        ),
        ["splitPart index 0"] = new(
            "string",
            Error,
            Op("SplitPartString", ("operand", V(0)), ("delimiter", V(1)), ("index", V(2))),
            ("string", "a-b"),
            ("string", "-"),
            ("integer", "0")
        ),
        ["repeat a negative count"] = new(
            "string",
            Error,
            Op("RepeatString", ("operand", V(0)), ("count", V(1))),
            ("string", "ab"),
            ("integer", "-1")
        ),
        ["asInteger of text that is not a literal"] = new(
            "integer",
            Error,
            Op("AsIntegerInteger", ("operand", V(0))),
            ("string", "abc")
        ),
        ["asInteger of a leading zero"] = new(
            "integer",
            Error,
            Op("AsIntegerInteger", ("operand", V(0))),
            ("string", "007")
        ),
        ["asInteger of a plus sign"] = new(
            "integer",
            Error,
            Op("AsIntegerInteger", ("operand", V(0))),
            ("string", "+5")
        ),
        ["asDecimal of a trailing zero"] = new(
            "decimal",
            Error,
            Op("AsDecimalStringDecimal", ("operand", V(0))),
            ("string", "1.50")
        ),
        ["asDate of a day that does not exist"] = new(
            "date",
            Error,
            Op("AsDateStringDate", ("operand", V(0))),
            ("string", "2024-02-30")
        ),
        ["asTime with a fraction ending in zero"] = new(
            "time",
            Error,
            Op("AsTimeStringTime", ("operand", V(0))),
            ("string", "18:30:00.500")
        ),
        ["asDatetime with an offset"] = new(
            "datetime",
            Error,
            Op("AsDatetimeStringDatetime", ("operand", V(0))),
            ("string", "2024-01-31T18:30:00+00:00")
        ),
        ["asInteger of the empty string"] = new(
            "integer",
            Error,
            Op("AsIntegerInteger", ("operand", V(0))),
            ("string", "")
        ),
        ["dateAddDays past year 9999"] = new(
            "date",
            Error,
            Op("DateAddDaysDate", ("operand", V(0)), ("days", V(1))),
            ("date", "9999-12-31"),
            ("integer", "1")
        ),
        ["dateAddMonths before year 1"] = new(
            "date",
            Error,
            Op("DateAddMonthsDate", ("operand", V(0)), ("months", V(1))),
            ("date", "0001-01-31"),
            ("integer", "-1")
        ),
        ["dateFromParts month 13"] = new(
            "date",
            Error,
            Op("DateFromPartsDate", ("year", V(0)), ("month", V(1)), ("day", V(2))),
            ("integer", "2024"),
            ("integer", "13"),
            ("integer", "1")
        ),
        ["dateFromParts 30 February"] = new(
            "date",
            Error,
            Op("DateFromPartsDate", ("year", V(0)), ("month", V(1)), ("day", V(2))),
            ("integer", "2024"),
            ("integer", "2"),
            ("integer", "30")
        ),
        ["timeFromParts hour 24"] = new(
            "time",
            Error,
            Op("TimeFromPartsTime", ("hour", V(0)), ("minute", V(1)), ("second", V(2))),
            ("integer", "24"),
            ("integer", "0"),
            ("integer", "0")
        ),
    };

    // Each failure of "Execution errors", in a plain query's select, in every
    // form of the operands.
    [Theory]
    [InlineData("divide by zero")]
    [InlineData("integerDivide by zero")]
    [InlineData("modulo by zero")]
    [InlineData("integer sum beyond 64 bits")]
    [InlineData("integer product beyond 64 bits")]
    [InlineData("decimal product of 10 to the 28 or more")]
    [InlineData("sqrt of a negative number")]
    [InlineData("asin outside the range")]
    [InlineData("ln of zero")]
    [InlineData("log to the base 1")]
    [InlineData("power of zero to a negative exponent")]
    [InlineData("power of a negative number to a fraction")]
    public void NumericErrorsAreRaisedInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(FoldedErrorParityTests), name);
    }

    [Theory]
    [InlineData("substring start below 1")]
    [InlineData("substring negative length")]
    [InlineData("position start below 1")]
    [InlineData("splitPart index 0")]
    [InlineData("repeat a negative count")]
    public void StringArgumentErrorsAreRaisedInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(FoldedErrorParityTests), name);
    }

    // "an as… operator reads a string that is not written as a literal of the
    // type" fails: no surrounding spaces, no +, no leading zeros, no trailing
    // zeros in a fraction, an offset instead of Z, and the empty string.
    [Theory]
    [InlineData("asInteger of text that is not a literal")]
    [InlineData("asInteger of a leading zero")]
    [InlineData("asInteger of a plus sign")]
    [InlineData("asDecimal of a trailing zero")]
    [InlineData("asDate of a day that does not exist")]
    [InlineData("asTime with a fraction ending in zero")]
    [InlineData("asDatetime with an offset")]
    [InlineData("asInteger of the empty string")]
    public void ConversionErrorsAreRaisedInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(FoldedErrorParityTests), name);
    }

    [Theory]
    [InlineData("dateAddDays past year 9999")]
    [InlineData("dateAddMonths before year 1")]
    [InlineData("dateFromParts month 13")]
    [InlineData("dateFromParts 30 February")]
    [InlineData("timeFromParts hour 24")]
    public void TemporalErrorsAreRaisedInEveryForm(string name)
    {
        Cases[name].CheckForms(typeof(FoldedErrorParityTests), name);
    }

    // The same failures where the expression stands elsewhere: a condition, a
    // group key, an aggregate, a sort key, an inline row cell, a recursive
    // seed, a partition key.
    [Theory]
    [InlineData("divide by zero", "where")]
    [InlineData("divide by zero", "group key")]
    [InlineData("divide by zero", "total")]
    [InlineData("divide by zero", "order by")]
    [InlineData("divide by zero", "inline rows")]
    [InlineData("divide by zero", "recursive seed")]
    [InlineData("divide by zero", "partition by")]
    [InlineData("divide by zero", "having")]
    [InlineData("divide by zero", "join on")]
    [InlineData("integer sum beyond 64 bits", "where")]
    [InlineData("integer sum beyond 64 bits", "group select")]
    [InlineData("integer sum beyond 64 bits", "total")]
    [InlineData("asInteger of text that is not a literal", "where")]
    [InlineData("asInteger of text that is not a literal", "group key")]
    [InlineData("asInteger of text that is not a literal", "total")]
    [InlineData("asInteger of text that is not a literal", "order by")]
    [InlineData("asInteger of text that is not a literal", "inline rows")]
    [InlineData("asInteger of text that is not a literal", "having")]
    [InlineData("substring start below 1", "where")]
    [InlineData("substring start below 1", "order by")]
    [InlineData("sqrt of a negative number", "where")]
    [InlineData("sqrt of a negative number", "total")]
    [InlineData("dateAddDays past year 9999", "where")]
    [InlineData("dateAddDays past year 9999", "group key")]
    [InlineData("dateFromParts month 13", "total")]
    [InlineData("dateFromParts month 13", "inline rows")]
    public void ErrorsAreRaisedWhereverTheExpressionStands(string name, string place)
    {
        Cases[name].CheckForms(typeof(FoldedErrorParityTests), name, place);
    }
}
