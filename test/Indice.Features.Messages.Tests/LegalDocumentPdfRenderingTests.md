# Spike: Legal Document → PDF (`LegalDocumentPdfRenderingTests`)

> Code: [`LegalDocumentPdfRenderingTests.cs`](./LegalDocumentPdfRenderingTests.cs) (tests, service, interface, shared Markdown subset),
> [`MarkdownPdfComposerQuestPdf.cs`](./MarkdownPdfComposerQuestPdf.cs), [`MarkdownPdfComposerPdfSharp.cs`](./MarkdownPdfComposerPdfSharp.cs)
> Status: **Proof of concept — verified feasible with two PDF engines.** Not production code. It lives in the Messages test project only because that project already references Handlebars.Net.

## Goal

Check that we can build a service that takes:

1. a **legal document template**: Markdown content with Handlebars bindings,
2. a **legal document model** (a C# DTO),

and returns a **PDF that is built in code** (no HTML-to-PDF, no headless browser).

## Pipeline

```
Template (Markdown + {{handlebars}})  +  DTO
        │  Handlebars.Net (MarkdownTextEncoder escapes bound values)
        ▼
Markdown string
        │  LegalMarkdown.Parse: Markdig → AST (MarkdownDocument) + validation of the allowed subset
        ▼
IMarkdownPdfComposer walks the AST
        ├── MarkdownPdfComposerQuestPdf  → QuestPDF fluent API
        └── MarkdownPdfComposerPdfSharp  → MigraDoc document model → PDFsharp
        ▼
byte[] PDF
```

## Libraries

| Package | Version | License | Purpose |
|---|---|---|---|
| `Handlebars.Net` | 2.1.6 | MIT | Template binding (already used by Messages) |
| `Markdig` | 1.5.0 | BSD-2 | Markdown parser / AST (already used in the repo) |
| `QuestPDF` | 2026.9.2 | Community / commercial | PDF engine #1 |
| `PDFsharp-MigraDoc` | **6.2.4 (pinned)** | **MIT** | PDF engine #2 |
| `PdfPig` | 0.1.16 | Apache-2.0 | **Tests only.** Reads text and word positions back out of the PDF so the tests can assert on them |

> ⚠️ **Don't upgrade PDFsharp-MigraDoc past 6.2.4.** 6.2.4 is the last MIT release. From **6.5.0** it is **AGPL-3.0 or commercial**, and it throws `PdfSharpLicenseException` unless a license key is loaded at runtime (we hit this during the spike).

## Which PDF engine?

| | QuestPDF (`MarkdownPdfComposerQuestPdf`) | PDFsharp + MigraDoc (`MarkdownPdfComposerPdfSharp`) |
|---|---|---|
| License | Free (Community) only if company revenue < $1M/year, otherwise paid | **MIT (6.2.4)**, free for any use |
| API style | Modern fluent layout API, relative table columns, flexible containers | Word-like document object model (sections, paragraphs, tables, styles) |
| Code size in spike | ~160 lines | ~300 lines (hanging indents via tab stops, absolute table column widths, spacing fix-ups) |
| Fonts | Uses system fonts automatically; Greek worked out of the box | Core build has no font discovery: Windows fonts are enabled in the spike (`UseWindowsFontsUnderWindows`). **Linux/containers need a custom `IFontResolver`** |
| Strikethrough | Supported | Not supported by MigraDoc, so removed from the subset for both |
| Maintenance | Very active | Active, but newer versions are no longer MIT |

**Recommendation:** use QuestPDF if its license fits us (nicer API, fewer quirks). Otherwise use PDFsharp/MigraDoc 6.2.4. It's fully free and gives the same text output; it just needs a font resolver for Linux. Callers only depend on `IMarkdownPdfComposer`, so we can switch engines later by changing the DI registration.

## Building blocks

| Type | Responsibility |
|---|---|
| `LegalDocumentTemplate` | `Title` + `Content` (Markdown + Handlebars). Would be the DB entity / template DTO. |
| `LegalDocumentModel`, `PartyDto`, `FeeLineDto` | Sample DTO used for binding (parties, list of services, fee table, conditional flag). |
| `LegalDocumentPdfService` | Public API: `RenderMarkdown(template, model)` and `RenderPdf(template, model)`. Takes an `IMarkdownPdfComposer`. Registers the `formatDate` / `formatMoney` helpers, which use the `el-GR` culture. |
| `IMarkdownPdfComposer` | `byte[] Compose(MarkdownDocument document, MarkdownPdfOptions options)`. The engine-agnostic seam. |
| `MarkdownPdfOptions` | Per-document options (currently `Title`, used for the page header and PDF metadata). Page layout options would be added here. |
| `LegalMarkdown` | **The single source of truth for the allowed Markdown subset.** Holds the Markdig `Pipeline`, `Parse` (parse + validate), `Validate`, and helpers shared by both composers (emphasis mapping, list markers, link text). |
| `MarkdownPdfComposerQuestPdf` | Maps Markdig AST nodes to QuestPDF elements. Sets up page layout (A4, 2 cm margins, title header, `n / N` page footer). |
| `MarkdownPdfComposerPdfSharp` | Maps Markdig AST nodes to a MigraDoc document (styles, sections, paragraphs, tables) and renders it with PDFsharp. Same page layout as the QuestPDF one. |
| `MarkdownTextEncoder` | Handlebars `ITextEncoder` that backslash-escapes Markdown punctuation in bound values, so data can't change the document's structure. |
| `LegalDocumentSamples` | Sample "Service Agreement" template and model, plus a template that uses every supported construct. |

## Supported Markdown subset

We support only what legal documents need, and **both composers support exactly the same subset**. `LegalMarkdown.Parse` checks every AST node up front, so **anything else throws `NotSupportedException`** (with the element name and line number) instead of silently rendering wrong. As a safety net, each composer also throws on any node it doesn't handle.

| Markdown | Rendered as |
|---|---|
| `#`, `##`, `###`, `####+` | Headings (18 / 14 / 12 pt / bold) |
| Paragraphs | Justified text |
| `**bold**`, `*italic*`, `***both***` | Font styles |
| `++underline++` | Underline (`UseEmphasisExtras(Inserted)`) |
| `1.` / `-` lists, nested | Numbered / bulleted lists with hanging indentation |
| Pipe tables (`\|:---\|---:\|`) | Bordered table, grey header row, column alignment |
| `> quote` | Indented, italic block with a left border |
| `---` | Horizontal rule |
| Trailing `\` | Hard line break |
| `[text](url)`, `<url>` | Hyperlinks |
| `` `code` `` | Shaded (QuestPDF) / monospace (MigraDoc) text. Don't bind values inside code spans, because escaping doesn't apply there. |
| `&copy;` etc. | HTML entities are decoded |
| Images, raw HTML, code blocks, `~~strike~~`, … | ❌ `NotSupportedException` |

## Handlebars usage in templates

```handlebars
# Service Agreement No. {{ContractNumber}}
Entered into on **{{formatDate EffectiveDate}}**

{{#each Services}}
- {{this}}
{{/each}}

| Description | Monthly amount |
|:---|---:|
{{#each FeeSchedule}}
| {{Description}} | {{formatMoney Amount}} |
{{/each}}

{{#if IncludesConfidentiality}}
## 4. Confidentiality
...
{{/if}}
```

- Block tags (`{{#each}}`, `{{#if}}`) placed on **their own line** don't leave blank lines behind, so they're safe to use inside tables and lists.
- `formatDate` (optional 2nd arg = format string) and `formatMoney` use the `el-GR` culture by default, which can be overridden in the `LegalDocumentPdfService` constructor.

## Tests

Tests marked 🔁 run once per composer (`[MemberData(nameof(Composers))]`), so both engines are checked against the same assertions.

| Test | Verifies |
|---|---|
| `RenderMarkdown_BindsModelIntoTemplate` | DTO values, helpers, `#each` lists/table rows end up in the Markdown; no `{{` left behind; table rows stay contiguous. |
| `RenderMarkdown_OmitsConditionalSection_WhenFlagIsFalse` | `{{#if}}` sections can be turned off from the model. |
| 🔁 `RenderPdf_ProducesPdfContainingRenderedTextWithoutMarkdownSyntax` | A valid PDF is produced. It contains the expected text (incl. Greek and `€`) and no Markdown or Handlebars syntax. It writes the PDF to `%TEMP%\legal-document-spike-agreement-<Composer>-*.pdf`; the path is printed in the test output for visual review. |
| 🔁 `RenderPdf_ModelValuesCannotInjectMarkdownFormatting` | A value like `Acme *Holdings* [Hellas] S.A. \| #1` prints literally (no injection). |
| 🔁 `RenderPdf_SupportsWholeLegalMarkdownSubset` | Every supported construct renders without errors and its text is present. Writes `%TEMP%\legal-document-spike-subset-<Composer>-*.pdf` for side-by-side visual comparison. |
| 🔁 `RenderPdf_IndentsListMarkersAndNestedItems` | Layout check using word positions: the list marker is indented relative to body text and comes before the item text, and nested items are indented further. |
| `RenderPdf_UnsupportedMarkdownConstruct_FailsLoudly` | Images, raw HTML, fenced code blocks and `~~strike~~` throw `NotSupportedException` with a clear message. |
| 🔁 `Compose_UnvalidatedUnsupportedConstruct_FailsLoudly` | A composer called directly with an unvalidated document still throws instead of skipping content. |

Run them:

```powershell
dotnet test --project test\Indice.Features.Messages.Tests -f net10.0 --filter-class Indice.Features.Messages.Tests.LegalDocumentPdfRenderingTests --output Detailed
```

All 16 test cases pass on net8.0 / net9.0 / net10.0.

## Known limitations / open points for the real implementation

1. **Licensing:** QuestPDF is free only for organizations under $1M annual revenue. PDFsharp/MigraDoc is MIT **only up to 6.2.4**. Pin it, and keep Dependabot/Renovate from bumping it to 6.5+ (AGPL/commercial).
2. **Escaping edge case:** if a bound value starts a line with `1.` or `-`, it can still become a list item. Values placed inside sentences (the normal case) are safe.
3. **Fonts:** Greek rendered fine on Windows with both engines. On Linux containers, QuestPDF needs a font with Greek glyphs installed (or `FontManager.RegisterFont`). PDFsharp needs a custom `IFontResolver` set on `GlobalFontSettings.FontResolver` that serves the font files (e.g. embedded resources).
4. **Visual parity:** the two engines produce the same text and structure, but spacing, borders and code styling differ slightly. Only the text and list indentation are asserted; open the `%TEMP%` PDFs to compare the look.
5. **Not covered by the spike:** template storage/versioning, a preview endpoint (`RenderMarkdown` output can be shown with the existing Markdig HTML renderer), numbered clause references, page breaks (could map to a custom marker), signature blocks, header/footer content per template, PDF/A compliance, digital signing.

## Suggested next steps

- Move `LegalDocumentPdfService`, `IMarkdownPdfComposer`, `LegalMarkdown` and `MarkdownTextEncoder` into a core feature project (e.g. `Indice.Features.LegalDocuments.Core`). Put each composer in its own package (e.g. `...LegalDocuments.QuestPdf` / `...LegalDocuments.PdfSharp`) so consumers only pull in the PDF engine they chose.
- Register the composer through DI (`services.AddLegalDocuments().UseQuestPdf()` / `.UsePdfSharp()`).
- Make page layout (margins, header/footer, fonts, culture) configurable through `MarkdownPdfOptions` / options classes.
- Keep the "unsupported construct throws" rule, and call `LegalMarkdown.Parse` when a template is saved, not only when it is rendered.
