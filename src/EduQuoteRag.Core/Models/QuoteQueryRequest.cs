namespace EduQuoteRag.Core.Models;

public sealed record QuoteQueryRequest(
    string Question,
    string? SchoolFilter = null, // Opsiyonel: "English Path", "LSI Education", "Positively Languages"
    int TopK = 5
);