namespace Aspose.Pdf.Devices;

/// <summary>
/// The process inks (cyan, magenta, yellow, black) that print a given sRGB colour: the way a
/// document bound for a press states what it was authored in RGB.
///
/// Two sources answer. Without a press profile the inks are the ones the library's own
/// CMYK table (<see cref="CmykToRgbLut"/>) shows as that colour, so a converted page reads
/// back as it was drawn: a colour takes as much black ink as it can carry before the three
/// colour inks add the rest, and a grey that content sets - text, a rule, a fill - is the
/// black ink alone, so it prints in one ink and stays sharp.
/// With a press profile (an ICC output profile whose device space is CMYK) the inks are the
/// profile's own answer for the colour, through its perceptual table.
///
/// Either way the answer is tabulated once on a 33-step RGB grid and read back by
/// trilinear interpolation: a photograph asks millions of times.
/// </summary>
internal sealed class ProcessInks
{
    private const int Grid = 33;
    private const int Last = Grid - 1;
    private const int Inks = 4;
    private const double Full = 255.0;

    private const double Same = 1e-6;

    private static readonly Lazy<ProcessInks> BuiltInTable = new(() => new ProcessInks(SolveBuiltIn, greyIsBlackInk: true));

    private readonly bool _greyIsBlackInk;

    // Grid^3 nodes of four ink bytes; the node of (r, g, b) steps stands at ((r * Grid) + g) * Grid + b.
    private readonly byte[] _nodes = new byte[Grid * Grid * Grid * Inks];

    private ProcessInks(Func<double, double, double, (double c, double m, double y, double k)> inksOf, bool greyIsBlackInk)
    {
        _greyIsBlackInk = greyIsBlackInk;
        var at = 0;
        for (var r = 0; r < Grid; r++)
            for (var g = 0; g < Grid; g++)
                for (var b = 0; b < Grid; b++)
                {
                    var (c, m, y, k) = inksOf(r * Full / Last, g * Full / Last, b * Full / Last);
                    _nodes[at++] = ToByte(c);
                    _nodes[at++] = ToByte(m);
                    _nodes[at++] = ToByte(y);
                    _nodes[at++] = ToByte(k);
                }
    }

    /// <summary>The inks the library's own CMYK table shows as the colour asked for.</summary>
    public static ProcessInks BuiltIn => BuiltInTable.Value;

    /// <summary>The inks a press profile gives, or null when the bytes are no CMYK output
    /// profile with a table this reader follows (the 8- and 16-bit lookup forms).</summary>
    public static ProcessInks? FromProfile(byte[] profile)
    {
        var table = IccOutputTable.Read(profile);
        return table is null ? null : new ProcessInks(table.InksOf, greyIsBlackInk: false);
    }

    /// <summary>The inks of one colour that content sets, each channel 0..1. Black stays the
    /// black ink alone whatever the source of the table - text set in black is not to print in
    /// four inks - and under the library's own table so does every grey.</summary>
    public (double c, double m, double y, double k) Convert(double r, double g, double b)
    {
        r = Unit(r); g = Unit(g); b = Unit(b);
        if (r <= 0 && g <= 0 && b <= 0) return (0, 0, 0, 1);
        if (_greyIsBlackInk && Math.Abs(r - g) < Same && Math.Abs(g - b) < Same)
            return (0, 0, 0, BlackFor(k => Lightness(CmykToRgbLut.ConvertExact(0, 0, 0, k)) >= r * Full));
        Span<double> inks = stackalloc double[Inks];
        Interpolate(r * Last, g * Last, b * Last, inks);
        return (inks[0] / Full, inks[1] / Full, inks[2] / Full, inks[3] / Full);
    }

    /// <summary>The inks of one 8-bit pixel, written as four bytes at <paramref name="at"/>.</summary>
    public void Convert(byte r, byte g, byte b, byte[] inks, int at)
    {
        Span<double> exact = stackalloc double[Inks];
        Interpolate(r * (Last / Full), g * (Last / Full), b * (Last / Full), exact);
        inks[at] = (byte)(exact[0] + 0.5);
        inks[at + 1] = (byte)(exact[1] + 0.5);
        inks[at + 2] = (byte)(exact[2] + 0.5);
        inks[at + 3] = (byte)(exact[3] + 0.5);
    }

