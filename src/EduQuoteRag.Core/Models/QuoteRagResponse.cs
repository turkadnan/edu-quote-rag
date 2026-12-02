namespace EduQuoteRag.Core.Models;

public sealed record CitationReference(
    string SchoolName,
    string City,
    int PageNumber,
    string QuotedSnippet
);

public sealed record QuoteRagResponse(
    string Answer,
    bool IsGrounded,
    IReadOnlyList<CitationReference> Citations,
    double LatencyMs
);

// LLM'in Structured Output ile dolduracağı iç şema (LatencyMs sistem tarafından ölçülür)
internal sealed record LlmGroundedOutput(
    string Answer,
    bool IsGrounded,
    List<CitationReference> Citations
);