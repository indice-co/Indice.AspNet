using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using MarkdownTable = Markdig.Extensions.Tables.Table;

namespace Indice.Features.Messages.Tests;

/// <summary>
/// PDFsharp/MigraDoc implementation (MIT, free): walks the Markdig AST, builds a MigraDoc document object model and lets
/// MigraDoc lay it out (pagination, headers/footers, page numbers) into a PDFsharp document.
/// </summary>
/// <remarks>
/// The PDFsharp Core build has no font discovery. On Windows the installed fonts are used; on Linux/containers register an
/// <see cref="IFontResolver"/> through <see cref="GlobalFontSettings.FontResolver"/> that serves a font with Greek glyphs.
/// </remarks>
public sealed class MarkdownPdfComposerPdfSharp : IMarkdownPdfComposer
{
    private const double BlockSpacing = 8;
    private const double ListSpacing = 3;
    private const double ListIndent = 18;
    private const double QuoteIndent = 10;
    private const double CellPadding = 4;

    static MarkdownPdfComposerPdfSharp() {
        if (OperatingSystem.IsWindows()) {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
    }

    public string FontFamily { get; init; } = "Arial";
    public string MonospaceFontFamily { get; init; } = "Courier New";

    public byte[] Compose(MarkdownDocument document, MarkdownPdfOptions options) {
        var pdf = new Document();
        pdf.Info.Title = options.Title;
        DefineStyles(pdf);

        var section = pdf.AddSection();
        var page = section.PageSetup;
        page.PageWidth = Unit.FromCentimeter(21);
        page.PageHeight = Unit.FromCentimeter(29.7);
        page.TopMargin = page.BottomMargin = page.LeftMargin = page.RightMargin = Unit.FromCentimeter(2);
        page.HeaderDistance = page.FooterDistance = Unit.FromCentimeter(1);

        section.Headers.Primary.AddParagraph(options.Title).Style = StyleNames.Header;
        var footer = section.Footers.Primary.AddParagraph();
        footer.Style = StyleNames.Footer;
        footer.AddPageField();
        footer.AddText(" / ");
        footer.AddNumPagesField();

        var contentWidth = page.PageWidth.Point - page.LeftMargin.Point - page.RightMargin.Point;
        ComposeBlocks(document, new BlockContext(section.Elements, LeftIndent: 0, contentWidth, new InlineStyle(), ParagraphAlignment.Justify, BlockSpacing, Quote: false));

        var renderer = new PdfDocumentRenderer { Document = pdf };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream);
        return stream.ToArray();
    }

    private void DefineStyles(Document pdf) {
        var normal = pdf.Styles[StyleNames.Normal]!;
        normal.Font.Name = FontFamily;
        normal.Font.Size = 10.5;

        DefineHeading(pdf, 1, size: 18, spaceBefore: 0, spaceAfter: 8);
        DefineHeading(pdf, 2, size: 14, spaceBefore: 10, spaceAfter: 6);
        DefineHeading(pdf, 3, size: 12, spaceBefore: 8, spaceAfter: 4);
        DefineHeading(pdf, 4, size: 10.5, spaceBefore: 6, spaceAfter: 4);

        var header = pdf.Styles[StyleNames.Header]!;
        header.Font.Size = 8;
        header.Font.Color = Colors.DimGray;
        header.ParagraphFormat.Alignment = ParagraphAlignment.Right;

        var footer = pdf.Styles[StyleNames.Footer]!;
        footer.Font.Size = 8;
        footer.Font.Color = Colors.DimGray;
        footer.ParagraphFormat.Alignment = ParagraphAlignment.Center;
    }

    private static void DefineHeading(Document pdf, int level, double size, double spaceBefore, double spaceAfter) {
        var style = pdf.Styles[HeadingStyleName(level)]!;
        style.Font.Size = size;
        style.Font.Bold = true;
        style.ParagraphFormat.Alignment = ParagraphAlignment.Left;
        style.ParagraphFormat.SpaceBefore = Unit.FromPoint(spaceBefore);
        style.ParagraphFormat.SpaceAfter = Unit.FromPoint(spaceAfter);
        style.ParagraphFormat.KeepWithNext = true;
    }

    private static string HeadingStyleName(int level) => $"Heading{Math.Clamp(level, 1, 4)}";

