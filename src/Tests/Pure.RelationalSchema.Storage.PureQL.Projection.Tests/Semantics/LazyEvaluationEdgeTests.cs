using System.Globalization;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Evaluation, Laziness" where the tree is reshaped for speed: an equality of
// join.on taken as a hash key, a where condition moved to a source's scan, a
// window function computed by a pass before the select, a comparison with a
// null literal folded away. Each must still evaluate exactly what the
// specification evaluates: and stops at its first false condition, if
// evaluates only the branch it takes, where is evaluated for the rows the
// joins leave, and both operands of a comparison are evaluated.
public sealed class LazyEvaluationEdgeTests
{
    private const string A = "t.ea";

    private const string B = "t.eb";

    private const string Tokyo = "Asia/Tokyo";

    // Rows by id: n is 5 and 0; s is "3" and "x", which is no integer; dt is
    // an instant of 2024 and the last second of 9999 in UTC, which is already
    // the year 10000 in Tokyo; d is a date; big is the largest integer, so
    // big * id overflows in row 2 only.
    private static readonly IStoredSchemaDataSet Left = new InlineTable(
        "t",
        "ea",
        ("id", new LongColumnType()),
        ("n", new LongColumnType()),
        ("s", new StringColumnType()),
        ("dt", new DateTimeColumnType()),
        ("zone", new StringColumnType()),
        ("d", new DateColumnType()),
        ("big", new LongColumnType())
    ).With(
        ["1", "5", "3", "2024-01-01T00:00:00Z", Tokyo, "2024-01-01", Max()],
        ["2", "0", "x", "9999-12-31T23:59:59Z", Tokyo, "2024-01-01", Max()]
    );

    // The joined rows: ids 1 and 3, so row 2 of the left table matches no id.
    private static readonly IStoredSchemaDataSet Right = new InlineTable(
        "t",
        "eb",
        ("id", new LongColumnType())
    ).With(["1"], ["3"]);

    private static readonly IStoredSchemaDataSet NoRight = new InlineTable(
        "t",
        "eb",
        ("id", new LongColumnType())
    ).With();

    // on: and(equal(a.n, 5), equal(asInteger(a.s), b.id)). Row 2 has n = 0,
    // so the and stops there and never reads its s; row 1 reads "3". A left
    // join keeps row 2 unmatched, also when there is no joined row at all.
    [Theory]
    [InlineData(JoinKind.Inner, false, new[] { "1|3" })]
    [InlineData(JoinKind.Left, false, new[] { "1|3", "2|" })]
    [InlineData(JoinKind.Left, true, new[] { "1|", "2|" })]
    public void JoinKeyAfterAFalseConditionOfOnIsNotEvaluated(
        JoinKind kind,
        bool noJoinedRows,
        string[] expected
    )
    {
        Assert.Equal(
            expected,
            Pairs(
                kind,
                new AndRow([NIsFive(), KeyOfText()]),
                noJoinedRows ? NoRight : Right
            )
        );
    }

    // The conditions are taken in order: the conversion before the guard is
    // evaluated for row 2 and fails.
    [Theory]
    [InlineData(JoinKind.Inner)]
    [InlineData(JoinKind.Left)]
    public void JoinKeyBeforeTheConditionThatExcludesARowFailsOnIt(JoinKind kind)
    {
        _ = Assert.Throws<FormatException>(() =>
            Pairs(kind, new AndRow([KeyOfText(), NIsFive()]), Right)
        );
    }

    // An inner join over no joined row has no pair to evaluate on for, so nothing fails.
    [Fact]
    public void JoinKeyAfterAFalseConditionOfAnInnerJoinOverNoJoinedRowsGivesNoRow()
    {
        Assert.Empty(
            Pairs(JoinKind.Inner, new AndRow([NIsFive(), KeyOfText()]), NoRight)
        );
    }

    // where: year(a.dt, zone) > 2000 after an inner join on id. Row 2 matches
    // no joined row, so its year, beyond 9999 in Tokyo, is never computed.
    [Fact]
    public void WhereReadingALiteralZoneIsNotEvaluatedForARowTheJoinDrops()
    {
        Assert.Equal(
            ["1"],
            JoinedIds(JoinKind.Inner, LaterThan2000(new LiteralString(Tokyo)))
        );
    }

