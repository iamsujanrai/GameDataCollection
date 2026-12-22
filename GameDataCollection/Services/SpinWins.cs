namespace GameDataCollection.Services
{
    /// <summary>
    /// What a spin result counts as. A percentage prize ("10% Extra Credit") is a win the admin hands out,
    /// but its Amount is a percent, not dollars, so it never counts toward money totals.
    /// </summary>
    public static class SpinWins
    {
        public static bool IsPercent(string? label) => label != null && label.Contains('%');

        /// <summary>Something the admin has to give: a dollar amount or a percentage bonus.</summary>
        public static bool IsWin(string? label, decimal amount) => amount > 0 || IsPercent(label);

        /// <summary>Dollars won (0 for percentage prizes).</summary>
        public static decimal Money(string? label, decimal amount) => IsPercent(label) ? 0m : amount;
    }
}
