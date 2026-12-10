using System.Globalization;
using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Values read from stored cells, in every column type the library maps, with
// the edge spellings a store writes. A result cell is written as the
// specification's "Conversion results" table writes a value: one spelling per
// type, whatever the spelling of the stored cell. Each value is also used as a
// where condition, an order key, a group key and a join key, where it must
// compare as the value it is, not as the text it was stored in. Every
// expected text is derived from the specification, not from the library.
public sealed class StoredValueTests
{
    // "Conversion results": integers are decimal digits, no leading zeros;
    // "Integer and decimal arithmetic": the integers are the 64-bit range.
    [Theory]
    [InlineData("integer", "-9223372036854775808", "-9223372036854775808")]
    [InlineData("integer", "9223372036854775807", "9223372036854775807")]
    [InlineData("integer", "-0", "0")]
    [InlineData("integer", "0007", "7")]
    [InlineData("integer", "-0042", "-42")]
    // A decimal is written by its value: no exponent, no trailing zeros in the
    // fraction, no "-0", no point for a whole number.
    [InlineData("decimal", "9999999999999999999999999999", "9999999999999999999999999999")]
    [InlineData("decimal", "-9999999999999999999999999999", "-9999999999999999999999999999")]
    [InlineData("decimal", "0.0000000000000000000000000001", "0.0000000000000000000000000001")]
    [InlineData("decimal", "1.234567890123456789012345678", "1.234567890123456789012345678")]
    [InlineData("decimal", "-0.0", "0")]
    [InlineData("decimal", "0.00", "0")]
    [InlineData("decimal", "1.50", "1.5")]
    [InlineData("decimal", "007.500", "7.5")]
    [InlineData("decimal", "100", "100")]
    [InlineData("decimal", "100.000", "100")]
    [InlineData("decimal", "1E3", "1000")]
    [InlineData("decimal", "2.5e-3", "0.0025")]
    [InlineData("decimal", "-1200.0", "-1200")]
    // A date is YYYY-MM-DD with a four-digit year; "date" runs from 0001-01-01
    // to 9999-12-31, and a leap day is a day.
    [InlineData("date", "0001-01-01", "0001-01-01")]
    [InlineData("date", "9999-12-31", "9999-12-31")]
    [InlineData("date", "2024-02-29", "2024-02-29")]
    [InlineData("date", "0987-01-31", "0987-01-31")]
    // A time is hh:mm:ss, the fraction only when not zero, without trailing zeros.
    [InlineData("time", "00:00:00", "00:00:00")]
    [InlineData("time", "23:59:59.999999", "23:59:59.999999")]
    [InlineData("time", "12:30:00.500", "12:30:00.5")]
    [InlineData("time", "12:30:00.000000", "12:30:00")]
    [InlineData("time", "00:00:00.000001", "00:00:00.000001")]
    [InlineData("time", "12:30", "12:30:00")]
    // A datetime is written in UTC with Z; an instant has one spelling.
    [InlineData("datetime", "2024-01-31T18:30:00Z", "2024-01-31T18:30:00Z")]
    [InlineData("datetime", "0001-01-01T00:00:00Z", "0001-01-01T00:00:00Z")]
    [InlineData("datetime", "9999-12-31T23:59:59.999999Z", "9999-12-31T23:59:59.999999Z")]
    [InlineData("datetime", "2024-01-31T18:30:00.500Z", "2024-01-31T18:30:00.5Z")]
    [InlineData("datetime", "2024-01-31T18:30:00.000000Z", "2024-01-31T18:30:00Z")]
    [InlineData("datetime", "2024-01-31T18:30:00+03:00", "2024-01-31T15:30:00Z")]
    [InlineData("datetime", "2024-01-01T00:00:00-05:30", "2024-01-01T05:30:00Z")]
    [InlineData("datetime", "2024-03-01T01:00:00+02:00", "2024-02-29T23:00:00Z")]
    [InlineData("datetime", "2024-01-31T18:30:00", "2024-01-31T18:30:00Z")]
    [InlineData("datetime", "2024-12-31T23:59:59.999999Z", "2024-12-31T23:59:59.999999Z")]
    // A uuid is written in lower case.
    [InlineData("uuid", "3F2A6C1E-8B4D-4E2A-9C1F-1A2B3C4D5E6F", "3f2a6c1e-8b4d-4e2a-9c1f-1a2b3c4d5e6f")]
    [InlineData("uuid", "00000000-0000-0000-0000-000000000000", "00000000-0000-0000-0000-000000000000")]
    [InlineData("uuid", "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF", "ffffffff-ffff-ffff-ffff-ffffffffffff")]
    // A string is read as it is stored.
    [InlineData("string", "  padded  ", "  padded  ")]
    [InlineData("string", "\t", "\t")]
    [InlineData("string", " ", " ")]
    [InlineData("string", "\U0001F600\U0001F680", "\U0001F600\U0001F680")]
    [InlineData("string", "é", "é")]
    [InlineData("string", "a\nb\r\nc", "a\nb\r\nc")]
    [InlineData("string", "null", "null")]
    public void ACellIsReadAsTheValueItsTypeHoldsAndWrittenInTheOneSpelling(
        string type,
        string stored,
        string expected
    )
    {
        PureQLProjection projection = Reading(type, [stored], Field(type, "v", true));

        Assert.Equal([expected], ResultColumn.Texts(projection, "v"));
    }

