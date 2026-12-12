using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using Wp = DocumentFormat.OpenXml.Wordprocessing;

namespace ApplyMate.Api;

/// <summary>
/// Validates resume file signatures and extracts layout-preserving plain text from PDF and DOCX files.
/// </summary>
public static partial class ResumeTextExtractor
{
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
    private static readonly byte[] ZipMagic = [0x50, 0x4B, 0x03, 0x04];

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultipleBlankLinesRegex();

    public static bool HasValidSignature(string path, string extension)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        var normalizedExt = NormalizeExtension(extension);
        if (normalizedExt is not (".pdf" or ".docx"))
            return false;

        Span<byte> header = stackalloc byte[5];
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytesRead = stream.Read(header);
            return normalizedExt switch
            {
                ".pdf" => bytesRead >= PdfMagic.Length && header[..PdfMagic.Length].SequenceEqual(PdfMagic),
                ".docx" => bytesRead >= ZipMagic.Length && header[..ZipMagic.Length].SequenceEqual(ZipMagic),
                _ => false
            };
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string Extract(string path, string extension)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new InvalidOperationException("Resume file was not found.");

        var normalizedExt = NormalizeExtension(extension);
        if (normalizedExt is not (".pdf" or ".docx"))
            throw new InvalidOperationException("Unsupported resume format. Only PDF and DOCX files are supported.");

        if (!HasValidSignature(path, normalizedExt))
            throw new InvalidOperationException($"The uploaded {normalizedExt.TrimStart('.').ToUpperInvariant()} file does not have a valid file signature.");

        var rawText = normalizedExt switch
        {
            ".pdf" => ExtractPdf(path),
            ".docx" => ExtractDocx(path),
            _ => throw new InvalidOperationException("Unsupported resume format.")
        };

        return NormalizeExtractedText(rawText);
    }

    private static string ExtractPdf(string path)
    {
        try
        {
            using var document = PdfDocument.Open(path);
            var pageTexts = new List<string>();

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();
                if (words.Count == 0)
                {
                    if (!string.IsNullOrWhiteSpace(page.Text))
                        pageTexts.Add(page.Text.Trim());
                    continue;
                }

                var lines = words
                    .GroupBy(word => Math.Round(word.BoundingBox.Bottom / 3.0))
                    .OrderByDescending(group => group.Key)
                    .Select(group => string.Join(
                        " ",
                        group.OrderBy(w => w.BoundingBox.Left)
                            .Select(w => w.Text)
                            .Where(t => !string.IsNullOrWhiteSpace(t))).Trim())
                    .Where(line => !string.IsNullOrEmpty(line))
                    .ToList();

                if (lines.Count > 0)
                    pageTexts.Add(string.Join("\n", lines));
            }

            return string.Join("\n\n", pageTexts);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("The PDF file could not be parsed. It may be corrupted or encrypted.", ex);
        }
    }

    private static string ExtractDocx(string path)
    {
        try
        {
            using var document = WordprocessingDocument.Open(path, false);
            var body = document.MainDocumentPart?.Document?.Body
                ?? throw new InvalidOperationException("The DOCX file does not contain a readable document body.");

            var blocks = new List<string>();

            foreach (var element in body.ChildElements)
            {
                switch (element)
                {
                    case Wp.Paragraph paragraph:
                    {
                        var text = ExtractParagraphText(paragraph);
                        if (!string.IsNullOrWhiteSpace(text))
                            blocks.Add(text);
                        break;
                    }
                    case Wp.Table table:
                    {
                        foreach (var row in table.Elements<Wp.TableRow>())
                        {
                            var cellValues = row.Elements<Wp.TableCell>()
                                .Select(ExtractCellText)
                                .Where(cellText => !string.IsNullOrWhiteSpace(cellText))
                                .ToList();

                            if (cellValues.Count > 0)
                                blocks.Add(string.Join(" | ", cellValues));
                        }
                        break;
                    }
                }
            }

            return string.Join("\n", blocks);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("The DOCX file could not be parsed. It may be corrupted.", ex);
        }
    }

    private static string ExtractParagraphText(Wp.Paragraph paragraph)
    {
        var sb = new StringBuilder();
        foreach (var node in paragraph.Descendants())
        {
            if (node.Ancestors<Wp.DeletedRun>().Any())
                continue;

            switch (node)
            {
                case Wp.Text text:
                    sb.Append(text.Text);
                    break;
                case Wp.Break:
                case Wp.CarriageReturn:
                    sb.Append('\n');
                    break;
                case Wp.TabChar:
                    sb.Append(' ');
                    break;
            }
        }

        var lines = sb.ToString()
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrEmpty(line));

        return string.Join("\n", lines);
    }

    private static string ExtractCellText(Wp.TableCell cell)
    {
        var parts = cell.Elements<Wp.Paragraph>()
            .Select(ExtractParagraphText)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Replace('\n', ' '))
            .ToList();

        return string.Join("; ", parts).Trim();
    }

    private static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return "";
        var ext = extension.Trim().ToLowerInvariant();
        return ext.StartsWith('.') ? ext : "." + ext;
    }

    private static string NormalizeExtractedText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var normalized = raw
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        var cleanedLines = normalized
            .Split('\n')
            .Select(line => line.TrimEnd());

        var joined = string.Join("\n", cleanedLines).Trim();
        return MultipleBlankLinesRegex().Replace(joined, "\n\n");
    }
}
