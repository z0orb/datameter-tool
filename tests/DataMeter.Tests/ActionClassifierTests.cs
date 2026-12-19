using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class ActionClassifierTests
{
    private readonly ActionClassifier _classifier = new();

    [Fact]
    public void Classify_DiscordVoiceOnly_DetectsVoiceCallUdp()
    {
        var ticks = CreateTicks(20, sec =>
        [
            Sample(sec, "exe:discord", "Discord", tcpRx: 0, tcpTx: 0, udpRx: 14_000, udpTx: 12_000, isFg: false, null,
                [Domain("sin1.discord.media", 14_000, 12_000)]),
        ]);

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.VoiceCallUdp, top.Category);
        Assert.Equal(AttributionConfidence.High, top.Confidence);
        Assert.Contains("Voice Call", top.SummaryLabel);
    }

    [Fact]
    public void Classify_DiscordVoiceThenWatchingStream_SplitsRegimes()
    {
        var ticks = CreateTicks(32, sec =>
        {
            if (sec <= 16)
            {
                return
                [
                    Sample(sec, "exe:discord", "Discord", tcpRx: 0, tcpTx: 0, udpRx: 12_000, udpTx: 10_000, isFg: false, null,
                        [Domain("sin1.discord.media", 12_000, 10_000)]),
                ];
            }

            return
            [
                Sample(sec, "exe:discord", "Discord", tcpRx: 0, tcpTx: 0, udpRx: 350_000, udpTx: 15_000, isFg: true, "Discord - Live Stream",
                    [Domain("sin1.discord.media", 350_000, 15_000)]),
            ];
        });

        var report = _classifier.Classify(ticks);

        Assert.Equal(2, report.TopActions.Count);
        Assert.Equal(ActionCategory.LiveStreamVideoUdp, report.TopActions[0].Category);
        Assert.Equal(ActionCategory.VoiceCallUdp, report.TopActions[1].Category);
    }

    [Fact]
    public void Classify_ThoriumRedditWithOsDns_LabelsForegroundBrowsingAndDomains()
    {
        var ticks = CreateTicks(15, sec =>
        {
            var burst = sec % 3 == 0 ? 600_000L : 80_000L;
            return
            [
                Sample(sec, "exe:thorium", "Thorium Browser", tcpRx: burst, tcpTx: 10_000, udpRx: 0, udpTx: 0, isFg: true, "r/pathofexile2 - Reddit",
                    [Domain("v.redd.it", burst, 5_000), Domain("i.redd.it", 10_000, 5_000)]),
            ];
        });

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.ForegroundBrowsingMedia, top.Category);
        Assert.Equal(AttributionConfidence.High, top.Confidence);
        Assert.Equal("r/pathofexile2 - Reddit", top.WindowContext);
        Assert.Contains("v.redd.it", top.SummaryLabel);
    }

    [Fact]
    public void Classify_ThoriumRedditWithDohFallback_StillClassifiesWithHonestUnresolvedLabel()
    {
        var ticks = CreateTicks(12, sec =>
        {
            var burst = sec % 2 == 0 ? 450_000L : 40_000L;
            return
            [
                Sample(sec, "exe:thorium", "Thorium Browser", tcpRx: burst, tcpTx: 8_000, udpRx: 0, udpTx: 0, isFg: true, "r/gaming - Reddit",
                    [Domain(DomainNormalizer.UnresolvedDomainKey, burst, 8_000)]),
            ];
        });

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.ForegroundBrowsingMedia, top.Category);
        Assert.Equal(AttributionConfidence.Medium, top.Confidence);
        Assert.Contains(DomainNormalizer.UnresolvedDisplayLabel, top.SummaryLabel);
    }

    [Fact]
    public void Classify_PathOfExile2_DetectsOnlineGaming()
    {
        var ticks = CreateTicks(20, sec =>
        [
            Sample(sec, "exe:poe2", "Path of Exile 2", tcpRx: 18_000, tcpTx: 7_000, udpRx: 0, udpTx: 0, isFg: true, "Path of Exile 2",
                [Domain("sgp.login.pathofexile.com", 18_000, 7_000)]),
        ]);

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.OnlineGaming, top.Category);
    }

    [Fact]
    public void Classify_DeliveryOptimizationUpload_DetectsBackgroundUpload()
    {
        var ticks = CreateTicks(15, sec =>
        [
            Sample(sec, "service:dosvc", "Delivery Optimization", tcpRx: 5_000, tcpTx: 180_000, udpRx: 0, udpTx: 0, isFg: false, null,
                [Domain("dl.delivery.mp.microsoft.com", 5_000, 180_000)], isService: true),
        ]);

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.BackgroundUpload, top.Category);
    }

    [Fact]
    public void Classify_SteamBackgroundUpdate_DetectsBackgroundBulkDownload()
    {
        var ticks = CreateTicks(15, sec =>
        [
            Sample(sec, "exe:steam", "Steam", tcpRx: 900_000, tcpTx: 20_000, udpRx: 0, udpTx: 0, isFg: false, null,
                [Domain("cache1-sgp1.steamcontent.com", 900_000, 20_000)]),
        ]);

        var report = _classifier.Classify(ticks);
        var top = Assert.Single(report.TopActions);

        Assert.Equal(ActionCategory.BackgroundBulkDownload, top.Category);
    }

    private static List<SecondTickSnapshot> CreateTicks(int seconds, Func<int, IReadOnlyList<AppSecondSample>> sampleFactory)
    {
        var baseTime = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var ticks = new List<SecondTickSnapshot>(seconds);

        long cumRx = 0;
        long cumTx = 0;

        for (var sec = 1; sec <= seconds; sec++)
        {
            var samples = sampleFactory(sec);
            var tickRx = samples.Sum(s => s.RxBytes);
            var tickTx = samples.Sum(s => s.TxBytes);
            cumRx += tickRx;
            cumTx += tickTx;

            ticks.Add(new SecondTickSnapshot(
                sec,
                baseTime.AddSeconds(sec),
                SessionState.Running,
                tickRx,
                tickTx,
                cumRx,
                cumTx,
                0,
                [],
                samples.FirstOrDefault(s => s.IsForeground)?.AppKey,
                samples.FirstOrDefault(s => s.IsForeground)?.ForegroundWindowTitle,
                samples));
        }

        return ticks;
    }

    private static AppSecondSample Sample(
        int sec,
        string appKey,
        string displayName,
        long tcpRx,
        long tcpTx,
        long udpRx,
        long udpTx,
        bool isFg,
        string? title,
        IReadOnlyList<DomainTrafficSummary> domains,
        bool isService = false)
    {
        return new AppSecondSample(sec, appKey, displayName, isService, tcpRx, tcpTx, udpRx, udpTx, isFg, title, domains);
    }

    private static DomainTrafficSummary Domain(string domain, long rx, long tx)
    {
        return new DomainTrafficSummary(domain, DomainNormalizer.FormatDisplayLabel(domain), rx, tx, 1);
    }
}