    /// <summary>Every pixel of an 8-bit RGB raster (three bytes each) as four ink bytes. A run
    /// of one colour is answered once.</summary>
    public byte[] ConvertRaster(byte[] rgb, int pixels)
    {
        var inks = new byte[pixels * Inks];
        var have = false;
        byte lastR = 0, lastG = 0, lastB = 0;
        for (int p = 0, s = 0, d = 0; p < pixels && s + 2 < rgb.Length; p++, s += 3, d += Inks)
        {
            if (have && rgb[s] == lastR && rgb[s + 1] == lastG && rgb[s + 2] == lastB)
            {
                inks[d] = inks[d - 4]; inks[d + 1] = inks[d - 3]; inks[d + 2] = inks[d - 2]; inks[d + 3] = inks[d - 1];
                continue;
            }
            lastR = rgb[s]; lastG = rgb[s + 1]; lastB = rgb[s + 2];
            have = true;
            Convert(lastR, lastG, lastB, inks, d);
        }
        return inks;
    }

    private void Interpolate(double r, double g, double b, Span<double> inks)
    {
        var r0 = Math.Min((int)r, Last - 1);
        var g0 = Math.Min((int)g, Last - 1);
        var b0 = Math.Min((int)b, Last - 1);
        double fr = r - r0, fg = g - g0, fb = b - b0;
        inks.Clear();
        for (var corner = 0; corner < 8; corner++)
        {
            int dr = corner >> 2, dg = (corner >> 1) & 1, db = corner & 1;
            var weight = (dr == 1 ? fr : 1 - fr) * (dg == 1 ? fg : 1 - fg) * (db == 1 ? fb : 1 - fb);
            if (weight <= 0) continue;
            var at = ((((r0 + dr) * Grid) + g0 + dg) * Grid + b0 + db) * Inks;
            for (var i = 0; i < Inks; i++) inks[i] += _nodes[at + i] * weight;
        }
    }

