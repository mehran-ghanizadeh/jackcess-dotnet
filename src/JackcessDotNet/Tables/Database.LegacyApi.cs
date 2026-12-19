namespace JackcessDotNet;

/// <summary>
/// API kept for callers built against earlier JackcessDotNet releases (Parto DataBridge, VAT export).
/// Prefer <see cref="Database.GetTableNames"/> and <see cref="DatabaseExporter.ToDataTable"/> in new code.
/// </summary>
public sealed partial class Database
{
    /// <summary>Legacy name for <see cref="GetTableNames"/>.</summary>
    public IReadOnlyList<string> ListTables(bool includeSystem = false)
    {
        if (!includeSystem)
            return GetTableNames();
        return GetTableNames().Concat(GetSystemTableNames()).ToList();
    }

    /// <summary>Creates a database in the format that corresponds to <paramref name="version"/>.</summary>
    public static Database Create(string path, JetVersion version)
        => Create(path, version.ToFileFormat());

    /// <summary>Opens a file, treating it as <paramref name="version"/> when the header is ambiguous.</summary>
    public static Database Open(string path, JetVersion version)
        => Open(path, new DatabaseOpenOptions { FallbackFormat = version.ToFileFormat() });

}

/// <summary>Jet/ACE format selector used by earlier JackcessDotNet releases.</summary>
public enum JetVersion
{
    /// <summary>Access 97 (.mdb).</summary>
    Jet3,
    /// <summary>Access 2000–2003 (.mdb).</summary>
    Jet4,
    /// <summary>Access 2007 (.accdb).</summary>
    Jet12,
    /// <summary>Access 2010 (.accdb).</summary>
    Jet14,
    /// <summary>Access 2013/2016 (.accdb).</summary>
    Jet16,
    /// <summary>Access 2019+ (.accdb).</summary>
    Jet17,
}

internal static class JetVersionExtensions
{
    internal static FileFormat ToFileFormat(this JetVersion version) => version switch
    {
        JetVersion.Jet3  => FileFormat.Access97,
        JetVersion.Jet4  => FileFormat.Access2000,
        JetVersion.Jet12 => FileFormat.Access2007,
        JetVersion.Jet14 => FileFormat.Access2010,
        JetVersion.Jet16 => FileFormat.Access2016,
        JetVersion.Jet17 => FileFormat.Access2019,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, null),
    };
}