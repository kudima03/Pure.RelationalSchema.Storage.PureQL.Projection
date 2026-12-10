using Npgsql;
using NpgsqlTypes;
using Pure.Primitives.String.Operations;
using Pure.RelationalSchema.Abstractions.Column;
using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.HashCodes;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PostgreSQL.Querying;
using PureQL.CSharp.Model;
using Testcontainers.PostgreSql;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// The tables the translated coverage tests read (TranslatedOperatorTests,
// TranslatedClauseTests, TranslatedAggregateTests, TranslatedWindowTests,
// TranslatedParameterTests), held in memory (Memory) and stored in one
// PostgreSQL database (Stored) that the five classes share as a collection
// fixture, read through the provider of
// Pure.RelationalSchema.Storage.PostgreSQL.Querying. They are the tables of
// DivergenceFixtures and the ones below; an empty cell is NULL, and a decimal
// column is a double column whose values have at most 15 significant digits.
// The assertions run a query over both and compare each run with the rows the
// specification defines: rows are written as their cells' texts joined with
// '|' (a null is empty), and joined with "; ". The server logs every
// statement, so a failed comparison shows the SQL the provider ran. The
// database starts when Stored is first read. Needs Docker.
public sealed class TranslatedCoverageFixtures : IDisposable
{
    private const int MaxIdentifierLength = 63;

    // An integer n, a decimal x and a number of digits d: halves at the
    // second decimal place, a zero divisor, digits beyond the 28 a decimal
    // holds, and nulls.
    internal static readonly IStoredSchemaDataSet Amounts = new InlineTable(
        "v",
        "amounts",
        ("id", new LongColumnType()),
        ("n", new LongColumnType()),
        ("x", new DoubleColumnType()),
        ("d", new LongColumnType())
    ).With(
        ["1", "7", "2.345", "2"],
        ["2", "0", "2.355", "2"],
        ["3", "-3", "1234.5", "-2"],
        ["4", "1250", "-2.5", "0"],
        ["5", "", "2.5", ""],
        ["6", "5", "", "1"],
        ["7", "-1250", "0.125", "-30"],
        ["8", "9", "1.5", "30"]
    );

    // Two values of every type but numbers: both null, one null on either
    // side, equal, and the left one the lesser.
    internal static readonly IStoredSchemaDataSet Pairs = new InlineTable(
        "v",
        "pairs",
        ("id", new LongColumnType()),
        ("s1", new StringColumnType()),
        ("s2", new StringColumnType()),
        ("d1", new DateColumnType()),
        ("d2", new DateColumnType()),
        ("t1", new TimeColumnType()),
        ("t2", new TimeColumnType()),
        ("i1", new DateTimeColumnType()),
        ("i2", new DateTimeColumnType()),
        ("u1", new UuidColumnType()),
        ("u2", new UuidColumnType()),
        ("f1", new BoolColumnType()),
        ("f2", new BoolColumnType())
    ).With(
        ["1", "", "", "", "", "", "", "", "", "", "", "", ""],
        [
            "2",
            "a",
            "",
            "2024-02-29",
            "",
            "12:00:00",
            "",
            "2024-02-29 12:00:00",
            "",
            "00000000-0000-0000-0000-000000000001",
            "",
            "False",
            "",
        ],
        [
            "3",
            "",
            "a",
            "",
            "2024-02-29",
            "",
            "12:00:00",
            "",
            "2024-02-29 12:00:00",
            "",
            "00000000-0000-0000-0000-000000000001",
            "",
            "False",
        ],
        [
            "4",
            "a",
            "a",
            "2024-02-29",
            "2024-02-29",
            "12:00:00",
            "12:00:00",
            "2024-02-29 12:00:00",
            "2024-02-29 12:00:00",
            "00000000-0000-0000-0000-000000000001",
            "00000000-0000-0000-0000-000000000001",
            "False",
            "False",
        ],
        [
            "5",
            "a",
            "ab",
            "2024-02-29",
            "2024-03-01",
            "12:00:00",
            "12:00:00.000001",
            "2024-02-29 12:00:00",
            "2024-02-29 12:00:00.000001",
            "00000000-0000-0000-0000-000000000001",
            "00000000-0000-0000-0000-000000000002",
            "False",
            "True",
        ]
    );

