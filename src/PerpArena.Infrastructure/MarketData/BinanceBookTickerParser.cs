using System.Globalization;
using System.Text.Json;

namespace PerpArena.Infrastructure.MarketData;

public sealed record ParsedBookTicker(
    string ExternalSymbol,
    decimal BidPrice,
    decimal BidQuantity,
    decimal AskPrice,
    decimal AskQuantity);

public sealed record ParsedMarkPrice(
    string ExternalSymbol,
    decimal MarkPrice,
    decimal IndexPrice,
    decimal FundingRate,
    DateTimeOffset NextFundingTimeUtc);

public static class BinanceBookTickerParser
{
    public static bool TryParse(ReadOnlySpan<byte> utf8Json, out ParsedBookTicker? ticker)
    {
        ticker = null;

        try
        {
            using var document = JsonDocument.Parse(utf8Json.ToArray());
            var payload = UnwrapPayload(document.RootElement);

            if (payload.TryGetProperty("e", out var eventProp) &&
                eventProp.ValueKind == JsonValueKind.String &&
                string.Equals(eventProp.GetString(), "markPriceUpdate", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!payload.TryGetProperty("s", out var symbolProp) || symbolProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var symbol = symbolProp.GetString();
            if (string.IsNullOrWhiteSpace(symbol))
            {
                return false;
            }

            if (!TryReadPositiveDecimal(payload, "b", out var bidPrice) ||
                !TryReadNonNegativeDecimal(payload, "B", out var bidQty) ||
                !TryReadPositiveDecimal(payload, "a", out var askPrice) ||
                !TryReadNonNegativeDecimal(payload, "A", out var askQty))
            {
                return false;
            }

            if (askPrice < bidPrice)
            {
                return false;
            }

            ticker = new ParsedBookTicker(symbol.Trim().ToUpperInvariant(), bidPrice, bidQty, askPrice, askQty);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryParseMarkPrice(ReadOnlySpan<byte> utf8Json, out ParsedMarkPrice? markPrice)
    {
        markPrice = null;

        try
        {
            using var document = JsonDocument.Parse(utf8Json.ToArray());
            var payload = UnwrapPayload(document.RootElement);

            if (!payload.TryGetProperty("e", out var eventProp) ||
                eventProp.ValueKind != JsonValueKind.String ||
                !string.Equals(eventProp.GetString(), "markPriceUpdate", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!payload.TryGetProperty("s", out var symbolProp) || symbolProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var symbol = symbolProp.GetString();
            if (string.IsNullOrWhiteSpace(symbol))
            {
                return false;
            }

            if (!TryReadPositiveDecimal(payload, "p", out var mark))
            {
                return false;
            }

            TryReadNonNegativeDecimal(payload, "i", out var index);
            TryReadSignedDecimal(payload, "r", out var fundingRate);

            var nextFunding = DateTimeOffset.UtcNow;
            if (payload.TryGetProperty("T", out var nextProp) && nextProp.ValueKind == JsonValueKind.Number && nextProp.TryGetInt64(out var ms) && ms > 0)
            {
                nextFunding = DateTimeOffset.FromUnixTimeMilliseconds(ms);
            }

            markPrice = new ParsedMarkPrice(symbol.Trim().ToUpperInvariant(), mark, index, fundingRate, nextFunding);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static JsonElement UnwrapPayload(JsonElement root) =>
        root.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object
            ? dataElement
            : root;

    private static bool TryReadPositiveDecimal(JsonElement element, string propertyName, out decimal value)
    {
        value = 0m;
        return TryReadNonNegativeDecimal(element, propertyName, out value) && value > 0m;
    }

    private static bool TryReadNonNegativeDecimal(JsonElement element, string propertyName, out decimal value)
    {
        value = 0m;
        return TryReadSignedDecimal(element, propertyName, out value) && value >= 0m;
    }

    private static bool TryReadSignedDecimal(JsonElement element, string propertyName, out decimal value)
    {
        value = 0m;
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return decimal.TryParse(
            prop.GetString(),
            NumberStyles.Number | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out value);
    }
}