    // The same cell read under a non-null declaration is the same value, and
    // the result column's type is the declared type.
    [Theory]
    [InlineData("integer", "0007", "7", "long")]
    [InlineData("decimal", "1.50", "1.5", "decimal")]
    [InlineData("date", "0001-01-01", "0001-01-01", "date")]
    [InlineData("time", "23:59:59.999999", "23:59:59.999999", "time")]
    [InlineData("datetime", "2024-01-31T18:30:00+03:00", "2024-01-31T15:30:00Z", "datetime")]
    [InlineData("uuid", "ABCDEF00-0000-0000-0000-000000000001", "abcdef00-0000-0000-0000-000000000001", "uuid")]
    public void ANonNullDeclarationReadsTheSameValueAndTypesTheColumn(
        string type,
        string stored,
        string expected,
        string columnType
    )
    {
        PureQLProjection projection = Reading(type, [stored], Field(type, "v", false));

        Assert.Equal([expected], ResultColumn.Texts(projection, "v"));
        Assert.Equal(columnType, Assert.Single(projection.TableSchema.Columns).Type.Name.TextValue);
    }

    // "Sorting": a datetime is ordered by the instant, so cells written with
    // other offsets sort by the UTC instant they denote, not by their text.
    [Fact]
    public void DatetimeCellsWithOffsetsSortByTheirInstant()
    {
        PureQLProjection projection = Reading(
            "datetime",
            [
                "2024-01-01T10:00:00+05:00",
                "2024-01-01T04:00:00Z",
                "2023-12-31T23:30:00-01:00",
                "2024-01-01T00:30:00Z",
            ],
            Field("datetime", "v", false),
            order: true
        );

        Assert.Equal(
            [
                "2024-01-01T00:30:00Z",
                "2024-01-01T00:30:00Z",
                "2024-01-01T04:00:00Z",
                "2024-01-01T05:00:00Z",
            ],
            ResultColumn.Texts(projection, "v")
        );
    }

    // "Ordering and equality": decimals compare as numbers, not as text, so
    // "9" is before "10.5" and "-2" before "-1.5".
    [Fact]
    public void DecimalCellsSortAsNumbersNotAsText()
    {
        PureQLProjection projection = Reading(
            "decimal",
            ["10.5", "9", "-1.5", "-2", "0.25", "100"],
            Field("decimal", "v", false),
            order: true
        );

        Assert.Equal(["-2", "-1.5", "0.25", "9", "10.5", "100"], ResultColumn.Texts(projection, "v"));
    }

    // Integers compare as numbers: 9 is before 10 and -10 before -9.
    [Fact]
    public void IntegerCellsSortAsNumbersNotAsText()
    {
        PureQLProjection projection = Reading(
            "integer",
            ["10", "9", "-9", "-10", "0", "-0", "9223372036854775807"],
            Field("integer", "v", false),
            order: true
        );

        Assert.Equal(
            ["-10", "-9", "0", "0", "9", "10", "9223372036854775807"],
            ResultColumn.Texts(projection, "v")
        );
    }

    // "Ordering and equality": false before true, whatever the stored case.
    [Fact]
    public void BooleanCellsOfEverySpellingSortFalseBeforeTrue()
    {
        PureQLProjection projection = Reading(
            "boolean",
            ["TRUE", "false", "True", "FALSE"],
            Field("boolean", "v", false),
            order: true
        );

        Assert.Equal(
            ["false", "false", "true", "true"],
            ResultColumn.Texts(projection, "v").Select(text => text.ToLowerInvariant())
        );
    }