    // Strings of the Basic Multilingual Plane, whose order by code point is
    // also their order by UTF-16 code unit: upper case before lower case, a
    // string before the longer ones it starts, a combining mark, letters of
    // other scripts, and a null.
    internal static readonly IStoredSchemaDataSet Texts = new InlineTable(
        "v",
        "texts",
        ("id", new LongColumnType()),
        ("w", new StringColumnType())
    ).With(
        ["1", "a"],
        ["2", "B"],
        ["3", "b"],
        ["4", "A"],
        ["5", "ab"],
        ["6", ""],
        ["7", "é"],
        ["8", "Z"],
        ["9", "a b"],
        ["10", "~"],
        ["11", "Ω"],
        ["12", "я"],
        ["13", "一"],
        ["14", "é"]
    );

    // Strings whose code points are not their UTF-16 code units or their
    // characters: one outside the Basic Multilingual Plane, a combining
    // sequence and its composed form, letters with special case mappings, a
    // ligature and a superscript.
    internal static readonly IStoredSchemaDataSet Unicode = new InlineTable(
        "v",
        "unicode",
        ("id", new LongColumnType()),
        ("s", new StringColumnType())
    ).With(
        ["1", "a\U0001F600b"],
        ["2", "é"],
        ["3", "é"],
        ["4", "straße"],
        ["5", "ΟΔΟΣ"],
        ["6", ""],
        ["7", "ﬁ²"]
    );

    // Texts that are, or are not, written as a literal of a type.
    internal static readonly IStoredSchemaDataSet Spellings = new InlineTable(
        "v",
        "spellings",
        ("id", new LongColumnType()),
        ("s", new StringColumnType())
    ).With(
        ["1", "12"],
        ["2", "-7"],
        ["3", "007"],
        ["4", "+5"],
        ["5", " 12"],
        ["6", "1.50"],
        ["7", "1.5"],
        ["8", "1e3"],
        ["9", "9223372036854775808"],
        ["10", ""],
        ["11", "2024-02-29"],
        ["12", "2023-02-29"],
        ["13", "true"],
        ["14", "TRUE"]
    );

    // Instants around the changes of clocks of 2024, and one with a fraction.
    internal static readonly IStoredSchemaDataSet Events = new InlineTable(
        "v",
        "events",
        ("id", new LongColumnType()),
        ("at", new DateTimeColumnType()),
        ("zone", new StringColumnType())
    ).With(
        ["1", "2024-03-31 22:30:00", "Europe/Moscow"],
        ["2", "2024-10-27 00:30:00", "Europe/Berlin"],
        ["3", "2024-10-27 01:30:00", "Europe/Berlin"],
        ["4", "2024-08-15 18:30:15.25", "Asia/Kathmandu"],
        ["5", "2024-03-10 06:30:00", "America/New_York"],
        ["6", "", "Europe/Moscow"],
        ["7", "2024-01-31 23:30:00", ""]
    );

    // A tree: 1 is the root, 2 and 3 its children, 4 below 2 and 5 below 4;
    // and two rows that are each other's parent.
    internal static readonly IStoredSchemaDataSet Tree = new InlineTable(
        "v",
        "tree",
        ("id", new LongColumnType()),
        ("parent", new LongColumnType())
    ).With(["1", ""], ["2", "1"], ["3", "1"], ["4", "2"], ["5", "4"]);

    internal static readonly IStoredSchemaDataSet Loop = new InlineTable(
        "v",
        "loop",
        ("id", new LongColumnType()),
        ("parent", new LongColumnType())
    ).With(["1", "2"], ["2", "1"]);

    // The totals 10, 20, 20, 30 and 40 of the specification's window
    // example in one partition, each on its day, and a second partition, of
    // a null key, with a null total.
    internal static readonly IStoredSchemaDataSet Totals = new InlineTable(
        "v",
        "totals",
        ("id", new LongColumnType()),
        ("g", new LongColumnType()),
        ("total", new LongColumnType()),
        ("day", new DateColumnType())
    ).With(
        ["1", "1", "10", "2024-01-31"],
        ["2", "1", "20", "2024-02-01"],
        ["3", "1", "20", "2024-02-29"],
        ["4", "1", "30", "2024-03-01"],
        ["5", "1", "40", "2024-03-31"],
        ["6", "", "5", "2024-01-01"],
        ["7", "", "", ""]
    );

