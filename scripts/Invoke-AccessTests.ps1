#Requires -Version 7.0
# Runs the built Access referee tests (tests/JackcessDotNet.AccessTests), one test class - or piece of one - to a
# process, and runs a process again if it died inside the Access Database Engine.
#
# It runs the test executable itself (bin\Release\net48\JackcessDotNet.AccessTests.exe, xUnit.net v3's own runner),
# so it needs the build and no .NET SDK: CI builds once and hands the binaries to the shards. Each process writes an
# xUnit.net XML report, which is what is read for the number of tests it ran and for how each failed.
#
#   dotnet build tests/JackcessDotNet.AccessTests -c Release
#   ./scripts/Invoke-AccessTests.ps1 -Parallel 2
#
# The Access Database Engine 2016 redistributable - what CI installs - has killed test processes with exit code
# -1073740771 (0xC000041D) and no test failed. A crash dump showed where: an access violation in
# mso99Lwin32client.dll, called from mso40uiwin32client.dll, in a window callback on a thread ACEOLEDB.DLL starts for
# itself. None of this repository's code nor the test platform's is on that thread, and it has not happened on a
# machine with Microsoft 365's Access.
#
# The longer a process uses that engine the likelier it dies, so each test class has a process of its own. A death
# costs that class alone, and it is run again, up to twice, with a warning on the run each time. A test that fails, or
# any other way of ending, fails the step the first time; the processes still to run are run, so one run reports
# every piece that fails.
#
# The engine has a second way of dying: an access violation inside OleDbConnection.Open
# (System.Data.OleDb.DataSourceWrapper.InitializeAndCreateSession), which .NET Framework raises as an
# AccessViolationException that ends the process with exit code -532462766, every test before it having passed. That
# code is any unhandled exception's, so it is run again only when the output names that exception, raised under
# System.Data.OleDb, and no test failed.
#
# And a third, in the 32-bit process: exit code -1073741819 (0xC0000005), an access violation that ended the process
# with no managed exception written and no test failed - CursorsAndRowsInAccessTests.UEngine, 8 s into its one test,
# in run 44888628752 (#145). No dump was kept and no stack written, so where it died is not known; neither the library
# nor these tests have native code, so it is native code's - the runtime's, ACE's or DAO's - and is run again on the
# same terms as the others: only with no test failed and no unhandled exception in the output, which is what a fault
# in managed code would have left. What a test's COM calls may have provoked in the engine cannot be told apart.
#
# A 64-bit process that dies of the same exit code as it exits, after it has written a complete report in which no
# test failed, is not run again: it passes, with a warning. Microsoft 365's Access does this (#172).
#
# And one way of failing a test: an OleDbException whose message ACE did not write - it begins with a space,
# " in query expression '?'.", or it is "Unknown" and nothing else - raised by ACE's own work, on a file ACE made, and
# passing when run again. "Unknown" failed three tests of PropertiesInAccessTests in one 64-bit process, each in a
# statement ACE ran - INSERTs, an ALTER TABLE - on an .mdb DAO made (run 44910076686, #145). A piece whose only failures are such is run once more, with a
# warning naming each test, so one that fails so again fails the step. Any other OleDbException fails at once: a
# message ACE wrote, about a file the engine wrote, is what these tests are for.
#
# Nothing is left out by running class by class: the tests are listed first, every process must run the number of
# tests the listing gives it, and all of them together the number listed.
#
# A few classes take minutes, and run in pieces ($pieces below): some of their test methods in one process, the cases of
# a theory whose display names end alike in another, and the rest of the class in a last one. A method a piece no
# longer names - renamed, say - is run with the rest of its class, so a stale entry costs balance and nothing else.
#
# -Parallel runs that many processes at once, the longest first. ACE refuses two connections opened at once in one
# process ("Non-NULL controlling IUnknown"), which is why the tests in a process run one at a time; processes of their
# own, on files of their own, do not share it. Each process has a temporary folder of its own (TEMP and TMP), where its
# tests make their databases and ACE its temporary files, removed when it ends. Every line a process prints is printed
# as it comes, after the name of its piece.
#
# -Shard and -Shards split the pieces between that many runs, so CI can run them on runners side by side. Every run
# lists the same tests and splits them the same way, so the shards cover every piece once between them. The split
# balances the pieces' running times from $seconds below, as measured on CI, for the samples a pull request runs and for
# the full sweeps (JACKCESS_FULL_SWEEPS=1, see tests/JackcessDotNet.AccessTests/Support/Sweeps.cs). A piece missing
# there is taken to be slow, and named in a warning; one that takes far longer than its number is too, in the job's
# summary, which lists every piece's time beside its number. The numbers only balance the shards: a wrong or stale one
# makes one shard longer, and leaves nothing out. -RequireTimings, which CI gives a pull request's run, makes a piece
# missing from the samples' or the full sweeps' table - or, in a 32-bit run, from the 32-bit run's - a failure rather
# than a warning, so that the tables cannot fall behind the tests unnoticed. The pieces still run first, and the error
# says what each table it is missing from wants: the seconds it took, in this run's own table. CI's 32-bit shards run
# every night and in a run by hand, and on a pull request only when it has the ci:access-x86 label, so a piece missing
# from the 32-bit table is a warning in any other run. A row in any table for a piece this run does not have - a class
# renamed or gone - is a warning in every run, and never a failure: a run knows only its own pieces, and a piece that
# only a 32-bit run or only one mode has would be a failure no table could satisfy.
#
# The redistributable can also hang: a DAO or OLE DB call that never returns. A process that runs far longer than its
# number (five times it, and at least ten minutes) is ended and counted as one that died inside the engine, so it is run
# again, up to twice; a test that truly never ends still fails, on its third attempt. -MinimumLimit raises the "at least"
# from 600 s: the numbers are the redistributable's, and another engine can take far longer over the same piece (CI's job
# with Microsoft 365's Access Runtime, where AccdbFormatsInAccessTests took 303 s of samples against the table's 17).
#
# -ProcessorsEach keeps each process to that many logical processors of its own (0, the default, leaves them all): the
# redistributable's deaths are in its own threads, and CI gives each process one processor.
#
# -X86 runs the 32-bit build (dotnet build tests/JackcessDotNet.AccessTests -c Release -p:TestX86=true, in
# bin\Release-x86), against the 32-bit Access engine, rather than the 64-bit one.
#
# -OnlyClasses runs only the pieces of the test classes named, and checks that every test of theirs ran. CI's job with
# Microsoft 365's Access Runtime runs so the classes whose tests need Large Number or Date/Time Extended columns (#155).
# A row of a timing table for a piece of another class is no stale row there, so none is warned of. Several classes are
# an array where the script is called from PowerShell (-OnlyClasses A, B), or one string with commas between them, which
# is what pwsh -File passes (-OnlyClasses A,B).
param(
    [string] $TrxName = 'access-tests.trx',
    [ValidateRange(1, 64)] [int] $Shard = 1,
    [ValidateRange(1, 64)] [int] $Shards = 1,
    [ValidateRange(1, 8)] [int] $Parallel = 1,
    [ValidateRange(0, 64)] [int] $ProcessorsEach = 0,
    [switch] $RequireTimings,
    [switch] $X86,
    [string[]] $OnlyClasses,
    [ValidateRange(600, 7200)] [int] $MinimumLimit = 600
)
if ($Shard -gt $Shards) { throw "Shard $Shard of $Shards does not exist." }
$OnlyClasses = @($OnlyClasses | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
# Given, it must name a class: an empty list would otherwise run every class, as though it had not been given.
if ($PSBoundParameters.ContainsKey('OnlyClasses') -and -not $OnlyClasses.Count) {
    Write-Host "::error::-OnlyClasses names no class."
    exit 1
}

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root "tests\JackcessDotNet.AccessTests\bin\$(if ($X86) { 'Release-x86' } else { 'Release' })\net48\JackcessDotNet.AccessTests.exe"
$results = Join-Path $root 'TestResults'
$namespace = 'JackcessDotNet.AccessTests.'
$crashedInAce = -1073740771            # 0xC000041D
$crashedInOleDb = -532462766           # an unhandled .NET exception; which one is read from the output
$accessViolation = -1073741819         # 0xC0000005, with no managed exception made of it
$attempts = 3
$unknownSeconds = 240                  # what a piece missing from the table is taken to take
$full = $env:JACKCESS_FULL_SWEEPS -eq '1'
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host "::error::$exe is not there: build tests/JackcessDotNet.AccessTests (Release$(if ($X86) { ', -p:TestX86=true' })) first."
    exit 1
}
New-Item -ItemType Directory -Force $results | Out-Null