    [Fact]
    public void WhereReadingAZoneParameterIsNotEvaluatedForARowTheJoinDrops()
    {
        Assert.Equal(
            ["1"],
            JoinedIds(
                JoinKind.Inner,
                LaterThan2000(new ParamString("zone")),
                new Dictionary<string, IParameter>
                {
                    ["zone"] = new StringParameter(new String(Tokyo)),
                }
            )
        );
    }

    // A zone read from the row is computed for the row, so the condition
    // stays after the joins.
    [Fact]
    public void WhereReadingTheZoneOfTheRowIsNotEvaluatedForARowTheJoinDrops()
    {
        Assert.Equal(
            ["1"],
            JoinedIds(JoinKind.Inner, LaterThan2000(new FieldString(A, "zone")))
        );
    }

    // A condition that may fail, with no zone: it stays after the joins.
    [Fact]
    public void WhereConvertingTextIsNotEvaluatedForARowTheJoinDrops()
    {
        Assert.Equal(
            ["1"],
            JoinedIds(
                JoinKind.Inner,
                new GreaterThanDecimalRow(
                    new AsIntegerIntegerRow(new FieldString(A, "s")),
                    new LiteralInteger(0)
                )
            )
        );
    }

    // A left join keeps row 2, so where reads its year in Tokyo and fails.
    [Fact]
    public void WhereReadingALiteralZoneFailsOnARowTheJoinKeeps()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            JoinedIds(JoinKind.Left, LaterThan2000(new LiteralString(Tokyo)))
        );
    }

    // select: if(equal(a.id, 99), <window over big * id>, 0). No row has the
    // id 99, so the window function and its keys are never evaluated.
    [Theory]
    [InlineData("row number partitioned by the product")]
    [InlineData("row number ordered by the product")]
    [InlineData("count partitioned by the product")]
    public void WindowKeysInAnUntakenBranchAreNotEvaluated(string window)
    {
        Assert.Equal(["0", "0"], Selected(Windowed(window, 99)));
    }

    // The branch taken evaluates the keys, and big * 2 overflows.
    [Theory]
    [InlineData("row number partitioned by the product")]
    [InlineData("row number ordered by the product")]
    [InlineData("count partitioned by the product")]
    public void WindowKeysInTheBranchTakenAreEvaluated(string window)
    {
        _ = Assert.Throws<OverflowException>(() => Selected(Windowed(window, null)));
    }

    // A comparison evaluates both its operands: dateAddMonths(9999-12-31, id)
    // is beyond the last date for every row, whatever the other operand is,
    // even null.
    [Theory]
    [InlineData("greaterThan", false)]
    [InlineData("greaterThan", true)]
    [InlineData("greaterThanOrEqual", false)]
    [InlineData("greaterThanOrEqual", true)]
    [InlineData("lessThan", false)]
    [InlineData("lessThan", true)]
    [InlineData("lessThanOrEqual", false)]
    [InlineData("lessThanOrEqual", true)]
    public void OrderingWithANullLiteralEvaluatesTheOtherOperand(
        string comparison,
        bool nullOnTheLeft
    )
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Selected(Compared(comparison, nullOnTheLeft, new LiteralDateNullable()))
        );
    }

    [Theory]
    [InlineData("equal", false)]
    [InlineData("equal", true)]
    [InlineData("notEqual", false)]
    [InlineData("notEqual", true)]
    public void EqualityWithANullLiteralEvaluatesTheOtherOperand(
        string comparison,
        bool nullOnTheLeft
    )
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Selected(Compared(comparison, nullOnTheLeft, new LiteralDateNullable()))
        );
    }

    // dateAddMonths(9999-12-31, 1) of literals cannot be folded, as it fails;
    // it is not null, and a value that cannot be null is never equal to null,
    // but the comparison still evaluates it.
    [Theory]
    [InlineData("greaterThan", false)]
    [InlineData("greaterThan", true)]
    [InlineData("lessThanOrEqual", false)]
    [InlineData("lessThanOrEqual", true)]
    [InlineData("equal", false)]
    [InlineData("equal", true)]
    [InlineData("notEqual", false)]
    [InlineData("notEqual", true)]
    public void ComparisonWithANullLiteralEvaluatesAFailingComputationOfLiterals(
        string comparison,
        bool nullOnTheLeft
    )
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Selected(
                Compared(
                    comparison,
                    nullOnTheLeft,
                    new LiteralDateNullable(),
                    new LiteralInteger(1)
                )
            )
        );
    }

    // Strings and booleans the same: asString(dateAddMonths(9999-12-31, id))
    // and equal(dateAddMonths(9999-12-31, id), d) fail in every row.
    [Theory]
    [InlineData("greaterThan", "string", false)]
    [InlineData("greaterThan", "string", true)]
    [InlineData("lessThanOrEqual", "string", false)]
    [InlineData("lessThanOrEqual", "string", true)]
    [InlineData("greaterThan", "boolean", false)]
    [InlineData("greaterThan", "boolean", true)]
    [InlineData("lessThanOrEqual", "boolean", false)]
    [InlineData("lessThanOrEqual", "boolean", true)]
    public void OrderingOfStringsOrBooleansWithANullLiteralEvaluatesTheOtherOperand(
        string comparison,
        string type,
        bool nullOnTheLeft
    )
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Selected(OrderedWithNull(comparison, type, nullOnTheLeft))
        );
    }

    // A comparison of a field with a null literal reads nothing that fails,
    // and is false.
    [Theory]
    [InlineData("greaterThan")]
    [InlineData("lessThanOrEqual")]
    public void OrderingOfAFieldWithANullLiteralIsFalse(string comparison)
    {
        Assert.Equal(
            ["False", "False"],
            Selected(Ordered(comparison, new FieldInteger(A, "n")))
        );
    }

    [Theory]
    [InlineData("greaterThan")]
    [InlineData("greaterThanOrEqual")]
    [InlineData("lessThan")]
    [InlineData("lessThanOrEqual")]
    [InlineData("equal")]
    public void ComparisonWithAFieldEvaluatesTheOtherOperand(string comparison)
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Selected(Compared(comparison, false, new FieldDate(A, "d")))
        );
    }

    private static string Max()
    {
        return long.MaxValue.ToString(CultureInfo.InvariantCulture);
    }

    private static BooleanRow NIsFive()
    {
        return new EqualDecimalRow(new FieldInteger("a", "n"), new LiteralInteger(5));
    }

    private static BooleanRow KeyOfText()
    {
        return new EqualDecimalRow(
            new AsIntegerIntegerRow(new FieldString("a", "s")),
            new FieldInteger("b", "id")
        );
    }

    private static BooleanRow LaterThan2000(StringRow zone)
    {
        return new GreaterThanDecimalRow(
            new YearDatetimeIntegerRow(new FieldDatetime(A, "dt"), zone),
            new LiteralInteger(2000)
        );
    }

    // The window over big * id: row 1 gives big, row 2 overflows. The if
    // takes it for the rows whose id is the given one, every row when null.
    private static ExprProjection Windowed(string window, long? id)
    {
        MultiplyIntegerRow product = new(
            [new FieldInteger(A, "big"), new FieldInteger(A, "id")]
        );
        IntegerProjection function = window switch
        {
            "row number partitioned by the product" => new RowNumberProjection(
                new OrderedWindow(
                    [new OrderItemRow(new FieldInteger(A, "id"))],
                    [product]
                )
            ),
            "row number ordered by the product" => new RowNumberProjection(
                new OrderedWindow([new OrderItemRow(product)])
            ),
            _ => new CountProjection(over: new WindowWithoutFrameWithoutRange([product])),
        };
        FieldInteger rowId = new(A, "id");
        BooleanProjection taken = id is long value
            ? new EqualDecimalProjection(rowId, new LiteralInteger(value))
            : new GreaterThanDecimalProjection(rowId, new LiteralInteger(0));

        return new IfIntegerProjection(function, new LiteralInteger(0), taken);
    }

    // comparison(dateAddMonths(9999-12-31, months), other), or with other on
    // the left; the months are the id of the row unless given.
    private static ExprProjection Compared(
        string comparison,
        bool otherOnTheLeft,
        DateNullableProjection other,
        IntegerProjection? months = null
    )
    {
        DateNullableProjection beyond = new DateAddMonthsDateProjection(
            new LiteralDate(new DateOnly(9999, 12, 31)),
            months ?? new FieldInteger(A, "id")
        );
        DateNullableProjection left = otherOnTheLeft ? other : beyond;
        DateNullableProjection right = otherOnTheLeft ? beyond : other;

        return comparison switch
        {
            "greaterThan" => new GreaterThanDateProjection(left, right),
            "greaterThanOrEqual" => new GreaterThanOrEqualDateProjection(left, right),
            "lessThan" => new LessThanDateProjection(left, right),
            "lessThanOrEqual" => new LessThanOrEqualDateProjection(left, right),
            "equal" => new EqualDateProjection(left, right),
            _ => new NotEqualDateProjection(left, right),
        };
    }

    // comparison(other, null) of strings or booleans, or with null on the
    // left, other failing in every row.
    private static ExprProjection OrderedWithNull(
        string comparison,
        string type,
        bool nullOnTheLeft
    )
    {
        DateAddMonthsDateProjection beyond = new(
            new LiteralDate(new DateOnly(9999, 12, 31)),
            new FieldInteger(A, "id")
        );

        if (type == "string")
        {
            StringNullableProjection text = new AsStringDateStringProjection(beyond);
            StringNullableProjection none = new LiteralStringNullable();
            StringNullableProjection left = nullOnTheLeft ? none : text;
            StringNullableProjection right = nullOnTheLeft ? text : none;

            return comparison == "greaterThan"
                ? new GreaterThanStringProjection(left, right)
                : new LessThanOrEqualStringProjection(left, right);
        }

        BooleanNullableProjection flag = new EqualDateProjection(
            beyond,
            new FieldDate(A, "d")
        );
        BooleanNullableProjection nothing = new LiteralBooleanNullable();
        BooleanNullableProjection first = nullOnTheLeft ? nothing : flag;
        BooleanNullableProjection second = nullOnTheLeft ? flag : nothing;

        return comparison == "greaterThan"
            ? new GreaterThanBooleanProjection(first, second)
            : new LessThanOrEqualBooleanProjection(first, second);
    }

    // comparison(field, null) of integers.
    private static ExprProjection Ordered(string comparison, FieldInteger field)
    {
        LiteralIntegerNullable none = new();

        return comparison == "greaterThan"
            ? new GreaterThanDecimalProjection(field, none)
            : new LessThanOrEqualDecimalProjection(field, none);
    }

    // "a|b" for every pair of the join, in order.
    private static IReadOnlyList<string> Pairs(
        JoinKind kind,
        BooleanRow on,
        IStoredSchemaDataSet right
    )
    {
        PureQLProjection projection = new(
            [Left, right],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(A, "a"),
                joins: [new JoinEntity(kind, B, on, "b")],
                select:
                [
                    new SelectItemProjection("a", new FieldInteger("a", "id")),
                    new SelectItemProjection("b", new FieldIntegerNullable("b", "id")),
                ]
            )
        );
        IReadOnlyList<string> a = ResultColumn.Texts(projection, "a");
        IReadOnlyList<string> b = ResultColumn.Texts(projection, "b");

        return
        [
            .. a.Zip(b, (l, r) => $"{l}|{r}").Order(StringComparer.Ordinal),
        ];
    }

    // The ids of the left table joined to the right one on id, under where.
    private static IReadOnlyList<string> JoinedIds(
        JoinKind kind,
        BooleanRow where,
        IReadOnlyDictionary<string, IParameter>? parameters = null
    )
    {
        MainPlainQueryWithoutPagination query = new(
            from: new FromEntity(A),
            joins:
            [
                new JoinEntity(
                    kind,
                    B,
                    new EqualDecimalRow(
                        new FieldInteger(A, "id"),
                        new FieldInteger(B, "id")
                    )
                ),
            ],
            where: where,
            select: [new SelectItemProjection("id", new FieldInteger(A, "id"))]
        );
        PureQLProjection projection = parameters is null
            ? new PureQLProjection([Left, Right], query)
            : new PureQLProjection([Left, Right], query, parameters);

        return [.. ResultColumn.Texts(projection, "id").Order(StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string> Selected(ExprProjection expression)
    {
        return ResultColumn.Texts(
            new PureQLProjection(
                [Left],
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(A),
                    select: [new SelectItemProjection("v", expression)],
                    orderBy:
                    [
                        new OrderItemProjectionExpression(new FieldInteger(A, "id")),
                    ]
                )
            ),
            "v"
        );
    }
}
