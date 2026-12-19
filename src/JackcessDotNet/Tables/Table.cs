using JackcessDotNet.Diagnostics;
using JackcessDotNet.Util;

namespace JackcessDotNet;

/// <summary>
/// A table of an open database: its columns and indexes, its rows to read, and the operations that insert,
/// update and delete them. Got from <see cref="Database.GetTable"/> or
/// <see cref="Database.CreateTable(string, IEnumerable{ColumnDefinition}, string[])"/>; a
/// table is one object for as long as its database is open.
/// </summary>
public sealed partial class Table
{
    private readonly PageFile       _file;
    private readonly PageAllocator  _allocator;
    private readonly DataPageWriter  _dataWriter;
    private readonly Database?       _owningDb;

    // The table as its definition was last read, and how many times the definition had been changed by then
    // (PageFile.DefinitionVersion). Everything below reaches these through the three properties after them, which
    // read the definition again once it has been changed - by this Table or by another open on the same table -
    // so that a row is never written by the columns, nor kept in the indexes, the table had before.
    private TableDefinition       _readDefinition = null!;
    private TableIndexes          _readIndexes = null!;
    private IReadOnlyList<Column> _readAutoNumberColumns = null!;
    private int                   _readAtVersion;

    private TableDefinition _definition { get { Refresh(); return _readDefinition; } }
    private TableIndexes    _indexes    { get { Refresh(); return _readIndexes; } }
    /// <summary>The AutoNumber columns, in column-number order: the order an insert fills them in.</summary>
    private IReadOnlyList<Column> _autoNumberColumns { get { Refresh(); return _readAutoNumberColumns; } }

    /// <param name="file">The file the table is in.</param>
    /// <param name="allocator">What appends pages to the file.</param>
    /// <param name="definition">The table's definition, as its definition page holds it.</param>
    /// <param name="owningDb">The database the table was opened from, which changes to its schema and properties go through.</param>
    /// <param name="properties">
    /// The table's properties and its columns', as the catalog has them; null to read them from the catalog when
    /// they are first asked for.
    /// </param>
    internal Table(PageFile file, PageAllocator allocator, TableDefinition definition,
                   Database? owningDb = null, PropertyMaps? properties = null)
    {
        _file        = file        ?? throw new ArgumentNullException(nameof(file));
        _allocator   = allocator   ?? throw new ArgumentNullException(nameof(allocator));
        _dataWriter  = new DataPageWriter(file, allocator);
        _owningDb    = owningDb;
        Use(definition ?? throw new ArgumentNullException(nameof(definition)), file.DefinitionVersion(definition.TdefPageNumber));

        if (properties is not null) _propertiesCache = Attach(properties);
    }

    private void Use(TableDefinition definition, int version)
    {
        _readDefinition = definition;
        _readIndexes    = new TableIndexes(_file, _allocator, definition);
        // A complex column (attachments, multi-value fields) carries the flag too: its number is the key of the
        // rows that hold its values, counted separately. Complex columns are not written, so it is left alone.
        _readAutoNumberColumns = definition.Columns
            .Where(c => c.IsAutoNumber && c.DataType != DataType.Complex)
            .OrderBy(c => c.Ordinal)
            .ToArray();
        _readAtVersion = version;
        _writability   = null;
        _rules         = null;
        // Each column reads its properties through its table.
        foreach (var column in definition.Columns) column.Owner = this;
    }

    // Set when the table has been dropped (Database.DropTable): there is nothing of it left to read.
    private bool _dropped;

    /// <summary>Marks the table as dropped: everything asked of it from then on is refused.</summary>
    internal void MarkDropped() => _dropped = true;

    /// <summary>Reads the definition again under the name the table has been given (Database.RenameTable).</summary>
    internal void Renamed(string name)
        => Use(Database.ReadDefinition(_file, name, _readDefinition.TdefPageNumber, _readDefinition.Names, _readDefinition.ReadsTextByContent), _file.DefinitionVersion(_readDefinition.TdefPageNumber));

    // Reads the definition again when it has been changed since it was read.
    private void Refresh()
    {
        if (_dropped)
            throw new InvalidOperationException($"Table '{_readDefinition.Name}' has been dropped from the database.");
        int version = _file.DefinitionVersion(_readDefinition.TdefPageNumber);
        if (version != _readAtVersion)
            Use(Database.ReadDefinition(_file, _readDefinition.Name, _readDefinition.TdefPageNumber, _readDefinition.Names, _readDefinition.ReadsTextByContent), version);
    }

    /// <summary>The table's definition, for tests that look at its pages.</summary>
    internal TableDefinition Definition => _definition;

    // ── Public properties ─────────────────────────────────────────────────────

    /// <summary>The table's name, as the database's catalog spells it.</summary>
    public string                Name    => _definition.Name;
    /// <summary>The table's columns, in the order of their positions in the table.</summary>
    public IReadOnlyList<Column> Columns => _definition.Columns;
    /// <summary>
    /// The table's indexes, its primary key among them, as the table's definition in the file lists them: what
    /// <see cref="CreateIndexCursor(string)"/> is given the name of.
    /// </summary>
    public IReadOnlyList<Index>  Indexes => _definition.Indexes;

    /// <summary>The number of rows in the table, as its definition counts them.</summary>
    public int RowCount => ByteUtil.GetInt(ReadDefinitionPage(), _file.Format.TdefOffsetNumRows);

    /// <summary>
    /// The last Long auto-number the table handed out, or was given: the next row inserted gets one more. It is
    /// kept in the table's definition, where Access keeps it, so it is the same number after the file is closed
    /// and opened again, and the one Access itself continues from. 0 for a table that has numbered no row.
    /// </summary>
    public int LastAutoNumber => ByteUtil.GetInt(ReadDefinitionPage(), _file.Format.TdefOffsetLastAutoNumber);

    /// <summary>
    /// Whether a row may bring its own value for an AutoNumber column of this table: <c>true</c> or <c>false</c>
    /// decides it for this table, <c>null</c> (the default) leaves it to
    /// <see cref="Database.AllowAutoNumberInsert"/>, where what each choice does is described.
    /// </summary>
    public bool? AllowAutoNumberInsert { get; set; }

    private bool AutoNumberInsertAllowed => AllowAutoNumberInsert ?? _owningDb?.AllowAutoNumberInsert ?? false;

    private byte[] ReadDefinitionPage() => _file.ReadPage(_definition.TdefPageNumber);

    /// <summary>
    /// Why the table takes no new row, whatever the row holds, or <c>null</c> when it takes rows: the message of
    /// the <see cref="NotSupportedException"/> that <see cref="Insert"/> and <see cref="Validate(Row)"/> throw for it,
    /// which they throw by asking this. The table has an index whose keys this library does not write as Access
    /// does, or indexes it did not read whole; an AutoNumber column that is neither Long nor Guid; or a definition
    /// rows cannot be written by - a calculated column, a complex column (an attachment, multi-value field or version
    /// history), columns whose names run past the definition's end, or two columns in one place. Such a table is
    /// still read.
    /// <para>
    /// A caller about to write to several tables can ask each first, and so write to none when one of them
    /// would refuse. Asking reads the table's definition as it was opened and changes nothing in the file. A table
    /// that takes rows can still refuse a row for what the row holds: <see cref="Validate(Row)"/> checks one.
    /// </para>
    /// </summary>
    public string? InsertRefusal
        => _file.ReadOnlyRefusal
        ?? _indexes.WhyNotKept()
        ?? WhyNotNumbered()
        ?? (_writability ??= new RowEncoder(_file.Format, _definition)).WhyNotWritable();

    // What says whether rows can be written by the table's definition, worked out once.
    private RowEncoder? _writability;

    /// <summary>The one refusal of a table that takes no row: what <see cref="InsertRefusal"/> answers, thrown.</summary>
    private void EnsureTakesRows()
    {
        if (InsertRefusal is { } why) throw new NotSupportedException(why);
    }

    /// <summary>Why the table's AutoNumber columns cannot be filled, or null when they can: only Int32 and Guid ones are.</summary>
    private string? WhyNotNumbered()
        => _autoNumberColumns.FirstOrDefault(c => c.DataType is not (DataType.Int32 or DataType.Guid)) is { } column
            ? $"{Name}.{column.Name} is an AutoNumber of type {column.DataType}; only Int32 (Long Integer) and Guid " +
              "AutoNumbers are generated. The table is left as it was."
            : null;

    /// <summary>
    /// Moves the Long auto-number counter up to <paramref name="value"/> when it is behind it, so no row numbered
    /// from now on is given a number up to it. An import calls it with the highest number its rows bring, before
    /// it writes any of them.
    /// </summary>
    internal void RaiseLastAutoNumber(int value)
    {
        _file.EnsureWritable();
        _dataWriter.RaiseLastAutoNumber(_definition.TdefPageNumber, value);
    }

    private PropertyMaps? _propertiesCache;

    /// <summary>
    /// The properties Access keeps for the table itself - its Description and the like - read from the catalog
    /// (MSysObjects) when the table is opened. Empty for a table Access keeps none for. A column's
    /// properties are the column's: <see cref="Column.Properties"/>. <see cref="PropertyMap.Set(string, object)"/>
    /// and <see cref="PropertyMap.Save"/> change them.
    /// </summary>
    public PropertyMap Properties => PropertyMaps.Default;

    /// <summary>The table's property maps: its own and one for each column that has properties.</summary>
    internal PropertyMaps PropertyMaps
    {
        get
        {
            if (_propertiesCache is not null) return _propertiesCache;
            var catalog = new SystemCatalog(_file);
            byte[]? bytes = catalog.GetPropertyBytesForObject(_readDefinition.TdefPageNumber);
            return _propertiesCache = Attach(PropertyMapReader.Read(bytes, _file.Format));
        }
    }

    // The table's maps are saved through its database, to the table's row of the catalog.
    private PropertyMaps Attach(PropertyMaps maps)
    {
        if (_owningDb is { } db)
        {
            int id = _readDefinition.TdefPageNumber;
            maps.Saver = saved => db.SaveProperties(saved, () => db.Catalog.FindObject(id), $"table '{Name}'");
        }
        return maps;
    }

    /// <summary>The properties of <paramref name="column"/>: the map the catalog has under its name, or an empty one.</summary>
    internal PropertyMap PropertiesOf(Column column) => PropertyMaps.GetOrAdd(column.Name, PropertyMap.ColumnType);

    // ── What a column's properties refuse a row for ──────────────────────────

    // The columns whose properties can refuse a row, worked out from the properties as they were at _rulesVersion.
    private List<(Column Column, bool IsRequired, bool RefusesZeroLength)>? _rules;
    private int _rulesVersion;

