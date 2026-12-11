using System.Globalization;
using ModDb.Models;

namespace Manager.App.ViewModels;

internal static class RatingFormat
{
    public static string Format(ModRating rating) =>
        string.Create(CultureInfo.InvariantCulture, $"\u2605 {rating.Average:0.0} ({rating.Count})");
}
