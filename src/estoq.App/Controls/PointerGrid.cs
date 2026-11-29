using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Estoq.App.Controls;

/// <summary>A Grid that shows the hand cursor, for a row or card the user can click (a brand of the top brands, an entry of a legend).</summary>
public sealed partial class PointerGrid : Grid
{
    public PointerGrid()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }
}
