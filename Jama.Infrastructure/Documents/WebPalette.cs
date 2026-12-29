using QuestPDF.Infrastructure;

namespace Jama.Infrastructure.Documents;

/// <summary>
/// The web app's palette, kept in sync with its CSS custom properties (--brand / --brand-strong / --brand-2 /
/// --brand-2-strong in styles.css). The invoice and quotation PDFs are drawn in it.
/// </summary>
internal static class WebPalette
{
    public static readonly Color Brand = Color.FromHex("#2594D2");
    public static readonly Color BrandStrong = Color.FromHex("#1A7BB5");
    public static readonly Color Accent = Color.FromHex("#F6993D");
    public static readonly Color Ink = Color.FromHex("#0F2846");
    public static readonly Color InkSoft = Color.FromHex("#3E5872");
    public static readonly Color Muted = Color.FromHex("#7C93A6");
    public static readonly Color PanelBg = Color.FromHex("#F2F8FC");
    public static readonly Color PanelBorder = Color.FromHex("#DCEAF4");
    public static readonly Color RowAlt = Color.FromHex("#F7FAFC");
    public static readonly Color Line = Color.FromHex("#E3EBF1");
    public static readonly Color White = Color.FromHex("#FFFFFF");
}
