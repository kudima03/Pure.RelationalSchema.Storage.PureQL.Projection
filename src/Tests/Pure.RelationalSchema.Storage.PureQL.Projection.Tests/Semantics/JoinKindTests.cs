using System.Globalization;
using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.JoinQueries;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Every join kind as Evaluation defines it: inner keeps the pairs on is true
// for, left also every row so far that matched nothing, right every joined
// row that matched nothing, full both. The expected rows are computed by the
// nested loops of JoinOracle over the same cells and compared as sets with
// repetition, since a query without orderBy returns its rows in no order.
public sealed class JoinKindTests
{
    private static readonly JoinKind[] Kinds =
    [
        JoinKind.Inner,
        JoinKind.Left,
        JoinKind.Right,
        JoinKind.Full,
    ];

    private static readonly string[] Types =
    [
        "string",
        "decimal",
        "boolean",
        "date",
        "time",
        "datetime",
        "uuid",
    ];

    private static readonly string?[][] Left =
    [
        ["1", "1"],
        ["2", "2"],
        ["3", null],
        ["4", "2"],
        ["5", "9"],
    ];

    private static readonly string?[][] Right =
    [
        ["10", "2"],
        ["20", null],
        ["30", "1"],
        ["40", "7"],
        ["50", "2"],
    ];

    public static TheoryData<JoinKind, string> TypedKeys
    {
        get
        {
            TheoryData<JoinKind, string> data = [];

            foreach (JoinKind kind in Kinds)
            {
                foreach (string type in Types)
                {
                    data.Add(kind, type);
                }
            }

            return data;
        }
    }

    public static TheoryData<JoinKind, string, string> Sides
    {
        get
        {
            TheoryData<JoinKind, string, string> data = [];
            (string On, string Empty)[] sides =
            [
                ("key", "left"),
                ("key", "right"),
                ("key", "both"),
                ("true", "none"),
                ("true", "left"),
                ("true", "right"),
                ("false", "none"),
            ];

            foreach (JoinKind kind in Kinds)
            {
                foreach ((string on, string empty) in sides)
                {
                    data.Add(kind, on, empty);
                }
            }

            return data;
        }
    }

    // "equal on two nullable keys pairs the rows whose keys are both null",
    // and equality is by value for every type: a decimal by its number
    // whatever its scale, a datetime by its instant whatever offset it is
    // written with, a uuid whatever its case.
    [Theory]
    [MemberData(nameof(TypedKeys))]
    public void NullableKeysOfEveryTypePairByValueAndNullWithNull(
        JoinKind kind,
        string type
    )
    {
        AssertTyped(kind, type, false);
    }

    // "To match only non-null keys, add notEqual(key, null)": the pairs of
    // two null keys are gone, a null key pairs with no value of its type
    // either (not with zero, false, midnight or the first day), and the rows
    // left without a match are still kept by the outer kinds.
    [Theory]
    [MemberData(nameof(TypedKeys))]
    public void KeysGuardedAgainstNullOnBothSidesPairOnlyByValue(
        JoinKind kind,
        string type
    )
    {
        AssertTyped(kind, type, true);
    }

