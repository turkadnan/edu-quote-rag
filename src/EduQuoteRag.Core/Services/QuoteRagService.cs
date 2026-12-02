using System.Diagnostics;
using System.Text;
using EduQuoteRag.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace EduQuoteRag.Core.Services;

public sealed class QuoteRagService(
    QdrantClient qdrantClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IChatClient chatClient,
    ILogger<QuoteRagService> logger)
{
    private const string CollectionName = "school_brochures";
    private const float MinSimilarityScore = 0.35f;

    public async Task<QuoteRagResponse> AskAsync(QuoteQueryRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        // 1. Soruyu vektöre çevir
        var embeddingResult = await embeddingGenerator.GenerateAsync([request.Question], cancellationToken: ct);
        var queryVector = embeddingResult[0].Vector.ToArray();

        // 2. Opsiyonel okul filtresi oluştur
        Filter? filter = null;
        if (!string.IsNullOrWhiteSpace(request.SchoolFilter))
        {
            filter = new Filter
            {
                Must =
                {
                    new Condition
                    {
                        Field = new FieldCondition
                        {
                            Key = "schoolName",
                            Match = new Match { Keyword = request.SchoolFilter.Trim() }
                        }
                    }
                }
            };
        }

        // 3. Qdrant'tan en alakalı sayfaları getir
        var searchResults = await qdrantClient.SearchAsync(
            collectionName: CollectionName,
            vector: queryVector,
            filter: filter,
            limit: (ulong)Math.Clamp(request.TopK, 1, 10),
            scoreThreshold: MinSimilarityScore,
            cancellationToken: ct);

        if (searchResults.Count == 0)
        {
            sw.Stop();
            logger.LogWarning("Soru için yeterli benzerlikte doküman bulunamadı: {Question}", request.Question);
            return new QuoteRagResponse(
                Answer: "Yüklü okul broşürlerinde bu soruya karşılık gelen kesin bir fiyat veya bilgi bulunamadı.",
                IsGrounded: false,
                Citations: [],
                LatencyMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2));
        }

        // 4. LLM için kanıt bağlamını (Context) inşa et
        var contextBuilder = new StringBuilder();
        foreach (var hit in searchResults)
        {
            var school = hit.Payload["schoolName"].StringValue;
            var year = hit.Payload["priceListYear"].IntegerValue;
            var page = hit.Payload["pageNumber"].IntegerValue;
            var markdown = hit.Payload["markdownContent"].StringValue;

            contextBuilder.AppendLine($"--- KAYNAK: Okul={school} | Yıl={year} | Sayfa={page} | Skor={hit.Score:F2} ---");
            contextBuilder.AppendLine(markdown);
            contextBuilder.AppendLine();
        }

        // 5. Halüsinasyon Önleyici System Prompt & Structured Output Çağrısı
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, """
                Sen uluslararası dil okulları fiyat ve kampanya danışmanlarına hizmet veren kesin doğruluk odaklı bir RAG asistanısın.
                
                KURALLAR (GUARDRAILS):
                1. SADECE aşağıda verilen KAYNAK bloklarındaki bilgilere dayanarak cevap ver. Kendi genel bilgini veya tahminini ASLA kullanma.
                2. Kaynaklarda sorulan şehrin, kursun veya hafta diliminin fiyatı açıkça yazmıyorsa `IsGrounded` alanını `false` yap ve "Broşürlerde bu bilgi yer almıyor" de.
                3. Para birimlerini (GBP, EUR, USD, CAD) ve ek ücretleri (Registration fee, Material fee, High season supplement) asla birbirine karıştırma.
                4. Cevabında kullandığın her bilgi için `Citations` listesine mutlaka ilgili `SchoolName`, `City` (metinde geçiyorsa, yoksa "General"), `PageNumber` ve tablodan aldığın birebir kısa kanıt satırını (`QuotedSnippet`) ekle.
                5. Cevabı Türkçe, net ve maddeler halinde ver.
                """),
            new(ChatRole.User, $"""
                KULLANICI SORUSU:
                {request.Question}

                BROŞÜR KAYNAKLARI:
                {contextBuilder}
                """)
        };

        var response = await chatClient.GetResponseAsync<LlmGroundedOutput>(
            messages,
            new ChatOptions { Temperature = 0.0f }, // Deterministik, yaratıcılıktan uzak, saf veri odaklı
            cancellationToken: ct);

        sw.Stop();

        var structured = response.Result ?? new LlmGroundedOutput(
            "Model yapılandırılmış yanıt üretemedi.",
            false,
            []);

        logger.LogInformation(
            "RAG sorgusu tamamlandı. Grounded={IsGrounded}, Citations={CitationCount}, Latency={Latency}ms",
            structured.IsGrounded,
            structured.Citations.Count,
            sw.Elapsed.TotalMilliseconds);

        return new QuoteRagResponse(
            Answer: structured.Answer,
            IsGrounded: structured.IsGrounded,
            Citations: structured.Citations,
            LatencyMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }
}