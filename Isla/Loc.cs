using System;
using System.Globalization;
using System.Windows;

namespace Isla;

internal static class Loc
{
    private static readonly CultureInfo EsCulture = CultureInfo.GetCultureInfo("es-ES");
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-US");

    public static event Action? Changed;

    public static bool IsEn => string.Equals(Settings.Current.Language, "en", StringComparison.OrdinalIgnoreCase);

    public static CultureInfo Culture => IsEn ? EnCulture : EsCulture;

    public static string T(string es, string en) => IsEn ? en : es;

    public static void Apply(string? language)
    {
        bool en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        var app = Application.Current;
        if (app != null)
        {
            var merged = app.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                string src = merged[i].Source?.OriginalString ?? "";
                if (src.Contains("Strings.", StringComparison.OrdinalIgnoreCase))
                    merged.RemoveAt(i);
            }
            merged.Add(new ResourceDictionary
            {
                Source = new Uri(en ? "Strings.en.xaml" : "Strings.es.xaml", UriKind.Relative)
            });
        }
        Changed?.Invoke();
    }
}