    /// <summary>
    /// The columns a row can be refused for, by Access's Required and Allow Zero Length properties. An
    /// AutoNumber column is not among them - Access gives every row its number - nor a Yes/No column for
    /// Required, since it always has a value.
    /// </summary>
    private List<(Column Column, bool IsRequired, bool RefusesZeroLength)> Rules
    {
        get
        {
            var definition = _definition;
            var maps       = PropertyMaps;
            if (_rules is not null && _rulesVersion == maps.Version) return _rules;

            var rules = new List<(Column, bool, bool)>();
            foreach (var column in definition.Columns)
            {
                if (column.IsAutoNumber || column.IsCalculated) continue;
                bool required    = column.IsRequired && column.DataType != DataType.Boolean;
                bool refusesNone = column.DataType is DataType.Text or DataType.Memo && !column.AllowZeroLength;
                if (required || refusesNone) rules.Add((column, required, refusesNone));
            }
            _rulesVersion = maps.Version;
            return _rules = rules;
        }
    }

    /// <summary>
    /// Refuses <paramref name="written"/> - a row as it will be written - for what Access refuses it for by a
    /// column's properties: no value in a required column, or a zero-length string in a Text or Memo column that
    /// does not allow one. Access checks every column of a row it adds, and of a row it updates only the columns
    /// the update gives a value: <paramref name="assignedOnly"/> says which. It does not look at a column's
    /// default value, and neither does this library fill one in.
    /// </summary>
    private void EnsureColumnRules(Row written, bool assignedOnly)
    {
        foreach (var (column, isRequired, refusesZeroLength) in Rules)
        {
            bool assigned = written.TryGetValue(column.Name, out var value);
            if (assignedOnly && !assigned) continue;

            if (value is null)
            {
                if (isRequired)
                    throw new ConstraintViolationException(
                        $"{Name}.{column.Name} is a required column (Access's Required property) and the row has no value in it. " +
                        "Nothing was written.");
                continue;
            }
            if (refusesZeroLength && (value as string ?? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))?.Length == 0)
                throw new ConstraintViolationException(
                    $"{Name}.{column.Name} does not take a zero-length string (Access's Allow Zero Length property). " +
                    "Nothing was written.");
        }
    }

    // ── Reading ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The table's rows, in the order they are stored, which for a table only added to is the order they were
    /// inserted in. Deleted rows are passed, and Memo and OLE values are read whole. Each row has an entry for
    /// every column of the table, in the table's column order: <c>null</c> for a column with no value.
    /// <para>
    /// The rows are read as they are enumerated, a page at a time, so a table of any size can be gone through
    /// without holding it all; <c>Rows.ToList()</c> gives a list. Each enumeration reads the table again from its
    /// first row. Insert, update or delete rows of the table while enumerating it and the rows still to come
    /// are those of the pages as they were listed, and of each page as it was when it was reached, without a row
    /// inserted since the enumeration began, whichever page it went to: take the list first. A database opened only
    /// to be read (<see cref="DatabaseOpenOptions.ReadOnly"/>), which another program may be writing to - unless it
    /// keeps writers out (<see cref="DatabaseOpenOptions.KeepWritersOut"/>) - reads each row from its page as the page
    /// is when the row is reached, and is not told of the rows that program inserts: one inserted where the
    /// enumeration has still to come, on a page it listed, is given.
    /// </para>
    /// </summary>
    public IEnumerable<Row> Rows
    {
        get
        {
            var definition = _definition;
            var format     = _file.Format;
            var lvalReader = definition.LvalColumnUmapPages.Count > 0
                ? new LvalReader(_file)
                : null;
            var decoder = new RowDecoder(format, definition.Columns, lvalReader);

            byte[] umapPage  = _file.ReadPage(definition.UmapPageNumber);
            var    ownedList = UsageMap.GetOwnedPages(umapPage, definition.OwnedPagesRow, format, _file);

            // Each page is read once, and its rows given from that reading - those it held when the pages were listed:
            // a row inserted since is not given, whichever page it goes to (TableScan). Unless another program may
            // write to the file meanwhile (#62), which tells the scan nothing: then each row after the page's first is
            // read from the page as it is when the row is reached, and a page that is no longer one of the table's
            // gives no more rows.
            bool shared = _file.SharedWithWriters;
            var scan = _file.TableScans.Begin(definition.TdefPageNumber);
            scan.Restart(ownedList);
            try
            {
                foreach (int pageNum in ownedList)
                {
                    byte[] dp       = _file.ReadPage(pageNum);
                    if (shared && !IsDataPageOf(dp, definition)) continue;
                    int    rowCount = scan.Slots(pageNum, ByteUtil.GetShort(dp, format.OffsetDataNumRows));

                    for (int r = 0; r < rowCount; r++)
                    {
                        if (r > 0 && shared)
                        {
                            dp = _file.ReadPage(pageNum);
                            if (!IsDataPageOf(dp, definition)) break;
                            rowCount = scan.Slots(pageNum, ByteUtil.GetShort(dp, format.OffsetDataNumRows));
                            if (r >= rowCount) break;
                        }
                        // Deleted rows are passed; an overflow row is read where its pointer leads.
                        if (DataRows.Read(_file, dp, r) is not { } rowBytes) continue;

                        // Every column has its entry, in the table's order: null for a column with no value - two
                        // columns whose names Access takes as one too, each by its own name.
                        var row = new Row(definition.Columns.Count, definition.Names);
                        foreach (var col in definition.Columns)
                            row.Put(col.Name, decoder.Decode(rowBytes, col));
                        // (A row past the 256th of its page has no address: Jet names a row on its page with one byte.)
                        if (r <= 0xFF) row.ReadFrom(this, RowPointer.Pack(pageNum, r));
                        yield return row;
                    }
                }
            }
            finally
            {
                _file.TableScans.End(definition.TdefPageNumber, scan);
            }
        }
    }

    // Whether a page is a data page of the table: what a page the table's usage map listed is no longer, when another
    // program has given it up since (Rows, beside a writer).
    private static bool IsDataPageOf(byte[] page, TableDefinition definition)
        => page[0] == JetFormat.PageTypeData && ByteUtil.GetInt(page, JetFormat.OffsetDataTdefPage) == definition.TdefPageNumber;

    /// <summary>
    /// Creates a cursor over the table's rows in the order they are stored, which can move both ways. For a
    /// plain read of every row, <see cref="Rows"/>.
    /// </summary>
    public Cursor CreateCursor() => new Cursor(this, _file, _definition);

    /// <summary>
    /// Creates a cursor over the table's rows in the order of its primary key, which finds rows through that
    /// key (<see cref="IndexCursor.FindRowByKey"/>, <see cref="IndexCursor.FindClosestRowByKey"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The table has no primary key.</exception>
    /// <exception cref="NotSupportedException">The primary key's index was not read from the table's definition.</exception>
    public IndexCursor CreateIndexCursor() => new IndexCursor(this, _file, _definition, PrimaryKeyIndex(), range: null);

    /// <summary>
    /// Creates a cursor over the rows of the table's primary key that are in <paramref name="range"/>, in the
    /// key's order.
    /// </summary>
    /// <param name="range">The keys the cursor's rows are between.</param>
    /// <exception cref="ArgumentNullException"><paramref name="range"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The start or end key of <paramref name="range"/> has no values, more values than the primary key has
    /// columns, or a value that is not one its column holds.
    /// </exception>
    /// <exception cref="InvalidOperationException">The table has no primary key.</exception>
    /// <exception cref="NotSupportedException">
    /// The start or end key of <paramref name="range"/> is one the library cannot look up through the index
    /// (<see cref="IndexCursor.FindClosestRowByKey"/> says when), or the primary key's index was not read from the
    /// table's definition.
    /// </exception>
    public IndexCursor CreateIndexCursor(IndexRange range)
        => new IndexCursor(this, _file, _definition, PrimaryKeyIndex(), range ?? throw new ArgumentNullException(nameof(range)));

    /// <summary>
    /// Creates a cursor over the table's rows in the order of the index named <paramref name="indexName"/>,
    /// whatever the case of its letters, which finds rows through that index. The name is an index's name
    /// (<see cref="Indexes"/>), not a column's: a primary key is asked for by its index's name, "PrimaryKey" in a
    /// table Access or this library made, or with <see cref="CreateIndexCursor()"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The table has no index of that name.</exception>
    /// <exception cref="NotSupportedException">The index was not read whole from the table's definition.</exception>
    public IndexCursor CreateIndexCursor(string indexName)
        => new IndexCursor(this, _file, _definition, IndexNamed(indexName), range: null);

    /// <summary>
    /// Creates a cursor over the rows of the index named <paramref name="indexName"/> that are in
    /// <paramref name="range"/>, in the index's order.
    /// </summary>
    /// <param name="indexName">The index's name, whatever the case of its letters.</param>
    /// <param name="range">The keys the cursor's rows are between.</param>
    /// <exception cref="ArgumentNullException"><paramref name="indexName"/> or <paramref name="range"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The table has no index of that name; or the start or end key of <paramref name="range"/> has no values,
    /// more values than the index has columns, or a value that is not one its column holds.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The start or end key of <paramref name="range"/> is one the library cannot look up through the index
    /// (<see cref="IndexCursor.FindClosestRowByKey"/> says when), or the index was not read whole from the table's
    /// definition.
    /// </exception>
    public IndexCursor CreateIndexCursor(string indexName, IndexRange range)
        => new IndexCursor(this, _file, _definition, IndexNamed(indexName), range ?? throw new ArgumentNullException(nameof(range)));

    // A name is an index's name and nothing else, as in Jackcess's Table.getIndex: not the name of a column the
    // primary key happens to be on, which another index may have for its own name.
    private Index IndexNamed(string indexName)
    {
        if (indexName is null) throw new ArgumentNullException(nameof(indexName));
        return _definition.FindIndex(indexName)
            ?? throw new ArgumentException($"Table '{Name}' has no index named '{indexName}'.", nameof(indexName));
    }

    private Index PrimaryKeyIndex()
        => _definition.Indexes.FirstOrDefault(ix => ix.IsPrimaryKey)
            ?? throw new InvalidOperationException(
                $"Table '{Name}' has no primary key. Give the name of one of its indexes, or read its rows in the " +
                "order they are stored with CreateCursor.");

    /// <summary>
    /// The row whose primary key is <paramref name="primaryKey"/>, or null when the table has none: one value for
    /// a key of one column, and for a key of several a value for each, in the key's order. The row is found
    /// through the primary key's index when its keys are ones this library makes, and otherwise by going
    /// through the table's rows. Values are matched as <see cref="Cursor.FindRow(string, object?)"/> matches
    /// them.
    /// </summary>
    /// <exception cref="ArgumentException">The number of values is not the number of columns in the primary key.</exception>
    /// <exception cref="InvalidOperationException">The table has no primary key.</exception>
    public Row? FindRowByPrimaryKey(params object?[] primaryKey)
    {
        if (primaryKey is null) throw new ArgumentNullException(nameof(primaryKey));

        var definition = _definition;
        var keyColumns = definition.EffectivePrimaryKeyColumns;
        if (keyColumns.Count == 0)
            throw new InvalidOperationException(
                $"Table '{definition.Name}' has no primary key. Use an index cursor's FindRowByKey for another " +
                "index, or its FindRow(column, value) to look in one column.");
        if (primaryKey.Length != keyColumns.Count)
            throw new ArgumentException(
                $"The primary key of '{definition.Name}' has {keyColumns.Count} column(s) " +
                $"({string.Join(", ", keyColumns)}); {primaryKey.Length} value(s) were given.", nameof(primaryKey));

        // Through the key's index; a key whose index was not read is looked for among the rows as they are stored.
        if (definition.Indexes.FirstOrDefault(ix => ix.IsPrimaryKey) is { RootPageNumber: > 0 } keyIndex
            && keyIndex.Columns.Count == keyColumns.Count)
            return new IndexCursor(this, _file, definition, keyIndex, range: null, watched: false).FindRowByKey(primaryKey);

        var pattern = new Row(keyColumns.Count, definition.Names);
        for (int i = 0; i < keyColumns.Count; i++)
            pattern.Put(keyColumns[i], primaryKey[i]);
        return new Cursor(this, _file, definition).FindRow(pattern);
    }

    // ── Row operations ────────────────────────────────────────────────────────

    /// <summary>
    /// Inserts <paramref name="row"/> into the table, and adds one to <see cref="RowCount"/>. The row gains its entry in each of the table's indexes - its primary key and every other - so Access
    /// finds it through them and an <see cref="IndexCursor"/> can use them.
    /// <para>
    /// AutoNumber columns are filled in, as Access fills them, and <paramref name="row"/> holds the values
    /// afterwards: a Long column gets one more than <see cref="LastAutoNumber"/>, a Guid column a new GUID. A
    /// value the row already holds for such a column is ignored and replaced, unless
    /// <see cref="AllowAutoNumberInsert"/> lets a row bring its own.
    /// </para>
    /// <para>
    /// <paramref name="row"/> is then the row inserted: its <see cref="Row.Id"/> is the new row's, and nothing is
    /// assigned in it, so that an <see cref="Update"/> of it changes the new row. A row read from this table or
    /// another and given to an insert as a copy is the copy from then on, not the row it was read from.
    /// </para>
    /// <para>
    /// The row's bytes, its long values, the page it may add to the table, the definition's row count and counter
    /// and the row's index entries are written together or not at all: an insert that fails, even while it is
    /// being written, leaves the file, the counter and <paramref name="row"/> as they were, so the number is not
    /// lost.
    /// </para>
    /// <para>
    /// A Currency column's number is taken to its four places as Access takes one: its exact value, half to even.
    /// The double 0.03125 is 0.0312, the double 0.00015 - just under the half it is written as - 0.0001, and the
    /// decimal 1.23465 1.2346. A lookup by the same number finds the row. A Decimal column's number has the places
    /// past its scale cut off, toward zero, as ACE stores it.
    /// </para>
    /// <para>
    /// A number column takes a value that is not one of .NET's numbers as Access stores it: a <see cref="bool"/>
    /// as -1 or 0, text read in the current culture, a <see cref="DateTime"/> as its day number.
    /// </para>
    /// <para>
    /// Each of the row's names goes to the column of exactly that name, and otherwise to the one column a lookup of it
    /// finds by the table's rule - a name in another case, say (<see cref="Row"/>). A table with two columns whose
    /// names are one to Access, which a file can have, takes a value in each by its exact name.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Two of the row's names go to one column ("x" and "X" for a column "x"); or a number column's value is of a kind
    /// no number is made of: a <see cref="Guid"/>, bytes, a <see cref="char"/>; or a Text or Memo value begins with
    /// U+FEFF, the byte order mark, where Access would read it back changed (#93). Nothing of the row is written, and
    /// the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="FormatException">
    /// A number column's value is text that does not read as a number in the current culture, or a Guid column's
    /// value is not a GUID. Nothing of the row is written, and the counter and <paramref name="row"/> are as they
    /// were.
    /// </exception>
    /// <exception cref="OverflowException">
    /// A number column's value is one its type does not hold - a Byte of 256, an Integer of 32,768, a Long given a
    /// number past its range - or a Currency column's is one no Currency holds: NaN, an infinity, or one past
    /// -922,337,203,685,477.5808 to 922,337,203,685,477.5807 once taken to four places. Nothing of the row is
    /// written, and the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="InvalidCastException">
    /// A Date/Time column's value is not a date: text that does not read as one, say. Nothing of the row is written,
    /// and the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The row is too large for its page, or an OLE Object column's value is not bytes. Nothing of the row is
    /// written, and the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="ColumnValueTooLongException">
    /// A Text or Binary value is longer than its column, as Access refuses one. Nothing of the row is written, and
    /// the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="ConstraintViolationException">
    /// The row, with its AutoNumber values filled in, would be a duplicate in the primary key or another unique
    /// index, or has a null in a column of the primary key or of an index that requires its values; or it has no
    /// value in a required column (<see cref="Column.IsRequired"/>), or a zero-length string in a Text or Memo
    /// column that does not allow one (<see cref="Column.AllowZeroLength"/>); or, with
    /// <see cref="Database.EnforceForeignKeys"/> on, a foreign key of it refers to no row. Nothing of the row is
    /// written, and the counter and <paramref name="row"/> are as they were.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table takes no row (<see cref="InsertRefusal"/>: among the reasons, that it is a table of an Access 97
    /// file, which is only read), or the row has a value in an indexed text column that no key is made for.
    /// Nothing is written, and <paramref name="row"/> is as it was.
    /// </exception>
    public void Insert(Row row)
    {
        if (row is null) throw new ArgumentNullException(nameof(row));
        EnsureTakesRows();

        var given    = AutoNumberValuesIn(row);
        var identity = given is not null ? row.Identity : default;
        int rowPtr;
        IReadOnlyList<TableIndexes.Entry> entries;

        // What is written is taken back if writing fails - with the rest of a larger change when the insert is
        // part of one (InsertRange, a relationship's catalog rows).
        using (var undo = _file.BeginUndoUnlessOpen())
        {
            try
            {
                int? lastAutoNumber = FillAutoNumbers(row);

                // The row as it will be written - its AutoNumber values in place, DBNull no value, a Yes/No the
                // bool it stands for - read once, for the row's bytes and its index entries alike.
                var written = RowValues.AsWritten(row, _definition);
                var checkedRow = CheckInsert(written);
                entries = checkedRow.Entries;

                rowPtr = _dataWriter.InsertPrepared(_definition, checkedRow.Row);
                var newKeys = _buildingIndexes ? null : _indexes.Add(entries, rowPtr, checkedRow.Looked);

                // The counter, the row count and the count of each index's keys go to the definition in one write,
                // once the row and its entries are in: all of it is taken back together if any of it fails.
                _dataWriter.RecordInsert(_definition.TdefPageNumber, lastAutoNumber, newKeys);
                undo?.Commit();
            }
            catch when (given is not null)
            {
                // Nothing of the row stays in the file: it goes back to the caller as it came - its values, which
                // row it is and what it was given. The counter is written with the row count, so it has not moved,
                // and the next insert is given this row's number. Only the AutoNumber values change the row before
                // it is written, so a table with none has nothing to give back: its refusal is not caught.
                foreach (var (name, had, value) in given)
                {
                    if (had) row.Put(name, value);
                    else     row.RemoveExactly(name);
                }
                row.Identity = identity;
                throw;
            }
        }

        // The row is the one inserted from now on.
        row.ReadFrom(this, rowPtr);

        // A cursor over an index is told of the row's entry in it, once the insert is in the file for good: when a
        // batch it is part of is committed, and not at all when the batch is taken back.
        if (_indexCursors.Count > 0 && !_buildingIndexes)
            _file.WhenKept(() =>
            {
                foreach (var entry in entries)
                    TellCursors(entry.Tree.Number, rowPtr, null, entry.Key);
            });
    }

    /// <summary>
    /// What <paramref name="row"/> holds for each AutoNumber column, by the row's name for it (<see cref="AutoNumberName"/>):
    /// null for a table with none.
    /// </summary>
    private List<(string Name, bool Had, object? Value)>? AutoNumberValuesIn(Row row)
    {
        if (_autoNumberColumns.Count == 0) return null;
        var values = new List<(string, bool, object?)>(_autoNumberColumns.Count);
        foreach (var column in _autoNumberColumns)
        {
            string name = AutoNumberName(row, column);
            values.Add((name, row.TryGetExactly(name, out var value), value));
        }
        return values;
    }

    // The row's name for an AutoNumber column - the one its value is written from (RowValues.NameFor), else the column's
    // own - which the number is put under and given back under: never another column's entry.
    private string AutoNumberName(Row row, Column column) => RowValues.NameFor(row, _definition, column) ?? column.Name;

    /// <summary>
    /// Puts each AutoNumber column's value in <paramref name="row"/> and returns what the table's Long counter
    /// becomes once the row is written (null when the table has no Long AutoNumber). Nothing is written here.
    /// Every AutoNumber column is a Long or a Guid: a table with another is refused before this
    /// (<see cref="EnsureTakesRows"/>).
    /// </summary>
    private int? FillAutoNumbers(Row row)
    {
        if (_autoNumberColumns.Count == 0) return null;

        bool allowed = AutoNumberInsertAllowed;
        int? last = null;
        foreach (var column in _autoNumberColumns)
        {
            // No value to bring - null, or DBNull as a DataRow holds an empty cell (RowValues) - and the table
            // numbers the row. The number goes under the row's name for the column, exactly: never into the entry of
            // another column whose name is one with this one's to Access.
            string name = AutoNumberName(row, column);
            object? given = allowed && row.TryGetExactly(name, out var value) && !RowValues.IsNull(value) ? value : null;
            if (column.DataType == DataType.Guid)
            {
                row.Put(name, given switch
                {
                    null      => Guid.NewGuid(),
                    Guid guid => guid,
                    _         => Guid.Parse(Convert.ToString(given, System.Globalization.CultureInfo.InvariantCulture)!),
                });
                continue;
            }

            last ??= LastAutoNumber;
            if (given is null)
            {
                // Past int.MaxValue the counter wraps to the negative numbers.
                last = unchecked(last.Value + 1);
                row.Put(name, last.Value);
            }
            else
            {
                int number = Convert.ToInt32(given, System.Globalization.CultureInfo.InvariantCulture);
                row.Put(name, number);
                if (number > last) last = number;
            }
        }
        return last;
    }

    /// <summary>
    /// Checks <paramref name="row"/> as <see cref="Insert"/> would insert it, and writes nothing: it throws what the
    /// insert would throw, checked in the insert's order - the column's rules, the table's relationships, its
    /// indexes, and then the row's encoding, with each long value placed where the insert would put it (#141). The
    /// row is checked with the AutoNumber values the next insert would give it, which are not taken; and
    /// <paramref name="row"/> itself is not changed. A caller writing many rows can check them all first, so a
    /// refused row stops the batch before any of it is in the file. The answer is for the table as it is: rows not
    /// yet written are not compared with one another - a duplicate within the batch is refused when it is inserted -
    /// and a row whose foreign key refers to a row not yet inserted is refused, as its insert would be now.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Two of the row's names go to one column; or a number column's value is of a kind no number is made of; or a
    /// Text or Memo value begins with U+FEFF where Access would read it back changed, where the insert would keep it.
    /// </exception>
    /// <exception cref="FormatException">
    /// A number column's value is text that does not read as a number in the current culture, or a Guid column's
    /// value is not a GUID.
    /// </exception>
    /// <exception cref="OverflowException">
    /// A number column's value is one its type does not hold - a Byte of 256, an Integer of 32,768, a Long given a
    /// number past its range - or a Currency column's is one no Currency holds.
    /// </exception>
    /// <exception cref="InvalidCastException">
    /// A Date/Time column's value is not a date: text that does not read as one, say.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The row is too large for its page; or an OLE Object column's value is not bytes.
    /// </exception>
    /// <exception cref="ColumnValueTooLongException">A Text or Binary value is longer than its column.</exception>
    /// <exception cref="ConstraintViolationException">
    /// The row would be a duplicate in the primary key or another unique index, or has a null an index does not
    /// take, no value in a required column, a zero-length string where one is not allowed, or a foreign key that
    /// refers to no row, with <see cref="Database.EnforceForeignKeys"/> on.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table takes no row (<see cref="InsertRefusal"/>), or the row has a value in an indexed text column that no
    /// key is made for.
    /// </exception>
    public void Validate(Row row) => Validate(row, checkRelationships: true);

    /// <summary>
    /// Checks <paramref name="row"/> as <see cref="Validate(Row)"/> does, and with <paramref name="checkRelationships"/>
    /// false leaves out the one check that looks at other tables: whether its foreign keys refer to rows that are
    /// there. Everything else <see cref="Insert"/> checks is checked, in the insert's order, and nothing is written.
    /// <para>
    /// <c>false</c> is for a batch whose rows refer to each other, checked whole before any of it is inserted:
    /// parents and their children together, so that a refused row stops the batch with the file as it was. Checked
    /// with <c>true</c>, every child whose parent is in the batch would be refused, since the parent is not in the
    /// file yet. The relationships are still kept: each row's insert checks them, as it always does, so a child
    /// whose parent was never inserted is refused when it is inserted
    /// (<see cref="ConstraintViolationException"/>, with <see cref="Database.EnforceForeignKeys"/> on).
    /// </para>
    /// </summary>
    /// <param name="row">The row to check, as it would be given to <see cref="Insert"/>.</param>
    /// <param name="checkRelationships">
    /// Whether the row's foreign keys are checked against the rows in the file: <c>true</c> as
    /// <see cref="Validate(Row)"/> does, <c>false</c> to leave them to the insert.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// As <see cref="Validate(Row)"/>: two of the row's names go to one column, a number column's value is of a kind no
    /// number is made of, or a Text or Memo value begins with U+FEFF where Access would read it back changed.
    /// </exception>
    /// <exception cref="FormatException">As <see cref="Validate(Row)"/>.</exception>
    /// <exception cref="OverflowException">As <see cref="Validate(Row)"/>.</exception>
    /// <exception cref="InvalidCastException">As <see cref="Validate(Row)"/>.</exception>
    /// <exception cref="InvalidOperationException">The row is too large for its page; or an OLE Object column's value is not bytes.</exception>
    /// <exception cref="ColumnValueTooLongException">A Text or Binary value is longer than its column.</exception>
    /// <exception cref="ConstraintViolationException">
    /// The row would be a duplicate in the primary key or another unique index, or has a null an index does not
    /// take, no value in a required column, or a zero-length string where one is not allowed; or, with
    /// <paramref name="checkRelationships"/>, a foreign key that refers to no row, with
    /// <see cref="Database.EnforceForeignKeys"/> on.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table takes no row (<see cref="InsertRefusal"/>), or the row has a value in an indexed text column that no
    /// key is made for.
    /// </exception>
    public void Validate(Row row, bool checkRelationships)
    {
        if (row is null) throw new ArgumentNullException(nameof(row));
        EnsureTakesRows();

        var asWritten = row;
        if (_autoNumberColumns.Count > 0)
        {
            asWritten = new Row(row);
            FillAutoNumbers(asWritten);
        }
        CheckInsert(RowValues.AsWritten(asWritten, _definition), checkRelationships);
    }

    /// <summary>
    /// What <see cref="CheckInsert"/> found and made of a row: its index entries, the writer that looked for
    /// duplicates, and its encoding.
    /// </summary>
    private readonly record struct CheckedInsert(IReadOnlyList<TableIndexes.Entry> Entries, IndexWriter? Looked,
                                                 DataPageWriter.PreparedInsert Row);

    /// <summary>
    /// Everything an insert refuses <paramref name="written"/> for, in the insert's order, with nothing written: the
    /// columns' rules, the table's relationships, its indexes - a duplicate is looked for unless the indexes are
    /// built after a bulk insert - and the row's encoding, with each long value placed by the table's own pages.
    /// <see cref="Insert"/> writes what this returns; <see cref="Validate(Row)"/> does no more than this, so the two
    /// cannot refuse a row differently. Without <paramref name="relationships"/> the relationships are left to the
    /// insert (<see cref="Validate(Row, bool)"/>).
    /// </summary>
    private CheckedInsert CheckInsert(Row written, bool relationships = true)
    {
        EnsureColumnRules(written, assignedOnly: false);
        if (relationships) _owningDb?.ForeignKeysFor(this)?.CheckInsert(this, written);

        var entries = _indexes.EntriesFor(written, enforce: true);
        // A bulk insert into a table with no rows builds the trees once its rows are in (BulkInsert): until then
        // they hold nothing, and a duplicate is found when they are built.
        var looked = _buildingIndexes ? null : _indexes.EnsureNoDuplicates(entries, forEntry: true);

        return new CheckedInsert(entries, looked, _dataWriter.PrepareInsert(_definition, written));
    }

    /// <summary>
    /// Inserts <paramref name="rows"/>, in their order, all of them or none: Jackcess's <c>addRows</c>. Each row
    /// is inserted as <see cref="Insert"/> inserts one, holds its AutoNumber values afterwards, and is the row
    /// inserted (<see cref="Row.Id"/>). When a row is refused, or cannot be written, the rows inserted before it
    /// are taken out again - the file is as it was before the call, and the rows are given back as they came,
    /// each the row it was before - and a <see cref="BatchInsertException"/> says which row it was and why.
    /// <para>
    /// A copy of each page the batch changes is held until the batch is in, so that it can be taken back: the
    /// pages a batch adds to the file cost nothing, the index pages it changes are what is held.
    /// </para>
    /// <para>
    /// Into a table with no rows whose indexes hold no entry - a table Access made and nothing has filled yet - the
    /// rows go in with no index entries, and each index is then built from the table's rows, its entries sorted and
    /// written page after page, as Access builds an index when it compacts a file: a few page writes for each
    /// hundred rows, where keeping every index row by row costs several reads and writes for each row. Every index
    /// holds every row, under the keys Access gives it, either way. What is different, and only while the batch is
    /// going in: a duplicate in a unique index or primary key is found once every row is in, not at the row - the
    /// row named is the earliest row of the batch that duplicates a row before it, in any unique index or the primary
    /// key, as row by row; but every row is in before any duplicate is looked for, so a row refused for something
    /// else - a value too long - is named ahead of a duplicate at an earlier row. And the table's indexes hold none of
    /// the batch's rows until the batch is in, so that a sequence of rows that looks in the table through an index as
    /// it is gone through does not find them. Not when a relationship the table is in is enforced
    /// (<see cref="Database.EnforceForeignKeys"/>) or a cursor over its indexes is open: then each row gains its
    /// entries as it goes in.
    /// </para>
    /// </summary>
    /// <param name="rows">The rows to insert. They are gone through once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
    /// <exception cref="ArgumentException">One of <paramref name="rows"/> is null. Nothing is written.</exception>
    /// <exception cref="BatchInsertException">
    /// A row was not inserted: <see cref="BatchInsertException.RowIndex"/> is its place among
    /// <paramref name="rows"/> and <see cref="Exception.InnerException"/> what <see cref="Insert"/> threw for it.
    /// Nothing of the batch is in the file.
    /// </exception>
    /// <exception cref="IOException">
    /// The file could not be written while the indexes were built, or the temporary folder the build sorts its keys in
    /// could not be used: no row's failure, so none is named. Nothing of the batch is in the file, and the rows are
    /// given back as they came.
    /// </exception>
    /// <exception cref="NotSupportedException">The table takes no row (<see cref="InsertRefusal"/>). Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call is made from inside another change that is being kept for undoing. Nothing is written.
    /// </exception>
    public void InsertRange(IEnumerable<Row> rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        EnsureTakesRows();

        var batch = rows.ToList();
        if (batch.Any(row => row is null))
            throw new ArgumentException("A row to insert is null.", nameof(rows));
        if (batch.Count == 0) return;

        // What each row holds for the AutoNumber columns as it comes, and which row it is: a batch taken back gives
        // its rows back so.
        var given      = batch.Select(AutoNumberValuesIn).ToList();
        var identities = batch.Select(row => row.Identity).ToList();
        void GiveBack(int upTo)
        {
            for (int i = 0; i <= upTo && i < batch.Count; i++)
            {
                if (given[i] is { } values)
                    foreach (var (name, had, value) in values)
                    {
                        if (had) batch[i].Put(name, value);
                        else     batch[i].RemoveExactly(name);
                    }
                batch[i].Identity = identities[i];
            }
        }

        int inserted, failedAt;
        Exception? failure;
        try
        {
            inserted = InsertInOneChange(batch, nameof(rows), out failedAt, out failure);
        }
        catch
        {
            // A failure that is no row's, while the trees were built: every row is given back, and it goes on as itself.
            GiveBack(batch.Count - 1);
            throw;
        }
        if (failure is null) return;
        GiveBack(Math.Max(inserted, failedAt));
        throw new BatchInsertException(failedAt, batch.Count, failure);
    }

    /// <summary>
    /// Finds the rows among <paramref name="rows"/> that an insert of them all would be refused for as duplicates: for
    /// each unique index and the primary key, each key that two or more of the rows would have, or that one of them
    /// would have and a row of the table already has. What <see cref="Validate(Row)"/> does not do, which looks at one row
    /// against the table. Rows are compared by the index's key, as Access compares them - so "ABC" and "abc" are one
    /// key in an index on text, as are text with and without trailing spaces - and a row with a null in a column of an
    /// index is no row's duplicate in it. Each row is taken as given: an AutoNumber column a row brings no value for is
    /// a null, as the number it would be given is a new one. Nothing is written.
    /// <para>
    /// The rows are gone through once; the key of each row in each unique index is held until they all have been.
    /// </para>
    /// </summary>
    /// <param name="rows">The rows to look at, as they would be given to <see cref="Insert"/>.</param>
    /// <returns>Each set of duplicates, by index and then by the first row's place; empty when there are none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// One of <paramref name="rows"/> is null, or two of a row's names go to one column (<see cref="Insert"/>).
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table takes no row (<see cref="InsertRefusal"/>), or a row has a value in an indexed text column that no
    /// key is made for, as <see cref="Insert"/> refuses it.
    /// </exception>
    public IReadOnlyList<DuplicateRows> FindDuplicates(IEnumerable<Row> rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        EnsureTakesRows();
        var trees = _definition.Indexes.GroupBy(ix => ix.IndexDataNumber).ToDictionary(g => g.Key, g => g.ToList());
        return _indexes.Duplicates(rows, RowCount > 0)
            .Select(d => new DuplicateRows(
                (trees[d.Tree.Number].FirstOrDefault(ix => ix.IsPrimaryKey) ?? trees[d.Tree.Number].First(ix => ix.IsUnique)).Name,
                d.Places, d.InTable))
            .OrderBy(d => d.IndexName, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.RowIndexes[0])
            .ToList();
    }

    // While a batch is putting rows into a table with no rows: index entries are not made row by row, and the trees
    // are built once the rows are in (InsertInOneChange).
    private bool _buildingIndexes;

    /// <summary>
    /// Inserts <paramref name="rows"/>, in their order, all of them or none, as <see cref="InsertRange"/> does, but
    /// going through them once and holding none of them: for loading many rows - a whole export - with memory that
    /// does not grow with their number. Each row is inserted as <see cref="Insert"/> inserts one, and holds its
    /// AutoNumber values afterwards. Into a table with no rows the indexes are built once the rows are in, as for
    /// <see cref="InsertRange"/>, which says what that changes.
    /// <para>
    /// What is held is a copy of each page the rows change that the file had before, so that they can be taken
    /// back (the pages they add cost nothing), four bytes a row to name a refused one, and, while the indexes are
    /// built, up to 64 MB of one index's keys - the rest in sorted runs in temporary files - and, as each tree is
    /// written, the last entry of each of its pages: with keys of 510 bytes, about 75 bytes a row. Measured live, with
    /// such keys: 34 MB at 50,000 rows, 76 MB at 150,000, 91 MB at 450,000.
    /// </para>
    /// <para>
    /// The difference from <see cref="InsertRange"/>: that holds every row so that, when the batch is refused, it
    /// can give each back as it came. Here a refused batch leaves a row inserted before the refusal holding the
    /// AutoNumber values it was given and the place it was inserted at (<see cref="Row.Id"/>), though none of the
    /// rows is in the table.
    /// </para>
    /// </summary>
    /// <param name="rows">The rows to insert. They are gone through once.</param>
    /// <returns>How many rows were inserted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
    /// <exception cref="BatchInsertException">
    /// A row was not inserted, or one of the rows is null: <see cref="BatchInsertException.RowIndex"/> is its place
    /// among <paramref name="rows"/> and <see cref="Exception.InnerException"/> what <see cref="Insert"/> threw for
    /// it (an <see cref="ArgumentException"/> for a null row). Nothing of the rows is in the table. Into a table with no
    /// rows, a duplicate is named as <see cref="InsertRange"/> says: the earliest row that duplicates one before it,
    /// though a row refused for something else is named ahead of it.
    /// </exception>
    /// <exception cref="IOException">
    /// The file could not be written while the indexes were built, or the temporary folder the build sorts its keys in
    /// could not be used: no row's failure, so none is named. Nothing of the rows is in the table.
    /// </exception>
    /// <exception cref="NotSupportedException">The table takes no row (<see cref="InsertRefusal"/>). Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call is made from inside another change that is being kept for undoing. Nothing is written.
    /// </exception>
    public int BulkInsert(IEnumerable<Row> rows)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));
        EnsureTakesRows();

        int inserted = InsertInOneChange(rows, nameof(rows), out int failedAt, out var failure);
        if (failure is not null) throw new BatchInsertException(failedAt, failure);
        return inserted;
    }

    /// <summary>
    /// Inserts <paramref name="rows"/> in one change kept for undoing, and returns how many went in. When one is
    /// refused or cannot be written, or a tree being built refuses one, the change is taken back and
    /// <paramref name="failure"/> is why, <paramref name="failedAt"/> the row's place among them.
    /// <para>
    /// When the table has no rows, its indexes hold no entry, no relationship it is in is enforced and no cursor
    /// over its indexes is open, the rows go in with no index entries and each tree is then built from the table's
    /// rows (<see cref="TableIndexes.BuildAll"/>): a duplicate in a unique index or primary key is found then, and
    /// the row named is the earliest that duplicates a row before it. A failure while the trees are built that is no
    /// row's - an I/O failure - is thrown as itself, the change taken back.
    /// </para>
    /// </summary>
    private int InsertInOneChange(IEnumerable<Row> rows, string parameter, out int failedAt, out Exception? failure)
    {
        failedAt = -1;
        failure  = null;
        using var undo = _file.BeginUndo();
        bool build = RowCount == 0 && !InEnforcedRelationship() && !HasOpenIndexCursors()
                  && _indexes.Trees.Count > 0 && _indexes.AllEmpty();
        // Where each row went, to name one a tree refuses: in the order they were inserted, which is the order of
        // their pages and slots as rows go to a table's last page - searched in halves while that holds.
        var pointers  = build ? new List<int>() : null;
        bool inOrder  = true;
        int  inserted = 0;
        bool building = false;
        // A row's place among the rows inserted, from where it went; int.MaxValue for none of them.
        int PlaceOf(int pointer)
        {
            if (pointers is null) return int.MaxValue;
            int place = inOrder ? pointers.BinarySearch(pointer, UnsignedOrder) : pointers.IndexOf(pointer);
            return place < 0 ? int.MaxValue : place;
        }
        try
        {
            _buildingIndexes = build;
            foreach (var row in rows)
            {
                if (row is null) throw new ArgumentException("A row to insert is null.", parameter);
                Insert(row);
                if (pointers is not null && row.Id is { } id)
                {
                    int pointer = RowPointer.Pack(id.PageNumber, id.RowNumber);
                    if (pointers.Count > 0 && (uint)pointer <= (uint)pointers[^1]) inOrder = false;
                    pointers.Add(pointer);
                }
                inserted++;
            }
            _buildingIndexes = false;
            building = true;
            if (build) _indexes.BuildAll(PlaceOf);
            undo.Commit();
            return inserted;
        }
        catch (TableIndexes.BuildRefusal refusal)
        {
            _buildingIndexes = false;
            undo.Dispose();
            failedAt = PlaceOf(refusal.RowPointer);
            // Every row a tree holds is one of these: a refusal of no row of them is thrown as it is.
            if (failedAt >= inserted) throw refusal.InnerException!;
            failure  = refusal.InnerException!;
            return inserted;
        }
        catch (Exception e) when (!building && e is not (ObjectDisposedException or OutOfMemoryException))
        {
            // A row's insert failed: that row is named. A failure while the trees are built - a file the sort could
            // not use, a disk that filled - is no row's, and goes on as itself once the change is taken back.
            _buildingIndexes = false;
            undo.Dispose();
            failedAt = inserted;
            failure  = e;
            return inserted;
        }
        finally
        {
            _buildingIndexes = false;
        }
    }

    private static readonly IComparer<int> UnsignedOrder = Comparer<int>.Create((a, b) => ((uint)a).CompareTo((uint)b));

    // Whether a relationship this table is in has its rules kept as rows change: its rows are then looked for
    // through the indexes as they are inserted, and the indexes must hold them.
    private bool InEnforcedRelationship()
        => _owningDb is { } db && db.EnforceForeignKeys && db.GetRelationships().Any(r =>
               string.Equals(r.FromTableName, Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.ToTableName, Name, StringComparison.OrdinalIgnoreCase));

    private bool HasOpenIndexCursors()
        => _indexCursors.Any(reference => reference.TryGetTarget(out _));

    /// <summary>
    /// Updates <paramref name="row"/>, a row that was read from this table - by <see cref="Rows"/>, a cursor or
    /// <see cref="FindRowByPrimaryKey"/> - and given values since: the row in the file is given the values of the
    /// columns assigned since it was read, with the indexer or <see cref="Row.Add"/>, as Access's <c>Edit</c> and
    /// <c>Update</c> assign the fields given a value in between. Jackcess's <c>updateRow</c>. The row is found by
    /// where it was read (<see cref="Row.Id"/>), whatever key the table has: one of several columns, or none.
    /// <para>
    /// A column is assigned whatever its value: one given the value it was read with is assigned too, and is
    /// checked against its column's rules and written when the file no longer holds that value - another update
    /// has changed it since this row was read. Of what is assigned, only a value that is not what the file holds
    /// now is written; a Memo or OLE value assigned is written whatever it holds, as it is not read to be
    /// compared. A column not assigned is left as the file has it, unread: a long value is neither read nor
    /// written again, and a Date/Time keeps every digit Access stored, which a <see cref="DateTime"/> does not
    /// always hold. A value changed in place and not given to the row again - a byte array whose bytes are
    /// changed - is not assigned, and is not written: give it to the row again. An AutoNumber column keeps the
    /// value the row has: another in <paramref name="row"/> is ignored, unless
    /// <see cref="AllowAutoNumberInsert"/> lets a row bring its own, when a Long one past the table's counter
    /// moves the counter up to it.
    /// </para>
    /// <para>
    /// The row's entry in each of the table's indexes follows it, under its new values - a changed primary key
    /// among them - as Access keeps an index, and with <see cref="Database.EnforceForeignKeys"/> the
    /// relationships the table is in are kept: the rows a cascade reaches are changed with it, or nothing is.
    /// The row stays where it is, as Access leaves it - rewritten in its slot when it fits its page, and
    /// otherwise moved to another page with its slot left pointing there - so its <see cref="Row.Id"/> is the
    /// same afterwards, and rows can be updated while a cursor or <see cref="Rows"/> goes through them. The
    /// row, its long values and its index entries change together: what is written is taken back if writing
    /// fails.
    /// </para>
    /// </summary>
    /// <param name="row">The row, as read from this table, with the values to give it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="row"/> was not read from this table: it has no <see cref="Row.Id"/>, or is another
    /// table's. Or two of the names it assigns go to one column, or a value it assigns to a number column is of a
    /// kind no number is made of, or a Text or Memo value it assigns begins with U+FEFF where Access would read it
    /// back changed (<see cref="Insert"/>). Nothing is written.
    /// </exception>
    /// <exception cref="FormatException">
    /// A value <paramref name="row"/> assigns to a number column is text that does not read as a number
    /// (<see cref="Insert"/>). Nothing is written.
    /// </exception>
    /// <exception cref="OverflowException">
    /// A value <paramref name="row"/> assigns to a Currency column is a number no Currency holds
    /// (<see cref="Insert"/>). Nothing is written.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The row is no longer where it was read: it has been deleted since. Nothing is written.
    /// </exception>
    /// <exception cref="ConstraintViolationException">
    /// The updated row would be a duplicate of another in the primary key or another unique index, has a null in
    /// a column of the primary key or of an index that requires its values, or breaks a relationship that is
    /// enforced; or a column <paramref name="row"/> assigns has no value and is required
    /// (<see cref="Column.IsRequired"/>), or is a zero-length string in a Text or Memo column that does not allow
    /// one (<see cref="Column.AllowZeroLength"/>) - even the value the row already holds, as Access refuses it.
    /// Only the columns assigned are checked against those two properties, as Access checks an update. The row
    /// is left as it was.
    /// </exception>
    /// <exception cref="ColumnValueTooLongException">
    /// A Text or Binary value is longer than its column: one the update gives, or one the row holds already in a
    /// column the update does not name, which an earlier version of this library could write - the row is written
    /// whole, so it is not rewritten with such a value until that column is given one that fits. The row is left as
    /// it was.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table has an index whose keys this library does not write as Access does, or a complex column, or is a
    /// table of an Access 97 file, which is only read. Nothing is written.
    /// </exception>
    public void Update(Row row)
    {
        if (row is null) throw new ArgumentNullException(nameof(row));
        int pointer = PointerOf(row, nameof(row));
        UpdateAt(pointer, row.AssignedSinceRead());
        row.ReadFrom(this, pointer);
    }

    /// <summary>
    /// Deletes <paramref name="row"/>, a row that was read from this table - by <see cref="Rows"/>, a cursor or
    /// <see cref="FindRowByPrimaryKey"/>. Jackcess's <c>deleteRow</c>. The row is found by where it was read
    /// (<see cref="Row.Id"/>), whatever key the table has: one of several columns, or none.
    /// <para>
    /// The long values the row holds are freed, the table counts one row fewer, and the row's entries leave the
    /// table's indexes. With <see cref="Database.EnforceForeignKeys"/> the relationships the table is in are
    /// kept: the rows that refer to it are deleted or set to null with it, as their relationship says, or the
    /// delete is refused and nothing is changed. <paramref name="row"/> has no <see cref="Row.Id"/> afterwards.
    /// </para>
    /// </summary>
    /// <param name="row">The row, as read from this table.</param>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="row"/> was not read from this table: it has no <see cref="Row.Id"/>, or is another
    /// table's. Nothing is deleted.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The row is no longer where it was read: it has been deleted since. Nothing is deleted.
    /// </exception>
    /// <exception cref="ConstraintViolationException">
    /// Rows of another table refer to the row through a relationship that is enforced and does not cascade.
    /// Nothing is deleted.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The table has an index whose keys this library does not write as Access does, has a calculated or complex
    /// column, or is a table of an Access 97 file, which is only read. Nothing is deleted.
    /// </exception>
    public void Delete(Row row)
    {
        if (row is null) throw new ArgumentNullException(nameof(row));
        DeleteAt(PointerOf(row, nameof(row)));
        row.Detach();
    }

    /// <summary>Where <paramref name="row"/> was read from this table, as one number (<see cref="RowPointer"/>).</summary>
    private int PointerOf(Row row, string parameterName)
    {
        if (row.Source is not { } source)
            throw new ArgumentException(
                $"The row was not read from table '{Name}': it has no Id. Read the row - with Rows, a cursor or " +
                "FindRowByPrimaryKey - and give that row its new values.", parameterName);
        if (!ReferenceEquals(source._file, _file) || source._definition.TdefPageNumber != _definition.TdefPageNumber)
            throw new ArgumentException($"The row was read from table '{source.Name}', not from '{Name}'.", parameterName);
        return row.Pointer;
    }

    // The cursors over this table's indexes, each for as long as something holds it: one is told when a row's
    // entry in its index is added, moves or goes (IndexCursor.EntryMoved), so that it gives each row once.
    private readonly List<WeakReference<IndexCursor>> _indexCursors = new();
    private int _lookAgainAt = 32;

    /// <summary>How many cursors over the table's indexes the table holds a reference to: for tests.</summary>
    internal int CursorsWatched => _indexCursors.Count;

    internal void Watch(IndexCursor cursor)
    {
        if (_indexCursors.Count >= _lookAgainAt)
        {
            _indexCursors.RemoveAll(held => !held.TryGetTarget(out _));
            _lookAgainAt = Math.Max(32, _indexCursors.Count * 2);
        }
        _indexCursors.Add(new WeakReference<IndexCursor>(cursor));
    }

    /// <summary>
    /// Tells every cursor over the index tree numbered <paramref name="tree"/> that the entry of the row at
    /// <paramref name="rowPointer"/> was at <paramref name="oldKey"/> and is at <paramref name="newKey"/>, either
    /// null for no entry. Told once the change is in the file for good: alone, or as one of the rows of a larger
    /// change (<see cref="PageFile.KeptTogether"/>), whose other rows' entries are where it left them too.
    /// </summary>
    private void TellCursors(int tree, int rowPointer, byte[]? oldKey, byte[]? newKey)
    {
        bool alone = !_file.KeptTogether;
        foreach (var cursor in LiveCursors())
            cursor.EntryMoved(tree, rowPointer, oldKey, newKey, alone);
    }

    /// <summary>Tells every cursor over the table's indexes that the row at <paramref name="rowPointer"/> has been deleted.</summary>
    private void TellCursorsDeleted(int rowPointer)
    {
        foreach (var cursor in LiveCursors())
            cursor.RowDeleted(rowPointer);
    }

    // The cursors still held: those let go of are dropped from the list as it is gone through, so that a change
    // after many cursors were made and let go of tells only those there are.
    private List<IndexCursor> LiveCursors()
    {
        var live = new List<IndexCursor>(_indexCursors.Count);
        int held = 0;
        for (int i = 0; i < _indexCursors.Count; i++)
        {
            if (!_indexCursors[i].TryGetTarget(out var cursor)) continue;
            _indexCursors[held++] = _indexCursors[i];
            live.Add(cursor);
        }
        _indexCursors.RemoveRange(held, _indexCursors.Count - held);
        return live;
    }

    /// <summary>What says that the row a caller named by its place is not there.</summary>
    internal static InvalidOperationException NoRowAt(string tableName, int rowPtr)
        => new($"No row of table '{tableName}' is at page {RowPointer.Page(rowPtr)}, row {RowPointer.Row(rowPtr)} any longer: " +
               "it has been deleted since it was read. Nothing was changed.");

    /// <summary>
    /// Gives the row at <paramref name="rowPtr"/> the values of <paramref name="values"/> that are not the row's
    /// own already, as <see cref="Update"/> describes, and returns where the row is afterwards.
    /// </summary>
    /// <param name="rowPtr">Where the row is.</param>
    /// <param name="values">The values the update assigns, by column name.</param>
    internal int UpdateAt(int rowPtr, Row values)
    {
        EnsureRowsCanChange();

        // The new values as they will be written: DBNull no value, a Yes/No the bool it stands for - each by its
        // column's own name (RowValues.AsWritten).
        var newValues = RowValues.AsWritten(values, _definition);

        // What the columns' properties refuse, of the columns the update gives a value - the value the row has
        // already among them, which Access refuses too: Access does not look at the others, so a row that already
        // breaks a rule in one of them is still updated. (An AutoNumber is the table's to give, and is not looked
        // at.)
        EnsureColumnRules(Row.Of(newValues.Where(v => !_autoNumberColumns.Any(c => c.Name == v.Key)), newValues), assignedOnly: true);

        // What the row holds now for the columns named, as a caller reads them: a value given as the file has it
        // is not a change, and is left as it is. A long value is not read to see: one that is given is written.
        var named = _definition.Columns.Where(c => newValues.HasExactly(c.Name) && !c.DataType.IsLongValue()).ToList();
        var held  = _dataWriter.ReadRowAsReadAt(_definition, rowPtr, named) ?? throw NoRowAt(Name, rowPtr);
        newValues = Row.Of(newValues.Where(v => !held.TryGetExactly(v.Key, out var has) || !ValueMatch.IsAsRead(has, v.Value)), newValues);

        int? highestGiven = null;
        if (_autoNumberColumns.Any(c => newValues.HasExactly(c.Name)))
        {
            // A null, or DBNull, is not a number to bring: the column keeps the one it has, whether or not a row
            // may bring its own. Access holds no AutoNumber as null.
            bool allowed = AutoNumberInsertAllowed;
            newValues = Row.Of(newValues.Where(v => (allowed && !RowValues.IsNull(v.Value)) || !_autoNumberColumns.Any(c => c.Name == v.Key)), newValues);
            if (allowed)
                highestGiven = _autoNumberColumns
                    .Where(c => c.DataType == DataType.Int32 && newValues.HasExactly(c.Name))
                    .Select(c => (int?)Convert.ToInt32(newValues[c.Name], System.Globalization.CultureInfo.InvariantCulture))
                    .Max();
        }
        if (newValues.Count == 0) return rowPtr;

        // With foreign keys enforced, a table in a relationship is changed through the enforcer: the row, and the
        // rows a cascade reaches, or nothing.
        int newRowPtr;
        if (_owningDb?.ForeignKeysFor(this) is { } foreignKeys)
        {
            newRowPtr = foreignKeys.Update(this, rowPtr, newValues);
            if (highestGiven is { } brought)
                _dataWriter.RaiseLastAutoNumber(_definition.TdefPageNumber, brought);
            return newRowPtr;
        }

        // The row, the pages its long values go to and its index entries change together or not at all: what
        // is written is taken back if writing fails. The counter is raised once the row is on its page and
        // before its index entries, as an insert's is.
        var entries = new EntryMove(this, refuseDuplicates: true);
        using (var undo = _file.BeginUndoUnlessOpen())
        {
            newRowPtr = _dataWriter.RewriteRowAt(_definition, rowPtr, newValues, entries.BeforeChange);
            if (highestGiven is { } given)
                _dataWriter.RaiseLastAutoNumber(_definition.TdefPageNumber, given);
            entries.Follow(rowPtr, newRowPtr);
            undo?.Commit();
        }
        // Told once the update is in for good: now, or when a change it is part of is committed.
        if (_indexCursors.Count > 0) _file.WhenKept(() => entries.TellCursors(newRowPtr));
        return newRowPtr;
    }

    /// <summary>
    /// Refuses, before anything is read or written, to change a row of a table whose rows this library does not
    /// change: a file it only reads; indexes it cannot keep, or did not read whole; a definition whose columns
    /// it did not read whole - one that is damaged, or goes on to a page that is not its own - where a row would be
    /// rewritten by some of its columns and the long values of the others left behind; or a complex column. An
    /// insert is refused for each of these too (<see cref="InsertRefusal"/>).
    /// </summary>
    /// <exception cref="NotSupportedException">The table's rows are not changed. Nothing is.</exception>
    internal void EnsureRowsCanChange()
    {
        _file.EnsureWritable();
        _indexes.EnsureCanBeKept();
        if (_definition.HasUnreadColumns)
            throw new NotSupportedException(
                $"No row of table '{Name}' is changed: its definition was not read whole, so its columns were not all read. Nothing was changed.");
        // Access deletes a row's values in a complex column's own table with the row; Access-made tables are refused
        // before this, by the unique index Access keeps on each complex column and does not let be dropped.
        if (_definition.Columns.FirstOrDefault(c => c.DataType == DataType.Complex) is { } complex)
            throw new NotSupportedException(
                $"No row of table '{Name}' is changed: its column '{complex.Name}' is a complex one (attachments, several values or " +
                "version history), whose values are in a table of their own that this library does not write. Nothing was changed.");
    }

    /// <summary>
    /// Deletes the row at <paramref name="rowPtr"/> as <see cref="Delete"/> describes: through the foreign-key
    /// enforcer for a table in a relationship that is enforced.
    /// </summary>
    internal void DeleteAt(int rowPtr)
    {
        EnsureRowsCanChange();
        if (_owningDb?.ForeignKeysFor(this) is { } foreignKeys)
        {
            foreignKeys.Delete(this, rowPtr);
            return;
        }

        // The row's slot, the place its values were moved to, its long values' pages, the definition's count and
        // its index entries change together or not at all: what is written is taken back if writing fails - with
        // the rest of a larger change when the delete is part of one.
        using var undo = _file.BeginUndoUnlessOpen();
        DeleteRowAt(rowPtr);
        undo?.Commit();
    }

    /// <summary>The row at <paramref name="rowPtr"/> as a cursor reads it, every column or those of <paramref name="columns"/>; null when no row is there.</summary>
    internal Row? ReadRowAsReadAt(int rowPtr, IEnumerable<Column>? columns = null)
    {
        var row = _dataWriter.ReadRowAsReadAt(_definition, rowPtr, columns ?? _definition.Columns);
        row?.ReadFrom(this, rowPtr);
        return row;
    }

    /// <summary>
    /// The index side of rewriting a row, the same however the row was found. What the indexes hold for the row as
    /// it was and as it will be - its primary key, changed or not, and every other index - is found, and a null
    /// refused, once the new row is known and before anything is rewritten; then, the row having moved, every
    /// entry it had goes and it gains one at its new place.
    /// </summary>
    private sealed class EntryMove
    {
        private readonly Table _table;
        private readonly TableIndexes _indexes;
        private readonly bool _refuseDuplicates;
        private IReadOnlyList<TableIndexes.Entry> _old = Array.Empty<TableIndexes.Entry>();
        private IReadOnlyList<TableIndexes.Entry> _new = Array.Empty<TableIndexes.Entry>();

        /// <param name="table">The table whose index entries move.</param>
        /// <param name="refuseDuplicates">
        /// Whether a duplicate in a unique index is looked for in the file. The foreign-key enforcer has looked
        /// already, among the rows as its whole change leaves them: the file, part-way through that change, can
        /// hold for a moment a key that a row about to be rewritten is giving up.
        /// </param>
        internal EntryMove(Table table, bool refuseDuplicates)
        {
            _table = table;
            _indexes = table._indexes;
            _refuseDuplicates = refuseDuplicates;
        }

        internal void BeforeChange(Row oldRow, Row newRow, int oldPointer)
        {
            _old = _indexes.EntriesFor(oldRow, enforce: false);
            _new = _indexes.EntriesFor(newRow, enforce: true);
            if (_refuseDuplicates) _indexes.EnsureNoDuplicates(_new, replacedRowPointer: oldPointer);
            // An entry the update takes out must be there, under the row's key, in an index taken at its word: Access
            // refuses the change otherwise, and the row would be in the index twice (#81). The row keeps its slot, so
            // the entries taken out are those whose key changes (Follow).
            _held = _indexes.EnsureHeld(_old.Where(o => !_new.Any(n => Same(o, n))).ToList(), oldPointer);
        }

        // The writer that found the entries the update takes out, holding the pages it read (TableIndexes.EnsureHeld).
        private IndexWriter? _held;

        private static bool Same(TableIndexes.Entry a, TableIndexes.Entry b)
            => ReferenceEquals(a.Tree, b.Tree) && !a.IsCut && !b.IsCut && a.Key.AsSpan().SequenceEqual(b.Key);

        internal void Follow(int oldPointer, int newPointer)
        {
            // The row is where it was, so an entry whose key the update did not change is the entry already
            // there: only the others are taken out and put in. (An index that is being checked row by row, and a
            // key that is cut, are written again all the same: the entry there may not be the one a row has now.)
            var old = _old;
            var now = _new;
            if (oldPointer == newPointer && !_table._file.VerifyIndexes)
            {
                old = _old.Where(o => !_new.Any(n => Same(o, n))).ToList();
                now = _new.Where(n => !_old.Any(o => Same(o, n))).ToList();
            }
            _indexes.Remove(old, oldPointer, oldPointer == newPointer ? _held : null);
            _indexes.Add(now, newPointer);
        }

        /// <summary>
        /// Tells each cursor over an index of the row's entry in it that the update moved, added - a value an
        /// index that ignores nulls had none for - or took out: once the change is in the file for good, so that a
        /// change taken back is told to no cursor.
        /// </summary>
        internal void TellCursors(int pointer)
        {
            if (_table._indexCursors.Count == 0) return;
            foreach (var was in _old)
            {
                byte[]? key = null;
                foreach (var entry in _new)
                    if (ReferenceEquals(entry.Tree, was.Tree)) key = entry.Key;
                if (key is null || !was.Key.AsSpan().SequenceEqual(key))
                    _table.TellCursors(was.Tree.Number, pointer, was.Key, key);
            }
            foreach (var entry in _new)
                if (!_old.Any(was => ReferenceEquals(was.Tree, entry.Tree)))
                    _table.TellCursors(entry.Tree.Number, pointer, null, entry.Key);
        }
    }

    // ── Rows the foreign-key enforcer has found ───────────────────────────────

    /// <summary>
    /// Rewrites the row at <paramref name="rowPtr"/> with <paramref name="changes"/> laid over it, its entry in
    /// every index following it, as <see cref="Update"/> does, and returns where the row is afterwards.
    /// Duplicates are the enforcer's to have refused, and no relationship is looked at.
    /// </summary>
    /// <param name="rowPtr">Where the row is.</param>
    /// <param name="changes">The values to give it, by column name.</param>
    internal int RewriteRowAt(int rowPtr, Row changes)
    {
        _file.EnsureWritable();
        var entries = new EntryMove(this, refuseDuplicates: false);
        int newRowPtr = _dataWriter.RewriteRowAt(_definition, rowPtr, changes, entries.BeforeChange);
        entries.Follow(rowPtr, newRowPtr);
        // The cursors over the table's indexes are told once the change this is part of is in for good.
        if (_indexCursors.Count > 0) _file.WhenKept(() => entries.TellCursors(newRowPtr));
        return newRowPtr;
    }

    /// <summary>Deletes the row at <paramref name="rowPtr"/>, as <see cref="Delete"/> does. No relationship is looked at.</summary>
    internal void DeleteRowAt(int rowPtr)
    {
        _file.EnsureWritable();
        // The row's entries must be there, under its key, in an index taken at its word, before anything of it goes:
        // Access refuses the delete otherwise (#81).
        IReadOnlyList<TableIndexes.Entry> entries = Array.Empty<TableIndexes.Entry>();
        IndexWriter? held = null;
        _dataWriter.DeleteRowAt(_definition, rowPtr, values =>
        {
            entries = _indexes.EntriesFor(values, enforce: false);
            held = _indexes.EnsureHeld(entries, rowPtr);
        });
        RecordDeleted(rowPtr, entries, held);
    }

    /// <summary>The values of <paramref name="columns"/> in the row at <paramref name="rowPtr"/>, or null when no row is there.</summary>
    internal Row? ReadRowAt(int rowPtr, IReadOnlyList<Column> columns) => _dataWriter.ReadRowAt(_definition, rowPtr, columns);

    /// <summary>The file the table is in, for a change of many rows to be taken back whole.</summary>
    internal PageFile File => _file;

    /// <summary>The table's indexes: what a row's entries in them are, and the rows an index holds for a key.</summary>
    internal TableIndexes IndexEntries => _indexes;

    /// <summary>What follows a row's deletion, however it was found: one row fewer, and its index entries gone.</summary>
    private void RecordDeleted(int rowPtr, IReadOnlyList<TableIndexes.Entry> entries, IndexWriter? held)
    {
        _dataWriter.IncrementTdefRowCount(_definition.TdefPageNumber, -1);

        // Its index entries go with it: Access counts and finds rows through them.
        _indexes.Remove(entries, rowPtr, held);

        // A cursor over an index holds nothing of a row it can no longer come to, once the delete is in for good.
        if (_indexCursors.Count > 0) _file.WhenKept(() => TellCursorsDeleted(rowPtr));
    }

    /// <summary>
    /// The table's Decimal values whose stored number has more digits than their column's precision allows:
    /// what <see cref="DecimalByteOrder.Find(Table)"/> lists, where it is described.
    /// </summary>
    internal IEnumerable<DecimalBeyondPrecision> FindDecimalsBeyondPrecision()
    {
        var decimals = _definition.Columns
            .Where(c => c.DataType == DataType.Decimal && !c.IsCalculated && c.Precision > 0)
            .ToList();
        if (decimals.Count == 0) yield break;

        var format  = _file.Format;
        var decoder = new RowDecoder(format, _definition.Columns);
        var keys    = _definition.EffectivePrimaryKeyColumns
            .Select(name => _definition.FindColumn(name))
            .OfType<Column>()
            .ToList();

        // The rows in the order Rows gives them, which RowIndex counts in.
        int rowIndex = -1;
        foreach (int pageNum in UsageMap.GetOwnedPages(_file.ReadPage(_definition.UmapPageNumber), _definition.OwnedPagesRow, format, _file))
        {
            byte[] dp       = _file.ReadPage(pageNum);
            int    rowCount = ByteUtil.GetShort(dp, format.OffsetDataNumRows);
            for (int r = 0; r < rowCount; r++)
            {
                if (DataRows.Read(_file, dp, r) is not { } rowBytes) continue;
                rowIndex++;

                foreach (var column in decimals)
                {
                    byte[]? stored = decoder.RawFixedValue(rowBytes, column) ?? decoder.RawVariableValue(rowBytes, column);
                    if (stored is null || stored.Length < NumericCodec.Size) continue;

                    var unscaled = NumericCodec.Unscaled(stored, 0);
                    if (unscaled < System.Numerics.BigInteger.Pow(10, column.Precision)) continue;

                    var key = new Row(keys.Count, _definition.Names);
                    foreach (var keyColumn in keys)
                        key.Put(keyColumn.Name, decoder.Decode(rowBytes, keyColumn));
                    bool negative = NumericCodec.IsNegative(stored, 0);
                    yield return new DecimalBeyondPrecision(Name, column, rowIndex, key,
                        NumericCodec.Decode(stored, 0, column.Scale), isCut: unscaled >> 96 != 0,
                        NumericCodec.ToDecimal(NumericCodec.UnscaledInEarlierByteOrder(stored, 0), negative, column.Scale));
                }
            }
        }
    }

    // ── Changing the table ───────────────────────────────────────────────────

    /// <summary>
    /// Adds <paramref name="column"/> to the table, after its other columns, as Access's <c>ALTER TABLE ... ADD
    /// COLUMN</c> and Jackcess's <c>ColumnBuilder.addToTable</c> do. The rows already in the table are not
    /// rewritten: each reads the new column as null (a Yes/No column as No), as Access shows them, until it is
    /// updated. The table may be one Access made or one this library made.
    /// <para>
    /// Only the table's definition changes, and it changes whole or not at all: a refused column leaves the file
    /// byte for byte as it was. This <see cref="Table"/>, and any other open on the same table, has the column
    /// from then on.
    /// </para>
    /// </summary>
    /// <param name="column">The column to add.</param>
    /// <returns>The table's new column.</returns>
    /// <exception cref="ArgumentException">
    /// The table already has a column of that name, or 255 columns, or has had 255 counting those dropped from
    /// it (a dropped column keeps its number until the file is compacted in Access, which refuses the next
    /// column too: "Too many fields defined"); or the definition is not one a table can
    /// have (<see cref="ColumnDefinition"/>). Nothing is changed.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file is an Access 97 one; the column is of a type this library does not write (a complex or calculated
    /// one), or is an AutoNumber and the table has rows or an AutoNumber already; or the column is required, does
    /// not allow a zero-length string or is a Guid AutoNumber - which Access keeps as properties of the column -
    /// and the table's properties cannot be written: the database's catalog sorts in an order other than General
    /// and General - Legacy, or the properties in the file were not all read. A column that needs no property is
    /// added there without one. Nothing is changed.
    /// </exception>
    public Column AddColumn(ColumnDefinition column)
    {
        if (column is null) throw new ArgumentNullException(nameof(column));
        string name = SchemaChange.AddColumn(Owner(), _file, _definition, column.ToColumn(nameof(column)));
        return Columns.First(c => c.Name == name);
    }

    /// <summary>
    /// Adds <paramref name="index"/> to the table, built over the rows already in it, as Access's <c>CREATE
    /// INDEX</c> and Jackcess's <c>IndexBuilder.addToTable</c> do. From then on it is kept on every insert, update
    /// and delete, like the table's other indexes, and a unique one refuses a duplicate. An index on the columns,
    /// in the order and with the flags, of one the table already has shares that index's tree, as in Access.
    /// An index that is a primary key (<see cref="IndexDefinition.IsPrimaryKey"/>) gives a table that has none
    /// its primary key, as Access's <c>ALTER TABLE ... ADD CONSTRAINT ... PRIMARY KEY</c> and Jackcess's
    /// <c>IndexBuilder.withPrimaryKey</c> do: <see cref="FindRowByPrimaryKey"/> and
    /// <see cref="CreateIndexCursor()"/> then find rows by it, and a relationship can refer to it.
    /// <para>
    /// The rows are read and every key made before anything is written, and what is written is taken back if
    /// writing it fails: a refused index leaves the file byte for byte as it was. This <see cref="Table"/>, and
    /// any other open on the same table, keeps the index from then on.
    /// </para>
    /// </summary>
    /// <returns>The table's new index.</returns>
    /// <exception cref="ArgumentException">
    /// The table already has an index of that name, or 32 indexes; the index names a column that is not in the
    /// table, or sorts descending a column that is not one of its own; or it is a primary key and the table has
    /// one, or it is to ignore nulls. Nothing is changed.
    /// </exception>
    /// <exception cref="ConstraintViolationException">
    /// Two rows of the table have the same values in a unique index or a primary key, or a row has a null in a
    /// primary key or an index that requires its values. Nothing is changed.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file is an Access 97 one; the index is on a column whose keys this library does not write as Access
    /// does (a Decimal, Binary, OLE or Complex column, or text in a sort order whose keys it does not make),
    /// or a row holds a value no key is made for. Nothing is changed.
    /// </exception>
    public Index AddIndex(IndexDefinition index)
    {
        if (index is null) throw new ArgumentNullException(nameof(index));
        SchemaChange.AddIndex(Owner(), _file, _definition, index);
        return Indexes.First(ix => ix.Name == index.Name);
    }

    /// <summary>
    /// Drops the column named <paramref name="name"/>, whatever the case of its letters, as Access's <c>ALTER
    /// TABLE ... DROP COLUMN</c> does. The column leaves the table's definition, with the properties Access keeps
    /// for it; a Memo or OLE column's long values are given back to the file. The rows are not rewritten: each
    /// keeps the bytes it had for the column, which nothing reads any more, and the other columns keep their
    /// places in a row - what Access does too. Compacting the file in Access writes the rows without them.
    /// <para>
    /// The change is whole or not at all: a refused one leaves the file byte for byte as it was. This
    /// <see cref="Table"/>, and any other open on the same table, is without the column from then on.
    /// </para>
    /// </summary>
    /// <param name="name">The name of the column to drop.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The table has no column of that name. Nothing is changed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The column is part of an index or of a relationship, with referential integrity or without, as Access
    /// refuses it: drop that first (<see cref="DropIndex"/>, <see cref="Database.DropRelationship"/>). Nothing is
    /// changed.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file is an Access 97 one; the table is a system table; the column is the table's only one, or a complex
    /// one (attachments or several values); or the column has properties and the table's cannot be written (the
    /// catalog sorts in an order this library writes no keys for, or the properties in the file were not all
    /// read). Nothing is changed.
    /// </exception>
    public void DropColumn(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        SchemaRemoval.DropColumn(Owner(), _file, _definition, name);
    }

    /// <summary>
    /// Drops the index named <paramref name="name"/>, whatever the case of its letters, as Access's <c>DROP
    /// INDEX</c> does: a primary key is dropped by its index's name. The index leaves the table's definition and
    /// the pages of its tree are given back to the file, unless another index of the table shares the tree.
    /// <para>
    /// The change is whole or not at all: a refused one leaves the file byte for byte as it was. This
    /// <see cref="Table"/>, and any other open on the same table, no longer keeps the index.
    /// </para>
    /// </summary>
    /// <param name="name">The name of the index to drop.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The table has no index of that name. Nothing is changed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The index is one a relationship keeps (<see cref="Index.IsForeignKey"/>), or the unique index or primary
    /// key a relationship with referential integrity refers to the table's rows by, as Access refuses it: drop
    /// the relationship first (<see cref="Database.DropRelationship"/>). Nothing is changed.
    /// </exception>
    /// <exception cref="NotSupportedException">The file is an Access 97 one, or the table is a system table. Nothing is changed.</exception>
    public void DropIndex(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        SchemaRemoval.DropIndex(Owner(), _file, _definition, name);
    }

    /// <summary>
    /// Gives the column named <paramref name="name"/>, whatever the case of its letters, the name
    /// <paramref name="newName"/>, as DAO's <c>Field.Name</c> does: in the table's definition, in every
    /// relationship the column is part of, and in the properties Access keeps for the column, which stay the
    /// column's: one that is required is required under its new name. The rows are not
    /// touched, nor the table's indexes, which know a column by its number. A saved query that names the column
    /// goes on naming it as it was, as it does when Access's engine renames one.
    /// <para>
    /// The change is whole or not at all: a refused one leaves the file byte for byte as it was. A name that
    /// differs from the column's only in the case of its letters is taken; the name the column has changes
    /// nothing. This <see cref="Table"/>, and any other open on the same table, has the column under its new
    /// name from then on.
    /// </para>
    /// </summary>
    /// <param name="name">The name the column has.</param>
    /// <param name="newName">The name to give it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="newName"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The table has no column named <paramref name="name"/>; or <paramref name="newName"/> is another column's
    /// name, or one Access does not allow: empty, more than 64 characters, with a period, an exclamation mark, a
    /// grave accent, a square bracket or a control character in it, or a space at its start. Nothing is changed.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file is an Access 97 one; the table is a system table; the column is a complex one (attachments or
    /// several values); or the column has properties and the table's cannot be written (the catalog sorts in an
    /// order this library writes no keys for, or the properties in the file were not all read). Nothing is changed.
    /// </exception>
    public void RenameColumn(string name, string newName)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (newName is null) throw new ArgumentNullException(nameof(newName));
        SchemaRename.RenameColumn(Owner(), _file, _definition, name, newName);
    }

    /// <summary>
    /// Gives the index named <paramref name="name"/>, whatever the case of its letters, the name
    /// <paramref name="newName"/>, as DAO's <c>Index.Name</c> does. A primary key is renamed like any other
    /// index. The index's tree is not touched.
    /// <para>
    /// The change is whole or not at all: a refused one leaves the file byte for byte as it was. A name that
    /// differs from the index's only in the case of its letters is taken; the name the index has changes nothing.
    /// </para>
    /// </summary>
    /// <param name="name">The name the index has.</param>
    /// <param name="newName">The name to give it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="newName"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The table has no index named <paramref name="name"/>; or <paramref name="newName"/> is another index's
    /// name, or one Access does not allow: empty, more than 64 characters, with a period, an exclamation mark, a
    /// grave accent, a square bracket or a control character in it, or a space at its start. Nothing is changed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The index is one a relationship keeps (<see cref="Index.IsForeignKey"/>): its name is the relationship's,
    /// or one Access made for it. Nothing is changed.
    /// </exception>
    /// <exception cref="NotSupportedException">The file is an Access 97 one, or the table is a system table. Nothing is changed.</exception>
    public void RenameIndex(string name, string newName)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (newName is null) throw new ArgumentNullException(nameof(newName));
        SchemaRename.RenameIndex(Owner(), _file, _definition, name, newName);
    }

    private Database Owner()
        => _owningDb ?? throw new InvalidOperationException($"Table '{Name}' was not opened from a database, so it cannot be changed.");
}