# The classes run in pieces. Each piece names test methods of its class (Methods), or one theory (Method) and the ends
# of the display names of the cases it takes (Cases). A theory's cases no piece takes run in a piece of their own, and
# the methods no piece names in the class's last piece, under the class's own name.
$walk = 'dao_walks_the_engine_s_index_in_the_order_of_ace_s_own_in_a_database_of_a_locale_keyed_as_general_legacy'
$rows = 'rows_updated_deleted_and_added_in_a_table_of_any_key_are_the_rows_access_has'
$moved = 'rows_the_engine_updates_where_they_are_and_moves_off_their_page_are_rows_access_reads_finds_updates_and_deletes'
$pieces = @{
    # Two minutes and more a locale in the full sweep.
    SortOrdersInAccessTests = @(
        @{ Name = 'WalkArabic'; Method = $walk; Cases = 'name: "Arabic")' }
        @{ Name = 'WalkGerman'; Method = $walk; Cases = 'name: "German")' }
        @{ Name = 'WalkGreek'; Method = $walk; Cases = 'name: "Greek")' }
        @{ Name = 'WalkHebrew'; Method = $walk; Cases = 'name: "Hebrew")' }
        @{ Name = 'WalkItalian'; Method = $walk; Cases = 'name: "Italian")' }
        @{ Name = 'WalkDutch'; Method = $walk; Cases = 'name: "Dutch")' }
        @{ Name = 'WalkCyrillic'; Method = $walk; Cases = 'name: "Cyrillic")' }
        @{ Name = 'WalkEnglishUK'; Method = $walk; Cases = 'name: "English (United Kingdom)")' }
        @{ Name = 'WalkPortuguese'; Method = $walk; Cases = 'name: "Portuguese")' }
        @{ Name = 'Seeks'; Methods = 'ace_seeks_and_adds_to_a_text_key_the_engine_built_in_a_database_of_a_locale_keyed_as_general_legacy' }
    )
    SchemaChangesInAccessTests = @(
        @{ Name = 'Boundaries'; Methods = @(
            'tables_the_engine_makes_with_definitions_ending_near_a_pages_end_are_ones_access_reads_adds_to_and_compacts'
            'columns_the_engine_adds_that_end_a_definition_near_a_pages_end_leave_tables_access_reads_adds_to_and_compacts'
            'tables_access_made_with_definitions_ending_near_a_pages_end_are_still_accesss_after_the_engine_changes_them') }
        @{ Name = 'ColumnDrops'; Methods = 'columns_the_engine_drops_are_gone_as_the_ones_ace_drops_and_both_write_on' }
        @{ Name = 'RelationshipDrops'; Methods = 'a_relationship_the_engine_drops_is_gone_as_the_one_dao_drops' }
        @{ Name = 'Drops'; Methods = @(
            'an_index_the_engine_drops_is_gone_as_the_one_ace_drops_and_ace_writes_on'
            'an_index_dao_does_not_drop_is_not_dropped_by_the_engine_with_the_file_as_it_was'
            'a_column_of_a_relationship_is_not_dropped_by_dao_or_by_the_engine'
            'a_table_that_has_had_255_columns_takes_no_more_from_ace_or_from_the_engine_until_dao_compacts_it'
            'an_index_takes_the_number_a_dropped_index_left_as_ace_gives_it'
            'a_relationship_the_engine_creates_is_one_dao_drops_and_the_engine_drops_one_of_a_table_to_itself'
            'a_table_the_engine_drops_is_gone_as_the_one_ace_drops_and_ace_uses_its_pages_again'
            'a_wide_table_and_a_table_related_to_itself_are_dropped_as_ace_drops_them') }
        @{ Name = 'Relationships'; Methods = @(
            'a_relationship_the_engine_creates_is_the_one_dao_creates_and_ace_and_the_engine_keep_it'
            'a_relationship_to_a_unique_foreign_key_is_one_to_one_with_a_unique_index_as_dao_makes_it'
            'a_relationship_is_one_to_one_or_not_as_the_caller_says_as_dao_makes_it'
            'a_table_related_to_itself_has_the_two_indexes_dao_gives_it'
            'a_relationship_dao_refuses_is_refused_by_the_engine_with_the_file_as_it_was') }
        @{ Name = 'Renames'; Methods = @(
            'columns_indexes_and_tables_the_engine_renames_are_named_as_the_ones_dao_renames'
            'a_new_name_dao_refuses_is_refused_by_the_engine_with_the_file_as_it_was') }
        @{ Name = 'Names'; Methods = @(
            'a_name_dao_takes_as_one_with_another_the_engine_refuses_and_one_it_keeps_apart_the_engine_makes'
            'names_the_engine_makes_that_access_keeps_apart_dao_lists_and_finds_and_ace_reads_writes_and_compacts'
            'a_row_given_a_value_for_each_of_four_fields_dao_made_writes_each_to_its_own_as_ace_reads_them') }
    )
    ForeignKeysInAccessTests = @(
        @{ Name = 'Cascades'; Methods = @(
            'a_cascade_finds_the_children_through_the_index_for_a_key_of_any_type'
            'text_keys_with_accents_and_mixed_case_cascade_alike_in_either_sort_order'
            'a_yes_no_foreign_key_given_null_is_no') }
        @{ Name = 'Keys'; Methods = @(
            'a_key_of_two_columns_matches_null_for_null_in_each'
            'a_relationship_of_two_columns_refuses_what_matches_no_parent_in_both'
            'a_child_can_only_be_given_a_parent_that_is_there'
            'a_text_key_matches_without_regard_to_case_and_a_change_of_case_is_a_change'
            'a_foreign_key_null_in_part_refers_to_a_key_null_in_the_same_part'
            'a_date_is_the_double_access_stored_not_the_date_time_it_reads_as'
            'a_table_that_refers_to_itself_refuses_what_would_leave_a_row_without_its_parent'
            'zero_and_minus_zero_are_two_keys'
            'a_parent_that_has_a_key_never_touches_a_child_with_no_foreign_key'
            'a_parent_with_no_key_and_a_child_with_no_foreign_key_are_parent_and_child_to_access'
            'a_parent_whose_key_is_null_has_the_rows_whose_foreign_key_is_null_for_children') }
    )
    EngineIndexesInAccessTests = @(
        @{ Name = 'EveryType'; Methods = 'ace_and_the_engine_keep_an_index_on_every_column_type_between_them' }
    )
    CorpusInAccessTests = @(
        @{ Name = 'ReadsMdb'; Method = 'the_engine_reads_every_table_of_a_file_access_wrote_as_a_second_reader_reads_it'; Cases = '.mdb")' }
        @{ Name = 'ReadsAccdb'; Method = 'the_engine_reads_every_table_of_a_file_access_wrote_as_a_second_reader_reads_it'; Cases = '.accdb")' }
    )
    RowLayoutInAccessTests = @(
        @{ Name = 'ReplicationIdIndex'; Methods = 'ace_answers_through_an_index_on_a_replication_id_made_by_sql_after_the_engine_changes_the_table' }
    )
    LongValuesInAccessTests = @(
        @{ Name = 'Mdb'; Method = 'ace_reads_every_long_value_the_engine_writes_in_a_table_ace_made'; Cases = 'extension: ".mdb")' }
        @{ Name = 'Accdb'; Method = 'ace_reads_every_long_value_the_engine_writes_in_a_table_ace_made'; Cases = 'extension: ".accdb")' }
    )
    # Eighteen minutes in one process in the full sweep: four and two minutes a case.
    CursorsAndRowsInAccessTests = @(
        @{ Name = 'TAccessKeyed'; Method = $rows; Cases = 'accessMade: True, keyed: True)' }
        @{ Name = 'TAccessUnkeyed'; Method = $rows; Cases = 'accessMade: True, keyed: False)' }
        @{ Name = 'TEngineKeyed'; Method = $rows; Cases = 'accessMade: False, keyed: True)' }
        @{ Name = 'TEngineUnkeyed'; Method = $rows; Cases = 'accessMade: False, keyed: False)' }
        @{ Name = 'UAccess'; Method = $moved; Cases = 'accessMade: True)' }
        @{ Name = 'UEngine'; Method = $moved; Cases = 'accessMade: False)' }
    )
}