    // A source without rows: inner gives nothing, an outer kind keeps the
    // rows of its other side with nulls. "on with the literal true is a
    // cross join", and with the literal false no pair is kept, so every row
    // an outer kind keeps is unmatched.
    [Theory]
    [MemberData(nameof(Sides))]
    public void EmptySourcesAndConstantConditionsKeepTheRowsOfTheOuterSide(
        JoinKind kind,
        string on,
        string empty
    )
    {
        string?[][] left = empty is "left" or "both" ? [] : Left;
        string?[][] right = empty is "right" or "both" ? [] : Right;
        BooleanRow condition = on switch
        {
            "true" => new LiteralBoolean(true),
            "false" => new LiteralBoolean(false),
            _ => Equal(Integer("l", "k"), Integer("r", "k")),
        };

        PureQLProjection projection = Query(
            [Stored("l", left, new LongColumnType()), Stored("r", right, new LongColumnType())],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", condition)],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))]
        );

        JoinOracle expected = JoinOracle
            .From(left)
            .Join(
                kind,
                right,
                row =>
                    on == "true"
                    || (
                        on == "key"
                        && JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 1)
                    )
            );

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    // The counts the three rules give for five rows on each side, written
    // out: a cross join has 25 pairs under every kind; under false, inner
    // has none, left and right the 5 rows of their outer side, full all 10.
    [Theory]
    [InlineData(JoinKind.Inner, true, 25)]
    [InlineData(JoinKind.Left, true, 25)]
    [InlineData(JoinKind.Right, true, 25)]
    [InlineData(JoinKind.Full, true, 25)]
    [InlineData(JoinKind.Inner, false, 0)]
    [InlineData(JoinKind.Left, false, 5)]
    [InlineData(JoinKind.Right, false, 5)]
    [InlineData(JoinKind.Full, false, 10)]
    public void ConstantConditionGivesTheProductOrOnlyUnmatchedRows(
        JoinKind kind,
        bool on,
        int count
    )
    {
        PureQLProjection projection = Query(
            [Stored("l", Left, new LongColumnType()), Stored("r", Right, new LongColumnType())],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", new LiteralBoolean(on))],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))]
        );

        Assert.Equal(count, projection.Count());
    }