    // The values 1 to 4 and the pairs (1, 2), (2, 4), (3, 5) and (4, 9) of
    // the specification's statistics, next to rows whose value or half of
    // the pair is null.
    internal static readonly IStoredSchemaDataSet Stats = new InlineTable(
        "v",
        "stats",
        ("id", new LongColumnType()),
        ("v", new LongColumnType()),
        ("x", new LongColumnType()),
        ("y", new LongColumnType())
    ).With(
        ["1", "1", "1", "2"],
        ["2", "2", "2", "4"],
        ["3", "3", "3", "5"],
        ["4", "4", "4", "9"],
        ["5", "", "", "7"],
        ["6", "", "5", ""]
    );

    // People with a repeated name, a null name, a null team, a null score
    // and equal scores.
    internal static readonly IStoredSchemaDataSet People = new InlineTable(
        "v",
        "people",
        ("id", new LongColumnType()),
        ("name", new StringColumnType()),
        ("team", new StringColumnType()),
        ("born", new DateColumnType()),
        ("score", new LongColumnType())
    ).With(
        ["1", "Ann", "A", "1990-05-01", "10"],
        ["2", "Bob", "A", "1985-01-15", ""],
        ["3", "Cy", "B", "1990-05-01", "30"],
        ["4", "", "B", "", "20"],
        ["5", "Dee", "", "2000-02-29", "30"],
        ["6", "Bob", "A", "1970-12-31", "5"]
    );

    // Two tables to join on a nullable key k with a second condition on v
    // and w: repeated keys, a null key on either side, keys without a match.
    internal static readonly IStoredSchemaDataSet JoinedA = new InlineTable(
        "j",
        "a",
        ("id", new LongColumnType()),
        ("k", new LongColumnType()),
        ("v", new LongColumnType())
    ).With(
        ["1", "1", "10"],
        ["2", "1", "20"],
        ["3", "2", "30"],
        ["4", "", "40"],
        ["5", "3", "50"]
    );

    internal static readonly IStoredSchemaDataSet JoinedB = new InlineTable(
        "j",
        "b",
        ("id", new LongColumnType()),
        ("k", new LongColumnType()),
        ("w", new LongColumnType())
    ).With(
        ["10", "1", "15"],
        ["11", "1", "5"],
        ["12", "", "40"],
        ["13", "4", "1"],
        ["14", "2", "30"]
    );

    internal static readonly IReadOnlyList<IStoredSchemaDataSet> Memory =
    [
        .. DivergenceFixtures.Memory,
        Amounts,
        Pairs,
        Texts,
        Unicode,
        Spellings,
        Events,
        Tree,
        Loop,
        Totals,
        Stats,
        People,
        JoinedA,
        JoinedB,
    ];

    private static readonly IReadOnlyDictionary<string, IParameter> NoParameters =
        new Dictionary<string, IParameter>();

    private readonly PostgreSqlContainer _postgres;

    private readonly NpgsqlConnection _connection = new();

    private readonly Lazy<IReadOnlyList<IStoredSchemaDataSet>> _stored;

    public TranslatedCoverageFixtures()
    {
        _postgres = new PostgreSqlBuilder("postgres")
            .WithDatabase("testdb")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .WithCommand("-c", "log_statement=all")
            .Build();

        _stored = new Lazy<IReadOnlyList<IStoredSchemaDataSet>>(Started);
    }

    public IReadOnlyList<IStoredSchemaDataSet> Stored => _stored.Value;

