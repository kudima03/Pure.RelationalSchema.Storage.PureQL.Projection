using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.JoinQueries;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "A source names exactly one of entity or subquery": a stored table is
// joined with a subquery (a plain query, inline rows, a recursive query) in
// either position, under every join kind. Each source returns the rows the
// test writes out, and the rows of the join are those of JoinOracle over
// them. A column of a source on the optional side of an outer join is
// nullable there, the nullability of its own column otherwise.
public sealed class JoinSourceTests
{
    private static readonly JoinKind[] Kinds =
    [
        JoinKind.Inner,
        JoinKind.Left,
        JoinKind.Right,
        JoinKind.Full,
    ];

    private static readonly string[] Sources = ["plain", "inline", "recursive"];

    private static readonly string?[][] Stored =
    [
        ["1", "1"],
        ["2", "2"],
        ["3", null],
        ["4", "2"],
        ["5", "9"],
        ["6", "4"],
    ];

    // The stored table behind the plain subquery: the rows after id 10.
    private static readonly string?[][] Other =
    [
        ["10", "2"],
        ["20", null],
        ["30", "1"],
        ["40", "7"],
        ["50", "2"],
        ["60", "4"],
    ];

    public static TheoryData<string, bool, JoinKind> Cases
    {
        get
        {
            TheoryData<string, bool, JoinKind> data = [];

            foreach (string source in Sources)
            {
                foreach (bool first in new[] { false, true })
                {
                    foreach (JoinKind kind in Kinds)
                    {
                        data.Add(source, first, kind);
                    }
                }
            }

            return data;
        }
    }

    // A subquery is a source like a table: joined or read by `from`, with
    // null keys pairing with null keys and every kind keeping what it keeps.
    [Theory]
    [MemberData(nameof(Cases))]
    public void SubquerySourceJoinsWithAStoredTableAsATableWould(
        string source,
        bool subqueryFirst,
        JoinKind kind
    )
    {
        (string?[][] rows, bool keyNullable, bool valueNullable) = Content(source);
        bool optional = subqueryFirst
            ? kind is JoinKind.Right or JoinKind.Full
            : kind is JoinKind.Left or JoinKind.Full;
        FieldIntegerNullable storedKey = Integer("t", "k");
        DecimalNullableRow key = Key("src", "k", keyNullable);
        ExprProjection value = Value("src", "v", valueNullable || optional);

        PureQLProjection projection = Query(
            [Table("t", Stored), Table("o", Other)],
            subqueryFirst ? new FromSubquery("src") : new FromEntity("s.t", "t"),
            [
                subqueryFirst
                    ? Join(kind, "t", "t", Equal(key, storedKey))
                    : new JoinSubquery(kind, "src", Equal(storedKey, key))
            ],
            [Item("id", Integer("t", "id")), Item("v", value)],
            subqueries: Subqueries(source)
        );

        JoinOracle expected = subqueryFirst
            ? JoinOracle
                .From(rows)
                .Join(kind, Stored, row => JoinOracle.Text(row, 0, 0) == JoinOracle.Text(row, 1, 1))
            : JoinOracle
                .From(Stored)
                .Join(kind, rows, row => JoinOracle.Text(row, 0, 1) == JoinOracle.Text(row, 1, 0));

        int stored = subqueryFirst ? 1 : 0;
        int sub = subqueryFirst ? 0 : 1;

        Assert.Equal(expected.Texts((stored, 0), (sub, 1)), Rows(projection, "id", "v"));
    }

    private static (string?[][] Rows, bool KeyNullable, bool ValueNullable) Content(
        string source
    )
    {
        return source switch
        {
            "plain" => ([.. Other.Where(row => int.Parse(row[0]!) > 10).Select(row => new[] { row[1], row[0] })], true, true),
            "inline" =>
            (
                [["1", "101"], ["2", "102"], ["2", "103"], [null, "104"], ["7", "105"]],
                true,
                false
            ),
            _ => ([["1", "10"], ["2", "20"], ["3", "30"], ["4", "40"]], false, false),
        };
    }

    private static IEnumerable<Subquery> Subqueries(string source)
    {
        return source switch
        {
            "plain" =>
            [
                new SubqueryQuery(
                    "src",
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromEntity("s.o", "o"),
                        where: new GreaterThanDecimalRow(
                            Integer("o", "id"),
                            new LiteralInteger(10)
                        ),
                        select: [Item("k", Integer("o", "k")), Item("v", Integer("o", "id"))]
                    )
                ),
            ],
            "inline" =>
            [
                new SubqueryRows(
                    "src",
                    [
                        Cells(new LiteralInteger(1), 101),
                        Cells(new LiteralInteger(2), 102),
                        Cells(new LiteralInteger(2), 103),
                        Cells(new LiteralIntegerNullable(), 104),
                        Cells(new LiteralInteger(7), 105),
                    ]
                ),
            ],
            _ =>
            [
                new SubqueryRows("one", [Cells(new LiteralInteger(1), 10)]),
                new SubqueryRecursive(
                    "src",
                    new Recursion(
                        seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("one"),
                            select:
                            [
                                Item("k", new FieldInteger("one", "k")),
                                Item("v", new FieldInteger("one", "v")),
                            ]
                        ),
                        next: new PlainNextQuery(
                            from: new FromSubquery("src"),
                            where: new LessThanDecimalRow(
                                new FieldInteger("src", "k"),
                                new LiteralInteger(4)
                            ),
                            select:
                            [
                                new SelectItemRow(
                                    "k",
                                    new AddIntegerRow([
                                        new FieldInteger("src", "k"),
                                        new LiteralInteger(1),
                                    ])
                                ),
                                new SelectItemRow(
                                    "v",
                                    new AddIntegerRow([
                                        new FieldInteger("src", "v"),
                                        new LiteralInteger(10),
                                    ])
                                ),
                            ]
                        ),
                        maxDepth: 10L
                    )
                ),
            ],
        };
    }

    private static RowItem[] Cells(global::PureQL.CSharp.Model.Cell key, long value)
    {
        return [new RowItem("k", key), new RowItem("v", new LiteralInteger(value))];
    }

    private static DecimalNullableRow Key(string source, string name, bool nullable)
    {
        return nullable ? new FieldIntegerNullable(source, name) : new FieldInteger(source, name);
    }

    private static ExprProjection Value(string source, string name, bool nullable)
    {
        return nullable ? new FieldIntegerNullable(source, name) : new FieldInteger(source, name);
    }

    private static IStoredSchemaDataSet Table(string name, string?[][] rows)
    {
        return Tbl(name, rows, ("id", new LongColumnType()), ("k", new LongColumnType()));
    }
}
