# Getting started

Installing the package, which of its assemblies each framework gets, referencing the source in place of the
package, and opening or creating a database. The [quick start](../README.md#quick-start) is a first program; the
other pages, listed in the [contents](README.md), go into each part.

**Upstream .NET port:** the 4.x codebase is integrated from
[`markmario/jackcess-dotnet`](https://github.com/markmario/jackcess-dotnet) (NuGet package **`Jackcess.Net`**).
This repository publishes **`JackcessDotNet`** — same assembly/namespace as older Mehran Ghanizadeh releases, with
that engine underneath. See [Where this started](differences.md#where-this-started).

## Installing

```
dotnet add package JackcessDotNet
```

The assembly and namespace are `JackcessDotNet`. On nuget.org, package id **`JackcessDotNet`** is **this** line;
package id **`Jackcess.Net`** is [markmario's port](https://www.nuget.org/packages/Jackcess.Net) — related, not
interchangeable without API adjustments. If you distribute a build, the [Apache License 2.0](../LICENSE) and
[NOTICE](../NOTICE) have to travel with it; the package carries both.

## Supported frameworks

The package has three assemblies, and NuGet gives an application the nearest one:

| The application runs on | It gets | Package dependencies | The tests run it on |
|---|---|---|---|
| Modern .NET (package `net10.0`) | `net10.0` | none | current .NET SDK test runtime |
| .NET Framework 4.8 and 4.8.1 | `net48` | `System.Memory`, `Microsoft.Bcl.HashCode` | .NET Framework 4.8 |
| .NET Framework 4.6.2–4.7.2, Mono, Unity, or any other .NET Standard 2.0 host | `netstandard2.0` | those two, `System.ComponentModel.Annotations` and `System.Text.Encoding.CodePages` | current .NET SDK and .NET Framework 4.8 |

Every row is the whole test suite, on every pull request. The `netstandard2.0` assembly is not executed on every
consumer runtime in CI; the test matrix uses a current .NET SDK and .NET Framework 4.8 as stand-ins
([Testing](building-and-testing.md#testing)).

There is no `net472` assembly: an application on .NET Framework 4.7.2 gets the `netstandard2.0` one, and
.NET Framework 4.8 is the oldest with an assembly of its own. `net48` rather than `net481` because 4.8 runs on
more versions of Windows and the code is the same. The public API is the same across the three assemblies.

## Referencing the source

It can also be referenced from source, by a project that builds it with its own: take **this** repository (the
`JackcessDotNet` package line) as a git submodule and reference `src/JackcessDotNet/JackcessDotNet.csproj`:

```
git submodule add https://github.com/mehran-ghanizadeh/jackcess-dotnet.git ext/jackcess-dotnet
```

To build markmario's upstream tree without the `JackcessDotNet` legacy API, use
[`markmario/jackcess-dotnet`](https://github.com/markmario/jackcess-dotnet) instead.

```xml
<ProjectReference Include="..\..\ext\jackcess-dotnet\src\JackcessDotNet\JackcessDotNet.csproj" />
```

What a build from source writes, and the version it has: [Building](building-and-testing.md#building).

## Opening and creating a database

- `Database.Open(path)` opens an `.mdb` or an `.accdb`, of whichever format its header says
  ([What a file is](file-formats.md#what-a-file-is)). `Database.Open(path, new DatabaseOpenOptions { ... })`
  gives the password of a protected file ([Protected files](protected-files.md)), the format to read a file as
  when its header does not say, `ReadOnly`, which opens the file only to read it, `KeepWritersOut`, which, with
  `ReadOnly`, keeps every writer out while the file is open, and `MaxFileLength`, a limit below 2 GB on how long
  the file may grow ([How a file grows](storage.md#how-a-file-grows)).
- A database is opened, and made, from a path: not from a `Stream` or a file held in memory ([#32]).
- `Database.Create(path)` makes an Access 2000-2003 `.mdb`, and `Database.Create(path, format)` an `.accdb` of
  Access 2007's, 2010's, 2016's or 2019's format ([Creating a file](file-formats.md#creating-a-file)).
- `Database.IsReadOnly` says whether a database can be written to: one opened `ReadOnly` cannot, and an Access 97
  file, for one, is only read ([Access 97 files are read-only](file-formats.md#access-97-files-are-read-only)).
- `db.GetTable(name)` gives a table. `Database.TryGetTable` asks for a table without an exception when there is
  none. `db.GetTableNames()` names the database's own tables.
- A linked table - one Access links to a table in another database or an ODBC source - is not followed ([#28]): it
  is not among `GetTableNames`, and `GetTable` does not find it. Its name is still taken: a table is not made or
  renamed to it.
- While a `Database` has a file open to be written, no other program or `Database` writes to it, and a file another
  program has open for writing is refused with `DatabaseInUseException`; a file opened `ReadOnly` opens beside
  Access: [Sharing a file with Access](sharing.md).

[Back to contents](README.md)

[#28]: https://github.com/markmario/jackcess-dotnet/issues/28
[#32]: https://github.com/markmario/jackcess-dotnet/issues/32
