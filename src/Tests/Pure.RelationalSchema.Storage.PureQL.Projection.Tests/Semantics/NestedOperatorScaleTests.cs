using System.Diagnostics;
using System.Linq.Expressions;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// A chain of operators, each over the one before, costs its length: the tree
// holds each operand once, so it grows by the same number of nodes at every
// level, and it is built and run in time linear in the length, whatever the
// operator, as ScaleTests checks for numeric ones over a hundred levels. A
// tree that holds an operand twice per level doubles at every level: at 18
// levels it has millions of nodes, takes seconds and gigabytes to compile,
// and a few levels more overflow the stack of the compiled method, which no
// test may risk. greatest of strings and nullIfEqual of integers overflow it
// first (at 15 and 18 levels on an 8 MB stack), so their chains are kept
// below that. A linear chain of 18 levels over three rows is built and run
// in tens of milliseconds, so the bound is generous.
public sealed class NestedOperatorScaleTests
{
    private const string T = "s.words";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(1);

    // Rows by id: w is "ab", null and "xyz"; n is 1, null and 3.
    private static readonly IStoredSchemaDataSet Words = new InlineTable(
        "s",
        "words",
        ("id", new LongColumnType()),
        ("w", new StringColumnType()),
        ("n", new LongColumnType())
    ).With(["1", "ab", "1"], ["2", "", ""], ["3", "xyz", "3"]);

    [Theory]
    [InlineData("concat", 18)]
    [InlineData("reverse", 18)]
    [InlineData("replaceRegex", 18)]
    [InlineData("nullIfEqual of strings", 18)]
    [InlineData("nullIfEqual of integers", 17)]
    [InlineData("greatest of strings", 14)]
    [InlineData("extractRegex", 18)]
    public void ChainOfNestedOperatorsIsFast(string chain, int levels)
    {
        Stopwatch watch = Stopwatch.StartNew();
        IReadOnlyList<string> values = Values(Chain(chain, levels));
        watch.Stop();

        Assert.Equal(Expected(chain, levels), values);
        Assert.True(
            watch.Elapsed < Bound,
            $"The chain took {watch.Elapsed.TotalSeconds:F1} s."
        );
    }

    // From 6 to 12 levels a tree that grows linearly at most doubles; one
    // that doubles at every level grows 64 times.
    [Theory]
    [InlineData("concat")]
    [InlineData("concat of a non-null field")]
    [InlineData("reverse")]
    [InlineData("upper")]
    [InlineData("replaceRegex")]
    [InlineData("nullIfEqual of strings")]
    [InlineData("greatest of strings")]
    [InlineData("nullIfEqual of integers")]
    [InlineData("upper of if")]
    public void TreeOfAChainOfNestedOperatorsGrowsLinearly(string chain)
    {
        int shorter = Nodes(Chain(chain, 6));
        int longer = Nodes(Chain(chain, 12));

        Assert.True(
            longer <= 2 * shorter,
            $"The tree has {shorter} nodes at 6 levels and {longer} at 12."
        );
    }

    // An operator over a chain checks it for null and reads its value apart,
    // so it holds the chain once: six more levels of the chain add as many
    // nodes to the operator over it as to the chain itself, not twice as
    // many.
    [Theory]
    [InlineData("contains")]
    [InlineData("startsWith")]
    [InlineData("matchesRegex")]
    [InlineData("greaterThan")]
    [InlineData("extractRegex")]
    public void OperatorOverAChainHoldsItOnce(string operation)
    {
        int chain = Nodes(Concat(new FieldStringNullable(T, "w"), 12))
            - Nodes(Concat(new FieldStringNullable(T, "w"), 6));
        int over = Nodes(Over(operation, 12)) - Nodes(Over(operation, 6));

        Assert.True(
            over < chain * 3 / 2,
            $"Six levels add {chain} nodes to the chain and {over} to {operation}."
        );
    }

