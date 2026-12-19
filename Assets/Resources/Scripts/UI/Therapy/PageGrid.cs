namespace AmblyoBye.UI
{
    /// <summary>
    /// The columns on which the training page and the progress page stand, in design pixels of the page. They begin and end with the
    /// line below the header of the panel.
    /// </summary>
    internal static class PageGrid
    {
        public const float Left = 24f;
        public const float Right = 1160f;
        public const float Width = Right - Left;
        public const float Center = (Left + Right) * 0.5f;

        /// <summary>Two equal halves with a gutter between them, one starting at Left and one at RightHalf.</summary>
        public const float HalfWidth = 536f;
        public const float RightHalf = Right - HalfWidth;

        /// <summary>Texts stand on the columns, not the veils behind them: a veil reaches this far beyond its text.</summary>
        public const float Hang = 12f;

        /// <summary>Middle of the last row of a page.</summary>
        public const float LastRow = 716f;
    }
}
