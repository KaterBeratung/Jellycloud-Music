using JellycloudMusic.Core;
using Microsoft.UI.Xaml.Markup;

namespace JellycloudMusic;

// Beschriftungen aus dem XAML in der gewählten Sprache: {local:Tr De='Abbrechen'}.
public sealed partial class Tr : MarkupExtension
{
    public string De { get; set; } = "";
    protected override object ProvideValue() => Lang.T(De);
}
