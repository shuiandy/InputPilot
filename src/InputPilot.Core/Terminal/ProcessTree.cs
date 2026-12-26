using System.Runtime.InteropServices;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Terminal;

public readonly record struct ProcessEntry(uint Id, uint Parent, string Name);

/// <summary>What the program lookup needs to know about processes; replaced by a fake in tests.</summary>
public interface IProcessSource
{
    IReadOnlyList<ProcessEntry> All();
    long StartTime(uint id);
    bool IsConsoleProgram(uint id);
    string? CommandLine(uint id);
}

public static class ProgramFinder
{
    // The program of interest is what these run, not they themselves.
    private static readonly HashSet<string> PassThrough = new(StringComparer.OrdinalIgnoreCase)
    {
        "pwsh", "powershell", "cmd", "bash", "sh", "zsh", "fish", "nu", "xonsh", "elvish", "git", "sudo", "gsudo", "uv", "uvx", "winpty",
    };
    private static readonly HashSet<string> Runtimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "node", "bun", "deno", "python", "python3", "pythonw", "py", "ruby", "java",
    };

    /// <summary>
    /// Names a rule can match, most specific first: the running program, the runtime it uses, then the shells
    /// around it. A shell's rule therefore stays in effect during commands that have no rule of their own.
    /// Processes started by the program itself (Claude Code's tools, for example) are not considered.
    /// </summary>
    public static IReadOnlyList<string> Names(uint root, IProcessSource source)
    {
        var children = source.All().ToLookup(p => p.Parent);
        var names = new List<string>();
        uint current = root;
        string? name = source.All().FirstOrDefault(p => p.Id == root).Name;
        for (int depth = 0; name is not null && depth < 16; depth++)
        {
            string plain = Plain(name);
            names.Insert(0, plain);
            if (Runtimes.Contains(plain) && ScriptName(source.CommandLine(current)) is { } script) names.Insert(0, script);
            if (!PassThrough.Contains(plain)) break;

            // Process ids are reused, so a real child must also be younger than its parent.
            long started = source.StartTime(current);
            uint parent = current;
            var next = children[current]
                .Where(p => p.Id != parent && Plain(p.Name) is not ("conhost" or "OpenConsole") && source.StartTime(p.Id) >= started && source.IsConsoleProgram(p.Id))
                .OrderByDescending(p => source.StartTime(p.Id)).FirstOrDefault();
            (current, name) = (next.Id, next.Name);
        }
        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static string Plain(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    /// <summary>"node ...\node_modules\@google\gemini-cli\dist\index.js" is gemini-cli; "python tool.py" is tool.</summary>
    public static string? ScriptName(string? commandLine)
    {
        if (commandLine is null) return null;
        var arguments = Split(commandLine);
        for (int i = 1; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (argument is "-m" && i + 1 < arguments.Count) return arguments[i + 1];
            if (argument is "-c" or "-e" or "-p" or "--eval" or "--print") return null;
            if (argument.StartsWith('-')) continue;
            var parts = argument.Split('/', '\\');
            int modules = Array.LastIndexOf(parts, "node_modules");
            if (modules >= 0 && modules + 1 < parts.Length)
                return parts[modules + 1].StartsWith('@') && modules + 2 < parts.Length ? parts[modules + 2] : parts[modules + 1];
            string file = Path.GetFileNameWithoutExtension(parts[^1]);
            return file.Length > 0 ? file : null;
        }
        return null;
    }

    private static List<string> Split(string commandLine)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (char c in commandLine)
        {
            if (c == '"') quoted = !quoted;
            else if (c == ' ' && !quoted) { if (current.Length > 0) result.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}

public sealed class SystemProcesses : IProcessSource
{
    private readonly Dictionary<string, bool> _console = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ProcessEntry> _all = [];

    private const int AllDetails = 5, BasicOnly = 252; // the second takes 0.05 ms instead of 8, but older Windows lacks it
    private const int SlowRefreshMs = 500;
    private byte[] _buffer = new byte[256 * 1024];
    private int _query = BasicOnly;
    private long _refreshedAt = long.MinValue / 2;

    /// <summary>The list as of the last <see cref="Refresh"/>.</summary>
    public IReadOnlyList<ProcessEntry> All() => _all;

    public unsafe void Refresh()
    {
        long now = Environment.TickCount64;
        if (_query == AllDetails && now - _refreshedAt < SlowRefreshMs) return;
        _refreshedAt = now;
        for (int attempt = 0; attempt < 8; attempt++)
            fixed (byte* start = _buffer)
            {
                int status = NtQuerySystemInformation(_query, start, _buffer.Length, out int needed);
                if (status == unchecked((int)0xC0000004)) _buffer = new byte[Math.Max(needed, _buffer.Length) + 64 * 1024]; // too small
                else if (status == 0) { _all = Parse(start); return; }
                else if (_query == BasicOnly) _query = AllDetails;
                else return;
            }
    }

    private unsafe List<ProcessEntry> Parse(byte* entry)
    {
        var (id, parent, name) = _query == BasicOnly ? (0x08, 0x10, 0x20) : (0x50, 0x58, 0x38);
        var list = new List<ProcessEntry>(600);
        while (true)
        {
            var text = *(char**)(entry + name + 8); // UNICODE_STRING: length in bytes, then the pointer
            list.Add(new ProcessEntry((uint)*(nint*)(entry + id), (uint)*(nint*)(entry + parent),
                text == null ? "" : new string(text, 0, *(ushort*)(entry + name) / 2)));
            uint next = *(uint*)entry;
            if (next == 0) return list;
            entry += next;
        }
    }

    public long StartTime(uint id) => WithProcess(id, h => GetProcessTimes(h, out long created, out _, out _, out _) ? created : 0);

    public bool IsConsoleProgram(uint id)
    {
        if (Native.ProcessPath(id) is not { } path) return true;
        if (_console.TryGetValue(path, out bool known)) return known;
        if (_console.Count > 500) _console.Clear();
        return _console[path] = ReadSubsystem(path) != 2;
    }

    /// <summary>2 is a window program, 3 a console program. Window programs return the prompt at once.</summary>
    private static int ReadSubsystem(string path)
    {
        try
        {
            using var file = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            if (file.BaseStream.Length < 0x40) return 3;
            file.BaseStream.Position = 0x3C;
            int pe = file.ReadInt32();
            if (pe < 0 || pe + 0x5E > file.BaseStream.Length) return 3;
            file.BaseStream.Position = pe + 0x5C;
            return file.ReadUInt16();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { return 3; }
    }

    public unsafe string? CommandLine(uint id) => WithProcess(id, h =>
    {
        NtQueryInformationProcess(h, 60, null, 0, out int size);
        if (size is <= 0 or > 1 << 20) return null;
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            if (NtQueryInformationProcess(h, 60, p, size, out _) != 0) return null;
            int length = *(ushort*)p / 2; // UNICODE_STRING: length in bytes, then the pointer at offset 8
            return new string(*(char**)(p + 8), 0, length);
        }
    });

    private static T? WithProcess<T>(uint id, Func<nint, T> read)
    {
        nint handle = OpenProcess(0x1000, false, id);
        if (handle == 0) return default;
        try { return read(handle); } finally { CloseHandle(handle); }
    }

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
    [DllImport("ntdll.dll")] private static extern unsafe int NtQuerySystemInformation(int kind, void* buffer, int size, out int needed);
    [DllImport("ntdll.dll")] private static extern unsafe int NtQueryInformationProcess(nint process, int kind, void* buffer, int size, out int needed);
}
