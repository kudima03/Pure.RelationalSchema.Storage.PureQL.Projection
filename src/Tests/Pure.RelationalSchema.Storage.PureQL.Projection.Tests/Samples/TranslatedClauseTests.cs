using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Samples;

// The clauses of a query over rows stored in PostgreSQL: joins of every kind
// with null keys and residual conditions, where after an outer join,
// grouping and having, sorting strings and nulls, distinctBy with pagination,
// set operations, inline rows, recursive subqueries and the laziness of if,
// coalesce and and. Each query is run over the tables held in memory and over
// the same tables stored in PostgreSQL, must be handed over whole, and both
// runs must give the rows the specification defines. Rows are written as
// their cells' texts joined with '|' (a null is empty). Needs Docker.
[Collection(TranslatedCoverage.Name)]
public sealed class TranslatedClauseTests(TranslatedCoverageFixtures fixtures)
{
    private const string People = "v.people";

    private const string Texts = "v.texts";

    private const string Ints = "n.ints";

    private const string A = "j.a";

    private const string B = "j.b";

    private readonly TranslatedCoverageFixtures _fixtures = fixtures;

    // ---- Joins ----

    // An inner join on equal(k, k) and a residual condition: the pairs of
    // equal keys, null keys pairing with each other, that satisfy v > w. The
    // pair of the null keys (40 against 40) and of the keys 2 (30 against 30)
    // fail the residual condition.
    [Fact]
    public void InnerJoinKeepsThePairsOfEqualKeysThatMeetTheResidualCondition()
    {
        _fixtures.AssertRows(Joined(JoinKind.Inner, Residual()), "1|11", "2|10", "2|11");
    }

    // A left join keeps every row of a, with null for b where no pair of its
    // key meets the whole condition, a row of a whose key matched but whose
    // residual condition failed included.
    [Fact]
    public void LeftJoinKeepsTheRowsWhoseResidualConditionFailed()
    {
        _fixtures.AssertRows(
            Joined(JoinKind.Left, Residual()),
            "1|11",
            "2|10",
            "2|11",
            "3|",
            "4|",
            "5|"
        );
    }

    // A right join keeps every row of b, with null for a.
    [Fact]
    public void RightJoinKeepsTheRowsOfTheJoinedSourceWithoutAPair()
    {
        _fixtures.AssertRows(
            Joined(JoinKind.Right, Residual(), byRight: true),
            "2|10",
            "1|11",
            "2|11",
            "|12",
            "|13",
            "|14"
        );
    }

    // A full join keeps the unmatched rows of both sides, null first.
    [Fact]
    public void FullJoinKeepsTheUnpairedRowsOfBothSides()
    {
        _fixtures.AssertRows(
            Joined(JoinKind.Full, Residual()),
            "|12",
            "|13",
            "|14",
            "1|11",
            "2|10",
            "2|11",
            "3|",
            "4|",
            "5|"
        );
    }

    // Guarded by notEqual(a.k, null), a null key pairs with nothing: the
    // pair of the null keys is gone and the rows 4 of a and 12 of b are
    // unpaired, while the other keys pair as before, without the residual
    // condition.
    [Fact]
    public void AGuardAgainstNullKeysRemovesTheirPairs()
    {
        _fixtures.AssertRows(
            Joined(JoinKind.Full, Guarded()),
            "|12",
            "|13",
            "1|10",
            "1|11",
            "2|10",
            "2|11",
            "3|14",
            "4|",
            "5|"
        );
    }

    // Without a guard the null key of a pairs with the null key of b.
    [Fact]
    public void WithoutAGuardTheNullKeysPair()
    {
        _fixtures.AssertRows(
            Joined(JoinKind.Inner, KeysEqual()),
            "1|10",
            "1|11",
            "2|10",
            "2|11",
            "3|14",
            "4|12"
        );
    }

    // where after a left join sees the null of an unpaired row: b.id = null
    // keeps the rows of a no row of b has a key for (key 3).
    [Fact]
    public void WhereAfterALeftJoinFindsTheRowsWithoutAPair()
    {
        _fixtures.AssertRows(
            Joined(
                JoinKind.Left,
                KeysEqual(),
                new EqualDecimalRow(
                    new FieldIntegerNullable("b", "id"),
                    new LiteralIntegerNullable()
                )
            ),
            "5|"
        );
    }

