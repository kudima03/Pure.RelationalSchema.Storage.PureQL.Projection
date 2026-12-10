using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Literals of every type, at the ends of their ranges, selected as they are
// and written back in the one spelling of "Conversion results": integers
// without padding, decimals by value (no exponent, no trailing zeros, no
// point for a whole number), dates with a four-digit year, times with the
// fraction only when it is not zero, datetimes in UTC with Z whatever offset
// the literal was built with, uuids in lower case. A null literal carries its
// type and is read as NULL. Every expected text is derived from the
// specification, not from the library.
public sealed class LiteralValueTests
{
    private static readonly IStoredSchemaDataSet One = new InlineTable(
        "t",
        "one",
        ("id", new LongColumnType())
    ).With(["1"]);

    // "Integer and decimal arithmetic": integers are the 64-bit range.
    [Theory]
    [InlineData(long.MinValue, "-9223372036854775808")]
    [InlineData(long.MaxValue, "9223372036854775807")]
    [InlineData(-1L, "-1")]
    [InlineData(0L, "0")]
    public void IntegerLiteralsAreWrittenWithoutPadding(long value, string expected)
    {
        Assert.Equal(expected, Value(new LiteralInteger(value)));
        Assert.Equal("long", ColumnType(new LiteralInteger(value)));
    }