    [Theory]
    [InlineData("add")]
    [InlineData("abs")]
    [InlineData("coalesce")]
    public void TreeOfAChainOfNestedNumericOperatorsGrowsLinearly(string chain)
    {
        int shorter = Nodes(Chain(chain, 6));
        int longer = Nodes(Chain(chain, 12));

        Assert.True(
            longer <= 2 * shorter,
            $"The tree has {shorter} nodes at 6 levels and {longer} at 12."
        );
    }

    // The values of the chain for the rows 1, 2 and 3; row 2 is null.
    private static string[] Expected(string chain, int levels)
    {
        string suffix = new('a', levels);

        return chain switch
        {
            "concat" => ["ab" + suffix, "", "xyz" + suffix],
            "replaceRegex" => ["bb", "", "xyz"],
            "nullIfEqual of integers" => ["1", "", "3"],
            _ => ["ab", "", "xyz"],
        };
    }

    // levels operators, each over the one before, over w or n: concat appends
    // "a", replaceRegex replaces "a" by "b", nullIfEqual compares with a value
    // no row has, greatest with "a", coalesce with n, add adds 1, extractRegex
    // takes the whole text.
    private static ExprProjection Chain(string chain, int levels)
    {
        return chain switch
        {
            "concat" => Concat(new FieldStringNullable(T, "w"), levels),
            "concat of a non-null field" => ConcatOfNonNull(levels),
            "reverse" => Reverse(levels),
            "upper" => Upper(levels),
            "replaceRegex" => Replace(levels),
            "nullIfEqual of strings" => NullIfEqualString(levels),
            "greatest of strings" => Greatest(levels),
            "nullIfEqual of integers" => NullIfEqualInteger(levels),
            "extractRegex" => Extract(levels),
            "upper of if" => UpperOfIf(levels),
            "add" => Add(levels),
            "abs" => Abs(levels),
            _ => Coalesce(levels),
        };
    }

    private static ConcatStringNullableProjection Concat(
        FieldStringNullable field,
        int levels
    )
    {
        ConcatStringNullableProjection chain = new([field, new LiteralString("a")]);

        for (int level = 1; level < levels; level++)
        {
            chain = new ConcatStringNullableProjection([chain, new LiteralString("a")]);
        }

        return chain;
    }

    private static ConcatStringProjection ConcatOfNonNull(int levels)
    {
        ConcatStringProjection chain = new(
            [new FieldString(T, "w"), new LiteralString("a")]
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new ConcatStringProjection([chain, new LiteralString("a")]);
        }

        return chain;
    }

    private static ReverseStringNullableProjection Reverse(int levels)
    {
        ReverseStringNullableProjection chain = new(new FieldStringNullable(T, "w"));

        for (int level = 1; level < levels; level++)
        {
            chain = new ReverseStringNullableProjection(chain);
        }

        return chain;
    }

    private static UpperStringNullableProjection Upper(int levels)
    {
        UpperStringNullableProjection chain = new(new FieldStringNullable(T, "w"));

        for (int level = 1; level < levels; level++)
        {
            chain = new UpperStringNullableProjection(chain);
        }

        return chain;
    }

    private static ReplaceRegexStringNullableProjection Replace(int levels)
    {
        ReplaceRegexStringNullableProjection chain = new(
            new FieldStringNullable(T, "w"),
            new LiteralString("b"),
            new RegexPattern(new LiteralString("a"))
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new ReplaceRegexStringNullableProjection(
                chain,
                new LiteralString("b"),
                new RegexPattern(new LiteralString("a"))
            );
        }

        return chain;
    }

    // extractRegex is null where nothing matches, so each level checks the
    // result of the one below: the tree grows with the square of the length,
    // never doubling.
    private static ExtractRegexProjection Extract(int levels)
    {
        ExtractRegexProjection chain = new(
            new FieldStringNullable(T, "w"),
            new RegexPattern(new LiteralString(".+"))
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new ExtractRegexProjection(
                chain,
                new RegexPattern(new LiteralString(".+"))
            );
        }

        return chain;
    }