# Seconds each piece took in a process of its own on a windows-latest runner, from the line "Seconds each process took"
# of each shard's log, the median of the runs of each kind since one DAO engine serves a whole test process (#151,
# 2026-11-21 and 22): for the samples, two at a time, eight pull requests' runs, 44975717930 to 44995058738.
$table = @{
    samples = @{
        AccdbFormatsInAccessTests = 17; Access97InAccessTests = 2; BinaryLengthInAccessTests = 3
        BulkIndexesInAccessTests = 80; CorpusInAccessTests = 11; 'CorpusInAccessTests.ReadsAccdb' = 20
        'CorpusInAccessTests.ReadsMdb' = 11; 'CorpusInAccessTests.the_engine_reads-others' = 3
        CurrencyInAccessTests = 8; CursorsAndRowsInAccessTests = 17; 'CursorsAndRowsInAccessTests.TAccessKeyed' = 11
        'CursorsAndRowsInAccessTests.TAccessUnkeyed' = 9; 'CursorsAndRowsInAccessTests.TEngineKeyed' = 33
        'CursorsAndRowsInAccessTests.TEngineUnkeyed' = 20; 'CursorsAndRowsInAccessTests.UAccess' = 8
        'CursorsAndRowsInAccessTests.UEngine' = 15; CutKeysInAccessTests = 8; DivergentKeysInAccessTests = 2
        EarlierEngineFilesInAccessTests = 4; EngineIndexesInAccessTests = 30
        'EngineIndexesInAccessTests.EveryType' = 22; EngineTablesInAccessTests = 33
        ExtendedDateLayoutsInAccessTests = 1; FailedWritesInAccessTests = 8; FileSharingInAccessTests = 11
        ForeignKeysInAccessTests = 11; 'ForeignKeysInAccessTests.Cascades' = 15; 'ForeignKeysInAccessTests.Keys' = 15
        ImporterInAccessTests = 5; LongValuesInAccessTests = 3; 'LongValuesInAccessTests.Accdb' = 4
        'LongValuesInAccessTests.Mdb' = 6; LookupsInAccessTests = 2; MemoStorageInAccessTests = 4
        NumberTextInAccessTests = 8; OverflowRowsInAccessTests = 7; PropertiesInAccessTests = 9
        ProtectedFilesInAccessTests = 39; RoomReuseInAccessTests = 11; RowLayoutInAccessTests = 7
        'RowLayoutInAccessTests.ReplicationIdIndex' = 4; SchemaChangesInAccessTests = 20
        'SchemaChangesInAccessTests.Boundaries' = 12; 'SchemaChangesInAccessTests.ColumnDrops' = 8
        'SchemaChangesInAccessTests.Drops' = 17; 'SchemaChangesInAccessTests.Names' = 7
        'SchemaChangesInAccessTests.RelationshipDrops' = 4; 'SchemaChangesInAccessTests.Relationships' = 10
        'SchemaChangesInAccessTests.Renames' = 17; SortOrdersInAccessTests = 3; 'SortOrdersInAccessTests.Seeks' = 35
        'SortOrdersInAccessTests.WalkArabic' = 5; 'SortOrdersInAccessTests.WalkCyrillic' = 9
        'SortOrdersInAccessTests.WalkDutch' = 6; 'SortOrdersInAccessTests.WalkEnglishUK' = 5
        'SortOrdersInAccessTests.WalkGerman' = 4; 'SortOrdersInAccessTests.WalkGreek' = 9
        'SortOrdersInAccessTests.WalkHebrew' = 9; 'SortOrdersInAccessTests.WalkItalian' = 10
        'SortOrdersInAccessTests.WalkPortuguese' = 9; TextMarkerInAccessTests = 4; ValuesAndEntriesInAccessTests = 4
    }
    # The full sweeps, two at a time: the median of the fifteen nightly runs 44952727300 to 47712221261 (2026-11-21 to
    # 2026-12-06). A shard's runner sets most of the pace of the pieces on it: on one commit, a shard's pieces took, all
    # together, from about 0.6 to 1.7 times their medians from night to night, and one piece of 20 s or more from 0.5
    # to 2.0 times; within one shard on one night, one piece's ratio was up to twice another's.
    full = @{
        AccdbFormatsInAccessTests = 26; Access97InAccessTests = 2; BinaryLengthInAccessTests = 2
        BulkIndexesInAccessTests = 115; CorpusInAccessTests = 8; 'CorpusInAccessTests.ReadsAccdb' = 14
        'CorpusInAccessTests.ReadsMdb' = 11; 'CorpusInAccessTests.the_engine_reads-others' = 2
        CurrencyInAccessTests = 6; CursorsAndRowsInAccessTests = 11; 'CursorsAndRowsInAccessTests.TAccessKeyed' = 14
        'CursorsAndRowsInAccessTests.TAccessUnkeyed' = 9; 'CursorsAndRowsInAccessTests.TEngineKeyed' = 78
        'CursorsAndRowsInAccessTests.TEngineUnkeyed' = 50; 'CursorsAndRowsInAccessTests.UAccess' = 9
        'CursorsAndRowsInAccessTests.UEngine' = 33; CutKeysInAccessTests = 6; DivergentKeysInAccessTests = 2
        EarlierEngineFilesInAccessTests = 5; EngineIndexesInAccessTests = 51
        'EngineIndexesInAccessTests.EveryType' = 24; EngineTablesInAccessTests = 52
        ExtendedDateLayoutsInAccessTests = 2; FailedWritesInAccessTests = 8; FileSharingInAccessTests = 10
        ForeignKeysInAccessTests = 13; 'ForeignKeysInAccessTests.Cascades' = 14; 'ForeignKeysInAccessTests.Keys' = 15
        ImporterInAccessTests = 5; LongValuesInAccessTests = 4; 'LongValuesInAccessTests.Accdb' = 4
        'LongValuesInAccessTests.Mdb' = 5; LookupsInAccessTests = 2; MemoStorageInAccessTests = 4
        NumberTextInAccessTests = 217; OverflowRowsInAccessTests = 7; PropertiesInAccessTests = 7
        ProtectedFilesInAccessTests = 37; RoomReuseInAccessTests = 12; RowLayoutInAccessTests = 5
        'RowLayoutInAccessTests.ReplicationIdIndex' = 4; SchemaChangesInAccessTests = 16
        'SchemaChangesInAccessTests.Boundaries' = 91; 'SchemaChangesInAccessTests.ColumnDrops' = 6
        'SchemaChangesInAccessTests.Drops' = 17; 'SchemaChangesInAccessTests.Names' = 6
        'SchemaChangesInAccessTests.RelationshipDrops' = 10; 'SchemaChangesInAccessTests.Relationships' = 16
        'SchemaChangesInAccessTests.Renames' = 14; SortOrdersInAccessTests = 4; 'SortOrdersInAccessTests.Seeks' = 92
        'SortOrdersInAccessTests.WalkArabic' = 58; 'SortOrdersInAccessTests.WalkCyrillic' = 127
        'SortOrdersInAccessTests.WalkDutch' = 126; 'SortOrdersInAccessTests.WalkEnglishUK' = 108
        'SortOrdersInAccessTests.WalkGerman' = 63; 'SortOrdersInAccessTests.WalkGreek' = 127
        'SortOrdersInAccessTests.WalkHebrew' = 57; 'SortOrdersInAccessTests.WalkItalian' = 126
        'SortOrdersInAccessTests.WalkPortuguese' = 104; TextMarkerInAccessTests = 4; ValuesAndEntriesInAccessTests = 4
    }
    # The samples in a 32-bit process (-X86), three processes at a time, against the redistributable's 32-bit ACE 16:
    # the median of the fourteen nightly runs 44952727300 to 47578446717 (2026-11-21 to 2026-12-05). A piece's time
    # there varies by up to four times from night to night (BulkIndexesInAccessTests, 53 to 249 s).
    x86 = @{
        AccdbFormatsInAccessTests = 26; Access97InAccessTests = 1; BinaryLengthInAccessTests = 2
        BulkIndexesInAccessTests = 140; CorpusInAccessTests = 12; 'CorpusInAccessTests.ReadsAccdb' = 16
        'CorpusInAccessTests.ReadsMdb' = 11; 'CorpusInAccessTests.the_engine_reads-others' = 2
        CurrencyInAccessTests = 6; CursorsAndRowsInAccessTests = 14; 'CursorsAndRowsInAccessTests.TAccessKeyed' = 14
        'CursorsAndRowsInAccessTests.TAccessUnkeyed' = 11; 'CursorsAndRowsInAccessTests.TEngineKeyed' = 33
        'CursorsAndRowsInAccessTests.TEngineUnkeyed' = 21; 'CursorsAndRowsInAccessTests.UAccess' = 8
        'CursorsAndRowsInAccessTests.UEngine' = 16; CutKeysInAccessTests = 8; DivergentKeysInAccessTests = 1
        EarlierEngineFilesInAccessTests = 3; EngineIndexesInAccessTests = 62
        'EngineIndexesInAccessTests.EveryType' = 25; EngineTablesInAccessTests = 34
        ExtendedDateLayoutsInAccessTests = 1; FailedWritesInAccessTests = 8; FileSharingInAccessTests = 10
        ForeignKeysInAccessTests = 16; 'ForeignKeysInAccessTests.Cascades' = 16; 'ForeignKeysInAccessTests.Keys' = 16
        ImporterInAccessTests = 4; LongValuesInAccessTests = 2; 'LongValuesInAccessTests.Accdb' = 5
        'LongValuesInAccessTests.Mdb' = 4; LookupsInAccessTests = 2; MemoStorageInAccessTests = 3
        NumberTextInAccessTests = 12; OverflowRowsInAccessTests = 6; PropertiesInAccessTests = 8
        ProtectedFilesInAccessTests = 62; RoomReuseInAccessTests = 15; RowLayoutInAccessTests = 5
        'RowLayoutInAccessTests.ReplicationIdIndex' = 4; SchemaChangesInAccessTests = 20
        'SchemaChangesInAccessTests.Boundaries' = 34; 'SchemaChangesInAccessTests.ColumnDrops' = 5
        'SchemaChangesInAccessTests.Drops' = 16; 'SchemaChangesInAccessTests.Names' = 5
        'SchemaChangesInAccessTests.RelationshipDrops' = 4; 'SchemaChangesInAccessTests.Relationships' = 10
        'SchemaChangesInAccessTests.Renames' = 17; SortOrdersInAccessTests = 3; 'SortOrdersInAccessTests.Seeks' = 59
        'SortOrdersInAccessTests.WalkArabic' = 13; 'SortOrdersInAccessTests.WalkCyrillic' = 11
        'SortOrdersInAccessTests.WalkDutch' = 13; 'SortOrdersInAccessTests.WalkEnglishUK' = 14
        'SortOrdersInAccessTests.WalkGerman' = 11; 'SortOrdersInAccessTests.WalkGreek' = 9
        'SortOrdersInAccessTests.WalkHebrew' = 9; 'SortOrdersInAccessTests.WalkItalian' = 14
        'SortOrdersInAccessTests.WalkPortuguese' = 15; TextMarkerInAccessTests = 3; ValuesAndEntriesInAccessTests = 4
    }
}

