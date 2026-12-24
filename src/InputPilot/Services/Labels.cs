using System.Diagnostics;
using InputPilot.Core.Ime;

namespace InputPilot.Services;

public static class Labels
{
    public static readonly InputState[] States = [InputState.Chinese, InputState.English, InputState.EnglishKeyboard];
    public static readonly string[] StateNames = ["中文", "英文", "英文键盘"];

    /// <summary>For program rules, which may leave the state open and only set the punctuation.</summary>
    public static readonly InputState[] AppStates = [InputState.Unknown, .. States];
    public static readonly string[] AppStateNames = ["不指定", .. StateNames];

    public static string Of(InputState state) => state switch
    {
        InputState.Chinese => "中文",
        InputState.English => "英文",
        InputState.EnglishKeyboard => "英文键盘",
        _ => "无法识别",
    };

    public static string ProgramName(string? path, string process)
    {
        try
        {
            if (path is not null && FileVersionInfo.GetVersionInfo(path).FileDescription is { } name
                && !string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (FileNotFoundException) { }
        return Path.GetFileNameWithoutExtension(process);
    }
}
