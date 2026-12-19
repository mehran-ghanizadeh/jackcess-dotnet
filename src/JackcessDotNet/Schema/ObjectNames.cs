namespace JackcessDotNet;

/// <summary>
/// Which two names of a database's objects of one kind are one name to Access - two tables, two columns or two
/// indexes of a table, two relationships - as DAO 16 and Jet 4.0 were measured to decide it (#63): when the names'
/// keys, in the order Access compares them by, are equal. A key is either the one an index entry has for the name,
/// its trailing spaces dropped, or the key of the whole name. Access refuses a second name whose index key is a first
/// one's, as the catalog's index on names does, and its lookups - DAO's collections, SQL - take as one names whose
/// whole keys are equal: Access makes a table named "x" and a space and another named "x" and an ideographic space,
/// and then cannot delete either by name. Both count here, so this library makes no name Access's lookups confuse
/// with another.
/// <para>
/// The order: a table's or a relationship's name - which the catalog keeps under an index - by the order its catalog
/// sorts in, and a column's or an index's by General - Legacy's keys in a Jet4 or ACE file. In a database that sorts in
/// General, each is compared by General's keys and General - Legacy's: DAO makes two tables of names General's keys keep
/// apart and General - Legacy's take as one (Ȥ and ȥ), and then cannot tell them apart by name; and it makes two
/// fields of names General's keys take as one (ƀ and Ƀ), which ACE then took as one - refusing the second as a field
/// already there, and finding the first by the name of the second - in a process that had used such a database through
/// DAO before. That also takes as one some names Access keeps apart there - Ü and U with a combining diaeresis, "x"
/// and "x" with a character General - Legacy has no code for (U+03F3, U+FEFF).
/// In an Access 97 file, which this library only reads, a name is one with another when either of DAO's lookups takes it
/// so (#176, tools/access97-name-lookup.ps1, measured with Jet 4.0 and ACE 12 in code pages 1252, 1253, 1251, 1250 and
/// 1257). A table's name is compared by the index keys of Access 97's General order of its bytes in the file's code
/// page, as SQL finds a table - Straße is STRASSE, a-b is a–b - and DAO keeps apart a name ending in a space and one
/// ending in a no-break space, whose whole keys are equal; and without regard to case, as DAO's TableDefs finds one -
/// Πόλεις is ΠΌΛΕΙς and Чай is чай, which those keys keep apart, the bytes of ό and Ό being Ü and ¼ in 1252
/// (<see cref="NameKey"/> says which upper case). A lookup takes the name in another case before one of the same key:
/// with tables ss and Ί, TableDefs found Ί by ί. A column's or an index's name is compared by General - Legacy's keys,
/// as DAO's Fields and Indexes find one (Æra is AEra, Þ is TH, Πόλεις is ΠΌΛΕΙς), and not by Access 97's keys, by
/// which a-b is a–b and, in 1253, ί is ss: no lookup of DAO's finds a column so. SQL's lookup of a column found fewer
/// than Fields - not Πόλεις by ΠΌΛΕΙς, nor Æra by æra in 1257 - and none that Fields did not.
/// </para>
/// <para>
/// A name with a character Access keys by the characters around it (ー, 々, ゝ, the shadda) is taken as one with
/// another when any of its readings is: each mark as itself, with the marks Access takes as the same (the prolonged
/// sound mark and its half-width form); each as the character before it, as Access reads ー after a Latin letter; and
/// the Arabic marks General keys by context, left out. That takes as two no names Access takes as one, and takes as one
/// some Access keeps apart (人々 and 人人).
/// </para>
/// <para>
/// A comparison throws for no string, and a name already in a file stands in the way of nothing but a new name it is
/// one with. A lookup by name (<see cref="Find"/>) takes the name given exactly first.
/// </para>
/// </summary>
internal sealed class ObjectNames
{
    /// <summary>Names compared by General - Legacy's keys: a Jet4 or ACE file's columns and indexes, and a row a caller makes.</summary>
    internal static ObjectNames GeneralLegacy { get; } = new(TextIndexCodes.GeneralLegacy, byWholeName: true, alsoBy: null, byCase: false);

