using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.ParityCase;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// The value of an operator does not depend on the clause its expression
// stands in: a select, a condition (observed by the rows equal and notEqual
// keep), a group key, the condition of a join, the select and the having of a
// grouped query over group keys, an aggregate of a total query, a sort key and
// a partition key (observed by the rows that share it), an inline row cell and
// the seed of a recursive subquery. Each case is read in every place and every
// form of its operands (ParityCase.Forms); an error the specification defines
// is raised in each.
public sealed class ContextParityTests
{
    private const string Face = "\U0001F600";

    private static readonly Dictionary<string, ParityCase> Cases = new()
    {
        ["a quotient of 29 digits"] = new(
            "decimal",
            "0.1428571428571428571428571429",
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("integer", "7")
        ),
        ["a sum at the top of the range"] = new(
            "integer",
            "9223372036854775807",
            Op("AddInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "9223372036854775806"),
            ("integer", "1")
        ),
        ["a rounded half away from zero"] = new(
            "integer",
            "-3",
            Op("RoundWithoutDigitsInteger", ("operand", V(0))),
            ("decimal", "-2.5")
        ),
        ["a power with more than 28 places is rounded once"] = new(
            "decimal",
            "0.0000000000000000000000000001",
            Op("PowerDecimal", ("operand", V(0)), ("exponent", V(1))),
            ("integer", "10"),
            ("integer", "-28")
        ),
        ["a length in code points"] = new(
            "integer",
            "3",
            Op("LengthInteger", ("operand", V(0))),
            ("string", "a" + Face + "b")
        ),
        ["an upper case with a longer result"] = new(
            "string",
            "STRASSE",
            Op("UpperString", ("operand", V(0))),
            ("string", "stra\u00DFe")
        ),
        ["a substring in code points"] = new(
            "string",
            "" + Face + "b",
            Op("SubstringString", ("operand", V(0)), ("start", V(1)), ("length", V(2))),
            ("string", "a" + Face + "bc"),
            ("integer", "2"),
            ("integer", "2")
        ),
        ["a null string"] = new(
            "string",
            Null,
            Op("ConcatString", ("values", new[] { V(0), V(1) })),
            ("string", "a"),
            ("string", null)
        ),
        ["a month added to the end of January"] = new(
            "date",
            "2024-02-29",
            Op("DateAddMonthsDate", ("operand", V(0)), ("months", V(1))),
            ("date", "2024-01-31"),
            ("integer", "1")
        ),
        ["a local day"] = new(
            "date",
            "2024-04-01",
            Op("AsDateDatetimeDate", ("operand", V(0)), ("zone", V(1))),
            ("datetime", "2024-03-31T22:30:00Z"),
            ("string", "Europe/Moscow")
        ),
        ["a time wrapped around midnight"] = new(
            "time",
            "01:00:00",
            Op("TimeAddSecondsTime", ("operand", V(0)), ("seconds", V(1))),
            ("time", "23:00:00"),
            ("integer", "7200")
        ),
        ["a comparison of two nulls"] = new(
            "boolean",
            "true",
            Named("GreaterThanOrEqualDecimal", false, ("left", V(0)), ("right", V(1))),
            ("integer", null),
            ("integer", null)
        ),
        ["an order of code points"] = new(
            "boolean",
            "false",
            Named("LessThanString", false, ("left", V(0)), ("right", V(1))),
            ("string", "" + Face + ""),
            ("string", "\uFFFD")
        ),
        ["an extracted group"] = new(
            "string",
            "example.com",
            Named("ExtractRegex", true, ("operand", V(0)), ("pattern", Fixed(1)), ("group", Fixed(2))),
            ("string", "ann@example.com"),
            ("string", "@(.+)$"),
            ("integer", "1")
        ),
        ["a text read as an integer"] = new(
            "integer",
            "-42",
            Op("AsIntegerInteger", ("operand", V(0))),
            ("string", "-42")
        ),
        ["a null that is read as nothing"] = new(
            "integer",
            Null,
            Named("TryAsInteger", true, ("operand", V(0))),
            ("string", "007")
        ),
        ["a division by zero"] = new(
            "decimal",
            Error,
            Op("DivideDecimal", ("values", new[] { V(0), V(1) })),
            ("integer", "1"),
            ("integer", "0")
        ),
        ["an integer overflow"] = new(
            "integer",
            Error,
            Op("AddInteger", ("values", new[] { V(0), V(1) })),
            ("integer", "9223372036854775807"),
            ("integer", "1")
        ),
    };

    // "Contexts": a row expression is the same in a select, a where, the on of
    // a join, a sort key and a window's partition key.
    [Theory]
    [InlineData("a quotient of 29 digits", "select")]
    [InlineData("a quotient of 29 digits", "where")]
    [InlineData("a quotient of 29 digits", "join on")]
    [InlineData("a quotient of 29 digits", "order by")]
    [InlineData("a quotient of 29 digits", "partition by")]
    [InlineData("a sum at the top of the range", "select")]
    [InlineData("a sum at the top of the range", "where")]
    [InlineData("a sum at the top of the range", "join on")]
    [InlineData("a sum at the top of the range", "order by")]
    [InlineData("a sum at the top of the range", "partition by")]
    [InlineData("a rounded half away from zero", "select")]
    [InlineData("a rounded half away from zero", "where")]
    [InlineData("a rounded half away from zero", "join on")]
    [InlineData("a rounded half away from zero", "order by")]
    [InlineData("a rounded half away from zero", "partition by")]
    [InlineData("a power with more than 28 places is rounded once", "select")]
    [InlineData("a power with more than 28 places is rounded once", "where")]
    [InlineData("a power with more than 28 places is rounded once", "join on")]
    [InlineData("a power with more than 28 places is rounded once", "order by")]
    [InlineData("a power with more than 28 places is rounded once", "partition by")]
    [InlineData("a length in code points", "select")]
    [InlineData("a length in code points", "where")]
    [InlineData("a length in code points", "join on")]
    [InlineData("a length in code points", "order by")]
    [InlineData("a length in code points", "partition by")]
    [InlineData("an upper case with a longer result", "select")]
    [InlineData("an upper case with a longer result", "where")]
    [InlineData("an upper case with a longer result", "join on")]
    [InlineData("an upper case with a longer result", "order by")]
    [InlineData("an upper case with a longer result", "partition by")]
    [InlineData("a substring in code points", "select")]
    [InlineData("a substring in code points", "where")]
    [InlineData("a substring in code points", "join on")]
    [InlineData("a substring in code points", "order by")]
    [InlineData("a substring in code points", "partition by")]
    [InlineData("a null string", "select")]
    [InlineData("a null string", "where")]
    [InlineData("a null string", "join on")]
    [InlineData("a null string", "order by")]
    [InlineData("a null string", "partition by")]
    [InlineData("a month added to the end of January", "select")]
    [InlineData("a month added to the end of January", "where")]
    [InlineData("a month added to the end of January", "join on")]
    [InlineData("a month added to the end of January", "order by")]
    [InlineData("a month added to the end of January", "partition by")]
    [InlineData("a local day", "select")]
    [InlineData("a local day", "where")]
    [InlineData("a local day", "join on")]
    [InlineData("a local day", "order by")]
    [InlineData("a local day", "partition by")]
    [InlineData("a time wrapped around midnight", "select")]
    [InlineData("a time wrapped around midnight", "where")]
    [InlineData("a time wrapped around midnight", "join on")]
    [InlineData("a time wrapped around midnight", "order by")]
    [InlineData("a time wrapped around midnight", "partition by")]
    [InlineData("a comparison of two nulls", "select")]
    [InlineData("a comparison of two nulls", "where")]
    [InlineData("a comparison of two nulls", "join on")]
    [InlineData("a comparison of two nulls", "order by")]
    [InlineData("a comparison of two nulls", "partition by")]
    [InlineData("an order of code points", "select")]
    [InlineData("an order of code points", "where")]
    [InlineData("an order of code points", "join on")]
    [InlineData("an order of code points", "order by")]
    [InlineData("an order of code points", "partition by")]
    [InlineData("an extracted group", "select")]
    [InlineData("an extracted group", "where")]
    [InlineData("an extracted group", "join on")]
    [InlineData("an extracted group", "order by")]
    [InlineData("an extracted group", "partition by")]
    [InlineData("a text read as an integer", "select")]
    [InlineData("a text read as an integer", "where")]
    [InlineData("a text read as an integer", "join on")]
    [InlineData("a text read as an integer", "order by")]
    [InlineData("a text read as an integer", "partition by")]
    [InlineData("a null that is read as nothing", "select")]
    [InlineData("a null that is read as nothing", "where")]
    [InlineData("a null that is read as nothing", "join on")]
    [InlineData("a null that is read as nothing", "order by")]
    [InlineData("a null that is read as nothing", "partition by")]
    [InlineData("a division by zero", "select")]
    [InlineData("a division by zero", "where")]
    [InlineData("a division by zero", "join on")]
    [InlineData("a division by zero", "order by")]
    [InlineData("a division by zero", "partition by")]
    [InlineData("an integer overflow", "select")]
    [InlineData("an integer overflow", "where")]
    [InlineData("an integer overflow", "join on")]
    [InlineData("an integer overflow", "order by")]
    [InlineData("an integer overflow", "partition by")]
    public void AnExpressionHasOneValueInEveryRowClause(string name, string place)
    {
        Cases[name].CheckForms(typeof(ContextParityTests), name, place);
    }

    // The same expression over the group keys of a grouped query, in its
    // select and in its having, and as a group key itself.
    [Theory]
    [InlineData("a quotient of 29 digits", "group key")]
    [InlineData("a quotient of 29 digits", "group select")]
    [InlineData("a quotient of 29 digits", "having")]
    [InlineData("a sum at the top of the range", "group key")]
    [InlineData("a sum at the top of the range", "group select")]
    [InlineData("a sum at the top of the range", "having")]
    [InlineData("a rounded half away from zero", "group key")]
    [InlineData("a rounded half away from zero", "group select")]
    [InlineData("a rounded half away from zero", "having")]
    [InlineData("a power with more than 28 places is rounded once", "group key")]
    [InlineData("a power with more than 28 places is rounded once", "group select")]
    [InlineData("a power with more than 28 places is rounded once", "having")]
    [InlineData("a length in code points", "group key")]
    [InlineData("a length in code points", "group select")]
    [InlineData("a length in code points", "having")]
    [InlineData("an upper case with a longer result", "group key")]
    [InlineData("an upper case with a longer result", "group select")]
    [InlineData("an upper case with a longer result", "having")]
    [InlineData("a substring in code points", "group key")]
    [InlineData("a substring in code points", "group select")]
    [InlineData("a substring in code points", "having")]
    [InlineData("a null string", "group key")]
    [InlineData("a null string", "group select")]
    [InlineData("a null string", "having")]
    [InlineData("a month added to the end of January", "group key")]
    [InlineData("a month added to the end of January", "group select")]
    [InlineData("a month added to the end of January", "having")]
    [InlineData("a local day", "group key")]
    [InlineData("a local day", "group select")]
    [InlineData("a local day", "having")]
    [InlineData("a time wrapped around midnight", "group key")]
    [InlineData("a time wrapped around midnight", "group select")]
    [InlineData("a time wrapped around midnight", "having")]
    [InlineData("a comparison of two nulls", "group key")]
    [InlineData("a comparison of two nulls", "group select")]
    [InlineData("a comparison of two nulls", "having")]
    [InlineData("an order of code points", "group key")]
    [InlineData("an order of code points", "group select")]
    [InlineData("an order of code points", "having")]
    [InlineData("an extracted group", "group key")]
    [InlineData("an extracted group", "group select")]
    [InlineData("an extracted group", "having")]
    [InlineData("a text read as an integer", "group key")]
    [InlineData("a text read as an integer", "group select")]
    [InlineData("a text read as an integer", "having")]
    [InlineData("a null that is read as nothing", "group key")]
    [InlineData("a null that is read as nothing", "group select")]
    [InlineData("a null that is read as nothing", "having")]
    [InlineData("a division by zero", "group key")]
    [InlineData("a division by zero", "group select")]
    [InlineData("a division by zero", "having")]
    [InlineData("an integer overflow", "group key")]
    [InlineData("an integer overflow", "group select")]
    [InlineData("an integer overflow", "having")]
    public void AnExpressionHasOneValueInEveryGroupedClause(string name, string place)
    {
        Cases[name].CheckForms(typeof(ContextParityTests), name, place);
    }

    // The same expression under max of a total query, in the cell of an inline
    // row and in the seed of a recursive subquery.
    [Theory]
    [InlineData("a quotient of 29 digits", "total")]
    [InlineData("a quotient of 29 digits", "inline rows")]
    [InlineData("a quotient of 29 digits", "recursive seed")]
    [InlineData("a sum at the top of the range", "total")]
    [InlineData("a sum at the top of the range", "inline rows")]
    [InlineData("a sum at the top of the range", "recursive seed")]
    [InlineData("a rounded half away from zero", "total")]
    [InlineData("a rounded half away from zero", "inline rows")]
    [InlineData("a rounded half away from zero", "recursive seed")]
    [InlineData("a power with more than 28 places is rounded once", "total")]
    [InlineData("a power with more than 28 places is rounded once", "inline rows")]
    [InlineData("a power with more than 28 places is rounded once", "recursive seed")]
    [InlineData("a length in code points", "total")]
    [InlineData("a length in code points", "inline rows")]
    [InlineData("a length in code points", "recursive seed")]
    [InlineData("an upper case with a longer result", "total")]
    [InlineData("an upper case with a longer result", "inline rows")]
    [InlineData("an upper case with a longer result", "recursive seed")]
    [InlineData("a substring in code points", "total")]
    [InlineData("a substring in code points", "inline rows")]
    [InlineData("a substring in code points", "recursive seed")]
    [InlineData("a null string", "total")]
    [InlineData("a null string", "inline rows")]
    [InlineData("a null string", "recursive seed")]
    [InlineData("a month added to the end of January", "total")]
    [InlineData("a month added to the end of January", "inline rows")]
    [InlineData("a month added to the end of January", "recursive seed")]
    [InlineData("a local day", "total")]
    [InlineData("a local day", "inline rows")]
    [InlineData("a local day", "recursive seed")]
    [InlineData("a time wrapped around midnight", "total")]
    [InlineData("a time wrapped around midnight", "inline rows")]
    [InlineData("a time wrapped around midnight", "recursive seed")]
    [InlineData("a comparison of two nulls", "total")]
    [InlineData("a comparison of two nulls", "inline rows")]
    [InlineData("a comparison of two nulls", "recursive seed")]
    [InlineData("an order of code points", "total")]
    [InlineData("an order of code points", "inline rows")]
    [InlineData("an order of code points", "recursive seed")]
    [InlineData("an extracted group", "total")]
    [InlineData("an extracted group", "inline rows")]
    [InlineData("an extracted group", "recursive seed")]
    [InlineData("a text read as an integer", "total")]
    [InlineData("a text read as an integer", "inline rows")]
    [InlineData("a text read as an integer", "recursive seed")]
    [InlineData("a null that is read as nothing", "total")]
    [InlineData("a null that is read as nothing", "inline rows")]
    [InlineData("a null that is read as nothing", "recursive seed")]
    [InlineData("a division by zero", "total")]
    [InlineData("a division by zero", "inline rows")]
    [InlineData("a division by zero", "recursive seed")]
    [InlineData("an integer overflow", "total")]
    [InlineData("an integer overflow", "inline rows")]
    [InlineData("an integer overflow", "recursive seed")]
    public void AnExpressionHasOneValueWhereItIsAggregatedOrStored(string name, string place)
    {
        Cases[name].CheckForms(typeof(ContextParityTests), name, place);
    }
}
