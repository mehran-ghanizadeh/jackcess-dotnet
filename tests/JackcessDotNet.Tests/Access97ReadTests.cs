using System.IO;
using JackcessDotNet.Util;
using Xunit;

namespace JackcessDotNet.Tests;

/// <summary>
/// What an Access 97 (Jet3) file holds that the nine such files of the corpus do not, read as the engine that
/// wrote it reads it.
/// <para>
/// Assets/access97-jet40.mdb was written by Jet 4.0 (32-bit DAO 3.6), Microsoft's engine of Access 2000 to 2003,
/// which creates and keeps a Jet3 database; tools/access97-fixture.ps1 made it, and is the record of what is in
/// it. It is not a file Access 97 itself wrote. Assets/access97-jet40-long-rows.tsv is its LongRows table as that
/// engine read it back, and the same engine found every row of its Keys table again through both indexes before
/// the file was kept.
/// </para>
/// <para>
/// LongRows has rows longer than 256 bytes. A Jet3 row gives a variable-length value's offset in one byte, and a
/// longer row has a jump table saying which values are past each 256 bytes; read without it, a value past the
/// first 256 bytes was taken from the wrong place or for a null. Keys has index pages above the leaves with many
/// entries and a shared prefix, and pages above those. A Jet3 index page has the length of that prefix in one
/// byte and its level in the next; read as two bytes, the prefix of a page above the leaves was 256 longer for
/// every level, no entry after the page's first had its prefix put back, and a lookup took the wrong page.
/// </para>
/// </summary>
public sealed class Access97ReadTests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static Database OpenFixture() => Database.Open(Asset("access97-jet40.mdb"));

    private const int KeysRows = 1500;

    /// <summary>
    /// An Access 97 Text column is as long as its bytes in the database's code page, a byte a character: LongRows'
    /// four Text columns are 255 bytes each, and 32-bit DAO 3.6 reports a Size of 255 for each, as it does the bytes
    /// of all 175 Text columns of the corpus's Access 97 files and this one. The engine said 127, two bytes a
    /// character, and an export to a DataTable refused the values of 255 characters the column holds (#85).
    /// </summary>
    [Fact]
    public void A_Text_column_is_as_long_as_DAO_says()
    {
        using var db = OpenFixture();
        var table = db.GetTable("LongRows");
        foreach (var name in new[] { "A", "B", "C", "D" })
        {
            var column = table.Columns.Single(c => c.Name == name);
            Assert.Equal(255, column.MaxLength);
            Assert.Equal(255, column.LengthInBytes);
        }

        var exported = table.ToDataTable();
        Assert.Equal(255, exported.Columns["A"]!.MaxLength);
        Assert.Contains(exported.Rows.Cast<System.Data.DataRow>(), row => row["A"] is string { Length: 255 });
    }

    /// <summary>K1..K10 of row <paramref name="i"/> of Keys, as tools/access97-fixture.ps1 wrote them.</summary>
    private static object[] KeysOf(int i)
    {
        var keys = new object[10];
        keys[0] = i * 7919 % 1500;
        for (int j = 2; j <= 10; j++)
            keys[j - 1] = (int)(((long)i * (j + 1) * 7919 + j * 104729) % 2000003) - 1000001;
        return keys;
    }

    /// <summary>The rows of LongRows as the engine that wrote them read them: Id, then A, B, C, D (null for a null), then N.</summary>
    private static List<(int Id, string?[] Text, int N)> RowsAsJetReadThem()
        => File.ReadAllLines(Asset("access97-jet40-long-rows.tsv"))
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('\t'))
            .Select(cells => (int.Parse(cells[0]),
                              cells.Skip(1).Take(4).Select(cell => cell == @"\N" ? null : cell).ToArray(),
                              int.Parse(cells[5])))
            .ToList();

    private static void AssertRowIs((int Id, string?[] Text, int N) expected, Row row)
    {
        Assert.Equal(expected.N, row["N"]);
        string[] names = { "A", "B", "C", "D" };
        for (int c = 0; c < names.Length; c++)
        {
            row.TryGetValue(names[c], out var read);
            Assert.True(Equals(expected.Text[c], read),
                $"Row {expected.Id}, column {names[c]}: {Describe(expected.Text[c])} written, {Describe(read as string)} read.");
        }
    }

    private static string Describe(string? text)
        => text is null ? "null" : $"{text.Length} characters beginning '{text.Substring(0, Math.Min(12, text.Length))}'";

    // ── Rows longer than 256 bytes ───────────────────────────────────────────

    [Fact]
    public void The_fixture_has_rows_of_every_length_about_each_256_bytes()
    {
        using var db = OpenFixture();
        Assert.Equal(FileFormat.Access97, db.File.Format.Version);

        var lengths = new List<int>();
        var table = db.GetTable("LongRows");
        foreach (int page in OwnedPages(db, table))
        {
            byte[] data = db.File.ReadPage(page);
            for (int r = 0; r < ByteUtil.GetShort(data, db.File.Format.OffsetDataNumRows); r++)
                if (DataRows.Read(db.File, data, r) is { } row) lengths.Add(row.Length);
        }

        Assert.Equal(RowsAsJetReadThem().Count, lengths.Count);
        // A row of 257 bytes does not exist: the jump its length calls for makes it 258.
        foreach (int boundary in new[] { 256, 512, 768 })
            for (int length = boundary - 6; length <= boundary + 6; length++)
                if (length != boundary + 1)
                    Assert.Contains(length, lengths);
        Assert.Contains(lengths, length => length > 1024);
    }

    [Fact]
    public void Rows_longer_than_256_bytes_read_as_the_engine_that_wrote_them_reads_them()
    {
        var expected = RowsAsJetReadThem();
        Assert.Equal(260, expected.Count);

        using var db = OpenFixture();
        var table = db.GetTable("LongRows");
        var read = table.Rows.ToDictionary(row => (int)row["Id"]!);

        Assert.Equal(expected.Count, read.Count);
        Assert.Equal(expected.Count, table.RowCount);
        foreach (var row in expected)
            AssertRowIs(row, read[row.Id]);
    }

    [Fact]
    public void A_cursor_reads_rows_longer_than_256_bytes_too()
    {
        var expected = RowsAsJetReadThem().ToDictionary(row => row.Id);

        using var db = OpenFixture();
        int count = 0;
        foreach (var row in db.GetTable("LongRows").CreateCursor())
        {
            AssertRowIs(expected[(int)row["Id"]!], row);
            count++;
        }
        Assert.Equal(expected.Count, count);
    }

    [Fact]
    public void A_row_longer_than_256_bytes_is_found_by_its_primary_key_with_its_values()
    {
        using var db = OpenFixture();
        var cursor = db.GetTable("LongRows").CreateIndexCursor();
        foreach (var expected in RowsAsJetReadThem())
        {
            var found = cursor.Table.FindRowByPrimaryKey(expected.Id);
            Assert.NotNull(found);
            AssertRowIs(expected, found!);
        }
    }

    // ── Index pages above the leaves ─────────────────────────────────────────

    private static List<int> OwnedPages(Database db, Table table)
        => UsageMap.GetOwnedPages(db.File.ReadPage(table.Definition.UmapPageNumber), table.Definition.OwnedPagesRow,
                                  db.File.Format, db.File).ToList();

    /// <summary>The index pages of <paramref name="tableName"/>: the pages of the file that name its definition.</summary>
    private static List<byte[]> IndexPagesOf(Database db, string tableName)
    {
        int tdef = db.GetTable(tableName).Definition.TdefPageNumber;
        return Enumerable.Range(0, db.File.PageCount)
            .Select(db.File.ReadPage)
            .Where(page => (page[0] == JetFormat.PageTypeIndexNode || page[0] == JetFormat.PageTypeIndexLeaf)
                           && ByteUtil.GetInt(page, JetFormat.OffsetDataTdefPage) == tdef)
            .ToList();
    }

    [Fact]
    public void A_Jet3_index_page_has_its_prefix_length_in_one_byte_and_its_level_in_the_next()
    {
        var format = JetFormat.Jet3;
        Assert.Equal(20, format.OffsetIndexCompressedByteCount);
        Assert.Equal(1, format.SizeIndexCompressedByteCount);
        Assert.Equal(21, format.OffsetIndexLevel);
        Assert.Equal(2, JetFormat.Jet4.SizeIndexCompressedByteCount);
        Assert.Equal(26, JetFormat.Jet4.OffsetIndexLevel);

        // The pages Jet 4.0 wrote: every leaf at level 0, with the pages above them at 1 and one above those at 2,
        // and pages above the leaves whose entries share a prefix. No page's entries share 256 bytes: an entry
        // here is some fifty.
        using var db = OpenFixture();
        var pages = IndexPagesOf(db, "Keys");
        var leaves = pages.Where(page => page[0] == JetFormat.PageTypeIndexLeaf).ToList();
        var nodes  = pages.Where(page => page[0] == JetFormat.PageTypeIndexNode).ToList();

        Assert.True(leaves.Count > 50, $"{leaves.Count} leaf pages");
        Assert.All(leaves, page => Assert.Equal(0, page[format.OffsetIndexLevel]));
        Assert.Equal(new[] { 1, 1, 1, 1, 2 }, nodes.Select(page => (int)page[format.OffsetIndexLevel]).OrderBy(level => level));
        Assert.Contains(nodes, page => page[format.OffsetIndexCompressedByteCount] > 0);
        Assert.All(pages, page => Assert.Equal(page[format.OffsetIndexCompressedByteCount], IndexReader.ReadPrefixLength(page, format)));
    }

    [Fact]
    public void Every_row_is_found_through_a_primary_key_with_pages_above_its_leaves()
    {
        using var db = OpenFixture();
        var table  = db.GetTable("Keys");
        var index  = table.Indexes.Single(ix => ix.IsPrimaryKey);
        var byScan = table.Rows.ToDictionary(row => (int)row["Id"]!);
        Assert.Equal(KeysRows, byScan.Count);

        var cursor = table.CreateIndexCursor();
        var reader = new IndexReader(db.File, index);
        var writer = new IndexWriter(db.File, new PageAllocator(db.File));
        for (int id = 1; id <= KeysRows; id++)
        {
            // Each of the two walks of an index's pages finds the row, and so does the cursor that uses them.
            Assert.Equal(id, RowAt(table, Assert.Single(reader.FindRowPointers(id)))["Id"]);
            Assert.Equal(id, RowAt(table, Assert.Single(writer.EnumerateRowPointersForKey(table.Definition, id)))["Id"]);

            var found = cursor.Table.FindRowByPrimaryKey(id);
            Assert.NotNull(found);
            Assert.Equal(KeysOf(id), Enumerable.Range(1, 10).Select(j => found!["K" + j]));
            Assert.Equal(byScan[id].OrderBy(v => v.Key), found!.OrderBy(v => v.Key));
        }
        Assert.Null(cursor.Table.FindRowByPrimaryKey(KeysRows + 1));
    }

    [Fact]
    public void Every_row_is_found_through_an_index_three_levels_deep()
    {
        using var db = OpenFixture();
        var table = db.GetTable("Keys");
        var index = table.Indexes.Single(ix => ix.Name == "ByAll");
        Assert.Equal(2, db.File.ReadPage(index.RootPageNumber)[JetFormat.Jet3.OffsetIndexLevel]);

        var cursor = table.CreateIndexCursor("ByAll");
        var reader = new IndexReader(db.File, index);
        var writer = new IndexWriter(db.File, new PageAllocator(db.File));
        Assert.True(reader.CanResolveKey);
        for (int id = 1; id <= KeysRows; id++)
        {
            object[] keys = KeysOf(id);
            Assert.Equal(id, RowAt(table, Assert.Single(reader.FindRowPointersForEntry(keys)))["Id"]);
            Assert.Equal(id, RowAt(table, Assert.Single(writer.RowPointersForKey(index.RootPageNumber, IndexKeys.Encode(index.Columns, keys))))["Id"]);

            var found = cursor.FindRowByKey(keys);
            Assert.NotNull(found);
            Assert.Equal(id, found!["Id"]);
        }

        // Keys no row has: one before every row's, one after, and one between two rows'.
        object[] none = KeysOf(1);
        none[9] = (int)none[9] + 1;
        Assert.Empty(reader.FindRowPointersForEntry(none));
        Assert.Null(cursor.FindRowByKey(none));
        Assert.Null(cursor.FindRowByKey(Enumerable.Repeat((object)int.MinValue, 10).ToArray()));
        Assert.Null(cursor.FindRowByKey(Enumerable.Repeat((object)int.MaxValue, 10).ToArray()));
    }

    // ── Every index of every Access 97 file ──────────────────────────────────

    public static IEnumerable<object[]> Access97Files()
        => TestCorpus.Files("*.mdb", "V1997").Select(path => new object[] { Path.GetFileName(path) })
            .Append(new object[] { FixtureName });

    private const string FixtureName = "access97-jet40.mdb";

    private static string PathOf(string file) => file == FixtureName ? Asset(file) : TestCorpus.File("V1997", file)!;

    /// <summary>An entry of a Jet3 index page: its key, the row it is for and, above the leaves, the page below it.</summary>
    private sealed record Jet3Entry(byte[] Key, int RowPointer, int SubPage);

    /// <summary>
    /// A Jet3 index page read here, apart from the library's two readers of one: the prefix length in the byte
    /// at 20, the entry mask in the 226 bytes from 22, the entries after it.
    /// </summary>
    private static (bool IsLeaf, int Next, int Level, List<Jet3Entry> Entries) ReadJet3IndexPage(PageFile file, int number)
    {
        byte[] page = file.ReadPage(number);
        Assert.True(page[0] is JetFormat.PageTypeIndexNode or JetFormat.PageTypeIndexLeaf, $"Page {number} is not an index page.");
        bool leaf = page[0] == JetFormat.PageTypeIndexLeaf;
        const int mask = 22, maskSize = 226, entriesStart = mask + maskSize;
        int prefixLength = page[20], trailer = leaf ? 4 : 8;

        var entries = new List<Jet3Entry>();
        byte[] prefix = Array.Empty<byte>();
        int start = 0;
        for (int bit = 0; bit < maskSize * 8; bit++)
        {
            if ((page[mask + bit / 8] & (1 << (bit % 8))) == 0) continue;
            byte[] stored = page.AsSpan(entriesStart + start, bit - start).ToArray();
            byte[] full = entries.Count == 0 ? stored : prefix.Concat(stored).ToArray();
            if (entries.Count == 0) prefix = stored.Take(prefixLength).ToArray();
            int k = full.Length - trailer;
            int row = RowPointer.Pack((full[k] << 16) | (full[k + 1] << 8) | full[k + 2], full[k + 3]);
            int sub = leaf ? 0 : (full[k + 4] << 24) | (full[k + 5] << 16) | (full[k + 6] << 8) | full[k + 7];
            entries.Add(new Jet3Entry(full.Take(k).ToArray(), row, sub));
            start = bit;
        }
        return (leaf, ByteUtil.GetInt(page, 12), page[21], entries);
    }

    /// <summary>Every leaf entry of the index rooted at <paramref name="root"/>, in order, and how many levels it has.</summary>
    private static (List<Jet3Entry> Entries, int Levels) LeafEntries(PageFile file, int root)
    {
        var page = ReadJet3IndexPage(file, root);
        int levels = 1;
        Assert.Equal(page.IsLeaf ? 0 : page.Level, page.Level);
        while (!page.IsLeaf)
        {
            Assert.True(page.Level > 0, "A page above the leaves has a level.");
            page = ReadJet3IndexPage(file, page.Entries[0].SubPage);
            levels++;
        }

        var entries = new List<Jet3Entry>();
        while (true)
        {
            Assert.Equal(0, page.Level);
            entries.AddRange(page.Entries);
            if (page.Next <= 0) return (entries, levels);
            page = ReadJet3IndexPage(file, page.Next);
        }
    }

    /// <summary>Where each row of <paramref name="table"/> is, as a reading of all its pages finds them.</summary>
    private static HashSet<int> RowPointersOf(Database db, Table table)
    {
        var pointers = new HashSet<int>();
        foreach (int page in OwnedPages(db, table))
        {
            byte[] data = db.File.ReadPage(page);
            for (int r = 0; r < ByteUtil.GetShort(data, db.File.Format.OffsetDataNumRows); r++)
                if (DataRows.Read(db.File, data, r) is not null) pointers.Add(RowPointer.Pack(page, r));
        }
        return pointers;
    }

    /// <summary>
    /// Every index of every table - system tables too - of the corpus's nine Access 97 files, and of the one Jet
    /// 4.0 wrote, leads to every row a reading of the whole table finds: its leaves hold an entry for each row
    /// (fewer only where the index passes over nulls), and looking up each entry's key from the root - by each of
    /// the library's two walks of an index - comes to that entry's row. The keys are the index's own, read from
    /// its leaves, so this holds for the text indexes too, whose keys, in Access 97's sort order, this library
    /// does not make.
    /// <para>
    /// indexCodesV1997 and compIndexV1997 have pages above their
    /// leaves, none with a shared prefix. Read with the level for the high byte of the prefix's length, such a
    /// page had a prefix of 256 bytes: IndexReader, finding the page's first entry shorter than that, applied
    /// none, and read these pages rightly all the same; IndexWriter, which a primary key is looked up through,
    /// put the whole first entry before each of the others, and lost the second entry of the one page of
    /// compIndexV1997 that has two. indexCodesV1997 has a key whose rows run from one leaf into the next, where
    /// IndexReader did not follow them. A page with a prefix, and a third level, are in access97-jet40.mdb alone.
    /// </para>
    /// </summary>
    [Theory]
    [MemberData(nameof(Access97Files))]
    public void Every_index_of_an_Access_97_file_leads_to_every_row_of_its_table(string file)
    {
        using var db = Database.Open(PathOf(file));
        Assert.Equal(FileFormat.Access97, db.File.Format.Version);

        int indexes = 0, deep = 0, lookups = 0;
        foreach (string name in db.GetTableNames().Concat(db.GetSystemTableNames()))
        {
            var table = db.GetTable(name);
            if (table.Definition.HasUnreadIndexes) continue;
            var rows = RowPointersOf(db, table);
            foreach (var index in table.Indexes.Where(ix => ix.RootPageNumber > 0).GroupBy(ix => ix.RootPageNumber).Select(g => g.First()))
            {
                string where = $"{file}/{name}/{index.Name}";
                var (entries, levels) = LeafEntries(db.File, index.RootPageNumber);
                indexes++;
                if (levels > 1) deep++;

                Assert.True(entries.Select(e => e.RowPointer).Distinct().Count() == entries.Count, $"{where}: a row has two entries.");
                Assert.True(entries.All(e => rows.Contains(e.RowPointer)), $"{where}: an entry is for a row the table does not have.");
                if (!index.IgnoreNulls)
                    Assert.True(entries.Count == rows.Count, $"{where}: {entries.Count} entries for {rows.Count} rows.");

                var reader = new IndexReader(db.File, index);
                var writer = new IndexWriter(db.File, new PageAllocator(db.File));
                foreach (var entry in entries)
                {
                    Assert.True(writer.RowPointersForKey(index.RootPageNumber, entry.Key).Contains(entry.RowPointer),
                        $"{where}: the row at {entry.RowPointer:X8} is not found by its key {Convert.ToHexString(entry.Key)} (IndexWriter).");
                    Assert.True(reader.FindRowPointersForKey(entry.Key).Contains(entry.RowPointer),
                        $"{where}: the row at {entry.RowPointer:X8} is not found by its key {Convert.ToHexString(entry.Key)} (IndexReader).");
                    lookups++;
                }
            }
        }

        Assert.True(indexes > 0 && lookups > 0, $"{file}: {indexes} indexes, {lookups} lookups.");
        if (file is "indexCodesV1997.mdb" or "compIndexV1997.mdb" or FixtureName)
            Assert.True(deep > 0, $"{file}: no index has a page above its leaves.");
    }

    /// <summary>
    /// The same by value, where this library makes the keys: every index on Byte, Integer and Long columns, one
    /// or several, finds for each row's values the rows that hold them.
    /// </summary>
    [Theory]
    [MemberData(nameof(Access97Files))]
    public void Every_row_of_an_Access_97_file_is_found_by_its_values_through_its_numeric_indexes(string file)
    {
        using var db = Database.Open(PathOf(file));

        int lookups = 0;
        foreach (string name in db.GetTableNames())
        {
            var table = db.GetTable(name);
            var rows  = table.Rows.ToList();
            foreach (var index in table.Indexes)
            {
                if (index.RootPageNumber <= 0 || !index.Columns.All(c => c.Column.DataType is DataType.Byte or DataType.Int16 or DataType.Int32)) continue;
                var reader = new IndexReader(db.File, index);
                Assert.True(reader.CanResolveKey);

                foreach (var row in rows)
                {
                    object?[] keys = index.Columns.Select(c => Value(row, c)).ToArray();
                    // A null has an entry too, but is not a key a caller asks for: IndexKeys.CanSearch says which are.
                    if (keys.Any(key => key is null) || !IndexKeys.CanSearch(index.Columns, keys)) continue;

                    int same = rows.Count(other => index.Columns.All(c => Equals(Value(other, c), Value(row, c))));
                    var found = reader.FindRowPointersForEntry(keys).ToList();
                    Assert.True(same == found.Count,
                        $"{file}/{name}/{index.Name}: {same} rows hold ({string.Join(", ", keys)}); {found.Count} found.");
                    foreach (int pointer in found)
                        Assert.All(index.Columns, c => Assert.Equal(Value(row, c), Value(RowAt(table, pointer), c)));
                    lookups++;
                }
            }
        }

        if (file is "indexCodesV1997.mdb" or "compIndexV1997.mdb" or FixtureName)
            Assert.True(lookups > 0, $"{file}: no row was looked up through an index.");
    }

    // A row holds nothing for a column that is null in it.
    private static object? Value(Row row, IndexColumn column) => row.TryGetValue(column.Column.Name, out var value) ? value : null;

    private static Row RowAt(Table table, int rowPointer)
        => table.ReadRowAt(rowPointer, table.Columns) ?? throw new InvalidDataException($"No row at {rowPointer:X8}.");

    // ── Text in another code page (#154) ─────────────────────────────────────

    // Assets/access97-cp1251.mdb, access97-cp932.mdb and access97-cp1251-password.mdb were made by Jet 4.0 (32-bit DAO
    // 3.6) in a process whose code page was 1251 or 932, and each .tsv beside them is what that DAO read of the file
    // with that code page and with 1252, every line led by the code page (tools/access97-code-page-fixture.ps1). Jet
    // keeps and reads the text in the process's code page, whatever the file's header says: the first two say General
    // and code page 1252. Assets/access97-cp936.mdb, access97-cp1250.mdb, access97-cp1253.mdb, access97-cp1258.mdb and
    // access97-cp932-password.mdb were made the same way by ACE 12 (32-bit DAO 12), of the files the script made in each
    // of Windows' other ANSI code pages: those were all read here as DAO read them, and these are kept, one of each kind.
    // Jet 4.0's DAO is erratic with 936, 949 and 950 and with access97-cp932-password.mdb: on any run it may fail to
    // make a file ("Not a valid password"), make one it cannot then read, or make and read it whole, its readings then
    // ACE 12's. In eight runs it read 949's whole twice and no 936 or 950 file whole; it made cp932-password six times
    // without listing its tables in a process of code page 1252 ("could not find the object '•\'": the table's name,
    // bytes 95 5C, read as 1252), which ACE 12 lists, and twice did not make it.

    /// <summary>The lines DAO read of the fixture with <paramref name="codePage"/>, each without the code page that leads it.</summary>
    private static List<string[]> AsDaoRead(string fixture, int codePage)
        => File.ReadAllLines(Asset($"access97-{fixture}.tsv"), System.Text.Encoding.UTF8)
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('\t'))
            .Where(cells => cells[0] == codePage.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Select(cells => cells.Skip(1).ToArray())
            .ToList();

    /// <summary>The fixture, opened with its text in <paramref name="codePage"/>: for 1252, with nothing set.</summary>
    private static Database OpenInCodePage(string fixture, int codePage, string? password = null)
        => Database.Open(Asset($"access97-{fixture}.mdb"),
                         new DatabaseOpenOptions { Access97CodePage = codePage == 1252 ? null : codePage, Password = password });

    public static TheoryData<string, int> CodePageReadings()
    {
        var readings = new TheoryData<string, int>
        {
            { "cp1251-password", 1251 }, { "cp1251-password", 1252 }, { "cp932-password", 932 }, { "cp932-password", 1252 },
        };
        foreach (int codePage in OtherCodePages)
        {
            readings.Add($"cp{codePage}", codePage);
            readings.Add($"cp{codePage}", 1252);
        }
        return readings;
    }

    // The code pages of a fixture with a table of nine values and a text index: two bytes a character (932, 936), one
    // (1250, 1251, 1253), and one with combining marks (1258).
    private static readonly int[] OtherCodePages = { 932, 936, 1250, 1251, 1253, 1258 };

    /// <summary>
    /// The names of the table, its columns and its indexes, and every row's text, are what DAO read with the code page
    /// the file is opened in; and the table is found by the names DAO found it by. Opened with nothing set, a file
    /// written in another code page reads as Access reads it on a machine of code page 1252.
    /// </summary>
    [Theory]
    [MemberData(nameof(CodePageReadings))]
    public void Text_of_an_Access_97_file_reads_in_the_code_page_it_is_opened_in_as_DAO_reads_it_with_that_code_page(string fixture, int codePage)
    {
        var dao = AsDaoRead(fixture, codePage);
        string? password = dao.FirstOrDefault(line => line[0] == "password" && line[2] == "opens")?[1];
        using var db = OpenInCodePage(fixture, codePage, password);

        string name = Assert.Single(dao, line => line[0] == "table")[1];
        Assert.Equal(new[] { name }, db.GetTableNames());
        var table = db.GetTable(name);
        Assert.Equal(dao.Where(line => line[0] == "column").Select(line => line[2]).OrderBy(n => n, StringComparer.Ordinal),
                     table.Columns.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(dao.Where(line => line[0] == "index").Select(line => line[2] + ":" + line[3]).OrderBy(n => n, StringComparer.Ordinal),
                     table.Indexes.Select(ix => ix.Name + ":" + string.Join(",", ix.Columns.Select(c => c.Column.Name))).OrderBy(n => n, StringComparer.Ordinal));

        var text = table.Columns.Single(c => c.DataType == DataType.Text);
        Assert.Equal(codePage, text.SortOrder.CodePage);
        Assert.Equal(dao.Where(line => line[0] == "row").Select(line => line[1] + "=" + line[2]),
                     table.Rows.Select(row => Convert.ToInt32(row["Id"]) + "=" + ((string?)row[text.Name] ?? "\\N")));

        foreach (var line in dao.Where(line => line[0] == "tabledef"))
        {
            bool found = db.TryGetTable(line[1], out var byName);
            Assert.True(found == (line[2] != "-"), $"'{line[1]}': DAO found {line[2]}, this library {(found ? byName!.Name : "nothing")}.");
            if (found) Assert.Equal(line[2], byName!.Name);
        }
    }

    /// <summary>
    /// A table, a column and an index of an Access 97 file are found by the names DAO finds them by, in the code page
    /// the file is opened in (#176). Assets/access97-names.mdb holds, for each of code pages 1252, 1253, 1251, 1250 and
    /// 1257, tables named in it, each with a column and an index of its name; its .tsv is what Jet 4.0's and ACE 12's DAO
    /// found each by, in a process of that code page, through TableDefs, Fields and Indexes and through SQL
    /// (tools/access97-name-lookup.ps1). An object is found here by a name when DAO found it by that name either way.
    /// Its collections take a table's name as one with its other case in the code page - Πόλεις with ΠΌΛΕΙς, Чай with
    /// чай, which Access 97's keys of their bytes keep apart - and a column's or an index's by General - Legacy's keys
    /// too, Æra with AEra; its SQL takes a table's name as one with another of the same key, Straße with STRASSE, a-b
    /// with a–b. Neither takes a letter as one with its unaccented letter, nor a column's a-b with a–b, nor a column's "a b"
    /// with "a" and a no-break space and "b".
    /// </summary>
    [Theory]
    [InlineData(1252, 90)]
    [InlineData(1253, 129)]
    [InlineData(1251, 75)]
    [InlineData(1250, 57)]
    [InlineData(1257, 48)]
    [InlineData(1256, 21)]
    [InlineData(1254, 24)]
    public void A_name_of_an_Access_97_file_finds_what_DAO_finds_by_it(int codePage, int asked)
    {
        var dao = File.ReadAllLines(Asset("access97-names.tsv"), System.Text.Encoding.UTF8)
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('\t'))
            .Where(line => line[0] == codePage.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        using var db = Database.Open(Asset("access97-names.mdb"),
                                     new DatabaseOpenOptions { Access97CodePage = codePage == 1252 ? null : codePage });
        var codePageText = System.Text.Encoding.GetEncoding(codePage, System.Text.EncoderFallback.ExceptionFallback, System.Text.DecoderFallback.ExceptionFallback);
        bool InCodePage(string name)
        {
            try { return codePageText.GetString(codePageText.GetBytes(name)) == name; }
            catch (System.Text.EncoderFallbackException) { return false; }
        }
        var wrong = new List<string>();
        int lookups = 0;
        foreach (var group in dao.GroupBy(line => (Kind: line[2].Replace("sql-", ""), Name: Unescape(line[3]), Asked: Unescape(line[4]))))
        {
            // The name TableDefs, Fields or Indexes found, by either engine; for a table that TableDefs did not find,
            // the table itself where SQL found it, unless the name asked has a character the code page has not, which
            // SQL found by what Windows' best fit made of it.
            string? byCollection = group.Where(line => !line[2].StartsWith("sql-", StringComparison.Ordinal) && line[5] != "-")
                                        .Select(line => Unescape(line[5])).Distinct().SingleOrDefault();
            bool bySql = group.Any(line => line[2] == "sql-table" && line[5] != "-") && InCodePage(group.Key.Asked);
            string? expected = byCollection ?? (group.Key.Kind == "table" && bySql ? group.Key.Name : null);
            var table = db.GetTable(group.Key.Name);
            string? found = group.Key.Kind switch
            {
                "table"  => db.TryGetTable(group.Key.Asked, out var byName) ? byName.Name : null,
                "column" => table.Definition.FindColumn(group.Key.Asked)?.Name,
                _        => table.Definition.FindIndex(group.Key.Asked)?.Name,
            };
            if (found != expected)
                wrong.Add($"{group.Key.Kind} '{group.Key.Name}' by '{group.Key.Asked}': DAO finds {expected ?? "nothing"}, this library {found ?? "nothing"}");
            lookups++;
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal(asked, lookups);
    }

    /// <summary>
    /// Jet keys an Access 97 file's text in General by its bytes, whatever its code page: every entry of the text
    /// index is the key this library makes of its row's value in the code page the file is opened in, and a value is
    /// found through the index as DAO's Seek found it with that code page - Cyrillic in either case with code page
    /// 1251, whose two cases have the bytes of the two cases of Latin-1's letters, and only as it is with 932, whose
    /// two bytes a letter do not. A value with a character the code page has not is not looked for, where DAO looked
    /// for what Windows' best fit made of it.
    /// </summary>
    [Theory]
    [InlineData("cp1251", 1251, 9, 16)]
    [InlineData("cp1251", 1252, 9, 6)]
    [InlineData("cp932", 932, 9, 11)]
    [InlineData("cp932", 1252, 9, 4)]
    [InlineData("cp936", 936, 8, 13)]
    [InlineData("cp936", 1252, 9, 6)]
    [InlineData("cp1250", 1250, 9, 21)]
    [InlineData("cp1250", 1252, 9, 15)]
    [InlineData("cp1253", 1253, 9, 18)]
    [InlineData("cp1253", 1252, 9, 6)]
    [InlineData("cp1258", 1258, 9, 22)]
    [InlineData("cp1258", 1252, 9, 5)]
    public void Text_of_an_Access_97_file_is_found_through_its_index_as_DAO_found_it_with_the_code_page_it_is_opened_in(string fixture, int codePage, int compared, int looked)
    {
        var dao = AsDaoRead(fixture, codePage);
        using var db = OpenInCodePage(fixture, codePage);
        var table = db.GetTable(db.GetTableNames().Single());
        var index = table.Indexes.Single(ix => ix.Columns.Count == 1 && ix.Columns[0].Column.DataType == DataType.Text);
        var codes = TextIndexCodes.For(index.Columns[0].Column.SortOrder);
        Assert.NotNull(codes);
        Assert.Equal(codePage, codes!.CodePage);

        var writer = new IndexWriter(db.File, new PageAllocator(db.File));
        int entries = 0, keyed = 0;
        foreach (var (key, pointer) in writer.EntriesWithPrefix(index.RootPageNumber, Array.Empty<byte>()))
        {
            object?[] values = { Value(RowAt(table, pointer), index.Columns[0]) };
            entries++;
            // A value whose key is not made: in 936, 949 and 950, one with ?, which those code pages also read two bytes
            // they have no character for as (A_character_of_more_than_one_form_of_bytes_is_not_searched_through_an_Access_97_index).
            // DAO wrote "naïve" as "na?ve" in 936. How many are keyed is pinned, so that a
            // change that made fewer keys would not pass by comparing fewer.
            if (!IndexKeys.CanEncode(index.Columns[0].Column, values[0])) continue;
            Assert.Equal(Convert.ToHexString(key), Convert.ToHexString(IndexKeys.Encode(index.Columns, values)));
            keyed++;
        }
        Assert.Equal(9, entries);
        Assert.Equal(compared, keyed);

        var reader = new IndexReader(db.File, index);
        int lookups = 0;
        foreach (var line in dao.Where(line => line[0] == "seek"))
        {
            object?[] asked = { line[1] };
            if (!IndexKeys.CanSearch(index.Columns, asked))
            {
                Assert.False(codes.CanEncode(line[1]), $"'{line[1]}' is not looked for, and its code page has every character of it.");
                continue;
            }
            // No two rows of a fixture have one key, so DAO's Seek, which gives the first row of a key, names them all.
            var ids = reader.FindRowPointersForEntry(asked).Select(p => Convert.ToInt32(RowAt(table, p)["Id"])).ToList();
            var expected = line[2] == "-" ? new List<int>() : new List<int> { int.Parse(line[2], System.Globalization.CultureInfo.InvariantCulture) };
            Assert.True(expected.SequenceEqual(ids), $"'{line[1]}': DAO found {line[2]}, this library {string.Join(", ", ids)}.");
            lookups++;
        }
        Assert.Equal(looked, lookups);
    }

    /// <summary>
    /// A database password is converted to the code page the file is opened in before it is compared, as Jet converts
    /// it to the machine's: the password set as "Пароль1" with code page 1251 opens the file with that code page, and
    /// with 1252 the password "Ïàðîëü1", which has its bytes there, does.
    /// </summary>
    [Theory]
    [InlineData("cp1251-password", 1251, 4)]
    [InlineData("cp1251-password", 1252, 4)]
    [InlineData("cp932-password", 932, 6)]
    [InlineData("cp932-password", 1252, 6)]
    public void A_database_password_of_an_Access_97_file_opens_it_as_DAO_opened_it_with_the_code_page_it_is_opened_in(string fixture, int codePage, int tries)
    {
        var tried = AsDaoRead(fixture, codePage).Where(line => line[0] == "password").ToList();
        Assert.Equal(tries, tried.Count);
        foreach (var line in tried)
        {
            if (line[2] == "opens")
                OpenInCodePage(fixture, codePage, line[1]).Dispose();
            else
                Assert.Throws<System.Security.Authentication.InvalidCredentialException>(() => OpenInCodePage(fixture, codePage, line[1]));
        }
    }

    /// <summary>
    /// A password of 20 bytes in a code page of two bytes a character fills the header's 20, with no zero after them:
    /// set as パスワードパスワード with code page 932, it opens the file with that password and no other - not with its
    /// first eight characters, nor with a character more, as DAO's did not - and it reads back whole.
    /// </summary>
    [Fact]
    public void A_double_byte_password_that_fills_an_Access_97_header_is_read_whole()
    {
        using var db = OpenInCodePage("cp932-password", 932, "パスワードパスワード");
        byte[] header = File.ReadAllBytes(Asset("access97-cp932-password.mdb")).Take(db.File.Format.PageSize).ToArray();
        Assert.Equal("パスワードパスワード", HeaderMask.DatabasePassword(header, db.File.Format));
    }

    [Fact]
    public void The_code_page_1252_named_reads_as_nothing_set_does()
    {
        using var named = Database.Open(Asset("access97-cp1251.mdb"), new DatabaseOpenOptions { Access97CodePage = 1252 });
        using var unset = Database.Open(Asset("access97-cp1251.mdb"));
        Assert.Same(JetFormat.Jet3, named.File.Format);
        Assert.Equal(unset.GetTableNames(), named.GetTableNames());
        string name = unset.GetTableNames().Single();
        Assert.Equal(unset.GetTable(name).Rows.Select(Cells), named.GetTable(name).Rows.Select(Cells));

        static string Cells(Row row) => string.Join("|", row.Select(cell => cell.Key + "=" + cell.Value));
    }

    /// <summary>
    /// A code page that is not one of Windows' ANSI code pages, which are the ones Jet keeps Access 97 text in, is
    /// refused before the file is opened, whatever its format: Unicode's encodings (with UTF-8 for its code page DAO 3.6
    /// makes no Access 97 file), EBCDIC (37 did not read the catalog), ASCII, ISO-2022 and GB 18030 (20127 and 50220
    /// gave wrong answers through an index), a DOS code page, and numbers that are no code page. A file of a later
    /// format, whose text is Unicode, is read as it is whatever code page is named.
    /// </summary>
    [Theory]
    [InlineData(37)]
    [InlineData(437)]
    [InlineData(850)]
    [InlineData(20127)]
    [InlineData(28591)]
    [InlineData(50220)]
    [InlineData(54936)]
    [InlineData(65001)]
    [InlineData(65000)]
    [InlineData(1200)]
    [InlineData(1201)]
    [InlineData(12000)]
    [InlineData(12001)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(99999)]
    public void A_code_page_no_Access_97_text_is_kept_in_is_refused_before_the_file_is_opened(int codePage)
    {
        foreach (string path in new[] { Asset("access97-cp1251.mdb"), TestCorpus.File("V2003", "queryV2003.mdb")! })
        {
            var refused = Assert.Throws<ArgumentException>(() => Database.Open(path, new DatabaseOpenOptions { Access97CodePage = codePage, ReadOnly = true }));
            Assert.Contains(nameof(DatabaseOpenOptions.Access97CodePage), refused.Message);
        }
    }

    [Fact]
    public void A_file_of_a_later_format_reads_the_same_whatever_code_page_is_named()
    {
        string path = TestCorpus.File("V2003", "queryV2003.mdb")!;
        using var unset = Database.Open(path, new DatabaseOpenOptions { ReadOnly = true });
        using var named = Database.Open(path, new DatabaseOpenOptions { ReadOnly = true, Access97CodePage = 1251 });
        Assert.Same(unset.File.Format, named.File.Format);
        Assert.Equal(unset.GetTableNames(), named.GetTableNames());
    }

    /// <summary>Every one of Windows' ANSI code pages is taken, and the file opens and its names read.</summary>
    [Theory]
    [InlineData(874)]
    [InlineData(932)]
    [InlineData(936)]
    [InlineData(949)]
    [InlineData(950)]
    [InlineData(1250)]
    [InlineData(1251)]
    [InlineData(1252)]
    [InlineData(1253)]
    [InlineData(1254)]
    [InlineData(1255)]
    [InlineData(1256)]
    [InlineData(1257)]
    [InlineData(1258)]
    public void Every_Windows_ANSI_code_page_is_taken(int codePage)
    {
        using var db = Database.Open(Asset("access97-cp1251.mdb"), new DatabaseOpenOptions { Access97CodePage = codePage });
        Assert.Single(db.GetTableNames());
        Assert.Equal(9, db.GetTable(db.GetTableNames().Single()).Rows.Count());
    }

    /// <summary>
    /// Code page 932 reads some characters from more than one form of bytes - ≒ from 87 90 and from 81 E0, ⅰ from EE EF
    /// and FA 40, Ⅰ from FA 4A and 87 54 - and Jet keys the bytes a value was stored with, which differ between the
    /// forms. Which form a stored value has, its character does not say, so a value with such a character is not
    /// searched through an index: it is looked for by reading the table, as one with a character the code page lacks.
    /// </summary>
    [Fact]
    public void A_character_of_more_than_one_form_of_bytes_is_not_searched_through_an_Access_97_index()
    {
        var cp932 = System.Text.Encoding.GetEncoding(932);
        var w1252 = JetFormat.Jet3.TextEncoding;
        foreach (var (c, first, second) in new[] { ('≒', new byte[] { 0x87, 0x90 }, new byte[] { 0x81, 0xE0 }),
                                                  ('ⅰ', new byte[] { 0xEE, 0xEF }, new byte[] { 0xFA, 0x40 }),
                                                  ('Ⅰ', new byte[] { 0xFA, 0x4A }, new byte[] { 0x87, 0x54 }) })
        {
            Assert.Equal(c.ToString(), cp932.GetString(first));
            Assert.Equal(c.ToString(), cp932.GetString(second));
            // The two forms have keys of their own: neither is the key of the character.
            Assert.NotEqual(Convert.ToHexString(TextIndexCodes.Access97.Encode(w1252.GetString(first), ascending: true)),
                            Convert.ToHexString(TextIndexCodes.Access97.Encode(w1252.GetString(second), ascending: true)));
            Assert.Contains(c, TextIndexCodes.CharactersOfManyForms(cp932));
        }

        var codes = TextIndexCodes.Access97In(932);
        foreach (string value in new[] { "≒", "x≒", "ⅰ", "Ⅰ" })
        {
            Assert.False(codes.CanEncode(value));
            Assert.Contains("more than one form", Assert.Throws<NotSupportedException>(() => codes.Encode(value, ascending: true)).Message);
        }
        Assert.True(codes.CanEncode("東京"));

        // How many, as .NET reads each code page, the same on every target: in 932, 397 with ・, which 932 reads any two
        // bytes it has no character for as; in 936 and 949 ?, for the same reason; in 950 ? and ten more.
        Assert.Equal(397, TextIndexCodes.CharactersOfManyForms(cp932).Count);
        Assert.Contains('・', TextIndexCodes.CharactersOfManyForms(cp932));
        foreach (var (codePage, count) in new[] { (936, 1), (949, 1), (950, 11) })
        {
            var forms = TextIndexCodes.CharactersOfManyForms(System.Text.Encoding.GetEncoding(codePage));
            Assert.Equal(count, forms.Count);
            Assert.Contains('?', forms);
        }

        using var db = OpenInCodePage("cp932", 932);
        var table = db.GetTable(db.GetTableNames().Single());
        var index = table.Indexes.Single(ix => ix.Columns.Count == 1 && ix.Columns[0].Column.DataType == DataType.Text);
        Assert.False(IndexKeys.CanSearch(index.Columns, new object?[] { "≒" }));
        Assert.True(IndexKeys.CanSearch(index.Columns, new object?[] { "東京" }));
    }

    /// <summary>
    /// A caller's lookup finds a row of an Access 97 file by text as DAO's Seek found it, through an index cursor and a
    /// table cursor alike: МОСКВА finds Москва with code page 1251, whose two cases of a letter mostly have the bytes of
    /// the two cases of a letter of code page 1252, and ЁЛКИ finds Ёлки but ёлки does not, whose Ё and ё have the bytes
    /// of ¨ and ¸. With 932, whose two bytes a letter do not, МОСКВА does not find Москва. A value with a character the
    /// code page has not is not looked for, where DAO looked for what Windows' best fit made of it.
    /// </summary>
    [Theory]
    [InlineData("cp1251", 1251, 16)]
    [InlineData("cp1251", 1252, 6)]
    [InlineData("cp932", 932, 11)]
    [InlineData("cp932", 1252, 4)]
    [InlineData("cp936", 936, 13)]
    [InlineData("cp936", 1252, 6)]
    [InlineData("cp1250", 1250, 21)]
    [InlineData("cp1250", 1252, 15)]
    [InlineData("cp1253", 1253, 18)]
    [InlineData("cp1253", 1252, 6)]
    [InlineData("cp1258", 1258, 22)]
    [InlineData("cp1258", 1252, 5)]
    public void A_lookup_in_an_Access_97_file_finds_the_row_DAOs_Seek_found(string fixture, int codePage, int looked)
    {
        using var db = OpenInCodePage(fixture, codePage);
        var table = db.GetTable(db.GetTableNames().Single());
        var index = table.Indexes.Single(ix => ix.Columns.Count == 1 && ix.Columns[0].Column.DataType == DataType.Text);
        var column = index.Columns[0].Column;
        var codes = TextIndexCodes.For(column.SortOrder)!;
        int lookups = 0;
        foreach (var line in AsDaoRead(fixture, codePage).Where(line => line[0] == "seek"))
        {
            if (!codes.CanEncode(line[1])) continue;
            string expected = line[2];
            Assert.Equal(expected, IdOf(table.CreateIndexCursor(index.Name).FindRowByKey(line[1])));
            Assert.Equal(expected, IdOf(table.CreateCursor().FindRow(column.Name, line[1])));
            lookups++;
        }
        Assert.Equal(looked, lookups);

        static string IdOf(Row? row) => row is null ? "-" : Convert.ToInt32(row["Id"]).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Two values of an Access 97 Text column are one when their keys in Access 97's General order are one, as Jet's
    /// index takes them (#167). Assets/access97-cp1252-equality.mdb, access97-cp1251-equality.mdb and
    /// access97-cp932-equality.mdb were made by Jet 4.0 with those code pages, and each .tsv beside them is which rows
    /// DAO's Seek, an <c>=</c> on the indexed column and one on a column without an index found for a value, with Jet
    /// 4.0 and ACE 12 (tools/access97-text-equality.ps1): letters of either case, ß and ss, Æ and AE, ² and 2, a hyphen
    /// and a dash, ' and ’, a tab and a space, CR and LF, and trailing spaces, one; é and e, and with 1251 ч and Ч, two.
    /// A value longer than its column is compared as any other (#180): in the Text(5) and Text(2) columns of table S,
    /// 'pad' and three spaces is 'pad' and 'ssa' is 'ßa'; past 255 characters, which Jet 4.0's Seek refuses, ACE 12's
    /// compares the whole value. Every row Seek finds first an index cursor finds, and a table cursor too, on the
    /// indexed column and on the same values in a column without an index, with the rest of the rows of that key:
    /// those the <c>=</c> on the indexed column finds, or where that answers otherwise than Seek - for a value of more
    /// than 255 characters, or of 255 bytes in code page 932 - those the <c>=</c> without an index finds.
    /// </summary>
    [Theory]
    [InlineData("cp1252", 1252, 178)]
    [InlineData("cp1251", 1251, 34)]
    [InlineData("cp932", 932, 32)]
    public void A_lookup_in_an_Access_97_file_finds_the_rows_Jets_index_finds(string fixture, int codePage, int looked)
    {
        var lines = File.ReadAllLines(Asset($"access97-{fixture}-equality.tsv"), System.Text.Encoding.UTF8)
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('\t'))
            .ToList();
        using var db = Database.Open(Asset($"access97-{fixture}-equality.mdb"),
                                     new DatabaseOpenOptions { Access97CodePage = codePage == 1252 ? null : codePage });
        Assert.Equal(lines.Where(line => line[0] == "DAO.DBEngine.36" && line[1] == "row").Select(line => line[2] + "=" + Unescape(line[3])),
                     db.GetTable("T").Rows.Select(row => Convert.ToInt32(row["Id"]) + "=" + (string)row["Keyed"]!));

        int lookups = 0;
        foreach (var line in lines.Where(line => line[1].StartsWith("indexed", StringComparison.Ordinal)))
        {
            // "indexed" asks T's Text(255) columns; "indexed5" and "indexed2" asks S's Text(5) and Text(2).
            string size = line[1].Substring("indexed".Length);
            var table = db.GetTable(size.Length == 0 ? "T" : "S");
            string asked = Unescape(line[2]);
            string Found(string kind) => lines.Single(other => other[0] == line[0] && other[1] == kind + size && other[2] == line[2])[3];
            string sought = Found("seek");
            if (sought.StartsWith("error: ", StringComparison.Ordinal))
            {
                // Jet 4.0's Seek refuses a value of more than 255 characters, which ACE 12's answers.
                Assert.True(line[0] == "DAO.DBEngine.36" && asked.Length > 255, $"'{line[2]}': {line[0]}'s Seek failed: {sought}");
                continue;
            }
            string expected = sought == First(line[3]) ? line[3] : Found("scan");
            Assert.Equal(sought, First(expected));

            Assert.True(expected == Ids(table.CreateIndexCursor("ByKeyed" + size).FindRowsByKey(asked)), $"'{line[2]}' through the index: {line[0]} found {expected}.");
            foreach (string column in new[] { "Keyed" + size, "Plain" + size })
            {
                var cursor = table.CreateCursor();
                Assert.True(expected == Ids(All(cursor, column, asked)), $"'{line[2]}' in {column} by a table cursor: {line[0]} found {expected}.");
            }
            lookups++;
        }
        Assert.Equal(looked, lookups);

        static string First(string ids) => ids.Split(',')[0];

        static string Ids(IEnumerable<Row> rows)
        {
            var ids = rows.Select(row => Convert.ToInt32(row["Id"])).OrderBy(id => id).ToList();
            return ids.Count == 0 ? "-" : string.Join(",", ids);
        }

        static IEnumerable<Row> All(Cursor cursor, string column, string value)
        {
            for (var row = cursor.FindRow(column, value); row is not null; row = cursor.FindNextRow(column, value))
                yield return row;
        }
    }

    /// <summary>
    /// A value longer than an Access 97 Text column holds is compared by its key as any other (#180): Jet 4.0 and ACE
    /// 12 found the Text(5) column's 'pad' by 'PAD' and three spaces, and the Text(2) column's 'ßa' by 'SSA', through
    /// Seek and both forms of <c>=</c>; and ACE 12's Seek found row 16 of table T, 254 of A then x, by that value and
    /// three spaces, and nothing by it and 'zzz' (tools/access97-text-equality.ps1).
    /// </summary>
    [Fact]
    public void A_value_longer_than_an_Access_97_Text_column_holds_is_found_by_its_key()
    {
        using var db = Database.Open(Asset("access97-cp1252-equality.mdb"));
        var shortColumns = db.GetTable("S");
        foreach (var (size, asked, id) in new[] { ("5", "PAD   ", 1), ("2", "SSA", 3), ("2", "aeb", 4) })
        {
            Assert.Equal(id, Convert.ToInt32(Assert.Single(shortColumns.CreateIndexCursor("ByKeyed" + size).FindRowsByKey(asked))["Id"]));
            Assert.Equal(id, Convert.ToInt32(shortColumns.CreateCursor().FindRow("Plain" + size, asked)!["Id"]));
        }

        var table = db.GetTable("T");
        string stored = new string('A', 254) + "x";
        Assert.Equal(16, Convert.ToInt32(Assert.Single(table.CreateIndexCursor("ByKeyed").FindRowsByKey(stored + "   "))["Id"]));
        Assert.Equal(16, Convert.ToInt32(table.CreateCursor().FindRow("Plain", stored + "   ")!["Id"]));
        Assert.Empty(table.CreateIndexCursor("ByKeyed").FindRowsByKey(stored + "zzz"));
        Assert.Null(table.CreateCursor().FindRow("Plain", stored + "zzz"));
    }

    /// <summary>
    /// A value of an Access 97 file read in code page 932 that ends in a lead byte with no byte after it - here, the
    /// 'abcdé' of a Text(5) column of a file made with 1252, whose é is such a byte in 932 - reads with ・ (U+30FB) in
    /// place of that byte, which is two bytes in 932, and is still found by the text it reads as (#180).
    /// </summary>
    [Fact]
    public void A_value_that_ends_in_a_lone_lead_byte_is_found_by_what_it_reads_as()
    {
        using var db = Database.Open(Asset("access97-cp1252-equality.mdb"), new DatabaseOpenOptions { Access97CodePage = 932 });
        var table = db.GetTable("S");
        string read = (string)table.Rows.Single(row => Convert.ToInt32(row["Id"]) == 5)["Keyed5"]!;
        Assert.Equal("abcd・", read);
        Assert.Equal(5, Convert.ToInt32(table.CreateCursor().FindRow("Keyed5", read)!["Id"]));
        Assert.Equal(5, Convert.ToInt32(table.CreateCursor().FindRow("Plain5", read)!["Id"]));
        Assert.Equal(5, Convert.ToInt32(table.CreateIndexCursor("ByKeyed5").FindRow("Keyed5", read)!["Id"]));
    }

    /// <summary>
    /// A Memo column of an Access 97 file is matched as the same text, letter case and all, where a Text column is
    /// matched by its key: the equality of a Memo was not measured. The first value of a Memo column of the corpus's
    /// Access 97 files whose upper case is another text of the same key is found by itself and not by its upper case.
    /// </summary>
    [Fact]
    public void A_Memo_column_of_an_Access_97_file_is_matched_as_the_same_text()
    {
        foreach (string path in TestCorpus.Files("*.mdb", "V1997"))
        {
            using var db = Database.Open(path);
            foreach (string name in db.GetTableNames())
            {
                var table = db.GetTable(name);
                foreach (var memo in table.Columns.Where(c => c.DataType == DataType.Memo))
                {
                    if (TextIndexCodes.For(memo.SortOrder) is not { IsAccess97: true } codes) continue;
                    var values = table.Rows.Select(row => row.TryGetValue(memo.Name, out var v) ? v as string : null)
                                           .OfType<string>().ToList();
                    foreach (string value in values)
                    {
                        string upper = value.ToUpperInvariant();
                        if (upper == value || values.Contains(upper) || !codes.CanEncode(value) || !codes.CanEncode(upper)
                            || !codes.Encode(value, ascending: true).AsSpan().SequenceEqual(codes.Encode(upper, ascending: true)))
                            continue;
                        Assert.NotNull(table.CreateCursor().FindRow(memo.Name, value));
                        Assert.Null(table.CreateCursor().FindRow(memo.Name, upper));
                        return;
                    }
                }
            }
        }
        Assert.Fail("No Memo column of the corpus's Access 97 files has a value whose upper case is another text of its key.");
    }

    // A value as tools/access97-text-equality.ps1 writes it: \r, \n, \t and \uXXXX for the characters outside ASCII.
    private static string Unescape(string written)
    {
        var text = new System.Text.StringBuilder(written.Length);
        for (int i = 0; i < written.Length; i++)
        {
            if (written[i] != '\\') { text.Append(written[i]); continue; }
            char kind = written[++i];
            if (kind == 'u')
            {
                text.Append((char)Convert.ToInt32(written.Substring(i + 1, 4), 16));
                i += 4;
            }
            else text.Append(kind switch { 'r' => '\r', 'n' => '\n', 't' => '\t', _ => throw new FormatException(written) });
        }
        return text.ToString();
    }
}