    // A where condition compares the value of a stored cell, so cells that
    // spell one value in several ways all match a literal of it.
    [Theory]
    [InlineData("decimal", "1.5", new[] { "1.50", "1.5", "01.5", "15E-1", "1.51" }, 4)]
    [InlineData("date", "2024-02-29", new[] { "2024-02-29", "2024-02-28" }, 1)]
    [InlineData("time", "12:30:00.5", new[] { "12:30:00.500", "12:30:00.5", "12:30:00" }, 2)]
    [InlineData("datetime", "2024-01-31T15:30:00Z", new[] { "2024-01-31T18:30:00+03:00", "2024-01-31T15:30:00Z", "2024-01-31T15:30:01Z" }, 2)]
    [InlineData("uuid", "abcdef00-0000-0000-0000-000000000001", new[] { "ABCDEF00-0000-0000-0000-000000000001", "abcdef00-0000-0000-0000-000000000001", "abcdef00-0000-0000-0000-000000000002" }, 2)]
    [InlineData("integer", "7", new[] { "7", "007", "-7", "8" }, 2)]
    public void CellsOfOneValueInSeveralSpellingsAllMatchALiteralOfIt(
        string type,
        string literal,
        string[] cells,
        int matches
    )
    {
        PureQLProjection projection = Reading(
            type,
            cells,
            Field(type, "v", false),
            where: Equal(type, literal)
        );

        Assert.Equal(matches, ResultColumn.Texts(projection, "v").Count);
    }

    // Grouping is by value: "1.5" and "1.50" are one decimal, "-0.0" and "0"
    // one zero, and a uuid in upper case is the uuid in lower case.
    [Theory]
    [InlineData("decimal", new[] { "1.5", "1.50", "01.5", "-0.0", "0", "0.00" }, 2)]
    [InlineData("uuid", new[] { "ABCDEF00-0000-0000-0000-000000000001", "abcdef00-0000-0000-0000-000000000001" }, 1)]
    [InlineData("datetime", new[] { "2024-01-01T03:00:00+03:00", "2024-01-01T00:00:00Z", "2023-12-31T19:00:00-05:00" }, 1)]
    [InlineData("integer", new[] { "7", "007", "-0", "0" }, 2)]
    [InlineData("time", new[] { "01:00:00", "01:00:00.000", "01:00:00.1" }, 2)]
    [InlineData("boolean", new[] { "True", "TRUE", "true", "false", "FALSE" }, 2)]
    public void GroupKeysTakeCellsOfOneValueTogether(string type, string[] cells, int groups)
    {
        PureQLProjection projection = new(
            [Table(type, cells)],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.cells"),
                groupBy: [new GroupKey("k", KeyField(type))],
                select: [new SelectItemGroup("k", Key(type))]
            )
        );

