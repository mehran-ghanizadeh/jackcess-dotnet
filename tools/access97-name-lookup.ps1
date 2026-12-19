<#
.SYNOPSIS
    Makes one Access 97 file of tables, columns and indexes named in code pages 1252, 1253, 1251, 1250, 1257, 1256
    and 1254, and records which names Jet 4.0's and ACE 12's DAO find each by, in a process of each of those code
    pages.

.DESCRIPTION
    DAO's name lookup in an Access 97 file was found to take as one names whose keys in Access 97's General order
    differ: in code page 1253 it found the table Πόλεις by ΠΌΛΕΙς (#176). This script asks it, for a table, a column
    and an index, which names it takes as one with a name, in code pages whose case pairs are not 1252's, and in 1252.
    Nothing of this library takes part.

    A small 32-bit .NET Framework program is built once for each code page, with the code page's locale in its
    manifest (as tools/access97-code-page-fixture.ps1 does): Legacy, the machine's own, for 1252, el-GR for 1253,
    ru-RU for 1251, pl-PL for 1250, lt-LT for 1257, ar-SA for 1256 and tr-TR
    for 1254. DAO 3.6 (Jet 4.0) makes access97-names.mdb in Access 97's
    format (dbVersion30) and General order in the first, and each program in turn adds its names: for each name, a
    table of that name with a Text(10) column of that name and an index of that name on it. Each name starts with a
    letter of its code page's own (w, g, r, c, l, z, k), so that no two code pages' names are one. Then each program, with
    Jet 4.0's DAO and with ACE 12's, looks each table up in TableDefs, its column in the table's Fields and its index
    in its Indexes, by the name and by the other forms of it below, and asks for the table and the column in SQL.

    access97-names.tsv has a line for each lookup:
      <code page> <engine's ProgID> <table|column|index> <name> <asked> <the name found, or ->
    a name as the C# literal of it in the program below, \uXXXX for a character outside ASCII; and for SQL
      <code page> <engine's ProgID> <sql-table|sql-column> <name> <asked> <rows or ->
    whether SELECT * FROM [asked], or SELECT [asked] FROM [name], ran.

    Measured with it, on Windows 11 with Jet 4.0's DAO 3.6 and ACE 12's DAO, 32-bit, the two engines alike but for
    one SQL column lookup: in 1257, ACE 12's SQL found the column lÆra by lAEra and Jet 4.0's did not. DAO's lookups
    differ from each other.
      - TableDefs takes a table's name as one with another that is the same but for case, in every code page:
        Πόλεις is ΠΌΛΕΙς, ΠΌΛΕΙΣ and Πόλεισ in 1253, Чай is чай and Їжак їжак in 1251, Łódź is łódź in 1250, Ŗīga is
        ŗīga in 1257 - the bytes of each of those pairs are not a case pair in 1252 - and à is À in 1256, which has
        no À. Nothing else: not Straße and STRASSE, a-b and a–b, Æra and AEra, a b and a with a no-break space, nor a
        letter and its unaccented letter; nor the micro sign µ and μ or Μ in 1253, which has all three, nor µ and Μ
        in 1252, nor ƒ and Ƒ; nor in 1254 the dotless ı and I, nor the dotted İ and i; nor letters of no code page
        whose upper case .NET makes a letter of one: ſ and S in 1252, ϐ and Β, ϖ and Π, U+1FBE and U+0345 and Ι in
        1253, U+1C80 and В in 1251. It took ÿ as Ÿ in 1252. With tables ss and Ί in 1253, TableDefs found Ί by ί: the other case, and not the name
        of ί's byte's key (ß's).
      - SQL's FROM takes a table's name as one with another of the same key in Access 97's General order of its
        bytes, read as code page 1252: Straße is STRASSE, a-b is a–b and a—b, a b is a with a no-break space, and
        in 1253 ί (the byte of ß) is ss; and not ΠΌΛΕΙς for Πόλεις, nor чай for Чай.
      - Fields and Indexes take a column's and an index's name as one with another of the same key in General -
        Legacy's order: the same but for case, in every code page, and Straße STRASSE and Æra AEra, in 1257 as in
        1252; not a-b and a–b, ί and ss, a b and a with a no-break space, nor a letter and its unaccented letter.
        SQL found fewer columns than Fields (not Πόλεις by ΠΌΛΕΙς, Чай by чай, nor à by À), and none that Fields did
        not.
      - SQL also found a table by a name with a character the code page has not, which Windows' best fit makes one
        it has: wxµ by wxμ and wƒa by wƑa in 1252. TableDefs found neither.

    It needs Windows 11 (or a Windows 10 whose activeCodePage takes a locale's name), the .NET SDK, and 32-bit DAO 3.6
    (DAO.DBEngine.36, part of Windows) and ACE 12's DAO (DAO.DBEngine.120):
      pwsh tools/access97-name-lookup.ps1

.EXAMPLE
    pwsh tools/access97-name-lookup.ps1
#>
[CmdletBinding()]
param(
    # Where to write the files (tests/JackcessDotNet.Tests/Assets when not given).
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot '..\tests\JackcessDotNet.Tests\Assets' }
$OutDir = [IO.Path]::GetFullPath($OutDir)

$program = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Names make <code page> <path>                  adds the code page's names, making the file if it is not there
// Names read <code page> <path> <engine> <tsv>   appends what the engine finds to the .tsv
static class Names
{
    const string General = ";LANGID=0x0409;CP=1252;COUNTRY=0";
    const int DbVersion30 = 32, DbText = 10;

    // For each code page, each name and the other forms of it asked.
    static (string Name, string[] Asked)[] Of(string codePage)
    {
        switch (codePage)
        {
            case "1253": return new[]
            {
                ("gΠόλεις", new[] { "gΠΌΛΕΙς", "gΠΌΛΕΙΣ", "gπόλεις", "gΠΟΛΕΙΣ", "gΠολεις", "gΠόλεισ" }),
                ("gαβγ",    new[] { "gΑΒΓ", "gάβγ" }),
                ("gΏρα",    new[] { "gώρα", "gΏΡΑ", "gΩρα" }),
                ("gα-β",    new[] { "gα–β", "gΑ—Β", "gαβ" }),
                ("gί",      new[] { "gss", "gSS", "gΊ", "gι" }),
                // The micro sign and the letter mu, both in 1253 (B5 and EC), and capital mu.
                ("gµa",  new[] { "gμa", "gΜA", "gΜa" }),
                ("gμb",  new[] { "gµb", "gΜb", "gΜB" }),
                // Two tables, one with the name asked for in another case (Ί for ί) and one of its bytes' key (ss
                // for ί, the byte of ß), and neither of the name itself: which one does each lookup find?
                ("gtss",    new[] { "gtί" }),
                ("gtΊ",     new[] { "gtί" }),
                // Characters of no code page whose upper case .NET makes a letter of 1253: ϐ, ϖ, ι (U+1FBE) and
                // the combining ypogegrammeni (U+0345).
                ("gΒa",     new[] { "g\u03D0a" }),
                ("gΠb",     new[] { "g\u03D6b" }),
                ("gΙc",     new[] { "g\u1FBEc", "g\u0345c", "gιc" }),
            };
            case "1251": return new[]
            {
                ("rЧай",    new[] { "rчай", "rЧАЙ", "rчАй" }),
                ("rЁлка",   new[] { "rёлка", "rЁЛКА", "rЕлка" }),
                ("rМосква", new[] { "rмосква", "rМОСКВА" }),
                ("rЇжак",   new[] { "rїжак", "rЇЖАК", "rІжак" }),
                ("rа-б",    new[] { "rа–б", "rА—Б", "rаб" }),
                ("rя",      new[] { "rss", "rЯ" }),
                // U+1C80, a form of в in no code page, whose upper case .NET makes В.
                ("rВa",     new[] { "r\u1C80a", "rвa" }),
            };
            case "1250": return new[]
            {
                ("cŘeka",   new[] { "cřeka", "cŘEKA", "cReka" }),
                ("cŁódź",   new[] { "cłódź", "cŁÓDŹ", "cLodz", "cŁodz" }),
                ("cŹle",    new[] { "cźle", "cŹLE", "cZle" }),
                ("cŤava",   new[] { "cťava", "cTava" }),
                ("cŮl",     new[] { "cůl", "cUl" }),
            };
            case "1252": return new[]
            {
                ("wStraße", new[] { "wSTRASSE", "wstrasse", "wSTRAßE" }),
                ("wa-b",    new[] { "wa–b", "wA—B", "wab" }),
                ("wÆra",    new[] { "wAEra", "wæra" }),
                ("wcafé",   new[] { "wcafe", "wCAFÉ" }),
                // The micro sign, whose upper case is not in 1252, and ƒ, whose upper case Ƒ is not either.
                ("wxµ",   new[] { "wxΜ", "wxM", "wxμ" }),
                ("wƒa",   new[] { "wƑa", "wFa", "wfa" }),
                ("wa b",    new[] { "wa b", "wA B" }),
                // ſ, in no code page, whose upper case .NET makes S; and ÿ, whose upper case Ÿ is in 1252.
                ("wSa",     new[] { "w\u017Fa", "wsa" }),
                ("wÿb",     new[] { "wŸb" }),
            };
            case "1254": return new[]
            {
                // The dotless ı and the dotted İ, and the other i and I.
                ("kıb",     new[] { "kIb", "kib", "kİb" }),
                ("kic",     new[] { "kİc", "kIc", "kıc" }),
            };
            case "1256": return new[]
            {
                // Latin letters of 1256 whose upper case 1256 has not.
                ("zàb",   new[] { "zÀb", "zAb", "zab" }),
                ("zçé", new[] { "zÇÉ", "zce" }),
            };
            default: return new[]   // 1257
            {
                ("lŽąsis",  new[] { "lžąsis", "lŽĄSIS", "lZasis" }),
                ("lŖīga",   new[] { "lŗīga", "lŖĪGA", "lRiga" }),
                ("lÆra",    new[] { "læra", "lAEra", "lAERA", "laera" }),
                ("lØla",    new[] { "løla", "lOla" }),
            };
        }
    }

    static int Main(string[] args)
    {
        string codePage = args[1], path = args[2];
        if (args[0] == "make") Make(codePage, path);
        else Read(codePage, path, args[3], args[4]);
        return 0;
    }

    static dynamic Engine(string progId) => Activator.CreateInstance(Type.GetTypeFromProgID(progId, true));

    static void Make(string codePage, string path)
    {
        dynamic engine = Engine("DAO.DBEngine.36");
        dynamic db = File.Exists(path) ? engine.OpenDatabase(path) : engine.CreateDatabase(path, General, DbVersion30);
        foreach (var (name, _) in Of(codePage))
        {
            dynamic table = db.CreateTableDef(name);
            table.Fields.Append(table.CreateField(name, DbText, 10));
            dynamic index = table.CreateIndex(name);
            index.Fields.Append(index.CreateField(name));
            table.Indexes.Append(index);
            db.TableDefs.Append(table);
        }
        db.Close();
    }

    static string Literal(string s)
    {
        var text = new StringBuilder();
        foreach (char c in s) text.Append(c < 0x20 || c > 0x7E ? "\\u" + ((int)c).ToString("X4") : c.ToString());
        return text.ToString();
    }

    static void Read(string codePage, string path, string progId, string tsv)
    {
        var lines = new List<string>();
        dynamic db = Engine(progId).OpenDatabase(path, false, true);
        foreach (var (name, others) in Of(codePage))
        {
            foreach (string asked in new[] { name }.Concat(others))
            {
                foreach (string kind in new[] { "table", "column", "index" })
                {
                    string found;
                    try
                    {
                        dynamic table = db.TableDefs[kind == "table" ? asked : name];
                        found = kind == "table" ? (string)table.Name
                              : kind == "column" ? (string)table.Fields[asked].Name
                              : (string)table.Indexes[asked].Name;
                    }
                    catch (COMException) { found = "-"; }
                    lines.Add(string.Join("\t", codePage, progId, kind, Literal(name), Literal(asked), found == "-" ? "-" : Literal(found)));
                }
                // SQL: the table, and the column of the table, by the name asked. Its rows' count, or "-" for a failure.
                foreach (string kind in new[] { "sql-table", "sql-column" })
                {
                    string found;
                    try
                    {
                        dynamic rows = db.OpenRecordset(kind == "sql-table"
                            ? "SELECT * FROM [" + asked + "]"
                            : "SELECT [" + asked + "] FROM [" + name + "]");
                        found = "rows";
                        rows.Close();
                    }
                    catch (COMException e) { found = "-"; Console.Error.WriteLine(codePage + " " + kind + " " + Literal(asked) + ": " + e.Message); }
                    lines.Add(string.Join("\t", codePage, progId, kind, Literal(name), Literal(asked), found));
                }
            }
        }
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
  <assemblyIdentity version="1.0.0.0" name="Names.app"/>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <activeCodePage xmlns="http://schemas.microsoft.com/SMI/2019/WindowsSettings">LOCALE</activeCodePage>
    </windowsSettings>
  </application>
</assembly>
'@

$codePages = [ordered]@{ '1252' = 'Legacy'; '1253' = 'el-GR'; '1251' = 'ru-RU'; '1250' = 'pl-PL'; '1257' = 'lt-LT'; '1256' = 'ar-SA'; '1254' = 'tr-TR' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('access97-name-lookup-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    $exes = @{}
    foreach ($codePage in $codePages.Keys) {
        $dir = Join-Path $work $codePage
        New-Item -ItemType Directory $dir | Out-Null
        Set-Content (Join-Path $dir 'Names.cs') $program -Encoding utf8
        Set-Content (Join-Path $dir 'Names.csproj') $project -Encoding utf8
        Set-Content (Join-Path $dir 'app.manifest') $manifest.Replace('LOCALE', $codePages[$codePage]) -Encoding utf8
        dotnet build (Join-Path $dir 'Names.csproj') -c Release -o (Join-Path $dir 'out') -nologo -v q | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "The program for $codePage did not build." }
        $exes[$codePage] = Join-Path $dir 'out\Names.exe'
    }

    $mdb = Join-Path $OutDir 'access97-names.mdb'
    $tsv = Join-Path $OutDir 'access97-names.tsv'
    if (Test-Path $mdb) { Remove-Item $mdb }
    foreach ($codePage in $codePages.Keys) {
        & $exes[$codePage] make $codePage $mdb
        if ($LASTEXITCODE -ne 0) { throw "The names of $codePage were not made." }
    }
    $header = "# Which names Jet 4.0 (DAO.DBEngine.36) and ACE 12 (DAO.DBEngine.120), 32-bit, find a table, a column and an index of access97-names.mdb by, in a process of each code page, by tools/access97-name-lookup.ps1."
    [IO.File]::WriteAllText($tsv, $header + "`n", (New-Object Text.UTF8Encoding $false))
    foreach ($codePage in $codePages.Keys) {
        foreach ($engine in 'DAO.DBEngine.36', 'DAO.DBEngine.120') {
            $copy = Join-Path $work "$codePage-$engine.mdb"
            Copy-Item $mdb $copy
            & $exes[$codePage] read $codePage $copy $engine $tsv
            if ($LASTEXITCODE -ne 0) { throw "$codePage was not read with $engine." }
        }
    }
    # File.AppendAllLines ends lines with CRLF; the repository's text files are LF.
    [IO.File]::WriteAllText($tsv, [IO.File]::ReadAllText($tsv).Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
    "names -> $mdb"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