    /// <summary>
    /// The names a catalog keeps in General, Access 2010's order: by its keys, and by General - Legacy's, which DAO's
    /// own lookups take some names as one by there - Ȥ and ȥ, two tables General's keys keep apart and DAO then cannot
    /// tell apart by name.
    /// </summary>
    internal static ObjectNames General { get; } = new(TextIndexCodes.General, byWholeName: true, alsoBy: GeneralLegacy, byCase: false);

    /// <summary>
    /// The names an Access 97 file's catalog keeps - its tables' - by the index keys of its General order, and without
    /// regard to case.
    /// </summary>
    internal static ObjectNames Access97 { get; } = new(TextIndexCodes.Access97, byWholeName: false, alsoBy: null, byCase: true);

    /// <summary>
    /// The names of an Access 97 file's columns and indexes, in any code page: by General - Legacy's keys, by which DAO's
    /// Fields and Indexes take some names as one there (Þ and TH, Æ and AE).
    /// </summary>
    internal static ObjectNames Access97Columns => GeneralLegacy;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, ObjectNames> Access97Tables = new();

    /// <summary>
    /// <see cref="Access97"/>, or with <paramref name="columns"/> <see cref="Access97Columns"/>, for an Access 97 file
    /// whose text is in <paramref name="codePage"/>: a table's name by the index keys of the bytes of the names in it
    /// (<see cref="TextIndexCodes.Access97In"/>) and without regard to case, the case of the characters the names read
    /// as in that code page - the one the file is opened in (<see cref="DatabaseOpenOptions.Access97CodePage"/>), or
    /// 1252. DAO, with the code page 1251, found a table named "Города" by "ГОРОДА" and "города"
    /// (tools/access97-code-page-fixture.ps1), and "Чай" by "чай", whose bytes' keys differ (#176).
    /// </summary>
    internal static ObjectNames Access97In(int codePage, bool columns)
        => columns ? Access97Columns
         : codePage == TextIndexCodes.Access97.CodePage ? Access97
         : Access97Tables.GetOrAdd(codePage, cp => new(TextIndexCodes.Access97In(cp), byWholeName: false, alsoBy: null, byCase: true));

    /// <summary>
    /// The rule for the names a catalog sorting in <paramref name="order"/> keeps - tables, queries, relationships - or
    /// null for an order whose keys this library does not make.
    /// </summary>
    internal static ObjectNames? ForCatalog(SortOrder order)
        => order.KeysAsGeneralLegacy ? GeneralLegacy
         : order.IsGeneral ? General
         : order.IsAccess97General ? Access97In(order.CodePage, columns: false)
         : null;

    /// <summary>
    /// The rule for the names of a table's columns and indexes in a file of <paramref name="format"/> whose catalog sorts
    /// in <paramref name="catalogOrder"/>: General - Legacy's keys; in a database that sorts in General, General's as well,
    /// as its tables' names are compared there; in an Access 97 file, General - Legacy's alone (<see cref="Access97Columns"/>).
    /// </summary>
    internal static ObjectNames ForColumns(JetFormat format, SortOrder catalogOrder)
        => format.SizeSortOrder < 4 ? Access97In(format.TextEncoding.CodePage, columns: true) : catalogOrder.IsGeneral ? General : GeneralLegacy;

    /// <summary>
    /// Whether this library compares the names of a table's columns and indexes as Access does in a database whose
    /// text sorts in <paramref name="order"/>: one whose keys it makes. Access compares them in another by that order's
    /// own keys - in Swedish an index "xʎ" is one with "xÜ", in Czech "xℯ" with "xė", in Japanese "xー" with "x―", in
    /// Turkish "xİ" with "xi", each two to General - Legacy's keys.
    /// </summary>
    internal static bool ComparesColumnsAsGeneralLegacy(SortOrder order) => ForCatalog(order) is not null;

    private readonly TextIndexCodes _codes;
    private readonly bool _byWholeName;
    private readonly ObjectNames? _alsoBy;
    private readonly bool _byCase;

    // The keys of the names compared lately, by the name exactly: a table's columns are looked up row after row, and the
    // catalog's names scan after scan. A key is a few dozen bytes; the cache is emptied when it holds this many.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, NameKey> _keys = new(StringComparer.Ordinal);
    private const int MostKeysKept = 4096;

    private ObjectNames(TextIndexCodes codes, bool byWholeName, ObjectNames? alsoBy, bool byCase)
    {
        _codes       = codes;
        _byWholeName = byWholeName;
        _alsoBy      = alsoBy;
        _byCase      = byCase;
    }

