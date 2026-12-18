using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Isla;

/// <summary>Envía comentarios voluntarios a POST /api/feedback. Éxito solo con respuesta 2xx.</summary>
internal static class FeedbackClient
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static string OsLabel => Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";

    /// <summary>Últimas líneas de isla.log (el endpoint recorta a ~900 caracteres).</summary>
    public static string ReadLogExcerpt(int lines = 40, int maxChars = 900)
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla", "isla.log");
            if (!File.Exists(file)) return "";
            string text = string.Join("\n", File.ReadLines(file).TakeLast(lines));
            return text.Length > maxChars ? text[^maxChars..] : text;
        }
        catch { return ""; }
    }

    public static async Task<bool> SendAsync(Dictionary<string, object?> payload, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var res = await Http.PostAsync(AppLinks.FeedbackEndpoint, content, cts.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                Log.Error("Feedback: respuesta no exitosa", new HttpRequestException($"HTTP {(int)res.StatusCode}"));
            return res.IsSuccessStatusCode;
        }
        catch (Exception error)
        {
            Log.Error("Feedback: envío", error);
            return false;
        }
    }
}
