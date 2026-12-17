using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Evaluation, Laziness" in join.on: and stops at its first false condition,
// so an equality after it is evaluated only for the pairs no condition
// before it is false for, under every join kind, also when the condition
// before it is itself an equality of the two sides. A hash join evaluates
// its keys for every row of either side, so an equality that may fail must
// not be one there; one that cannot fail still is.
public sealed class JoinKeyEvaluationTests
{
    private const string A = "t.ka";

    private const string B = "t.kb";

    // Rows by id: n is 5 and 0; s is "3" and "x", which is no integer.
    private static readonly IStoredSchemaDataSet Left = new InlineTable(
        "t",
        "ka",
        ("id", new LongColumnType()),
        ("n", new LongColumnType()),
        ("s", new StringColumnType())
    ).With(["1", "5", "3"], ["2", "0", "x"]);

    // The joined ids 1 and 3: no row has the id 2 of the row whose s is "x".
    private static readonly IStoredSchemaDataSet Right = new InlineTable(
        "t",
        "kb",
        ("id", new LongColumnType())
    ).With(["1"], ["3"]);

    // and(equal(a.n, 5), equal(asInteger(a.s), b.id)): row 2 has n = 0, so
    // its s is never read; row 1 reads "3" and pairs with b 3.
    [Theory]
    [InlineData(JoinKind.Inner, new[] { "1|3" })]
    [InlineData(JoinKind.Left, new[] { "1|3", "2|" })]
    [InlineData(JoinKind.Right, new[] { "1|3", "|1" })]
    [InlineData(JoinKind.Full, new[] { "1|3", "2|", "|1" })]
    public void KeyThatMayFailAfterAFalseConditionIsNotEvaluated(
        JoinKind kind,
        string[] expected
    )
    {
        Assert.Equal(expected, Pairs(kind, new AndRow([NIsFive(), KeyOfText()])));
    }

    // and(equal(a.id, b.id), equal(asInteger(a.s), b.id)): the first
    // equality is false for every pair of row 2, which matches no id, so its
    // s is never read; row 1 pairs with b 1, whose id is not 3.
    [Theory]
    [InlineData(JoinKind.Inner, new string[0])]
    [InlineData(JoinKind.Left, new[] { "1|", "2|" })]
    [InlineData(JoinKind.Right, new[] { "|1", "|3" })]
    [InlineData(JoinKind.Full, new[] { "1|", "2|", "|1", "|3" })]
    public void KeyThatMayFailAfterAFalseKeyIsNotEvaluated(
        JoinKind kind,
        string[] expected
    )
    {
        Assert.Equal(
            expected,
            Pairs(
                kind,
                new AndRow([
                    new EqualDecimalRow(
                        new FieldInteger("a", "id"),
                        new FieldInteger("b", "id")
                    ),
                    KeyOfText(),
                ])
            )
        );
    }

    // A key that cannot fail is still a key of a hash join after another
    // condition; one that may fail is a key when it comes first, and filters
    // the pairs of a correlated SelectMany after one.
    [Theory]
    [InlineData(false, false, ".Join(")]
    [InlineData(true, true, ".Join(")]
    [InlineData(true, false, ".SelectMany(")]
    public void KeyIsAHashKeyUnlessItMayFailAfterACondition(
        bool fallible,
        bool first,
        string join
    )
    {
        BooleanRow key = fallible
            ? KeyOfText()
            : new EqualDecimalRow(
                new FieldInteger("a", "id"),
                new FieldInteger("b", "id")
            );
        BooleanRow on = new AndRow(first ? [key, NIsFive()] : [NIsFive(), key]);

        Assert.Contains(join, TreeText.Of(Projection(JoinKind.Inner, on).Expression));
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

    // "a|b" for every pair of the join, sorted; a side is empty where the
    // join left it without a row.
    private static IReadOnlyList<string> Pairs(JoinKind kind, BooleanRow on)
    {
        PureQLProjection projection = Projection(kind, on);
        IReadOnlyList<string> a = ResultColumn.Texts(projection, "a");
        IReadOnlyList<string> b = ResultColumn.Texts(projection, "b");

        return
        [
            .. a.Zip(b, (l, r) => $"{l}|{r}").Order(StringComparer.Ordinal),
        ];
    }

    // The ids of both sides, each declared nullable where the join may leave
    // its source without a row.
    private static PureQLProjection Projection(JoinKind kind, BooleanRow on)
    {
        bool leftOptional = kind is JoinKind.Right or JoinKind.Full;
        bool rightOptional = kind is JoinKind.Left or JoinKind.Full;

        return new PureQLProjection(
            [Left, Right],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(A, "a"),
                joins: [new JoinEntity(kind, B, on, "b")],
                select:
                [
                    new SelectItemProjection("a", Id("a", leftOptional)),
                    new SelectItemProjection("b", Id("b", rightOptional)),
                ]
            )
        );
    }

    private static ExprProjection Id(string source, bool nullable)
    {
        return nullable
            ? new FieldIntegerNullable(source, "id")
            : new FieldInteger(source, "id");
    }
}
