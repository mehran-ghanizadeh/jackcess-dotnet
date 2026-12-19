using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// DELIBERATELY SERIAL. The native ACE OLE DB provider fails under concurrent OleDbConnection.Open calls in one process
// ("Non-NULL controlling IUnknown was specified..."), even against separate database files. This is a property of the
// provider, not of test isolation: every test already uses its own temporary folder. scripts/Invoke-AccessTests.ps1
// runs test classes side by side in processes of their own instead.
// xUnit.net runs test classes in parallel by default, so this is what keeps it serial.
[assembly: Parallelization(Mode = ParallelMode.None)]
[assembly: AssemblyFixture(typeof(JackcessDotNet.AccessTests.Support.TestEnv))]
[assembly: JackcessDotNet.AccessTests.Support.RequiresAccess]

namespace JackcessDotNet.AccessTests.Support
{
    /// <summary>
    /// Created once, before any test runs, and disposed once every test has run. xunit.runner.json sets the culture
    /// of the threads tests run on; this sets the default for any other thread.
    ///
    /// Its end unloads the COM libraries nothing holds any more - ACE's OLE DB provider and what it loaded, and in a
    /// 64-bit process DAO too, its engine ended first - while the process is still whole. Under Microsoft 365's Access 16.0.20729.20014, 64-bit, a
    /// process that had opened an OLE DB connection to ACE died as it exited, after its tests had run and its results
    /// were written: an access violation (0xC0000005) in an <c>atexit</c> handler of Office's
    /// <c>mso20win32client.dll</c>, run by <c>ExitProcess</c> (#172). Measured on that build:
    /// <list type="bullet">
    /// <item>A program that opens ACE through OLE DB three times and exits: 19 of 35 processes died; none of 35 that
    /// called <c>CoFreeUnusedLibrariesEx</c> before exiting. With DAO also used: 33 of 35 died with the engine kept,
    /// 19 of 20 with it released and collected, and none of 55 that collected and called
    /// <c>CoFreeUnusedLibrariesEx</c>, with the engine kept (20) or released (35). DAO alone: none of 40.</item>
    /// <item>These tests, four classes run again and again: every one of 36 processes died without this; 1 of 96 with
    /// the collection and <c>CoFreeUnusedLibrariesEx</c> and the engine kept; none of 60 with the engine ended too.
    /// Invoke-AccessTests.ps1 passes a 64-bit process that still dies so after its report shows every test
    /// run or skipped and none failed.</item>
    /// </list>
    /// It runs before xUnit.net writes the process's report, so a process that died here would leave none, and would
    /// fail - or, in a 32-bit process, be run again - rather than pass.
    /// </summary>
    public sealed class TestEnv : IDisposable
    {
        public TestEnv()
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        }

        public void Dispose()
        {
            // The engine, and the connections, commands and readers the tests let go of, release their COM objects
            // only when they are released or .NET collects them; a library is unloaded only once none of its objects
            // is alive. A 32-bit process keeps its engine to the end: there the redistributable's ACE 16 died of
            // engines being ended (#145, see Dao), and the exit death this guards against is a 64-bit one, which the
            // engine's end made no measurable difference to.
            if (Environment.Is64BitProcess) Dao.End();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            CoFreeUnusedLibrariesEx(0, 0);
        }

        /// <summary>Unloads, at once (a delay of 0 ms), every COM library loaded in this apartment that says it can be.</summary>
        [DllImport("ole32.dll")]
        private static extern void CoFreeUnusedLibrariesEx(uint unloadDelay, uint reserved);
    }

    /// <summary>Per-test working directory; deleted on dispose.</summary>
    public sealed class TempDb : IDisposable
    {
        public string Dir { get; }

        public TempDb()
        {
            Dir = Path.Combine(Path.GetTempPath(), "jackcess-access-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
        }

        /// <summary>Path for a database that does not exist yet (save-target).</summary>
        public string NewMdbPath()
        {
            return Path.Combine(Dir, Guid.NewGuid().ToString("N") + ".mdb");
        }

        public void Dispose()
        {
            try { Directory.Delete(Dir, true); }
            catch { /* best effort; OS temp cleanup will get stragglers */ }
        }
    }

    /// <summary>
    /// Every test here needs Microsoft Access's own engine - the ACE OLE DB provider and DAO, from the Access Database
    /// Engine redistributable or from Access itself, of this process's bitness (64-bit, or 32-bit in a build with
    /// -p:TestX86=true) - as the referee. On a machine
    /// without them each test is skipped, saying why. Where <c>JACKCESS_ACCESS_REQUIRED=1</c> (CI sets it), a missing
    /// referee fails every test instead: there it means the install went wrong, and a skip would pass unrefereed.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class RequiresAccessAttribute : BeforeAfterTestAttribute
    {
        /// <summary>The environment variable that makes a missing referee a failure.</summary>
        public const string RequiredVariable = "JACKCESS_ACCESS_REQUIRED";

        private static readonly Lazy<string> WhyMissing = new Lazy<string>(Probe);

        public override void Before(System.Reflection.MethodInfo methodUnderTest, IXunitTest test)
        {
            var why = WhyMissing.Value;
            if (why == null) return;
            if (Environment.GetEnvironmentVariable(RequiredVariable) == "1")
                throw new InvalidOperationException(RequiredVariable + "=1, and Access's engine is not here to referee: " + why);
            Assert.Skip("Access's engine is not on this machine, so there is no referee here (" + why + "). Install the Access "
                + "Database Engine 2016 redistributable (x64), or Access; see docs/building-and-testing.md.");
        }

        private static string Probe()
        {
            // Looked up in the registry, not made: an ACE object made and let go before the tests start is one more
            // thing for the redistributable's own threads to trip over (see Dao). A ProgID can be registered with its
            // DLL gone, so the DLL the class names must be there too.
            foreach (var progId in new[] { AceVerification.ProviderName, "DAO.DBEngine.120" })
            {
                using (var clsidKey = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(progId + @"\CLSID"))
                {
                    var clsid = clsidKey?.GetValue(null) as string;
                    if (clsid == null) return progId + " is not registered";
                    var view = Environment.Is64BitProcess ? Microsoft.Win32.RegistryView.Registry64 : Microsoft.Win32.RegistryView.Registry32;
                    using (var server = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.ClassesRoot, view)
                        .OpenSubKey(@"CLSID\" + clsid + @"\InprocServer32"))
                    {
                        var dll = server?.GetValue(null) as string;
                        if (dll == null) return progId + " is registered with no " + (Environment.Is64BitProcess ? "64" : "32") + "-bit server";
                        dll = Environment.ExpandEnvironmentVariables(dll).Trim('"');
                        if (!File.Exists(dll)) return progId + " is registered and its server, " + dll + ", is not there";
                    }
                }
            }
            return null;
        }
    }
}
