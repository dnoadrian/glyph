// Wind model for the flower animation.
//
// Everything here is built only from whole harmonics of the loop length, so frame 0 and
// frame N line up exactly and the animation repeats forever without a visible jump.
//
//  * Gust(): slow swelling and easing of the wind (a few low harmonics, never quite 0).
//  * The gust reaches the upwind side of the flower first and rolls across it, so petals
//    on the far side react a moment later (a travelling wave instead of everything at once).
//  * Each petal lags slightly behind the flower head (follow-through) and adds its own
//    fast flutter, which grows when the gust is strong and calms down when it eases.
//  * Downwind petals are pushed open and down, upwind petals are pressed closed, and all
//    petals swing a little toward the wind direction.
//  * The whole head leans downwind, nods and slowly twists.
namespace Glyph.Core;

public sealed class Wind
{
    public double Loop = 24.0;      // seconds; the animation repeats seamlessly after this
    public double T;                // current time inside the loop
    public double Strength = 1.0;
    public double Dir = 0.0;        // direction the wind blows toward (radians, 0 = screen right)

    double Th(double delay) => 2 * Math.PI * ((T - delay) / Loop);

    // Slow gusts, roughly 0.15 .. 1.
    public double Gust(double delay)
    {
        double th = Th(delay);
        return 0.52 + 0.24 * Math.Sin(th + 0.3) + 0.13 * Math.Sin(2 * th + 1.7)
                    + 0.08 * Math.Sin(3 * th + 4.1) + 0.04 * Math.Sin(5 * th + 0.9);
    }

    // Fast, small flutter, different per petal.
    double Flutter(int seed, double delay)
    {
        double th = Th(delay);
        int h1 = 9 + (int)(Scene.Hash(seed, 11) * 6);
        int h2 = 15 + (int)(Scene.Hash(seed, 12) * 8);
        return 0.6 * Math.Sin(h1 * th + seed * 1.913) + 0.4 * Math.Sin(h2 * th + seed * 0.711);
    }

    // How a petal at angle phi (around the flower) bends right now.
    public void Petal(double phi, double amp, int seed,
                      out double dA0, out double dA1, out double dPhi, out double dCurl, out double dWave)
    {
        double along = Math.Cos(phi - Dir);   // +1: petal points downwind
        double side = Math.Sin(phi - Dir);
        double delay = 0.45 * (1 + along) / 2 + 0.12 + 0.10 * Scene.Hash(seed, 9);
        double g = (Gust(delay) - 0.15) * Strength;
        double fl = Flutter(seed, delay) * (0.3 + 0.7 * g) * Strength;
        dA1 = amp * (g * (0.65 * along + 0.15) + 0.30 * fl);
        dA0 = 0.25 * dA1;
        dPhi = -amp * 0.45 * side * g + amp * 0.10 * fl;
        dCurl = amp * 0.5 * fl;
        dWave = Math.Abs(amp) * 0.06 * fl;
    }

    // Sway of the whole flower head (radians): lean downwind, nod, slow twist.
    public void Head(out double ax, out double ay, out double az)
    {
        double th = Th(0);
        double g = (Gust(0) - 0.5) * Strength;
        ay = 0.045 * g + 0.008 * Math.Sin(3 * th + 0.4) * Strength;
        ax = 0.018 * Math.Sin(2 * th + 1.1) * Strength + 0.006 * Math.Sin(7 * th + 2) * Strength;
        az = 0.012 * Math.Sin(th + 0.8) * Strength;
    }
}