$listing = @(& $exe -list tests/json -noLogo -noColor -preEnumerateTheories 2>&1)
if ($LASTEXITCODE -ne 0) {
    Write-Host "::error::The tests could not be listed: $($listing -join ' ')"
    exit 1
}
$listed = @(($listing -join "`n") | ConvertFrom-Json)
# Every test the runner lists, by its display name. One named otherwise (a DisplayName of its own) would be in no piece
# and so run by no process, and nothing else would notice: it is refused here instead.
$strays = @($listed | Where-Object { -not $_.StartsWith($namespace) })
if ($strays.Count -or $listed.Count -eq 0) {
    Write-Host "::error::$($listed.Count) tests are listed, and $($strays.Count) of them are not named $namespace<class>.<method>, which is how this script finds a test's class: $($strays -join '; ')"
    exit 1
}
# A listed test is its display name: the class, the method and, for a theory's case, its arguments in brackets.
$tests = @($listed | ForEach-Object {
    $name = $_.Substring($namespace.Length)
    $bracket = $name.IndexOf('(')
    $head = if ($bracket -ge 0) { $name.Substring(0, $bracket) } else { $name }
    $dot = $head.IndexOf('.')
    [pscustomobject]@{ Name = $_; Class = $head.Substring(0, $dot); Method = $head.Substring($dot + 1) }
})
$classes = @($tests.Class | Sort-Object -Unique)
$mode = if ($full) { 'full' } else { 'samples' }
Write-Host "$($listed.Count) tests in $($classes.Count) classes ($(if ($full) { 'the full sweeps' } else { 'the samples; JACKCESS_FULL_SWEEPS=1 runs the full sweeps' }))."

