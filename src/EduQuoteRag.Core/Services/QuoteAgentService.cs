using System.Diagnostics;
using System.Text;
using EduQuoteRag.Core.Models;
using EduQuoteRag.Core.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace EduQuoteRag.Core.Services;

public sealed class QuoteAgentService(
    QdrantClient qdrantClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IChatClient chatClient,
    QuotePricingTools pricingTools,
    ILogger<QuoteAgentService> logger)
{
    private const string CollectionName = "school_brochures";
    private const float MinSimilarityScore = 0.35f;

    public async Task<AgentQuoteResponse> RunAgentAsync(QuoteQueryRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        // 1. Soruyu vektörleştir ve Qdrant'tan ilgili sayfaları getir
        var embeddingResult = await embeddingGenerator.GenerateAsync([request.Question], cancellationToken: ct);
        var queryVector = embeddingResult[0].Vector.ToArray();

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

        var searchResults = await qdrantClient.SearchAsync(
            collectionName: CollectionName,
            vector: queryVector,
            filter: filter,
            limit: 5,
            scoreThreshold: MinSimilarityScore,
            cancellationToken: ct);

        if (searchResults.Count == 0)
        {
            sw.Stop();
            return new AgentQuoteResponse(
                Answer: "Yüklü okul broşürlerinde bu soruya karşılık gelen fiyat veya bilgi bulunamadı.",
                IsGrounded: false,
                SourcesUsed: [],
                LatencyMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2));
        }

        var contextBuilder = new StringBuilder();
        var sources = new List<string>();

        foreach (var hit in searchResults)
        {
            var school = hit.Payload["schoolName"].StringValue;
            var year = hit.Payload["priceListYear"].IntegerValue;
            var page = hit.Payload["pageNumber"].IntegerValue;
            var markdown = hit.Payload["markdownContent"].StringValue;

            sources.Add($"{school} ({year}) - Sayfa {page}");
            contextBuilder.AppendLine($"--- KAYNAK: {school} ({year}) | Sayfa: {page} ---");
            contextBuilder.AppendLine(markdown);
            contextBuilder.AppendLine();
        }

        // 2. C# metodlarını LLM'in kullanabileceği AIFunction araçlarına dönüştür
        var chatOptions = new ChatOptions
        {
            Temperature = 0.0f,
            Tools =
            [
                AIFunctionFactory.Create(pricingTools.CalculateCourseQuote),
                AIFunctionFactory.Create(pricingTools.ConvertToTry)
            ]
        };

        var systemPrompt = """
            Sen bir yurtdışı eğitim danışmanlığı fiyat teklifi ve hesaplama ajanısın.
            Görevin:
            1. Yalnızca sana verilen KAYNAK broşür metinlerindeki gerçek fiyatları ve kayıt/materyal ücretlerini bulmak.
            2. Eğer kullanıcı toplam fiyat, indirim veya TL karşılığı hesaplaması istiyorsa ASLA kafandan aritmetik yapma; mutlaka sana tanımlanan `CalculateCourseQuote` ve gerekirse `ConvertToTry` araçlarını (tools) çağır.
            3. Cevabında kalem kalem dökümü (haftalık ücret, brüt tutar, indirim tutarı, sabit kayıt/ek ücretler, genel toplam ve varsa TL karşılığı) net biçimde göster ve hangi okulun hangi sayfasından aldığını belirt.
            4. Kaynaklarda olmayan bir kampüs, kurs veya fiyat sorulursa kesinlikle uydurma; bilgi bulunamadığını söyle.
            """;

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, $"KAYNAK BROŞÜR SAYFALARI:\n{contextBuilder}\n\nDANIŞMAN SORUSU:\n{request.Question}")
        };

        logger.LogInformation("Agentic akış başlatılıyor: {Question}", request.Question);

        // UseFunctionInvocation middleware'i bu noktada LLM'in tool çağrılarını yakalayıp C# kodunu çalıştırır

        ChatResponse response;
        try
        {
        response = await chatClient.GetResponseAsync(messages, chatOptions, ct);
        }
        catch (System.ClientModel.ClientResultException ex)
        {
            var rawBody = ex.GetRawResponse()?.Content?.ToString();
            logger.LogError("Gemini Tool Calling 400 Detayı: {RawBody}", rawBody);
            throw;
        }

        sw.Stop();
        return new AgentQuoteResponse(
            Answer: response.Text ?? string.Empty,
            IsGrounded: true,
            SourcesUsed: sources,
            LatencyMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }
}

public sealed record AgentQuoteResponse(
    string Answer,
    bool IsGrounded,
    List<string> SourcesUsed,
    double LatencyMs);