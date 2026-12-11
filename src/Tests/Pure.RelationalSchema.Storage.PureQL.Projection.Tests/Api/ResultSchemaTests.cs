using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// The result table: one column per select item in the order of the select,
// typed per ValueTypes (integer: long, decimal: the library's exact decimal
// column, string, boolean: bool, date, time, datetime, uuid), nameless and
// without indexes; each row holds exactly one cell per column, whose text is
// written as CellText says (a decimal exact in one spelling, no exponent, no
// trailing zeros, no -0; dates yyyy-MM-dd; times HH:mm:ss with a fraction
// only when present; datetimes in UTC with Z; lower case uuids; NULL as empty
// text).
public sealed class ResultSchemaTests
{
    private static readonly InlineTable Kinds = new(
        "t",
        "kinds",
        ("n", new LongColumnType()),
        ("d", new DoubleColumnType()),
        ("s", new StringColumnType()),
        ("b", new BoolColumnType()),
        ("day", new DateColumnType()),
        ("t", new TimeColumnType()),
        ("at", new DateTimeColumnType()),
        ("u", new UuidColumnType())
    );

    private static readonly string[][] KindRows =
    [
        [
            "42",
            "1.50",
            "pen",
            "true",
            "2024-02-29",
            "07:08:09",
            "2024-03-05T10:20:30Z",
            "7FFFFFFF-ffff-ffff-ffff-ffffffffffff",
        ],
        [
            "-7",
            "-0.0",
            "",
            "false",
            "0001-01-01",
            "23:59:59.250000",
            "2024-03-05T12:20:30.5+02:00",
            "00000000-0000-0000-0000-000000000001",
        ],
        ["", "", "", "", "", "", "", ""],
    ];

