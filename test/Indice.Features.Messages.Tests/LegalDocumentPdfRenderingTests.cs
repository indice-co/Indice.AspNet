using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HandlebarsDotNet;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Indice.Features.Messages.Tests;

/// <summary>
/// Spike: legal document template (Markdown + Handlebars) + DTO -> Handlebars.Net -> Markdig AST -> <see cref="IMarkdownPdfComposer"/> (QuestPDF or PDFsharp/MigraDoc) -> PDF.
/// </summary>
public class LegalDocumentPdfRenderingTests
{
    private readonly ITestOutputHelper _output;

    public LegalDocumentPdfRenderingTests(ITestOutputHelper output) {
        _output = output;
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static TheoryData<Type> Composers => new() {
        typeof(MarkdownPdfComposerQuestPdf),
        typeof(MarkdownPdfComposerPdfSharp)
    };

    [Fact]
    public void RenderMarkdown_BindsModelIntoTemplate() {
        var service = CreateService(typeof(MarkdownPdfComposerQuestPdf));

        var markdown = service.RenderMarkdown(LegalDocumentSamples.ServiceAgreementTemplate, LegalDocumentSamples.CreateModel());
        _output.WriteLine(markdown);

        Assert.Contains("# Service Agreement No. SA\\-2026\\-0042", markdown);
        Assert.Contains("**26/11/2026**", markdown);
        Assert.Contains("**Γεώργιος Παπαδόπουλος**", markdown);
        Assert.Contains("- Hosting and maintenance of the e\\-banking platform", markdown);
        Assert.Contains("| Platform hosting | 1.250,00 € |", markdown);
        Assert.Contains("**1.600,00 €**", markdown);
        Assert.Contains("## 4. Confidentiality", markdown);
        Assert.DoesNotContain("{{", markdown);
        // Standalone {{#each}} lines must not leave blank lines that would break tables/lists.
        Assert.Contains("|:---|---:|\n| Platform hosting", markdown.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void RenderMarkdown_OmitsConditionalSection_WhenFlagIsFalse() {
        var service = CreateService(typeof(MarkdownPdfComposerQuestPdf));
        var model = LegalDocumentSamples.CreateModel();
        model.IncludesConfidentiality = false;

        var markdown = service.RenderMarkdown(LegalDocumentSamples.ServiceAgreementTemplate, model);

        Assert.DoesNotContain("Confidentiality", markdown);
    }

    [Theory]
    [MemberData(nameof(Composers))]
    public void RenderPdf_ProducesPdfContainingRenderedTextWithoutMarkdownSyntax(Type composerType) {
        var service = CreateService(composerType);

        var pdf = service.RenderPdf(LegalDocumentSamples.ServiceAgreementTemplate, LegalDocumentSamples.CreateModel());

        WritePdf(pdf, composerType);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var text = ExtractText(pdf, out var pageCount);
        _output.WriteLine(text);

        Assert.True(pageCount >= 1);
        AssertContainsIgnoringWhitespace("Service Agreement No. SA-2026-0042", text);
        AssertContainsIgnoringWhitespace("Γεώργιος Παπαδόπουλος", text);
        AssertContainsIgnoringWhitespace("Hosting and maintenance of the e-banking platform", text);
        AssertContainsIgnoringWhitespace("Platform hosting", text);
        AssertContainsIgnoringWhitespace("1.600,00 €", text);
        AssertContainsIgnoringWhitespace("Each party shall keep confidential", text);
        // Markdown/Handlebars syntax must have been consumed, not printed.
        Assert.DoesNotContain("**", text);
        Assert.DoesNotContain("{{", text);
        Assert.DoesNotContain("|---", text);
        Assert.DoesNotContain("# Service", text);
    }

    [Theory]
    [MemberData(nameof(Composers))]
    public void RenderPdf_ModelValuesCannotInjectMarkdownFormatting(Type composerType) {
        var service = CreateService(composerType);
        var model = LegalDocumentSamples.CreateModel();
        model.Provider.Name = "Acme *Holdings* [Hellas] S.A. | #1";

        var pdf = service.RenderPdf(LegalDocumentSamples.ServiceAgreementTemplate, model);

        var text = ExtractText(pdf, out _);
        AssertContainsIgnoringWhitespace("Acme *Holdings* [Hellas] S.A. | #1", text);
    }

    [Theory]
    [MemberData(nameof(Composers))]
    public void RenderPdf_SupportsWholeLegalMarkdownSubset(Type composerType) {
        var service = CreateService(composerType);

        var pdf = service.RenderPdf(LegalDocumentSamples.MarkdownSubsetTemplate, new { });

        WritePdf(pdf, composerType, "subset");
        var text = ExtractText(pdf, out _);
        foreach (var expected in new[] { "Heading 4", "bold italic", "underlined", "code", "©", "a link", "https://example.com", "After hard break", "Deep number", "Quoted paragraph two", "Center", "right" }) {
            AssertContainsIgnoringWhitespace(expected, text);
        }
    }

    [Theory]
    [MemberData(nameof(Composers))]
    public void RenderPdf_IndentsListMarkersAndNestedItems(Type composerType) {
        var service = CreateService(composerType);

        var pdf = service.RenderPdf(LegalDocumentSamples.ServiceAgreementTemplate, LegalDocumentSamples.CreateModel());

        using var document = PdfDocument.Open(pdf);
        var words = document.GetPages().SelectMany(page => page.GetWords()).ToList();
        Word First(string text) => words.First(word => word.Text == text);
        var body = First("This");
        var item = First("Hosting");
        var nestedItem = First("provide");
        var bullet = words.First(word => word.Text == "•" && Math.Abs(word.BoundingBox.Bottom - item.BoundingBox.Bottom) < 2);
        Assert.True(body.BoundingBox.Left < bullet.BoundingBox.Left, "List marker should be indented relative to body text.");
        Assert.True(bullet.BoundingBox.Right < item.BoundingBox.Left, "List marker should precede the item text.");
        Assert.True(item.BoundingBox.Left < nestedItem.BoundingBox.Left, "Nested list items should be indented further.");
    }

    [Theory]
    [InlineData("![logo](logo.png)")]
    [InlineData("<b>raw html</b>")]
    [InlineData("```\ncode block\n```")]
    [InlineData("~~struck through~~")]
    public void RenderPdf_UnsupportedMarkdownConstruct_FailsLoudly(string content) {
        var service = CreateService(typeof(MarkdownPdfComposerQuestPdf));
        var template = new LegalDocumentTemplate("Unsupported", $"# Title\n\n{content}");

        var exception = Assert.Throws<NotSupportedException>(() => service.RenderPdf(template, new { }));
        _output.WriteLine(exception.Message);
    }

    [Theory]
    [MemberData(nameof(Composers))]
    public void Compose_UnvalidatedUnsupportedConstruct_FailsLoudly(Type composerType) {
        var composer = (IMarkdownPdfComposer)Activator.CreateInstance(composerType)!;
        var markdown = Markdown.Parse("# Title\n\n![logo](logo.png)", LegalMarkdown.Pipeline);

        Assert.Throws<NotSupportedException>(() => composer.Compose(markdown, new MarkdownPdfOptions("Unsupported")));
    }

    private static LegalDocumentPdfService CreateService(Type composerType) =>
        new((IMarkdownPdfComposer)Activator.CreateInstance(composerType)!);

    private void WritePdf(byte[] pdf, Type composerType, string name = "agreement") {
        var path = Path.Combine(Path.GetTempPath(), $"legal-document-spike-{name}-{composerType.Name}-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, pdf);
        _output.WriteLine($"PDF written to: {path}");
    }

    private static string ExtractText(byte[] pdf, out int pageCount) {
        using var document = PdfDocument.Open(pdf);
        pageCount = document.NumberOfPages;
        return string.Join("\n", document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page)));
    }

    private static void AssertContainsIgnoringWhitespace(string expected, string actual) =>
        Assert.Contains(Regex.Replace(expected, @"\s+", string.Empty), Regex.Replace(actual, @"\s+", string.Empty));
}

#region Spike implementation (would live in a feature project)

public record LegalDocumentTemplate(string Title, string Content);

public class LegalDocumentModel
{
    public string ContractNumber { get; set; } = string.Empty;
    public DateTime EffectiveDate { get; set; }
    public PartyDto Provider { get; set; } = new();
    public PartyDto Customer { get; set; } = new();
    public List<string> Services { get; set; } = [];
    public List<FeeLineDto> FeeSchedule { get; set; } = [];
    public decimal TotalMonthlyFee => FeeSchedule.Sum(x => x.Amount);
    public int PaymentTermDays { get; set; }
    public bool IncludesConfidentiality { get; set; }
    public int ConfidentialityYears { get; set; }
}

public class PartyDto
{
    public string Name { get; set; } = string.Empty;
    public string VatNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Representative { get; set; } = string.Empty;
}

public record FeeLineDto(string Description, decimal Amount);

/// <summary>Template + model -> Markdown (Handlebars.Net) -> Markdig AST -> PDF (via <see cref="IMarkdownPdfComposer"/>).</summary>
public sealed class LegalDocumentPdfService
{
    private readonly IMarkdownPdfComposer _composer;
    private readonly IHandlebars _handlebars;

    public LegalDocumentPdfService(IMarkdownPdfComposer composer, CultureInfo? culture = null) {
        _composer = composer;
        culture ??= CultureInfo.GetCultureInfo("el-GR");
        _handlebars = Handlebars.Create(new HandlebarsConfiguration { TextEncoder = new MarkdownTextEncoder() });
        _handlebars.RegisterHelper("formatDate", (context, arguments) =>
            arguments[0] is DateTime date ? date.ToString(arguments.Length > 1 ? arguments[1]?.ToString() : "d", culture) : string.Empty);
        _handlebars.RegisterHelper("formatMoney", (context, arguments) =>
            arguments[0] is decimal amount ? amount.ToString("C", culture) : string.Empty);
    }

    public string RenderMarkdown(LegalDocumentTemplate template, object model) =>
        _handlebars.Compile(template.Content)(model);

    public byte[] RenderPdf(LegalDocumentTemplate template, object model) =>
        _composer.Compose(LegalMarkdown.Parse(RenderMarkdown(template, model)), new MarkdownPdfOptions(template.Title));
}

/// <summary>Renders a Markdig AST (parsed with <see cref="LegalMarkdown.Pipeline"/>) into a PDF document.</summary>
public interface IMarkdownPdfComposer
{
    /// <summary>Composes the PDF.</summary>
    /// <exception cref="NotSupportedException">The document contains Markdown outside the <see cref="LegalMarkdown"/> subset.</exception>
    byte[] Compose(MarkdownDocument document, MarkdownPdfOptions options);
}

public record MarkdownPdfOptions(string Title);

public enum LegalEmphasis { Italic, Bold, Underline }

/// <summary>The Markdown dialect allowed in legal document templates. Every <see cref="IMarkdownPdfComposer"/> must support exactly this subset.</summary>
public static class LegalMarkdown
{
    // Strikethrough is parsed only so it can be rejected explicitly instead of printing '~~' (MigraDoc cannot render it).
    public static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(EmphasisExtraOptions.Inserted | EmphasisExtraOptions.Strikethrough)
        .Build();

    /// <summary>Parses and validates. Can also be used to validate a template when it is saved.</summary>
    public static MarkdownDocument Parse(string markdown) {
        var document = Markdown.Parse(markdown, Pipeline);
        Validate(document);
        return document;
    }

    public static void Validate(MarkdownDocument document) {
        foreach (var node in document.Descendants()) {
            if (!IsSupported(node)) {
                throw Unsupported(node);
            }
        }
    }

    public static NotSupportedException Unsupported(MarkdownObject node) =>
        new($"Markdown element '{node.GetType().Name}' is not supported in legal documents (line {node.Line + 1}).");

    public static LegalEmphasis? GetEmphasis(EmphasisInline emphasis) => (emphasis.DelimiterChar, emphasis.DelimiterCount) switch {
        ('*' or '_', 1) => LegalEmphasis.Italic,
        ('*' or '_', 2) => LegalEmphasis.Bold,
        ('+', 2) => LegalEmphasis.Underline,
        _ => null
    };

    public static string GetListMarker(ListBlock list, int index) =>
        list.IsOrdered ? $"{(int.TryParse(list.OrderedStart, out var start) ? start : 1) + index}{list.OrderedDelimiter}" : "•";

    public static string GetPlainText(ContainerInline inlines) => string.Concat(inlines.Select(inline => inline switch {
        LiteralInline literal => literal.Content.ToString(),
        ContainerInline container => GetPlainText(container),
        _ => string.Empty
    }));

    private static bool IsSupported(MarkdownObject node) => node switch {
        HeadingBlock or ParagraphBlock or ListBlock or ListItemBlock or QuoteBlock or ThematicBreakBlock => true,
        Table or TableRow or TableCell => true,
        LiteralInline or HtmlEntityInline or LineBreakInline or CodeInline or AutolinkInline => true,
        LinkInline link => !link.IsImage,
        EmphasisInline emphasis => GetEmphasis(emphasis) is not null,
        _ => false
    };
}

/// <summary>Backslash-escapes Markdown punctuation in bound values so model data can never alter document structure/formatting.</summary>
public sealed class MarkdownTextEncoder : ITextEncoder
{
    private const string SpecialCharacters = "\\`*_{}[]<>#+-!|~";

    public void Encode(StringBuilder? text, TextWriter target) {
        if (text is not null) {
            Encode(text.ToString(), target);
        }
    }

    public void Encode(string? text, TextWriter target) {
        if (text is null) {
            return;
        }
        foreach (var character in text) {
            Write(character, target);
        }
    }

    public void Encode<T>(T? text, TextWriter target) where T : IEnumerator<char> {
        if (text is null) {
            return;
        }
        while (text.MoveNext()) {
            Write(text.Current, target);
        }
    }

    private static void Write(char character, TextWriter target) {
        if (SpecialCharacters.Contains(character)) {
            target.Write('\\');
        }
        target.Write(character);
    }
}

internal static class LegalDocumentSamples
{
    public static readonly LegalDocumentTemplate MarkdownSubsetTemplate = new("Markdown subset", """
        # Heading 1
        ## Heading 2
        ### Heading 3
        #### Heading 4

        Plain, *italic*, **bold**, ***bold italic***, ++underlined++, `code`, &copy; entity, [a link](https://www.indice.gr) and <https://example.com>.\
        After hard break.

        1. First
           - Nested bullet
             1. Deep number
        2. Second

        > Quoted paragraph one.
        >
        > Quoted paragraph two.

        ---

        | Left | Center | Right |
        |:-----|:------:|------:|
        | left | center | right |
        """);

    public static readonly LegalDocumentTemplate ServiceAgreementTemplate = new("Service Agreement", """
        # Service Agreement No. {{ContractNumber}}

        This Service Agreement (the **"Agreement"**) is entered into on **{{formatDate EffectiveDate}}** by and between:

        1. **{{Provider.Name}}**, VAT No. {{Provider.VatNumber}}, located at {{Provider.Address}} (the *"Provider"*); and
        2. **{{Customer.Name}}**, VAT No. {{Customer.VatNumber}}, located at {{Customer.Address}} (the *"Customer"*).

        ## 1. Subject Matter

        The Provider undertakes to deliver the following services:

        {{#each Services}}
        - {{this}}
        {{/each}}

        ## 2. Fees

        | Description | Monthly amount |
        |:---|---:|
        {{#each FeeSchedule}}
        | {{Description}} | {{formatMoney Amount}} |
        {{/each}}

        The total monthly fee is **{{formatMoney TotalMonthlyFee}}**, payable within {{PaymentTermDays}} days from the date of invoicing.

        ## 3. Obligations of the Customer

        1. The Customer shall:
           - provide timely access to all systems required for the services;
           - designate a contact person with ***full authority*** to act on its behalf.
        2. The Customer shall ++not++ sublicense the services to third parties.

        {{#if IncludesConfidentiality}}
        ## 4. Confidentiality

        > Each party shall keep confidential all information disclosed by the other party. This obligation survives termination of the Agreement for {{ConfidentialityYears}} years.
        {{/if}}

        ---

        *For the Provider:* {{Provider.Representative}}\
        *For the Customer:* {{Customer.Representative}}
        """);

    public static LegalDocumentModel CreateModel() => new() {
        ContractNumber = "SA-2026-0042",
        EffectiveDate = new DateTime(2026, 11, 26),
        Provider = new PartyDto {
            Name = "Indice S.A.",
            VatNumber = "EL999999999",
            Address = "Athens, Greece",
            Representative = "John Doe, CEO"
        },
        Customer = new PartyDto {
            Name = "Γεώργιος Παπαδόπουλος",
            VatNumber = "EL123456789",
            Address = "Λεωφόρος Κηφισίας 1, Αθήνα",
            Representative = "Γεώργιος Παπαδόπουλος"
        },
        Services = ["Hosting and maintenance of the e-banking platform", "Level 2 support (business days, 09:00-17:00)"],
        FeeSchedule = [new("Platform hosting", 1250m), new("Support", 350m)],
        PaymentTermDays = 30,
        IncludesConfidentiality = true,
        ConfidentialityYears = 5
    };
}

#endregion
