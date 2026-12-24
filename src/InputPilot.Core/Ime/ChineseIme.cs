namespace InputPilot.Core.Ime;

/// <summary>Input methods signal "English mode" in different ways, see <see cref="ImeSnapshot"/>.</summary>
public enum ImeKind { Other, MicrosoftPinyin, WeChat }

public static class ChineseIme
{
    private static readonly Guid WeChat = new("86598FB9-66A2-463E-B9C2-AEB906D477AD"), Pinyin = new("81D4E9C9-1D3B-41BC-9E6C-4B40BF79E35E");

    /// <summary>The one in use, or while another keyboard is, the only one there is.</summary>
    public static ImeKind Current => Find(0);

    /// <summary>Same, from what was read lately. For the keyboard hook, which must not wait.</summary>
    public static ImeKind Recent => Find(1000);

    private static ImeKind Find(int maxAgeMs)
    {
        var chinese = InputMethods.Enabled().Where(m => (m.Id.Language & 0x3FF) == 0x04).ToList();
        if (chinese.Count < 2) return chinese.Count == 1 ? Classify(chinese[0].Id.Clsid) : ImeKind.Other;
        return InputMethods.Active(maxAgeMs) is { } active && (active.Language & 0x3FF) == 0x04 ? Classify(active.Clsid) : ImeKind.Other;
    }

    public static ImeKind Classify(Guid clsid) => clsid == WeChat ? ImeKind.WeChat : clsid == Pinyin ? ImeKind.MicrosoftPinyin : ImeKind.Other;
}