    // upper over if(id > 0, the level below, null): an if with a null branch
    // is taken apart as a lifted operator is.
    private static UpperStringNullableProjection UpperOfIf(int levels)
    {
        UpperStringNullableProjection chain = new(new FieldStringNullable(T, "w"));

        for (int level = 1; level < levels; level++)
        {
            chain = new UpperStringNullableProjection(
                new IfStringNullableProjection(
                    chain,
                    new LiteralStringNullable(),
                    new GreaterThanDecimalProjection(
                        new FieldInteger(T, "id"),
                        new LiteralInteger(0)
                    )
                )
            );
        }

        return chain;
    }

    // An operator over a chain of concat of the given length.
    private static ExprProjection Over(string operation, int levels)
    {
        ConcatStringNullableProjection chain = Concat(
            new FieldStringNullable(T, "w"),
            levels
        );
        LiteralString a = new("a");
        RegexPattern pattern = new(new LiteralString("a"));

        return operation switch
        {
            "contains" => new ContainsProjection(chain, a),
            "startsWith" => new StartsWithProjection(chain, a),
            "matchesRegex" => new MatchesRegexProjection(chain, pattern),
            "greaterThan" => new GreaterThanStringProjection(chain, a),
            _ => new ExtractRegexProjection(chain, pattern),
        };
    }

    private static NullIfEqualStringNullableProjection NullIfEqualString(int levels)
    {
        NullIfEqualStringNullableProjection chain = new(
            new FieldStringNullable(T, "w"),
            new LiteralString("zzz")
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new NullIfEqualStringNullableProjection(
                chain,
                new LiteralString("zzz")
            );
        }

        return chain;
    }

    private static GreatestStringNullableProjection Greatest(int levels)
    {
        GreatestStringNullableProjection chain = new(
            [new FieldStringNullable(T, "w"), new LiteralString("a")]
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new GreatestStringNullableProjection([chain, new LiteralString("a")]);
        }

        return chain;
    }

    private static NullIfEqualIntegerNullableProjection NullIfEqualInteger(int levels)
    {
        NullIfEqualIntegerNullableProjection chain = new(
            new FieldIntegerNullable(T, "n"),
            new LiteralInteger(-1)
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new NullIfEqualIntegerNullableProjection(
                chain,
                new LiteralInteger(-1)
            );
        }

        return chain;
    }

    private static AddIntegerNullableProjection Add(int levels)
    {
        AddIntegerNullableProjection chain = new(
            [new FieldIntegerNullable(T, "n"), new LiteralInteger(1)]
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new AddIntegerNullableProjection([chain, new LiteralInteger(1)]);
        }

        return chain;
    }

    private static AbsIntegerNullableProjection Abs(int levels)
    {
        AbsIntegerNullableProjection chain = new(new FieldIntegerNullable(T, "n"));

        for (int level = 1; level < levels; level++)
        {
            chain = new AbsIntegerNullableProjection(chain);
        }

        return chain;
    }

    private static CoalesceIntegerNullableProjection Coalesce(int levels)
    {
        CoalesceIntegerNullableProjection chain = new(
            [new FieldIntegerNullable(T, "n"), new FieldIntegerNullable(T, "n")]
        );

        for (int level = 1; level < levels; level++)
        {
            chain = new CoalesceIntegerNullableProjection(
                [chain, new FieldIntegerNullable(T, "n")]
            );
        }

        return chain;
    }

    private static PureQLProjection Selecting(ExprProjection expression)
    {
        return new PureQLProjection(
            [Words],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                select: [new SelectItemProjection("v", expression)],
                orderBy: [new OrderItemProjectionExpression(new FieldInteger(T, "id"))]
            )
        );
    }

    private static IReadOnlyList<string> Values(ExprProjection expression)
    {
        return ResultColumn.Texts(Selecting(expression), "v");
    }

    // The nodes of the projection's tree, a node held twice counted twice.
    private static int Nodes(ExprProjection expression)
    {
        NodeCount count = new();
        _ = count.Visit(Selecting(expression).Expression);
        return count.Nodes;
    }

    private sealed class NodeCount : ExpressionVisitor
    {
        public int Nodes { get; private set; }

        public override Expression? Visit(Expression? node)
        {
            if (node is not null)
            {
                Nodes++;
            }

            return base.Visit(node);
        }
    }
}
