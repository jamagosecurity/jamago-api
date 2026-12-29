using ClosedXML.Excel;

namespace Jama.Infrastructure.Documents;

/// <summary>What the exported Excel workbooks share.</summary>
internal static class ExcelKit
{
    private static readonly XLColor Brand = XLColor.FromHtml("#" + DocumentLook.Brand);
    private static readonly XLColor BrandStrong = XLColor.FromHtml("#" + DocumentLook.BrandStrong);
    private static readonly XLColor Muted = XLColor.FromHtml("#" + DocumentLook.Muted);

    /// <summary>The company block at the foot of a sheet: a brand rule, then each line centred across the
    /// <paramref name="columns"/> — the strong one (the company name) bold in the brand colour.</summary>
    public static void CompanyLines(IXLWorksheet ws, int top, int columns, (string Text, bool Strong)[] lines)
    {
        ws.Range(top, 1, top, columns).Style.Border.SetTopBorder(XLBorderStyleValues.Medium).Border.SetTopBorderColor(Brand);
        for (var i = 0; i < lines.Length; i++)
        {
            var cell = ws.Range(top + i, 1, top + i, columns).Merge();
            cell.Value = lines[i].Text;
            cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            if (lines[i].Strong) cell.Style.Font.SetBold().Font.SetFontColor(BrandStrong).Font.SetFontSize(11);
            else cell.Style.Font.SetFontColor(Muted).Font.SetFontSize(9);
        }
    }
}
