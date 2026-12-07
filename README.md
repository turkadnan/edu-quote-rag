# EduQuote AI — Agentic RAG & Deterministic Pricing Engine (.NET 10)

Yurtdışı eğitim danışmanlığı operasyonlarında karmaşık ve çok sayfalı okul fiyat broşürlerini (177+ sayfa PDF) anlamlandıran, **halüsinasyon korumalı** ve **deterministik C# araçlarıyla (Tool Calling)** kuruşu kuruşuna fiyat teklifi hesaplayan üretim odaklı (production-grade) **Agentic RAG** sistemi.

---

## Mimari Akış (Architecture)

```mermaid
flowchart TD
    User([Danışman / Web UI / API]) -->|POST /api/quotes/agent-ask| API[.NET 10 Minimal API]
    API --> Embed[Gemini Embedding Model]
    Embed -->|Query Vector + School Payload Filter| Qdrant[(Qdrant Vector DB)]
    Qdrant -->|Top-K Grounded Brochure Pages| Agent[QuoteAgentService\nMicrosoft.Extensions.AI]
    Agent <-->|Native Gemini SDK\nthought_signature preserved| LLM[Gemini 3.5 Flash Lite]
    LLM -->|Function Call Request| Middleware[UseFunctionInvocation Middleware]
    Middleware -->|Deterministic Execution| Tools[QuotePricingTools.cs\nCalculateCourseQuote & ConvertToTry]
    Tools -->|Exact Decimal/Double Result| LLM
    LLM -->|Grounded Breakdown + Citations| API