    private static void AssertTyped(JoinKind kind, string type, bool guarded)
    {
        (
            IColumnType column,
            string?[] leftKeys,
            string?[] rightKeys,
            Func<string, object> value,
            BooleanRow equal,
            BooleanRow leftGuard,
            BooleanRow rightGuard
        ) = Typed(type);
        string?[][] left =
        [
            .. leftKeys.Select((key, index) => new[] { $"{index + 1}", key }),
        ];
        string?[][] right =
        [
            .. rightKeys.Select((key, index) => new[] { $"{(index + 1) * 10}", key }),
        ];

        PureQLProjection projection = Query(
            [Stored("l", left, column), Stored("r", right, column)],
            new FromEntity("s.l", "l"),
            [
                Join(
                    kind,
                    "r",
                    "r",
                    guarded ? And(equal, leftGuard, rightGuard) : equal
                ),
            ],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))]
        );

        JoinOracle expected = JoinOracle
            .From(left)
            .Join(
                kind,
                right,
                row =>
                    (JoinOracle.Text(row, 0, 1), JoinOracle.Text(row, 1, 1)) switch
                    {
                        (null, null) => !guarded,
                        (string l, string r) => value(l).Equals(value(r)),
                        _ => false,
                    }
            );

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    private static (
        IColumnType Column,
        string?[] Left,
        string?[] Right,
        Func<string, object> Value,
        BooleanRow Equal,
        BooleanRow LeftGuard,
        BooleanRow RightGuard
    ) Typed(string type)
    {
        return type switch
        {
            "string" => (
                new StringColumnType(),
                ["x", "y", null, "x", "z", "Y"],
                ["x", null, "y", "y", "w", null],
                text => text,
                new EqualStringRow(
                    new FieldStringNullable("l", "k"),
                    new FieldStringNullable("r", "k")
                ),
                new NotEqualStringRow(
                    new FieldStringNullable("l", "k"),
                    new LiteralStringNullable()
                ),
                new NotEqualStringRow(
                    new FieldStringNullable("r", "k"),
                    new LiteralStringNullable()
                )
            ),
            "decimal" => (
                new DoubleColumnType(),
                ["1.5", "1.50", null, "0", "-2", "7"],
                ["1.5", null, "0.0", "3", null, "-2.000"],
                text => decimal.Parse(text, CultureInfo.InvariantCulture),
                new EqualDecimalRow(
                    new FieldDecimalNullable("l", "k"),
                    new FieldDecimalNullable("r", "k")
                ),
                new NotEqualDecimalRow(
                    new FieldDecimalNullable("l", "k"),
                    new LiteralDecimalNullable()
                ),
                new NotEqualDecimalRow(
                    new FieldDecimalNullable("r", "k"),
                    new LiteralDecimalNullable()
                )
            ),
            "boolean" => (
                new BoolColumnType(),
                ["True", "False", null, "True"],
                ["False", null, "False", null],
                text => text,
                new EqualBooleanRow(
                    new FieldBooleanNullable("l", "k"),
                    new FieldBooleanNullable("r", "k")
                ),
                new NotEqualBooleanRow(
                    new FieldBooleanNullable("l", "k"),
                    new LiteralBooleanNullable()
                ),
                new NotEqualBooleanRow(
                    new FieldBooleanNullable("r", "k"),
                    new LiteralBooleanNullable()
                )
            ),
            "date" => (
                new DateColumnType(),
                ["2024-01-05", "2024-02-29", null, "2024-01-05", "0001-01-01"],
                ["2024-01-05", null, "2024-02-29", "2024-02-29", "2025-01-01", null],
                text => text,
                new EqualDateRow(
                    new FieldDateNullable("l", "k"),
                    new FieldDateNullable("r", "k")
                ),
                new NotEqualDateRow(
                    new FieldDateNullable("l", "k"),
                    new LiteralDateNullable()
                ),
                new NotEqualDateRow(
                    new FieldDateNullable("r", "k"),
                    new LiteralDateNullable()
                )
            ),
            "time" => (
                new TimeColumnType(),
                ["00:30:00", "23:59:59", null, "00:30:00.000001", "00:00:00"],
                ["00:30:00", null, "00:30:00.000001", "12:00:00", null],
                text => TimeOnly.Parse(text, CultureInfo.InvariantCulture),
                new EqualTimeRow(
                    new FieldTimeNullable("l", "k"),
                    new FieldTimeNullable("r", "k")
                ),
                new NotEqualTimeRow(
                    new FieldTimeNullable("l", "k"),
                    new LiteralTimeNullable()
                ),
                new NotEqualTimeRow(
                    new FieldTimeNullable("r", "k"),
                    new LiteralTimeNullable()
                )
            ),
            "datetime" => (
                new DateTimeColumnType(),
                [
                    "2024-01-01T00:00:00Z",
                    "2024-01-01T03:00:00+03:00",
                    null,
                    "2024-06-01T12:00:00.000001Z",
                    "2024-06-01T12:00:00Z",
                    null,
                ],
                [
                    "2024-01-01T00:00:00Z",
                    null,
                    "2024-06-01T12:00:00.000001Z",
                    "2024-01-01T00:00:01Z",
                    "0001-01-01T00:00:00Z",
                ],
                text =>
                    DateTimeOffset.Parse(text, CultureInfo.InvariantCulture).UtcTicks,
                new EqualDatetimeRow(
                    new FieldDatetimeNullable("l", "k"),
                    new FieldDatetimeNullable("r", "k")
                ),
                new NotEqualDatetimeRow(
                    new FieldDatetimeNullable("l", "k"),
                    new LiteralDatetimeNullable()
                ),
                new NotEqualDatetimeRow(
                    new FieldDatetimeNullable("r", "k"),
                    new LiteralDatetimeNullable()
                )
            ),
            "uuid" => (
                new UuidColumnType(),
                [
                    "0000000a-0000-0000-0000-00000000000b",
                    "0000000A-0000-0000-0000-00000000000B",
                    null,
                    "11111111-1111-1111-1111-111111111111",
                    "00000000-0000-0000-0000-000000000000",
                ],
                [
                    "0000000a-0000-0000-0000-00000000000b",
                    null,
                    null,
                    "22222222-2222-2222-2222-222222222222",
                ],
                text => Guid.Parse(text),
                new EqualUuidRow(
                    new FieldUuidNullable("l", "k"),
                    new FieldUuidNullable("r", "k")
                ),
                new NotEqualUuidRow(
                    new FieldUuidNullable("l", "k"),
                    new LiteralUuidNullable()
                ),
                new NotEqualUuidRow(
                    new FieldUuidNullable("r", "k"),
                    new LiteralUuidNullable()
                )
            ),
            _ => throw new ArgumentException(type),
        };
    }

    private static IStoredSchemaDataSet Stored(
        string name,
        string?[][] rows,
        IColumnType key
    )
    {
        return Tbl(name, rows, ("id", new LongColumnType()), ("k", key));
    }
}