    private static double Unit(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static byte ToByte(double unit) => (byte)(Unit(unit) * Full + 0.5);

    // ---- the library's own table, read backwards ----

    private const int Bisections = 24;
    private const int SearchSteps = 40;
    private const double BlackOnset = 1.5;    // the power of a colour's darkness its black ink leans to
    private const double BlackPull = 3;       // how hard that leaning pulls, in levels per whole ink
    private const double Close = 0.05;        // squared levels: near enough
    private const double Probe = 1.0 / 64;    // the ink step a slope is measured over
    private const double FirstDamping = 1;
    private const double MostDamping = 1e7;
    private const int Terms = 4;              // three channels and the leaning

    /// <summary>
    /// The inks the table shows as (r, g, b), each 0..255: the four amounts, each between
    /// none and full, that bring the table nearest the colour - so a colour the inks cannot
    /// print lands on the nearest they can. Many recipes show one colour (black ink stands
    /// for a grey of the other three), so the search also leans, weakly, to a black that is a
    /// smooth share of the colour's darkness: little in light colours, most in dark ones. A
    /// smooth choice matters as much as a right one, because the answers are tabulated and a
    /// table can only be read between two like recipes. The search is the damped
    /// least-squares one (Levenberg-Marquardt), each step kept inside the inks' range.
    /// </summary>
    private static (double c, double m, double y, double k) SolveBuiltIn(double r, double g, double b)
    {
        var leaning = Math.Pow(1 - Math.Max(r, Math.Max(g, b)) / Full, BlackOnset);
        Span<double> x = stackalloc double[Inks];
        Span<double> tried = stackalloc double[Inks];
        Span<double> residual = stackalloc double[Terms];
        Span<double> after = stackalloc double[Terms];
        Span<double> slopes = stackalloc double[Terms * Inks];
        Span<double> system = stackalloc double[Inks * (Inks + 1)];
        var spread = 1 - leaning;
        x[0] = spread <= 0 ? 0 : Unit((1 - r / Full - leaning) / spread);
        x[1] = spread <= 0 ? 0 : Unit((1 - g / Full - leaning) / spread);
        x[2] = spread <= 0 ? 0 : Unit((1 - b / Full - leaning) / spread);
        x[3] = leaning;
        var cost = Residual(x, r, g, b, leaning, residual);
        var damping = FirstDamping;
        for (var step = 0; step < SearchSteps && cost > Close && damping < MostDamping; step++)
        {
            Slopes(x, r, g, b, leaning, residual, slopes);
            while (damping < MostDamping)
            {
                if (!DampedStep(slopes, residual, damping, system)) { damping *= 4; continue; }
                for (var i = 0; i < Inks; i++) tried[i] = Unit(x[i] + system[i * (Inks + 1) + Inks]);
                var costAfter = Residual(tried, r, g, b, leaning, after);
                if (costAfter >= cost) { damping *= 4; continue; }
                tried.CopyTo(x);
                after.CopyTo(residual);
                cost = costAfter;
                damping *= 0.3;
                break;
            }
        }
        return (x[0], x[1], x[2], x[3]);
    }

    /// <summary>What separates the inks <paramref name="x"/> from the colour and from the
    /// leaning, term by term; returns the sum of the squares.</summary>
    private static double Residual(Span<double> x, double r, double g, double b, double leaning, Span<double> terms)
    {
        var shown = CmykToRgbLut.ConvertExact(x[0], x[1], x[2], x[3]);
        terms[0] = shown.r - r;
        terms[1] = shown.g - g;
        terms[2] = shown.b - b;
        terms[3] = BlackPull * (x[3] - leaning);
        return terms[0] * terms[0] + terms[1] * terms[1] + terms[2] * terms[2] + terms[3] * terms[3];
    }

    /// <summary>How each term moves with each ink, measured over a small step (taken backwards at full ink).</summary>
    private static void Slopes(Span<double> x, double r, double g, double b, double leaning, Span<double> at, Span<double> slopes)
    {
        Span<double> moved = stackalloc double[Terms];
        for (var ink = 0; ink < Inks; ink++)
        {
            var h = x[ink] + Probe <= 1 ? Probe : -Probe;
            var was = x[ink];
            x[ink] = was + h;
            Residual(x, r, g, b, leaning, moved);
            x[ink] = was;
            for (var term = 0; term < Terms; term++) slopes[term * Inks + ink] = (moved[term] - at[term]) / h;
        }
    }

    /// <summary>One damped step: solves (JtJ + damping) dx = -Jt r by elimination, leaving dx
    /// in the last column of <paramref name="system"/>; false when the system is singular.</summary>
    private static bool DampedStep(Span<double> slopes, Span<double> residual, double damping, Span<double> system)
    {
        const int Width = Inks + 1;
        for (var i = 0; i < Inks; i++)
        {
            for (var j = 0; j < Inks; j++)
            {
                double sum = 0;
                for (var term = 0; term < Terms; term++) sum += slopes[term * Inks + i] * slopes[term * Inks + j];
                system[i * Width + j] = sum + (i == j ? damping : 0);
            }
            double right = 0;
            for (var term = 0; term < Terms; term++) right -= slopes[term * Inks + i] * residual[term];
            system[i * Width + Inks] = right;
        }
        for (var col = 0; col < Inks; col++)
        {
            var pivot = col;
            for (var row = col + 1; row < Inks; row++)
                if (Math.Abs(system[row * Width + col]) > Math.Abs(system[pivot * Width + col])) pivot = row;
            if (Math.Abs(system[pivot * Width + col]) < 1e-12) return false;
            if (pivot != col)
                for (var j = 0; j < Width; j++)
                    (system[col * Width + j], system[pivot * Width + j]) = (system[pivot * Width + j], system[col * Width + j]);
            for (var row = 0; row < Inks; row++)
            {
                if (row == col) continue;
                var factor = system[row * Width + col] / system[col * Width + col];
                for (var j = col; j < Width; j++) system[row * Width + j] -= factor * system[col * Width + j];
            }
        }
        for (var i = 0; i < Inks; i++) system[i * Width + Inks] /= system[i * Width + i];
        return true;
    }

    private static double Lightness((double r, double g, double b) c) => 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;

    /// <summary>How far the library's own table, read forwards, lands from the colour its
    /// inks were found for (the largest channel difference, 0..255): the measure a test holds
    /// the table to.</summary>
    internal static double RoundTripError(byte r, byte g, byte b)
    {
        var inks = new byte[Inks];
        BuiltIn.Convert(r, g, b, inks, 0);
        var shown = CmykToRgbLut.ConvertExact(inks[0] / Full, inks[1] / Full, inks[2] / Full, inks[3] / Full);
        return Math.Max(Math.Abs(shown.r - r), Math.Max(Math.Abs(shown.g - g), Math.Abs(shown.b - b)));
    }

    /// <summary>The densest black ink for which <paramref name="lightEnough"/> still holds.</summary>
    private static double BlackFor(Func<double, bool> lightEnough)
    {
        if (lightEnough(1)) return 1;
        double lo = 0, hi = 1;
        for (var i = 0; i < Bisections; i++)
        {
            var mid = (lo + hi) / 2;
            if (lightEnough(mid)) lo = mid; else hi = mid;
        }
        return lo;
    }
}