        Assert.Equal(groups, ResultColumn.Texts(projection, "k").Count);
    }

    // A join key is a value too: a uuid in upper case on one side joins the
    // same uuid in lower case on the other, and a decimal "2.0" joins "2".
    [Theory]
    [InlineData("uuid", "ABCDEF00-0000-0000-0000-000000000001", "abcdef00-0000-0000-0000-000000000001")]
    [InlineData("decimal", "2.0", "2.00")]
    [InlineData("datetime", "2024-01-01T03:00:00+03:00", "2024-01-01T00:00:00Z")]
    [InlineData("time", "10:00:00.0", "10:00:00")]
    [InlineData("integer", "0002", "2")]
    public void ACellJoinsACellOfTheSameValueWrittenAnotherWay(
        string type,
        string left,
        string right
    )
    {
        PureQLProjection projection = new(
            [Table(type, [left], "a"), Table(type, [right], "b")],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("a.cells", "x"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "b.cells",
                        EqualFields(type),
                        "y"
                    ),
                ],
                select: [new SelectItemProjection("v", Field(type, "v", false, "x"))]
            )
        );

        _ = Assert.Single(ResultColumn.Texts(projection, "v"));
    }

    // The empty text is the storage layer's NULL, in every type that is
    // declared nullable; a string column declared non-null reads it as "".
    [Theory]
    [InlineData("integer")]
    [InlineData("decimal")]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("datetime")]
    [InlineData("uuid")]
    [InlineData("boolean")]
    public void AnEmptyCellDeclaredNullableIsNullInEveryType(string type)
    {
        PureQLProjection projection = Reading(type, [""], Field(type, "v", true));

        Assert.Equal([""], ResultColumn.Texts(projection, "v"));
    }

    private static IColumnType ColumnType(string type)
    {
        return type switch
        {
            "integer" => new LongColumnType(),
            "decimal" => new DoubleColumnType(),
            "date" => new DateColumnType(),
            "time" => new TimeColumnType(),
            "datetime" => new DateTimeColumnType(),
            "uuid" => new UuidColumnType(),
            "boolean" => new BoolColumnType(),
            _ => new StringColumnType(),
        };
    }

    private static IStoredSchemaDataSet Table(
        string type,
        string[] cells,
        string schema = "t"
    )
    {
        return new InlineTable(schema, "cells", ("v", ColumnType(type))).With(
            [.. cells.Select(cell => new[] { cell })]
        );
    }

    private static PureQLProjection Reading(
        string type,
        string[] cells,
        ExprProjection read,
        BooleanRow? where = null,
        bool order = false
    )
    {
        return new PureQLProjection(
            [Table(type, cells)],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.cells"),
                select: [new SelectItemProjection("v", read)],
                where: where,
                orderBy: order ? [new OrderItemProjectionExpression(read)] : null
            )
        );
    }

    private static ExprProjection Field(
        string type,
        string name,
        bool nullable,
        string source = "t.cells"
    )
    {
        return (type, nullable) switch
        {
            ("integer", true) => new FieldIntegerNullable(source, name),
            ("integer", false) => new FieldInteger(source, name),
            ("decimal", true) => new FieldDecimalNullable(source, name),
            ("decimal", false) => new FieldDecimal(source, name),
            ("date", true) => new FieldDateNullable(source, name),
            ("date", false) => new FieldDate(source, name),
            ("time", true) => new FieldTimeNullable(source, name),
            ("time", false) => new FieldTime(source, name),
            ("datetime", true) => new FieldDatetimeNullable(source, name),
            ("datetime", false) => new FieldDatetime(source, name),
            ("uuid", true) => new FieldUuidNullable(source, name),
            ("uuid", false) => new FieldUuid(source, name),
            ("boolean", true) => new FieldBooleanNullable(source, name),
            ("boolean", false) => new FieldBoolean(source, name),
            (_, true) => new FieldStringNullable(source, name),
            _ => new FieldString(source, name),
        };
    }

    private static ExprRow KeyField(string type)
    {
        return type switch
        {
            "integer" => new FieldInteger("t.cells", "v"),
            "decimal" => new FieldDecimal("t.cells", "v"),
            "date" => new FieldDate("t.cells", "v"),
            "time" => new FieldTime("t.cells", "v"),
            "datetime" => new FieldDatetime("t.cells", "v"),
            "uuid" => new FieldUuid("t.cells", "v"),
            _ => new FieldBoolean("t.cells", "v"),
        };
    }

    private static ExprGroup Key(string type)
    {
        return type switch
        {
            "integer" => new KeyInteger("k"),
            "decimal" => new KeyDecimal("k"),
            "date" => new KeyDate("k"),
            "time" => new KeyTime("k"),
            "datetime" => new KeyDatetime("k"),
            "uuid" => new KeyUuid("k"),
            _ => new KeyBoolean("k"),
        };
    }

    private static BooleanRow Equal(string type, string literal)
    {
        return type switch
        {
            "integer" => new EqualDecimalRow(
                new FieldInteger("t.cells", "v"),
                new LiteralInteger(long.Parse(literal, CultureInfo.InvariantCulture))
            ),
            "decimal" => new EqualDecimalRow(
                new FieldDecimal("t.cells", "v"),
                new LiteralDecimal(decimal.Parse(literal, CultureInfo.InvariantCulture))
            ),
            "date" => new EqualDateRow(
                new FieldDate("t.cells", "v"),
                new LiteralDate(DateOnly.Parse(literal, CultureInfo.InvariantCulture))
            ),
            "time" => new EqualTimeRow(
                new FieldTime("t.cells", "v"),
                new LiteralTime(TimeOnly.Parse(literal, CultureInfo.InvariantCulture))
            ),
            "datetime" => new EqualDatetimeRow(
                new FieldDatetime("t.cells", "v"),
                new LiteralDatetime(
                    DateTimeOffset.Parse(
                        literal,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal
                    )
                )
            ),
            _ => new EqualUuidRow(
                new FieldUuid("t.cells", "v"),
                new LiteralUuid(Guid.Parse(literal))
            ),
        };
    }

    private static BooleanRow EqualFields(string type)
    {
        return type switch
        {
            "integer" => new EqualDecimalRow(
                new FieldInteger("x", "v"),
                new FieldInteger("y", "v")
            ),
            "decimal" => new EqualDecimalRow(
                new FieldDecimal("x", "v"),
                new FieldDecimal("y", "v")
            ),
            "time" => new EqualTimeRow(new FieldTime("x", "v"), new FieldTime("y", "v")),
            "datetime" => new EqualDatetimeRow(
                new FieldDatetime("x", "v"),
                new FieldDatetime("y", "v")
            ),
            _ => new EqualUuidRow(new FieldUuid("x", "v"), new FieldUuid("y", "v")),
        };
    }
}
