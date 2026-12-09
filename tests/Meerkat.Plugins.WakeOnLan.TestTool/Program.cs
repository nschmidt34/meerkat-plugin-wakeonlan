using System.Diagnostics;
using System.Globalization;

// A stand-in program for the tests of the program runner. It is the same on every system, instead of sh,
// echo, sleep and the like, which are not on every system. Harmless: it reads and writes what it is told
// to and starts at most one more copy of itself.
switch (args.FirstOrDefault())
{
    case "show":
        // What arrived: each argument in brackets, the folder it runs in, and whether standard input was
        // closed (it would wait here for ever if it were not).
        foreach (var argument in args.Skip(1))
        {
            Console.Out.Write($"[{argument}]\n");
        }

        Console.Out.Write($"{Directory.GetCurrentDirectory()}\n");
        Console.In.ReadToEnd();
        break;
    case "noisy":
        // Thirty lines, then a line in color on the other output, and an error code.
        for (var line = 0; line < 30; line++)
        {
            Console.Out.Write($"line {line}\n");
            Console.Out.Flush();
        }

        Console.Error.Write("\u001b[31mred\u001b[0m\n");
        Console.Error.Flush();
        return 7;
    case "say":
        Console.Out.Write(string.Join(' ', args.Skip(1)) + "\n");
        break;
    case "call":
        // Runs another program by its name, as a script of the user would, and passes on what it said.
        var start = new ProcessStartInfo(args[1], args.Skip(2)) { UseShellExecute = false, RedirectStandardOutput = true };
        using (var called = Process.Start(start))
        {
            Console.Out.Write(called!.StandardOutput.ReadToEnd());
            called.WaitForExit();
            return called.ExitCode;
        }

    case "hang":
        // Starts a program that outlives nothing it should not, writes its number to the file, and waits.
        using (var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["sleep", "60"]) { UseShellExecute = false }))
        {
            File.WriteAllText(args[1], $"{child!.Id}\n");
            child.WaitForExit();
        }

        break;
    case "sleep":
        Thread.Sleep(TimeSpan.FromSeconds(double.Parse(args[1], CultureInfo.InvariantCulture)));
        break;
}

return 0;
