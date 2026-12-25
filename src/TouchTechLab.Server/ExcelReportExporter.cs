using System.IO.Compression;
using System.Security;
using System.Text;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Server;

/// <summary>
/// Generates standards-compliant OpenXML (.xlsx) workbooks with zero native OS/GDI dependencies.
/// Opens cleanly in Microsoft Excel, LibreOffice Calc, and Google Sheets.
/// </summary>
public static class ExcelReportExporter
{
    public static void ExportQuizResults(string outputXlsxPath, QuizDefinition quiz, IReadOnlyList<QuizSubmission> submissions)
    {
        var headers = new[] { "STT", "Tên máy", "Học sinh", "Điểm đạt", "Điểm tối đa", "Tỷ lệ (%)", "Thời gian nộp (UTC)" };
        var rows = new List<string[]>();
        int idx = 1;
        foreach (var s in submissions)
        {
            double pct = s.MaxScore > 0 ? Math.Round(s.Score * 100.0 / s.MaxScore, 1) : 0;
            rows.Add(new[]
            {
                idx.ToString(),
                s.MachineName,
                s.StudentName,
                s.Score.ToString("0.##"),
                s.MaxScore.ToString("0.##"),
                pct.ToString("0.0"),
                s.SubmittedAtUtc.ToString("yyyy-MM-dd HH:mm:ss")
            });
            idx++;
        }

        WriteWorkbook(outputXlsxPath, $"KetQua_{SanitizeSheetName(quiz.Title)}", headers, rows);
    }

    public static void ExportAttendance(string outputXlsxPath, string labName, IReadOnlyList<AttendanceRecord> records)
    {
        var headers = new[] { "STT", "Tên máy", "Mã học sinh", "Họ tên học sinh", "Trạng thái", "Thời gian điểm danh (UTC)" };
        var rows = new List<string[]>();
        int idx = 1;
        foreach (var r in records)
        {
            rows.Add(new[]
            {
                idx.ToString(),
                r.MachineName,
                r.StudentCode,
                r.StudentName,
                r.IsPresent ? "Có mặt" : "Vắng mặt",
                r.CheckedInAtUtc.ToString("yyyy-MM-dd HH:mm:ss")
            });
            idx++;
        }

        WriteWorkbook(outputXlsxPath, $"DiemDanh_{SanitizeSheetName(labName)}", headers, rows);
    }

    public static void WriteWorkbook(string outputXlsxPath, string sheetName, string[] headers, IReadOnlyList<string[]> rows)
    {
        string? dir = Path.GetDirectoryName(outputXlsxPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(outputXlsxPath)) File.Delete(outputXlsxPath);

        string safeSheet = SanitizeSheetName(sheetName);
        if (string.IsNullOrEmpty(safeSheet)) safeSheet = "BaoCao";

        using var zip = ZipFile.Open(outputXlsxPath, ZipArchiveMode.Create);

        WriteEntry(zip, "[Content_Types].xml", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>
  <Override PartName=""/xl/worksheets/sheet1.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
  <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>
</Types>");

        WriteEntry(zip, "_rels/.rels", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
</Relationships>");

        WriteEntry(zip, "xl/_rels/workbook.xml.rels", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet1.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>");

        WriteEntry(zip, "xl/workbook.xml", $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
  <sheets>
    <sheet name=""{EscapeXml(safeSheet)}"" sheetId=""1"" r:id=""rId1""/>
  </sheets>
</workbook>");

        WriteEntry(zip, "xl/styles.xml", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
  <fonts count=""2"">
    <font><sz val=""11""/><name val=""Calibri""/></font>
    <font><b/><sz val=""11""/><name val=""Calibri""/></font>
  </fonts>
  <fills count=""2""><fill><patternFill patternType=""none""/></fill><fill><patternFill patternType=""gray125""/></fill></fills>
  <borders count=""1""><border><left/><right/><top/><bottom/><diagonal/></border></borders>
  <cellStyleXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/></cellStyleXfs>
  <cellXfs count=""2"">
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/>
    <xf numFmtId=""0"" fontId=""1"" fillId=""0"" borderId=""0"" xfId=""0"" applyFont=""1""/>
  </cellXfs>
</styleSheet>");

        var sb = new StringBuilder();
        sb.Append(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
        sb.Append(@"<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main""><sheetData>");

        AppendRow(sb, 1, headers, isHeader: true);
        for (int i = 0; i < rows.Count; i++)
        {
            AppendRow(sb, i + 2, rows[i], isHeader: false);
        }

        sb.Append(@"</sheetData></worksheet>");
        WriteEntry(zip, "xl/worksheets/sheet1.xml", sb.ToString());
    }

    private static void AppendRow(StringBuilder sb, int rowIndex, string[] cells, bool isHeader)
    {
        sb.Append($@"<row r=""{rowIndex}"">");
        for (int c = 0; c < cells.Length; c++)
        {
            string col = ColumnIndexToName(c + 1);
            string style = isHeader ? @" s=""1""" : string.Empty;
            sb.Append($@"<c r=""{col}{rowIndex}"" t=""inlineStr""{style}><is><t>{EscapeXml(cells[c] ?? string.Empty)}</t></is></c>");
        }
        sb.Append("</row>");
    }

    private static string ColumnIndexToName(int index)
    {
        var sb = new StringBuilder();
        while (index > 0)
        {
            int mod = (index - 1) % 26;
            sb.Insert(0, (char)('A' + mod));
            index = (index - mod) / 26;
        }
        return sb.ToString();
    }

    private static string SanitizeSheetName(string name)
    {
        var cleaned = new StringBuilder();
        foreach (char ch in name)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == ' ')
            {
                cleaned.Append(ch);
            }
        }
        string s = cleaned.ToString().Trim();
        return s.Length > 28 ? s[..28] : s;
    }

    private static string EscapeXml(string value) => SecurityElement.Escape(value) ?? string.Empty;

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
