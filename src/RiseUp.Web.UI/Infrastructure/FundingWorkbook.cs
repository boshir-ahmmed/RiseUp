using System.IO.Compression;
using System.Xml.Linq;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Framework.Time;

namespace RiseUp.Web.UI.Infrastructure;

internal static class FundingWorkbook
{
    // One private statement. Store user text as inline strings, never spreadsheet formulas.
    public static byte[] Create(IEnumerable<FundingEntry> entries)
    {
        XNamespace sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        XElement Row(params object[] values) => new(sheet + "row", values.Select(x => x is decimal number
            ? new XElement(sheet + "c", new XElement(sheet + "v", number))
            : new XElement(sheet + "c", new XAttribute("t", "inlineStr"),
                new XElement(sheet + "is", new XElement(sheet + "t", string.Concat(x.ToString()!.Where(c => !char.IsControl(c))))))));
        XElement Link(string kind, string target) => new(rel + "Relationships", new XElement(rel + "Relationship",
            new XAttribute("Id", "rId1"), new XAttribute("Type", office.NamespaceName + "/" + kind), new XAttribute("Target", target)));
        XElement Part(string path, string kind) => new(types + "Override", new XAttribute("PartName", path),
            new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{kind}+xml"));
        var data = new XElement(sheet + "sheetData", Row("RiseUp · Private simulation · No real funds · BDT"),
            Row("Case", "Startup", "Investor", "Agreement", "Round", "Type", "Agreed", "Status", "Original BDT",
                "Refunded or reversed BDT", "Net confirmed BDT", "Updated (Dhaka)"));
        foreach (var entry in entries)
        {
            var f = entry.Case;
            data.Add(Row($"RF-{f.Id}", f.Beneficiary, entry.Pair.Investor, f.Agreement, f.Contract?.Round ?? "",
                f.Contract?.InvestmentType ?? "", f.AgreedOn.ToString("yyyy-MM-dd"), FundingText.Label(f.Stage),
                f.AmountPaisa / 100m, (f.Stage is FundingStatus.Refunded or FundingStatus.Reversed ? f.AmountPaisa : f.PartialRefundPaisa) / 100m,
                f.Stage == FundingStatus.Confirmed ? f.NetPaisa / 100m : 0m,
                DhakaTime.ToDhaka(f.UpdatedAtUtc ?? f.CreatedAtUtc).ToString("yyyy-MM-dd HH:mm")));
        }
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string path, XElement root)
            {
                using var stream = zip.CreateEntry(path).Open();
                root.Save(stream, SaveOptions.DisableFormatting);
            }
            Write("[Content_Types].xml", new XElement(types + "Types",
                new XElement(types + "Default", new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                Part("/xl/workbook.xml", "sheet.main"), Part("/xl/worksheets/sheet1.xml", "worksheet")));
            Write("_rels/.rels", Link("officeDocument", "xl/workbook.xml"));
            Write("xl/_rels/workbook.xml.rels", Link("worksheet", "worksheets/sheet1.xml"));
            Write("xl/workbook.xml", new XElement(sheet + "workbook", new XElement(sheet + "sheets",
                new XElement(sheet + "sheet", new XAttribute("name", "Funding"), new XAttribute("sheetId", 1), new XAttribute(office + "id", "rId1")))));
            Write("xl/worksheets/sheet1.xml", new XElement(sheet + "worksheet",
                new XElement(sheet + "cols", new XElement(sheet + "col", new XAttribute("min", 1),
                    new XAttribute("max", 12), new XAttribute("width", 24), new XAttribute("customWidth", 1))), data));
        }
        return buffer.ToArray();
    }
}
