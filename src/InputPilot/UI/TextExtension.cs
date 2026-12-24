using InputPilot.Core.Languages;
using Microsoft.UI.Xaml.Markup;

namespace InputPilot.UI;

/// <summary>{local:Text Key=apps.title} in XAML is a text in the current language.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class TextExtension : MarkupExtension
{
    public string Key { get; set; } = "";
    protected override object ProvideValue() => Texts.Get(Key);
}
