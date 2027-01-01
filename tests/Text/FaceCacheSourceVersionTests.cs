using System.Collections.Concurrent;
using System.Collections.Generic;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A process-wide face cache keeps what the font sources answered only while those sources stand.</summary>
public class FaceCacheSourceVersionTests
{
    private const int FirstVersion = 1;
    private const int LaterVersion = 2;

    [Fact]
    public void ACacheFilledUnderTheSourcesAsTheyStand_KeepsItsAnswers()
    {
        var cache = new Dictionary<string, int> { ["Some Family"] = 1 };
        FontRepository.StartOverWhenTheSourcesChanged(cache, FirstVersion);
        FontRepository.StartOverWhenTheSourcesChanged(cache, FirstVersion);
        Assert.Single(cache);
    }

    [Fact]
    public void OnceTheSourcesChange_TheCacheStartsOver_AndKeepsWhatItLearnsAfterwards()
    {
        var cache = new ConcurrentDictionary<string, int>();
        FontRepository.StartOverWhenTheSourcesChanged(cache, FirstVersion);
        cache["Some Family"] = 1;
        FontRepository.StartOverWhenTheSourcesChanged(cache, LaterVersion);
        Assert.Empty(cache);
        cache["Some Family"] = 2;
        FontRepository.StartOverWhenTheSourcesChanged(cache, LaterVersion);
        Assert.Equal(2, cache["Some Family"]);
    }
}