    /// <summary>The keys <paramref name="name"/> is compared by: worked out once, for a name compared with many.</summary>
    internal NameKey KeyOf(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        if (_keys.TryGetValue(name, out var key)) return key;
        key = new NameKey(this, name);
        if (_keys.Count >= MostKeysKept) _keys.Clear();
        _keys.TryAdd(name, key);
        return key;
    }

    /// <summary>Whether <paramref name="first"/> and <paramref name="second"/> are one name to Access.</summary>
    internal bool Same(string first, string second) => first == second || KeyOf(first).IsOneWith(KeyOf(second));

    /// <summary>
    /// Where among <paramref name="names"/> a lookup of <paramref name="name"/> finds its object, or -1: the name given
    /// exactly, when one of them is; otherwise, where names are compared without regard to case, the first that is it
    /// in another case; then the first that is one with it by its index key, and then the first that is one with it at
    /// all - as Access, whose lookups take the first of names that are one. In an Access 97 file of code page 1253
    /// holding tables ss and Ί, DAO's TableDefs found Ί by ί, whose byte is ß's (#176,
    /// tools/access97-name-lookup.ps1).
    /// </summary>
    internal int Find(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
            if (names[i] == name) return i;
        if (names.Count == 0) return -1;
        var lookup = new Lookup(this, name);
        for (int i = 0; i < names.Count; i++)
            if (lookup.Offer(names[i], i)) return i;
        return lookup.Then;
    }

    /// <summary>
    /// A lookup of a name among names offered one at a time, in their order, when none is the name given exactly
    /// (<see cref="Find"/>, and the catalog's scan for a table): the first offered that is it in another case, where
    /// names are compared so, ends it; failing one, it is the first that is one with it by its index key - which ends
    /// it where case is not compared - and then the first that is one with it at all.
    /// </summary>
    internal sealed class Lookup
    {
        private readonly ObjectNames _rule;
        private readonly NameKey _key;
        private int _byIndexKey = -1, _oneWith = -1;

        internal Lookup(ObjectNames rule, string name)
        {
            _rule = rule;
            _key = rule.KeyOf(name);
        }

        /// <summary>Whether <paramref name="name"/>, at <paramref name="at"/>, is the one found, the lookup ending at it.</summary>
        internal bool Offer(string name, int at)
        {
            var other = _rule.KeyOf(name);
            if (_rule._byCase ? _key.HasCaseOf(other) : _key.HasIndexKeyOf(other)) return true;
            if (_byIndexKey < 0 && _rule._byCase && _key.HasIndexKeyOf(other)) _byIndexKey = at;
            if (_oneWith < 0 && _key.IsOneWith(other)) _oneWith = at;
            return false;
        }

        /// <summary>Where the name found is when no name offered ended the lookup, or -1.</summary>
        internal int Then => _byIndexKey >= 0 ? _byIndexKey : _oneWith;
    }

    /// <summary>The first of <paramref name="names"/> that is one with an earlier one, and that earlier one; null when no two are one.</summary>
    internal (string First, string Second)? FirstTwoThatAreOne(IReadOnlyList<string> names)
    {
        // Each name is compared with the earlier names of its text, and with those that have the hash of one of its keys:
        // two names that are one have a key in common (NameKey.Hashes).
        var byText = new Dictionary<string, int>(StringComparer.Ordinal);
        var byHash = new Dictionary<int, List<int>>();
        var keys   = new NameKey[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            keys[i] = KeyOf(names[i]);
            int first = byText.TryGetValue(names[i], out int same) ? same : -1;
            foreach (int hash in keys[i].Hashes)
                if (byHash.TryGetValue(hash, out var earlier))
                    foreach (int j in earlier)
                        if ((first < 0 || j < first) && keys[j].IsOneWith(keys[i])) first = j;
            if (first >= 0) return (names[first], names[i]);

            byText[names[i]] = i;
            foreach (int hash in keys[i].Hashes)
            {
                if (!byHash.TryGetValue(hash, out var earlier)) byHash[hash] = earlier = new List<int>(1);
                earlier.Add(i);
            }
        }
        return null;
    }

