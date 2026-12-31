namespace RabbitEars.Ui;

/// <summary>Values for a ProgressBar, for x:Bind functions.</summary>
public static class Bars
{
    /// <summary>A fraction from 0 to 1 as a percent for a bar of Maximum 100; no fraction is an empty bar.</summary>
    public static double Percent(double? fraction) => Math.Clamp(fraction ?? 0, 0, 1) * 100;
}