    // from t.kinds k select n, d, s, b, day, t, at, u (all nullable fields)
    private static PureQLProjection AllKinds(params string[] columns)
    {
        Dictionary<string, SelectItemProjection> items = new()
        {
            ["n"] = new("n", new FieldIntegerNullable("k", "n")),
            ["d"] = new("d", new FieldDecimalNullable("k", "d")),
            ["s"] = new("s", new FieldStringNullable("k", "s")),
            ["b"] = new("b", new FieldBooleanNullable("k", "b")),
            ["day"] = new("day", new FieldDateNullable("k", "day")),
            ["t"] = new("t", new FieldTimeNullable("k", "t")),
            ["at"] = new("at", new FieldDatetimeNullable("k", "at")),
            ["u"] = new("u", new FieldUuidNullable("k", "u")),
        };

        return new PureQLProjection(
            [Kinds.With(KindRows)],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.kinds", "k"),
                select: [.. columns.Select(column => items[column])]
            )
        );
    }

    // Every PureQL type has its column type; integer is long, decimal the
    // library's decimal column (not double).
    [Theory]
    [InlineData("n", "long")]
    [InlineData("d", "decimal")]
    [InlineData("s", "string")]
    [InlineData("b", "bool")]
    [InlineData("day", "date")]
    [InlineData("t", "time")]
    [InlineData("at", "datetime")]
    [InlineData("u", "uuid")]
    public void ColumnOfAPureQlTypeHasItsColumnType(string column, string type)
    {
        PureQLProjection projection = AllKinds(column);

        Assert.Equal(
            $"{column}:{type}",
            projection
                .TableSchema.Columns.Select(c =>
                    $"{c.Name.TextValue}:{c.Type.Name.TextValue}"
                )
                .Single()
        );
    }

    [Fact]
    public void ColumnsAreInTheOrderOfTheSelectNotOfTheTable()
    {
        PureQLProjection projection = AllKinds("u", "n", "s");

        Assert.Equal(
            ["u", "n", "s"],
            projection.TableSchema.Columns.Select(c => c.Name.TextValue)
        );
    }

    [Fact]
    public void ColumnOfAnExpressionTakesTheTypeOfTheExpression()
    {
        PureQLProjection projection = new(
            [Kinds.With(KindRows)],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.kinds", "k"),
                select:
                [
                    new SelectItemProjection("one", new LiteralInteger(1)),
                    new SelectItemProjection("half", new LiteralDecimal(0.5m)),
                    new SelectItemProjection("word", new LiteralString("w")),
                ]
            )
        );

        Assert.Equal(
            ["one:long", "half:decimal", "word:string"],
            projection.TableSchema.Columns.Select(c =>
                $"{c.Name.TextValue}:{c.Type.Name.TextValue}"
            )
        );
    }

    [Fact]
    public void EveryRowHoldsExactlyTheCellsOfTheTableSchemaColumns()
    {
        PureQLProjection projection = AllKinds("s", "n", "u");

        foreach (IRow row in projection)
        {
            Assert.Equal(
                projection.TableSchema.Columns.Select(c => c.Name.TextValue).Order(),
                row.Cells.Keys.Select(c => c.Name.TextValue).Order()
            );
        }
    }

    [Fact]
    public void SchemaIsKnownBeforeAnyEnumerationAndStaysTheSame()
    {
        PureQLProjection projection = AllKinds("n", "s");

        string[] before = [.. projection.TableSchema.Columns.Select(c => c.Name.TextValue)];
        _ = projection.ToList();
        string[] after = [.. projection.TableSchema.Columns.Select(c => c.Name.TextValue)];

        Assert.Equal(["n", "s"], before);
        Assert.Equal(before, after);
    }

    [Fact]
    public void IntegerCellsAreWrittenInInvariantDigits()
    {
        Assert.Equal(["42", "-7", ""], ResultColumn.Texts(AllKinds("n"), "n"));
    }

    // 1.50 has no trailing zero, -0.0 has no sign, NULL is empty text.
    [Fact]
    public void DecimalCellsAreWrittenWithoutTrailingZerosOrNegativeZero()
    {
        Assert.Equal(["1.5", "0", ""], ResultColumn.Texts(AllKinds("d"), "d"));
    }

    [Fact]
    public void StringCellIsTheTextAndNullIsEmptyText()
    {
        Assert.Equal(["pen", "", ""], ResultColumn.Texts(AllKinds("s"), "s"));
    }

    [Fact]
    public void DateCellsAreWrittenAsYearMonthDayWithFourDigitYear()
    {
        Assert.Equal(
            ["2024-02-29", "0001-01-01", ""],
            ResultColumn.Texts(AllKinds("day"), "day")
        );
    }

    [Fact]
    public void TimeCellsHaveAFractionOnlyWhenPresent()
    {
        Assert.Equal(
            ["07:08:09", "23:59:59.25", ""],
            ResultColumn.Texts(AllKinds("t"), "t")
        );
    }

    // A datetime is an instant: written in UTC with Z, an offset converted.
    [Fact]
    public void DatetimeCellsAreInUtcWithZ()
    {
        Assert.Equal(
            ["2024-03-05T10:20:30Z", "2024-03-05T10:20:30.5Z", ""],
            ResultColumn.Texts(AllKinds("at"), "at")
        );
    }

    [Fact]
    public void UuidCellsAreWrittenInLowerCase()
    {
        Assert.Equal(
            [
                "7fffffff-ffff-ffff-ffff-ffffffffffff",
                "00000000-0000-0000-0000-000000000001",
                "",
            ],
            ResultColumn.Texts(AllKinds("u"), "u")
        );
    }

    [Fact]
    public void BooleanCellsAreTheNamesOfTheValues()
    {
        Assert.Equal(
            ["True", "False", ""],
            ResultColumn.Texts(AllKinds("b"), "b").Select(Normalized)
        );
    }

    [Fact]
    public void RowsOfSeveralColumnsKeepEveryCellWithItsColumn()
    {
        IReadOnlyList<IRow> rows = [.. AllKinds("s", "n")];

        Assert.Equal(["pen", "", ""], ResultColumn.Texts(rows, "s"));
        Assert.Equal(["42", "-7", ""], ResultColumn.Texts(rows, "n"));
    }

    [Fact]
    public void ExpressionDecimalIsWrittenExactlyWithoutExponent()
    {
        PureQLProjection projection = new(
            [Kinds.With(KindRows)],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.kinds", "k"),
                select:
                [
                    new SelectItemProjection("tiny", new LiteralDecimal(0.0000001m)),
                    new SelectItemProjection("wide", new LiteralDecimal(120.500m)),
                ]
            )
        );

        Assert.Equal(
            ["0.0000001", "0.0000001", "0.0000001"],
            ResultColumn.Texts(projection, "tiny")
        );
        Assert.Equal(["120.5", "120.5", "120.5"], ResultColumn.Texts(projection, "wide"));
    }

    private static string Normalized(string text)
    {
        return text.Length == 0
            ? text
            : char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant();
    }
}
