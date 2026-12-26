using System.Globalization;
using System.Runtime.InteropServices;

namespace InputPilot.Core.Ime;

/// <summary>Identifies an input method the way Windows does.</summary>
public readonly record struct MethodId(int Language, Guid Clsid, Guid Profile);

/// <param name="Name">As Windows shows it, e.g. 微信输入法, with the language where that is needed to tell it from another.</param>
public sealed record InputMethod(MethodId Id, string Name);

/// <summary>
/// The input methods the user has turned on in Windows (plain keyboard layouts are not among them), which one is
/// in use, and switching to another. Works from any thread.
/// </summary>
public static class InputMethods
{
    private const uint TextService = 1, FlagEnabled = 2, ForSession = 0x20000000, AnyLanguage = 4;
    private static readonly Guid Keyboard = new("34745C63-B2F0-4784-8B67-5E12C8701A31");

    private static volatile IReadOnlyList<InputMethod>? _enabled;
    private static long _enabledUntil;
    private static volatile Reading? _last;

    private sealed record Reading(MethodId? Method, long At);

    public static IReadOnlyList<InputMethod> Enabled()
    {
        if (_enabled is { } known && Environment.TickCount64 < Volatile.Read(ref _enabledUntil)) return known;
        var found = Ask(profiles =>
        {
            var list = new List<InputMethod>();
            ((IProfileManager)profiles).EnumProfiles(0, out var entries);
            try
            {
                while (entries.Next(1, out var p, out uint count) == 0 && count == 1)
                    if (p.Type == TextService && (p.Flags & FlagEnabled) != 0 && p.Category == Keyboard
                        && new MethodId(p.Language, p.Clsid, p.Profile) is var id && NameFrom(profiles, id) is { } name)
                        list.Add(new InputMethod(id, name));
            }
            finally { if (entries is not null) Marshal.FinalReleaseComObject(entries); }
            return list;
        }) ?? [];
        Volatile.Write(ref _enabledUntil, Environment.TickCount64 + 2000);
        return _enabled = Distinct(found);
    }

    /// <summary>Windows calls both the Japanese and the Korean one Microsoft IME, so names shared by languages get the language.</summary>
    public static IReadOnlyList<InputMethod> Distinct(IReadOnlyList<InputMethod> methods) =>
        [.. methods.Select(m => methods.Any(o => o.Name == m.Name && o.Id.Language != m.Id.Language) ? m with { Name = $"{m.Name} ({LanguageName(m.Id.Language)})" } : m)];

    private static string LanguageName(int language)
    {
        try { return CultureInfo.GetCultureInfo(language) is { IsNeutralCulture: false, Parent: { Name.Length: > 0 } parent } ? parent.DisplayName : CultureInfo.GetCultureInfo(language).DisplayName; }
        catch (CultureNotFoundException) { return $"0x{language:X4}"; }
    }

    /// <summary>The enabled methods of one language, when there is a choice to make; otherwise empty.</summary>
    public static IReadOnlyList<InputMethod> Choices(int language)
    {
        var same = Enabled().Where(m => m.Id.Language == language).ToList();
        return same.Count > 1 ? same : [];
    }

    /// <summary>The one in use now. Null while a plain keyboard layout is.</summary>
    /// <param name="maxAgeMs">Accept an earlier answer that is at most this old.</param>
    public static MethodId? Active(int maxAgeMs = 0)
    {
        if (maxAgeMs > 0 && _last is { } last && Environment.TickCount64 - last.At <= maxAgeMs) return last.Method;
        MethodId? now = Ask(profiles => ((IProfileManager)profiles).GetActiveProfile(Keyboard, out var p) == 0 && p.Type == TextService
            ? new MethodId(p.Language, p.Clsid, p.Profile) : (MethodId?)null);
        _last = new Reading(now, Environment.TickCount64);
        return now;
    }

    /// <summary>Switches the program in front, and like Win+Space every other one too.</summary>
    public static bool Activate(MethodId id) => Ask(profiles =>
        ((IProfileManager)profiles).ActivateProfile(TextService, (ushort)id.Language, id.Clsid, id.Profile, 0, ForSession | AnyLanguage) == 0);

    /// <summary>Also finds the name of a method that is installed but turned off.</summary>
    public static string? Name(MethodId id) => Enabled().FirstOrDefault(m => m.Id == id)?.Name ?? Ask(profiles => NameFrom(profiles, id));

    private static string? NameFrom(object profiles, MethodId id) =>
        ((IProfiles)profiles).GetLanguageProfileDescription(id.Clsid, (ushort)id.Language, id.Profile, out string? name) == 0
            && !string.IsNullOrWhiteSpace(name) ? name : null;

    /// <summary>
    /// Windows remembers the active method per thread and does not tell a thread without windows about later
    /// switches, so each question gets a thread of its own (2 to 3 ms).
    /// </summary>
    private static T? Ask<T>(Func<object, T?> question)
    {
        T? answer = default;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (TF_CreateInputProcessorProfiles(out object profiles) != 0) return;
                try { answer = question(profiles); } finally { Marshal.FinalReleaseComObject(profiles); }
            }
            catch (Exception e) { error = e; }
        }) { IsBackground = true, Name = "InputPilot.Methods" };
        thread.Start();
        thread.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        return answer;
    }

    [DllImport("msctf.dll")]
    private static extern int TF_CreateInputProcessorProfiles([MarshalAs(UnmanagedType.IUnknown)] out object profiles);

    [StructLayout(LayoutKind.Sequential)]
    private struct Entry
    {
        public uint Type; public ushort Language; public Guid Clsid, Profile, Category;
        public nint SubstituteLayout; public uint Caps; public nint Layout; public uint Flags;
    }

    [ComImport, Guid("71C6E74D-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEntries
    {
        void Clone(out IEntries copy);
        [PreserveSig] int Next(uint count, out Entry entry, out uint fetched);
    }

    // In both interfaces the methods without parameters are unused; they hold the place in the table.
    [ComImport, Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProfileManager // ITfInputProcessorProfileMgr
    {
        [PreserveSig] int ActivateProfile(uint type, ushort language, in Guid clsid, in Guid profile, nint layout, uint flags);
        void DeactivateProfile(); void GetProfile();
        void EnumProfiles(ushort language, out IEntries list);
        void ReleaseInputProcessor(); void RegisterProfile(); void UnregisterProfile();
        [PreserveSig] int GetActiveProfile(in Guid category, out Entry entry);
    }

    [ComImport, Guid("1F02B6C5-7842-4EE6-8A0B-9A24183A95CA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProfiles // ITfInputProcessorProfiles
    {
        void Register(); void Unregister(); void AddLanguageProfile(); void RemoveLanguageProfile(); void EnumInputProcessorInfo();
        void GetDefaultLanguageProfile(); void SetDefaultLanguageProfile(); void ActivateLanguageProfile(); void GetActiveLanguageProfile();
        [PreserveSig] int GetLanguageProfileDescription(in Guid clsid, ushort language, in Guid profile, [MarshalAs(UnmanagedType.BStr)] out string? name);
    }
}
