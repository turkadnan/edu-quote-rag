namespace EduQuoteRag.Core.Models;

public sealed record ParsedBrochurePage(
    string SchoolName,
    int PriceListYear,
    string SourceFile,
    int PageNumber,
    string MarkdownContent
);