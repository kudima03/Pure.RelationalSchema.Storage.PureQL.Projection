using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.JoinQueries;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "where keeps the rows whose condition is true", evaluated per row after
// the joins: a source an outer join left without a row reads as null in it,
// so a condition on the optional side must see those nulls and not be moved
// below the join, and a condition that spans sources is a filter of the
// joined rows, whatever its shape. The expected rows are those of JoinOracle
// whose condition is true, the null rules applied by hand.
public sealed class WhereTests
{
    private static readonly JoinKind[] Kinds =
    [
        JoinKind.Inner,
        JoinKind.Left,
        JoinKind.Right,
        JoinKind.Full,
    ];

    private static readonly string[] Names =
    [
        "right row missing",
        "right row present",
        "left row missing",
        "coalesced optional field is zero",
        "optional field compared with a constant",
        "left field compared with a constant",
        "sources compared",
        "or across sources",
        "and across sources",
        "keys equal",
        "keys equal or both null guard",
        "keys ordered or equal",
        "not of a condition on the optional side",
        "one side missing",
        "sum over a missing side is null",
        "optional field equal to true",
        "literal true",
        "literal false",
        "or with a literal",
    ];

    private static readonly string?[][] Left =
    [
        ["1", "1", "True"],
        ["2", "2", "False"],
        ["3", null, "True"],
        ["4", "2", "True"],
        ["5", "9", "False"],
        ["6", null, "False"],
    ];

    private static readonly string?[][] Right =
    [
        ["10", "2", "True"],
        ["20", null, "False"],
        ["30", "1", "True"],
        ["40", "7", "False"],
        ["50", "2", "True"],
        ["60", "0", "False"],
    ];

    public static TheoryData<JoinKind, string> Cases
    {
        get
        {
            TheoryData<JoinKind, string> data = [];

            foreach (JoinKind kind in Kinds)
            {
                foreach (string name in Names)
                {
                    data.Add(kind, name);
                }
            }

            return data;
        }
    }

