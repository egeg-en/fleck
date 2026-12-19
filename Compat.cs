namespace Fleck;

/// <summary>.NET Framework 4.8 için minimal matematik yardımcıları.</summary>
internal static class MathF
{
    public static float Abs(float x) => Math.Abs(x);
    public static float Sqrt(float x) => (float)Math.Sqrt(x);
    public static float Sin(float x) => (float)Math.Sin(x);
    public static float Exp(float x) => (float)Math.Exp(x);
    public static int Sign(float x) => Math.Sign(x);
}

internal static class MathCompat
{
    public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
    public static float Clamp(float value, float min, float max) => value < min ? min : (value > max ? max : value);
    public static double Clamp(double value, double min, double max) => value < min ? min : (value > max ? max : value);
}
