<#
.SYNOPSIS
    Makes Access 97 files in processes of Windows' ANSI code pages - 874, 932, 936, 949, 950 and 1250 to 1258 - with
    Jet 4.0's DAO 3.6 or ACE 12's DAO, and records what that DAO reads of them there and in a process of code page 1252.

.DESCRIPTION
    Jet keeps an Access 97 (Jet 3) file's text - values, and the names of tables, columns and indexes - in a code
    page, a byte or two to a character. Which code page is the machine's: the process's ANSI code page (GetACP), the
    one Windows converts text with. The file does not record it. Its header has a sort order (offset 0x3A) and a code
    page (0x3C) under the mask, and both are what CreateDatabase was given, whatever code page the text is then
    written in: access97-cp1251.mdb and access97-cp932.mdb say 1033 and 1252, General, and hold text in 1251 and
    932. The one thing seen to follow the header's code page is the database password NewPassword sets: given
    "Пароль1" with code page 1251 in a file whose header says 1252, it kept "??????1". Opening converts the password
    given with the process's code page, so access97-cp1251-password.mdb is made with dbLangCyrillic, whose header
    says 1049 and 1251. (A header of General with code page 1251 - not one of DAO's constants - made a file that
    DAO with code page 1252 could not list the tables of.)

    A process can be given a code page of its own: Windows 10 1903 and later read <activeCodePage> in an
    application's manifest, and Windows 11 takes a locale's name there (ru-RU, ja-JP). So the script builds a small
    32-bit .NET Framework program - DAO 3.6, Jet 4.0's DAO, is 32-bit only, and so is ACE 12's - once for each code
    page, with that code page in its manifest, and has it make and read the files. Nothing of this library takes part.

      access97-cp1251.mdb           made with code page 1251: a table, a Text column and an index named in Cyrillic,
                                    and rows of Cyrillic, Ukrainian, Western and Greek text.
      access97-cp932.mdb            made with code page 932: names in Japanese, and rows of kanji, katakana of both
                                    widths, Cyrillic (which code page 932 has, two bytes a letter) and Latin.
      access97-cp1251-password.mdb  made with code page 1251 and dbLangCyrillic, with a database password in Cyrillic.
      access97-cp874.mdb, access97-cp936.mdb, access97-cp949.mdb, access97-cp950.mdb, access97-cp1250.mdb and
      access97-cp1253.mdb to access97-cp1258.mdb
                                    made with each of Windows' other ANSI code pages: names in its script, and nine
                                    values, of its own text and of others'. 1258's are written as 1258 holds
                                    Vietnamese - a base letter and a combining mark (U+0300, U+0301, U+0303, U+0309,
                                    U+0323) where 1258 has not the letter with its mark - and also sought in Windows'
                                    composed forms; 1253's ς is also sought as Σ and σ.
      access97-cp932-password.mdb   made with code page 932 and dbLangJapanese, with a database password of ten
                                    Japanese characters, the 20 bytes the header holds.

    Each file's .tsv has, for each code page it was read with (the one it was made with, and 1252), every line
    prefixed by that code page:
      table / column / index        the names, as DAO's TableDefs, Fields and Indexes give them;
      row     <Id> <value>          every row of the table;
      seek    <asked> <Id or ->     a Seek on the text index for each value, and for its upper- and lower-case forms;
      tabledef <asked> <name or ->  TableDefs looked up by the table's name, and by its upper- and lower-case forms;
      password <asked> <opens or refused>;
      newpassword <password> <bytes> <set or refused>
                                    NewPassword asked, when the file is made, for a password, and for 21 and 40
                                    bytes (cp932-password), led by the code page it was made with.
    A value that DAO converted to the code page is in the file as the code page has it: a character the code page
    lacks became the character Windows' best fit gives, or a question mark.

    The files are not the same bytes on every run, so they are committed, and this script is the record of how they
    were made. Committed, each with the engine that made it: cp1251, cp932 and cp1251-password with DAO 3.6, and
    cp936, cp1250, cp1253, cp1258 and cp932-password with ACE 12, one of each kind. Run with no -OutDir, the script
    makes those, each with its engine, and writes them into the tests' Assets; any other fixture, or another engine,
    is made only into a folder given with -OutDir. Each file is made and read in a scratch folder and copied out only
    when every step succeeded, and the script exits with an error naming any that did not, leaving the files it would
    have written as they were. It needs Windows 11 (or a Windows 10 whose activeCodePage takes a locale's name), the
    .NET SDK, 32-bit DAO 3.6 (DAO.DBEngine.36, part of Windows) and 32-bit ACE 12 (DAO.DBEngine.120):
      pwsh tools/access97-code-page-fixture.ps1

    Measured with it, on Windows 11 with Jet 4.0's DAO 3.6 and ACE 12's DAO (-EngineProgId DAO.DBEngine.120): both
    engines write and read the text in the process's code page, whatever the header says - a file made with code
    page 1251 reads as "Ïðèâåò" with 1252 for the "Привет" it was given - and they key a text index in Access 97's
    General order on the bytes, so that one table of keys serves every code page. With the code page set to UTF-8
    (65001), DAO 3.6's CreateDatabase fails ("Not a valid password").

    The fixtures of 874, 936, 949, 950, 1250, 1253 to 1258 and cp932-password were made with ACE 12, which made and
    read every one. DAO 3.6 is erratic with 936, 949, 950 and cp932-password: on any run it may fail to make a file
    ("Not a valid password"), make one it cannot then read, or make and read it whole, and then its readings are ACE
    12's. In eight runs: 936 not made seven times, made but not read once; 949 not made four times, made but not
    read twice, made and read whole twice; 950 not made seven times, made but not read once; cp932-password made six
    times but its tables not listed in a process of code page 1252 ("could not find the object '•\'": 表, bytes 95
    5C, read as 1252), which ACE 12 lists, and not made twice. Where both read a file, they read it alike, line for
    line. NewPassword set a password of 20 bytes in 932 and refused one of 21 and one of 40 ("Not a valid
    password"). In 1253 DAO found the table Πόλεις by ΠΌΛΕΙς, whose keys differ (#176), and found no row of ς by Σ or
    σ. In 1258 it read and found the values and the table as they were made, with their combining marks; asked for
    a composed letter 1258 has not (Hà Nội), it converted it to ?, as Windows converts text to it, and found nothing.

.EXAMPLE
    pwsh tools/access97-code-page-fixture.ps1
    pwsh tools/access97-code-page-fixture.ps1 -Fixture cp874,cp1250 -OutDir $env:TEMP\fixtures
    pwsh tools/access97-code-page-fixture.ps1 -EngineProgId DAO.DBEngine.36 -Fixture cp936 -OutDir $env:TEMP\fixtures
#>
[CmdletBinding()]
param(
    # Where to write the files. Not given, the committed fixtures are written into tests/JackcessDotNet.Tests/Assets,
    # each made with the engine it was made with; any other fixture, or another engine, needs a folder given here.
    [string]$OutDir,
    # The DAO engine, by ProgID, for every fixture made: DAO.DBEngine.36 is Jet 4.0, DAO.DBEngine.120 the ACE 12 of
    # Access 2007. Not given, a committed fixture's own, and ACE 12 for the others.
    [string]$EngineProgId,
    # The fixtures to make, as names or one string of names with commas (every committed one when not given): cp1251,
    # cp932, cp874, cp936, cp949, cp950, cp1250, cp1253 to cp1258, cp1251-password, cp932-password.
    [string[]]$Fixture
)

$ErrorActionPreference = 'Stop'
$assets = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\JackcessDotNet.Tests\Assets'))
# The committed fixtures, and the engine each was made with.
$committed = [ordered]@{
    'cp1251' = 'DAO.DBEngine.36'; 'cp932' = 'DAO.DBEngine.36'; 'cp1251-password' = 'DAO.DBEngine.36'
    'cp936' = 'DAO.DBEngine.120'; 'cp1250' = 'DAO.DBEngine.120'; 'cp1253' = 'DAO.DBEngine.120'; 'cp1258' = 'DAO.DBEngine.120'
    'cp932-password' = 'DAO.DBEngine.120'
}
# pwsh -File passes -Fixture cp874,cp1250 as one string.
$Fixture = @($Fixture | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (-not $Fixture) { $Fixture = @($committed.Keys) }
if (-not $OutDir) {
    foreach ($name in $Fixture) {
        if (-not $committed.Contains($name)) { throw "$name is not a committed fixture: give -OutDir to make it." }
        if ($EngineProgId -and $EngineProgId -ne $committed[$name]) { throw "$name is committed as $($committed[$name]) made it: give -OutDir to make it with $EngineProgId." }
    }
    $OutDir = $assets
}
$OutDir = [IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force $OutDir | Out-Null

$program = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Fixture make <fixture> <path> <engine>      makes the file
// Fixture read <fixture> <path> <engine> <tsv> appends what DAO reads of it to the .tsv
static class Fixture
{
    [DllImport("kernel32.dll")] static extern uint GetACP();

    // dbLangGeneral: the header says sort order 1033 and code page 1252, whatever the code page of the process.
    const string General = ";LANGID=0x0409;CP=1252;COUNTRY=0";
    // dbLangCyrillic: sort order 1049 and code page 1251.
    const string Cyrillic = ";LANGID=0x0419;CP=1251;COUNTRY=0";
    // dbLangJapanese: sort order 1041 and code page 932.
    const string Japanese = ";LANGID=0x0411;CP=932;COUNTRY=0";
    const int DbVersion30 = 32, DbOpenTable = 1;

    sealed class Spec
    {
        public string Locale = General, Table, Column, Index, Password;
        public string[] Values;
        // The passwords tried besides the password itself, its lower case, the password with its bytes in code page
        // 1252, and none.
        public string[] AlsoTried = new string[0];
        // Passwords NewPassword is asked to set before the password itself, to record what it refuses.
        public string[] TooLong = new string[0];
        // Values sought besides each value and its upper and lower case.
        public string[] AlsoSought = new string[0];
    }

    // A table, a column and an index named in the code page's script, and nine values: its own text, and text of
    // others, which the code page may lack.
    static Spec Named(string table, string column, string index, params string[] values)
        => new Spec { Table = table, Column = column, Index = index, Values = values };

    static Spec With(Spec spec, params string[] alsoSought)
    {
        spec.AlsoSought = alsoSought;
        return spec;
    }

    static Spec For(string name)
    {
        switch (name)
        {
            case "cp874":  return Named("เมือง", "ชื่อ", "ตามชื่อ", "กรุงเทพ", "เชียงใหม่", "ภูเก็ต", "๑๒๓", "Abc", "café", "€100", "Москва", "xyz");
            case "cp936":  return Named("城市", "名称", "按名称", "北京", "上海", "汉字", "简体", "Москва", "ＡＢＣ", "naïve", "€100", "Abc");
            case "cp949":  return Named("도시", "이름", "이름순", "서울", "부산", "한국어", "漢字", "Москва", "ＡＢＣ", "naïve", "€100", "Abc");
            case "cp950":  return Named("城市", "名稱", "依名稱", "臺北", "高雄", "繁體", "漢字", "Москва", "ＡＢＣ", "naïve", "€100", "Abc");
            case "cp1250": return Named("Miejscowość", "Nazwa", "WgNazwy", "Łódź", "Kraków", "Žižkov", "Ąę", "Ostrava", "€100", "café", "Москва", "Abc");
            // ς is sought as Σ and σ too: .NET Framework's invariant upper case leaves ς as it is.
            case "cp1253": return With(Named("Πόλεις", "Όνομα", "ΚατάΌνομα", "Αθήνα", "Θεσσαλονίκη", "Ελλάδα", "ΆΈΉ", "ς", "€100", "café", "Москва", "Abc"),
                                       "Σ", "σ");
            case "cp1254": return Named("Şehirler", "Ad", "AdaGöre", "İstanbul", "ıspanak", "Ankara", "Iğdır", "Çorum", "€100", "café", "Москва", "Abc");
            case "cp1255": return Named("ערים", "שם", "לפישם", "ירושלים", "תל אביב", "שָׁלוֹם", "חיפה", "₪100", "€100", "café", "Москва", "Abc");
            case "cp1256": return Named("مدن", "اسم", "حسبالاسم", "القاهرة", "دبي", "مُحَمَّد", "پارسی", "€100", "café", "œuvre", "Москва", "Abc");
            case "cp1257": return Named("Miestai", "Pavadinimas", "PagalPavadinimą", "Vilnius", "Šiauliai", "Ąžuolas", "Rīga", "Tallinn", "€100", "café", "Москва", "Abc");
            // Vietnamese as 1258 holds it: a base letter it has, then a combining mark - U+0300, U+0301, U+0303, U+0309 or
            // U+0323, each a byte of 1258 - where the letter with its mark is not in 1258. Sought also as Windows'
            // composed forms (Hà Nội), which it converts to 1258 with a ? for each letter 1258 has not.
            case "cp1258": return With(Named("Tha\u0300nhPh\u00F4\u0301", "T\u00EAn", "TheoT\u00EAn",
                                            "Ha\u0300 N\u00F4\u0323i", "H\u00F4\u0300 Chi\u0301 Minh", "\u0110a\u0300 N\u0103\u0303ng", "Hu\u00EA\u0301",
                                            "Vi\u00EA\u0323t", "\u01A1\u0309", "café", "Москва", "Abc"),
                                       "Hà Nội", "Huế", "ở");
            // A password of ten characters, 20 bytes in code page 932: the header's 20, with no zero after them. DAO's
            // NewPassword refuses one of more bytes ("Not a valid password"): it is asked for 21 and 40 (TooLong).
            case "cp932-password": return new Spec
            {
                Locale    = Japanese,
                Table     = "表",
                Column    = "名前",
                Index     = "名前順",
                Password  = "パスワードパスワード",
                AlsoTried = new[] { "パスワードパスワ", "パスワードパスワードX", "パスワードパスワードパ" },
                // 21 bytes and 40: NewPassword refuses both.
                TooLong   = new[] { "パスワードパスワードX", "パスワードパスワードパスワードパスワード" },
                Values    = new[] { "はい" },
            };
            case "cp1251": return new Spec
            {
                Table  = "Города",
                Column = "Название",
                Index  = "ПоНазванию",
                Values = new[]
                {
                    "Москва",
                    "Санкт-Петербург",
                    "Ёлки",
                    "ёлки",
                    "Київ",
                    "café",
                    "€100",
                    "Ελλάδα",
                    "Abc",
                },
            };
            case "cp932": return new Spec
            {
                Table  = "都市",
                Column = "名前",
                Index  = "名前順",
                Values = new[]
                {
                    "東京",
                    "大阪",
                    "ｶﾀｶﾅ",
                    "カタカナ",
                    "Москва",
                    "москва",
                    "naïve",
                    "ABC",
                    "ＡＢＣ",
                },
            };
            case "cp1251-password": return new Spec
            {
                Locale   = Cyrillic,
                Table    = "Т",
                Column   = "Имя",
                Index    = "ПоИмени",
                Password = "Пароль1",
                Values   = new[] { "Да" },
            };
        }
        throw new ArgumentException(name);
    }

    static int Main(string[] args)
    {
        var spec = For(args[1]);
        string path = args[2];
        dynamic engine = Activator.CreateInstance(Type.GetTypeFromProgID(args[3], true));
        if (args[0] == "make") Make(engine, spec, path, args[4]);
        else Read(engine, args[1], spec, path, args[4]);
        return 0;
    }

    static void Make(dynamic engine, Spec spec, string path, string tsv)
    {
        if (File.Exists(path)) File.Delete(path);
        dynamic db = engine.CreateDatabase(path, spec.Locale, DbVersion30);
        db.Execute("CREATE TABLE [" + spec.Table + "] (Id LONG CONSTRAINT PrimaryKey PRIMARY KEY, [" + spec.Column + "] TEXT(50))");
        db.Execute("CREATE INDEX [" + spec.Index + "] ON [" + spec.Table + "] ([" + spec.Column + "])");
        dynamic rs = db.OpenRecordset(spec.Table, DbOpenTable);
        for (int i = 0; i < spec.Values.Length; i++)
        {
            rs.AddNew();
            rs.Fields["Id"].Value = i + 1;
            rs.Fields[spec.Column].Value = spec.Values[i];
            rs.Update();
        }
        rs.Close();
        db.Close();
        if (spec.Password != null)
        {
            string acp = GetACP().ToString();
            var lines = new List<string>();
            foreach (string tooLong in spec.TooLong)
            {
                db = engine.OpenDatabase(path, true, false);
                string why = null;
                try { db.NewPassword("", tooLong); }
                catch (COMException e) { why = e.Message; }
                db.Close();
                lines.Add(acp + "\tnewpassword\t" + tooLong + "\t" + Encoding.Default.GetByteCount(tooLong) + "\t" + (why == null ? "set" : "refused\t" + why));
                if (why == null)
                {
                    db = engine.OpenDatabase(path, true, false, ";pwd=" + tooLong);
                    db.NewPassword(tooLong, "");
                    db.Close();
                }
            }
            db = engine.OpenDatabase(path, true, false);
            db.NewPassword("", spec.Password);
            db.Close();
            lines.Add(acp + "\tnewpassword\t" + spec.Password + "\t" + Encoding.Default.GetByteCount(spec.Password) + "\tset");
            File.AppendAllLines(tsv, lines, new UTF8Encoding(false));
        }
    }

    static void Read(dynamic engine, string fixture, Spec spec, string path, string tsv)
    {
        string acp = GetACP().ToString();
        var lines = new List<string>();
        void Line(params object[] cells) => lines.Add(acp + "\t" + string.Join("\t", cells));

        string connect = "";
        if (spec.Password != null)
        {
            int madeIn = int.Parse(new string(fixture.Substring(2).TakeWhile(char.IsDigit).ToArray()));
            string asWestern = Encoding.GetEncoding(1252).GetString(Encoding.GetEncoding(madeIn).GetBytes(spec.Password));
            foreach (string asked in new[] { spec.Password, spec.Password.ToLowerInvariant(), asWestern, "" }.Concat(spec.AlsoTried).Distinct())
            {
                string why = null;
                try { engine.OpenDatabase(path, false, true, ";pwd=" + asked).Close(); }
                catch (COMException e) { why = e.Message; }
                if (why == null) Line("password", asked, "opens");
                else Line("password", asked, "refused", why);
                if (why == null) connect = ";pwd=" + asked;
            }
            if (connect.Length == 0) { File.AppendAllLines(tsv, lines, new UTF8Encoding(false)); return; }
        }

        dynamic db = engine.OpenDatabase(path, false, true, connect);
        string table = null;
        foreach (dynamic td in db.TableDefs)
        {
            string name = td.Name;
            if (name.StartsWith("MSys", StringComparison.Ordinal)) continue;
            table = name;
            Line("table", name);
            foreach (dynamic f in td.Fields) Line("column", name, (string)f.Name);
            foreach (dynamic ix in td.Indexes)
            {
                var fields = new List<string>();
                foreach (dynamic f in ix.Fields) fields.Add((string)f.Name);
                Line("index", name, (string)ix.Name, string.Join(",", fields));
            }
        }

        foreach (string asked in new[] { spec.Table, spec.Table.ToUpperInvariant(), spec.Table.ToLowerInvariant() }.Distinct())
        {
            string found = "-";
            try { found = (string)db.TableDefs[asked].Name; } catch (COMException) { }
            Line("tabledef", asked, found);
        }

        dynamic rs = db.OpenRecordset("SELECT * FROM [" + table + "] ORDER BY Id");
        while (!rs.EOF)
        {
            object value = rs.Fields[1].Value;
            Line("row", (int)rs.Fields["Id"].Value, value is string s ? s : "\\N");
            rs.MoveNext();
        }
        rs.Close();

        dynamic seek = db.OpenRecordset(table, DbOpenTable);
        string index = null;
        foreach (dynamic ix in db.TableDefs[table].Indexes) if (!(bool)ix.Primary) index = (string)ix.Name;
        seek.Index = index;
        foreach (string asked in spec.Values.SelectMany(v => new[] { v, v.ToUpperInvariant(), v.ToLowerInvariant() }).Concat(spec.AlsoSought).Distinct())
        {
            seek.Seek("=", asked);
            Line("seek", asked, (bool)seek.NoMatch ? "-" : ((int)seek.Fields["Id"].Value).ToString());
        }
        seek.Close();
        db.Close();
        File.AppendAllLines(tsv, lines, new UTF8Encoding(false));
    }
}
'@

$project = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net48</TargetFramework>
    <PlatformTarget>x86</PlatformTarget>
    <LangVersion>latest</LangVersion>
    <ApplicationManifest>app.manifest</ApplicationManifest>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Microsoft.CSharp" />
  </ItemGroup>
</Project>
'@

$manifest = @'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="Fixture.app"/>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">LOCALE</activeCodePage>
    </windowsSettings>
  </application>
</assembly>
'@

$work = Join-Path ([IO.Path]::GetTempPath()) ('access97-code-page-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$failed = @()
try {
    # Each fixture, and the locale whose code page it is made with.
    $locales = [ordered]@{
        'cp1251' = 'ru-RU'; 'cp932' = 'ja-JP'; 'cp1251-password' = 'ru-RU'
        'cp874' = 'th-TH'; 'cp936' = 'zh-CN'; 'cp949' = 'ko-KR'; 'cp950' = 'zh-TW'; 'cp1250' = 'pl-PL'; 'cp1253' = 'el-GR'
        'cp1254' = 'tr-TR'; 'cp1255' = 'he-IL'; 'cp1256' = 'ar-SA'; 'cp1257' = 'lt-LT'; 'cp1258' = 'vi-VN'
        'cp932-password' = 'ja-JP'
    }
    foreach ($name in $Fixture) { if (-not $locales.Contains($name)) { throw "No fixture is named $name." } }

    # The program, built once for each code page: Legacy is the machine's own (1252 where this was measured).
    $exe = @{}
    foreach ($locale in @('Legacy') + @($Fixture | ForEach-Object { $locales[$_] }) | Select-Object -Unique) {
        $dir = Join-Path $work $locale
        New-Item -ItemType Directory $dir | Out-Null
        Set-Content (Join-Path $dir 'Fixture.cs') $program -Encoding utf8
        Set-Content (Join-Path $dir 'Fixture.csproj') $project -Encoding utf8
        Set-Content (Join-Path $dir 'app.manifest') $manifest.Replace('LOCALE', $locale) -Encoding utf8
        dotnet build (Join-Path $dir 'Fixture.csproj') -c Release -o (Join-Path $dir 'out') -nologo -v q | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "The program for $locale did not build." }
        $exe[$locale] = Join-Path $dir 'out\Fixture.exe'
    }

    # Each fixture is made and read in the scratch folder, and copied out only when every step succeeded: a failure
    # leaves the files in -OutDir as they were.
    foreach ($name in $Fixture) {
        $locale = $locales[$name]
        $engine = if ($EngineProgId) { $EngineProgId } elseif ($committed.Contains($name)) { $committed[$name] } else { 'DAO.DBEngine.120' }
        $codePage = $name -replace '^cp(\d+).*', '$1'
        $mdb = Join-Path $work "access97-$name.mdb"
        $tsv = Join-Path $work "access97-$name.tsv"
        $header = "# What $engine (32-bit) reads of access97-$name.mdb, made with code page $codePage by tools/access97-code-page-fixture.ps1, with each code page it was read with first on each line. \N is a null."
        [IO.File]::WriteAllText($tsv, $header + "`n", (New-Object Text.UTF8Encoding $false))
        & $exe[$locale] make $name $mdb $engine $tsv
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "$name was not made with $engine in code page $codePage."
            $failed += "$name (made)"
            continue
        }
        $read = $true
        foreach ($reader in $locale, 'Legacy') {
            $copy = Join-Path $work "$name-$reader.mdb"
            Copy-Item $mdb $copy
            & $exe[$reader] read $name $copy $engine $tsv
            if ($LASTEXITCODE -ne 0) { Write-Warning "$name was not read with $engine in the code page of $reader."; $read = $false }
        }
        if (-not $read) { $failed += "$name (read)"; continue }
        # File.AppendAllLines ends lines with CRLF; the repository's text files are LF.
        [IO.File]::WriteAllText($tsv, [IO.File]::ReadAllText($tsv).Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
        Copy-Item $mdb (Join-Path $OutDir "access97-$name.mdb") -Force
        Copy-Item $tsv (Join-Path $OutDir "access97-$name.tsv") -Force
        "$name -> $(Join-Path $OutDir "access97-$name.mdb") ($engine)"
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
if ($failed) {
    Write-Error "Not made: $($failed -join ', ')." -ErrorAction Continue
    exit 1
}
