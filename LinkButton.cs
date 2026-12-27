using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace JellycloudMusic;

// Anklickbarer Text (Künstler, Album) mit Handzeiger. Aussehen steht im Stil "Link".
public sealed partial class LinkButton : Button
{
    public LinkButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
}
