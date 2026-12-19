namespace JackcessDotNet;

public sealed partial class Table
{
    /// <summary>Legacy name: materialises every row once (eager). Prefer <see cref="Rows"/> for streaming.</summary>
    public IReadOnlyList<Row> ReadAllRows() => Rows.ToList();
}