using System;
using System.Globalization;

namespace DeforestTheForest.Core
{
    /// <summary>
    /// Formats double amounts with K/M/B/T (and beyond) suffixes for HUD and tooltips.
    /// </summary>
    public static class CurrencyFormatter
    {
        // Covers HUD/tooltips from $0 through deep incremental values (Sx = sexdecillion).
        private static readonly string[] Suffixes =
        {
            "", "K", "M", "B", "T", "Qa", "Qi", "Sx", "Sp", "Oc", "No", "Dc"
        };

        /// <summary>
        /// Formats a monetary amount with an optional currency symbol (default "$").
        /// </summary>
        public static string Format(double amount, string currencySymbol = "$")
        {
            return FormatCore(amount, currencySymbol ?? string.Empty);
        }

        /// <summary>
        /// Formats a plain double with K/M/B/T suffixes and no currency symbol.
        /// </summary>
        public static string FormatNumber(double amount)
        {
            return FormatCore(amount, string.Empty);
        }

        private static string FormatCore(double amount, string prefix)
        {
            if (double.IsNaN(amount) || double.IsInfinity(amount))
            {
                return $"{prefix}0";
            }

            bool negative = amount < 0d;
            double absValue = Math.Abs(amount);
            string sign = negative ? "-" : string.Empty;

            if (absValue < 1000d)
            {
                return $"{sign}{prefix}{Math.Floor(absValue).ToString("N0", CultureInfo.InvariantCulture)}";
            }

            int suffixIndex = 0;
            while (absValue >= 1000d && suffixIndex < Suffixes.Length - 1)
            {
                absValue /= 1000d;
                suffixIndex++;
            }

            // Beyond the last named suffix, fall back to scientific notation so values stay readable.
            if (suffixIndex >= Suffixes.Length - 1 && absValue >= 1000d)
            {
                return $"{sign}{prefix}{absValue.ToString("0.##E+0", CultureInfo.InvariantCulture)}";
            }

            string format = absValue >= 100d ? "F0" : absValue >= 10d ? "F1" : "F2";
            return $"{sign}{prefix}{absValue.ToString(format, CultureInfo.InvariantCulture)}{Suffixes[suffixIndex]}";
        }
    }
}