# Every piece: its name, the filter that gives it to the test runner, and the tests of the listing it is to run.
$units = [System.Collections.Generic.List[object]]::new()
foreach ($class in $classes) {
    $ofClass = @($tests | Where-Object Class -eq $class)
    $qualified = "$namespace$class"
    if (-not $pieces.ContainsKey($class)) {
        $units.Add([pscustomobject]@{ Name = $class; Filter = @('-class', $qualified); Tests = $ofClass })
        continue
    }
    $inPiece = @{}
    $named = [System.Collections.Generic.List[string]]::new()
    $theories = [ordered]@{}
    foreach ($piece in $pieces[$class]) {
        $filter = [System.Collections.Generic.List[string]]::new()
        if ($piece.Cases) {
            $ends = @($piece.Cases)
            $mine = @($ofClass | Where-Object { $test = $_; $test.Method -eq $piece.Method -and ($ends | Where-Object { $test.Name.EndsWith($_) }) })
            $filter.AddRange([string[]]@('-method', "$qualified.$($piece.Method)"))
            foreach ($end in $ends) { $filter.AddRange([string[]]@('-displayName', "*$end")) }
            if (-not $theories.Contains($piece.Method)) { $theories[$piece.Method] = [System.Collections.Generic.List[string]]::new() }
            $theories[$piece.Method].AddRange([string[]]$ends)
        } else {
            $mine = @($ofClass | Where-Object { @($piece.Methods) -contains $_.Method })
            foreach ($method in @($piece.Methods)) { $filter.AddRange([string[]]@('-method', "$qualified.$method")); $named.Add($method) }
        }
        foreach ($test in $mine) {
            if ($inPiece.ContainsKey($test.Name)) { throw "$($test.Name) is in two pieces of $class." }
            $inPiece[$test.Name] = $true
        }
        if ($mine.Count) { $units.Add([pscustomobject]@{ Name = "$class.$($piece.Name)"; Filter = $filter.ToArray(); Tests = $mine }) }
    }
    foreach ($method in $theories.Keys) {
        $rest = @($ofClass | Where-Object { $_.Method -eq $method -and -not $inPiece.ContainsKey($_.Name) })
        if (-not $rest.Count) { continue }
        $filter = [System.Collections.Generic.List[string]]::new()
        $filter.AddRange([string[]]@('-method', "$qualified.$method"))
        foreach ($end in $theories[$method]) { $filter.AddRange([string[]]@('-displayName-', "*$end")) }
        foreach ($test in $rest) { $inPiece[$test.Name] = $true }
        $units.Add([pscustomobject]@{ Name = "$class.$((($method -split '_') | Select-Object -First 3) -join '_')-others"; Filter = $filter.ToArray(); Tests = $rest })
    }
    $rest = @($ofClass | Where-Object { -not $inPiece.ContainsKey($_.Name) -and -not $theories.Contains($_.Method) })
    if ($rest.Count) {
        $filter = [System.Collections.Generic.List[string]]::new()
        $filter.AddRange([string[]]@('-class', $qualified))
        foreach ($method in @($named) + @($theories.Keys)) { $filter.AddRange([string[]]@('-method-', "$qualified.$method")) }
        $units.Add([pscustomobject]@{ Name = $class; Filter = $filter.ToArray(); Tests = $rest })
    }
}
$covered = ($units | ForEach-Object { $_.Tests.Count } | Measure-Object -Sum).Sum
if ($covered -ne $listed.Count) { throw "The pieces take $covered of the $($listed.Count) tests listed." }
if ($OnlyClasses) {
    $unknown = @($OnlyClasses | Where-Object { $classes -notcontains $_ })
    if ($unknown.Count) { Write-Host "::error::-OnlyClasses names classes the tests do not have: $($unknown -join ', ')"; exit 1 }
    $units = @($units | Where-Object { $OnlyClasses -contains $_.Name.Split('.')[0] })
    Write-Host "Only the classes $($OnlyClasses -join ', '): $(($units | ForEach-Object { $_.Tests.Count } | Measure-Object -Sum).Sum) tests in $($units.Count) pieces."
}

