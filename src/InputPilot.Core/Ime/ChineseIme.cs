using Microsoft.Win32;

namespace InputPilot.Core.Ime;

/// <summary>Input methods signal "English mode" in different ways, see <see cref="ImeSnapshot"/>.</summary>
public enum ImeKind { Other, MicrosoftPinyin, WeChat, Sogou, Weasel, Baidu, Doubao }

public static class ChineseIme
{
    private static readonly Guid WeChat = new("86598FB9-66A2-463E-B9C2-AEB906D477AD"), Pinyin = new("81D4E9C9-1D3B-41BC-9E6C-4B40BF79E35E"),
        Sogou = new("E7EA138E-69F8-11D7-A6EA-00065B844310"), Weasel = new("A3F4CDED-B1E9-41EE-9CA6-7B4D0DE6CB0A"),
        Baidu = new("170462E1-875A-4DC4-A37D-EB3CEFDE9FEF"), Doubao = new("9D2B2E2B-3C93-4D2F-9D35-6EEB85F0D2B0");

    private static long _weaselCacheUntil;
    private static bool _weaselUsesOpenStatus;

    /// <summary>The one in use, or while another keyboard is, the only one there is.</summary>
    public static ImeKind Current
    {
        get
        {
            var chinese = InputMethods.Enabled().Where(m => (m.Id.Language & 0x3FF) == 0x04).ToList();
            if (chinese.Count < 2) return chinese.Count == 1 ? Classify(chinese[0].Id.Clsid) : ImeKind.Other;
            return InputMethods.Active() is { } active && (active.Language & 0x3FF) == 0x04 ? Classify(active.Clsid) : ImeKind.Other;
        }
    }

    public static ImeKind Classify(Guid clsid) => clsid == WeChat ? ImeKind.WeChat : clsid == Pinyin ? ImeKind.MicrosoftPinyin
        : clsid == Sogou ? ImeKind.Sogou : clsid == Baidu ? ImeKind.Baidu : clsid == Doubao ? ImeKind.Doubao
        : clsid == Weasel && !WeaselUsesOpenStatus() ? ImeKind.Weasel : ImeKind.Other;

    /// <summary>A Weasel setting that makes the open status work as usual instead of toggling the mode.</summary>
    private static bool WeaselUsesOpenStatus()
    {
        long now = Environment.TickCount64;
        if (now < Volatile.Read(ref _weaselCacheUntil)) return Volatile.Read(ref _weaselUsesOpenStatus);
        bool usesOpen = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Rime\weasel", "ToggleImeOnOpenClose", null) as string == "yes";
        Volatile.Write(ref _weaselUsesOpenStatus, usesOpen);
        Volatile.Write(ref _weaselCacheUntil, now + 2000);
        return usesOpen;
    }
}
