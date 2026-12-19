// Opens a FileStream beside another, in each of five pairs of access and sharing, and writes whether the second opened
// or the exception and HResult it was refused with: what .NET gives where another handle's sharing keeps an open out
// (#133). Run with the .NET 10 SDK or later, on the system to be measured:
//     dotnet run --file tools/sharing-refusal-probe.cs
// It measured macOS 26.7.2 on arm64 with .NET 11, on a macos-latest runner, in run
// https://github.com/markmario/jackcess-dotnet/actions/runs/47589629967 (docs/sharing.md).
using System;
using System.IO;
using System.Runtime.InteropServices;

Console.WriteLine($"{RuntimeInformation.OSDescription} {RuntimeInformation.RuntimeIdentifier} {RuntimeInformation.FrameworkDescription}");
string path = Path.Combine(Path.GetTempPath(), $"probe_{Guid.NewGuid():N}.bin");
File.WriteAllBytes(path, new byte[4096]);

var holders = new (string Name, FileAccess Access, FileShare Share)[]
{
    ("ReadWrite/None", FileAccess.ReadWrite, FileShare.None),
    ("ReadWrite/Read", FileAccess.ReadWrite, FileShare.Read),
    ("ReadWrite/ReadWrite", FileAccess.ReadWrite, FileShare.ReadWrite),
    ("Read/ReadWrite", FileAccess.Read, FileShare.ReadWrite),
    ("Read/None", FileAccess.Read, FileShare.None),
};
foreach (var holder in holders)
{
    using var held = new FileStream(path, FileMode.Open, holder.Access, holder.Share);
    foreach (var second in holders)
    {
        string outcome;
        try
        {
            using var s = new FileStream(path, FileMode.Open, second.Access, second.Share);
            outcome = "opened";
        }
        catch (Exception e)
        {
            outcome = $"{e.GetType().FullName} HResult={e.HResult} (0x{e.HResult:X8}) \"{e.Message}\"";
        }
        Console.WriteLine($"held {holder.Name,-20} then {second.Name,-20}: {outcome}");
    }
}
File.Delete(path);