# A 32-bit run is balanced by its own numbers, of the samples, which CI runs there whatever the event.
$seconds = if ($X86) { $table.x86 } else { $table[$mode] }
function Get-Seconds([string] $unit) { if ($seconds.ContainsKey($unit)) { $seconds[$unit] } else { $unknownSeconds } }
# Every piece of every shard missing from any table - the samples', the full sweeps', the 32-bit run's - and from which.
# A piece is one of this run's, so one that only the other mode has (a theory's "-others" piece whose cases a mode's
# pieces all take, say) is checked only by a run in that mode; none does so today, both modes having the same pieces.
$thisTable = if ($X86) { 'x86' } else { $mode }
$untimed = [ordered]@{}
foreach ($unit in $units) {
    $from = @('samples', 'full', 'x86' | Where-Object { -not $table[$_].ContainsKey($unit.Name) })
    if ($from.Count) { $untimed[$unit.Name] = $from }
}
# Every row of any table that is no piece of this run - a class or piece renamed or gone - and the tables it is in.
$stale = [ordered]@{}
foreach ($t in @('samples', 'full', 'x86' | Where-Object { -not $OnlyClasses })) {
    foreach ($name in @($table[$t].Keys | Sort-Object)) {
        if ($units | Where-Object Name -eq $name) { continue }
        if (-not $stale.Contains($name)) { $stale[$name] = [System.Collections.Generic.List[string]]::new() }
        $stale[$name].Add($t)
    }
}

# Longest first, each to the shard with least so far; ties by name and by shard number, so every run splits alike.
$ordered = @($units | Sort-Object @{ Expression = { Get-Seconds $_.Name }; Descending = $true }, @{ Expression = { $_.Name } })
if ($Shards -gt 1) {
    $load = New-Object 'int[]' $Shards
    $mine = [System.Collections.Generic.List[object]]::new()
    foreach ($unit in $ordered) {
        $least = 0
        for ($i = 1; $i -lt $Shards; $i++) { if ($load[$i] -lt $load[$least]) { $least = $i } }
        $load[$least] += Get-Seconds $unit.Name
        if ($least -eq $Shard - 1) { $mine.Add($unit) }
    }
    $ordered = @($mine)
    Write-Host "Shard $Shard of $Shards`: $(($ordered | ForEach-Object { $_.Tests.Count } | Measure-Object -Sum).Sum) tests in $($ordered.Count) processes, about $($load[$Shard - 1]) s of them: $(($ordered.Name | Sort-Object) -join ', ')"
    foreach ($unit in ($ordered | Where-Object { -not $RequireTimings -and -not $seconds.ContainsKey($_.Name) })) {
        Write-Host "::warning::$($unit.Name) has no time in scripts/Invoke-AccessTests.ps1 (`$table.$thisTable), so it is taken to take $unknownSeconds s. Add the time this run measured (the job's summary)."
    }
}
$expected = ($ordered | ForEach-Object { $_.Tests.Count } | Measure-Object -Sum).Sum
if ($Parallel -gt 1) { Write-Host "$Parallel processes at a time, the longest first." }

# A process of the test runner, its output gathered line by line as it comes, from both of its streams, with
# temporary folders of its own.
if (-not ('AccessTestProcess' -as [type])) { Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;

public sealed class AccessTestProcess : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();

    public AccessTestProcess(string fileName, IEnumerable<string> arguments, string workingDirectory, string temp)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        info.Environment["TEMP"] = temp;
        info.Environment["TMP"] = temp;
        _process = new Process { StartInfo = info };
        _process.OutputDataReceived += (sender, e) => { if (e.Data != null) _lines.Enqueue(e.Data); };
        _process.ErrorDataReceived += (sender, e) => { if (e.Data != null) _lines.Enqueue(e.Data); };
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public bool HasExited { get { return _process.HasExited; } }

    /// <summary>Keeps the process to the logical processors of <paramref name="mask"/>.</summary>
    public void Confine(long mask) { _process.ProcessorAffinity = new IntPtr(mask); }

    /// <summary>Ends the process and every process it started.</summary>
    public void Kill() { try { _process.Kill(true); } catch (InvalidOperationException) { } }

    /// <summary>The exit code, once the process has ended and all its output has been read.</summary>
    public int Finish()
    {
        _process.WaitForExit();
        return _process.ExitCode;
    }

    /// <summary>The lines that have come since the last call.</summary>
    public string[] Take()
    {
        var lines = new List<string>();
        string line;
        while (_lines.TryDequeue(out line)) lines.Add(line);
        return lines.ToArray();
    }

    public void Dispose() { _process.Dispose(); }
}
'@ }

$queue = [System.Collections.Generic.Queue[object]]::new()
$index = 0
foreach ($unit in $ordered) { $queue.Enqueue([pscustomobject]@{ Unit = $unit; Attempt = 1; Index = ++$index; Flaked = $false }) }
$running = [System.Collections.Generic.List[object]]::new()
$ran = 0
$failed = [System.Collections.Generic.List[string]]::new()
$failCode = 0
$took = [ordered]@{}       # every attempt's seconds, summed: what the run spent
$lastTook = @{}            # the last attempt's: what a piece takes, for its number in a table
$notes = @{}
# A message ACE did not write: one that begins with a space, or that is "Unknown" and nothing else.
$aceWroteNoMessage = '^System\.Data\.OleDb\.OleDbException : (\s|$|Unknown\s*$)'

function Start-Unit($entry) {
    $unit = $entry.Unit
    # Short, because the tests' own folders and files go under it and ACE refuses a path longer than 260 characters.
    $temp = Join-Path ([IO.Path]::GetTempPath()) "jat-$PID-$($entry.Index)-$($entry.Attempt)"
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $temp | Out-Null
    $report = Join-Path $results ([IO.Path]::GetFileNameWithoutExtension($TrxName) + "-$($unit.Name)")
    Remove-Item -LiteralPath "$report.xml" -ErrorAction SilentlyContinue
    $arguments = @($unit.Filter) + @('-noLogo', '-noColor', '-preEnumerateTheories', '-reporter', 'verbose', '-result-xml', "$report.xml", '-result-trx', "$report.trx")
    Write-Host "[$($unit.Name)] started: $($unit.Tests.Count) tests$(if ($entry.Attempt -gt 1) { ", attempt $($entry.Attempt)" })"
    $slot = @(0..($Parallel - 1) | Where-Object { $s = $_; -not ($running | Where-Object Slot -eq $s) })[0]
    $process = [AccessTestProcess]::new($exe, [string[]]$arguments, $root, $temp)
    if ($ProcessorsEach -gt 0) {
        $count = [Environment]::ProcessorCount
        $mask = [long]0
        for ($i = 0; $i -lt $ProcessorsEach; $i++) { $mask = $mask -bor ([long]1 -shl (($slot * $ProcessorsEach + $i) % $count)) }
        $process.Confine($mask)
    }
    $running.Add([pscustomobject]@{
        Entry = $entry; Temp = $temp; Report = "$report.xml"; Output = [System.Collections.Generic.List[string]]::new(); Slot = $slot
        Clock = [Diagnostics.Stopwatch]::StartNew(); Process = $process; Limit = [math]::Max($MinimumLimit, 5 * (Get-Seconds $unit.Name)); Hung = $false
    })
}

