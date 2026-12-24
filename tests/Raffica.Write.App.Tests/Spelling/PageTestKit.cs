using Raffica.Write.Layout;

namespace Raffica.Write.Tests.Layout;

/// <summary>The one member of the layout tests' kit that the linked <c>LayoutOracle</c> names; a test passes the fonts of its own layout, so this catalog is only the oracle's default.</summary>
internal static class PageTestKit
{
    public static readonly FontCatalog ShippedFonts = FontCatalog.CreateShipped();
}