    /// <summary>The first of <paramref name="names"/> that is one with <paramref name="name"/>, or null.</summary>
    internal string? OneWith(IEnumerable<string> names, string name)
    {
        NameKey? key = null;
        foreach (string other in names)
        {
            if (other == name) return other;
            key ??= KeyOf(name);
            if (key.IsOneWith(KeyOf(other))) return other;
        }
        return null;
    }

    /// <summary>
    /// <paramref name="taken"/>, a name an object has, quoted for a message that refuses <paramref name="given"/> for
    /// it: with what makes the two one, when they are not the same text.
    /// </summary>
    internal static string Taken(string taken, string given)
        => taken == given ? $"'{taken}'" : $"'{taken}', which is one name with '{given}' to Access";

    // ── The keys ─────────────────────────────────────────────────────────────

    // The first private-use character the marks Access keys by their neighbours stand in for: one for each kind of
    // mark, so that a name with such a mark is one only with a name with a mark of the same kind there. A name with
    // one of these characters itself is taken as one with such a name: a refusal, never a name made twice.
    private const char FirstStandIn = '\uE000';

    // The kind of a mark Access keys by the characters around it: the marks Access takes as the same have one kind.
    private static int KindOfMark(char c) => c switch
    {
        '\u30FC' or '\uFF70'                         => 0,   // the prolonged sound mark, and its half-width form
        '\u309D' or '\u309E' or '\u30FD' or '\u30FE' => 1,   // the kana iteration marks, plain and voiced (a voiced one read with U+3099)
        '\u3005' or '\u303B'                         => 2,   // the ideographic iteration marks
        >= '\u3031' and <= '\u3035'                  => 3,   // the vertical kana repeat marks
        '\u30A0'                                     => 4,   // the double hyphen
        '\uA015'                                     => 5,   // the Yi iteration mark
        '\u0651' or '\uFE7C' or '\uFE7D'             => 6,   // the shadda
        _                                            => 7,   // the Arabic marks General keys by context
    };

    private const int LeftOutKind = 7;