    private void ComposeBlocks(ContainerBlock blocks, BlockContext context) {
        foreach (var block in blocks) {
            ComposeBlock(block, context);
        }
    }

    private void ComposeBlock(Block block, BlockContext context) {
        switch (block) {
            case HeadingBlock heading: {
                var paragraph = context.Target.AddParagraph();
                paragraph.Style = HeadingStyleName(heading.Level);
                paragraph.Format.LeftIndent = Unit.FromPoint(context.LeftIndent);
                ComposeInlines(paragraph, heading.Inline, context.Inline);
                break;
            }
            case ParagraphBlock paragraph:
                ComposeInlines(AddParagraph(context), paragraph.Inline, context.Inline);
                break;
            case ListBlock list:
                ComposeList(list, context);
                break;
            case QuoteBlock quote:
                ComposeBlocks(quote, context with {
                    LeftIndent = context.LeftIndent + QuoteIndent,
                    Width = context.Width - QuoteIndent,
                    Inline = context.Inline with { Italic = true },
                    SpaceAfter = ListSpacing,
                    Quote = true
                });
                RestoreSpacing(context);
                break;
            case ThematicBreakBlock: {
                var rule = AddParagraph(context with { Quote = false });
                rule.Format.Font.Size = 4;
                rule.Format.Borders.Bottom.Width = Unit.FromPoint(0.5);
                rule.Format.Borders.Bottom.Color = Colors.Gray;
                break;
            }
            case MarkdownTable table:
                ComposeTable(table, context);
                break;
            default:
                throw LegalMarkdown.Unsupported(block);
        }
    }

