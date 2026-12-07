using System.ClientModel;
using EduQuoteRag.Core.Models;
using EduQuoteRag.Core.Services;
using EduQuoteRag.Core.Tools;
using GenerativeAI.Microsoft;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Qdrant.Client;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// 1. Serilog + Seq Yapılandırması
builder.Host.UseSerilog((context, configuration) =>
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console()
        .WriteTo.Seq(context.Configuration["Seq:ServerUrl"] ?? "http://localhost:5341"));

// 2. OpenTelemetry Tracing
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
var chatModel = builder.Configuration["AiSettings:ChatModel"] ?? "gemini-3.5-flash-lite";
var embeddingModel = builder.Configuration["AiSettings:EmbeddingModel"] ?? "gemini-embedding-001";

var openAiClient = new OpenAIClient(
    new ApiKeyCredential(apiKey),
    new OpenAIClientOptions { Endpoint = endpoint });

// Old UseFunctionInvocation(): LLM tool çağrısı istediğinde C# metodunu otomatik çalıştırıp cevabı LLM'e geri besler
// builder.Services.AddChatClient(openAiClient.GetChatClient(chatModel).AsIChatClient())
//     .UseFunctionInvocation();

    // OpenAI adaptörü yerine doğrudan Native Gemini IChatClient:
builder.Services.AddChatClient(new GenerativeAIChatClient(apiKey, chatModel))
    .UseFunctionInvocation();

builder.Services.AddEmbeddingGenerator(openAiClient.GetEmbeddingClient(embeddingModel).AsIEmbeddingGenerator());

// 4. Qdrant, Tools & Domain Servisleri
builder.Services.AddSingleton(_ => new QdrantClient(
    builder.Configuration["Qdrant:Host"] ?? "localhost",
    builder.Configuration.GetValue<int>("Qdrant:Port", 6334)));

builder.Services.AddScoped<BrochureIngestionService>();
builder.Services.AddScoped<QuoteRagService>();
builder.Services.AddScoped<QuotePricingTools>();
builder.Services.AddScoped<QuoteAgentService>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseDefaultFiles(); // http://localhost:5292 adresinde otomatik wwwroot/index.html açar
app.UseStaticFiles();

app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(); // http://localhost:5292/scalar/v1 adresinde şık API dokümantasyonu
}

// Qdrant Brochure Ingestion Endpoint
app.MapPost("/api/ingestion/run", async (BrochureIngestionService ingestionService, IWebHostEnvironment env, CancellationToken ct) =>
{
    var jsonPath = Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "..", "docs", "processed", "brochure_pages.json"));
    var count = await ingestionService.IngestFromJsonAsync(jsonPath, ct);
    return Results.Ok(new { Message = "Broşürler başarıyla Qdrant'a indekslendi.", IndexedPages = count });
});

app.MapPost("/api/quotes/ask", async (
    QuoteQueryRequest request,
    QuoteRagService ragService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
        return Results.BadRequest(new { Error = "Soru alanı boş olamaz." });

    var result = await ragService.AskAsync(request, ct);
    return Results.Ok(result);
});

// Agentic Tool Calling Endpoint
app.MapPost("/api/quotes/agent-ask", async (
    QuoteQueryRequest request,
    QuoteAgentService agentService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
        return Results.BadRequest(new { Error = "Soru alanı boş olamaz." });

    var result = await agentService.RunAgentAsync(request, ct);
    return Results.Ok(result);
});

app.MapControllers();

app.Run();