    // The readings of a name, each a text this library keys: the name itself, or for a name with marks Access keys by
    // the characters around them, the marks as themselves, as the character before each, and - for the Arabic marks
    // General keys by context - left out.
    private List<string> Readings(string name)
    {
        int first = -1;
        for (int i = 0; i < name.Length && first < 0; i++)
            if (_codes.IsContextDependent(name[i])) first = i;
        if (first < 0) return new List<string>(1) { name };

        var standIn = new System.Text.StringBuilder(name.Length + 1);
        var repeat  = name.ToCharArray();
        var left    = new System.Text.StringBuilder(name.Length);
        bool leftOut = false;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!_codes.IsContextDependent(c))
            {
                standIn.Append(c);
                left.Append(c);
                continue;
            }
            int kind = KindOfMark(c);
            char mark = (char)(FirstStandIn + kind);
            // A voiced kana iteration mark is its canonical decomposition, the plain mark and U+3099, the combining
            // voiced sound mark: Access takes ゞ as one with ゝ and U+3099.
            string reading = c is '\u309E' or '\u30FE' ? new string(new[] { mark, '\u3099' }) : mark.ToString();
            standIn.Append(reading);
            repeat[i] = i > 0 ? repeat[i - 1] : mark;
            if (kind == LeftOutKind) leftOut = true;
            else left.Append(reading);
        }
        var readings = new List<string>(3) { standIn.ToString(), new(repeat) };
        if (leftOut) readings.Add(left.ToString());
        return readings;
    }

    /// <summary>
    /// The keys a name is compared by: for each of its readings, its index key and - where the rule compares whole names
    /// - its whole key, in the rule's order and in the order its lookups also go by; and where the rule compares names
    /// without regard to case, the name in upper case.
    /// </summary>
    internal sealed class NameKey
    {
        private readonly List<byte[]> _indexKeys = new(2);
        private readonly List<byte[]> _wholeKeys = new(2);
        private readonly NameKey? _alsoBy;
        private readonly string? _upper;

        internal NameKey(ObjectNames rule, string name)
        {
            foreach (string reading in rule.Readings(name))
            {
                if (rule._codes.NameKey(reading, whole: false) is { } index) _indexKeys.Add(index);
                if (rule._byWholeName && rule._codes.NameKey(reading, whole: true) is { } whole) _wholeKeys.Add(whole);
            }
            if (rule._alsoBy is { } also) _alsoBy = new NameKey(also, name);
            if (rule._byCase) _upper = UpperCase(name);
            var hashes = new HashSet<int>();
            if (_upper is not null) hashes.Add(Hash(System.Text.Encoding.Unicode.GetBytes(_upper), 3));
            for (var key = this; key is not null; key = key._alsoBy)
            {
                foreach (var bytes in key._indexKeys) hashes.Add(Hash(bytes, 1));
                foreach (var bytes in key._wholeKeys) hashes.Add(Hash(bytes, 2));
            }
            Hashes = hashes.ToArray();
        }

        /// <summary>
        /// A hash of each of the name's keys: two names that are one have a key in common, and so a hash, which is how a
        /// row finds the entries a name may be one with (<see cref="Row"/>) without comparing it with every other.
        /// </summary>
        internal int[] Hashes { get; }

        // FNV-1a over the key's bytes, after the kind of key: the same on every target.
        private static int Hash(byte[] bytes, int kind)
        {
            unchecked
            {
                int hash = (int)2166136261 ^ kind;
                foreach (byte b in bytes) hash = (hash ^ b) * 16777619;
                return hash;
            }
        }

        /// <summary>Whether this name and <paramref name="other"/>'s are one to Access: any of their keys equal.</summary>
        internal bool IsOneWith(NameKey other)
            => AnyEqual(_indexKeys, other._indexKeys) || AnyEqual(_wholeKeys, other._wholeKeys)
            || (_upper is not null && string.Equals(_upper, other._upper, StringComparison.Ordinal))
            || (_alsoBy is not null && other._alsoBy is not null && _alsoBy.IsOneWith(other._alsoBy));

        /// <summary>Whether this name is <paramref name="other"/>'s in another case, where the rule compares names so.</summary>
        internal bool HasCaseOf(NameKey other)
            => _upper is not null && string.Equals(_upper, other._upper, StringComparison.Ordinal);

        /// <summary>
        /// <paramref name="name"/> in upper case as DAO's TableDefs compares an Access 97 file's table names, the same on
        /// every target (#176, tools/access97-name-lookup.ps1): each character of the scripts Windows' code pages have
        /// (UpperCases) as invariant upper case has it where that upper case's lower case is the character again, and
        /// otherwise as it is; the final sigma ς is Σ, and ƒ
        /// stays ƒ. So the micro sign µ, the dotless ı, ſ, ϐ, ϖ, U+1FBE, U+0345 and U+1C80, whose upper cases are the
        /// upper cases of other letters, stay as they are, as DAO took none of them as one with those letters - not µ
        /// as μ or Μ in 1253, ı as I in 1254, ſ as S in 1252, ϐ as Β, ϖ as Π, U+1FBE or U+0345 as Ι in 1253, nor U+1C80
        /// as В in 1251 - and .NET Framework, which leaves most of them as they are, gives the same answer as .NET.
        /// DAO took ς as Σ and σ, and did not take ƒ as Ƒ. Upper case outside the file's code page counts: with 1256, à
        /// was found by À, which 1256 has not.
        /// </summary>
        internal static string UpperCase(string name)
        {
            var upper = new char[name.Length];
            for (int i = 0; i < name.Length; i++)
                upper[i] = name[i] switch
                {
                    '\u03C2' => '\u03A3',
                    '\u0192' => name[i],
                    var c    => UpperCases.TryGetValue(c, out char up) ? up : c,
                };
            return new string(upper);
        }

        // The upper cases taken, as runs of (first, last, step, what is added): each character of the scripts Windows'
        // code pages have letters of - Latin to U+024F, Greek and Cyrillic to U+04FF, the Roman numerals, the circled and
        // the full-width letters - with its invariant upper case, where that upper case's lower case is the character
        // again, but for U+023F, U+0240 and U+03F3, whose upper case .NET has and .NET Framework has not. They are
        // written out, not asked of the runtime, whose upper cases differ between .NET and .NET Framework and between
        // Windows and other systems; a test pins a hash of the whole. A character of no code page whose upper case is a
        // letter of one is not among them (U+1C80, U+1FBE, U+0345), as DAO did not take it as that letter.
        private static readonly Dictionary<char, char> UpperCases = MakeUpperCases(new (int First, int Last, int Step, int Add)[]
        {
            (0x0061, 0x007A, 1, -32),
            (0x00E0, 0x00F6, 1, -32),
            (0x00F8, 0x00FE, 1, -32),
            (0x00FF, 0x00FF, 1, 121),
            (0x0101, 0x012F, 2, -1),
            (0x0133, 0x0137, 2, -1),
            (0x013A, 0x0148, 2, -1),
            (0x014B, 0x0177, 2, -1),
            (0x017A, 0x017E, 2, -1),
            (0x0180, 0x0180, 1, 195),
            (0x0183, 0x0185, 2, -1),
            (0x0188, 0x0188, 1, -1),
            (0x018C, 0x018C, 1, -1),
            (0x0195, 0x0195, 1, 97),
            (0x0199, 0x0199, 1, -1),
            (0x019A, 0x019A, 1, 163),
            (0x019E, 0x019E, 1, 130),
            (0x01A1, 0x01A5, 2, -1),
            (0x01A8, 0x01A8, 1, -1),
            (0x01AD, 0x01AD, 1, -1),
            (0x01B0, 0x01B0, 1, -1),
            (0x01B4, 0x01B6, 2, -1),
            (0x01B9, 0x01B9, 1, -1),
            (0x01BD, 0x01BD, 1, -1),
            (0x01BF, 0x01BF, 1, 56),
            (0x01C6, 0x01C6, 1, -2),
            (0x01C9, 0x01C9, 1, -2),
            (0x01CC, 0x01CC, 1, -2),
            (0x01CE, 0x01DC, 2, -1),
            (0x01DD, 0x01DD, 1, -79),
            (0x01DF, 0x01EF, 2, -1),
            (0x01F3, 0x01F3, 1, -2),
            (0x01F5, 0x01F5, 1, -1),
            (0x01F9, 0x021F, 2, -1),
            (0x0223, 0x0233, 2, -1),
            (0x023C, 0x023C, 1, -1),
            (0x0242, 0x0242, 1, -1),
            (0x0247, 0x024F, 2, -1),
            (0x0371, 0x0373, 2, -1),
            (0x0377, 0x0377, 1, -1),
            (0x037B, 0x037D, 1, 130),
            (0x03AC, 0x03AC, 1, -38),
            (0x03AD, 0x03AF, 1, -37),
            (0x03B1, 0x03C1, 1, -32),
            (0x03C2, 0x03C2, 1, -31),
            (0x03C3, 0x03CB, 1, -32),
            (0x03CC, 0x03CC, 1, -64),
            (0x03CD, 0x03CE, 1, -63),
            (0x03D7, 0x03D7, 1, -8),
            (0x03D9, 0x03EF, 2, -1),
            (0x03F2, 0x03F2, 1, 7),
            (0x03F8, 0x03F8, 1, -1),
            (0x03FB, 0x03FB, 1, -1),
            (0x0430, 0x044F, 1, -32),
            (0x0450, 0x045F, 1, -80),
            (0x0461, 0x0481, 2, -1),
            (0x048B, 0x04BF, 2, -1),
            (0x04C2, 0x04CE, 2, -1),
            (0x04CF, 0x04CF, 1, -15),
            (0x04D1, 0x04FF, 2, -1),
            (0x2170, 0x217F, 1, -16),
            (0x24D0, 0x24E9, 1, -26),
            (0xFF41, 0xFF5A, 1, -32),
        });

        private static Dictionary<char, char> MakeUpperCases((int First, int Last, int Step, int Add)[] runs)
        {
            var upper = new Dictionary<char, char>();
            foreach (var (first, last, step, add) in runs)
                for (int c = first; c <= last; c += step) upper[(char)c] = (char)(c + add);
            return upper;
        }

        /// <summary>Whether this name's first reading has <paramref name="other"/>'s index key: a name the catalog's index takes as the same.</summary>
        internal bool HasIndexKeyOf(NameKey other)
            => _indexKeys.Count > 0 && other._indexKeys.Count > 0 && _indexKeys[0].AsSpan().SequenceEqual(other._indexKeys[0]);

        private static bool AnyEqual(List<byte[]> first, List<byte[]> second)
        {
            foreach (var a in first)
                foreach (var b in second)
                    if (a.AsSpan().SequenceEqual(b)) return true;
            return false;
        }
    }
}
