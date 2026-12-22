namespace DevServer.EndToEnd;

/// <summary>Prints each check as it finishes and counts what failed.</summary>
internal sealed class Report
{
    public int Passed { get; private set; }

    public int Failed { get; private set; }

    public int Skipped { get; private set; }

    /// <returns><paramref name="passed"/>, so a caller can stop when going on makes no sense.</returns>
    public bool Check(string name, bool passed, string detail = "")
    {
        if (passed)
        {
            Passed++;
        }
        else
        {
            Failed++;
        }

        Write(passed ? "PASS" : "FAIL", name, detail);
        return passed;
    }

    public void Skip(string name, string reason)
    {
        Skipped++;
        Write("SKIP", name, reason);
    }

    public void Note(string text) => Console.WriteLine("     " + text);

    private static void Write(string outcome, string name, string detail) =>
        Console.WriteLine(string.IsNullOrWhiteSpace(detail) ? $"{outcome} {name}" : $"{outcome} {name} - {detail.Trim()}");
}

/// <summary>Raised when a failed check, already printed, leaves nothing for later checks to use.</summary>
internal sealed class CannotContinueException : Exception;
