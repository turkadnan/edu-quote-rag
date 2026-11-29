namespace EduQuoteRag.Core.Models;

public sealed record BrochureChunk
{
    public required Guid Id { get; init; }
    public required string SchoolName { get; init; }      // Örn: "English Path", "LSI", "Positively Languages"
    public required int PriceListYear { get; init; }       // Örn: 2025, 2027
    public required string Country { get; init; }          // Örn: "UK", "Ireland", "Canada"
    public required string City { get; init; }             // Örn: "London", "Dublin", "Toronto"
    public required string ProgramCategory { get; init; }  // Örn: "Adult", "Junior", "30+", "AcademicYear"
    public required string Currency { get; init; }         // Örn: "GBP", "EUR", "USD", "CAD"
    public required int PageNumber { get; init; }          // Citation için kritik!
    public required string SectionTitle { get; init; }     // Örn: "General English - Weekly Tuition Fees"
    public required string MarkdownContent { get; init; }  // LLM'in okuyacağı temiz Markdown tablosu
}