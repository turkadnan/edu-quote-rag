using System.ClientModel;
using EduQuoteRag.Core.Services;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Qdrant.Client;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// 1. Serilog + Seq Yapılandırması
builder.Host.UseSerilog((context, configuration) =>
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console()
        .WriteTo.Seq(context.Configuration["Seq:ServerUrl"] ?? "http://localhost:5341"));

// 2. OpenTelemetry Tracing (LLM ve Qdrant çağrılarının süresini izlemek için)
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("EduQuoteRag.Api"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource("EduQuoteRag.*"));


// 3. Gemini (OpenAI-Compatible Endpoint) Yapılandırması
var apiKey = builder.Configuration["AiSettings:ApiKey"]
    ?? throw new InvalidOperationException("AiSettings:ApiKey bulunamadı!");
var endpoint = new Uri(builder.Configuration["AiSettings:Endpoint"]
    ?? "https://generativelanguage.googleapis.com/v1beta/openai/");
var chatModel = builder.Configuration["AiSettings:ChatModel"] ?? "gemini-2.5-flash";
var embeddingModel = builder.Configuration["AiSettings:EmbeddingModel"] ?? "text-embedding-004";

var openAiClient = new OpenAIClient(
    new ApiKeyCredential(apiKey),
    new OpenAIClientOptions { Endpoint = endpoint });

builder.Services.AddChatClient(openAiClient.GetChatClient(chatModel).AsIChatClient());
builder.Services.AddEmbeddingGenerator(openAiClient.GetEmbeddingClient(embeddingModel).AsIEmbeddingGenerator());

// 2. Qdrant & Domain Servisleri
builder.Services.AddSingleton(_ => new QdrantClient(
    builder.Configuration["Qdrant:Host"] ?? "localhost",
    builder.Configuration.GetValue<int>("Qdrant:Port", 6334)));

builder.Services.AddScoped<BrochureIngestionService>();
builder.Services.AddScoped<QuoteRagService>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Ingestion Tetikleyici Endpoint
app.MapPost("/api/ingestion/run", async (BrochureIngestionService ingestionService, IWebHostEnvironment env, CancellationToken ct) =>
{
    var jsonPath = Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "..", "docs", "processed", "brochure_pages.json"));
    var count = await ingestionService.IngestFromJsonAsync(jsonPath, ct);
    return Results.Ok(new { Message = "Broşürler başarıyla Qdrant'a indekslendi.", IndexedPages = count });
});

app.MapPost("/api/quotes/ask", async (
    EduQuoteRag.Core.Models.QuoteQueryRequest request,
    QuoteRagService ragService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
        return Results.BadRequest(new { Error = "Soru alanı boş olamaz." });

    var result = await ragService.AskAsync(request, ct);
    return Results.Ok(result);
});

app.MapControllers();

app.Run();