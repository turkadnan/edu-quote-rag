using System.ComponentModel;
using Microsoft.Extensions.Logging;

namespace EduQuoteRag.Core.Tools;

public sealed class QuotePricingTools(ILogger<QuotePricingTools> logger)
{
    [Description("Dil okulu kursunun indirimli eğitim ücretini, sabit kayıt/materyal ek ücretlerini ve toplam teklif tutarını kesin matematiksel olarak hesaplar. İndirim oranı sadece eğitim ücretine uygulanır, kayıt ücreti sabit eklenir.")]
    public QuoteCalculationResult CalculateCourseQuote(
        [Description("Haftalık liste eğitim ücreti (örn. 310)")] double weeklyTuitionFee,
        [Description("Eğitim süresi hafta sayısı (örn. 12)")] int weeks,
        [Description("Varsa eğitim ücretine uygulanacak indirim yüzdesi (0 ile 100 arası, örn. %20 indirim için 20, indirim yoksa 0)")] double discountPercentage,
        [Description("Kayıt ücreti, materyal ücreti vb. indirim uygulanmayan tek seferlik sabit ek ücretler toplamı (yoksa 0)")] double fixedAdditionalFees,
        [Description("Para birimi kodu (GBP, EUR, USD, CAD vb.)")] string currencyCode)
    {
        logger.LogInformation(
            "🔧 [AGENT TOOL ÇAĞRILDI] CalculateCourseQuote -> Haftalık: {Weekly}, Hafta: {Weeks}, İndirim: %{Discount}, Ek Ücret: {Extra} {Currency}",
            weeklyTuitionFee, weeks, discountPercentage, fixedAdditionalFees, currencyCode);

        var grossTuition = Math.Round(weeklyTuitionFee * weeks, 2);
        var discountAmount = Math.Round(grossTuition * (discountPercentage / 100.0), 2);
        var netTuition = Math.Round(grossTuition - discountAmount, 2);
        var grandTotal = Math.Round(netTuition + fixedAdditionalFees, 2);

        return new QuoteCalculationResult(
            CurrencyCode: currencyCode.ToUpperInvariant(),
            Weeks: weeks,
            WeeklyListPrice: weeklyTuitionFee,
            GrossTuition: grossTuition,
            DiscountPercentage: discountPercentage,
            DiscountAmount: discountAmount,
            NetTuition: netTuition,
            FixedAdditionalFees: fixedAdditionalFees,
            GrandTotal: grandTotal
        );
    }

    [Description("Döviz tutarını güncel referans kur üzerinden Türk Lirasına (TRY) çevirir.")]
    public CurrencyConversionResult ConvertToTry(
        [Description("Çevrilecek döviz tutarı")] double amount,
        [Description("Kaynak para birimi kodu (GBP, EUR, USD)")] string currencyCode)
    {
        logger.LogInformation("💱 [AGENT TOOL ÇAĞRILDI] ConvertToTry -> {Amount} {Currency}", amount, currencyCode);

        double rate = currencyCode.ToUpperInvariant() switch
        {
            "GBP" => 44.50,
            "EUR" => 37.20,
            "USD" => 34.80,
            _ => 1.0
        };

        return new CurrencyConversionResult(
            OriginalAmount: amount,
            CurrencyCode: currencyCode.ToUpperInvariant(),
            ExchangeRate: rate,
            TotalInTry: Math.Round(amount * rate, 2)
        );
    }
}

public sealed record QuoteCalculationResult(
    string CurrencyCode,
    int Weeks,
    double WeeklyListPrice,
    double GrossTuition,
    double DiscountPercentage,
    double DiscountAmount,
    double NetTuition,
    double FixedAdditionalFees,
    double GrandTotal);

public sealed record CurrencyConversionResult(
    double OriginalAmount,
    string CurrencyCode,
    double ExchangeRate,
    double TotalInTry);