    // A comparison with the null of an unpaired row is false, so where
    // greaterThan(b.w, 10) after a left join drops the unpaired rows,
    // unlike the same condition in the join's on.
    [Fact]
    public void WhereAfterALeftJoinDropsTheRowsTheComparisonWithNullFails()
    {
        _fixtures.AssertRows(
            Joined(
                JoinKind.Left,
                KeysEqual(),
                new GreaterThanDecimalRow(
                    new FieldIntegerNullable("b", "w"),
                    new LiteralInteger(10)
                )
            ),
            "1|10",
            "2|10",
            "3|14",
            "4|12"
        );
    }

    // The same condition in the on of a left join keeps every row of a.
    [Fact]
    public void TheSameConditionInTheOnOfALeftJoinKeepsEveryRow()
    {
        _fixtures.AssertRows(
            Joined(
                JoinKind.Left,
                new AndRow([
                    KeysEqual(),
                    new GreaterThanDecimalRow(
                        new FieldIntegerNullable("b", "w"),
                        new LiteralInteger(10)
                    ),
                ])
            ),
            "1|10",
            "2|10",
            "3|14",
            "4|12",
            "5|"
        );
    }

    // A source joined to itself under two aliases: the rows of equal keys,
    // the null key paired with itself, each row with itself.
    [Fact]
    public void ASelfJoinPairsTheNullKeyWithItself()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(A, "x"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        A,
                        new EqualDecimalRow(
                            new FieldIntegerNullable("x", "k"),
                            new FieldIntegerNullable("y", "k")
                        ),
                        "y"
                    ),
                ],
                select:
                [
                    new SelectItemProjection("x", new FieldInteger("x", "id")),
                    new SelectItemProjection("y", new FieldInteger("y", "id")),
                ],
                orderBy:
                [
                    new OrderItemProjectionColumn("x"),
                    new OrderItemProjectionColumn("y"),
                ]
            ),
            "1|1",
            "1|2",
            "2|1",
            "2|2",
            "3|3",
            "4|4",
            "5|5"
        );
    }

    // ---- where, if, coalesce, and: laziness ----

    // if evaluates only the branch it takes: the division by zero of the
    // other branch (id - id) is never evaluated.
    [Fact]
    public void IfDoesNotEvaluateTheBranchItDoesNotTake()
    {
        _fixtures.AssertRows(
            Plain(
                Ints,
                null,
                Select(
                    "v",
                    new IfIntegerNullableProjection(
                        new LiteralInteger(1),
                        DivisionByZeroValue(),
                        new GreaterThanDecimalProjection(RowId, new LiteralInteger(0))
                    )
                )
            ),
            "1|1",
            "2|1",
            "3|1",
            "4|1",
            "5|1",
            "6|1",
            "7|1"
        );
    }

    // coalesce stops at its first non-null operand: the rows whose a is null
    // would divide by zero, so they are dropped by where, which is evaluated
    // before select, and for the others the division is not evaluated.
    [Fact]
    public void CoalesceStopsAtTheFirstNonNullOperand()
    {
        _fixtures.AssertRows(
            Plain(
                Ints,
                new NotEqualDecimalRow(RowA, new LiteralIntegerNullable()),
                Select(
                    "v",
                    new CoalesceIntegerNullableProjection([RowA, DivisionByZeroValue()])
                )
            ),
            "1|7",
            "2|-7",
            "3|7",
            "4|-7",
            "6|3"
        );
    }

    // and stops at the first false condition, or at the first true one.
    [Fact]
    public void AndStopsAtTheFirstFalseCondition()
    {
        _fixtures.AssertRows(
            Plain(
                Ints,
                new AndRow([
                    new GreaterThanDecimalRow(RowId, new LiteralInteger(100)),
                    new EqualDecimalRow(DivisionByZero(), new LiteralInteger(0)),
                ])
            )
        );
    }

    [Fact]
    public void OrStopsAtTheFirstTrueCondition()
    {
        _fixtures.AssertRows(
            Plain(
                Ints,
                new OrRow([
                    new GreaterThanDecimalRow(RowId, new LiteralInteger(0)),
                    new EqualDecimalRow(DivisionByZero(), new LiteralInteger(0)),
                ]),
                Select("v", new LiteralInteger(1))
            ),
            "1|1",
            "2|1",
            "3|1",
            "4|1",
            "5|1",
            "6|1",
            "7|1"
        );
    }

    // The error is real: a division by zero that is evaluated fails the query.
    [Fact]
    public void ADivisionByZeroThatIsEvaluatedFails()
    {
        _fixtures.AssertFails(
            Plain(Ints, null, Select("v", DivisionByZeroValue()))
        );
    }

    // ---- Grouping ----

    // A grouped query puts the rows of a null key in one group, sorted first;
    // sum skips the null score and count counts every row of the group.
    [Fact]
    public void GroupByAStringKeyWithNullsAndAggregatesSkippingNulls()
    {
        _fixtures.AssertRows(
            Grouped(
                null,
                [
                    new SelectItemGroup("team", new KeyStringNullable("team")),
                    new SelectItemGroup("n", new CountGroup()),
                    new SelectItemGroup("s", new SumIntegerGroup(Score)),
                    new SelectItemGroup("c", new CountGroup(Scored)),
                ]
            ),
            "|1|30|1",
            "A|3|15|2",
            "B|2|50|2"
        );
    }

    // having keeps the groups whose condition is true.
    [Fact]
    public void HavingKeepsTheGroupsWhoseConditionHolds()
    {
        _fixtures.AssertRows(
            Grouped(
                new GreaterThanOrEqualDecimalGroup(
                    new SumIntegerGroup(Score),
                    new LiteralInteger(30)
                ),
                [
                    new SelectItemGroup("team", new KeyStringNullable("team")),
                    new SelectItemGroup("s", new SumIntegerGroup(Score)),
                ]
            ),
            "|30",
            "B|50"
        );
    }

    // A grouped query over no rows returns no rows.
    [Fact]
    public void AGroupedQueryOverNoRowsReturnsNoRows()
    {
        _fixtures.AssertRows(
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                where: new GreaterThanDecimalRow(RowId, new LiteralInteger(100)),
                groupBy: [new GroupKey("team", new FieldStringNullable("t", "team"))],
                select:
                [
                    new SelectItemGroup("n", new CountGroup()),
                ]
            )
        );
    }

    // Two keys: the second key is null in one row of the team B, which forms
    // its own group; the rows are sorted by both keys, null first.
    [Fact]
    public void GroupByTwoKeysSortsTheGroupsByBothWithNullFirst()
    {
        _fixtures.AssertRows(
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                groupBy:
                [
                    new GroupKey("team", new FieldStringNullable("t", "team")),
                    new GroupKey("name", new FieldStringNullable("t", "name")),
                ],
                select:
                [
                    new SelectItemGroup("team", new KeyStringNullable("team")),
                    new SelectItemGroup("name", new KeyStringNullable("name")),
                    new SelectItemGroup("n", new CountGroup()),
                ],
                orderBy:
                [
                    new OrderItemGroupColumn("team"),
                    new OrderItemGroupColumn("name"),
                ]
            ),
            "|Dee|1",
            "A|Ann|1",
            "A|Bob|2",
            "B||1",
            "B|Cy|1"
        );
    }

    // ---- Ordering, distinctBy, pagination ----

    // Strings of the Basic Multilingual Plane sort by code point, null first
    // and the equal strings by id: upper case before lower case, a prefix
    // before its extensions, "a b" (a space) before "ab", the letter e with
    // a combining accent (U+0065 U+0301) before "~" (U+007E), then the
    // letters é (U+00E9), Ω, я and the ideograph.
    [Fact]
    public void StringsOfTheBasicPlaneSortByCodePointWithNullFirst()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Texts, "t"),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("t", "id")),
                ],
                orderBy:
                [
                    new OrderItemProjectionExpression(new FieldStringNullable("t", "w")),
                    new OrderItemProjectionExpression(new FieldInteger("t", "id")),
                ]
            ),
            "6",
            "4",
            "2",
            "8",
            "1",
            "9",
            "5",
            "3",
            "14",
            "10",
            "7",
            "11",
            "12",
            "13"
        );
    }

    [Fact]
    public void StringsOfTheBasicPlaneSortDescendingWithNullLast()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Texts, "t"),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("t", "id")),
                ],
                orderBy:
                [
                    new OrderItemProjectionExpression(
                        new FieldStringNullable("t", "w"),
                        SortDirection.Desc
                    ),
                    new OrderItemProjectionExpression(new FieldInteger("t", "id")),
                ]
            ),
            "13",
            "12",
            "11",
            "7",
            "10",
            "14",
            "3",
            "5",
            "9",
            "1",
            "8",
            "2",
            "4",
            "6"
        );
    }

    // Strings compare by code point in a condition too: the strings below
    // "b" are the capitals, "a", "a b" and "ab", and no null.
    [Fact]
    public void StringsBelowALiteralAreFoundByCodePoint()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Texts, "t"),
                where: new LessThanStringRow(
                    new FieldStringNullable("t", "w"),
                    new LiteralString("b")
                ),
                select:
                [
                    new SelectItemProjection("id", new FieldInteger("t", "id")),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1",
            "2",
            "4",
            "5",
            "8",
            "9"
        );
    }

    // distinctBy keeps the first row of each name in the order of orderBy,
    // null a name like another, and pagination then skips one row and takes
    // three: the names null, Ann, Bob, Cy and Dee give Ann, Bob and Cy; the
    // rows of Bob are 2 and 6, and 2 comes first.
    [Fact]
    public void DistinctByThenPagination()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithPagination(
                from: new FromEntity(People, "t"),
                pagination: new Pagination(new PaginationSkip(1), new PaginationTake(3)),
                select: NameAndId(),
                orderBy:
                [
                    new OrderItemProjectionColumn("name"),
                    new OrderItemProjectionColumn("id"),
                ],
                distinctBy: ["name"]
            ),
            "Ann|1",
            "Bob|2",
            "Cy|3"
        );
    }

    // Descending, null last, and the last id first: Bob is kept at row 6.
    [Fact]
    public void DistinctByInDescendingOrderKeepsTheLastRowFirst()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithPagination(
                from: new FromEntity(People, "t"),
                pagination: new Pagination(new PaginationSkip(1)),
                select: NameAndId(),
                orderBy:
                [
                    new OrderItemProjectionColumn("name", SortDirection.Desc),
                    new OrderItemProjectionColumn("id", SortDirection.Desc),
                ],
                distinctBy: ["name"]
            ),
            "Cy|3",
            "Bob|6",
            "Ann|1",
            "|4"
        );
    }

    // ---- Set operations ----

    // unionAll keeps every row of every input: the teams of everyone (A three
    // times, B twice, null once) and the teams of the people with an id of 4
    // or more (B, null, A) make A four times, B three and null twice.
    [Fact]
    public void UnionAllKeepsTheDuplicatesAndTheNulls()
    {
        _fixtures.AssertUnordered(
            new MainCombinedQueryUnionAll([Teams(null), Teams(FromFour())]),
            "",
            "",
            "A",
            "A",
            "A",
            "A",
            "B",
            "B",
            "B"
        );
    }

    [Fact]
    public void UnionReturnsEachDistinctRowOnceNullIncluded()
    {
        _fixtures.AssertUnordered(
            new MainCombinedQueryUnion([Teams(null), Teams(FromFour())]),
            "",
            "A",
            "B"
        );
    }

    // intersect matches the null of one input with the null of the other.
    [Fact]
    public void IntersectMatchesTheNullOfBothInputs()
    {
        _fixtures.AssertUnordered(
            new MainCombinedQueryIntersect([Teams(null), Teams(FromFour())]),
            "",
            "A",
            "B"
        );
    }

    // except returns the distinct rows of the first input no other holds: the
    // teams other than B, the null one included.
    [Fact]
    public void ExceptReturnsTheDistinctRowsOfTheFirstInputNoOtherHolds()
    {
        _fixtures.AssertUnordered(
            new MainCombinedQueryExcept([
                Teams(null),
                Teams(
                    new EqualStringRow(
                        new FieldStringNullable("t", "team"),
                        new LiteralString("B")
                    )
                ),
            ]),
            "",
            "A"
        );
    }

    // ---- Inline rows ----

    // Inline rows return a row for each row written, duplicates and nulls
    // included; joined to the people on a nullable team, the two rows "A"
    // pair with the three people of the team A twice, and the null row with
    // the person without a team.
    [Fact]
    public void InlineRowsKeepTheirDuplicatesAndTheirNullsWhenJoined()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRows(
                        "wanted",
                        [
                            [new RowItem("team", new LiteralString("A"))],
                            [new RowItem("team", new LiteralString("A"))],
                            [new RowItem("team", new LiteralStringNullable())],
                        ]
                    ),
                ],
                from: new FromEntity(People, "p"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "wanted",
                        new EqualStringRow(
                            new FieldStringNullable("p", "team"),
                            new FieldStringNullable("wanted", "team")
                        )
                    ),
                ],
                select: [new SelectItemProjection("id", new FieldInteger("p", "id"))],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            "1",
            "1",
            "2",
            "2",
            "5",
            "6",
            "6"
        );
    }

    // ---- Recursive subqueries ----

    // The rows of a tree below its root, level by level: 1, then 2 and 3,
    // then 4 below 2, then 5 below 4. PureQLRecursion is a query operator of
    // this library, so the provider refuses the tree and it runs in memory
    // over the stored rows.
    [Fact]
    public void ARecursiveSubqueryWalksATreeDownwards()
    {
        _fixtures.AssertFallsBack(
            ReadingWalk("v.tree", 1, 10L),
            "1|0",
            "2|1",
            "3|1",
            "4|2",
            "5|3"
        );
    }

    // Two rows that are each other's parent never reach an empty level: the
    // query fails when level maxDepth + 1 holds a row, in memory over the
    // stored rows after the provider refused it.
    [Fact]
    public void ARecursiveSubqueryOverACycleFailsPastItsMaxDepth()
    {
        _fixtures.AssertFallsBackAndFails(ReadingWalk("v.loop", 1, 5L));
    }

    // ---- helpers ----

    private static FieldInteger RowId => new FieldInteger("t", "id");

    private static FieldIntegerNullable RowA => new FieldIntegerNullable("t", "a");

    private static FieldIntegerNullable Score => new FieldIntegerNullable("t", "score");

    private static BooleanRow Scored => new GreaterThanOrEqualDecimalRow(
                Score,
                new LiteralInteger(0)
            );

    // integerDivide(id, id - id): fails for every row if evaluated.
    private static IntegerDivideIntegerRow DivisionByZero()
    {
        return new IntegerDivideIntegerRow(
            RowId,
            new SubtractIntegerRow([RowId, RowId])
        );
    }

    private static IntegerDivideIntegerNullableProjection DivisionByZeroValue()
    {
        return new IntegerDivideIntegerNullableProjection(
            RowId,
            new SubtractIntegerProjection([RowId, RowId])
        );
    }

    private static BooleanRow KeysEqual()
    {
        return new EqualDecimalRow(
            new FieldIntegerNullable("a", "k"),
            new FieldIntegerNullable("b", "k")
        );
    }

    private static BooleanRow Residual()
    {
        return new AndRow([
            KeysEqual(),
            new GreaterThanDecimalRow(
                new FieldInteger("a", "v"),
                new FieldIntegerNullable("b", "w")
            ),
        ]);
    }

    private static BooleanRow Guarded()
    {
        return new AndRow([
            KeysEqual(),
            new NotEqualDecimalRow(
                new FieldIntegerNullable("a", "k"),
                new LiteralIntegerNullable()
            ),
        ]);
    }

    private static BooleanRow FromFour()
    {
        return new GreaterThanOrEqualDecimalRow(RowId, new LiteralInteger(4));
    }

    private static SelectItemProjection[] NameAndId()
    {
        return
        [
            new SelectItemProjection("name", new FieldStringNullable("t", "name")),
            new SelectItemProjection("id", new FieldInteger("t", "id")),
        ];
    }

    private static PlainQueryWithoutPaginationWithoutOrderBy Teams(BooleanRow? where)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(People, "t"),
            where: where,
            select:
            [
                new SelectItemProjection("team", new FieldStringNullable("t", "team")),
            ]
        );
    }

    private static MainGroupedQueryWithoutPagination Grouped(
        BooleanGroup? having,
        SelectItemGroup[] select
    )
    {
        return new MainGroupedQueryWithoutPagination(
            from: new FromEntity(People, "t"),
            groupBy: [new GroupKey("team", new FieldStringNullable("t", "team"))],
            select: select,
            having: having,
            orderBy: [new OrderItemGroupColumn("team")]
        );
    }

    // a (as a) joined with b (as b) of the given kind and condition, where
    // another condition holds after the join, by a.id and b.id (b.id and
    // a.id when byRight).
    private static MainPlainQueryWithoutPagination Joined(
        JoinKind kind,
        BooleanRow on,
        BooleanRow? where = null,
        bool byRight = false
    )
    {
        bool leftOptional = kind is JoinKind.Right or JoinKind.Full;
        bool rightOptional = kind is JoinKind.Left or JoinKind.Full;
        ExprProjection leftId = leftOptional
            ? new FieldIntegerNullable("a", "id")
            : new FieldInteger("a", "id");
        ExprProjection rightId = rightOptional
            ? new FieldIntegerNullable("b", "id")
            : new FieldInteger("b", "id");

        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(A, "a"),
            joins: [new JoinEntity(kind, B, on, "b")],
            where: where,
            select:
            [
                new SelectItemProjection("a", leftId),
                new SelectItemProjection("b", rightId),
            ],
            orderBy: byRight
                ?
                [
                    new OrderItemProjectionColumn("b"),
                    new OrderItemProjectionColumn("a"),
                ]
                :
                [
                    new OrderItemProjectionColumn("a"),
                    new OrderItemProjectionColumn("b"),
                ]
        );
    }

    private static MainPlainQueryWithoutPagination Plain(
        string entity,
        BooleanRow? where,
        params SelectItemProjection[] select
    )
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(entity, "t"),
            select: [new SelectItemProjection("id", RowId), .. select],
            where: where,
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }

    private static SelectItemProjection Select(string alias, ExprProjection expression)
    {
        return new SelectItemProjection(alias, expression);
    }

    // The rows (id, depth) of a walk down the edges of a table (id, parent)
    // from the row of the given id, by depth and id.
    private static MainPlainQueryWithoutPagination ReadingWalk(
        string entity,
        long start,
        long maxDepth
    )
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryRecursive(
                    "walk",
                    new Recursion(
                        seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(entity, "t"),
                            where: new EqualDecimalRow(
                                new FieldInteger("t", "id"),
                                new LiteralInteger(start)
                            ),
                            select:
                            [
                                new SelectItemProjection(
                                    "id",
                                    new FieldInteger("t", "id")
                                ),
                                new SelectItemProjection("depth", new LiteralInteger(0)),
                            ]
                        ),
                        next: new PlainNextQuery(
                            from: new FromEntity(entity, "t"),
                            joins:
                            [
                                new JoinSubquery(
                                    JoinKind.Inner,
                                    "walk",
                                    new EqualDecimalRow(
                                        new FieldIntegerNullable("t", "parent"),
                                        new FieldInteger("walk", "id")
                                    )
                                ),
                            ],
                            select:
                            [
                                new SelectItemRow("id", new FieldInteger("t", "id")),
                                new SelectItemRow(
                                    "depth",
                                    new AddIntegerRow([
                                        new FieldInteger("walk", "depth"),
                                        new LiteralInteger(1),
                                    ])
                                ),
                            ]
                        ),
                        maxDepth: maxDepth
                    )
                ),
            ],
            from: new FromSubquery("walk"),
            select:
            [
                new SelectItemProjection("id", new FieldInteger("walk", "id")),
                new SelectItemProjection("depth", new FieldInteger("walk", "depth")),
            ],
            orderBy:
            [
                new OrderItemProjectionColumn("depth"),
                new OrderItemProjectionColumn("id"),
            ]
        );
    }
}
