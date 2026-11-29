using System.ClientModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EduQuoteRag.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace EduQuoteRag.Core.Services;

public sealed class BrochureIngestionService(
    QdrantClient qdrantClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    ILogger<BrochureIngestionService> logger)
{
    private const string CollectionName = "school_brochures";

    public async Task<int> IngestFromJsonAsync(string jsonFilePath, CancellationToken ct = default)
    {
        if (!File.Exists(jsonFilePath))
            throw new FileNotFoundException("Parsed brochure JSON not found.", jsonFilePath);

        var json = await File.ReadAllTextAsync(jsonFilePath, ct);
        var pages = JsonSerializer.Deserialize<List<ParsedBrochurePage>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? [];

        var points = new List<PointStruct>();
        bool collectionInitialized = false;

        logger.LogInformation("Toplam {Count} sayfa vektörleştiriliyor (Free Tier kota korumalı mod)...", pages.Count);

        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var textToEmbed = $"School: {page.SchoolName} ({page.PriceListYear}) | Page: {page.PageNumber}\n\n{page.MarkdownContent}";

            var vector = await GenerateEmbeddingWithRetryAsync(textToEmbed, ct);

            if (!collectionInitialized)
            {
                await EnsureCollectionExistsAsync((ulong)vector.Length, ct);
                collectionInitialized = true;
            }

            var point = new PointStruct
            {
                Id = CreateDeterministicGuid($"{page.SchoolName}:{page.PriceListYear}:{page.PageNumber}"),
                Vectors = vector,
                Payload =
                {
                    ["schoolName"] = page.SchoolName,
                    ["priceListYear"] = page.PriceListYear,
                    ["sourceFile"] = page.SourceFile,
                    ["pageNumber"] = page.PageNumber,
                    ["markdownContent"] = page.MarkdownContent
                }
            };

            points.Add(point);

            if (points.Count >= 10)
            {
                await qdrantClient.UpsertAsync(CollectionName, points, cancellationToken: ct);
                logger.LogInformation("İlerleme: {Current}/{Total} sayfa Qdrant'a kaydedildi.", i + 1, pages.Count);
                points.Clear();
            }

            // 30.000 token/dakika Free Tier limitinin altında kalmak için 1.5 sn bekleme
            await Task.Delay(1500, ct);
        }

        if (points.Count > 0)
        {
            await qdrantClient.UpsertAsync(CollectionName, points, cancellationToken: ct);
        }

        logger.LogInformation("Ingestion tamamlandı! Toplam işlenen sayfa: {Total}", pages.Count);
        return pages.Count;
    }

    private async Task<float[]> GenerateEmbeddingWithRetryAsync(string text, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                var result = await embeddingGenerator.GenerateAsync([text], cancellationToken: ct);
                return result[0].Vector.ToArray();
            }
            catch (ClientResultException ex) when (ex.Status == 429)
            {
                logger.LogWarning("Gemini 30K token/dk kotasına ulaşıldı (429). 60 saniye beklenip devam edilecek...");
                await Task.Delay(TimeSpan.FromSeconds(60), ct);
            }
        }
    }

    private static Guid CreateDeterministicGuid(string input)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash);
    }

    private async Task EnsureCollectionExistsAsync(ulong vectorSize, CancellationToken ct)
    {
        var exists = await qdrantClient.CollectionExistsAsync(CollectionName, ct);
        if (!exists)
        {
            logger.LogInformation("Qdrant '{Collection}' koleksiyonu {Size} boyutla oluşturuluyor...", CollectionName, vectorSize);
            await qdrantClient.CreateCollectionAsync(
                CollectionName,
                new VectorParams { Size = vectorSize, Distance = Distance.Cosine },
                cancellationToken: ct);

            await qdrantClient.CreatePayloadIndexAsync(CollectionName, "schoolName", PayloadSchemaType.Keyword, cancellationToken: ct);
            await qdrantClient.CreatePayloadIndexAsync(CollectionName, "priceListYear", PayloadSchemaType.Integer, cancellationToken: ct);
        }
    }
}