using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Indice.Features.Messages.Tests;

/// <summary>
/// QuestPDF implementation: walks the Markdig AST and emits QuestPDF fluent elements.
/// </summary>
/// <remarks>
/// QuestPDF Community license is free only for organizations below $1M annual gross revenue; the host must set
/// <c>QuestPDF.Settings.License</c> before use.
/// </remarks>
public sealed class MarkdownPdfComposerQuestPdf : IMarkdownPdfComposer
{
    public byte[] Compose(MarkdownDocument document, MarkdownPdfOptions options) =>
        Document
            .Create(pdf => pdf.Page(page => {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(style => style.FontSize(10.5f).LineHeight(1.3f));
                page.Header().AlignRight().Text(options.Title).FontSize(8).FontColor(Colors.Grey.Darken1);
                page.Content().PaddingVertical(10).Element(container => ComposeBlocks(container, document, TextStyle.Default, spacing: 8));
                page.Footer().AlignCenter().Text(text => {
                    text.DefaultTextStyle(style => style.FontSize(8).FontColor(Colors.Grey.Darken1));
                    text.CurrentPageNumber();
                    text.Span(" / ");
                    text.TotalPages();
                });
            }))
            .WithMetadata(new DocumentMetadata { Title = options.Title })
            .GeneratePdf();

    private static void ComposeBlocks(IContainer container, ContainerBlock blocks, TextStyle style, float spacing) =>
        container.Column(column => {
            column.Spacing(spacing);
            foreach (var block in blocks) {
                ComposeBlock(column.Item(), block, style);
            }
        });

    private static void ComposeBlock(IContainer container, Block block, TextStyle style) {
        switch (block) {
            case HeadingBlock heading:
                container.PaddingTop(heading.Level == 1 ? 0 : 6).Text(text => ComposeInlines(text, heading.Inline, HeadingStyle(style, heading.Level)));
                break;
            case ParagraphBlock paragraph:
                container.Text(text => {
                    text.Justify();
                    ComposeInlines(text, paragraph.Inline, style);
                });
                break;
            case ListBlock list:
                ComposeList(container, list, style);
                break;
            case QuoteBlock quote:
                container.BorderLeft(2).BorderColor(Colors.Grey.Lighten1).PaddingLeft(8).Element(x => ComposeBlocks(x, quote, style.Italic(), spacing: 4));
                break;
            case ThematicBreakBlock:
                container.PaddingVertical(4).LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                break;
            case Table table:
                ComposeTable(container, table, style);
                break;
            default:
                throw LegalMarkdown.Unsupported(block);
        }
    }

    private static void ComposeList(IContainer container, ListBlock list, TextStyle style) =>
        container.Column(column => {
            column.Spacing(3);
            var index = 0;
            foreach (var item in list.OfType<ListItemBlock>()) {
                var marker = LegalMarkdown.GetListMarker(list, index++);
                column.Item().Row(row => {
                    row.ConstantItem(18).Text(marker).Style(style);
                    row.RelativeItem().Element(x => ComposeBlocks(x, item, style, spacing: 3));
                });
            }
        });

    private static void ComposeTable(IContainer container, Table table, TextStyle style) {
        var rows = table.OfType<TableRow>().ToList();
        var columnCount = rows.Max(row => row.Count);
        container.Table(grid => {
            grid.ColumnsDefinition(columns => {
                for (var i = 0; i < columnCount; i++) {
                    columns.RelativeColumn();
                }
            });
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++) {
                var row = rows[rowIndex];
                var cells = row.OfType<TableCell>().ToList();
                for (var columnIndex = 0; columnIndex < cells.Count; columnIndex++) {
                    var cell = grid.Cell().Row((uint)rowIndex + 1).Column((uint)columnIndex + 1)
                        .Border(0.5f).BorderColor(Colors.Grey.Medium)
                        .Background(row.IsHeader ? Colors.Grey.Lighten3 : Colors.White)
                        .Padding(4);
                    var alignment = columnIndex < table.ColumnDefinitions.Count ? table.ColumnDefinitions[columnIndex].Alignment : null;
                    cell = alignment switch {
                        TableColumnAlign.Right => cell.AlignRight(),
                        TableColumnAlign.Center => cell.AlignCenter(),
                        _ => cell.AlignLeft()
                    };
                    cell.Element(x => ComposeBlocks(x, cells[columnIndex], row.IsHeader ? style.Bold() : style, spacing: 2));
                }
            }
        });
    }

    private static void ComposeInlines(TextDescriptor text, ContainerInline? inlines, TextStyle style) {
        if (inlines is null) {
            return;
        }
        foreach (var inline in inlines) {
            switch (inline) {
                case LiteralInline literal:
                    text.Span(literal.Content.ToString()).Style(style);
                    break;
                case HtmlEntityInline entity:
                    text.Span(entity.Transcoded.ToString()).Style(style);
                    break;
                case LineBreakInline lineBreak:
                    text.Span(lineBreak.IsHard ? "\n" : " ").Style(style);
                    break;
                case CodeInline code:
                    text.Span(code.Content).Style(style.BackgroundColor(Colors.Grey.Lighten3));
                    break;
                case AutolinkInline autolink:
                    text.Hyperlink(autolink.Url, autolink.Url).Style(LinkStyle(style));
                    break;
                case LinkInline { IsImage: false } link:
                    text.Hyperlink(LegalMarkdown.GetPlainText(link), link.Url ?? string.Empty).Style(LinkStyle(style));
                    break;
                case EmphasisInline emphasis:
                    ComposeInlines(text, emphasis, LegalMarkdown.GetEmphasis(emphasis) switch {
                        LegalEmphasis.Italic => style.Italic(),
                        LegalEmphasis.Bold => style.Bold(),
                        LegalEmphasis.Underline => style.Underline(),
                        _ => throw LegalMarkdown.Unsupported(emphasis)
                    });
                    break;
                default:
                    throw LegalMarkdown.Unsupported(inline);
            }
        }
    }

    private static TextStyle HeadingStyle(TextStyle style, int level) => level switch {
        1 => style.FontSize(18).Bold(),
        2 => style.FontSize(14).Bold(),
        3 => style.FontSize(12).Bold(),
        _ => style.Bold()
    };

    private static TextStyle LinkStyle(TextStyle style) => style.Underline().FontColor(Colors.Blue.Darken2);
}
