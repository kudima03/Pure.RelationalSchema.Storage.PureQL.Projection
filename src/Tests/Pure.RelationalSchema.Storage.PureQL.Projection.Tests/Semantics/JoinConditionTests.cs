using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.JoinQueries;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// The shapes an `on` condition may take, under every join kind: a key
// equality with residual conditions on either side or both, `or`-ed
// conditions, keys that are expressions, and conditions no key can serve.
// Whatever shape it has, `on` means what Evaluation says: the pairs for
// which it is true. The expected rows are those of the nested loops of
// JoinOracle, applying the null rules of the specification by hand.
public sealed class JoinConditionTests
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
        "key and residual on the left",
        "key and residual on the right",
        "key and residual on both sides",
        "key and not-equal residual",
        "two keys",
        "or of two keys",
        "or of a key and a condition on the left",
        "or of a key and a condition on the right",
        "condition on the left only",
        "condition on the right only",
        "key between expressions of one side",
        "arithmetic keys",
        "upper-cased string key",
        "concatenated string key",
        "length key",
        "integer rendered as a string key",
        "string read as an integer key",
        "coalesced keys",
        "not of a key",
        "range between the sides",
        "both sides in one operand",
        "key repeated",
    ];

    private static readonly string?[][] Left =
    [
        ["1", "1", "a"],
        ["2", "2", "b"],
        ["3", null, "c"],
        ["4", "2", null],
        ["5", "9", "A"],
        ["6", null, null],
    ];

    private static readonly string?[][] Right =
    [
        ["10", "2", "B"],
        ["20", null, "c"],
        ["30", "1", "a"],
        ["40", "7", null],
        ["50", "2", "b"],
        ["60", null, null],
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

    [Theory]
    [MemberData(nameof(Cases))]
    public void OnMeansThePairsItIsTrueFor(JoinKind kind, string name)
    {
        (BooleanRow condition, Func<string?[]?[], bool> holds) = Condition(name);

        PureQLProjection projection = Query(
            [Stored("l", With(Left)), Stored("r", With(Right))],
            new FromEntity("s.l", "l"),
            [Join(kind, "r", "r", condition)],
            [Item("l", Integer("l", "id")), Item("r", Integer("r", "id"))]
        );

        JoinOracle expected = JoinOracle.From(With(Left)).Join(kind, With(Right), holds);

        Assert.Equal(expected.Texts((0, 0), (1, 0)), Rows(projection, "l", "r"));
    }

    private static (BooleanRow, Func<string?[]?[], bool>) Condition(string name)
    {
        FieldIntegerNullable lk = Integer("l", "k");
        FieldIntegerNullable rk = Integer("r", "k");
        FieldIntegerNullable lid = Integer("l", "id");
        FieldIntegerNullable rid = Integer("r", "id");
        FieldStringNullable ls = Text("l", "s");
        FieldStringNullable rs = Text("r", "s");

        return name switch
        {
            "key and residual on the left" => (
                And(Equal(lk, rk), new GreaterThanDecimalRow(lid, new LiteralInteger(2))),
                row => LK(row) == RK(row) && LId(row) > 2
            ),
            "key and residual on the right" => (
                And(Equal(lk, rk), new LessThanDecimalRow(rid, new LiteralInteger(45))),
                row => LK(row) == RK(row) && RId(row) < 45
            ),
            "key and residual on both sides" => (
                And(Equal(lk, rk), new LessThanDecimalRow(lid, rid)),
                row => LK(row) == RK(row) && LId(row) < RId(row)
            ),
            "key and not-equal residual" => (
                And(Equal(lk, rk), new NotEqualStringRow(ls, rs)),
                row => LK(row) == RK(row) && LS(row) != RS(row)
            ),
            "two keys" => (
                And(Equal(lk, rk), new EqualStringRow(ls, rs)),
                row => LK(row) == RK(row) && LS(row) == RS(row)
            ),
            "or of two keys" => (
                Or(Equal(lk, rk), new EqualStringRow(ls, rs)),
                row => LK(row) == RK(row) || LS(row) == RS(row)
            ),
            "or of a key and a condition on the left" => (
                Or(Equal(lk, rk), Equal(lid, new LiteralInteger(1))),
                row => LK(row) == RK(row) || LId(row) == 1
            ),
            "or of a key and a condition on the right" => (
                Or(Equal(lk, rk), Equal(rid, new LiteralInteger(60))),
                row => LK(row) == RK(row) || RId(row) == 60
            ),
            "condition on the left only" => (
                Equal(lid, new LiteralInteger(2)),
                row => LId(row) == 2
            ),
            "condition on the right only" => (
                new GreaterThanDecimalRow(rid, new LiteralInteger(30)),
                row => RId(row) > 30
            ),
            "key between expressions of one side" => (
                Equal(lk, lid),
                row => LK(row) == LId(row)
            ),
            "arithmetic keys" => (
                Equal(
                    new AddIntegerNullableRow([lk, new LiteralInteger(5)]),
                    new MultiplyIntegerNullableRow([rk, new LiteralInteger(2)])
                ),
                row => LK(row) + 5 == RK(row) * 2
            ),
            "upper-cased string key" => (
                new EqualStringRow(new UpperStringNullableRow(ls), rs),
                row => LS(row)?.ToUpperInvariant() == RS(row)
            ),
            "concatenated string key" => (
                new EqualStringRow(
                    new ConcatStringNullableRow([ls, new LiteralString("!")]),
                    new ConcatStringNullableRow([rs, new LiteralString("!")])
                ),
                row => LS(row) is null ? RS(row) is null : LS(row) == RS(row)
            ),
            "length key" => (
                Equal(new LengthIntegerNullableRow(ls), rk),
                row => LS(row)?.Length == RK(row)
            ),
            "integer rendered as a string key" => (
                new EqualStringRow(new AsStringDecimalStringNullableRow(lk), rs),
                row => LK(row)?.ToString() == RS(row)
            ),
            "string read as an integer key" => (
                Equal(lk, new AsIntegerIntegerNullableRow(new FieldStringNullable("r", "n"))),
                row => LK(row) == RN(row)
            ),
            "coalesced keys" => (
                Equal(
                    new CoalesceIntegerRow([lk, new LiteralInteger(0)]),
                    new CoalesceIntegerRow([rk, new LiteralInteger(0)])
                ),
                row => (LK(row) ?? 0) == (RK(row) ?? 0)
            ),
            "not of a key" => (
                new NotRow(Equal(lk, rk)),
                row => LK(row) != RK(row)
            ),
            "range between the sides" => (
                And(
                    new LessThanDecimalRow(lk, rk),
                    new LessThanDecimalRow(
                        rk,
                        new AddIntegerNullableRow([lk, new LiteralInteger(3)])
                    )
                ),
                row => LK(row) < RK(row) && RK(row) < LK(row) + 3
            ),
            "both sides in one operand" => (
                Equal(
                    new AddIntegerNullableRow([lk, rid]),
                    new LiteralInteger(12)
                ),
                row => LK(row) + RId(row) == 12
            ),
            "key repeated" => (
                And(Equal(lk, rk), Equal(rk, lk)),
                row => LK(row) == RK(row)
            ),
            _ => throw new ArgumentException(name),
        };
    }

    private static decimal? LId(string?[]?[] row)
    {
        return JoinOracle.Number(row, 0, 0);
    }

    private static decimal? LK(string?[]?[] row)
    {
        return JoinOracle.Number(row, 0, 1);
    }

    private static string? LS(string?[]?[] row)
    {
        return JoinOracle.Text(row, 0, 2);
    }

    private static decimal? RId(string?[]?[] row)
    {
        return JoinOracle.Number(row, 1, 0);
    }

    private static decimal? RK(string?[]?[] row)
    {
        return JoinOracle.Number(row, 1, 1);
    }

    private static string? RS(string?[]?[] row)
    {
        return JoinOracle.Text(row, 1, 2);
    }

    private static decimal? RN(string?[]?[] row)
    {
        return JoinOracle.Number(row, 1, 3);
    }

    // The fourth cell, "n", repeats k as text, so that it can be read back.
    private static string?[][] With(string?[][] rows)
    {
        return [.. rows.Select(row => new string?[] { row[0], row[1], row[2], row[1] })];
    }

    private static IStoredSchemaDataSet Stored(string name, string?[][] rows)
    {
        return Tbl(
            name,
            rows,
            ("id", new LongColumnType()),
            ("k", new LongColumnType()),
            ("s", new StringColumnType()),
            ("n", new StringColumnType())
        );
    }
}
