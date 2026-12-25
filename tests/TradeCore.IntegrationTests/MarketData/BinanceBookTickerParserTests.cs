using System.Text;
using Shouldly;
using TradeCore.Infrastructure.MarketData;
using Xunit;

namespace TradeCore.IntegrationTests.MarketData;

public sealed class BinanceBookTickerParserTests
{
    [Fact]
    public void TryParse_CombinedStreamPayload_ShouldParseExactDecimals()
    {
        const string json = """
            {"stream":"solusdt@bookTicker","data":{"u":31100328089,"s":"SOLUSDT","b":"60.95000000","B":"1624.65100000","a":"60.96000000","A":"528.32300000"}}
            """;

        var ok = BinanceBookTickerParser.TryParse(Encoding.UTF8.GetBytes(json), out var ticker);

        ok.ShouldBeTrue();
        ticker.ShouldNotBeNull();
        ticker.ExternalSymbol.ShouldBe("SOLUSDT");
        ticker.BidPrice.ShouldBe(60.95m);
        ticker.BidQuantity.ShouldBe(1624.651m);
        ticker.AskPrice.ShouldBe(60.96m);
        ticker.AskQuantity.ShouldBe(528.323m);
    }

    [Fact]
    public void TryParseMarkPrice_CombinedStreamPayload_ShouldParseMarkIndexAndFunding()
    {
        const string json = """
            {"stream":"btcusdt@markPrice@1s","data":{"e":"markPriceUpdate","E":1700000000000,"s":"BTCUSDT","p":"49350.25","i":"49348.10","r":"0.00010000","T":1700006400000}}
            """;

        var ok = BinanceBookTickerParser.TryParseMarkPrice(Encoding.UTF8.GetBytes(json), out var mark);

        ok.ShouldBeTrue();
        mark.ShouldNotBeNull();
        mark.ExternalSymbol.ShouldBe("BTCUSDT");
        mark.MarkPrice.ShouldBe(49_350.25m);
        mark.IndexPrice.ShouldBe(49_348.10m);
        mark.FundingRate.ShouldBe(0.0001m);
        mark.NextFundingTimeUtc.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1700006400000));

        // Book ticker parser must ignore markPriceUpdate messages.
        BinanceBookTickerParser.TryParse(Encoding.UTF8.GetBytes(json), out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"data":{"s":"BTCUSDT","b":"100","B":"1","a":"99","A":"1"}}""")]
    [InlineData("""{"data":{"s":"BTCUSDT","b":"0","B":"1","a":"100","A":"1"}}""")]
    [InlineData("""{"data":{"s":"BTCUSDT","b":100,"B":"1","a":"101","A":"1"}}""")]
    [InlineData("""not valid json""")]
    public void TryParse_InvalidOrCrossedBook_ShouldReturnFalse(string json)
    {
        BinanceBookTickerParser.TryParse(Encoding.UTF8.GetBytes(json), out var ticker).ShouldBeFalse();
        ticker.ShouldBeNull();
    }
}
