using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class SpikeDetectorTests
{
    [Fact]
    public void Detect_FindsMergedSpikeAndIdentifiesPrimaryCulprit()
    {
        var baseTime = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var ticks = new List<SecondTickSnapshot>();

        for (var sec = 1; sec <= 40; sec++)
        {
            var isSpike = sec is >= 20 and <= 24;
            var steamRx = isSpike ? 800_000L : 0L;
            var gameRx = 15_000L;
            var gameTx = 5_000L;

            var samples = new List<AppSecondSample>
            {
                new(sec, "exe:poe2", "Path of Exile 2", false, gameRx, gameTx, 0, 0, true, "Path of Exile 2", []),
            };

            if (steamRx > 0)
            {
                samples.Add(new AppSecondSample(
                    sec,
                    "exe:steam",
                    "Steam",
                    false,
                    steamRx,
                    10_000,
                    0,
                    0,
                    false,
                    null,
                    [new DomainTrafficSummary("steamcontent.com", DomainNormalizer.FormatDisplayLabel("steamcontent.com"), steamRx, 10_000, 1)]));
            }

            var tickRx = gameRx + steamRx;
            var tickTx = gameTx + (steamRx > 0 ? 10_000 : 0);

            ticks.Add(new SecondTickSnapshot(
                sec,
                baseTime.AddSeconds(sec),
                SessionState.Running,
                tickRx,
                tickTx,
                tickRx * sec,
                tickTx * sec,
                0,
                [],
                "exe:poe2",
                "Path of Exile 2",
                samples));
        }

        var detector = new SpikeDetector();
        var spikes = detector.Detect(ticks);

        var spike = Assert.Single(spikes);
        Assert.Equal("exe:steam", spike.PrimaryAppKey);
        Assert.Equal("Steam", spike.PrimaryAppName);
        Assert.Equal(ActionCategory.BackgroundBulkDownload, spike.Category);
        Assert.True(spike.TotalBytes >= 4_000_000);
    }

    [Fact]
    public void Detect_FlatLowTraffic_ReturnsNoSpikes()
    {
        var baseTime = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var ticks = Enumerable.Range(1, 20)
            .Select(sec => new SecondTickSnapshot(
                sec,
                baseTime.AddSeconds(sec),
                SessionState.Running,
                20_000,
                5_000,
                20_000 * sec,
                5_000 * sec,
                0,
                []))
            .ToList();

        var detector = new SpikeDetector();
        Assert.Empty(detector.Detect(ticks));
    }
}