    private void ComposeList(ListBlock list, BlockContext context) {
        var itemContext = context with {
            LeftIndent = context.LeftIndent + ListIndent,
            Width = context.Width - ListIndent,
            SpaceAfter = ListSpacing
        };
        var index = 0;
        foreach (var item in list.OfType<ListItemBlock>()) {
            // Hanging indent: marker sits in the indent, a tab stop aligns the item text with the indent.
            var paragraph = AddParagraph(itemContext);
            paragraph.Format.FirstLineIndent = Unit.FromPoint(-ListIndent);
            paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(itemContext.LeftIndent));
            AddText(paragraph, LegalMarkdown.GetListMarker(list, index++), context.Inline);
            paragraph.AddTab();

            var blocks = item.ToList();
            if (blocks.FirstOrDefault() is ParagraphBlock first) {
                ComposeInlines(paragraph, first.Inline, itemContext.Inline);
                blocks.RemoveAt(0);
            }
            foreach (var block in blocks) {
                ComposeBlock(block, itemContext);
            }
        }
        RestoreSpacing(context);
    }

    private void ComposeTable(MarkdownTable table, BlockContext context) {
        var rows = table.OfType<TableRow>().ToList();
        var columnCount = rows.Max(row => row.Count);
        var columnWidth = context.Width / columnCount;

        var pdfTable = context.Target.AddTable();
        pdfTable.Borders.Width = Unit.FromPoint(0.5);
        pdfTable.Borders.Color = Colors.Gray;
        pdfTable.TopPadding = pdfTable.BottomPadding = pdfTable.LeftPadding = pdfTable.RightPadding = Unit.FromPoint(CellPadding);
        pdfTable.Rows.LeftIndent = Unit.FromPoint(context.LeftIndent);
        for (var i = 0; i < columnCount; i++) {
            pdfTable.AddColumn(Unit.FromPoint(columnWidth));
        }

        foreach (var row in rows) {
            var pdfRow = pdfTable.AddRow();
            pdfRow.HeadingFormat = row.IsHeader;
            if (row.IsHeader) {
                pdfRow.Shading.Color = Colors.WhiteSmoke;
            }
            var cells = row.OfType<TableCell>().ToList();
            for (var columnIndex = 0; columnIndex < cells.Count; columnIndex++) {
                var alignment = columnIndex < table.ColumnDefinitions.Count ? table.ColumnDefinitions[columnIndex].Alignment : null;
                ComposeBlocks(cells[columnIndex], new BlockContext(
                    pdfRow.Cells[columnIndex].Elements,
                    LeftIndent: 0,
                    Width: columnWidth - 2 * CellPadding,
                    context.Inline with { Bold = context.Inline.Bold || row.IsHeader },
                    alignment switch {
                        TableColumnAlign.Right => ParagraphAlignment.Right,
                        TableColumnAlign.Center => ParagraphAlignment.Center,
                        _ => ParagraphAlignment.Left
                    },
                    SpaceAfter: 0,
                    Quote: false));
            }
        }

        // Tables have no "space after"; a small empty paragraph keeps the vertical rhythm.
        var spacer = context.Target.AddParagraph();
        spacer.Format.Font.Size = context.SpaceAfter / 2;
        spacer.Format.SpaceAfter = 0;
    }

    private void ComposeInlines(Paragraph paragraph, ContainerInline? inlines, InlineStyle style) {
        if (inlines is null) {
            return;
        }
        foreach (var inline in inlines) {
            switch (inline) {
                case LiteralInline literal:
                    AddText(paragraph, literal.Content.ToString(), style);
                    break;
                case HtmlEntityInline entity:
                    AddText(paragraph, entity.Transcoded.ToString(), style);
                    break;
                case LineBreakInline { IsHard: true }:
                    paragraph.AddLineBreak();
                    break;
                case LineBreakInline:
                    AddText(paragraph, " ", style);
                    break;
                case CodeInline code:
                    AddText(paragraph, code.Content, style).Font.Name = MonospaceFontFamily;
                    break;
                case AutolinkInline autolink:
                    AddLink(paragraph, autolink.Url, autolink.Url, style);
                    break;
                case LinkInline { IsImage: false } link:
                    AddLink(paragraph, LegalMarkdown.GetPlainText(link), link.Url ?? string.Empty, style);
                    break;
                case EmphasisInline emphasis:
                    ComposeInlines(paragraph, emphasis, LegalMarkdown.GetEmphasis(emphasis) switch {
                        LegalEmphasis.Italic => style with { Italic = true },
                        LegalEmphasis.Bold => style with { Bold = true },
                        LegalEmphasis.Underline => style with { Underline = true },
                        _ => throw LegalMarkdown.Unsupported(emphasis)
                    });
                    break;
                default:
                    throw LegalMarkdown.Unsupported(inline);
            }
        }
    }

    private static Paragraph AddParagraph(BlockContext context) {
        var paragraph = context.Target.AddParagraph();
        paragraph.Format.LeftIndent = Unit.FromPoint(context.LeftIndent);
        paragraph.Format.Alignment = context.Alignment;
        paragraph.Format.SpaceAfter = Unit.FromPoint(context.SpaceAfter);
        if (context.Quote) {
            paragraph.Format.Borders.Left.Width = Unit.FromPoint(2);
            paragraph.Format.Borders.Left.Color = Colors.LightGray;
            paragraph.Format.Borders.DistanceFromLeft = Unit.FromPoint(QuoteIndent - 2);
        }
        return paragraph;
    }

    private static FormattedText AddText(Paragraph paragraph, string text, InlineStyle style) => Apply(paragraph.AddFormattedText(text), style);

    private static void AddLink(Paragraph paragraph, string text, string url, InlineStyle style) {
        var link = paragraph.AddHyperlink(url, HyperlinkType.Web);
        Apply(link.AddFormattedText(text), style with { Underline = true }).Color = Colors.DarkBlue;
    }

    // Only switch formatting on, so paragraph styles (e.g. bold headings) are not overridden.
    private static FormattedText Apply(FormattedText text, InlineStyle style) {
        if (style.Bold) {
            text.Bold = true;
        }
        if (style.Italic) {
            text.Italic = true;
        }
        if (style.Underline) {
            text.Underline = Underline.Single;
        }
        return text;
    }

    // Nested blocks use tight spacing; restore the outer spacing after the last one.
    private static void RestoreSpacing(BlockContext context) {
        if (context.Target.LastObject is Paragraph last) {
            last.Format.SpaceAfter = Unit.FromPoint(context.SpaceAfter);
        }
    }

    private readonly record struct InlineStyle(bool Bold = false, bool Italic = false, bool Underline = false);

    private readonly record struct BlockContext(
        DocumentElements Target,
        double LeftIndent,
        double Width,
        InlineStyle Inline,
        ParagraphAlignment Alignment,
        double SpaceAfter,
        bool Quote);
}
