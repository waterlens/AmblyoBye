namespace AmblyoBye.UI
{
    /// <summary>The lines that both views of the progress page share, so that nothing jumps when the user switches between them.</summary>
    internal static class StatsLayout
    {
        public const float NumbersY = ModeStrip.Bottom + 16f;

        /// <summary>The hairline below the numbers.</summary>
        public const float LineY = NumbersY + 132f;

        /// <summary>Top of the row with the arrows.</summary>
        public const float PagerY = LineY + 12f;
        public const float ChartY = PagerY + 56f;
    }
}
