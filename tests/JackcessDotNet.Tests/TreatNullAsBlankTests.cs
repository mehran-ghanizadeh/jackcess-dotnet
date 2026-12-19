using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using Xunit;

namespace JackcessDotNet.Tests;

/// <summary>
/// <see cref="ImportOptions.TreatNullAsBlank"/> (JackcessDotNet-specific): null source values become column blanks.
/// </summary>
public sealed class TreatNullAsBlankTests : IDisposable
{
    private readonly string _path;

    public TreatNullAsBlankTests()
        => _path = Path.Combine(Path.GetTempPath(), $"blank_{Guid.NewGuid():N}.mdb");

    public void Dispose()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }

    private sealed class Shape
    {
        public int Id { get; init; }
        [Column("Levy")] public decimal? Levy { get; init; }
        [Column("Note")] public string? Note { get; init; }
        [Column("Count")] public int? Count { get; init; }
        [Column("When")] public DateTime? When { get; init; }
    }

    private static readonly ColumnDefinition[] TargetColumns =
    [
        new("Id", DataType.Int32),
        new("Levy", DataType.Currency),
        new("Note", DataType.Text) { MaxLength = 50 },
        new("Count", DataType.Int32),
        new("When", DataType.DateTime),
    ];

    private static Shape AllNull() => new() { Id = 1, Levy = null, Note = null, Count = null, When = null };

    private static object? Value(Row row, string column)
        => row.TryGetValue(column, out var v) ? v : null;

    private Row ImportOneAndReadBack(ImportOptions options, bool intoExistingTable)
    {
        using (var db = Database.Create(_path, JetVersion.Jet4))
        {
            if (intoExistingTable)
                db.CreateTable("T", TargetColumns);
            db.ImportTable(new[] { AllNull() }, new ImportOptions
            {
                TableName = "T",
                AppendIfExists = options.AppendIfExists,
                TreatNullAsBlank = options.TreatNullAsBlank,
            });
        }

        using var db2 = Database.Open(_path);
        var rows = db2.GetTable("T").Rows.ToList();
        return Assert.Single(rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutTheFlag_NullsStayNull(bool intoExistingTable)
    {
        Row row = ImportOneAndReadBack(new ImportOptions { AppendIfExists = true }, intoExistingTable);

        Assert.Null(Value(row, "Levy"));
        Assert.Null(Value(row, "Note"));
        Assert.Null(Value(row, "Count"));
        Assert.Null(Value(row, "When"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithTheFlag_TextBecomesEmptyAndNumbersBecomeZero(bool intoExistingTable)
    {
        Row row = ImportOneAndReadBack(
            new ImportOptions { AppendIfExists = true, TreatNullAsBlank = true }, intoExistingTable);

        Assert.Equal("", row["Note"]);
        Assert.Equal(0m, row["Levy"]);
        Assert.Equal(0, row["Count"]);
    }

    [Fact]
    public void WithTheFlag_ATypeWithNoUnambiguousBlank_StaysNull()
    {
        Row row = ImportOneAndReadBack(
            new ImportOptions { AppendIfExists = true, TreatNullAsBlank = true }, intoExistingTable: true);

        Assert.Null(Value(row, "When"));
    }
}