function Write-Lines($run) {
    foreach ($line in $run.Process.Take()) { $run.Output.Add($line); Write-Host "[$($run.Entry.Unit.Name)] $line" }
}

# The tests of an xUnit.net XML report: how many ran, how many were skipped, and the name and failure of each that failed.
function Read-Report([string] $path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    # A process that died as it wrote its report left it cut short, perhaps at no bytes at all: no report.
    try { [xml] $xml = Get-Content -LiteralPath $path -Raw } catch { return $null }
    if (-not $xml) { return $null }
    $assembly = $xml.SelectSingleNode('/assemblies/assembly')
    if (-not $assembly) { return $null }
    $failures = @($xml.SelectNodes('//test[@result="Fail"]') | ForEach-Object {
        [pscustomobject]@{ Name = $_.GetAttribute('name'); Type = $_.SelectSingleNode('failure').GetAttribute('exception-type'); Message = $_.SelectSingleNode('failure/message').InnerText }
    })
    [pscustomobject]@{ Total = [int]$assembly.GetAttribute('total'); Skipped = [int]$assembly.GetAttribute('skipped'); Errors = [int]$assembly.GetAttribute('errors'); Failures = $failures }
}

$skipped = 0
while ($queue.Count -or $running.Count) {
    while ($queue.Count -and $running.Count -lt $Parallel) { Start-Unit $queue.Dequeue() }
    Start-Sleep -Milliseconds 250
    foreach ($run in @($running)) {
        Write-Lines $run
        if (-not $run.Process.HasExited) {
            if ($run.Clock.Elapsed.TotalSeconds -lt $run.Limit) { continue }
            Write-Host "[$($run.Entry.Unit.Name)] has run $([math]::Round($run.Clock.Elapsed.TotalSeconds)) s, past its limit of $($run.Limit) s: ended."
            $run.Hung = $true
            $run.Process.Kill()
        }
        $code = $run.Process.Finish()
        Write-Lines $run
        $run.Process.Dispose()
        $running.Remove($run) | Out-Null
        $entry = $run.Entry
        $unit = $entry.Unit
        $output = $run.Output
        # A process that died left its databases behind, and the Access engine its own temporary files; a later process
        # then found no room ("not enough temporary storage space on the disk"). Each process's are in its own folder.
        Remove-Item -LiteralPath $run.Temp -Recurse -Force -ErrorAction SilentlyContinue
        $free = [math]::Round((New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($run.Temp))).AvailableFreeSpace / 1GB, 1)
        $elapsed = [math]::Round($run.Clock.Elapsed.TotalSeconds)
        $took[$unit.Name] = $elapsed + $(if ($took.Contains($unit.Name)) { $took[$unit.Name] } else { 0 })
        $lastTook[$unit.Name] = $elapsed
        $report = Read-Report $run.Report

        # A 64-bit process that died of an access violation as it exited, after its tests had run: its report is
        # written, lists every test the listing gave it, none failed and nothing errored, and its output has no failed
        # test and no unhandled exception. Microsoft 365's Access 16.0.20729.20014 does this - an atexit handler of
        # Office's mso20win32client.dll, run by ExitProcess (#172) - in a few processes even with what TestEnv does
        # about it. The tests passed, so the piece passes, with a warning naming the exit code. A process that died
        # before its report was complete is not this, and is dealt with below as before; so is any 32-bit process.
        $diedAtExit = -not $X86 -and $code -eq $accessViolation -and -not $run.Hung -and $report -and -not $report.Errors -and
            -not $report.Failures.Count -and $report.Total -eq $unit.Tests.Count -and
            -not ($output | Where-Object { $_ -match '\[FAIL\]' -or $_ -match 'Unhandled Exception' })
        if ($diedAtExit) {
            Write-Host "::warning::The test process of $($unit.Name) died of an access violation as it exited (exit $code), after its report showed all $($report.Total) tests run and none failed: counted as passed (#172)."
            $notes[$unit.Name] = (@($notes[$unit.Name], "died as it exited (exit $code), every test passed") | Where-Object { $_ }) -join '; '
        }
        if (($code -eq 0 -or $diedAtExit) -and $report -and -not $report.Errors) {
            $ran += $report.Total
            $skipped += $report.Skipped
            Write-Host "[$($unit.Name)] ran $($report.Total) tests ($($report.Skipped) skipped) in $elapsed s; $free GB free."
            if ($report.Total -ne $unit.Tests.Count) {
                Write-Host "::error::$($unit.Name) ran $($report.Total) tests where $($unit.Tests.Count) were listed for it."
                $failed.Add($unit.Name); if (-not $failCode) { $failCode = 1 }
            }
            continue
        }

        $retry = $null
        if ($run.Hung) {
            $retry = "hung, and was ended after $elapsed s"
            $limit = $attempts
        } elseif ($code -eq $crashedInAce) {
            $retry = "died inside the Access Database Engine (exit $code)"
            $limit = $attempts
        } elseif ($code -eq $crashedInOleDb) {
            # The same engine's other death: an access violation inside OleDbConnection.Open, in the provider's own
            # code, which .NET Framework raises as an exception no test can catch and ends the process on. Only that is
            # run again: that exception, raised under System.Data.OleDb, with no test failed. A test that failed before
            # the process died is on a line of its own as it ran, its name and then [FAIL].
            $text = $output -join "`n"
            if ($text -match 'Unhandled Exception:[^\n]*System\.AccessViolationException[^\n]*\n\s*at System\.Data\.OleDb\.' -and
                -not ($output | Where-Object { $_ -match '\[FAIL\]' })) {
                $retry = "died of an access violation in OleDbConnection.Open (exit $code)"
                $limit = $attempts
            }
        } elseif ($X86 -and $code -eq $accessViolation) {
            # An access violation that ended the process without .NET Framework making an exception of it: a fault in
            # native code on a thread with no managed code to raise one on, or one the runtime could not report. Neither
            # the library nor these tests have native code (no unsafe code; COM objects are only released, and the one
            # P/Invoke, once every test has run, asks COM to unload the libraries nothing holds - TestEnv, #172),
            # so it is in the runtime, ACE, DAO or what they load. Run again only with no test failed and no unhandled
            # exception written: a managed fault, the library's or a test's, would have been raised as an exception and
            # named in the output. Which native module it was is not known from the code alone. It was seen in a 32-bit
            # process only, and is run again only there.
            if (-not ($output | Where-Object { $_ -match '\[FAIL\]' -or $_ -match 'Unhandled Exception' })) {
                $retry = "died of an access violation in native code, with no managed exception (exit $code)"
                $limit = $attempts
            }
        } elseif ($code -eq 1 -and $report -and -not $report.Errors -and $report.Failures.Count -and -not $entry.Flaked -and
                  -not ($report.Failures | Where-Object { $_.Type -ne 'System.Data.OleDb.OleDbException' -or $_.Message -notmatch $aceWroteNoMessage })) {
            $retry = "failed only where ACE raised an OleDbException with no message of its own: $(($report.Failures | ForEach-Object { "$($_.Name) - $($_.Message)" }) -join '; ')"
            $limit = $entry.Attempt + 1
            $entry.Flaked = $true
        }
        if ($retry -and $entry.Attempt -lt $limit) {
            Write-Host "::warning::The test process of $($unit.Name) $retry. Running it again: attempt $($entry.Attempt + 1)."
            $notes[$unit.Name] = (@($notes[$unit.Name], "run again: $retry") | Where-Object { $_ }) -join '; '
            $queue.Enqueue([pscustomobject]@{ Unit = $unit; Attempt = $entry.Attempt + 1; Index = $entry.Index; Flaked = $entry.Flaked })
            continue
        }
        if ($retry) { Write-Host "::error::The test process of $($unit.Name) $retry, $($entry.Attempt) times running." }
        else { Write-Host "::error::$($unit.Name) failed (exit $code) after $elapsed s; $free GB free." }
        $notes[$unit.Name] = (@($notes[$unit.Name], "failed (exit $code)") | Where-Object { $_ }) -join '; '
        $failed.Add($unit.Name)
        if (-not $failCode) { $failCode = if ($code) { $code } else { 1 } }
    }
}

