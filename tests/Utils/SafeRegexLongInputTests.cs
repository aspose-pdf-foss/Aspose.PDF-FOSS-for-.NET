using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aspose.Pdf.Tests.Utils;

/// <summary>The library's own patterns over a long input - a content stream, a document read as text: no Regex the
/// library remembers holds the input once the run is over. (.NET Framework's Regex keeps the text of its last run for
/// as long as it lives; a pattern per layer over a page's content stream left every text behind it.)</summary>
public class SafeRegexLongInputTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Scan(string pattern)
    {
        var input = new string(' ', 200_000) + "/OC /oc7 BDC";
        // found, counted to the failed run that ends the matches, not found, and applied again
        Assert.True(SafeRegex.IsMatch(input, pattern));
        Assert.Single(SafeRegex.Matches(input, pattern));
        Assert.False(SafeRegex.IsMatch(input, pattern + "x"));
        Assert.Equal(input.Length - 1, SafeRegex.Replace(input, pattern, "/OC /oc BDC").Length);
        Assert.True(SafeRegex.Match(input, pattern).Success);
        return new WeakReference(input);
    }

    [Fact]
    public void APatternRunOverALongInputDoesNotKeepTheInput()
    {
        var input = Scan(@"/OC\s+/oc7\s+BDC\b");
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(input.IsAlive);
    }
}
