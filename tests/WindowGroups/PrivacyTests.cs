using System.Reflection;

internal static unsafe partial class Program
{
    static void TestDiagnosticPrivacy()
    {
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var aliases = kit.GetType("LocalToolkit.TargetAliases", true)!;
        var first = Activator.CreateInstance(aliases)!;
        var second = Activator.CreateInstance(aliases)!;
        string Alias(object table, ulong id) => (string)aliases.GetMethod("For", B)!.Invoke(table, [id])!;
        var token = Alias(first, 42);
        Check(Alias(first, 0) == "0" && token != "42" && token == Alias(first, 42) &&
              token != Alias(first, 43) && token != Alias(second, 42),
              "CSV target aliases are consistent within one load and change across loads");

        var privacy = kit.GetType("LocalToolkit.DiagnosticPrivacy", true)!;
        var error = privacy.GetMethod("Error", methods)!;
        var wrapped = new TargetInvocationException(new IOException("private-path-marker"));
        var detail = (string)error.Invoke(null, [wrapped])!;
        Check(detail.Contains("IOException") && !detail.Contains("private-path-marker"),
              "reports describe wrapped file errors without including the message");

        var add = kit.GetType("LocalToolkit.IconFixModule", true)!.GetMethod("AddSource", methods)!;
        List<Uri> Candidates(string suffix)
        {
            var candidates = new List<Uri>();
            add.Invoke(null, [candidates, new Uri("https://raw.githubusercontent.com/example/repo/main/icon.png" + suffix)]);
            return candidates;
        }
        Check(Candidates("").Count == 2 && Candidates("?signed=example") is [{ Host: "raw.githubusercontent.com" }] &&
              Candidates("#fragment") is [{ Host: "raw.githubusercontent.com" }],
              "only unparameterized public icon paths get a mirror fallback");

        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var writer = kit.GetType("LocalToolkit.MonitorLogWriter", true)!;
        var worker = writer.GetConstructors(B).Single().Invoke([Path.Combine(directory, "events.csv"),
            "test", (Action<Exception>)(_ => throw new InvalidOperationException()), 4096L]);
        ((Task)writer.GetMethod("Complete", B)!.Invoke(worker, null)!).GetAwaiter().GetResult();
        Check(!Directory.Exists(directory), "an idle monitor neither initializes nor rotates diagnostic files");
    }
}
