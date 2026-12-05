using System.Diagnostics;

namespace EVIX;

internal static class ProcessJobs
{
    private sealed record Job(
        int Id,
        string Name,
        Process Process);

    private static readonly Dictionary<int, Job> jobs = new();

    private static int nextId = 1;

    public static bool IsCommand(string name)
    {
        return name is "spawn" or "jobs" or
            "poll" or "wait" or "kill" or "reap";
    }

    private static Job Find(string[] args)
    {
        if (args.Length != 2 ||
            !int.TryParse(args[1], out int id) ||
            !jobs.TryGetValue(id, out Job? job))
        {
            throw new ArgumentException(
                "Expected a valid EVIX Job ID.");
        }

        return job;
    }

    public static int Execute(
        string[] args, TextWriter output)
    {
        switch (args[0])
        {
            case "spawn":
                return Spawn(args, output);

            case "jobs":
                foreach (Job job in jobs.Values)
                    Describe(job, output);
                return 0;

            case "poll":
                Describe(Find(args), output);
                return 0;

            case "wait":
            {
                Job job = Find(args);

                job.Process.WaitForExit();

                Describe(job, output);

                return job.Process.ExitCode;
            }

            case "kill":
            {
                Job job = Find(args);

                if (!job.Process.HasExited)
                {
                    job.Process.Kill();
                    job.Process.WaitForExit();
                }

                Describe(job, output);

                return 0;
            }

            case "reap":
            {
                int count = 0;

                foreach (int id in jobs.Keys.ToArray())
                {
                    Job job = jobs[id];

                    if (!job.Process.HasExited)
                        continue;

                    job.Process.Dispose();
                    jobs.Remove(id);
                    count++;
                }

                output.WriteLine($"REAPED={count}");

                return 0;
            }

            default:
                return 127;
        }
    }

    private static int Spawn(
        string[] args, TextWriter output)
    {
        if (args.Length < 2)
            throw new ArgumentException(
                "Expected executable name.");

        if (nextId == int.MaxValue)
            throw new InvalidOperationException(
                "Job ID space exhausted.");

        ProcessStartInfo start = new()
        {
            FileName = args[1],
            UseShellExecute = false,
            RedirectStandardInput = true
        };

        foreach (string arg in args.Skip(2))
            start.ArgumentList.Add(arg);

        Process process = Process.Start(start)
            ?? throw new InvalidOperationException(
                "Cannot start process.");

        int id = nextId++;

        jobs.Add(id, new Job(
            id, args[1], process));

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        output.WriteLine(
            $"JOB={id} PID={process.Id}");

        return 0;
    }

    private static void Describe(
        Job job, TextWriter output)
    {
        Process process = job.Process;

        string state = process.HasExited
            ? $"EXITED CODE={process.ExitCode}"
            : "RUNNING";

        output.WriteLine(
            $"JOB={job.Id} PID={process.Id} " +
            $"{state} NAME={job.Name}");
    }

    public static void CloseSession()
    {
        foreach (Job job in jobs.Values)
        {
            try
            {
                if (!job.Process.HasExited)
                {
                    job.Process.Kill();
                    job.Process.WaitForExit();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"EVIX job {job.Id}: {ex.Message}");
            }
            finally
            {
                job.Process.Dispose();
            }
        }

        jobs.Clear();
    }
}
