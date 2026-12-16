# CanDoItAll.Tools.Documents

## Purpose

Shared document helper library. Its current surface covers managed document-to-Markdown
conversion plus ClosedXML-backed spreadsheet inspection, bounded previews, cell/range
reading, workbook writing, and editable PowerPoint generation and inspection.

## Project Type

- SDK: `Microsoft.NET.Sdk`
- Target framework(s): `net10.0`
- Validation command:

```powershell
dotnet build src/MAF/Tools/CanDoItAll.Tools.Documents/CanDoItAll.Tools.Documents.csproj
```

## Dependencies

The authoritative project and package dependency list is in [CanDoItAll.Tools.Documents.csproj](CanDoItAll.Tools.Documents.csproj). This README focuses on the project's purpose, boundaries, and validation.

## Architecture Notes

Keep document operations behind typed request/result contracts such as
`WorkspaceDocumentMarkdownConversionRequest`, `SpreadsheetWriteRequest`,
`SpreadsheetRangeReadResult`, and `ISpreadsheetDocumentService`. Callers should not
manipulate ClosedXML objects directly outside this library.

The spreadsheet write path rejects an existing output file unless the caller explicitly
sets `SpreadsheetWriteRequest.Overwrite` to `true`; with that option enabled, the output
is replaced.

## PowerPoint authoring

`PresentationDocumentService.Create` builds an editable 16:9 PPTX. Supply 1–100
slides, each with a title (up to 120 characters), body (up to 2,000 characters)
and optional speaker notes (up to 2,000 characters). A short introduction on a
multi-slide deck becomes a cover. Use plain text for prose, `- ` for bullets,
and consecutive `1. `, `2. ` prefixes for automatic numbering. Text slides can
include an existing PNG or static SVG via `imagePath`. Shorten dense text or
split it between slides if it cannot fit at 10 points in the estimated space.

Choose one of these body formats for data slides, without an image.

- A pipe table with outer pipes, 2–4 columns, a header row, an optional
  Markdown divider and 1–5 data rows. Each cell may contain up to 40 characters.
- A horizontal bar chart with an embedded editable workbook. Use a measure
  heading (up to 56 characters) followed by 2–5 rows. Labels allow up to 32
  characters. Use plain decimal values with a decimal point and up to 15 digits.

```text
Chart: Lead time (days)
Baseline | 35
Option A | 31.5
Option B | 21
```

`PresentationDocumentService.Inspect` reads slide text, table cells, cached
bar chart labels and values, and picture counts. It leaves presenter notes and
workbook contents private. Use the actual presentation editor to verify layout.

## Related Docs

- Repository overview: `README.md` at the repo root
- Current architecture: `docs/architecture/overview.md`
