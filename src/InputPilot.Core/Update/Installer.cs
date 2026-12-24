namespace InputPilot.Core.Update;

/// <summary>Replaces the installed program folder and can put the previous one back.</summary>
public sealed class Installer(string target)
{
    public const string ExeName = "InputPilot.exe";

    public string Exe => Path.Combine(target, ExeName);
    private string Next => target + ".new";
    private string Previous => target + ".old";

    /// <summary>Copies first, so the program is away only for the two renames.</summary>
    public void Prepare(string source)
    {
        Delete(Next);
        foreach (string folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories).Prepend(source))
            Directory.CreateDirectory(Path.Combine(Next, Path.GetRelativePath(source, folder)));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(Next, Path.GetRelativePath(source, file)));
    }

    /// <summary>The old program may need a moment to let go of its files, so this keeps trying for a while.</summary>
    public void Swap(TimeSpan patience)
    {
        // Without a target, an earlier swap stopped halfway and the previous folder is the only copy.
        if (Directory.Exists(target))
        {
            Retry(() => Delete(Previous), patience);
            Retry(() => Directory.Move(target, Previous), patience);
        }
        try { Retry(() => Directory.Move(Next, target), patience); }
        catch
        {
            if (Directory.Exists(Previous) && !Directory.Exists(target)) Directory.Move(Previous, target);
            throw;
        }
    }

    /// <summary>Undoes <see cref="Swap"/>. After a first installation there is nothing to put back.</summary>
    public void Restore(TimeSpan patience)
    {
        Retry(() => Delete(target), patience);
        if (Directory.Exists(Previous)) Retry(() => Directory.Move(Previous, target), patience);
    }

    /// <summary>Removes what is no longer needed once the new version runs.</summary>
    public void CleanUp()
    {
        Delete(Next);
        if (Directory.Exists(target)) Delete(Previous);
    }

    private static void Delete(string folder) { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private static void Retry(Action work, TimeSpan patience)
    {
        long until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (true)
        {
            try { work(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && Environment.TickCount64 < until) { Thread.Sleep(200); }
        }
    }
}
