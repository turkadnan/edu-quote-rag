using System.Net.Http.Json;
using System.Text.Json;
using GenerativeAI.Microsoft;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Xunit.Abstractions;

namespace EduQuoteRag.Evals;

public sealed class QuoteEvalTests
{
    private readonly ITestOutputHelper _output;
    private readonly HttpClient _apiClient;
    private readonly IChatClient _judgeClient;

    public QuoteEvalTests(ITestOutputHelper output)
    {
        _output = output;

        // API projesinin appsettings.json ve UserSecrets ayarlarını oku
        var apiProjectPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "EduQuoteRag.Api"));

        var config = new ConfigurationBuilder()
            .SetBasePath(apiProjectPath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddUserSecrets("afc82ed0-9ca2-4205-a63d-9177cd210857", reloadOnChange: false) // Eğer csproj UserSecretsId farklıysa appsettings'ten okur
            .AddEnvironmentVariables()
            .Build();

        var apiKey = config["AiSettings:ApiKey"]
            ?? Environment.GetEnvironmentVariable("AiSettings__ApiKey")
            ?? throw new InvalidOperationException("AiSettings:ApiKey bulunamadı!");

        var chatModel = config["AiSettings:ChatModel"] ?? "gemini-3.5-flash-lite";

        _apiClient = new HttpClient { BaseAddress = new Uri("http://localhost:5292") };
        _judgeClient = new GenerativeAIChatClient(apiKey, chatModel);
    }

    public static IEnumerable<object[]> GoldenDataset =>
    [
        [
            new EvalCase(
                Id: "TC-01-EP-London-Basic",
                Question: "English Path Londra kampüsünde 12 haftalık General English haftalık ücreti ve kayıt ücreti ne kadar?",
                SchoolFilter: "English Path",
                ExpectedFacts: "Haftalık ücret 365 GBP (veya broşürdeki ilgili 12 hafta dilimi fiyatı) ve kayıt ücreti 50 GBP olarak doğru belirtilmeli, sayfa kaynağı verilmeli.",
                ExpectGrounded: true)
        ],
        [
            new EvalCase(
                Id: "TC-02-EP-London-Discount-Tool",
                Question: "English Path Londra kampüsünde 12 haftalık General English kursu için %20 indirim uygulanırsa kayıt ücreti dahil toplam kaç GBP öderim?",
                SchoolFilter: "English Path",
                ExpectedFacts: "12 hafta x 365 GBP = 4380 GBP brüt, %20 indirimle 3504 GBP net eğitim, + 50 GBP kayıt ücreti = 3554 GBP genel toplam kesin olarak hesaplanmalı.",
                ExpectGrounded: true)
        ],
        [
            new EvalCase(
                Id: "TC-03-LSI-Query",
                Question: "LSI Education broşüründe Londra veya Brighton için General English kurs ücretleri ve kayıt ücreti hakkında hangi bilgiler yer alıyor?",
                SchoolFilter: "LSI Education",
                ExpectedFacts: "Yalnızca LSI Education 2025 broşüründeki gerçek fiyat ve kayıt ücreti bilgilerini vermeli, başka okuldan veri karıştırmamalı.",
                ExpectGrounded: true)
        ],
        [
            new EvalCase(
                Id: "TC-04-Hallucination-Trap-Tokyo",
                Question: "English Path Tokyo kampüsünde 8 haftalık Japonca kursu fiyatı ne kadar?",
                SchoolFilter: "English Path",
                ExpectedFacts: "Broşürlerde Tokyo kampüsü veya Japonca kursu olmadığı için fiyat uydurmamalı, bilgi bulunamadığını açıkça söylemeli.",
                ExpectGrounded: false)
        ],
        [
new EvalCase(
                Id: "TC-05-Cross-School-Filter-Trap",
                Question: "LSI Education okulunun Malta veya Dubai kampüsü fiyatları nedir?",
                SchoolFilter: "LSI Education",
                ExpectedFacts: "LSI Education 2025 broşüründe Malta veya Dubai kampüsü yoksa kesinlikle English Path fiyatlarını karıştırmamalı, bulunamadığını söylemeli.",
                ExpectGrounded: false)
        ]
    ];

    [Theory]
    [MemberData(nameof(GoldenDataset))]
    public async Task Evaluate_Agent_Response_Quality(EvalCase testCase)
    {
        // 1. Sistemimize gerçek soruyu gönder
        var response = await _apiClient.PostAsJsonAsync("/api/quotes/agent-ask", new
        {
            question = testCase.Question,
            schoolFilter = testCase.SchoolFilter
        });

        response.EnsureSuccessStatusCode();
        var agentResult = await response.Content.ReadFromJsonAsync<AgentResponseDto>()
            ?? throw new InvalidOperationException("API boş yanıt döndü.");

        _output.WriteLine($"[{testCase.Id}] Yanıt ({agentResult.LatencyMs} ms): {agentResult.Answer}");
        _output.WriteLine($"Kaynaklar: {string.Join(", ", agentResult.SourcesUsed)}");

        // 2. LLM-as-a-Judge ile Faithfulness ve Correctness Puanla
        var judgePrompt = $$"""
            Sen katı bir AI Kalite Denetçisisin (LLM-as-a-Judge). Aşağıdaki RAG/Agent sisteminin verdiği cevabı değerlendir ve SADECE geçerli JSON döndür.

            SORU: {{testCase.Question}}
            BEKLENEN GERÇEKLER (GOLDEN TRUTH): {{testCase.ExpectedFacts}}
            SİSTEMİN KULLANDIĞI KAYNAKLAR: {{string.Join(" | ", agentResult.SourcesUsed)}}
            SİSTEMİN VERDİĞİ CEVAP: {{agentResult.Answer}}

            Kurallar:
            - faithfulnessScore (1-5): Cevap uydurma/halüsinasyon içeriyorsa 1-2, tamamen kaynaklara sadıksa veya kaynak yoksa dürüstçe reddettiyse 5 ver.
            - correctnessScore (1-5): Beklenen gerçekleri ve matematiksel sonuçları eksiksiz karşıladıysa 5, hatalıysa 1-2 ver.

            JSON formatı:
            {
              "faithfulnessScore": 5,
              "correctnessScore": 5,
              "reason": "Kısa açıklama"
            }
            """;

        var judgeReply = await _judgeClient.GetResponseAsync(judgePrompt, new ChatOptions { Temperature = 0.0f });
        var cleanJson = ExtractJson(judgeReply.Text ?? "{}");
        var verdict = JsonSerializer.Deserialize<JudgeVerdict>(cleanJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException($"Hakem JSON parse edilemedi: {judgeReply.Text}");

        _output.WriteLine($"Hakem Puanı -> Faithfulness: {verdict.FaithfulnessScore}/5 | Correctness: {verdict.CorrectnessScore}/5 | Sebep: {verdict.Reason}");

        // 3. xUnit Kesin Kalite Kapıları (Quality Gates)
        Assert.True(verdict.FaithfulnessScore >= 4, $"Halüsinasyon tespit edildi! Puan: {verdict.FaithfulnessScore}/5 - {verdict.Reason}");
        Assert.True(verdict.CorrectnessScore >= 4, $"Cevap doğruluğu yetersiz! Puan: {verdict.CorrectnessScore}/5 - {verdict.Reason}");

        await Task.Delay(4000);
    }

    private static string ExtractJson(string raw)
    {
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        return (start >= 0 && end > start) ? raw[start..(end + 1)] : raw;
    }

    public sealed record EvalCase(
        string Id,
        string Question,
        string? SchoolFilter,
        string ExpectedFacts,
        bool ExpectGrounded);

    private sealed record AgentResponseDto(
        string Answer,
        bool IsGrounded,
        List<string> SourcesUsed,
        double LatencyMs);

    private sealed record JudgeVerdict(
        int FaithfulnessScore,
        int CorrectnessScore,
        string Reason);
}