    // "Numbers": a decimal is m x 10^-s with |m| < 10^28 and 0 <= s <= 28; the
    // result is written by its value, as "asString" writes it.
    [Theory]
    [InlineData("9999999999999999999999999999", "9999999999999999999999999999")]
    [InlineData("-9999999999999999999999999999", "-9999999999999999999999999999")]
    [InlineData("0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("-0.0000000000000000000000000001", "-0.0000000000000000000000000001")]
    [InlineData("9999999999999999999999999.999", "9999999999999999999999999.999")]
    [InlineData("0.9999999999999999999999999999", "0.9999999999999999999999999999")]
    [InlineData("1.0000000000000000000000000000", "1")]
    [InlineData("0.1000000000000000000000000000", "0.1")]
    [InlineData("100.00", "100")]
    [InlineData("-100.50", "-100.5")]
    [InlineData("0.000", "0")]
    [InlineData("12345678901234567890.12345678", "12345678901234567890.12345678")]
    public void DecimalLiteralsAreWrittenByTheirValue(string text, string expected)
    {
        LiteralDecimal literal = new(decimal.Parse(text, CultureInfo.InvariantCulture));

        Assert.Equal(expected, Value(literal));
        Assert.Equal("decimal", ColumnType(literal));
    }

    // "Dates and times": a date runs from 0001-01-01 to 9999-12-31.
    [Theory]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    [InlineData("0100-02-28")]
    [InlineData("2000-02-29")]
    [InlineData("0987-01-31")]
    public void DateLiteralsAreWrittenWithAFourDigitYear(string text)
    {
        LiteralDate literal = new(
            DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture)
        );

        Assert.Equal(text, Value(literal));
        Assert.Equal("date", ColumnType(literal));
    }

    // "Conversion results": hh:mm:ss, the fraction only when it is not zero,
    // without trailing zeros.
    [Theory]
    [InlineData(0, 0, 0, 0, "00:00:00")]
    [InlineData(23, 59, 59, 999999, "23:59:59.999999")]
    [InlineData(0, 0, 0, 1, "00:00:00.000001")]
    [InlineData(12, 30, 0, 500000, "12:30:00.5")]
    [InlineData(12, 30, 0, 120000, "12:30:00.12")]
    [InlineData(1, 2, 3, 40000, "01:02:03.04")]
    [InlineData(9, 5, 7, 0, "09:05:07")]
    public void TimeLiteralsAreWrittenWithTheFractionOnlyWhenNotZero(
        int hour,
        int minute,
        int second,
        int microsecond,
        string expected
    )
    {
        LiteralTime literal = new(
            new TimeOnly(hour, minute, second).Add(TimeSpan.FromTicks(microsecond * 10L))
        );

        Assert.Equal(expected, Value(literal));
        Assert.Equal("time", ColumnType(literal));
    }

    // "Temporal types": a datetime is an instant, results are returned in UTC
    // with Z; a literal built with an offset is the same instant.
    [Theory]
    [InlineData("0001-01-01T00:00:00Z", "0001-01-01T00:00:00Z")]
    [InlineData("9999-12-31T23:59:59.999999Z", "9999-12-31T23:59:59.999999Z")]
    [InlineData("2024-01-31T18:30:00Z", "2024-01-31T18:30:00Z")]
    [InlineData("2024-01-31T18:30:00+03:00", "2024-01-31T15:30:00Z")]
    [InlineData("2024-01-31T01:30:00+03:00", "2024-01-30T22:30:00Z")]
    [InlineData("2024-12-31T23:00:00-05:00", "2025-01-01T04:00:00Z")]
    [InlineData("2024-03-01T00:30:00+01:00", "2024-02-29T23:30:00Z")]
    [InlineData("2024-01-31T18:30:00.100Z", "2024-01-31T18:30:00.1Z")]
    [InlineData("2024-01-31T18:30:00.000001Z", "2024-01-31T18:30:00.000001Z")]
    public void DatetimeLiteralsAreWrittenInUtcWithZ(string text, string expected)
    {
        LiteralDatetime literal = new(
            DateTimeOffset.Parse(text, CultureInfo.InvariantCulture)
        );

        Assert.Equal(expected, Value(literal));
        Assert.Equal("datetime", ColumnType(literal));
    }

    // "Conversion results": a uuid is 8-4-4-4-12 hexadecimal digits in lower case.
    [Theory]
    [InlineData("3F2A6C1E-8B4D-4E2A-9C1F-1A2B3C4D5E6F")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("ffffffff-ffff-ffff-ffff-ffffffffffff")]
    public void UuidLiteralsAreWrittenInLowerCase(string text)
    {
        LiteralUuid literal = new(Guid.Parse(text));

        Assert.Equal(text.ToLowerInvariant(), Value(literal));
        Assert.Equal("uuid", ColumnType(literal));
    }

    // A string is its code points as they are: surrogate pairs, combining
    // marks, whitespace and control characters stay.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("  a  ")]
    [InlineData("\t\n\r")]
    [InlineData("\U0001F600")]
    [InlineData("a\U0001F600b")]
    [InlineData("é")]
    [InlineData("é")]
    [InlineData("\0")]
    [InlineData("null")]
    [InlineData("￿")]
    public void StringLiteralsAreKeptAsTheyAre(string text)
    {
        Assert.Equal(text, Value(new LiteralString(text)));
        Assert.Equal("string", ColumnType(new LiteralString(text)));
    }

    // "Null": a null literal always carries its type; the result is NULL,
    // which the storage layer writes as the empty text, in the column of that
    // type.
    [Theory]
    [InlineData("integer", "long")]
    [InlineData("decimal", "decimal")]
    [InlineData("string", "string")]
    [InlineData("boolean", "bool")]
    [InlineData("date", "date")]
    [InlineData("time", "time")]
    [InlineData("datetime", "datetime")]
    [InlineData("uuid", "uuid")]
    public void ANullLiteralIsNullInTheColumnOfItsType(string type, string columnType)
    {
        ExprProjection literal = type switch
        {
            "integer" => new LiteralIntegerNullable(),
            "decimal" => new LiteralDecimalNullable(),
            "string" => new LiteralStringNullable(),
            "boolean" => new LiteralBooleanNullable(),
            "date" => new LiteralDateNullable(),
            "time" => new LiteralTimeNullable(),
            "datetime" => new LiteralDatetimeNullable(),
            _ => new LiteralUuidNullable(),
        };

        Assert.Equal("", Value(literal));
        Assert.Equal(columnType, ColumnType(literal));
    }

    // "Null": a literal is nullable exactly when its value is null, so a
    // null literal compared with itself is equal ("null == null is true").
    [Fact]
    public void ANullLiteralEqualsANullLiteralOfTheSameType()
    {
        PureQLProjection projection = new(
            [One],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.one"),
                select:
                [
                    new SelectItemProjection(
                        "same",
                        new EqualDateProjection(
                            new LiteralDateNullable(),
                            new LiteralDateNullable()
                        )
                    ),
                    new SelectItemProjection(
                        "other",
                        new EqualDateProjection(
                            new LiteralDateNullable(),
                            new LiteralDate(new DateOnly(1, 1, 1))
                        )
                    ),
                ]
            )
        );

        Assert.Equal(["True"], ResultColumn.Texts(projection, "same"));
        Assert.Equal(["False"], ResultColumn.Texts(projection, "other"));
    }

    private static string Value(ExprProjection expression)
    {
        return Assert.Single(ResultColumn.Texts(Selecting(expression), "value"));
    }

    private static string ColumnType(ExprProjection expression)
    {
        return Assert
            .Single(Selecting(expression).TableSchema.Columns)
            .Type.Name.TextValue;
    }

    private static PureQLProjection Selecting(ExprProjection expression)
    {
        return new PureQLProjection(
            [One],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.one"),
                select: [new SelectItemProjection("value", expression)]
            )
        );
    }
}
