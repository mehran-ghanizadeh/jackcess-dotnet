<#
.SYNOPSIS
    Records which rows ACE finds for text longer than 255 characters, or equal to a row's text in its first 255
    characters only: in a Text(255) column and a Memo column, through an index and without one, in General and in
    General - Legacy.

.DESCRIPTION
    An index key holds a value's first 255 characters only. This script asks Microsoft's engine what its = and its
    Seek take as equal past them (#179). Nothing of this library takes part.

    For each order it makes a database with ACE's DAO (DAO.DBEngine.120, 64-bit) - General: a copy of
    tests/corpus/V2010/common1V2010.accdb; General - Legacy: a Jet4 .mdb DAO creates - and in it a table L of
    Id (Long, primary key), Keyed and Plain (Text(255)), MemoKeyed and MemoPlain (Memo). Keyed and MemoKeyed have an
    index each; Plain and MemoPlain have none. The script checks the text columns' sort orders in the file. A row of
    text has the same value in Keyed and Plain, a row of a Memo the same value in MemoKeyed and MemoPlain, and 300
    rows of short values in all four make an index worth the engine's using.

    Then, for each value asked and each column, it records the rows found:
      literal       ACE's OLE DB provider: SELECT Id FROM L WHERE <column> = '<value>'
      varwchar      the same, the value a parameter of OleDbType.VarWChar
      longvarwchar  the same, the value a parameter of OleDbType.LongVarWChar
      seek          DAO's Seek "=" on the column's index, the table opened as dbOpenTable (Keyed and MemoKeyed only)

    A value is written as runs: 'a*255+x*45' is 255 of a then 45 of x; 'sp' is a space, and u00DF the character of
    that code point.

    Measured with it, with Microsoft 365's ACE 16.0.20729.20014 (64-bit) on Windows 11; the three forms of = gave
    the same answers everywhere, and no answer was an error.
      - The = on a column without an index (Plain, MemoPlain), in both orders, compares the whole value as the sort
        order compares text, its trailing spaces dropped: a*255+b and a*256 find nothing in Text(255); in a Memo,
        a*255+x*45 finds itself and a*255+X*45 and not a*255+y*45, a*255+x*44 or a*255+x*46 find nothing, and
        a*255 finds a*255 and a*255+sp*45.
      - Seek on the Text(255) column's index finds what that = finds, in both orders.
      - Seek on the Memo's index compares the key of the whole value asked, its trailing spaces dropped, with the
        key of the row's first 255 characters: a*255 finds the first of the rows that begin with it (a*255+x*45),
        and a value longer than 255 characters but for trailing spaces finds nothing, not even itself.
      - The = on an indexed column differs by order. In General - Legacy it compares the keys of the first 255
        characters of a Text value (a*255+b finds a*255), and a Memo as Seek does, finding every row that begins
        with a 255-character value. In General it found nothing at all for a value of 255 characters or more -
        a*255 does not find a*255 in Text(255) - and found the short values as the = without an index does.
      - ß is ss in all of them, where the value's first 255 characters end too: the = without an index finds the
        Text value x*254+ß by x*254+ss (256 characters), and the Memo y*200+ß*100 by y*200+ss*100, as does Seek on
        the Text column.
      - In both orders every way of asking tells apart what Access 97's keys take as one (#182): the control
        characters U+0001, U+0002 and U+0003, x and x with one of them after it, a line break of CR LF, of LF and of
        CR CR, a hyphen and a dash, ' and ’, co-op and coop.
    The results are in the .tsv the script writes.

    Run it in Windows PowerShell 5.1, which has System.Data.OleDb, with a 64-bit ACE:
      powershell.exe -File tools\ace-long-text-equality.ps1 -Out tests\JackcessDotNet.Tests\Assets\ace-long-text-equality.tsv

.PARAMETER Out
    The .tsv to write: a header of # lines, then one line per answer: the order, the way it was asked, the column,
    the value asked as runs, and the Ids found (comma-separated, "-" for none) or "error: " and ACE's message.

.PARAMETER Provider
    The OLE DB provider: Microsoft.ACE.OLEDB.16.0 by default.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Out,
    [string] $Provider = 'Microsoft.ACE.OLEDB.16.0'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data
$Out = [IO.Path]::GetFullPath($Out)

# 'a*255+x*45' -> 255 of a, then 45 of x; 'sp' is a space; a run without '*' is its text once.
function Text([string] $spec) {
    $text = New-Object Text.StringBuilder
    foreach ($run in $spec.Split('+')) {
        $what, $times = $run.Split('*')
        if ($what -eq 'sp') { $what = ' ' }
        elseif ($what -match '^u[0-9A-F]{4}$') { $what = [string][char][Convert]::ToInt32($what.Substring(1), 16) }
        $n = 1; if ($times) { $n = [int]$times }
        for ($i = 0; $i -lt $n; $i++) { [void]$text.Append($what) }
    }
    $text.ToString()
}

# The rows, by Id (a string: an ordered dictionary takes an int as a position): the text of Keyed and Plain, and the text of MemoKeyed and MemoPlain.
$textRows = [ordered]@{
    '1' = 'a*255'; '2' = 'a*254+b'; '3' = 'abc'; '4' = 'pad+sp*3'; '30' = 'x*254+u00DF'
    # Values whose keys in Access 97's order are one, and other characters Access keys by little or nothing (#182).
    '5' = 'u0001'; '6' = 'u0002'; '7' = 'u0003'; '8' = 'AA+u000D+u000A+AA'; '9' = 'AA+u000A+AA'; '10' = 'AA+u000D+u000D+AA'
    '20' = 'a+-+b'; '21' = 'a+u2013+b'; '22' = 'its'; '23' = 'it+u2019+s'; '24' = 'co-op'; '25' = 'coop'; '26' = 'x+u0001'
    '27' = 'x+u0002'
}
$memoRows = [ordered]@{
    '11' = 'a*255+x*45'; '12' = 'a*255+y*45'; '13' = 'a*255+X*45'; '14' = 'a*255'; '15' = 'a*255+sp*45'
    '16' = 'pad+sp*3'; '17' = 'a*300+b'; '18' = 'a*255+x*44+y'; '19' = 'ABC'
    # A character keyed as two letters, where the first 255 characters end or before them.
    '31' = 'x*254+u00DF+t*10'; '32' = 'y*200+u00DF*100'
}
$asked = @(
    # ß, keyed as ss, where the first 255 characters end, and before them.
    'x*254+ss', 'x*254+SS', 'x*254+u00DF', 'x*254+ss+t*10', 'x*254+u00DF+t*10', 'y*200+ss*100', 'y*200+u00DF*100',
    'y*200+ss*27+s',
    # Control characters, line breaks, dashes and quotes (#182).
    'u0001', 'u0002', 'u0003', 'AA+u000D+u000A+AA', 'AA+u000A+AA', 'AA+u000D+u000D+AA', 'a+-+b', 'a+u2013+b', 'its',
    'it+u2019+s', 'co-op', 'coop', 'x+u0001', 'x+u0002', 'x',
    # Past a Text(255) column's length.
    'a*255', 'a*255+b', 'a*255+sp', 'a*255+sp*3', 'a*255+sp*300', 'A*255', 'A*255+B', 'a*256', 'a*254+b', 'a*254+B',
    'abc', 'ABC', 'pad', 'pad+sp', 'abc+sp*300',
    # Memo values that are one in their first 255 characters.
    'a*255+x*45', 'a*255+X*45', 'A*255+x*45', 'a*255+y*45', 'a*255+Y*45', 'a*255+x*44', 'a*255+x*46',
    'a*255+x*45+sp*3', 'a*255+x*44+y', 'a*255+x*44+Y', 'a*255+sp*45', 'a*255+sp*10', 'a*255+sp*46',
    'a*300+b', 'a*300+B', 'a*300', 'a*301+b'
)

$dir = Join-Path ([IO.Path]::GetTempPath()) ('ace-long-text-equality-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $dir | Out-Null
$lines = New-Object 'System.Collections.Generic.List[string]'
$aceVersion = '?'
$ace = Get-Item 'C:\Program Files\Microsoft Office\root\VFS\ProgramFilesCommonX64\Microsoft Shared\OFFICE16\ACECORE.DLL' -ErrorAction SilentlyContinue
if ($ace) { $aceVersion = $ace.VersionInfo.FileVersion }

# The sort orders of the columns of the table definition that has a column named 'MemoPlain' (Jet4 layout).
function SortOrders([string] $path) {
    $file = [IO.File]::ReadAllBytes($path)
    $needle = [Text.Encoding]::Unicode.GetBytes('MemoPlain')
    for ($n = 2; $n -lt $file.Length / 4096; $n++) {
        $at = $n * 4096
        if ($file[$at] -ne 2 -or $file[$at + 1] -ne 1) { continue }
        $page = New-Object byte[] 4096
        [Buffer]::BlockCopy($file, $at, $page, 0, 4096)
        $hex = [BitConverter]::ToString($page).Replace('-', '')
        if (-not $hex.Contains([BitConverter]::ToString($needle).Replace('-', ''))) { continue }
        $numCols = [BitConverter]::ToInt16($page, 45)
        $numReal = [BitConverter]::ToInt32($page, 51)
        $pos = 63 + $numReal * 12
        $orders = @()
        for ($i = 0; $i -lt $numCols; $i++) {
            if ($page[$pos] -in 10, 12) { $orders += [BitConverter]::ToString($page, $pos + 11, 4).Replace('-', '') }
            $pos += 25
        }
        return $orders
    }
    throw "No table definition has a column MemoPlain in $path."
}

foreach ($order in 'General', 'GeneralLegacy') {
    if ($order -eq 'General') { $path = Join-Path $dir 'general.accdb'; $expected = '09040001' }
    else { $path = Join-Path $dir 'general-legacy.mdb'; $expected = '09040000' }

    $dbe = New-Object -ComObject DAO.DBEngine.120
    $daoVersion = $dbe.Version
    if ($order -eq 'General') {
        Copy-Item (Join-Path $PSScriptRoot '..\tests\corpus\V2010\common1V2010.accdb') $path
        Set-ItemProperty $path -Name IsReadOnly -Value $false
        $db = $dbe.OpenDatabase($path)
    }
    else { $db = $dbe.CreateDatabase($path, ';LANGID=0x0409;CP=1252;COUNTRY=0', 64) }
    $db.Execute('CREATE TABLE L (Id LONG CONSTRAINT pkL PRIMARY KEY, Keyed TEXT(255), Plain TEXT(255), MemoKeyed MEMO, MemoPlain MEMO)')
    $db.Execute('CREATE INDEX ByKeyed ON L (Keyed)')
    $db.Execute('CREATE INDEX ByMemo ON L (MemoKeyed)')
    $rs = $db.OpenRecordset('L', 1)   # dbOpenTable
    foreach ($id in $textRows.Keys) {
        $rs.AddNew(); $rs.Fields.Item('Id').Value = [int]$id
        $rs.Fields.Item('Keyed').Value = [string](Text $textRows[$id]); $rs.Fields.Item('Plain').Value = [string](Text $textRows[$id])
        $rs.Update()
    }
    foreach ($id in $memoRows.Keys) {
        $rs.AddNew(); $rs.Fields.Item('Id').Value = [int]$id
        $rs.Fields.Item('MemoKeyed').Value = [string](Text $memoRows[$id]); $rs.Fields.Item('MemoPlain').Value = [string](Text $memoRows[$id])
        $rs.Update()
    }
    for ($i = 0; $i -lt 300; $i++) {
        $filler = 'f' + $i.ToString('000')
        $rs.AddNew(); $rs.Fields.Item('Id').Value = [int](1000 + $i)
        foreach ($c in 'Keyed', 'Plain', 'MemoKeyed', 'MemoPlain') { $rs.Fields.Item($c).Value = [string]$filler }
        $rs.Update()
    }
    $rs.Close()

    $seek = $db.OpenRecordset('L', 1)
    foreach ($spec in $asked) {
        foreach ($pair in @(@('Keyed', 'ByKeyed'), @('MemoKeyed', 'ByMemo'))) {
            $seek.Index = $pair[1]
            try {
                $seek.Seek('=', [string](Text $spec))
                $found = '-'; if (-not $seek.NoMatch) { $found = [string]$seek.Fields.Item('Id').Value }
            }
            catch { $found = 'error: ' + $_.Exception.InnerException.Message; if (-not $_.Exception.InnerException) { $found = 'error: ' + $_.Exception.Message } }
            $lines.Add("$order`tseek`t$($pair[0])`t$spec`t$found")
        }
    }
    $seek.Close()
    $db.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($dbe)
    $db = $null; $dbe = $null
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()

    $orders = SortOrders $path
    if ($orders.Count -ne 4 -or ($orders | Where-Object { $_ -ne $expected })) { throw "L's text columns sort in $($orders -join ', '), not $expected ($order)." }

    $connection = New-Object System.Data.OleDb.OleDbConnection("Provider=$Provider;OLE DB Services=-4;Data Source=$path")
    $connection.Open()
    try {
        foreach ($spec in $asked) {
            $value = Text $spec
            foreach ($column in 'Keyed', 'Plain', 'MemoKeyed', 'MemoPlain') {
                foreach ($form in 'literal', 'varwchar', 'longvarwchar') {
                    $command = $connection.CreateCommand()
                    if ($form -eq 'literal') { $command.CommandText = "SELECT Id FROM L WHERE $column = '" + $value.Replace("'", "''") + "' ORDER BY Id" }
                    else {
                        $command.CommandText = "SELECT Id FROM L WHERE $column = ? ORDER BY Id"
                        $type = [System.Data.OleDb.OleDbType]::VarWChar
                        if ($form -eq 'longvarwchar') { $type = [System.Data.OleDb.OleDbType]::LongVarWChar }
                        $p = New-Object System.Data.OleDb.OleDbParameter('p', $type)
                        $p.Size = $value.Length
                        $p.Value = $value
                        [void]$command.Parameters.Add($p)
                    }
                    try {
                        $ids = New-Object 'System.Collections.Generic.List[string]'
                        $reader = $command.ExecuteReader()
                        while ($reader.Read()) { $ids.Add([string]$reader.GetInt32(0)) }
                        $reader.Close()
                        $found = '-'; if ($ids.Count) { $found = $ids -join ',' }
                    }
                    catch { $found = 'error: ' + $_.Exception.InnerException.Message; if (-not $_.Exception.InnerException) { $found = 'error: ' + $_.Exception.Message } }
                    $lines.Add("$order`t$form`t$column`t$spec`t$found")
                }
            }
        }
    }
    finally { $connection.Dispose() }
}

$header = @(
    "# Which rows ACE finds for text that is one with a row's in its first 255 characters (#179): ACE $aceVersion, 64-bit,"
    "# through $Provider and DAO $daoVersion (DAO.DBEngine.120). Made by tools/ace-long-text-equality.ps1."
    "# Rows of Keyed and Plain (Text(255)): " + (($textRows.Keys | ForEach-Object { "$_ $($textRows[$_])" }) -join '; ')
    "# Rows of MemoKeyed and MemoPlain (Memo): " + (($memoRows.Keys | ForEach-Object { "$_ $($memoRows[$_])" }) -join '; ')
    "# Rows 1000 to 1299 hold f000 to f299 in all four. Keyed and MemoKeyed have an index; Plain and MemoPlain none."
    "# order<TAB>how asked<TAB>column<TAB>value asked, as runs ('sp' a space)<TAB>Ids found, '-' for none"
)
[IO.File]::WriteAllText($Out, (($header + $lines) -join "`n") + "`n", (New-Object Text.UTF8Encoding($false)))
Write-Host "$($lines.Count) answers written to $Out"

# ACE lets go of the file a moment after its connection is closed.
for ($try = 0; $try -lt 50 -and (Test-Path $dir); $try++) {
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    try { Remove-Item -Recurse -Force $dir -ErrorAction Stop } catch { Start-Sleep -Milliseconds 200 }
}
if (Test-Path $dir) { Write-Warning "The scratch databases are still held, and are left at $dir" }