    public static TheoryData<JoinKind> JoinKinds
    {
        get
        {
            TheoryData<JoinKind> data = [];

            foreach (JoinKind kind in Kinds)
            {
                data.Add(kind);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhereKeepsTheJoinedRowsItIsTrueFor(JoinKind kind, string name)
    {
        (BooleanRow condition, Func<string?[]?[], bool> holds) = Condition(name);

        PureQLProjection projection = Query(
            [Stored("l", Left), Stored("r", Right)],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", Equal(Integer("l", "k"), Integer("r", "k")))],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))],
            condition
        );

        JoinOracle expected = JoinOracle
            .From(Left)
            .Join(
                kind,
                Right,
                row => JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 1)
            )
            .Where(holds);

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    // A boolean field is a condition on its own: the non-null field of the
    // left source, where the left source is not optional.
    [Theory]
    [InlineData(JoinKind.Inner)]
    [InlineData(JoinKind.Left)]
    public void BooleanFieldIsAConditionOnItsOwn(JoinKind kind)
    {
        PureQLProjection projection = Query(
            [Stored("l", Left), Stored("r", Right)],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", Equal(Integer("l", "k"), Integer("r", "k")))],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))],
            new FieldBoolean("l", "flag")
        );

        JoinOracle expected = JoinOracle
            .From(Left)
            .Join(
                kind,
                Right,
                row => JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 1)
            )
            .Where(row => JoinOracle.Text(row, 0, 2) == "True");

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    // "on with the literal true is a cross join", and a where that equates
    // two sources of it is the join on that key: null keys pair, and under an
    // outer kind every row matches in the cross join, so none is kept alone.
    [Theory]
    [MemberData(nameof(JoinKinds))]
    public void WhereEquatingTheKeysOfACrossJoinIsTheJoinOnThem(JoinKind kind)
    {
        PureQLProjection projection = Query(
            [Stored("l", Left), Stored("r", Right)],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", new LiteralBoolean(true))],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))],
            Equal(Integer("l", "k"), Integer("r", "k"))
        );

        JoinOracle expected = JoinOracle
            .From(Left)
            .Join(kind, Right, _ => true)
            .Where(row => JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 1));

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    // A where on the optional source of a left join that is followed by
    // another left join on it: the first join's unmatched rows reach the
    // second with null keys, which pair with the null keys of the third
    // table, and the where then looks at all three sources.
    [Theory]
    [InlineData("no third row", JoinKind.Left)]
    [InlineData("second present", JoinKind.Left)]
    [InlineData("no third row", JoinKind.Inner)]
    [InlineData("second present", JoinKind.Full)]
    public void WhereOverAChainSeesTheNullsOfEveryOptionalSource(
        string name,
        JoinKind second
    )
    {
        string?[][] third =
        [
            ["100", "1", "True"],
            ["200", null, "False"],
            ["300", "7", "True"],
        ];
        BooleanRow condition = name == "no third row"
            ? IsNull(Integer("q", "id"))
            : And(NotNull(Integer("r", "id")), NotNull(Integer("q", "id")));

        PureQLProjection projection = Query(
            [Stored("l", Left), Stored("r", Right), Stored("q", third)],
            new FromEntity("s.l", "l"),
            [
                Join(JoinKind.Left, "r", "r", Equal(Integer("l", "k"), Integer("r", "k"))),
                Join(second, "q", "q", Equal(Integer("r", "k"), Integer("q", "k"))),
            ],
            [
                Item("l", Integer("l", "id")),
                Item("r", Integer("r", "id")),
                Item("q", Integer("q", "id")),
            ],
            condition
        );

        JoinOracle expected = JoinOracle
            .From(Left)
            .Join(
                JoinKind.Left,
                Right,
                row => JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 1)
            )
            .Join(
                second,
                third,
                row => JoinOracle.Text(row, 1, 1) == JoinOracle.Text(row, 2, 1)
            )
            .Where(row =>
                name == "no third row"
                    ? JoinOracle.Text(row, 2, 0) is null
                    : JoinOracle.Text(row, 1, 0) is not null
                        && JoinOracle.Text(row, 2, 0) is not null
            );

        Assert.Equal(
            expected.Texts((0, 0), (1, 0), (2, 0)),
            Rows(projection, "l", "r", "q")
        );
    }

    private static (BooleanRow, Func<string?[]?[], bool>) Condition(string name)
    {
        FieldIntegerNullable lk = Integer("l", "k");
        FieldIntegerNullable rk = Integer("r", "k");
        FieldIntegerNullable lid = Integer("l", "id");
        FieldIntegerNullable rid = Integer("r", "id");

        return name switch
        {
            "right row missing" => (IsNull(rid), row => row[1] is null),
            "right row present" => (NotNull(rid), row => row[1] is not null),
            "left row missing" => (IsNull(lid), row => row[0] is null),
            "coalesced optional field is zero" => (
                Equal(new CoalesceIntegerRow([rk, new LiteralInteger(0)]), new LiteralInteger(0)),
                row => (RK(row) ?? 0) == 0
            ),
            "optional field compared with a constant" => (
                new GreaterThanDecimalRow(rid, new LiteralInteger(20)),
                row => RId(row) > 20
            ),
            "left field compared with a constant" => (
                new LessThanDecimalRow(lid, new LiteralInteger(4)),
                row => LId(row) < 4
            ),
            "sources compared" => (
                new LessThanDecimalRow(lid, rid),
                row => LId(row) < RId(row)
            ),
            "or across sources" => (
                Or(
                    Equal(lid, new LiteralInteger(1)),
                    Equal(rid, new LiteralInteger(40))
                ),
                row => LId(row) == 1 || RId(row) == 40
            ),
            "and across sources" => (
                And(
                    new GreaterThanDecimalRow(lid, new LiteralInteger(1)),
                    new LessThanDecimalRow(rid, new LiteralInteger(45))
                ),
                row => LId(row) > 1 && RId(row) < 45
            ),
            "keys equal" => (Equal(lk, rk), row => LK(row) == RK(row)),
            "keys equal or both null guard" => (
                And(NotNull(lk), Equal(lk, rk)),
                row => LK(row) is not null && LK(row) == RK(row)
            ),
            "keys ordered or equal" => (
                new GreaterThanOrEqualDecimalRow(lk, rk),
                row => LK(row) >= RK(row) || (LK(row) is null && RK(row) is null)
            ),
            "not of a condition on the optional side" => (
                new NotRow(new GreaterThanDecimalRow(rid, new LiteralInteger(20))),
                row => !(RId(row) > 20)
            ),
            "one side missing" => (
                Or(IsNull(lid), IsNull(rid)),
                row => row[0] is null || row[1] is null
            ),
            "sum over a missing side is null" => (
                IsNull(Add(lid, rid)),
                row => row[0] is null || row[1] is null
            ),
            "optional field equal to true" => (
                new EqualBooleanRow(
                    new FieldBooleanNullable("r", "flag"),
                    new LiteralBoolean(true)
                ),
                row => JoinOracle.Text(row, 1, 2) == "True"
            ),
            "literal true" => (new LiteralBoolean(true), _ => true),
            "literal false" => (new LiteralBoolean(false), _ => false),
            "or with a literal" => (
                Or(new LiteralBoolean(false), IsNull(rid)),
                row => row[1] is null
            ),
            _ => throw new ArgumentException(name),
        };
    }

    private static DecimalNullableRow Add(
        DecimalNullableRow left,
        DecimalNullableRow right
    )
    {
        return new AddDecimalNullableRow([left, right]);
    }

    private static decimal? LId(string?[]?[] row)
    {
        return JoinOracle.Number(row, 0, 0);
    }

    private static decimal? LK(string?[]?[] row)
    {
        return JoinOracle.Number(row, 0, 1);
    }

    private static decimal? RId(string?[]?[] row)
    {
        return JoinOracle.Number(row, 1, 0);
    }

    private static decimal? RK(string?[]?[] row)
    {
        return JoinOracle.Number(row, 1, 1);
    }

    private static IStoredSchemaDataSet Stored(string name, string?[][] rows)
    {
        return Tbl(
            name,
            rows,
            ("id", new LongColumnType()),
            ("k", new LongColumnType()),
            ("flag", new BoolColumnType())
        );
    }
}
