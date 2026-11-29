namespace EduQuoteRag.Core.Models;

public sealed record CitationReference(
    string SchoolName,
    string City,
    int PageNumber,
    string SectionTitle,
    string QuotedSnippet
);

public sealed record QuoteRagResponse(
    string Answer,
    bool IsGrounded,
    IReadOnlyList<CitationReference> Citations,
    double LatencyMs
);