    public void Dispose()
    {
        _connection.Dispose();
        _postgres.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    // The rows of the query, run in memory and translated over the stored
    // tables, are the expected rows in order; the stored run is translated.
    internal void AssertRows(PureQLQuery query, params string[] expected)
    {
        AssertTranslated(Run(query, NoParameters), expected, ordered: true);
    }

    internal void AssertUnordered(PureQLQuery query, params string[] expected)
    {
        AssertTranslated(Run(query, NoParameters), expected, ordered: false);
    }

    internal void AssertRows(
        PureQLQuery query,
        IReadOnlyDictionary<string, IParameter> parameters,
        params string[] expected
    )
    {
        AssertTranslated(Run(query, parameters), expected, ordered: true);
    }

    // The same for any projection built over the datasets it is given: the
    // ones held in memory, then the stored ones.
    internal void AssertTranslated(
        Func<IReadOnlyList<IStoredSchemaDataSet>, PureQLProjection> run,
        string[] expected,
        bool ordered
    )
    {
        PureQLProjection memory = run(Memory);
        PureQLProjection stored = run(Stored);

        string inMemory = Rows(memory, ordered);
        string translated = Rows(stored, ordered);
        string specified = Text(expected, ordered);

        Assert.True(stored.FallbackReason is null, Refusal(stored));
        Assert.Equal(QueryExecution.Translated, stored.Execution);
        Assert.True(
            inMemory == specified && translated == specified,
            $"specified: {specified}\nin memory: {inMemory}\n"
                + $"translated: {translated}\n{(translated == specified ? "" : Sql())}"
        );
    }

    // The query fails in memory and translated, the stored run with the
    // error of the database, not a refusal of the provider.
    internal void AssertFails(PureQLQuery query)
    {
        AssertFails(query, NoParameters);
    }

    internal void AssertFails(
        PureQLQuery query,
        IReadOnlyDictionary<string, IParameter> parameters
    )
    {
        PureQLProjection memory = new(Memory, query, parameters);
        PureQLProjection stored = new(Stored, query, parameters);

        _ = Assert.ThrowsAny<Exception>(() => memory.ToList());
        Exception? exception = Record.Exception(() => stored.ToList());

        Assert.True(stored.FallbackReason is null, Refusal(stored));

        if (exception is null)
        {
            Assert.Fail(
                $"Translated, the query returned rows: {Rows(stored, true)}\n{Sql()}"
            );
        }

        Assert.IsNotType<NotSupportedException>(exception);
    }

    // The provider refuses the query with NotSupportedException, as it does
    // every tree that holds a function or a query operator of this library,
    // and the rows, computed in memory over the stored tables, are the
    // expected ones, as they are over the tables held in memory.
    internal void AssertFallsBack(PureQLQuery query, params string[] expected)
    {
        AssertFallsBack(query, NoParameters, expected);
    }

    internal void AssertFallsBack(
        PureQLQuery query,
        IReadOnlyDictionary<string, IParameter> parameters,
        params string[] expected
    )
    {
        PureQLProjection memory = new(Memory, query, parameters);
        PureQLProjection stored = new(Stored, query, parameters);

        string inMemory = Rows(memory, true);
        string fallenBack = Rows(stored, true);
        string specified = Text(expected, true);

        _ = Assert.IsType<NotSupportedException>(stored.FallbackReason);
        Assert.Equal(QueryExecution.InMemory, stored.Execution);
        Assert.True(
            inMemory == specified && fallenBack == specified,
            $"specified: {specified}\nin memory: {inMemory}\nfallen back: {fallenBack}"
        );
    }

    // The provider refuses the query, and it then fails in memory over the
    // stored tables as it does over the tables held in memory.
    internal void AssertFallsBackAndFails(PureQLQuery query)
    {
        PureQLProjection memory = new(Memory, query);
        PureQLProjection stored = new(Stored, query);

        _ = Assert.ThrowsAny<Exception>(() => memory.ToList());
        Exception exception = Assert.ThrowsAny<Exception>(() => stored.ToList());

        _ = Assert.IsType<NotSupportedException>(stored.FallbackReason);
        Assert.IsNotType<NotSupportedException>(exception);
    }

    internal static string Rows(PureQLProjection projection, bool ordered)
    {
        List<IColumn> columns = [.. projection.TableSchema.Columns];
        List<string> rows =
        [
            .. projection
                .AsEnumerable()
                .Select(row =>
                    string.Join(
                        "|",
                        columns.Select(column =>
                            row.Cells.Single(cell =>
                                cell.Key.Name.TextValue == column.Name.TextValue
                            ).Value.Value.TextValue
                        )
                    )
                ),
        ];

        return Text(rows, ordered);
    }

    private static Func<IReadOnlyList<IStoredSchemaDataSet>, PureQLProjection> Run(
        PureQLQuery query,
        IReadOnlyDictionary<string, IParameter> parameters
    )
    {
        return datasets => new PureQLProjection(datasets, query, parameters);
    }

    // Why the provider refused the query, with what its translator said.
    private static string Refusal(PureQLProjection stored)
    {
        return $"Not translated: {stored.FallbackReason?.Message} "
            + stored.FallbackReason?.InnerException?.Message;
    }

    private static string Text(IEnumerable<string> rows, bool ordered)
    {
        return string.Join("; ", ordered ? rows : rows.Order(StringComparer.Ordinal));
    }

    // The last statement the server logged, with its parameters.
    private string Sql()
    {
        string[] lines = _postgres
            .GetLogsAsync(timestampsEnabled: false)
            .GetAwaiter()
            .GetResult()
            .Stderr.Split('\n');
        int start = Array.FindLastIndex(lines, line =>
            line.Contains("LOG:  execute", StringComparison.Ordinal)
            || line.Contains("LOG:  statement", StringComparison.Ordinal)
        );

        return start < 0 ? "No statement logged." : string.Join('\n', lines.Skip(start));
    }

    private IReadOnlyList<IStoredSchemaDataSet> Started()
    {
        _postgres.StartAsync().GetAwaiter().GetResult();

        _connection.ConnectionString = _postgres.GetConnectionString();
        _connection.Open();

        return [.. Memory.Select(Store)];
    }

    private IStoredSchemaDataSet Store(IStoredSchemaDataSet dataset)
    {
        string schema = Name(new SchemaHash(dataset.Schema));
        Execute($"CREATE SCHEMA {schema};");

        foreach (KeyValuePair<ITable, IStoredTableDataSet> table in dataset)
        {
            string name = $"{schema}.{Name(new TableHash(table.Key))}";
            IColumn[] columns = [.. table.Key.Columns];

            Execute(
                $"CREATE TABLE {name} ("
                    + string.Join(
                        ", ",
                        columns.Select(column =>
                            $"{Name(new ColumnHash(column))} {SqlType(column)}"
                        )
                    )
                    + ");"
            );

            foreach (IRow row in table.Value)
            {
                Insert(name, columns, row);
            }
        }

        return new PostgreSqlStoredSchemaDataSet(dataset.Schema, _connection);
    }

    private void Insert(string table, IColumn[] columns, IRow row)
    {
        using NpgsqlCommand command = _connection.CreateCommand();

        command.CommandText =
            $"INSERT INTO {table} ("
            + string.Join(", ", columns.Select(column => Name(new ColumnHash(column))))
            + ") VALUES ("
            + string.Join(
                ", ",
                columns.Select((column, index) => $"CAST(@p{index} AS {SqlType(column)})")
            )
            + ");";

        for (int index = 0; index < columns.Length; index++)
        {
            string text = row.Cells[columns[index]].Value.TextValue;
            _ = command.Parameters.Add(
                new NpgsqlParameter($"p{index}", NpgsqlDbType.Text)
                {
                    Value = text.Length == 0 ? DBNull.Value : text,
                }
            );
        }

        _ = command.ExecuteNonQuery();
    }

    private void Execute(string statement)
    {
        using NpgsqlCommand command = _connection.CreateCommand();
        command.CommandText = statement;
        _ = command.ExecuteNonQuery();
    }

    private static string Name(IEnumerable<byte> hash)
    {
        return $"\"{new HexString(hash).TextValue[..MaxIdentifierLength]}\"";
    }

    private static string SqlType(IColumn column)
    {
        return column.Type.Name.TextValue switch
        {
            "long" => "bigint",
            "bool" => "boolean",
            "string" => "text",
            "date" => "date",
            "time" => "time",
            "datetime" => "timestamp",
            "double" => "double precision",
            "uuid" => "uuid",
            _ => throw new NotSupportedException(
                $"Column type {column.Type.Name.TextValue}."
            ),
        };
    }
}

// The collection of the test classes that share one database.
[CollectionDefinition(Name)]
public sealed class TranslatedCoverage
    : ICollectionFixture<TranslatedCoverageFixtures>
{
    public const string Name = "Translated coverage";
}
