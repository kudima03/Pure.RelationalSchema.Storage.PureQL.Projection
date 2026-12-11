using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.RowExpressions;
using static Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data.JoinQueries;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// Chains of joins mixing the kinds: each join combines the rows so far,
// including the ones an earlier outer join left with nulls, with its source,
// and an `on` may read any source before its own. A source an outer join
// left without a row has null fields, and null equals null, so such a row
// pairs with a row whose key is null. The expected rows are those of the
// nested loops of JoinOracle, join after join.
public sealed class JoinChainTests
{
    private static readonly string?[][][] Tables =
    [
        [
            ["1", "1"],
            ["2", "2"],
            ["3", null],
            ["4", "2"],
            ["5", "8"],
        ],
        [
            ["10", "2"],
            ["20", null],
            ["30", "1"],
            ["40", "2"],
            ["50", "7"],
        ],
        [
            ["100", "1"],
            ["200", "7"],
            ["300", null],
            ["400", "5"],
            ["500", "1"],
        ],
        [
            ["1000", "7"],
            ["2000", null],
            ["3000", "5"],
            ["4000", "9"],
        ],
    ];

    public static TheoryData<string, string> Chains
    {
        get
        {
            TheoryData<string, string> data = [];
            string kinds = "ILRF";

            foreach (char first in kinds)
            {
                foreach (char second in kinds)
                {
                    data.Add($"{first}{second}", "00");
                    data.Add($"{first}{second}", "01");
                }
            }

            foreach ((string code, string refs) in new[]
            {
                ("LIR", "001"),
                ("LLL", "012"),
                ("RLF", "002"),
                ("FFF", "011"),
                ("RRR", "012"),
                ("LIL", "012"),
                ("IRL", "022"),
                ("FIF", "001"),
                ("LRI", "010"),
                ("ILR", "012"),
            })
            {
                data.Add(code, refs);
            }

            return data;
        }
    }

    // One join after the other, whatever the kinds and whichever earlier
    // source each `on` reads: three and four sources.
    [Theory]
    [MemberData(nameof(Chains))]
    public void ChainedJoinsFollowTheNestedLoopsOfEachJoinInTurn(
        string kinds,
        string references
    )
    {
        int count = kinds.Length + 1;
        List<Join> joins = [];
        JoinOracle expected = JoinOracle.From(Tables[0]);

        for (int i = 1; i < count; i++)
        {
            JoinKind kind = KindOf(kinds[i - 1]);
            int reference = references[i - 1] - '0';
            int source = i;

            joins.Add(
                Join(
                    kind,
                    $"t{i}",
                    $"t{i}",
                    Equal(Integer($"t{reference}", "k"), Integer($"t{i}", "k"))
                )
            );
            expected = expected.Join(
                kind,
                Tables[i],
                row =>
                    JoinOracle.Text(row, reference, 1) == JoinOracle.Text(row, source, 1)
            );
        }

        PureQLProjection projection = Query(
            [.. Enumerable.Range(0, count).Select(Stored)],
            new FromEntity("s.t0", "t0"),
            joins,
            [
                .. Enumerable
                    .Range(0, count)
                    .Select(i => Item($"id{i}", Integer($"t{i}", "id"))),
            ]
        );

        Assert.Equal(
            expected.Texts([.. Enumerable.Range(0, count).Select(i => (i, 0))]),
            Rows(projection, [.. Enumerable.Range(0, count).Select(i => $"id{i}")])
        );
    }

    // "Aliases allow joining the same source twice (self-join)": the table
    // is read three times under three names, each on the key of the one
    // before it and with the rows of the earlier join as they are.
    [Theory]
    [InlineData(JoinKind.Inner, JoinKind.Inner)]
    [InlineData(JoinKind.Left, JoinKind.Left)]
    [InlineData(JoinKind.Left, JoinKind.Right)]
    [InlineData(JoinKind.Right, JoinKind.Left)]
    [InlineData(JoinKind.Full, JoinKind.Full)]
    [InlineData(JoinKind.Inner, JoinKind.Full)]
    public void TableJoinedToItselfUnderThreeAliasesPairsItsRowsAsTheKeysSay(
        JoinKind first,
        JoinKind second
    )
    {
        BooleanRow Next(string from, string to)
        {
            return And(
                Equal(Integer(from, "k"), Integer(to, "k")),
                new GreaterThanDecimalRow(Integer(to, "id"), Integer(from, "id"))
            );
        }

        PureQLProjection projection = Query(
            [Stored(0)],
            new FromEntity("s.t0", "a"),
            [Join(first, "t0", "b", Next("a", "b")), Join(second, "t0", "c", Next("b", "c"))],
            [
                Item("a", Integer("a", "id")),
                Item("b", Integer("b", "id")),
                Item("c", Integer("c", "id")),
            ]
        );

        JoinOracle expected = JoinOracle
            .From(Tables[0])
            .Join(first, Tables[0], row => Holds(row, 0, 1))
            .Join(second, Tables[0], row => Holds(row, 1, 2));

        Assert.Equal(
            expected.Texts((0, 0), (1, 0), (2, 0)),
            Rows(projection, "a", "b", "c")
        );
    }

    // "These names are unique within the query": the same entity twice
    // without an alias, or an alias equal to another source's name, is an
    // error, since a field could not tell the two apart.
    [Theory]
    [InlineData("none", "t0")]
    [InlineData("alias of from", "t0")]
    [InlineData("alias of an earlier join", "t1")]
    public void SourcesWithTheSameNameAreRejected(string scenario, string second)
    {
        IEnumerable<Join> joins = scenario switch
        {
            "none" => [new JoinEntity(JoinKind.Inner, "s.t0", Same("s.t0"))],
            "alias of from" => [Join(JoinKind.Inner, "t1", "a", Same("a"))],
            _ => [Join(JoinKind.Inner, "t1", "t1", Same("t1")), Join(JoinKind.Left, second, "t1", Same("t1"))],
        };
        From from = scenario switch
        {
            "none" => new FromEntity("s.t0"),
            "alias of from" => new FromEntity("s.t0", "a"),
            _ => new FromEntity("s.t0", "t0"),
        };

        _ = Assert.Throws<ArgumentException>(() =>
            Query(
                [Stored(0), Stored(1)],
                from,
                joins,
                [Item("id", Integer(scenario == "none" ? "s.t0" : "a", "id"))]
            )
        );
    }

    private static BooleanRow Same(string source)
    {
        return Equal(Integer(source, "k"), Integer(source, "k"));
    }

    private static bool Holds(string?[]?[] row, int from, int to)
    {
        return JoinOracle.Text(row, from, 1) == JoinOracle.Text(row, to, 1)
            && JoinOracle.Number(row, to, 0) > JoinOracle.Number(row, from, 0);
    }

    private static JoinKind KindOf(char code)
    {
        return code switch
        {
            'I' => JoinKind.Inner,
            'L' => JoinKind.Left,
            'R' => JoinKind.Right,
            _ => JoinKind.Full,
        };
    }

    private static IStoredSchemaDataSet Stored(int index)
    {
        return Tbl(
            $"t{index}",
            Tables[index],
            ("id", new LongColumnType()),
            ("k", new LongColumnType())
        );
    }
}