# What each process took, in the log and in the job's summary beside the table's number.
Write-Host "Seconds each process took: $(($took.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { "$($_.Key) = $($_.Value)" }) -join '; ')"
$summary = [System.Collections.Generic.List[string]]::new()
$summary.Add("### Access referee tests$(if ($X86) { ', 32-bit' }), shard $Shard of $Shards (the $(if ($full) { 'full sweeps' } else { 'samples' }), $Parallel at a time)")
$summary.Add('')
$summary.Add('| Piece | Tests | Seconds | In the table | |')
$summary.Add('|---|---|---|---|---|')
foreach ($unit in ($ordered | Sort-Object { if ($took.Contains($_.Name)) { $took[$_.Name] } else { 0 } } -Descending)) {
    $measured = if ($took.Contains($unit.Name)) { $took[$unit.Name] } else { '' }
    $number = if ($seconds.ContainsKey($unit.Name)) { $seconds[$unit.Name] } else { 'none' }
    $note = if ($notes.ContainsKey($unit.Name)) { $notes[$unit.Name] } else { '' }
    if ($Shards -gt 1 -and $measured -ne '' -and $number -ne 'none' -and $measured -gt 2 * $number + 30) {
        Write-Host "::warning::$($unit.Name) took $measured s, and scripts/Invoke-AccessTests.ps1 has $number s ($mode). Update the number, or the shards will not be balanced."
        $note = (@($note, 'slower than its number') | Where-Object { $_ }) -join '; '
    }
    $summary.Add("| $($unit.Name) | $($unit.Tests.Count) | $measured | $number | $note |")
}
if ($env:GITHUB_STEP_SUMMARY) { ($summary + '') | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY }

# A piece missing from a table fails a run with -RequireTimings when the table is one that run's kind of run checks:
# the samples' and the full sweeps' always, the 32-bit run's only in a 32-bit run, since a pull request's run - the one
# given -RequireTimings - has no 32-bit shards unless it asks for them (.github/workflows/ci.yml). Otherwise it is a
# warning, saying the same.
$required = @($untimed.Keys | Where-Object { $RequireTimings -and @($untimed[$_] | Where-Object { $_ -ne 'x86' -or $X86 }).Count })
if ($untimed.Count) {
    foreach ($name in $untimed.Keys) {
        $level = if ($required -contains $name) { 'error' } else { 'warning' }
        # What each table it is missing from wants. This run measures its own table's number (its last attempt's, if it
        # was run again); the samples' and the full sweeps' stand in for each other until a run of the other measures it;
        # a 32-bit number comes from a 32-bit shard's message, and a 64-bit one from a 64-bit shard's - an error or a
        # warning, as that run takes it.
        $wants = foreach ($t in $untimed[$name]) {
            $measured = if ($lastTook.Contains($name)) { "$($lastTook[$name]), the seconds it took in this shard" }
                        else { 'the seconds the shard of this run that ran it gives in its message' }
            if ($t -eq $thisTable) { "`$table.$t`: $measured" }
            elseif ($t -ne 'x86' -and $thisTable -ne 'x86') { "`$table.$t`: the same as `$table.$thisTable, until a run of the $(if ($t -eq 'full') { 'full sweeps' } else { 'samples' }) measures it" }
            elseif ($t -eq 'x86') { "`$table.x86: the seconds a 32-bit shard (-X86) gives in its message, on main or with the ci:access-x86 label" }
            else { "`$table.$t`: the seconds a 64-bit shard gives in its message" }
        }
        Write-Host "::$($level)::$name has no time in scripts/Invoke-AccessTests.ps1. Add '$name' = <seconds> to $($wants -join '; to ')."
    }
}
# A row for a piece this run does not have - its class or piece renamed or gone - balances nothing: a warning.
foreach ($name in $stale.Keys) {
    Write-Host "::warning::'$name' in scripts/Invoke-AccessTests.ps1 is no piece of this run's tests. If no run has it, remove it from $(($stale[$name] | ForEach-Object { "`$table.$_" }) -join ', ')."
}
if ($required.Count -and -not $failed.Count) {
    Write-Host "::error::$($required.Count) pieces have no time in scripts/Invoke-AccessTests.ps1: $($required -join ', ')"
    exit 1
}

if ($failed.Count) {
    Write-Host "::error::$($failed.Count) of $($ordered.Count) processes failed: $($failed -join ', ')"
    exit $failCode
}
if ($ran -ne $expected) {
    Write-Host "::error::$expected tests were listed and $ran ran."
    exit 1
}
Write-Host "All $ran tests ran, $skipped of them skipped, in $($ordered.Count) processes."
exit 0
