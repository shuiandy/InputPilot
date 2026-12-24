using Microsoft.Win32;

namespace InputPilot.Core.Ime;

public enum ImeKind { Other, MicrosoftPinyin, WeChat }

/// <summary>Which Chinese IME Windows uses for Simplified Chinese, read from the user's text-service settings.</summary>
public static class ChineseIme
{
    private const string WeChatClsid = "{86598FB9-66A2-463E-B9C2-AEB906D477AD}";
    private const string PinyinClsid = "{81D4E9C9-1D3B-41BC-9E6C-4B40BF79E35E}";
    private const string AssemblyKey =
        @"Software\Microsoft\CTF\Assemblies\0x00000804\{34745C63-B2F0-4784-8B67-5E12C8701A31}";

    private static readonly Lock Gate = new();
    private static ImeKind _kind;
    private static long _expires;

    public static ImeKind Current
    {
        get
        {
            lock (Gate)
            {
                if (Environment.TickCount64 >= _expires)
                {
                    _kind = Detect();
                    _expires = Environment.TickCount64 + 5000;
                }
                return _kind;
            }
        }
    }

    public static ImeKind Classify(string? clsid) => clsid?.ToUpperInvariant() switch
    {
        WeChatClsid => ImeKind.WeChat,
        PinyinClsid => ImeKind.MicrosoftPinyin,
        _ => ImeKind.Other,
    };

    private static ImeKind Detect()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AssemblyKey);
        return Classify(key?.GetValue("Default") as string);
    }
}
